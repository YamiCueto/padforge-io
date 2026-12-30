using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class RemappingEngineService : IDisposable
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _wakeupSignal = new(0, 1);
    private readonly SnapshotPublisher _publisher = new();
    private readonly EngineMetrics _metrics = new();
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _stopTimeout;
    private RemappingCoordinator? _coordinator;
    private IInputCaptureEventSource? _eventSource;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private Func<CancellationToken, Task>? _emergencyCleanupAsync;
    private int _state = (int)EngineLifecycleState.Stopped;
    private bool _disposed;

    public RemappingEngineService(TimeSpan? pollInterval = null, TimeSpan? stopTimeout = null)
    {
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(4);
        _stopTimeout = stopTimeout ?? TimeSpan.FromSeconds(3);
    }

    public EngineLifecycleState State => (EngineLifecycleState)Volatile.Read(ref _state);

    public bool HasActiveLoopTask => _loopTask is { IsCompleted: false };

    public SnapshotPublisher Publisher => _publisher;

    public EngineMetrics Metrics => _metrics;

    public IReadOnlyList<DevicePipelineSnapshot> CurrentSnapshot => _publisher.Current;

    public EngineMetricsSnapshot GetMetricsSnapshot() => _metrics.GetSnapshot(State);

    public async Task StartAsync(
        RemappingCoordinator coordinator,
        IInputCaptureEventSource? eventSource = null,
        Func<CancellationToken, Task>? emergencyCleanupAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is EngineLifecycleState.Running or EngineLifecycleState.Starting)
            {
                return;
            }

            if (_loopTask is { IsCompleted: false })
            {
                throw new InvalidOperationException("No se puede iniciar el motor mientras la tarea anterior sigue en ejecución.");
            }

            if (_loopTask is { IsCompleted: true })
            {
                _loopTask = null;
                _loopCts?.Dispose();
                _loopCts = null;
            }

            if (State == EngineLifecycleState.Stopping)
            {
                throw new InvalidOperationException("No se puede iniciar el motor mientras se está deteniendo.");
            }

            Volatile.Write(ref _state, (int)EngineLifecycleState.Starting);
            _coordinator = coordinator;
            _emergencyCleanupAsync = emergencyCleanupAsync;
            AttachEventSource(eventSource);
            _metrics.Reset();
            _loopCts = new CancellationTokenSource();
            var token = _loopCts.Token;
            Volatile.Write(ref _state, (int)EngineLifecycleState.Running);
            _loopTask = Task.Factory.StartNew(
                () => RunLoopAsync(coordinator, token),
                token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap();
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _metrics.RecordError(ex.Message);
            Volatile.Write(ref _state, (int)EngineLifecycleState.Faulted);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(bool neutralizeOutputs = true, CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(neutralizeOutputs, runEmergencyCleanup: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task EmergencyStopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(neutralizeOutputs: true, runEmergencyCleanup: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void SignalWakeup()
    {
        if (_wakeupSignal.CurrentCount == 0)
        {
            try
            {
                _wakeupSignal.Release();
            }
            catch (SemaphoreFullException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task StopInternalAsync(bool neutralizeOutputs, bool runEmergencyCleanup, CancellationToken cancellationToken)
    {
        if (State == EngineLifecycleState.Stopped && _loopTask is null)
        {
            if (runEmergencyCleanup && _emergencyCleanupAsync is not null)
            {
                await _emergencyCleanupAsync(cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        Volatile.Write(ref _state, (int)EngineLifecycleState.Stopping);
        DetachEventSource();

        var cts = _loopCts;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        SignalWakeup();

        var task = _loopTask;
        if (task is not null)
        {
            try
            {
                await task.WaitAsync(_stopTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _metrics.RecordError($"Engine loop did not terminate within {_stopTimeout.TotalSeconds:F1} s stop timeout.");
                Volatile.Write(ref _state, (int)EngineLifecycleState.Faulted);

                if (runEmergencyCleanup && _emergencyCleanupAsync is not null)
                {
                    try
                    {
                        using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        await _emergencyCleanupAsync(cleanupTimeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _metrics.RecordError($"Emergency cleanup after stop timeout failed: {ex.Message}");
                    }
                }

                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !task.IsCompleted)
            {
                _metrics.RecordError("Engine stop canceled before loop task terminated.");
                Volatile.Write(ref _state, (int)EngineLifecycleState.Faulted);
                throw;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _metrics.RecordError(ex.Message);
            }

            _loopTask = null;
        }

        _loopCts = null;
        cts?.Dispose();

        var coordinator = _coordinator;
        if (neutralizeOutputs && coordinator is not null)
        {
            try
            {
                using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await coordinator.NeutralizeAllAsync(cleanupTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _metrics.RecordNeutralizeFailure($"Stop neutralize failed: {ex.Message}");
            }
        }

        if (runEmergencyCleanup && _emergencyCleanupAsync is not null)
        {
            try
            {
                using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _emergencyCleanupAsync(cleanupTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _metrics.RecordError($"Emergency cleanup failed: {ex.Message}");
            }
        }

        coordinator?.ResetTrackedVirtualState();
        _publisher.Clear();
        Volatile.Write(ref _state, (int)EngineLifecycleState.Stopped);
    }

    private async Task RunLoopAsync(RemappingCoordinator coordinator, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var snapshots = await coordinator.ProcessOnceAsync(cancellationToken).ConfigureAwait(false);
                    _publisher.Publish(snapshots);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _metrics.RecordError($"Engine cycle error: {ex.Message}");
                }

                await _wakeupSignal.WaitAsync(_pollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void AttachEventSource(IInputCaptureEventSource? eventSource)
    {
        DetachEventSource();
        _eventSource = eventSource;
        if (_eventSource is not null)
        {
            _eventSource.FrameAvailable += SignalWakeup;
        }
    }

    private void DetachEventSource()
    {
        if (_eventSource is not null)
        {
            _eventSource.FrameAvailable -= SignalWakeup;
            _eventSource = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            EmergencyStopAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch
        {
        }

        if (!HasActiveLoopTask)
        {
            _lifecycleGate.Dispose();
            _wakeupSignal.Dispose();
        }
    }
}
