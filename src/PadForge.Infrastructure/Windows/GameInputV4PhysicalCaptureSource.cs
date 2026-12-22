using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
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
    private const int MaxQueuedEventsPerDevice = 256;
    private const int PersistentErrorThreshold = 3;

    private static readonly Guid IidIGameInputV4 = new("F2DAAE4C-4D21-4250-8953-4F791E6279AB");

    private readonly Win32PnPDeviceEnumerator _pnpEnumerator;
    private readonly ConcurrentDictionary<string, TrackedDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<IntPtr, TrackedDevice> _devicesByPtr = new();
    private readonly object _lifecycleGate = new();
    private readonly CaptureMetricsTracker _changeMetrics = new();
    private IntPtr _gameInput;
    private ulong _deviceCallbackToken;
    private ulong _readingCallbackToken;
    private DeviceCallbackDelegate? _deviceCallback;
    private ReadingCallbackDelegate? _readingCallback;
    private int _disconnectCount;
    private int _reconnectCount;
    private long _droppedEvents;
    private long _callbackReadingCount;
    private bool _initialized;
    private bool _disposed;

    public GameInputV4PhysicalCaptureSource(Win32PnPDeviceEnumerator pnpEnumerator)
    {
        _pnpEnumerator = pnpEnumerator;
    }

    public event Action? FrameAvailable;

    public bool IsRuntimeAvailable { get; private set; }

    public bool IsReadingCallbackActive { get; private set; }

    public int LastInitializeHResult { get; private set; }

    public int DisconnectCount => Volatile.Read(ref _disconnectCount);

    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    public long DroppedEventCount => Volatile.Read(ref _droppedEvents);

    public long CallbackReadingCount => Volatile.Read(ref _callbackReadingCount);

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
                    return;
                }

                _deviceCallbackToken = deviceToken;
                IsRuntimeAvailable = true;

                _readingCallback = OnReadingEvent;
                var readingCbPtr = Marshal.GetFunctionPointerForDelegate(_readingCallback);
                ulong readingToken = 0;
                var readHr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[7])(
                    gi,
                    IntPtr.Zero,
                    GameInputKindGamepad,
                    IntPtr.Zero,
                    readingCbPtr,
                    &readingToken);

                if (readHr == 0)
                {
                    _readingCallbackToken = readingToken;
                    IsReadingCallbackActive = true;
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
                frames.Add(new DeviceCaptureFrame(tracked.Descriptor, GamepadState.Neutral, false, now, CaptureReadStatus.Disconnected));
                continue;
            }

            var drainedCount = tracked.DrainEventsInto(frames);
            if (drainedCount > 0)
            {
                continue;
            }

            var devicePtr = tracked.DevicePtr;
            if (devicePtr == IntPtr.Zero)
            {
                frames.Add(new DeviceCaptureFrame(tracked.Descriptor, GamepadState.Neutral, false, now, CaptureReadStatus.Disconnected));
                continue;
            }

            IntPtr reading = IntPtr.Zero;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)giVtbl[4])(
                _gameInput,
                GameInputKindGamepad,
                devicePtr,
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

                        var wasInError = tracked.ConsecutiveErrors > 0;
                        tracked.ConsecutiveErrors = 0;

                        CaptureReadStatus status;
                        if (ts != tracked.LastReadingTimestamp)
                        {
                            tracked.LastReadingTimestamp = ts;
                            tracked.Metrics.RecordSample(now);
                            _changeMetrics.RecordSample(now);
                            status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Valid;
                        }
                        else
                        {
                            status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Idle;
                        }

                        tracked.LastState = mapped;
                        frames.Add(new DeviceCaptureFrame(tracked.Descriptor, mapped, true, now, status));
                        continue;
                    }

                    frames.Add(HandleReadFailure(tracked, now, 0, "GetGamepadState returned false."));
                    continue;
                }
                finally
                {
                    ReleaseCom(reading);
                }
            }

            if (hr is GameInputEDeviceDisconnected or GameInputEDeviceNotFound)
            {
                tracked.IsConnected = false;
                tracked.LastState = GamepadState.Neutral;
                tracked.ConsecutiveErrors = 0;
                frames.Add(new DeviceCaptureFrame(tracked.Descriptor, GamepadState.Neutral, false, now, CaptureReadStatus.Disconnected, $"GameInput disconnected (0x{hr:X8}).", hr));
                continue;
            }

            if (hr is GameInputEReadingNotFound or GameInputEInputKindNotPresent)
            {
                var status = tracked.ConsecutiveErrors >= PersistentErrorThreshold
                    ? CaptureReadStatus.PersistentError
                    : CaptureReadStatus.Idle;
                var state = status == CaptureReadStatus.PersistentError ? GamepadState.Neutral : tracked.LastState;
                frames.Add(new DeviceCaptureFrame(tracked.Descriptor, state, true, now, status));
                continue;
            }

            frames.Add(HandleReadFailure(tracked, now, hr, $"GetCurrentReading failed (0x{hr:X8})."));
        }

        return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>(frames);
    }

    private static DeviceCaptureFrame HandleReadFailure(TrackedDevice tracked, long now, int hResult, string message)
    {
        tracked.ConsecutiveErrors++;
        if (tracked.ConsecutiveErrors >= PersistentErrorThreshold)
        {
            tracked.LastState = GamepadState.Neutral;
            return new DeviceCaptureFrame(
                tracked.Descriptor,
                GamepadState.Neutral,
                true,
                now,
                CaptureReadStatus.PersistentError,
                message,
                hResult);
        }

        return new DeviceCaptureFrame(
            tracked.Descriptor,
            tracked.LastState,
            true,
            now,
            CaptureReadStatus.TransientError,
            message,
            hResult);
    }

    private void OnReadingEvent(ulong token, IntPtr context, IntPtr reading)
    {
        if (_disposed || reading == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return;
        }

        IntPtr device = IntPtr.Zero;
        try
        {
            var rv = *(void***)reading;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)rv[5])(reading, &device);
            if (device == IntPtr.Zero || !_devicesByPtr.TryGetValue(device, out var tracked) || !tracked.IsConnected)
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

            var wasInError = tracked.ConsecutiveErrors > 0;
            tracked.ConsecutiveErrors = 0;
            tracked.LastReadingTimestamp = ts;
            tracked.LastState = mapped;
            tracked.Metrics.RecordSample(now);
            _changeMetrics.RecordSample(now);
            Interlocked.Increment(ref _callbackReadingCount);

            var status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Valid;
            var frame = new DeviceCaptureFrame(tracked.Descriptor, mapped, true, now, status);
            if (!tracked.EnqueueEvent(frame))
            {
                Interlocked.Increment(ref _droppedEvents);
            }

            FrameAvailable?.Invoke();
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
                    if (oldPtr != IntPtr.Zero && oldPtr != device)
                    {
                        _devicesByPtr.TryRemove(oldPtr, out _);
                    }

                    existing.DevicePtr = device;
                    existing.Descriptor = descriptor;
                    existing.IsConnected = true;
                    existing.LastReadingTimestamp = 0;
                    existing.ConsecutiveErrors = 0;
                    existing.ClearQueue();
                    _devicesByPtr[device] = existing;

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
                    var created = new TrackedDevice(device, descriptor);
                    _devices[key] = created;
                    _devicesByPtr[device] = created;
                }
            }

            FrameAvailable?.Invoke();
        }
        else if (deviceEvent == GameInputDeviceEventDisconnected)
        {
            if (_devices.TryGetValue(key, out var existing))
            {
                existing.IsConnected = false;
                existing.LastState = GamepadState.Neutral;
                existing.ConsecutiveErrors = 0;
                existing.ClearQueue();
                Interlocked.Increment(ref _disconnectCount);
                FrameAvailable?.Invoke();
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

            if (_gameInput != IntPtr.Zero)
            {
                var vtbl = *(void***)_gameInput;
                if (_readingCallbackToken != 0)
                {
                    ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)vtbl[9])(_gameInput, _readingCallbackToken);
                    _readingCallbackToken = 0;
                    IsReadingCallbackActive = false;
                }

                if (_deviceCallbackToken != 0)
                {
                    ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)vtbl[9])(_gameInput, _deviceCallbackToken);
                    _deviceCallbackToken = 0;
                }
            }

            _devicesByPtr.Clear();

            foreach (var pair in _devices)
            {
                var ptr = pair.Value.DevicePtr;
                pair.Value.DevicePtr = IntPtr.Zero;
                pair.Value.ClearQueue();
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

            _readingCallback = null;
            _deviceCallback = null;
        }
    }

    private sealed class TrackedDevice(IntPtr devicePtr, DeviceDescriptor descriptor)
    {
        private readonly Queue<DeviceCaptureFrame> _eventQueue = new();
        private readonly object _queueGate = new();

        public IntPtr DevicePtr { get; set; } = devicePtr;

        public DeviceDescriptor Descriptor { get; set; } = descriptor;

        public bool IsConnected { get; set; } = true;

        public ulong LastReadingTimestamp { get; set; }

        public int ConsecutiveErrors { get; set; }

        public GamepadState LastState { get; set; } = GamepadState.Neutral;

        public CaptureMetricsTracker Metrics { get; } = new();

        public bool EnqueueEvent(DeviceCaptureFrame frame)
        {
            lock (_queueGate)
            {
                var dropped = false;
                if (_eventQueue.Count >= MaxQueuedEventsPerDevice)
                {
                    _eventQueue.Dequeue();
                    dropped = true;
                }

                _eventQueue.Enqueue(frame);
                return !dropped;
            }
        }

        public int DrainEventsInto(List<DeviceCaptureFrame> destination)
        {
            lock (_queueGate)
            {
                var count = _eventQueue.Count;
                while (_eventQueue.Count > 0)
                {
                    destination.Add(_eventQueue.Dequeue());
                }

                return count;
            }
        }

        public void ClearQueue()
        {
            lock (_queueGate)
            {
                _eventQueue.Clear();
            }
        }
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
