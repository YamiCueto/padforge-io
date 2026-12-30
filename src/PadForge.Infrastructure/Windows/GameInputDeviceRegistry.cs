using System.Collections.Concurrent;
using System.Diagnostics;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed class GameInputDeviceRegistry
{
    public const int MaxQueuedEventsPerDevice = 256;
    public const int PersistentErrorThreshold = 3;

    private readonly Action<IntPtr> _addRef;
    private readonly Action<IntPtr> _release;
    private readonly Func<string, string, DeviceDescriptor?>? _pnpEnricher;
    private readonly long _errorExpiryTicks;
    private readonly long _readingNotFoundExpiryTicks;
    private readonly ConcurrentDictionary<string, TrackedEntry> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<IntPtr, TrackedEntry> _devicesByPtr = new();
    private readonly object _lifecycleGate = new();
    private readonly ManualResetEventSlim _initCompleted = new(true);
    private readonly ManualResetEventSlim _disposeCompleted = new(false);
    private readonly CaptureMetricsTracker _changeMetrics = new();
    private readonly List<IntPtr> _retainedDevicePointers = [];
    private readonly List<string> _cleanupErrors = [];
    private LifecycleState _lifecycleState = LifecycleState.Uninitialized;
    private int _disposed;
    private int _isRuntimeAvailable;
    private int _isReadingCallbackActive;
    private int _disconnectCount;
    private int _reconnectCount;
    private long _droppedEvents;
    private long _callbackReadingCount;
    private IntPtr _gameInput;
    private ulong _deviceCallbackToken;
    private ulong _readingCallbackToken;
    private IntPtr _retainedGameInput;
    private ulong _retainedDeviceToken;
    private ulong _retainedReadingToken;

    public GameInputDeviceRegistry(
        Action<IntPtr> addRef,
        Action<IntPtr> release,
        Func<string, string, DeviceDescriptor?>? pnpEnricher = null,
        TimeSpan? errorExpiryDuration = null,
        TimeSpan? readingNotFoundExpiryDuration = null)
    {
        _addRef = addRef;
        _release = release;
        _pnpEnricher = pnpEnricher;
        var expiry = errorExpiryDuration ?? TimeSpan.FromMilliseconds(250);
        _errorExpiryTicks = Math.Max(1L, (long)(expiry.TotalSeconds * Stopwatch.Frequency));
        var notFoundExpiry = readingNotFoundExpiryDuration ?? TimeSpan.FromMilliseconds(500);
        _readingNotFoundExpiryTicks = Math.Max(1L, (long)(notFoundExpiry.TotalSeconds * Stopwatch.Frequency));
    }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public bool IsRuntimeAvailable => Volatile.Read(ref _isRuntimeAvailable) != 0;

    public bool IsReadingCallbackActive => Volatile.Read(ref _isReadingCallbackActive) != 0;

    public bool HasRetainedNativeResources
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _retainedGameInput != IntPtr.Zero
                    || _retainedDeviceToken != 0
                    || _retainedReadingToken != 0
                    || _retainedDevicePointers.Count > 0;
            }
        }
    }

    public bool HasUnregisteredCallbacksRemaining
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _retainedDeviceToken != 0 || _retainedReadingToken != 0;
            }
        }
    }

    public IReadOnlyList<string> CleanupErrors
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _cleanupErrors.ToArray();
            }
        }
    }

    public int DisconnectCount => Volatile.Read(ref _disconnectCount);

    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    public long DroppedEventCount => Volatile.Read(ref _droppedEvents);

    public long CallbackReadingCount => Volatile.Read(ref _callbackReadingCount);

    public int DeviceCount => _devices.Count;

    public CaptureTimingMetrics GetChangeMetrics() => _changeMetrics.GetSnapshot();

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) =>
        _devices.TryGetValue(instanceId, out var dev) ? dev.Metrics.GetSnapshot() : CaptureTimingMetrics.Empty;

    public IReadOnlyList<TrackedEntry> GetEntriesSnapshot() => _devices.Values.ToArray();

    public IReadOnlyList<DeviceDescriptor> GetConnectedDescriptorsSnapshot()
    {
        var result = new List<DeviceDescriptor>();
        foreach (var entry in _devices.Values)
        {
            lock (entry.StateGate)
            {
                if (entry.IsConnected)
                {
                    result.Add(entry.Descriptor);
                }
            }
        }

        return result;
    }

    public bool TryBeginInitialize()
    {
        lock (_lifecycleGate)
        {
            if (_lifecycleState != LifecycleState.Uninitialized)
            {
                return false;
            }

            _lifecycleState = LifecycleState.Initializing;
            _initCompleted.Reset();
            return true;
        }
    }

    public bool TryCommitInitialization(IntPtr gameInput, ulong deviceToken, ulong readingToken)
    {
        lock (_lifecycleGate)
        {
            if (_lifecycleState != LifecycleState.Initializing)
            {
                return false;
            }

            _gameInput = gameInput;
            _deviceCallbackToken = deviceToken;
            _readingCallbackToken = readingToken;
            _lifecycleState = LifecycleState.Initialized;
            Volatile.Write(ref _isReadingCallbackActive, readingToken != 0 ? 1 : 0);
            Volatile.Write(ref _isRuntimeAvailable, 1);
            _initCompleted.Set();
            return true;
        }
    }

    public void RecordRetainedNativeResources(
        IntPtr gameInput,
        ulong deviceToken,
        ulong readingToken,
        IEnumerable<string> errors)
    {
        lock (_lifecycleGate)
        {
            if (gameInput != IntPtr.Zero)
            {
                _retainedGameInput = gameInput;
            }

            if (deviceToken != 0)
            {
                _retainedDeviceToken = deviceToken;
            }

            if (readingToken != 0)
            {
                _retainedReadingToken = readingToken;
            }

            _cleanupErrors.AddRange(errors);
            if (_lifecycleState == LifecycleState.Disposed && HasRetainedLocked())
            {
                _lifecycleState = LifecycleState.DisposeFaulted;
            }
        }
    }

    public void CompleteAbortedInitialization()
    {
        lock (_lifecycleGate)
        {
            Volatile.Write(ref _isReadingCallbackActive, 0);
            Volatile.Write(ref _isRuntimeAvailable, 0);
            if (_lifecycleState == LifecycleState.Initializing)
            {
                _lifecycleState = LifecycleState.Uninitialized;
            }

            _initCompleted.Set();
        }
    }

    public void SetRuntimeHandles(IntPtr gameInput, ulong deviceToken, ulong readingToken)
    {
        lock (_lifecycleGate)
        {
            if (_lifecycleState is LifecycleState.Disposing or LifecycleState.Disposed or LifecycleState.DisposeFaulted)
            {
                return;
            }

            _gameInput = gameInput;
            _deviceCallbackToken = deviceToken;
            _readingCallbackToken = readingToken;
            _lifecycleState = LifecycleState.Initialized;
            Volatile.Write(ref _isReadingCallbackActive, readingToken != 0 ? 1 : 0);
            Volatile.Write(ref _isRuntimeAvailable, 1);
            _initCompleted.Set();
        }
    }

    public IntPtr TryAcquireGameInput()
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0 || _gameInput == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            _addRef(_gameInput);
            return _gameInput;
        }
    }

    public bool OnDeviceConnected(IntPtr devicePtr, DeviceDescriptor basicDescriptor, bool isVirtual)
    {
        if (IsDisposed || devicePtr == IntPtr.Zero || string.IsNullOrWhiteSpace(basicDescriptor.InstanceId))
        {
            return false;
        }

        IntPtr pointerToRelease = IntPtr.Zero;
        var key = basicDescriptor.InstanceId;
        var needsPnP = !isVirtual && !string.IsNullOrWhiteSpace(key);

        lock (_lifecycleGate)
        {
            if (_disposed != 0)
            {
                return false;
            }

            _addRef(devicePtr);
            if (_devices.TryGetValue(key, out var existing))
            {
                lock (existing.StateGate)
                {
                    var oldPtr = existing.DevicePtr;
                    if (oldPtr != IntPtr.Zero && oldPtr != devicePtr)
                    {
                        _devicesByPtr.TryRemove(oldPtr, out _);
                        pointerToRelease = oldPtr;
                    }
                    else if (oldPtr == devicePtr)
                    {
                        pointerToRelease = devicePtr;
                    }

                    existing.DevicePtr = devicePtr;
                    existing.Descriptor = basicDescriptor;
                    existing.IsConnected = true;
                    existing.ConnectionGeneration++;
                    existing.LastReadingTimestamp = 0;
                    existing.ConsecutiveErrors = 0;
                    existing.ConsecutiveErrorSinceTick = 0;
                    existing.ReadingNotFoundSinceTick = 0;
                    existing.LastState = GamepadState.Neutral;
                    existing.NeedsPnPEnrichment = needsPnP;
                    existing.ClearQueue();
                }

                _devicesByPtr[devicePtr] = existing;
                Interlocked.Increment(ref _reconnectCount);
            }
            else
            {
                var created = new TrackedEntry(devicePtr, basicDescriptor, needsPnP);
                _devices[key] = created;
                _devicesByPtr[devicePtr] = created;
            }
        }

        if (pointerToRelease != IntPtr.Zero)
        {
            _release(pointerToRelease);
        }

        return true;
    }

    public bool OnDeviceDisconnected(IntPtr devicePtr, string? instanceIdFallback = null)
    {
        if (IsDisposed)
        {
            return false;
        }

        lock (_lifecycleGate)
        {
            if (_disposed != 0)
            {
                return false;
            }

            TrackedEntry? existing = null;
            if (devicePtr != IntPtr.Zero)
            {
                _devicesByPtr.TryGetValue(devicePtr, out existing);
            }

            if (existing is null && !string.IsNullOrWhiteSpace(instanceIdFallback))
            {
                _devices.TryGetValue(instanceIdFallback, out existing);
            }

            if (existing is null)
            {
                return false;
            }

            lock (existing.StateGate)
            {
                if (!existing.IsConnected)
                {
                    return false;
                }

                if (devicePtr != IntPtr.Zero && existing.DevicePtr != devicePtr)
                {
                    return false;
                }

                if (devicePtr != IntPtr.Zero)
                {
                    _devicesByPtr.TryRemove(devicePtr, out _);
                }

                existing.IsConnected = false;
                existing.ConnectionGeneration++;
                existing.LastState = GamepadState.Neutral;
                existing.LastReadingTimestamp = 0;
                existing.ConsecutiveErrors = 0;
                existing.ConsecutiveErrorSinceTick = 0;
                existing.ReadingNotFoundSinceTick = 0;
                existing.NeedsPnPEnrichment = false;
                existing.ClearQueue();
            }

            Interlocked.Increment(ref _disconnectCount);
            return true;
        }
    }

    public bool TryEnqueueReadingFromCallback(
        IntPtr devicePtr,
        ulong readingTimestamp,
        long nowTicks,
        GamepadState mapped)
    {
        if (IsDisposed || devicePtr == IntPtr.Zero || !_devicesByPtr.TryGetValue(devicePtr, out var tracked))
        {
            return false;
        }

        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.DevicePtr != devicePtr || tracked.NeedsPnPEnrichment)
            {
                return false;
            }

            if (readingTimestamp != 0 && readingTimestamp < tracked.LastReadingTimestamp)
            {
                return false;
            }

            var wasInError = tracked.ConsecutiveErrors > 0 || tracked.ReadingNotFoundSinceTick > 0;
            tracked.ConsecutiveErrors = 0;
            tracked.ConsecutiveErrorSinceTick = 0;
            tracked.ReadingNotFoundSinceTick = 0;
            tracked.LastReadingTimestamp = readingTimestamp;
            tracked.LastState = mapped;

            var status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Valid;
            var frame = new DeviceCaptureFrame(
                tracked.Descriptor,
                mapped,
                true,
                nowTicks,
                status,
                ConnectionGeneration: tracked.ConnectionGeneration);

            if (!tracked.EnqueueEvent(frame))
            {
                Interlocked.Increment(ref _droppedEvents);
            }
        }

        tracked.Metrics.RecordSample(nowTicks);
        _changeMetrics.RecordSample(nowTicks);
        Interlocked.Increment(ref _callbackReadingCount);
        return true;
    }

    public bool TryAcquireForRead(TrackedEntry tracked, out ReadSnapshot snapshot)
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0 || tracked.DevicePtr == IntPtr.Zero)
            {
                snapshot = default;
                return false;
            }

            lock (tracked.StateGate)
            {
                if (!tracked.IsConnected)
                {
                    snapshot = default;
                    return false;
                }

                _addRef(tracked.DevicePtr);
                snapshot = new ReadSnapshot(
                    tracked.DevicePtr,
                    tracked.ConnectionGeneration,
                    tracked.Descriptor,
                    tracked.NeedsPnPEnrichment);
                return true;
            }
        }
    }

    public void ReleaseAcquiredDevice(IntPtr devicePtr)
    {
        if (devicePtr != IntPtr.Zero)
        {
            _release(devicePtr);
        }
    }

    public void EnsurePnPEnriched(TrackedEntry tracked, ref ReadSnapshot snapshot)
    {
        if (!snapshot.NeedsPnPEnrichment)
        {
            return;
        }

        if (_pnpEnricher is null)
        {
            lock (tracked.StateGate)
            {
                if (tracked.IsConnected && tracked.ConnectionGeneration == snapshot.ConnectionGeneration)
                {
                    tracked.NeedsPnPEnrichment = false;
                    snapshot = snapshot with { NeedsPnPEnrichment = false };
                }
            }

            return;
        }

        var basic = snapshot.Descriptor;
        var enriched = _pnpEnricher(basic.InstanceId, basic.DevicePath);
        var resolved = enriched is null
            ? basic
            : enriched with
            {
                VendorId = string.IsNullOrWhiteSpace(enriched.VendorId) ? basic.VendorId : enriched.VendorId,
                ProductId = string.IsNullOrWhiteSpace(enriched.ProductId) ? basic.ProductId : enriched.ProductId,
                BusReportedDescription = string.IsNullOrWhiteSpace(basic.BusReportedDescription) ? enriched.BusReportedDescription : basic.BusReportedDescription,
                ContainerId = string.IsNullOrWhiteSpace(enriched.ContainerId) ? basic.ContainerId : enriched.ContainerId,
                XInputSlotHint = basic.XInputSlotHint ?? enriched.XInputSlotHint
            };

        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.ConnectionGeneration != snapshot.ConnectionGeneration)
            {
                return;
            }

            tracked.Descriptor = resolved;
            tracked.NeedsPnPEnrichment = false;
            snapshot = snapshot with { Descriptor = resolved, NeedsPnPEnrichment = false };
        }
    }

    public int DrainCurrentGenerationEvents(TrackedEntry tracked, long expectedGeneration, List<DeviceCaptureFrame> destination)
    {
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.NeedsPnPEnrichment || tracked.ConnectionGeneration != expectedGeneration)
            {
                return 0;
            }

            return tracked.DrainEventsForGeneration(expectedGeneration, destination);
        }
    }

    public bool TryCommitReading(
        TrackedEntry tracked,
        long expectedGeneration,
        ulong readingTimestamp,
        long nowTicks,
        GamepadState mapped,
        out DeviceCaptureFrame frame)
    {
        var recordSample = false;
        DeviceDescriptor descriptor;

        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.ConnectionGeneration != expectedGeneration)
            {
                frame = null!;
                return false;
            }

            if (readingTimestamp != 0 && readingTimestamp < tracked.LastReadingTimestamp)
            {
                frame = null!;
                return false;
            }

            var wasInError = tracked.ConsecutiveErrors > 0 || tracked.ReadingNotFoundSinceTick > 0;
            tracked.ConsecutiveErrors = 0;
            tracked.ConsecutiveErrorSinceTick = 0;
            tracked.ReadingNotFoundSinceTick = 0;

            CaptureReadStatus status;
            if (readingTimestamp != tracked.LastReadingTimestamp)
            {
                tracked.LastReadingTimestamp = readingTimestamp;
                recordSample = true;
                status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Valid;
            }
            else
            {
                status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Idle;
            }

            tracked.LastState = mapped;
            descriptor = tracked.Descriptor;
            frame = new DeviceCaptureFrame(descriptor, mapped, true, nowTicks, status, ConnectionGeneration: expectedGeneration);
        }

        if (recordSample)
        {
            tracked.Metrics.RecordSample(nowTicks);
            _changeMetrics.RecordSample(nowTicks);
        }

        return true;
    }

    public bool TryMarkDisconnectedFromRead(
        TrackedEntry tracked,
        long expectedGeneration,
        long nowTicks,
        int hResult,
        out DeviceCaptureFrame frame)
    {
        lock (_lifecycleGate)
        {
            lock (tracked.StateGate)
            {
                if (!tracked.IsConnected || tracked.ConnectionGeneration != expectedGeneration)
                {
                    frame = null!;
                    return false;
                }

                if (tracked.DevicePtr != IntPtr.Zero)
                {
                    _devicesByPtr.TryRemove(tracked.DevicePtr, out _);
                }

                tracked.IsConnected = false;
                tracked.ConnectionGeneration++;
                tracked.LastState = GamepadState.Neutral;
                tracked.LastReadingTimestamp = 0;
                tracked.ConsecutiveErrors = 0;
                tracked.ConsecutiveErrorSinceTick = 0;
                tracked.ReadingNotFoundSinceTick = 0;
                tracked.NeedsPnPEnrichment = false;
                tracked.ClearQueue();
                frame = new DeviceCaptureFrame(
                    tracked.Descriptor,
                    GamepadState.Neutral,
                    false,
                    nowTicks,
                    CaptureReadStatus.Disconnected,
                    $"GameInput disconnected (0x{hResult:X8}).",
                    hResult,
                    tracked.ConnectionGeneration);
                return true;
            }
        }
    }

    public bool TryHandleReadingNotFound(
        TrackedEntry tracked,
        long expectedGeneration,
        long nowTicks,
        out DeviceCaptureFrame frame)
    {
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.ConnectionGeneration != expectedGeneration)
            {
                frame = null!;
                return false;
            }

            if (tracked.ReadingNotFoundSinceTick == 0)
            {
                tracked.ReadingNotFoundSinceTick = nowTicks;
            }

            var errorExpired = tracked.ConsecutiveErrors > 0
                && (tracked.ConsecutiveErrors >= PersistentErrorThreshold
                    || (tracked.ConsecutiveErrorSinceTick > 0 && nowTicks - tracked.ConsecutiveErrorSinceTick >= _errorExpiryTicks));

            var heldExpiredByNotFound = tracked.LastState != GamepadState.Neutral
                && nowTicks - tracked.ReadingNotFoundSinceTick >= _readingNotFoundExpiryTicks;

            if (errorExpired || heldExpiredByNotFound)
            {
                tracked.LastState = GamepadState.Neutral;
                frame = new DeviceCaptureFrame(
                    tracked.Descriptor,
                    GamepadState.Neutral,
                    true,
                    nowTicks,
                    CaptureReadStatus.PersistentError,
                    errorExpired
                        ? "Read error expired without valid reading."
                        : "ReadingNotFound persisted beyond safe expiry.",
                    0,
                    expectedGeneration);
                return true;
            }

            frame = new DeviceCaptureFrame(
                tracked.Descriptor,
                tracked.LastState,
                true,
                nowTicks,
                CaptureReadStatus.Idle,
                ConnectionGeneration: expectedGeneration);
            return true;
        }
    }

    public bool TryHandleReadFailure(
        TrackedEntry tracked,
        long expectedGeneration,
        long nowTicks,
        int hResult,
        string message,
        out DeviceCaptureFrame frame)
    {
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.ConnectionGeneration != expectedGeneration)
            {
                frame = null!;
                return false;
            }

            if (tracked.ConsecutiveErrors == 0)
            {
                tracked.ConsecutiveErrorSinceTick = nowTicks;
            }

            tracked.ConsecutiveErrors++;
            var expired = tracked.ConsecutiveErrorSinceTick > 0 && nowTicks - tracked.ConsecutiveErrorSinceTick >= _errorExpiryTicks;
            if (tracked.ConsecutiveErrors >= PersistentErrorThreshold || expired)
            {
                tracked.LastState = GamepadState.Neutral;
                frame = new DeviceCaptureFrame(
                    tracked.Descriptor,
                    GamepadState.Neutral,
                    true,
                    nowTicks,
                    CaptureReadStatus.PersistentError,
                    message,
                    hResult,
                    expectedGeneration);
                return true;
            }

            frame = new DeviceCaptureFrame(
                tracked.Descriptor,
                tracked.LastState,
                true,
                nowTicks,
                CaptureReadStatus.TransientError,
                message,
                hResult,
                expectedGeneration);
            return true;
        }
    }

    public DeviceCaptureFrame CreateDisconnectedFrame(TrackedEntry tracked, long nowTicks)
    {
        lock (tracked.StateGate)
        {
            return new DeviceCaptureFrame(
                tracked.Descriptor,
                GamepadState.Neutral,
                false,
                nowTicks,
                CaptureReadStatus.Disconnected,
                ConnectionGeneration: tracked.ConnectionGeneration);
        }
    }

    public ShutdownPhase1 BeginShutdown()
    {
        lock (_lifecycleGate)
        {
            if (_lifecycleState is LifecycleState.Disposed or LifecycleState.DisposeFaulted)
            {
                return new ShutdownPhase1(false, false, false, IntPtr.Zero, 0, 0);
            }

            if (_lifecycleState == LifecycleState.Disposing)
            {
                return new ShutdownPhase1(false, true, false, IntPtr.Zero, 0, 0);
            }

            var wasInitializing = _lifecycleState == LifecycleState.Initializing;
            _lifecycleState = LifecycleState.Disposing;
            Volatile.Write(ref _disposed, 1);
            Volatile.Write(ref _isReadingCallbackActive, 0);
            Volatile.Write(ref _isRuntimeAvailable, 0);
            var gi = _gameInput;
            var readingToken = _readingCallbackToken;
            var deviceToken = _deviceCallbackToken;
            _readingCallbackToken = 0;
            _deviceCallbackToken = 0;
            _gameInput = IntPtr.Zero;
            return new ShutdownPhase1(true, false, wasInitializing, gi, readingToken, deviceToken);
        }
    }

    public void CompleteShutdown(IntPtr gameInputToRelease)
    {
        var pointersToRelease = new List<IntPtr>();
        lock (_lifecycleGate)
        {
            _devicesByPtr.Clear();
            foreach (var pair in _devices)
            {
                var entry = pair.Value;
                lock (entry.StateGate)
                {
                    if (entry.DevicePtr != IntPtr.Zero)
                    {
                        pointersToRelease.Add(entry.DevicePtr);
                        entry.DevicePtr = IntPtr.Zero;
                    }

                    entry.IsConnected = false;
                    entry.ConnectionGeneration++;
                    entry.ClearQueue();
                }
            }

            _devices.Clear();
        }

        foreach (var ptr in pointersToRelease)
        {
            try
            {
                _release(ptr);
            }
            catch (Exception ex)
            {
                lock (_lifecycleGate)
                {
                    _retainedDevicePointers.Add(ptr);
                    _cleanupErrors.Add($"Release device 0x{ptr:X} failed: {ex.Message}");
                }
            }
        }

        if (gameInputToRelease != IntPtr.Zero)
        {
            try
            {
                _release(gameInputToRelease);
            }
            catch (Exception ex)
            {
                lock (_lifecycleGate)
                {
                    _retainedGameInput = gameInputToRelease;
                    _cleanupErrors.Add($"Release GameInput 0x{gameInputToRelease:X} failed: {ex.Message}");
                }
            }
        }
    }

    public void DisposePhased(Action<IntPtr, ulong> unregisterCallback, Action? onBeforeClearDelegates = null)
    {
        var phase1 = BeginShutdown();
        if (phase1.WaitForExistingDispose)
        {
            _disposeCompleted.Wait();
            return;
        }

        if (!phase1.ShouldDispose)
        {
            return;
        }

        var remainingReadingToken = phase1.ReadingCallbackToken;
        var remainingDeviceToken = phase1.DeviceCallbackToken;
        var gameInputToRelease = phase1.GameInputPtr;
        var canReleaseGameInput = true;

        try
        {
            if (phase1.WasInitializing)
            {
                _initCompleted.Wait();
            }

            if (phase1.GameInputPtr != IntPtr.Zero)
            {
                if (remainingReadingToken != 0)
                {
                    try
                    {
                        unregisterCallback(phase1.GameInputPtr, remainingReadingToken);
                        remainingReadingToken = 0;
                    }
                    catch (Exception ex)
                    {
                        canReleaseGameInput = false;
                        lock (_lifecycleGate)
                        {
                            _retainedGameInput = phase1.GameInputPtr;
                            _retainedReadingToken = remainingReadingToken;
                            _cleanupErrors.Add($"Unregister reading callback {remainingReadingToken} failed: {ex.Message}");
                        }
                    }
                }

                if (remainingDeviceToken != 0)
                {
                    try
                    {
                        unregisterCallback(phase1.GameInputPtr, remainingDeviceToken);
                        remainingDeviceToken = 0;
                    }
                    catch (Exception ex)
                    {
                        canReleaseGameInput = false;
                        lock (_lifecycleGate)
                        {
                            _retainedGameInput = phase1.GameInputPtr;
                            _retainedDeviceToken = remainingDeviceToken;
                            _cleanupErrors.Add($"Unregister device callback {remainingDeviceToken} failed: {ex.Message}");
                        }
                    }
                }
            }

            CompleteShutdown(canReleaseGameInput ? gameInputToRelease : IntPtr.Zero);

            bool shouldClearDelegates;
            lock (_lifecycleGate)
            {
                shouldClearDelegates = _retainedDeviceToken == 0 && _retainedReadingToken == 0;
            }

            if (shouldClearDelegates)
            {
                onBeforeClearDelegates?.Invoke();
            }
        }
        finally
        {
            lock (_lifecycleGate)
            {
                _lifecycleState = HasRetainedLocked() ? LifecycleState.DisposeFaulted : LifecycleState.Disposed;
                _disposeCompleted.Set();
            }
        }
    }

    public bool TryRecoverRetainedResources(Action<IntPtr, ulong> unregisterCallback, Action? onBeforeClearDelegates = null)
    {
        IntPtr gi;
        ulong deviceToken;
        ulong readingToken;
        List<IntPtr> devicePtrs;

        lock (_lifecycleGate)
        {
            if (!HasRetainedLocked())
            {
                return true;
            }

            gi = _retainedGameInput;
            deviceToken = _retainedDeviceToken;
            readingToken = _retainedReadingToken;
            devicePtrs = _retainedDevicePointers.ToList();
            _retainedDevicePointers.Clear();
        }

        if (gi != IntPtr.Zero)
        {
            if (readingToken != 0)
            {
                try
                {
                    unregisterCallback(gi, readingToken);
                    readingToken = 0;
                }
                catch (Exception ex)
                {
                    lock (_lifecycleGate)
                    {
                        _cleanupErrors.Add($"Retry unregister reading callback {readingToken} failed: {ex.Message}");
                    }
                }
            }

            if (deviceToken != 0)
            {
                try
                {
                    unregisterCallback(gi, deviceToken);
                    deviceToken = 0;
                }
                catch (Exception ex)
                {
                    lock (_lifecycleGate)
                    {
                        _cleanupErrors.Add($"Retry unregister device callback {deviceToken} failed: {ex.Message}");
                    }
                }
            }
        }

        var stillRetainedDevices = new List<IntPtr>();
        foreach (var ptr in devicePtrs)
        {
            try
            {
                _release(ptr);
            }
            catch (Exception ex)
            {
                stillRetainedDevices.Add(ptr);
                lock (_lifecycleGate)
                {
                    _cleanupErrors.Add($"Retry release device 0x{ptr:X} failed: {ex.Message}");
                }
            }
        }

        if (gi != IntPtr.Zero && readingToken == 0 && deviceToken == 0)
        {
            try
            {
                _release(gi);
                gi = IntPtr.Zero;
            }
            catch (Exception ex)
            {
                lock (_lifecycleGate)
                {
                    _cleanupErrors.Add($"Retry release GameInput 0x{gi:X} failed: {ex.Message}");
                }
            }
        }

        bool fullyRecovered;
        bool shouldClearDelegates;
        lock (_lifecycleGate)
        {
            _retainedGameInput = gi;
            _retainedDeviceToken = deviceToken;
            _retainedReadingToken = readingToken;
            _retainedDevicePointers.AddRange(stillRetainedDevices);
            fullyRecovered = !HasRetainedLocked();
            shouldClearDelegates = deviceToken == 0 && readingToken == 0;
            if (fullyRecovered && _disposed != 0)
            {
                _lifecycleState = LifecycleState.Disposed;
            }
        }

        if (shouldClearDelegates)
        {
            onBeforeClearDelegates?.Invoke();
        }

        return fullyRecovered;
    }

    private bool HasRetainedLocked() =>
        _retainedGameInput != IntPtr.Zero
        || _retainedDeviceToken != 0
        || _retainedReadingToken != 0
        || _retainedDevicePointers.Count > 0;

    private enum LifecycleState
    {
        Uninitialized = 0,
        Initializing = 1,
        Initialized = 2,
        Disposing = 3,
        Disposed = 4,
        DisposeFaulted = 5
    }

    public readonly record struct ShutdownPhase1(
        bool ShouldDispose,
        bool WaitForExistingDispose,
        bool WasInitializing,
        IntPtr GameInputPtr,
        ulong ReadingCallbackToken,
        ulong DeviceCallbackToken);

    public readonly record struct ReadSnapshot(IntPtr DevicePtr, long ConnectionGeneration, DeviceDescriptor Descriptor, bool NeedsPnPEnrichment);

    public sealed class TrackedEntry(IntPtr devicePtr, DeviceDescriptor descriptor, bool needsPnPEnrichment)
    {
        private readonly Queue<DeviceCaptureFrame> _eventQueue = new();
        private readonly object _queueGate = new();

        public object StateGate { get; } = new();

        public IntPtr DevicePtr { get; set; } = devicePtr;

        public DeviceDescriptor Descriptor { get; set; } = descriptor;

        public bool IsConnected { get; set; } = true;

        public long ConnectionGeneration { get; set; } = 1;

        public bool NeedsPnPEnrichment { get; set; } = needsPnPEnrichment;

        public ulong LastReadingTimestamp { get; set; }

        public int ConsecutiveErrors { get; set; }

        public long ConsecutiveErrorSinceTick { get; set; }

        public long ReadingNotFoundSinceTick { get; set; }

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

        public int DrainEventsForGeneration(long expectedGeneration, List<DeviceCaptureFrame> destination)
        {
            lock (_queueGate)
            {
                var count = 0;
                while (_eventQueue.Count > 0)
                {
                    var item = _eventQueue.Dequeue();
                    if (item.ConnectionGeneration == expectedGeneration)
                    {
                        destination.Add(item);
                        count++;
                    }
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
}
