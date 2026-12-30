using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public interface IGameInputNativeBackend
{
    bool IsSupported { get; }

    int Initialize(out IntPtr gameInput);

    void SetFocusPolicy(IntPtr gameInput);

    int RegisterDeviceCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token);

    int RegisterReadingCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token);

    void UnregisterCallback(IntPtr gameInput, ulong token);

    void AddRef(IntPtr comObject);

    void Release(IntPtr comObject);

    int GetCurrentReading(IntPtr gameInput, uint kindMask, IntPtr devicePtr, out IntPtr reading);

    bool TryReadGamepadState(IntPtr reading, out GamepadState state, out ulong timestamp);

    IntPtr GetReadingDevice(IntPtr reading);

    DeviceDescriptor BuildBasicDescriptor(IntPtr device, out int deviceFamily);

    string ReadDevicePnpPath(IntPtr device);
}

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
    private readonly IGameInputNativeBackend _backend;
    private readonly GameInputDeviceRegistry _registry;
    private DeviceCallbackDelegate? _deviceCallback;
    private ReadingCallbackDelegate? _readingCallback;
    private int _lastInitializeHResult;

    public GameInputV4PhysicalCaptureSource(
        Win32PnPDeviceEnumerator pnpEnumerator,
        IGameInputNativeBackend? nativeBackend = null)
    {
        _pnpEnumerator = pnpEnumerator;
        _backend = nativeBackend ?? new WindowsGameInputNativeBackend();
        _registry = new GameInputDeviceRegistry(
            _backend.AddRef,
            _backend.Release,
            (instanceId, pnpPath) => _pnpEnumerator.BuildDescriptor(instanceId, pnpPath));
    }

    public event Action? FrameAvailable;

    public bool IsRuntimeAvailable => _registry.IsRuntimeAvailable;

    public bool IsReadingCallbackActive => _registry.IsReadingCallbackActive;

    public bool HasRetainedNativeResources => _registry.HasRetainedNativeResources;

    public bool HasUnregisteredCallbacksRemaining => _registry.HasUnregisteredCallbacksRemaining;

    public IReadOnlyList<string> CleanupErrors => _registry.CleanupErrors;

    public int LastInitializeHResult => Volatile.Read(ref _lastInitializeHResult);

    public int DisconnectCount => _registry.DisconnectCount;

    public int ReconnectCount => _registry.ReconnectCount;

    public long DroppedEventCount => _registry.DroppedEventCount;

    public long CallbackReadingCount => _registry.CallbackReadingCount;

    public CaptureTimingMetrics GetChangeMetrics() => _registry.GetChangeMetrics();

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) => _registry.GetDeviceMetrics(instanceId);

    public IReadOnlyList<DeviceDescriptor> GetConnectedDescriptorsSnapshot() =>
        _registry.GetConnectedDescriptorsSnapshot();

    public void EnsureInitialized()
    {
        if (!_backend.IsSupported || !_registry.TryBeginInitialize())
        {
            return;
        }

        var gi = IntPtr.Zero;
        ulong deviceToken = 0;
        ulong readingToken = 0;
        var committed = false;

        try
        {
            var hr = _backend.Initialize(out gi);
            Volatile.Write(ref _lastInitializeHResult, hr);
            if (hr != 0 || gi == IntPtr.Zero)
            {
                return;
            }

            _backend.SetFocusPolicy(gi);

            _deviceCallback = OnDeviceEvent;
            var deviceCbPtr = Marshal.GetFunctionPointerForDelegate(_deviceCallback);
            hr = _backend.RegisterDeviceCallback(gi, GameInputKindMask, deviceCbPtr, out deviceToken);
            if (hr != 0)
            {
                Volatile.Write(ref _lastInitializeHResult, hr);
                deviceToken = 0;
                return;
            }

            _readingCallback = OnReadingEvent;
            var readingCbPtr = Marshal.GetFunctionPointerForDelegate(_readingCallback);
            var readHr = _backend.RegisterReadingCallback(gi, GameInputKindGamepad, readingCbPtr, out readingToken);
            if (readHr != 0)
            {
                readingToken = 0;
            }

            committed = _registry.TryCommitInitialization(gi, deviceToken, readingToken);
        }
        catch (DllNotFoundException)
        {
            Volatile.Write(ref _lastInitializeHResult, unchecked((int)0x8007007E));
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _lastInitializeHResult, unchecked((int)0x8007007F));
        }
        finally
        {
            if (!committed)
            {
                CleanupAbortedInitialization(gi, ref deviceToken, ref readingToken);
            }
        }
    }

    public bool TryRecoverRetainedResources() =>
        _registry.TryRecoverRetainedResources(
            _backend.UnregisterCallback,
            () =>
            {
                _readingCallback = null;
                _deviceCallback = null;
            });

    private void CleanupAbortedInitialization(IntPtr gi, ref ulong deviceToken, ref ulong readingToken)
    {
        var errors = new List<string>();
        var remainingReading = readingToken;
        var remainingDevice = deviceToken;
        var retainedGi = IntPtr.Zero;

        try
        {
            if (gi != IntPtr.Zero)
            {
                if (remainingReading != 0)
                {
                    try
                    {
                        _backend.UnregisterCallback(gi, remainingReading);
                        remainingReading = 0;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Abort unregister reading callback {remainingReading} failed: {ex.Message}");
                    }
                }

                if (remainingDevice != 0)
                {
                    try
                    {
                        _backend.UnregisterCallback(gi, remainingDevice);
                        remainingDevice = 0;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Abort unregister device callback {remainingDevice} failed: {ex.Message}");
                    }
                }

                if (remainingReading == 0 && remainingDevice == 0)
                {
                    try
                    {
                        _backend.Release(gi);
                    }
                    catch (Exception ex)
                    {
                        retainedGi = gi;
                        errors.Add($"Abort release GameInput 0x{gi:X} failed: {ex.Message}");
                    }
                }
                else
                {
                    retainedGi = gi;
                }
            }

            if (retainedGi != IntPtr.Zero || remainingDevice != 0 || remainingReading != 0 || errors.Count > 0)
            {
                _registry.RecordRetainedNativeResources(retainedGi, remainingDevice, remainingReading, errors);
            }

            if (remainingReading == 0)
            {
                _readingCallback = null;
            }

            if (remainingDevice == 0)
            {
                _deviceCallback = null;
            }

            readingToken = remainingReading;
            deviceToken = remainingDevice;
        }
        finally
        {
            _registry.CompleteAbortedInitialization();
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

                    var drainedCount = _registry.DrainCurrentGenerationEvents(tracked, snapshot.ConnectionGeneration, frames);
                    if (drainedCount > 0)
                    {
                        continue;
                    }

                    var hr = _backend.GetCurrentReading(gameInput, GameInputKindGamepad, snapshot.DevicePtr, out var reading);
                    if (hr == 0 && reading != IntPtr.Zero)
                    {
                        try
                        {
                            if (_backend.TryReadGamepadState(reading, out var mapped, out var ts))
                            {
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
                            _backend.Release(reading);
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
            _backend.Release(gameInput);
        }
    }

    private void OnReadingEvent(ulong token, IntPtr context, IntPtr reading)
    {
        if (_registry.IsDisposed || reading == IntPtr.Zero || !_backend.IsSupported)
        {
            return;
        }

        IntPtr device = IntPtr.Zero;
        try
        {
            device = _backend.GetReadingDevice(reading);
            if (device == IntPtr.Zero)
            {
                return;
            }

            if (!_backend.TryReadGamepadState(reading, out var mapped, out var ts))
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            if (_registry.TryEnqueueReadingFromCallback(device, ts, now, mapped))
            {
                FrameAvailable?.Invoke();
            }
        }
        finally
        {
            if (device != IntPtr.Zero)
            {
                _backend.Release(device);
            }
        }
    }

    private void OnDeviceEvent(ulong token, IntPtr context, int deviceEvent, IntPtr device)
    {
        if (_registry.IsDisposed || device == IntPtr.Zero || !_backend.IsSupported)
        {
            return;
        }

        if (deviceEvent == GameInputDeviceEventDisconnected)
        {
            var pnpPath = _backend.ReadDevicePnpPath(device);
            var fallbackId = string.IsNullOrWhiteSpace(pnpPath) ? null : GameInputStateMapper.ExtractInstanceIdFromPnpPath(pnpPath);
            if (_registry.OnDeviceDisconnected(device, fallbackId))
            {
                FrameAvailable?.Invoke();
            }

            return;
        }

        if (deviceEvent == GameInputDeviceEventConnected)
        {
            var basicDescriptor = _backend.BuildBasicDescriptor(device, out var family);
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

    public void Dispose()
    {
        _registry.DisposePhased(
            _backend.UnregisterCallback,
            () =>
            {
                _readingCallback = null;
                _deviceCallback = null;
            });
    }

    private sealed unsafe class WindowsGameInputNativeBackend : IGameInputNativeBackend
    {
        public bool IsSupported => OperatingSystem.IsWindows();

        public int Initialize(out IntPtr gameInput)
        {
            var riid = IidIGameInputV4;
            return GameInputInitialize(ref riid, out gameInput);
        }

        public void SetFocusPolicy(IntPtr gameInput)
        {
            var vtbl = *(void***)gameInput;
            ((delegate* unmanaged[Stdcall]<IntPtr, byte, void>)vtbl[13])(gameInput, 1);
        }

        public int RegisterDeviceCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token)
        {
            var vtbl = *(void***)gameInput;
            ulong localToken = 0;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[8])(
                gameInput,
                IntPtr.Zero,
                kindMask,
                IntPtr.Zero,
                callbackPtr,
                &localToken);
            token = localToken;
            return hr;
        }

        public int RegisterReadingCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token)
        {
            var vtbl = *(void***)gameInput;
            ulong localToken = 0;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)vtbl[7])(
                gameInput,
                IntPtr.Zero,
                kindMask,
                IntPtr.Zero,
                callbackPtr,
                &localToken);
            token = localToken;
            return hr;
        }

        public void UnregisterCallback(IntPtr gameInput, ulong token)
        {
            var vtbl = *(void***)gameInput;
            ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)vtbl[9])(gameInput, token);
        }

        public void AddRef(IntPtr comObject)
        {
            var vtbl = *(void***)comObject;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[1])(comObject);
        }

        public void Release(IntPtr comObject)
        {
            var vtbl = *(void***)comObject;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2])(comObject);
        }

        public int GetCurrentReading(IntPtr gameInput, uint kindMask, IntPtr devicePtr, out IntPtr reading)
        {
            var vtbl = *(void***)gameInput;
            IntPtr localReading = IntPtr.Zero;
            var hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)vtbl[4])(
                gameInput,
                kindMask,
                devicePtr,
                &localReading);
            reading = localReading;
            return hr;
        }

        public bool TryReadGamepadState(IntPtr reading, out GamepadState state, out ulong timestamp)
        {
            var rv = *(void***)reading;
            GameInputGamepadState gs = default;
            if (((delegate* unmanaged[Stdcall]<IntPtr, GameInputGamepadState*, byte>)rv[18])(reading, &gs) == 0)
            {
                state = GamepadState.Neutral;
                timestamp = 0;
                return false;
            }

            timestamp = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)rv[4])(reading);
            state = GameInputStateMapper.ToGamepadState(
                gs.Buttons,
                gs.LeftTrigger,
                gs.RightTrigger,
                gs.LeftThumbstickX,
                gs.LeftThumbstickY,
                gs.RightThumbstickX,
                gs.RightThumbstickY);
            return true;
        }

        public IntPtr GetReadingDevice(IntPtr reading)
        {
            var rv = *(void***)reading;
            IntPtr device = IntPtr.Zero;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)rv[5])(reading, &device);
            return device;
        }

        public DeviceDescriptor BuildBasicDescriptor(IntPtr device, out int deviceFamily)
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

        public string ReadDevicePnpPath(IntPtr device)
        {
            var dv = *(void***)device;
            return ReadUtf8String(dv[19], device, 512);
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
