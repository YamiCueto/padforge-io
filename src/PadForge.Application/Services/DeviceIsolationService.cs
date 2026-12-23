using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class DeviceIsolationService : IDeviceIsolation
{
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

    public Task<IsolationRecoveryRecord?> GetPendingRecoveryAsync(CancellationToken cancellationToken) =>
        _recoveryService.GetPendingRecordAsync(cancellationToken);

    public Task<IsolationSessionOutcome> RecoverPendingAsync(CancellationToken cancellationToken) =>
        _recoveryService.RecoverPendingAsync(cancellationToken);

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
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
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
        var waitToken = cancellationToken.CanBeCanceled ? boundedCts.Token : cancellationToken;
        await _gate.WaitAsync(waitToken).ConfigureAwait(false);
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
