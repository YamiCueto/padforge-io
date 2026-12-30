using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class RouteFaultRecoveryCoordinator : IDisposable
{
    private readonly Func<string, CancellationToken, Task<bool>> _tryRemoveFaultedVirtualAsync;
    private readonly Func<IReadOnlyList<string>> _getRemainingHealthyRouteIds;
    private readonly Func<CancellationToken, Task<StopOperationResult>> _executeSafeFullTeardownAsync;
    private readonly Action<OperationalMode, string> _onOperationalTransition;
    private readonly IStructuredLogger _logger;
    private readonly SemaphoreSlim _recoveryGate = new(1, 1);
    private readonly object _stateGate = new();
    private readonly HashSet<string> _faultedRoutes = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposeCts = new();
    private Task? _activeRecoveryTask;
    private bool _disposed;

    public RouteFaultRecoveryCoordinator(
        Func<string, CancellationToken, Task<bool>> tryRemoveFaultedVirtualAsync,
        Func<IReadOnlyList<string>> getRemainingHealthyRouteIds,
        Func<CancellationToken, Task<StopOperationResult>> executeSafeFullTeardownAsync,
        Action<OperationalMode, string> onOperationalTransition,
        IStructuredLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(tryRemoveFaultedVirtualAsync);
        ArgumentNullException.ThrowIfNull(getRemainingHealthyRouteIds);
        ArgumentNullException.ThrowIfNull(executeSafeFullTeardownAsync);
        ArgumentNullException.ThrowIfNull(onOperationalTransition);

        _tryRemoveFaultedVirtualAsync = tryRemoveFaultedVirtualAsync;
        _getRemainingHealthyRouteIds = getRemainingHealthyRouteIds;
        _executeSafeFullTeardownAsync = executeSafeFullTeardownAsync;
        _onOperationalTransition = onOperationalTransition;
        _logger = logger ?? NullStructuredLogger.Instance;
    }

    public Task? ActiveRecoveryTask
    {
        get
        {
            lock (_stateGate)
            {
                return _activeRecoveryTask;
            }
        }
    }

    public IReadOnlyList<string> FaultedVirtualIds
    {
        get
        {
            lock (_stateGate)
            {
                return _faultedRoutes.ToArray();
            }
        }
    }

    public void ScheduleRecovery(string faultedVirtualId, string detail)
    {
        if (string.IsNullOrWhiteSpace(faultedVirtualId))
        {
            return;
        }

        lock (_stateGate)
        {
            if (_disposed)
            {
                return;
            }

            _faultedRoutes.Add(faultedVirtualId);
            _logger.Log(
                StructuredLogLevel.Critical,
                "RouteRecovery",
                "RecoveryScheduled",
                $"Recuperación programada fuera del hilo del motor para '{faultedVirtualId}': {detail}",
                virtualIdentity: faultedVirtualId,
                result: "Scheduled");

            var previous = _activeRecoveryTask;
            var token = _disposeCts.Token;
            _activeRecoveryTask = Task.Run(() => RunRecoveryAsync(previous, faultedVirtualId, detail, token), CancellationToken.None);
        }
    }

    private async Task RunRecoveryAsync(Task? previousTask, string faultedVirtualId, string detail, CancellationToken cancellationToken)
    {
        if (previousTask is not null)
        {
            try
            {
                await previousTask.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        var entered = false;
        try
        {
            entered = await _recoveryGate.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (!entered)
            {
                _onOperationalTransition(
                    OperationalMode.RecoveryRequired,
                    $"No se pudo adquirir coordinación de recuperación para '{faultedVirtualId}'.");
                return;
            }

            var removed = false;
            try
            {
                using var targetedTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                targetedTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                removed = await _tryRemoveFaultedVirtualAsync(faultedVirtualId, targetedTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Log(
                    StructuredLogLevel.Error,
                    "RouteRecovery",
                    "TargetedRemovalFailed",
                    $"Error retirando salida virtual fallida '{faultedVirtualId}': {ex.Message}",
                    virtualIdentity: faultedVirtualId,
                    result: "Failed");
            }

            var healthyRoutes = _getRemainingHealthyRouteIds();
            if (removed && healthyRoutes.Count > 0)
            {
                lock (_stateGate)
                {
                    _faultedRoutes.Remove(faultedVirtualId);
                }

                _logger.Log(
                    StructuredLogLevel.Warning,
                    "RouteRecovery",
                    "RouteFaultRecoveredPartial",
                    $"Salida fallida '{faultedVirtualId}' retirada; se preservan {healthyRoutes.Count} ruta(s) saludable(s).",
                    virtualIdentity: faultedVirtualId,
                    result: "PartialRecovery");
                return;
            }

            var stopResult = await _executeSafeFullTeardownAsync(CancellationToken.None).ConfigureAwait(false);
            var targetMode = stopResult.RequiresRecovery || !stopResult.Succeeded
                ? OperationalMode.RecoveryRequired
                : OperationalMode.Faulted;

            var reason = removed
                ? $"No quedan rutas saludables tras retirar '{faultedVirtualId}'. {stopResult.SummaryMessage}"
                : $"No se pudo retirar la salida virtual fallida '{faultedVirtualId}' ({detail}). {stopResult.SummaryMessage}";

            _logger.Log(
                targetMode == OperationalMode.RecoveryRequired ? StructuredLogLevel.Critical : StructuredLogLevel.Warning,
                "RouteRecovery",
                "FullTeardownCompleted",
                reason,
                virtualIdentity: faultedVirtualId,
                result: targetMode.ToString());

            _onOperationalTransition(targetMode, reason);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Log(
                StructuredLogLevel.Critical,
                "RouteRecovery",
                "RecoveryUnhandledError",
                $"Error inesperado durante recuperación de '{faultedVirtualId}': {ex.Message}",
                virtualIdentity: faultedVirtualId,
                result: "RecoveryRequired");
            _onOperationalTransition(OperationalMode.RecoveryRequired, ex.Message);
        }
        finally
        {
            if (entered)
            {
                _recoveryGate.Release();
            }
        }
    }

    public void Dispose()
    {
        Task? pending;
        lock (_stateGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            pending = _activeRecoveryTask;
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (pending is not null)
        {
            try
            {
                pending.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
            }
        }

        if (pending is null || pending.IsCompleted)
        {
            _disposeCts.Dispose();
            _recoveryGate.Dispose();
        }
    }
}
