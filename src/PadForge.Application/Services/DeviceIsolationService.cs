using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class DeviceIsolationService : IDeviceIsolation
{
    private static readonly TimeSpan GateAcquireTimeout = TimeSpan.FromSeconds(5);
    private readonly IHidHideAdapter _adapter;
    private readonly IIsolationRecoveryStore _recoveryStore;
    private readonly IsolationRecoveryService _recoveryService;
    private readonly IStructuredLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IsolationRecoveryRecord? _activeRecord;

    public DeviceIsolationService(
        IHidHideAdapter adapter,
        IIsolationRecoveryStore recoveryStore,
        IsolationRecoveryService recoveryService,
        IStructuredLogger? logger = null)
    {
        _adapter = adapter;
        _recoveryStore = recoveryStore;
        _recoveryService = recoveryService;
        _logger = logger ?? NullStructuredLogger.Instance;
    }

    public bool LastSessionDetectedPreexistingCloak { get; private set; }

    public IsolationRecoveryRecord? ActiveRecord => _activeRecord;

    public IReadOnlyList<IsolationOperationLogEntry> RecentLogs => _adapter.RecentLogs;

    public HidHideInstallationInfo DetectInstallation() => _adapter.DetectInstallation();

    public async Task<IsolationRecoveryRecord?> GetPendingRecoveryAsync(CancellationToken cancellationToken)
    {
        var entered = await _gate.WaitAsync(GateAcquireTimeout, cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            throw new TimeoutException("Timeout adquiriendo bloqueo de aislamiento al consultar recuperación pendiente.");
        }

        try
        {
            return await _recoveryService.GetPendingRecordAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IsolationSessionOutcome> RecoverPendingAsync(CancellationToken cancellationToken)
    {
        var entered = await _gate.WaitAsync(GateAcquireTimeout, cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, true, "No se pudo adquirir bloqueo de aislamiento (timeout).", null);
        }

        try
        {
            var outcome = await _recoveryService.RecoverPendingAsync(cancellationToken).ConfigureAwait(false);
            if (outcome.Succeeded)
            {
                _activeRecord = null;
            }

            return outcome;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<HidHideOrphanDiagnosis> DiagnoseOrphanStateAsync(
        string? padForgeExecutablePath,
        CancellationToken cancellationToken)
    {
        var entered = await _gate.WaitAsync(GateAcquireTimeout, cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new HidHideOrphanDiagnosis(false, false, false, false, null, false, [], [], [], "Timeout adquiriendo bloqueo de aislamiento.");
        }

        try
        {
            return await DiagnoseOrphanStateCoreAsync(padForgeExecutablePath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HidHideOrphanDiagnosis> DiagnoseOrphanStateCoreAsync(
        string? padForgeExecutablePath,
        CancellationToken cancellationToken)
    {
        var install = _adapter.DetectInstallation();
        var pending = await _recoveryStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        var hasPending = pending is { IsCompleted: false };

        if (!install.IsInstalled)
        {
            return new HidHideOrphanDiagnosis(
                false,
                false,
                false,
                hasPending,
                hasPending ? pending?.SessionId : null,
                false,
                [],
                [],
                [],
                install.Reason);
        }

        var state = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
        var foreignApps = state.AllowedApplications
            .Where(a => !a.EndsWith("HidHideCLI.exe", StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(padForgeExecutablePath)
                    || !string.Equals(a, padForgeExecutablePath, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var isOrphan = state.IsCloakingEnabled && (_activeRecord is null);
        var summary = (hasPending, isOrphan, state.IsCloakingEnabled) switch
        {
            (true, true, _) => $"Estado huérfano y recuperación pendiente (sesión '{pending!.SessionId}'): cloak ON con {SpanishText.FormatDevices(state.HiddenDeviceInstancePaths.Count)} ocultos y {foreignApps.Length} app(s) externa(s).",
            (true, false, _) => $"Recuperación pendiente (sesión '{pending!.SessionId}'): cloak={(state.IsCloakingEnabled ? "ON" : "OFF")}.",
            (false, true, _) => $"Estado huérfano en HidHide sin registro de recuperación: cloak ON con {SpanishText.FormatDevices(state.HiddenDeviceInstancePaths.Count)} ocultos y {foreignApps.Length} app(s) externa(s).",
            (_, _, false) => $"HidHide limpio (cloak OFF, {SpanishText.FormatDevices(state.HiddenDeviceInstancePaths.Count)} ocultos en lista).",
            _ => $"HidHide activo en sesión actual ({SpanishText.FormatDevices(state.HiddenDeviceInstancePaths.Count)} ocultos)."
        };

        _logger.Log(
            isOrphan || hasPending ? StructuredLogLevel.Warning : StructuredLogLevel.Information,
            "Isolation",
            "OrphanDiagnosisCompleted",
            summary,
            result: isOrphan || hasPending ? "AttentionRequired" : "Clean",
            detailsJson: JsonSerializer.Serialize(new
            {
                state.IsCloakingEnabled,
                state.IsInverseCloakEnabled,
                hasPending,
                pendingSessionId = pending?.SessionId,
                state.HiddenDeviceInstancePaths,
                state.AllowedApplications,
                foreignApps
            }));

        return new HidHideOrphanDiagnosis(
            true,
            state.IsCloakingEnabled,
            state.IsInverseCloakEnabled,
            hasPending,
            hasPending ? pending?.SessionId : null,
            isOrphan,
            state.HiddenDeviceInstancePaths,
            state.AllowedApplications,
            foreignApps,
            summary);
    }

    public async Task<IsolationSessionOutcome> ExplicitRestoreBaselineAsync(
        IReadOnlyList<string> devicesToUnhide,
        bool disableCloak,
        CancellationToken cancellationToken,
        bool allowForeignReset = false)
    {
        var entered = await _gate.WaitAsync(GateAcquireTimeout, cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, true, "No se pudo adquirir bloqueo de aislamiento para restaurar estado base.", null);
        }

        try
        {
            var pending = await _recoveryStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            var activeOrPending = _activeRecord ?? (pending is { IsCompleted: false } ? pending : null);

            IsolationStateSnapshot liveState;
            try
            {
                liveState = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var readErr = $"No se pudo revalidar el estado actual de HidHide: {ex.Message}";
                _logger.Log(StructuredLogLevel.Error, "IsolationRecovery", "ExplicitBaselineReadFailed", readErr, result: "RecoveryRequired");
                return new IsolationSessionOutcome(false, true, readErr, null);
            }

            if (disableCloak && !allowForeignReset)
            {
                var ownedCloakChange = activeOrPending is { ChangedCloakState: true };
                if (!ownedCloakChange)
                {
                    return new IsolationSessionOutcome(
                        false,
                        activeOrPending is not null,
                        "Bloqueado: no se desactivará el ocultamiento global de HidHide sin autorización explícita porque no fue activado por la sesión actual.",
                        liveState);
                }
            }

            var requestedDistinct = devicesToUnhide
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (!allowForeignReset)
            {
                var ownedDevices = activeOrPending is null
                    ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(activeOrPending.AddedHiddenDevices, StringComparer.OrdinalIgnoreCase);

                var foreignRequested = requestedDistinct.Where(d => !ownedDevices.Contains(d)).ToArray();
                if (foreignRequested.Length > 0)
                {
                    return new IsolationSessionOutcome(
                        false,
                        activeOrPending is not null,
                        $"Bloqueado: intento de mostrar {foreignRequested.Length} dispositivo(s) ajenos sin autorización explícita.",
                        liveState);
                }
            }

            var errors = new List<string>();
            _logger.Log(
                StructuredLogLevel.Warning,
                "IsolationRecovery",
                "ExplicitBaselineRestoreStarted",
                $"Restauración explícita (disableCloak={disableCloak}, allowForeignReset={allowForeignReset}, dispositivos={requestedDistinct.Length}).",
                detailsJson: JsonSerializer.Serialize(new { disableCloak, allowForeignReset, devicesToUnhide = requestedDistinct }));

            var mutated = false;
            if (disableCloak && liveState.IsCloakingEnabled)
            {
                mutated = true;
                try
                {
                    await _adapter.SetCloakingEnabledAsync(false, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add($"No se pudo desactivar el ocultamiento: {ex.Message}");
                }
            }

            var targetsPresent = requestedDistinct
                .Where(path => liveState.HiddenDeviceInstancePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                .ToArray();

            foreach (var path in targetsPresent)
            {
                mutated = true;
                try
                {
                    await _adapter.UnhideDeviceAsync(path, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add($"No se pudo mostrar '{path}': {ex.Message}");
                }
            }

            IsolationStateSnapshot verified;
            if (!mutated)
            {
                verified = liveState;
            }
            else
            {
                try
                {
                    verified = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add($"No se pudo verificar el estado tras restaurar: {ex.Message}");
                    var failMsg = string.Join(" ", errors);
                    _logger.Log(StructuredLogLevel.Error, "IsolationRecovery", "ExplicitBaselineVerifyFailed", failMsg, result: "RecoveryRequired");
                    return new IsolationSessionOutcome(false, true, failMsg, null);
                }
            }

            if (disableCloak && verified.IsCloakingEnabled)
            {
                errors.Add("HidHide aún informa --cloak-on tras intentar desactivarlo.");
            }

            foreach (var path in requestedDistinct)
            {
                if (verified.HiddenDeviceInstancePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Dispositivo aún oculto: {path}");
                }
            }

            if (activeOrPending is not null)
            {
                foreach (var device in activeOrPending.AddedHiddenDevices)
                {
                    if (!activeOrPending.OriginalState.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase)
                        && verified.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase))
                    {
                        var devErr = $"Dispositivo propio aún oculto en HidHide: {device}";
                        if (!errors.Contains(devErr, StringComparer.OrdinalIgnoreCase))
                        {
                            errors.Add(devErr);
                        }
                    }
                }

                foreach (var app in activeOrPending.AddedApplications)
                {
                    if (!activeOrPending.OriginalState.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase)
                        && verified.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase))
                    {
                        errors.Add($"Aplicación propia aún registrada en HidHide: {app}");
                    }
                }

                if (activeOrPending.ChangedCloakState && verified.IsCloakingEnabled != activeOrPending.OriginalState.IsCloakingEnabled)
                {
                    errors.Add("El estado de ocultamiento global no coincide con el estado inicial de la sesión.");
                }
            }

            if (errors.Count == 0)
            {
                if (pending is not null)
                {
                    await _recoveryStore.DeleteAsync(cancellationToken).ConfigureAwait(false);
                }

                _activeRecord = null;
                var msg = "Estado base de HidHide restaurado y verificado explícitamente (aplicaciones externas preservadas).";
                _logger.Log(StructuredLogLevel.Information, "IsolationRecovery", "ExplicitBaselineRestoreCompleted", msg, result: "Restored");
                return new IsolationSessionOutcome(true, false, msg, verified);
            }

            var errMsg = string.Join(" ", errors);
            _logger.Log(StructuredLogLevel.Error, "IsolationRecovery", "ExplicitBaselineRestoreIncomplete", errMsg, result: "RecoveryRequired");
            return new IsolationSessionOutcome(false, true, errMsg, verified);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> IsIsolatedAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        if (!identity.IsEligibleForCapture)
        {
            return false;
        }

        var state = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
        return state.IsCloakingEnabled
            && !state.IsInverseCloakEnabled
            && state.HiddenDeviceInstancePaths.Any(p => MatchesIdentity(p, identity));
    }

    public async Task<IsolationResult> IsolateAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        var outcome = await BeginSessionAsync(
            [identity],
            Environment.ProcessPath ?? string.Empty,
            [],
            cancellationToken).ConfigureAwait(false);
        return new IsolationResult(outcome.Succeeded, outcome.Message);
    }

    public async Task ReleaseAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        await ReleaseAllAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReleaseAllAsync(CancellationToken cancellationToken)
    {
        await EndSessionAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IsolationSessionOutcome> BeginSessionAsync(
        IReadOnlyList<DeviceIdentity> selectedPhysicalIdentities,
        string padForgeExecutablePath,
        IReadOnlyList<string> ownedVirtualIds,
        CancellationToken cancellationToken)
    {
        var entered = await _gate.WaitAsync(GateAcquireTimeout, cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, false, "No se pudo adquirir bloqueo de aislamiento (timeout).", null);
        }

        try
        {
            if (_activeRecord is not null)
            {
                var activeMsg = $"Bloqueado: ya existe una sesión de aislamiento activa ('{_activeRecord.SessionId}'). Finalízala antes de iniciar otra.";
                _logger.Log(StructuredLogLevel.Warning, "Isolation", "DuplicateSessionBlocked", activeMsg, result: "Blocked");
                return new IsolationSessionOutcome(false, false, activeMsg, null);
            }

            var pending = await _recoveryStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (pending is { IsCompleted: false })
            {
                var pendingMsg = $"Bloqueado: existe un registro de recuperación pendiente ('{pending.SessionId}'). Recupéralo antes de iniciar una nueva sesión.";
                _logger.Log(StructuredLogLevel.Warning, "Isolation", "PendingRecoveryBlocked", pendingMsg, result: "Blocked");
                return new IsolationSessionOutcome(false, true, pendingMsg, null);
            }

            var install = _adapter.DetectInstallation();
            if (!install.IsInstalled)
            {
                return new IsolationSessionOutcome(false, false, install.Reason, null);
            }

            if (string.IsNullOrWhiteSpace(padForgeExecutablePath) || !padForgeExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return new IsolationSessionOutcome(false, false, "Ruta ejecutable de PADFORGE no válida para autorización en HidHide.", null);
            }

            if (selectedPhysicalIdentities.Count == 0)
            {
                return new IsolationSessionOutcome(false, false, "No hay mandos físicos seleccionados para aislar.", null);
            }

            var ownedVirtualPnpIds = new HashSet<string>(
                ownedVirtualIds.Where(v => !string.IsNullOrWhiteSpace(v) && !v.StartsWith("virtual:", StringComparison.OrdinalIgnoreCase)),
                StringComparer.OrdinalIgnoreCase);

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenInstanceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var id in selectedPhysicalIdentities)
            {
                if (id.Origin != DeviceOrigin.Physical || !id.IsEligibleForCapture)
                {
                    return new IsolationSessionOutcome(false, false, $"Bloqueado: '{id.InstanceId}' no es un dispositivo físico verificable.", null);
                }

                if (!seenKeys.Add(id.PersistentKey) || !seenInstanceIds.Add(id.InstanceId))
                {
                    return new IsolationSessionOutcome(false, false, $"Bloqueado: identidad duplicada o ambigua detectada ('{id.InstanceId}').", null);
                }

                if (ownedVirtualPnpIds.Contains(id.InstanceId))
                {
                    return new IsolationSessionOutcome(false, false, $"Bloqueado: intento de ocultar un mando virtual propio ('{id.InstanceId}').", null);
                }
            }

            var originalState = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
            _logger.Log(
                StructuredLogLevel.Information,
                "Isolation",
                "OriginalStateCaptured",
                $"Estado original de HidHide capturado (cloak={originalState.IsCloakingEnabled}, inv={originalState.IsInverseCloakEnabled}, apps={originalState.AllowedApplications.Count}, hidden={originalState.HiddenDeviceInstancePaths.Count}).",
                detailsJson: JsonSerializer.Serialize(new
                {
                    originalState.IsCloakingEnabled,
                    originalState.IsInverseCloakEnabled,
                    originalState.AllowedApplications,
                    originalState.HiddenDeviceInstancePaths
                }));

            if (originalState.IsInverseCloakEnabled)
            {
                _logger.Log(StructuredLogLevel.Warning, "Isolation", "InverseCloakBlocked", "Activación bloqueada: HidHide tiene --inv-on activo.", result: "Blocked");
                return new IsolationSessionOutcome(
                    false,
                    false,
                    "HidHide tiene activado el modo de ocultamiento inverso (--inv-on), incompatible con Modo Juego. Desactívalo manualmente primero.",
                    originalState);
            }

            var gamingDevices = await _adapter.ListGamingDevicesAsync(cancellationToken).ConfigureAwait(false);
            var resolution = ResolveTargetsPerIdentity(selectedPhysicalIdentities, gamingDevices, ownedVirtualPnpIds);
            if (!resolution.Succeeded)
            {
                _logger.Log(StructuredLogLevel.Error, "Isolation", "TargetResolutionFailed", resolution.ErrorMessage, result: "Failed");
                return new IsolationSessionOutcome(false, false, resolution.ErrorMessage, originalState);
            }

            var targetsToHide = resolution.AllTargetPaths;
            var addedApps = new List<string>();
            var addedDevices = new List<string>();
            var preexistingTargets = new List<string>();
            var willEnableCloak = !originalState.IsCloakingEnabled;

            if (!originalState.AllowedApplications.Contains(padForgeExecutablePath, StringComparer.OrdinalIgnoreCase))
            {
                addedApps.Add(padForgeExecutablePath);
            }

            foreach (var path in targetsToHide)
            {
                if (!originalState.HiddenDeviceInstancePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    addedDevices.Add(path);
                }
                else
                {
                    preexistingTargets.Add(path);
                }
            }

            LastSessionDetectedPreexistingCloak = originalState.IsCloakingEnabled || preexistingTargets.Count > 0;
            if (LastSessionDetectedPreexistingCloak)
            {
                _logger.Log(
                    StructuredLogLevel.Warning,
                    "Isolation",
                    "PreexistingStateDetected",
                    $"Configuración preexistente o de propiedad desconocida detectada en HidHide (cloak={originalState.IsCloakingEnabled}, dispositivosYaOcultos={preexistingTargets.Count}). PADFORGE preservará esos cambios al restaurar.",
                    result: "PreexistingDetected",
                    detailsJson: JsonSerializer.Serialize(new
                    {
                        originalCloak = originalState.IsCloakingEnabled,
                        preexistingTargets,
                        selectedInstances = selectedPhysicalIdentities.Select(i => i.InstanceId).ToArray()
                    }));
            }

            var record = new IsolationRecoveryRecord(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                Environment.ProcessId,
                originalState,
                addedApps,
                addedDevices,
                ownedVirtualIds.ToArray(),
                willEnableCloak,
                false);

            await _recoveryStore.SaveAsync(record, cancellationToken).ConfigureAwait(false);
            _activeRecord = record;
            _logger.Log(
                StructuredLogLevel.Information,
                "Isolation",
                "RecoveryRecordSaved",
                $"Registro de recuperación '{record.SessionId}' persistido antes de modificar HidHide.",
                detailsJson: JsonSerializer.Serialize(new
                {
                    sessionId = record.SessionId,
                    addedApps,
                    addedDevices,
                    targetsToHide,
                    willEnableCloak,
                    ownedVirtualIds
                }));

            try
            {
                foreach (var app in addedApps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _adapter.RegisterApplicationAsync(app, cancellationToken).ConfigureAwait(false);
                }

                foreach (var device in addedDevices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _adapter.HideDeviceAsync(device, cancellationToken).ConfigureAwait(false);
                }

                if (willEnableCloak)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _adapter.SetCloakingEnabledAsync(true, cancellationToken).ConfigureAwait(false);
                }

                var verified = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
                if (!verified.IsCloakingEnabled || verified.IsInverseCloakEnabled)
                {
                    throw new InvalidOperationException("HidHide no confirmó el estado de ocultamiento esperado.");
                }

                if (!verified.AllowedApplications.Contains(padForgeExecutablePath, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("HidHide no confirmó la autorización del ejecutable de PADFORGE.");
                }

                foreach (var path in targetsToHide)
                {
                    if (!verified.HiddenDeviceInstancePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"HidHide no confirmó el ocultamiento de '{path}'.");
                    }
                }

                var appliedMessage = LastSessionDetectedPreexistingCloak
                    ? $"Configuración de HidHide aplicada para {SpanishText.FormatDevices(targetsToHide.Count)} ({SpanishText.FormatRoutes(selectedPhysicalIdentities.Count)}). Aviso: se detectó estado previo en HidHide que no se sobrescribirá al restaurar."
                    : $"Configuración de HidHide aplicada para {SpanishText.FormatDevices(targetsToHide.Count)} ({SpanishText.FormatRoutes(selectedPhysicalIdentities.Count)}).";

                _logger.Log(
                    StructuredLogLevel.Information,
                    "Isolation",
                    "SessionApplied",
                    appliedMessage,
                    result: "Applied",
                    detailsJson: JsonSerializer.Serialize(new
                    {
                        sessionId = record.SessionId,
                        verifiedCloak = verified.IsCloakingEnabled,
                        targetsToHide,
                        authorizedApps = verified.AllowedApplications,
                        preexistingCloakDetected = LastSessionDetectedPreexistingCloak
                    }));

                return new IsolationSessionOutcome(
                    true,
                    false,
                    appliedMessage,
                    verified);
            }
            catch (Exception ex)
            {
                using var rollbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                var rollback = await _recoveryService.RestoreRecordAsync(record, rollbackTimeout.Token).ConfigureAwait(false);
                _activeRecord = rollback.Succeeded ? null : record;
                return new IsolationSessionOutcome(
                    false,
                    !rollback.Succeeded,
                    rollback.Succeeded
                        ? $"Fallo al activar aislamiento (rollback aplicado): {ex.Message}"
                        : $"Fallo al activar aislamiento y rollback incompleto: {ex.Message} | {rollback.Message}",
                    rollback.VerifiedState);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IsolationSessionOutcome> EndSessionAsync(CancellationToken cancellationToken)
    {
        using var boundedCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var entered = await _gate.WaitAsync(TimeSpan.FromSeconds(5), boundedCts.Token).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, true, "Timeout adquiriendo bloqueo de aislamiento para finalizar sesión.", null);
        }

        try
        {
            var record = _activeRecord ?? await _recoveryStore.LoadAsync(boundedCts.Token).ConfigureAwait(false);
            if (record is null)
            {
                return new IsolationSessionOutcome(true, false, "Sin sesión de aislamiento activa.", null);
            }

            var outcome = await _recoveryService.RestoreRecordAsync(record, boundedCts.Token).ConfigureAwait(false);
            if (outcome.Succeeded)
            {
                _activeRecord = null;
            }

            return outcome;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static TargetResolutionResult ResolveTargetsPerIdentity(
        IReadOnlyList<DeviceIdentity> identities,
        IReadOnlyList<IsolationGamingDevice> gamingDevices,
        IReadOnlySet<string> ownedVirtualPnpIds)
    {
        var claimedTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var orderedPaths = new List<string>();

        foreach (var identity in identities)
        {
            var matchesForIdentity = new List<string>();

            foreach (var gd in gamingDevices)
            {
                if (!gd.Present || !gd.GamingDevice)
                {
                    continue;
                }

                if (IsForbiddenTarget(gd, ownedVirtualPnpIds))
                {
                    continue;
                }

                if (!MatchesGamingDevice(gd, identity))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(gd.DeviceInstancePath)
                    && !matchesForIdentity.Contains(gd.DeviceInstancePath, StringComparer.OrdinalIgnoreCase))
                {
                    matchesForIdentity.Add(gd.DeviceInstancePath);
                }

                if (!string.IsNullOrWhiteSpace(gd.BaseContainerDeviceInstancePath)
                    && gd.BaseContainerDeviceInstancePath.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)
                    && !matchesForIdentity.Contains(gd.BaseContainerDeviceInstancePath, StringComparer.OrdinalIgnoreCase))
                {
                    matchesForIdentity.Add(gd.BaseContainerDeviceInstancePath);
                }
            }

            if (matchesForIdentity.Count == 0)
            {
                return TargetResolutionResult.Fail(
                    $"Resolución incompleta: no se encontró ninguna instancia HID activa elegible en HidHide para '{identity.DisplayName}' ({identity.InstanceId}).");
            }

            foreach (var targetPath in matchesForIdentity)
            {
                if (claimedTargets.TryGetValue(targetPath, out var existingOwner)
                    && !string.Equals(existingOwner, identity.PersistentKey, StringComparison.OrdinalIgnoreCase))
                {
                    return TargetResolutionResult.Fail(
                        $"Resolución ambigua: la instancia '{targetPath}' coincide con dos mandos seleccionados distintos.");
                }

                claimedTargets[targetPath] = identity.PersistentKey;
                if (!orderedPaths.Contains(targetPath, StringComparer.OrdinalIgnoreCase))
                {
                    orderedPaths.Add(targetPath);
                }
            }
        }

        return TargetResolutionResult.Ok(orderedPaths);
    }

    private static bool IsForbiddenTarget(IsolationGamingDevice device, IReadOnlySet<string> ownedVirtualPnpIds)
    {
        var inst = device.DeviceInstancePath;
        var basePath = device.BaseContainerDeviceInstancePath;

        if (string.IsNullOrWhiteSpace(inst))
        {
            return true;
        }

        if (device.Usage.Contains("Keyboard", StringComparison.OrdinalIgnoreCase)
            || device.Usage.Contains("Mouse", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (basePath.StartsWith("ROOT\\SYSTEM\\", StringComparison.OrdinalIgnoreCase)
            || basePath.StartsWith("ROOT\\USB\\", StringComparison.OrdinalIgnoreCase)
            || basePath.StartsWith("VHF\\", StringComparison.OrdinalIgnoreCase)
            || basePath.Contains("ROOT_HUB", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ownedVirtualPnpIds.Contains(inst)
            || (!string.IsNullOrWhiteSpace(basePath) && ownedVirtualPnpIds.Contains(basePath));
    }

    private static bool MatchesGamingDevice(IsolationGamingDevice gd, DeviceIdentity identity) =>
        string.Equals(gd.BaseContainerDeviceInstancePath, identity.InstanceId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(gd.DeviceInstancePath, identity.InstanceId, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesIdentity(string instancePath, DeviceIdentity identity) =>
        string.Equals(instancePath, identity.InstanceId, StringComparison.OrdinalIgnoreCase);

    private sealed record TargetResolutionResult(bool Succeeded, IReadOnlyList<string> AllTargetPaths, string ErrorMessage)
    {
        public static TargetResolutionResult Ok(IReadOnlyList<string> paths) => new(true, paths, string.Empty);

        public static TargetResolutionResult Fail(string error) => new(false, [], error);
    }
}
