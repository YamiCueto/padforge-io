using System.Diagnostics;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed class ViGEmVirtualGamepadSink : IVirtualGamepadSink, IDisposable
{
    private const int MaxEvents = 128;

    private readonly object _gate = new();
    private readonly Dictionary<string, IXbox360Controller> _controllers = new(StringComparer.Ordinal);
    private readonly Queue<VirtualSinkLifecycleEvent> _events = new();
    private ViGEmClient? _client;
    private long _submitCount;
    private long _initializedCount;
    private long _neutralizeCount;
    private long _removedCount;
    private bool _disposed;

    public long SubmitCount => Interlocked.Read(ref _submitCount);

    public long InitializedCount => Interlocked.Read(ref _initializedCount);

    public long NeutralizeCount => Interlocked.Read(ref _neutralizeCount);

    public long RemovedCount => Interlocked.Read(ref _removedCount);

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

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("ViGEmBus is only supported on Windows.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_controllers.ContainsKey(logicalDeviceId))
            {
                return Task.CompletedTask;
            }

            _client ??= new ViGEmClient();
            var controller = _client.CreateXbox360Controller();
            controller.AutoSubmitReport = false;
            controller.Connect();

            try
            {
                ViGEmReportMapper.ApplyToController(controller, GamepadState.Neutral);
                controller.SubmitReport();
            }
            catch
            {
                SafeDisconnect(logicalDeviceId, controller);
                throw;
            }

            _controllers[logicalDeviceId] = controller;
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

            if (!_controllers.TryGetValue(logicalDeviceId, out var controller))
            {
                throw new InvalidOperationException($"Virtual controller '{logicalDeviceId}' has not been created.");
            }

            ViGEmReportMapper.ApplyToController(controller, state);
            controller.SubmitReport();
            Interlocked.Increment(ref _submitCount);
        }

        return Task.CompletedTask;
    }

    public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed || !_controllers.TryGetValue(logicalDeviceId, out var controller))
            {
                return Task.CompletedTask;
            }

            ViGEmReportMapper.ApplyToController(controller, GamepadState.Neutral);
            controller.SubmitReport();
            Interlocked.Increment(ref _neutralizeCount);
            RecordEvent(logicalDeviceId, "Neutralized", "Output reset to neutral state.");
        }

        return Task.CompletedTask;
    }

    public Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            foreach (var pair in _controllers)
            {
                ViGEmReportMapper.ApplyToController(pair.Value, GamepadState.Neutral);
                pair.Value.SubmitReport();
                Interlocked.Increment(ref _neutralizeCount);
                RecordEvent(pair.Key, "Neutralized", "Output reset to neutral state.");
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed || !_controllers.Remove(logicalDeviceId, out var controller))
            {
                return Task.CompletedTask;
            }

            SafeDisconnect(logicalDeviceId, controller);
            Interlocked.Increment(ref _removedCount);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            foreach (var pair in _controllers)
            {
                SafeDisconnect(pair.Key, pair.Value);
                Interlocked.Increment(ref _removedCount);
            }

            _controllers.Clear();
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

            foreach (var pair in _controllers)
            {
                SafeDisconnect(pair.Key, pair.Value);
                Interlocked.Increment(ref _removedCount);
            }

            _controllers.Clear();
            _client?.Dispose();
            _client = null;
            RecordEvent("*", "Disposed", "ViGEmClient released.");
        }
    }

    private void SafeDisconnect(string logicalDeviceId, IXbox360Controller controller)
    {
        try
        {
            ViGEmReportMapper.ApplyToController(controller, GamepadState.Neutral);
            controller.SubmitReport();
            RecordEvent(logicalDeviceId, "Neutralized", "Pre-disconnect neutralization.");
        }
        catch (Exception ex)
        {
            RecordEvent(logicalDeviceId, "Error", $"Pre-disconnect neutralization failed: {ex.Message}");
        }

        try
        {
            controller.Disconnect();
            RecordEvent(logicalDeviceId, "Removed", "Xbox 360 virtual controller disconnected.");
        }
        catch (Exception ex)
        {
            RecordEvent(logicalDeviceId, "Error", $"Disconnect failed: {ex.Message}");
        }
    }

    private void RecordEvent(string logicalDeviceId, string action, string details)
    {
        if (_events.Count >= MaxEvents)
        {
            _events.Dequeue();
        }

        _events.Enqueue(new VirtualSinkLifecycleEvent(Stopwatch.GetTimestamp(), logicalDeviceId, action, details));
    }
}
