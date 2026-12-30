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
    private readonly ConcurrentDictionary<string, TrackedEntry> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<IntPtr, TrackedEntry> _devicesByPtr = new();
    private readonly object _lifecycleGate = new();
    private readonly CaptureMetricsTracker _changeMetrics = new();
    private int _disposed;
    private int _disconnectCount;
    private int _reconnectCount;
    private long _droppedEvents;
    private long _callbackReadingCount;
    private IntPtr _gameInput;
    private ulong _deviceCallbackToken;
    private ulong _readingCallbackToken;

    public GameInputDeviceRegistry(
        Action<IntPtr> addRef,
        Action<IntPtr> release,
        Func<string, string, DeviceDescriptor?>? pnpEnricher = null,
        TimeSpan? errorExpiryDuration = null)
    {
        _addRef = addRef;
        _release = release;
        _pnpEnricher = pnpEnricher;
        var expiry = errorExpiryDuration ?? TimeSpan.FromMilliseconds(250);
        _errorExpiryTicks = Math.Max(1L, (long)(expiry.TotalSeconds * Stopwatch.Frequency));
    }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public int DisconnectCount => Volatile.Read(ref _disconnectCount);

    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    public long DroppedEventCount => Volatile.Read(ref _droppedEvents);

    public long CallbackReadingCount => Volatile.Read(ref _callbackReadingCount);

    public int DeviceCount => _devices.Count;

    public CaptureTimingMetrics GetChangeMetrics() => _changeMetrics.GetSnapshot();

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) =>
        _devices.TryGetValue(instanceId, out var dev) ? dev.Metrics.GetSnapshot() : CaptureTimingMetrics.Empty;

    public IReadOnlyList<TrackedEntry> GetEntriesSnapshot() => _devices.Values.ToArray();

    public void SetRuntimeHandles(IntPtr gameInput, ulong deviceToken, ulong readingToken)
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0)
            {
                return;
            }

            _gameInput = gameInput;
            _deviceCallbackToken = deviceToken;
            _readingCallbackToken = readingToken;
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

                lock (existing.StateGate)
                {
                    existing.DevicePtr = devicePtr;
                    existing.Descriptor = basicDescriptor;
                    existing.IsConnected = true;
                    existing.ConnectionGeneration++;
                    existing.LastReadingTimestamp = 0;
                    existing.ConsecutiveErrors = 0;
                    existing.ConsecutiveErrorSinceTick = 0;
                    existing.LastState = GamepadState.Neutral;
                    existing.NeedsPnPEnrichment = needsPnP;
                }

                existing.ClearQueue();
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
            existing.IsConnected = false;
            existing.ConnectionGeneration++;
            existing.LastState = GamepadState.Neutral;
            existing.ConsecutiveErrors = 0;
            existing.ConsecutiveErrorSinceTick = 0;
            existing.NeedsPnPEnrichment = false;
        }

        existing.ClearQueue();
        Interlocked.Increment(ref _disconnectCount);
        return true;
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

        DeviceCaptureFrame frame;
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.DevicePtr != devicePtr)
            {
                return false;
            }

            if (tracked.NeedsPnPEnrichment)
            {
                return false;
            }

            var wasInError = tracked.ConsecutiveErrors > 0;
            tracked.ConsecutiveErrors = 0;
            tracked.ConsecutiveErrorSinceTick = 0;
            tracked.LastReadingTimestamp = readingTimestamp;
            tracked.LastState = mapped;

            var status = wasInError ? CaptureReadStatus.Recovered : CaptureReadStatus.Valid;
            frame = new DeviceCaptureFrame(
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

    public int DrainCurrentGenerationEvents(TrackedEntry tracked, List<DeviceCaptureFrame> destination)
    {
        long currentGeneration;
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.NeedsPnPEnrichment)
            {
                return 0;
            }

            currentGeneration = tracked.ConnectionGeneration;
        }

        return tracked.DrainEventsForGeneration(currentGeneration, destination);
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

            var wasInError = tracked.ConsecutiveErrors > 0;
            tracked.ConsecutiveErrors = 0;
            tracked.ConsecutiveErrorSinceTick = 0;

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
        lock (tracked.StateGate)
        {
            if (!tracked.IsConnected || tracked.ConnectionGeneration != expectedGeneration)
            {
                frame = null!;
                return false;
            }

            tracked.IsConnected = false;
            tracked.ConnectionGeneration++;
            tracked.LastState = GamepadState.Neutral;
            tracked.ConsecutiveErrors = 0;
            tracked.ConsecutiveErrorSinceTick = 0;
            tracked.NeedsPnPEnrichment = false;
            frame = new DeviceCaptureFrame(
                tracked.Descriptor,
                GamepadState.Neutral,
                false,
                nowTicks,
                CaptureReadStatus.Disconnected,
                $"GameInput disconnected (0x{hResult:X8}).",
                hResult,
                tracked.ConnectionGeneration);
        }

        tracked.ClearQueue();
        return true;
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

            var errorExpired = tracked.ConsecutiveErrors > 0
                && (tracked.ConsecutiveErrors >= PersistentErrorThreshold
                    || (tracked.ConsecutiveErrorSinceTick > 0 && nowTicks - tracked.ConsecutiveErrorSinceTick >= _errorExpiryTicks));

            if (errorExpired)
            {
                tracked.LastState = GamepadState.Neutral;
                frame = new DeviceCaptureFrame(
                    tracked.Descriptor,
                    GamepadState.Neutral,
                    true,
                    nowTicks,
                    CaptureReadStatus.PersistentError,
                    "Read error expired without valid reading.",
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
            if (_disposed != 0)
            {
                return new ShutdownPhase1(false, IntPtr.Zero, 0, 0);
            }

            Volatile.Write(ref _disposed, 1);
            var gi = _gameInput;
            var readingToken = _readingCallbackToken;
            var deviceToken = _deviceCallbackToken;
            _readingCallbackToken = 0;
            _deviceCallbackToken = 0;
            _gameInput = IntPtr.Zero;
            return new ShutdownPhase1(true, gi, readingToken, deviceToken);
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
                }

                entry.ClearQueue();
            }

            _devices.Clear();
        }

        foreach (var ptr in pointersToRelease)
        {
            _release(ptr);
        }

        if (gameInputToRelease != IntPtr.Zero)
        {
            _release(gameInputToRelease);
        }
    }

    public void DisposePhased(Action<IntPtr, ulong> unregisterCallback)
    {
        var phase1 = BeginShutdown();
        if (!phase1.ShouldDispose)
        {
            return;
        }

        if (phase1.GameInputPtr != IntPtr.Zero)
        {
            if (phase1.ReadingCallbackToken != 0)
            {
                unregisterCallback(phase1.GameInputPtr, phase1.ReadingCallbackToken);
            }

            if (phase1.DeviceCallbackToken != 0)
            {
                unregisterCallback(phase1.GameInputPtr, phase1.DeviceCallbackToken);
            }
        }

        CompleteShutdown(phase1.GameInputPtr);
    }

    public readonly record struct ShutdownPhase1(bool ShouldDispose, IntPtr GameInputPtr, ulong ReadingCallbackToken, ulong DeviceCallbackToken);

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
