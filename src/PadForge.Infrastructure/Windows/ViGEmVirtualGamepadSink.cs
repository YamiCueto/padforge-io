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
    private readonly Dictionary<string, ManagedControllerEntry> _controllers = new(StringComparer.Ordinal);
    private readonly Queue<VirtualSinkLifecycleEvent> _events = new();
    private IViGEmClientAdapter? _client;
    private long _submitCount;
    private long _initializedCount;
    private long _neutralizeCount;
    private long _removedCount;
    private long _disconnectFailureCount;
    private bool _disposed;

    public ViGEmVirtualGamepadSink(Func<IViGEmClientAdapter>? clientFactory = null, int maxDisconnectAttempts = 2)
    {
        _usesDefaultNativeFactory = clientFactory is null;
        _clientFactory = clientFactory ?? (() => new NefariusViGEmClientAdapter());
        _maxDisconnectAttempts = Math.Max(1, maxDisconnectAttempts);
    }

    public long SubmitCount => Interlocked.Read(ref _submitCount);

    public long InitializedCount => Interlocked.Read(ref _initializedCount);

    public long NeutralizeCount => Interlocked.Read(ref _neutralizeCount);

    public long RemovedCount => Interlocked.Read(ref _removedCount);

    public long DisconnectFailureCount => Interlocked.Read(ref _disconnectFailureCount);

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
                    .Where(pair => pair.Value.DisconnectFailures > 0)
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

    public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalDeviceId);

        if (_usesDefaultNativeFactory && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("ViGEmBus is only supported on Windows.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_controllers.TryGetValue(logicalDeviceId, out var existing))
            {
                if (existing.DisconnectFailures > 0)
                {
                    var recovered = TryDisconnectAndRemoveLocked(logicalDeviceId, existing, out var recoveryError);
                    if (!recovered)
                    {
                        throw new InvalidOperationException(
                            $"Virtual controller '{logicalDeviceId}' has a residual faulted instance requiring recovery: {recoveryError?.Message}");
                    }
                }
                else
                {
                    return Task.CompletedTask;
                }
            }

            _client ??= _clientFactory();
            var controller = _client.CreateXbox360Controller();
            controller.Connect();
            var entry = new ManagedControllerEntry(controller);

            try
            {
                controller.ApplyAndSubmit(GamepadState.Neutral);
                entry.LastNeutralizeSucceeded = true;
                Interlocked.Increment(ref _neutralizeCount);
            }
            catch (Exception initEx)
            {
                entry.LastNeutralizeSucceeded = false;
                entry.LastError = initEx.Message;
                _controllers[logicalDeviceId] = entry;
                if (!TryDisconnectAndRemoveLocked(logicalDeviceId, entry, out var disconnectEx))
                {
                    throw new InvalidOperationException(
                        $"Virtual controller '{logicalDeviceId}' failed initial neutralization ({initEx.Message}) and could not be disconnected ({disconnectEx?.Message}).",
                        initEx);
                }

                throw;
            }

            _controllers[logicalDeviceId] = entry;
            Interlocked.Increment(ref _initializedCount);
            RecordEvent(logicalDeviceId, "Created", "Xbox 360 virtual controller connected and neutralized.");
        }

        return Task.CompletedTask;
    }

    public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_controllers.TryGetValue(logicalDeviceId, out var entry))
            {
                throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' has not been created.");
            }

            if (entry.DisconnectFailures > 0)
            {
                throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' is faulted and awaiting recovery.");
            }

            entry.Controller.ApplyAndSubmit(state);
            Interlocked.Increment(ref _submitCount);
        }

        return Task.CompletedTask;
    }

    public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out var entry))
            {
                return Task.CompletedTask;
            }

            try
            {
                entry.Controller.ApplyAndSubmit(GamepadState.Neutral);
                entry.LastNeutralizeSucceeded = true;
                Interlocked.Increment(ref _neutralizeCount);
                RecordEvent(logicalDeviceId, "Neutralized", "Output reset to neutral state.");
            }
            catch (Exception ex)
            {
                entry.LastNeutralizeSucceeded = false;
                entry.LastError = ex.Message;
                RecordEvent(logicalDeviceId, "NeutralizeError", $"Neutralization failed: {ex.Message}");
                throw;
            }
        }

        return Task.CompletedTask;
    }

    public Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<Exception>? errors = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            foreach (var pair in _controllers)
            {
                try
                {
                    pair.Value.Controller.ApplyAndSubmit(GamepadState.Neutral);
                    pair.Value.LastNeutralizeSucceeded = true;
                    Interlocked.Increment(ref _neutralizeCount);
                    RecordEvent(pair.Key, "Neutralized", "Output reset to neutral state.");
                }
                catch (Exception ex)
                {
                    pair.Value.LastNeutralizeSucceeded = false;
                    pair.Value.LastError = ex.Message;
                    RecordEvent(pair.Key, "NeutralizeError", $"Neutralization failed: {ex.Message}");
                    errors ??= [];
                    errors.Add(new InvalidOperationException($"Failed to neutralize '{pair.Key}': {ex.Message}", ex));
                }
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("One or more virtual controllers failed neutralization.", errors);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out var entry))
            {
                return Task.CompletedTask;
            }

            TryNeutralizeBeforeDisconnectLocked(logicalDeviceId, entry);
            if (!TryDisconnectAndRemoveLocked(logicalDeviceId, entry, out var error))
            {
                throw new InvalidOperationException(
                    $"Failed to disconnect virtual controller '{logicalDeviceId}' after {_maxDisconnectAttempts} attempt(s): {error?.Message}",
                    error);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<string>? failedIds = null;
        List<string>? failedDetails = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            var ids = _controllers.Keys.ToArray();
            foreach (var id in ids)
            {
                if (!_controllers.TryGetValue(id, out var entry))
                {
                    continue;
                }

                TryNeutralizeBeforeDisconnectLocked(id, entry);
                if (!TryDisconnectAndRemoveLocked(id, entry, out var error))
                {
                    failedIds ??= [];
                    failedDetails ??= [];
                    failedIds.Add(id);
                    failedDetails.Add($"{id}: {error?.Message}");
                }
            }
        }

        if (failedIds is not null)
        {
            throw new InvalidOperationException(
                $"Failed to remove {failedIds.Count} virtual controller(s) [{string.Join(", ", failedIds)}]: {string.Join(" | ", failedDetails!)}");
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            var ids = _controllers.Keys.ToArray();
            foreach (var id in ids)
            {
                if (!_controllers.TryGetValue(id, out var entry))
                {
                    continue;
                }

                TryNeutralizeBeforeDisconnectLocked(id, entry);
                TryDisconnectAndRemoveLocked(id, entry, out _);
            }

            _client?.Dispose();
            _client = null;
            RecordEvent("*", "Disposed", _controllers.Count == 0
                ? "ViGEmClient released with 0 residual controllers."
                : $"ViGEmClient released with {_controllers.Count} residual controller(s).");
        }
    }

    private void TryNeutralizeBeforeDisconnectLocked(string logicalDeviceId, ManagedControllerEntry entry)
    {
        try
        {
            entry.Controller.ApplyAndSubmit(GamepadState.Neutral);
            entry.LastNeutralizeSucceeded = true;
            Interlocked.Increment(ref _neutralizeCount);
            RecordEvent(logicalDeviceId, "Neutralized", "Pre-disconnect neutralization.");
        }
        catch (Exception ex)
        {
            entry.LastNeutralizeSucceeded = false;
            entry.LastError = ex.Message;
            RecordEvent(logicalDeviceId, "NeutralizeError", $"Pre-disconnect neutralization failed: {ex.Message}");
        }
    }

    private bool TryDisconnectAndRemoveLocked(string logicalDeviceId, ManagedControllerEntry entry, out Exception? lastError)
    {
        lastError = null;
        for (var attempt = 1; attempt <= _maxDisconnectAttempts; attempt++)
        {
            try
            {
                entry.Controller.Disconnect();
                _controllers.Remove(logicalDeviceId);
                Interlocked.Increment(ref _removedCount);
                RecordEvent(logicalDeviceId, "Removed", "Xbox 360 virtual controller disconnected.");
                return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
                entry.DisconnectFailures++;
                entry.LastError = ex.Message;
                Interlocked.Increment(ref _disconnectFailureCount);
                RecordEvent(logicalDeviceId, "DisconnectFailed", $"Disconnect attempt {attempt}/{_maxDisconnectAttempts} failed: {ex.Message}");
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

    private sealed class ManagedControllerEntry(IViGEmXbox360Controller controller)
    {
        public IViGEmXbox360Controller Controller { get; } = controller;

        public bool LastNeutralizeSucceeded { get; set; }

        public int DisconnectFailures { get; set; }

        public string? LastError { get; set; }
    }
}
