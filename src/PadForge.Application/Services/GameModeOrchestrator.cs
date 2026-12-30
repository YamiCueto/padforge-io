using PadForge.Application.Models;

namespace PadForge.Application.Services;

public static class GameModeOrchestrator
{
    public static async Task<(bool Success, OperationalMode ResultingMode, bool IsGameModeActive, bool IsExternalIsolationVerified, string Message)> FinalizeIsolationAsync(
        int routeCount,
        Func<int, CancellationToken, Task<ExternalProbeResult>> runProbeAsync,
        Func<bool> isEmergencyRequested,
        Func<CancellationToken, Task<StopOperationResult>> runStagedCleanupAsync,
        CancellationToken cancellationToken,
        bool allowSupervisedRawInputPending = false,
        Func<CancellationToken, Task>? enableRoutingAfterIsolationAsync = null)
    {
        var routeText = SpanishText.FormatRoutes(routeCount);
        ExternalProbeResult probe;
        try
        {
            probe = await runProbeAsync(routeCount, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            probe = new ExternalProbeResult(ProbeVerdict.Timeout, "La sonda externa excedió el tiempo límite.");
        }
        catch (Exception ex)
        {
            probe = new ExternalProbeResult(ProbeVerdict.Inconclusive, $"Error ejecutando sonda externa: {ex.Message}");
        }

        if (isEmergencyRequested() || cancellationToken.IsCancellationRequested)
        {
            var cancelCleanup = await runStagedCleanupAsync(CancellationToken.None).ConfigureAwait(false);
            var mode = cancelCleanup.RequiresRecovery ? OperationalMode.RecoveryRequired : OperationalMode.EmergencyStopped;
            return (false, mode, false, false, $"Activación abortada por parada de emergencia durante verificación externa. {cancelCleanup.SummaryMessage}");
        }

        if (probe.Verdict != ProbeVerdict.Pass)
        {
            var isRawInputEnumOnly = probe.Verdict == ProbeVerdict.Inconclusive
                && string.Equals(probe.Scenario, "GAME_MODE_RAWINPUT_ENUM_VISIBLE", StringComparison.OrdinalIgnoreCase)
                && !probe.RawInputAccessLeakDetected
                && probe.RawInputAccessBlocked
                && probe.AllNonRawLayersIsolated;

            var canRunSupervised = allowSupervisedRawInputPending && isRawInputEnumOnly;
            if (canRunSupervised)
            {
                if (enableRoutingAfterIsolationAsync is not null)
                {
                    await enableRoutingAfterIsolationAsync(cancellationToken).ConfigureAwait(false);
                }

                return (
                    true,
                    OperationalMode.SupervisedDiagnosticActive,
                    false,
                    false,
                    $"Sesión de diagnóstico supervisada (EXPERIMENTAL) activa para {routeText}. La sonda mantuvo INCONCLUSIVE por enumeración RawInput visible; las capas de acceso efectivo quedaron aisladas. NO se declara PASS de aislamiento ni compatibilidad con juegos.");
            }

            var failCleanup = await runStagedCleanupAsync(CancellationToken.None).ConfigureAwait(false);
            var mode = failCleanup.RequiresRecovery
                ? OperationalMode.RecoveryRequired
                : (isRawInputEnumOnly ? OperationalMode.ActivationBlockedInconclusive : OperationalMode.Faulted);
            var label = probe.Verdict switch
            {
                ProbeVerdict.Fail => "FAIL",
                ProbeVerdict.Missing => "MISSING",
                ProbeVerdict.Timeout => "TIMEOUT",
                _ => "INCONCLUSIVE"
            };
            var hint = isRawInputEnumOnly
                ? " Las capas de acceso (XInput, DirectInput8, WinMM, GameInput y HID) están bloqueadas; puedes iniciar manualmente Diagnóstico supervisado."
                : string.Empty;
            return (false, mode, false, false, $"Modo juego bloqueado ({label}): {probe.Message}{hint} {failCleanup.SummaryMessage}");
        }

        if (enableRoutingAfterIsolationAsync is not null)
        {
            await enableRoutingAfterIsolationAsync(cancellationToken).ConfigureAwait(false);
        }

        return (true, OperationalMode.GameModeActive, true, true, $"Modo juego activo para {routeText}. Aislamiento externo verificado ({probe.Message}).");
    }

    public static async Task<StopOperationResult> ExecuteIndependentCleanupAsync(
        bool stopRealEngine,
        bool hadIsolation,
        Func<CancellationToken, Task> stopEngineAsync,
        Func<CancellationToken, Task> neutralizeAsync,
        Func<CancellationToken, Task<int>> removeVirtualsAndReturnRemainingAsync,
        Func<CancellationToken, Task<IsolationSessionOutcome>> restoreHidHideAsync,
        bool isEmergency)
    {
        var errors = new List<string>();
        var engineOk = true;
        var neutralizeOk = true;
        var removeOk = true;
        var hidHideOk = true;
        var requiresRecovery = false;
        var remainingVirtuals = 0;

        if (stopRealEngine)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await stopEngineAsync(cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                engineOk = false;
                requiresRecovery = true;
                errors.Add($"Motor: {ex.Message}");
            }
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await neutralizeAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            neutralizeOk = false;
            errors.Add($"Neutralización: {ex.Message}");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            remainingVirtuals = await removeVirtualsAndReturnRemainingAsync(cts.Token).ConfigureAwait(false);
            if (remainingVirtuals > 0)
            {
                removeOk = false;
                requiresRecovery = true;
                errors.Add($"Virtuales residuales: {remainingVirtuals}");
            }
        }
        catch (Exception ex)
        {
            removeOk = false;
            requiresRecovery = true;
            remainingVirtuals = -1;
            errors.Add($"Eliminación de virtuales: {ex.Message}");
        }

        if (hadIsolation)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var restore = await restoreHidHideAsync(cts.Token).ConfigureAwait(false);
                if (!restore.Succeeded)
                {
                    hidHideOk = false;
                    requiresRecovery = true;
                    errors.Add($"Restauración HidHide: {restore.Message}");
                }
            }
            catch (Exception ex)
            {
                hidHideOk = false;
                requiresRecovery = true;
                errors.Add($"Excepción restaurando HidHide: {ex.Message}");
            }
        }

        var succeeded = engineOk && neutralizeOk && removeOk && hidHideOk && !requiresRecovery;
        var summary = BuildStopSummary(isEmergency, succeeded, requiresRecovery, engineOk, neutralizeOk, removeOk, hidHideOk, remainingVirtuals, errors);
        return new StopOperationResult(
            succeeded,
            requiresRecovery,
            engineOk,
            neutralizeOk,
            removeOk,
            hidHideOk,
            remainingVirtuals,
            errors,
            summary);
    }

    private static string BuildStopSummary(
        bool isEmergency,
        bool succeeded,
        bool requiresRecovery,
        bool engineOk,
        bool neutralizeOk,
        bool removeOk,
        bool hidHideOk,
        int remainingVirtuals,
        IReadOnlyList<string> errors)
    {
        var action = isEmergency ? "PARADA DE EMERGENCIA" : "Detención";
        if (succeeded)
        {
            return $"{action} completada: salidas neutralizadas, 0 virtuales activos y aislamiento restaurado.";
        }

        var parts = new List<string>();
        if (!engineOk)
        {
            parts.Add("falló detención del motor");
        }

        if (!neutralizeOk)
        {
            parts.Add("falló neutralización");
        }

        if (!removeOk)
        {
            parts.Add(remainingVirtuals > 0
                ? $"quedan {SpanishText.FormatVirtualControllers(remainingVirtuals)} sin eliminar"
                : "falló eliminación de virtuales");
        }

        if (!hidHideOk)
        {
            parts.Add("recuperación manual de HidHide requerida");
        }
        else if (requiresRecovery)
        {
            parts.Add("recuperación manual requerida");
        }

        var detail = errors.Count > 0 ? $" Detalle: {string.Join(" | ", errors)}" : string.Empty;
        return $"{action} INCOMPLETA: {string.Join(", ", parts)}.{detail}";
    }
}
