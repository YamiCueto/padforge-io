using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed unsafe class GameInputV4PhysicalCaptureSource : IInputCaptureSource, IInputCaptureEventSource, IDisposable
{
    private const uint GameInputKindController = 0x0000000E;
    private const uint GameInputKindGamepad = 0x00040000;
    private const uint GameInputKindMask = GameInputKindGamepad | GameInputKindController;
    private const int GameInputDeviceEventConnected = 0;
    private const int GameInputDeviceEventDisconnected = 1;
    private const int GameInputFamilyVirtual = -1;
    private const int GameInputEDeviceDisconnected = unchecked((int)0x838A0001);
    private const int GameInputEDeviceNotFound = unchecked((int)0x838A0002);
    private const int GameInputEReadingNotFound = unchecked((int)0x838A0003);
    private const int GameInputEInputKindNotPresent = unchecked((int)0x838A000C);

    private static readonly Guid IidIGameInputV4 = new("F2DAAE4C-4D21-4250-8953-4F791E6279AB");

    private readonly Win32PnPDeviceEnumerator _pnpEnumerator;
    private readonly GameInputDeviceRegistry _registry;
    private readonly object _initGate = new();
    private DeviceCallbackDelegate? _deviceCallback;
    private ReadingCallbackDelegate? _readingCallback;
    private bool _initialized;

    public GameInputV4PhysicalCaptureSource(Win32PnPDeviceEnumerator pnpEnumerator)
    {
        _pnpEnumerator = pnpEnumerator;
        _registry = new GameInputDeviceRegistry(
            AddRefCom,
            ReleaseCom,
            (instanceId, pnpPath) => _pnpEnumerator.BuildDescriptor(instanceId, pnpPath));
    }

    public event Action? FrameAvailable;

    public bool IsRuntimeAvailable { get; private set; }

    public bool IsReadingCallbackActive { get; private set; }

    public int LastInitializeHResult { get; private set; }

    public int DisconnectCount => _registry.DisconnectCount;

    public int ReconnectCount => _registry.ReconnectCount;

    public long DroppedEventCount => _registry.DroppedEventCount;

    public long CallbackReadingCount => _registry.CallbackReadingCount;

    public CaptureTimingMetrics GetChangeMetrics() => _registry.GetChangeMetrics();

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) => _registry.GetDeviceMetrics(instanceId);

    public void EnsureInitialized()
    {
        if (_initialized || _registry.IsDisposed || !OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_initGate)
        {
            if (_initialized || _registry.IsDisposed)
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

                var vtbl = *(void***)gi;
                ((delegate* unmanaged[Stdcall]<IntPtr, byte, void>)vtbl[13])(gi, 1);

                _deviceCallback = OnDeviceEvent;
                var deviceCbPtr = Marshal.GetFunctionPointerForDelegate(_deviceCallback);
                ulong deviceToken = 0;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[8])(
                    gi,
                    IntPtr.Zero,
                    GameInputKindMask,
                    IntPtr.Zero,
                    deviceCbPtr,
                    &deviceToken);

                if (hr != 0)
                {
                    LastInitializeHResult = hr;
                    IsRuntimeAvailable = false;
                    ReleaseCom(gi);
                    return;
                }

                ulong readingToken = 0;
                _readingCallback = OnReadingEvent;
                var readingCbPtr = Marshal.GetFunctionPointerForDelegate(_readingCallback);
                var readHr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[7])(
                    gi,
                    IntPtr.Zero,
                    GameInputKindGamepad,
                    IntPtr.Zero,
                    readingCbPtr,
                    &readingToken);

                if (readHr == 0)
                {
                    IsReadingCallbackActive = true;
                }

                _registry.SetRuntimeHandles(gi, deviceToken, readHr == 0 ? readingToken : 0);
                IsRuntimeAvailable = true;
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
        ObjectDisposedException.ThrowIf(_registry.IsDisposed, this);

        EnsureInitialized();

        if (!IsRuntimeAvailable)
        {
            return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>([]);
        }

        var gameInput = _registry.TryAcquireGameInput();
        if (gameInput == IntPtr.Zero)
        {
            return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>([]);
        }

        try
        {
            var now = Stopwatch.GetTimestamp();
            var entries = _registry.GetEntriesSnapshot();
            var frames = new List<DeviceCaptureFrame>(entries.Count);
            var giVtbl = *(void***)gameInput;

            foreach (var tracked in entries)
            {
                if (!_registry.TryAcquireForRead(tracked, out var snapshot))
                {
                    frames.Add(_registry.CreateDisconnectedFrame(tracked, now));
                    continue;
                }

                try
                {
                    _registry.EnsurePnPEnriched(tracked, ref snapshot);

                    var drainedCount = _registry.DrainCurrentGenerationEvents(tracked, frames);
                    if (drainedCount > 0)
                    {
                        continue;
                    }

                    IntPtr reading = IntPtr.Zero;
                    var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)giVtbl[4])(
                        gameInput,
                        GameInputKindGamepad,
                        snapshot.DevicePtr,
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

                                if (_registry.TryCommitReading(tracked, snapshot.ConnectionGeneration, ts, now, mapped, out var frame))
                                {
                                    frames.Add(frame);
                                }

                                continue;
                            }

                            if (_registry.TryHandleReadFailure(tracked, snapshot.ConnectionGeneration, now, 0, "GetGamepadState returned false.", out var failFrame))
                            {
                                frames.Add(failFrame);
                            }

                            continue;
                        }
                        finally
                        {
                            ReleaseCom(reading);
                        }
                    }

                    if (hr is GameInputEDeviceDisconnected or GameInputEDeviceNotFound)
                    {
                        if (_registry.TryMarkDisconnectedFromRead(tracked, snapshot.ConnectionGeneration, now, hr, out var discFrame))
                        {
                            frames.Add(discFrame);
                        }

                        continue;
                    }

                    if (hr is GameInputEReadingNotFound or GameInputEInputKindNotPresent)
                    {
                        if (_registry.TryHandleReadingNotFound(tracked, snapshot.ConnectionGeneration, now, out var idleOrErrFrame))
                        {
                            frames.Add(idleOrErrFrame);
                        }

                        continue;
                    }

                    if (_registry.TryHandleReadFailure(tracked, snapshot.ConnectionGeneration, now, hr, $"GetCurrentReading failed (0x{hr:X8}).", out var errFrame))
                    {
                        frames.Add(errFrame);
                    }
                }
                finally
                {
                    _registry.ReleaseAcquiredDevice(snapshot.DevicePtr);
                }
            }

            return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>(frames);
        }
        finally
        {
            ReleaseCom(gameInput);
        }
    }

    private void OnReadingEvent(ulong token, IntPtr context, IntPtr reading)
    {
        if (_registry.IsDisposed || reading == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return;
        }

        IntPtr device = IntPtr.Zero;
        try
        {
            var rv = *(void***)reading;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)rv[5])(reading, &device);
            if (device == IntPtr.Zero)
            {
                return;
            }

            GameInputGamepadState gs = default;
            if (((delegate* unmanaged[Stdcall]<IntPtr, GameInputGamepadState*, byte>)rv[18])(reading, &gs) == 0)
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            var ts = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)rv[4])(reading);
            var mapped = GameInputStateMapper.ToGamepadState(
                gs.Buttons,
                gs.LeftTrigger,
                gs.RightTrigger,
                gs.LeftThumbstickX,
                gs.LeftThumbstickY,
                gs.RightThumbstickX,
                gs.RightThumbstickY);

            if (_registry.TryEnqueueReadingFromCallback(device, ts, now, mapped))
            {
                FrameAvailable?.Invoke();
            }
        }
        finally
        {
            if (device != IntPtr.Zero)
            {
                ReleaseCom(device);
            }
        }
    }

    private void OnDeviceEvent(ulong token, IntPtr context, int deviceEvent, IntPtr device)
    {
        if (_registry.IsDisposed || device == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return;
        }

        if (deviceEvent == GameInputDeviceEventDisconnected)
        {
            var pnpPath = ReadDevicePnpPath(device);
            var fallbackId = string.IsNullOrWhiteSpace(pnpPath) ? null : GameInputStateMapper.ExtractInstanceIdFromPnpPath(pnpPath);
            if (_registry.OnDeviceDisconnected(device, fallbackId))
            {
                FrameAvailable?.Invoke();
            }

            return;
        }

        if (deviceEvent == GameInputDeviceEventConnected)
        {
            var basicDescriptor = BuildBasicDescriptorFromDevice(device, out var family);
            var isVirtual = family == GameInputFamilyVirtual;
            if (isVirtual)
            {
                basicDescriptor = basicDescriptor with
                {
                    ParentInstanceId = "ROOT\\SYSTEM\\GAMEINPUT_VIRTUAL",
                    EnumeratorName = "ROOT"
                };
            }

            if (_registry.OnDeviceConnected(device, basicDescriptor, isVirtual))
            {
                FrameAvailable?.Invoke();
            }
        }
    }

    private static string ReadDevicePnpPath(IntPtr device)
    {
        var dv = *(void***)device;
        return ReadUtf8String(dv[19], device, 512);
    }

    private static DeviceDescriptor BuildBasicDescriptorFromDevice(IntPtr device, out int deviceFamily)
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
        _registry.DisposePhased((gi, token) =>
        {
            var vtbl = *(void***)gi;
            ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)vtbl[9])(gi, token);
        });

        IsReadingCallbackActive = false;
        _readingCallback = null;
        _deviceCallback = null;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DeviceCallbackDelegate(ulong token, IntPtr context, int deviceEvent, IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ReadingCallbackDelegate(ulong token, IntPtr context, IntPtr reading);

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
