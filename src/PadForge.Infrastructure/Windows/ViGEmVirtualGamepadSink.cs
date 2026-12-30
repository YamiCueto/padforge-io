using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed class ViGEmVirtualGamepadSink : IVirtualGamepadSink, IDisposable
{
    private const int MaxEvents = 128;

    private readonly object _gate = new();
    private readonly Func<IViGEmClientAdapter> _clientFactory;
    private readonly bool _usesDefaultNativeFactory;
    private readonly int _maxDisconnectAttempts;
    private readonly TimeSpan _operationLockTimeout;
    private readonly Dictionary<string, ManagedControllerEntry> _controllers = new(StringComparer.Ordinal);
    private readonly Queue<VirtualSinkLifecycleEvent> _events = new();
    private IViGEmClientAdapter? _client;
    private long _submitCount;
    private long _initializedCount;
    private long _neutralizeCount;
    private long _removedCount;
    private long _disconnectFailureCount;
    private long _operationTimeoutCount;
    private int _inFlightNativeOps;
    private bool _disposed;

    public ViGEmVirtualGamepadSink(
        Func<IViGEmClientAdapter>? clientFactory = null,
        int maxDisconnectAttempts = 2,
        TimeSpan? operationLockTimeout = null)
    {
        _usesDefaultNativeFactory = clientFactory is null;
        _clientFactory = clientFactory ?? (() => new NefariusViGEmClientAdapter());
        _maxDisconnectAttempts = Math.Max(1, maxDisconnectAttempts);
        _operationLockTimeout = operationLockTimeout ?? TimeSpan.FromSeconds(2);
    }

    public long SubmitCount => Interlocked.Read(ref _submitCount);

    public long InitializedCount => Interlocked.Read(ref _initializedCount);

    public long NeutralizeCount => Interlocked.Read(ref _neutralizeCount);

    public long RemovedCount => Interlocked.Read(ref _removedCount);

    public long DisconnectFailureCount => Interlocked.Read(ref _disconnectFailureCount);

    public long OperationTimeoutCount => Interlocked.Read(ref _operationTimeoutCount);

    public int InFlightNativeOperations => Volatile.Read(ref _inFlightNativeOps);

    public IReadOnlyList<string> ActiveDeviceIds
    {
        get
        {
            lock (_gate)
            {
                return _controllers.Keys.ToArray();
            }
        }
    }

    public IReadOnlyList<string> FaultedDeviceIds
    {
        get
        {
            lock (_gate)
            {
                return _controllers
                    .Where(pair => pair.Value.DisconnectFailures > 0 || pair.Value.State == EntryState.Faulted)
                    .Select(pair => pair.Key)
                    .ToArray();
            }
        }
    }

    public IReadOnlyList<VirtualSinkLifecycleEvent> RecentEvents
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public async Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalDeviceId);

        if (_usesDefaultNativeFactory && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("ViGEmBus is only supported on Windows.");
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            ManagedControllerEntry? existingToAwait = null;
            var recoverFaulted = false;
            ManagedControllerEntry? createdEntry = null;
            IViGEmClientAdapter? client = null;

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_controllers.TryGetValue(logicalDeviceId, out var existing))
                {
                    if (existing.State == EntryState.Active && existing.DisconnectFailures == 0)
                    {
                        return;
                    }

                    existingToAwait = existing;
                    recoverFaulted = existing.State == EntryState.Faulted || existing.DisconnectFailures > 0;
                }
                else
                {
                    _client ??= _clientFactory();
                    client = _client;
                    createdEntry = new ManagedControllerEntry();
                    createdEntry.OperationGate.Wait(0);
                    _controllers[logicalDeviceId] = createdEntry;
                }
            }

            if (existingToAwait is not null)
            {
                if (recoverFaulted)
                {
                    await RemoveAsync(logicalDeviceId, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await AcquireEntryOperationAsync(logicalDeviceId, existingToAwait, cancellationToken).ConfigureAwait(false);
                existingToAwait.OperationGate.Release();
                continue;
            }

            IViGEmXbox360Controller? controller = null;
            var connected = false;
            Interlocked.Increment(ref _inFlightNativeOps);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                controller = client!.CreateXbox360Controller();
                lock (_gate)
                {
                    createdEntry!.Controller = controller;
                }

                controller.Connect();
                connected = true;
                controller.ApplyAndSubmit(GamepadState.Neutral);

                lock (_gate)
                {
                    createdEntry.LastNeutralizeSucceeded = true;
                    createdEntry.State = EntryState.Active;
                    Interlocked.Increment(ref _neutralizeCount);
                    Interlocked.Increment(ref _initializedCount);
                    RecordEvent(logicalDeviceId, "Created", "Xbox 360 virtual controller connected and neutralized.");
                }

                return;
            }
            catch (Exception initEx)
            {
                if (!connected || controller is null)
                {
                    lock (_gate)
                    {
                        _controllers.Remove(logicalDeviceId);
                        createdEntry!.State = EntryState.Removed;
                        createdEntry.LastError = initEx.Message;
                    }

                    throw;
                }

                lock (_gate)
                {
                    createdEntry!.LastNeutralizeSucceeded = false;
                    createdEntry.LastError = initEx.Message;
                }

                if (!TryDisconnectLockedEntry(logicalDeviceId, createdEntry, CancellationToken.None, out var disconnectEx))
                {
                    throw new InvalidOperationException(
                        $"Virtual controller '{logicalDeviceId}' failed initial neutralization ({initEx.Message}) and could not be disconnected ({disconnectEx?.Message}).",
                        initEx);
                }

                throw;
            }
            finally
            {
                Interlocked.Decrement(ref _inFlightNativeOps);
                createdEntry!.OperationGate.Release();
            }
        }

        throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' could not transition to Active state.");
    }

    public async Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ManagedControllerEntry entry;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_controllers.TryGetValue(logicalDeviceId, out var found))
            {
                throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' has not been created.");
            }

            if (found.State == EntryState.Faulted || found.DisconnectFailures > 0)
            {
                throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' is faulted and awaiting recovery.");
            }

            entry = found;
        }

        await AcquireEntryOperationAsync(logicalDeviceId, entry, cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _inFlightNativeOps);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IViGEmXbox360Controller controller;
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!_controllers.TryGetValue(logicalDeviceId, out var current)
                    || !ReferenceEquals(current, entry)
                    || entry.State != EntryState.Active
                    || entry.Controller is null)
                {
                    throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' is no longer active.");
                }

                controller = entry.Controller;
            }

            controller.ApplyAndSubmit(state);
            Interlocked.Increment(ref _submitCount);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightNativeOps);
            entry.OperationGate.Release();
        }
    }

    public async Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ManagedControllerEntry? entry;
        lock (_gate)
        {
            if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out entry))
            {
                return;
            }
        }

        await AcquireEntryOperationAsync(logicalDeviceId, entry, cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _inFlightNativeOps);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IViGEmXbox360Controller? controller;
            lock (_gate)
            {
                if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out var current) || !ReferenceEquals(current, entry))
                {
                    return;
                }

                controller = entry.Controller;
            }

            if (controller is null)
            {
                return;
            }

            try
            {
                controller.ApplyAndSubmit(GamepadState.Neutral);
                lock (_gate)
                {
                    entry.LastNeutralizeSucceeded = true;
                    Interlocked.Increment(ref _neutralizeCount);
                    RecordEvent(logicalDeviceId, "Neutralized", "Output reset to neutral state.");
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    entry.LastNeutralizeSucceeded = false;
                    entry.LastError = ex.Message;
                    RecordEvent(logicalDeviceId, "NeutralizeError", $"Neutralization failed: {ex.Message}");
                }

                throw;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightNativeOps);
            entry.OperationGate.Release();
        }
    }

    public async Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] ids;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ids = _controllers.Keys.ToArray();
        }

        List<Exception>? errors = null;
        foreach (var id in ids)
        {
            try
            {
                await NeutralizeAsync(id, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(new InvalidOperationException($"Failed to neutralize '{id}': {ex.Message}", ex));
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("One or more virtual controllers failed neutralization.", errors);
        }
    }

    public async Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ManagedControllerEntry? entry;
        lock (_gate)
        {
            if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out entry))
            {
                return;
            }
        }

        try
        {
            await AcquireEntryOperationAsync(logicalDeviceId, entry, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            lock (_gate)
            {
                entry.DisconnectFailures++;
                entry.State = EntryState.Faulted;
                entry.LastError = ex.Message;
                Interlocked.Increment(ref _disconnectFailureCount);
                RecordEvent(logicalDeviceId, "DisconnectTimeout", $"Controller busy; refused concurrent disconnect: {ex.Message}");
            }

            throw;
        }

        Interlocked.Increment(ref _inFlightNativeOps);
        try
        {
            lock (_gate)
            {
                if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out var current) || !ReferenceEquals(current, entry))
                {
                    return;
                }

                entry.State = EntryState.Removing;
            }

            TryNeutralizeBeforeDisconnect(logicalDeviceId, entry);
            if (!TryDisconnectLockedEntry(logicalDeviceId, entry, cancellationToken, out var error))
            {
                if (error is OperationCanceledException)
                {
                    throw error;
                }

                throw new InvalidOperationException(
                    $"Failed to disconnect virtual controller '{logicalDeviceId}' after {_maxDisconnectAttempts} attempt(s): {error?.Message}",
                    error);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightNativeOps);
            entry.OperationGate.Release();
        }
    }

    public async Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] ids;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ids = _controllers.Keys.ToArray();
        }

        List<string>? failedIds = null;
        List<string>? failedDetails = null;

        foreach (var id in ids)
        {
            try
            {
                await RemoveAsync(id, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failedIds ??= [];
                failedDetails ??= [];
                failedIds.Add(id);
                failedDetails.Add($"{id}: {ex.Message}");
            }
        }

        if (failedIds is not null)
        {
            throw new InvalidOperationException(
                $"Failed to remove {failedIds.Count} virtual controller(s) [{string.Join(", ", failedIds)}]: {string.Join(" | ", failedDetails!)}");
        }
    }

    public void Dispose()
    {
        KeyValuePair<string, ManagedControllerEntry>[] snapshot;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            snapshot = _controllers.ToArray();
        }

        foreach (var pair in snapshot)
        {
            var entry = pair.Value;
            if (!entry.OperationGate.Wait(TimeSpan.FromMilliseconds(500)))
            {
                lock (_gate)
                {
                    entry.State = EntryState.Faulted;
                    entry.DisconnectFailures++;
                    Interlocked.Increment(ref _disconnectFailureCount);
                    RecordEvent(pair.Key, "DisposeSkippedBusy", "Controller remained busy during dispose; avoided concurrent native call.");
                }

                continue;
            }

            Interlocked.Increment(ref _inFlightNativeOps);
            try
            {
                TryNeutralizeBeforeDisconnect(pair.Key, entry);
                TryDisconnectLockedEntry(pair.Key, entry, CancellationToken.None, out _);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlightNativeOps);
                entry.OperationGate.Release();
            }
        }

        lock (_gate)
        {
            if (Volatile.Read(ref _inFlightNativeOps) == 0 && _controllers.Count == 0)
            {
                _client?.Dispose();
                _client = null;
            }

            RecordEvent("*", "Disposed", _controllers.Count == 0
                ? "ViGEmClient released with 0 residual controllers."
                : $"ViGEmClient retained with {_controllers.Count} residual controller(s).");
        }
    }

    private async Task AcquireEntryOperationAsync(string logicalDeviceId, ManagedControllerEntry entry, CancellationToken cancellationToken)
    {
        var acquired = await entry.OperationGate.WaitAsync(_operationLockTimeout, cancellationToken).ConfigureAwait(false);
        if (!acquired)
        {
            Interlocked.Increment(ref _operationTimeoutCount);
            lock (_gate)
            {
                RecordEvent(logicalDeviceId, "OperationTimeout", $"Timed out after {_operationLockTimeout.TotalMilliseconds:F0} ms waiting for controller operation gate.");
            }

            throw new TimeoutException($"Virtual controller '{logicalDeviceId}' operation timed out after {_operationLockTimeout.TotalMilliseconds:F0} ms.");
        }
    }

    private void TryNeutralizeBeforeDisconnect(string logicalDeviceId, ManagedControllerEntry entry)
    {
        var controller = entry.Controller;
        if (controller is null)
        {
            return;
        }

        try
        {
            controller.ApplyAndSubmit(GamepadState.Neutral);
            lock (_gate)
            {
                entry.LastNeutralizeSucceeded = true;
                Interlocked.Increment(ref _neutralizeCount);
                RecordEvent(logicalDeviceId, "Neutralized", "Pre-disconnect neutralization.");
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                entry.LastNeutralizeSucceeded = false;
                entry.LastError = ex.Message;
                RecordEvent(logicalDeviceId, "NeutralizeError", $"Pre-disconnect neutralization failed: {ex.Message}");
            }
        }
    }

    private bool TryDisconnectLockedEntry(
        string logicalDeviceId,
        ManagedControllerEntry entry,
        CancellationToken cancellationToken,
        out Exception? lastError)
    {
        lastError = null;
        var controller = entry.Controller;
        if (controller is null)
        {
            lock (_gate)
            {
                _controllers.Remove(logicalDeviceId);
                entry.State = EntryState.Removed;
            }

            return true;
        }

        for (var attempt = 1; attempt <= _maxDisconnectAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                lastError = new OperationCanceledException(cancellationToken);
                lock (_gate)
                {
                    entry.State = EntryState.Faulted;
                    entry.LastError = "Disconnect canceled cooperatively before completion.";
                    RecordEvent(logicalDeviceId, "DisconnectCanceled", entry.LastError);
                }

                return false;
            }

            try
            {
                controller.Disconnect();
                lock (_gate)
                {
                    _controllers.Remove(logicalDeviceId);
                    entry.State = EntryState.Removed;
                    Interlocked.Increment(ref _removedCount);
                    RecordEvent(logicalDeviceId, "Removed", "Xbox 360 virtual controller disconnected.");
                }

                return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
                lock (_gate)
                {
                    entry.DisconnectFailures++;
                    entry.State = EntryState.Faulted;
                    entry.LastError = ex.Message;
                    Interlocked.Increment(ref _disconnectFailureCount);
                    RecordEvent(logicalDeviceId, "DisconnectFailed", $"Disconnect attempt {attempt}/{_maxDisconnectAttempts} failed: {ex.Message}");
                }
            }
        }

        return false;
    }

    private void RecordEvent(string logicalDeviceId, string action, string details)
    {
        if (_events.Count >= MaxEvents)
        {
            _events.Dequeue();
        }

        _events.Enqueue(new VirtualSinkLifecycleEvent(Stopwatch.GetTimestamp(), logicalDeviceId, action, details));
    }

    private enum EntryState
    {
        Creating = 0,
        Active = 1,
        Removing = 2,
        Faulted = 3,
        Removed = 4
    }

    private sealed class ManagedControllerEntry
    {
        public SemaphoreSlim OperationGate { get; } = new(1, 1);

        public IViGEmXbox360Controller? Controller { get; set; }

        public EntryState State { get; set; } = EntryState.Creating;

        public bool LastNeutralizeSucceeded { get; set; }

        public int DisconnectFailures { get; set; }

        public string? LastError { get; set; }
    }
}
