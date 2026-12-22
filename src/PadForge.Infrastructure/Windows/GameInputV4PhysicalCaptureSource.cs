using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed unsafe class GameInputV4PhysicalCaptureSource : IInputCaptureSource, IDisposable
{
    private const uint GameInputKindController = 0x0000000E;
    private const uint GameInputKindGamepad = 0x00040000;
    private const uint GameInputKindMask = GameInputKindGamepad | GameInputKindController;
    private const int GameInputDeviceEventConnected = 0;
    private const int GameInputDeviceEventDisconnected = 1;
    private const int GameInputFamilyVirtual = -1;

    private static readonly Guid IidIGameInputV4 = new("F2DAAE4C-4D21-4250-8953-4F791E6279AB");

    private readonly Win32PnPDeviceEnumerator _pnpEnumerator;
    private readonly ConcurrentDictionary<string, TrackedDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lifecycleGate = new();
    private readonly CaptureMetricsTracker _changeMetrics = new();
    private IntPtr _gameInput;
    private ulong _deviceCallbackToken;
    private DeviceCallbackDelegate? _deviceCallback;
    private int _disconnectCount;
    private int _reconnectCount;
    private bool _initialized;
    private bool _disposed;

    public GameInputV4PhysicalCaptureSource(Win32PnPDeviceEnumerator pnpEnumerator)
    {
        _pnpEnumerator = pnpEnumerator;
    }

    public bool IsRuntimeAvailable { get; private set; }

    public int LastInitializeHResult { get; private set; }

    public int DisconnectCount => Volatile.Read(ref _disconnectCount);

    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    public CaptureTimingMetrics GetChangeMetrics() => _changeMetrics.GetSnapshot();

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) =>
        _devices.TryGetValue(instanceId, out var dev) ? dev.Metrics.GetSnapshot() : CaptureTimingMetrics.Empty;

    public void EnsureInitialized()
    {
        if (_initialized || _disposed || !OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_lifecycleGate)
        {
            if (_initialized || _disposed)
            {
                return;
            }

            _initialized = true;

            try
            {
                var riid = IidIGameInputV4;
                var hr = GameInputInitialize(ref riid, out var gi);
                LastInitializeHResult = hr;
                if (hr != 0 || gi == IntPtr.Zero)
                {
                    IsRuntimeAvailable = false;
                    return;
                }

                _gameInput = gi;
                var vtbl = *(void***)gi;
                ((delegate* unmanaged[Stdcall]<IntPtr, byte, void>)vtbl[13])(gi, 1);

                _deviceCallback = OnDeviceEvent;
                var cbPtr = Marshal.GetFunctionPointerForDelegate(_deviceCallback);
                ulong token = 0;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[8])(
                    gi,
                    IntPtr.Zero,
                    GameInputKindMask,
                    IntPtr.Zero,
                    cbPtr,
                    &token);

                if (hr == 0)
                {
                    _deviceCallbackToken = token;
                    IsRuntimeAvailable = true;
                }
            }
            catch (DllNotFoundException)
            {
                IsRuntimeAvailable = false;
                LastInitializeHResult = unchecked((int)0x8007007E);
            }
            catch (EntryPointNotFoundException)
            {
                IsRuntimeAvailable = false;
                LastInitializeHResult = unchecked((int)0x8007007F);
            }
        }
    }

    public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        EnsureInitialized();

        if (!IsRuntimeAvailable || _gameInput == IntPtr.Zero)
        {
            return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>([]);
        }

        var now = Stopwatch.GetTimestamp();
        var frames = new List<DeviceCaptureFrame>(_devices.Count);
        var giVtbl = *(void***)_gameInput;

        foreach (var pair in _devices)
        {
            var tracked = pair.Value;
            if (!tracked.IsConnected)
            {
                frames.Add(new DeviceCaptureFrame(tracked.Descriptor, GamepadState.Neutral, false, now));
                continue;
            }

            IntPtr reading = IntPtr.Zero;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)giVtbl[4])(
                _gameInput,
                GameInputKindGamepad,
                tracked.DevicePtr,
                &reading);

            if (hr == 0 && reading != IntPtr.Zero)
            {
                try
                {
                    var rv = *(void***)reading;
                    GameInputGamepadState gs = default;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, GameInputGamepadState*, byte>)rv[18])(reading, &gs) != 0)
                    {
                        var ts = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)rv[4])(reading);
                        var mapped = GameInputStateMapper.ToGamepadState(
                            gs.Buttons,
                            gs.LeftTrigger,
                            gs.RightTrigger,
                            gs.LeftThumbstickX,
                            gs.LeftThumbstickY,
                            gs.RightThumbstickX,
                            gs.RightThumbstickY);

                        if (ts != tracked.LastReadingTimestamp)
                        {
                            tracked.LastReadingTimestamp = ts;
                            tracked.Metrics.RecordSample(now);
                            _changeMetrics.RecordSample(now);
                        }

                        tracked.LastState = mapped;
                    }
                }
                finally
                {
                    ReleaseCom(reading);
                }
            }

            frames.Add(new DeviceCaptureFrame(tracked.Descriptor, tracked.LastState, tracked.IsConnected, now));
        }

        return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>(frames);
    }

    private void OnDeviceEvent(ulong token, IntPtr context, int deviceEvent, IntPtr device)
    {
        if (_disposed || device == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return;
        }

        var descriptor = BuildDescriptorFromDevice(device, out var family);
        if (family == GameInputFamilyVirtual)
        {
            descriptor = descriptor with
            {
                ParentInstanceId = "ROOT\\SYSTEM\\GAMEINPUT_VIRTUAL",
                EnumeratorName = "ROOT"
            };
        }

        var key = descriptor.InstanceId;
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (deviceEvent == GameInputDeviceEventConnected)
        {
            lock (_lifecycleGate)
            {
                if (_disposed)
                {
                    return;
                }

                AddRefCom(device);
                if (_devices.TryGetValue(key, out var existing))
                {
                    var oldPtr = existing.DevicePtr;
                    existing.DevicePtr = device;
                    existing.Descriptor = descriptor;
                    existing.IsConnected = true;
                    existing.LastReadingTimestamp = 0;
                    if (oldPtr != IntPtr.Zero && oldPtr != device)
                    {
                        ReleaseCom(oldPtr);
                    }
                    else if (oldPtr == device)
                    {
                        ReleaseCom(device);
                    }

                    Interlocked.Increment(ref _reconnectCount);
                }
                else
                {
                    _devices[key] = new TrackedDevice(device, descriptor);
                }
            }
        }
        else if (deviceEvent == GameInputDeviceEventDisconnected)
        {
            if (_devices.TryGetValue(key, out var existing))
            {
                existing.IsConnected = false;
                existing.LastState = GamepadState.Neutral;
                Interlocked.Increment(ref _disconnectCount);
            }
        }
    }

    private DeviceDescriptor BuildDescriptorFromDevice(IntPtr device, out int deviceFamily)
    {
        var dv = *(void***)device;
        var vid = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)dv[3])(device).ToString("X4");
        var pid = ((delegate* unmanaged[Stdcall]<IntPtr, ushort>)dv[4])(device).ToString("X4");
        deviceFamily = ((delegate* unmanaged[Stdcall]<IntPtr, int>)dv[11])(device);

        Guid containerGuid = default;
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, void>)dv[17])(device, &containerGuid);

        var displayName = ReadUtf8String(dv[18], device, 256);
        var pnpPath = ReadUtf8String(dv[19], device, 512);
        var instanceId = GameInputStateMapper.ExtractInstanceIdFromPnpPath(pnpPath);

        uint xinputIndex = 0;
        var hasXinput = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, byte>)dv[20])(device, &xinputIndex) != 0;

        var pnpDescriptor = !string.IsNullOrWhiteSpace(instanceId)
            ? _pnpEnumerator.BuildDescriptor(instanceId, pnpPath)
            : null;

        if (pnpDescriptor is not null)
        {
            return pnpDescriptor with
            {
                VendorId = string.IsNullOrWhiteSpace(pnpDescriptor.VendorId) ? vid : pnpDescriptor.VendorId,
                ProductId = string.IsNullOrWhiteSpace(pnpDescriptor.ProductId) ? pid : pnpDescriptor.ProductId,
                BusReportedDescription = string.IsNullOrWhiteSpace(displayName) ? pnpDescriptor.BusReportedDescription : displayName,
                ContainerId = string.IsNullOrWhiteSpace(pnpDescriptor.ContainerId) ? containerGuid.ToString("B").ToUpperInvariant() : pnpDescriptor.ContainerId,
                XInputSlotHint = hasXinput ? (int)xinputIndex : null
            };
        }

        return new DeviceDescriptor(
            instanceId,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            vid,
            pid,
            string.Empty,
            displayName,
            hasXinput ? (int)xinputIndex : null,
            containerGuid.ToString("B").ToUpperInvariant(),
            [],
            pnpPath);
    }

    private static string ReadUtf8String(void* fnPtr, IntPtr device, int capacity)
    {
        var buffer = new byte[capacity];
        uint written;
        fixed (byte* ptr = buffer)
        {
            written = ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, uint>)fnPtr)(device, (uint)capacity, ptr);
        }

        if (written == 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(buffer, 0, (int)Math.Min(written, (uint)buffer.Length)).TrimEnd('\0');
    }

    private static void AddRefCom(IntPtr obj)
    {
        var vtbl = *(void***)obj;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[1])(obj);
    }

    private static void ReleaseCom(IntPtr obj)
    {
        var vtbl = *(void***)obj;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2])(obj);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_gameInput != IntPtr.Zero && _deviceCallbackToken != 0)
            {
                var vtbl = *(void***)_gameInput;
                ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)vtbl[9])(_gameInput, _deviceCallbackToken);
                _deviceCallbackToken = 0;
            }

            foreach (var pair in _devices)
            {
                var ptr = pair.Value.DevicePtr;
                pair.Value.DevicePtr = IntPtr.Zero;
                if (ptr != IntPtr.Zero)
                {
                    ReleaseCom(ptr);
                }
            }

            _devices.Clear();

            if (_gameInput != IntPtr.Zero)
            {
                ReleaseCom(_gameInput);
                _gameInput = IntPtr.Zero;
            }

            _deviceCallback = null;
        }
    }

    private sealed class TrackedDevice(IntPtr devicePtr, DeviceDescriptor descriptor)
    {
        public IntPtr DevicePtr { get; set; } = devicePtr;

        public DeviceDescriptor Descriptor { get; set; } = descriptor;

        public bool IsConnected { get; set; } = true;

        public ulong LastReadingTimestamp { get; set; }

        public GamepadState LastState { get; set; } = GamepadState.Neutral;

        public CaptureMetricsTracker Metrics { get; } = new();
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DeviceCallbackDelegate(ulong token, IntPtr context, int deviceEvent, IntPtr device);

    [StructLayout(LayoutKind.Sequential)]
    private struct GameInputGamepadState
    {
        public uint Buttons;
        public float LeftTrigger;
        public float RightTrigger;
        public float LeftThumbstickX;
        public float LeftThumbstickY;
        public float RightThumbstickX;
        public float RightThumbstickY;
    }

    [DllImport("GameInputRedist.dll", ExactSpelling = true)]
    private static extern int GameInputInitialize(ref Guid riid, out IntPtr ppv);
}
