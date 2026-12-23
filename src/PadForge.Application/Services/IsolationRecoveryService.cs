using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class IsolationRecoveryService
{
    private readonly IHidHideAdapter _adapter;
    private readonly IIsolationRecoveryStore _store;
    private readonly IStructuredLogger _logger;

    public IsolationRecoveryService(
        IHidHideAdapter adapter,
        IIsolationRecoveryStore store,
        IStructuredLogger? logger = null)
    {
        _adapter = adapter;
        _store = store;
        _logger = logger ?? NullStructuredLogger.Instance;
    }

    public async Task<IsolationRecoveryRecord?> GetPendingRecordAsync(CancellationToken cancellationToken)
    {
        var record = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (record is { IsCompleted: false })
        {
            _logger.Log(
                StructuredLogLevel.Warning,
                "IsolationRecovery",
                "RecoveryPending",
                $"Registro de recuperación pendiente detectado: sesión '{record.SessionId}'.",
                result: "Pending",
                detailsJson: JsonSerializer.Serialize(new
                {
                    record.SessionId,
                    record.CreatedUtc,
                    record.ProcessId,
                    record.ChangedCloakState,
                    addedDeviceCount = record.AddedHiddenDevices.Count,
                    addedAppCount = record.AddedApplications.Count,
                    originalCloak = record.OriginalState.IsCloakingEnabled
                }));
            return record;
        }

        return null;
    }

    public async Task<IsolationSessionOutcome> RecoverPendingAsync(CancellationToken cancellationToken)
    {
        var pending = await GetPendingRecordAsync(cancellationToken).ConfigureAwait(false);
        if (pending is null)
        {
            return new IsolationSessionOutcome(true, false, "Sin sesiones de aislamiento pendientes de recuperación.", null);
        }

        return await RestoreRecordAsync(pending, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IsolationSessionOutcome> RestoreRecordAsync(IsolationRecoveryRecord record, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        _logger.Log(
            StructuredLogLevel.Information,
            "IsolationRecovery",
            "RestoreStarted",
            $"Iniciando restauración de sesión '{record.SessionId}'.",
            detailsJson: JsonSerializer.Serialize(new
            {
                sessionId = record.SessionId,
                addedDevices = record.AddedHiddenDevices,
                addedApplications = record.AddedApplications,
                changedCloakState = record.ChangedCloakState,
                originalCloak = record.OriginalState.IsCloakingEnabled
            }));

        try
        {
            var current = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);
            var hasOwnedMutations = record.ChangedCloakState
                || record.AddedHiddenDevices.Count > 0
                || record.AddedApplications.Count > 0;
            var hadPreexistingForeignCloak = record.OriginalState.IsCloakingEnabled && !hasOwnedMutations;
            var mutatedAny = false;

            foreach (var device in record.AddedHiddenDevices)
            {
                if (current.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase)
                    && !record.OriginalState.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase))
                {
                    mutatedAny = true;
                    try
                    {
                        await _adapter.UnhideDeviceAsync(device, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"No se pudo mostrar '{device}': {ex.Message}");
                    }
                }
            }

            foreach (var app in record.AddedApplications)
            {
                if (current.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase)
                    && !record.OriginalState.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase))
                {
                    mutatedAny = true;
                    try
                    {
                        await _adapter.UnregisterApplicationAsync(app, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"No se pudo desregistrar '{app}': {ex.Message}");
                    }
                }
            }

            if (record.ChangedCloakState && current.IsCloakingEnabled != record.OriginalState.IsCloakingEnabled)
            {
                mutatedAny = true;
                try
                {
                    await _adapter.SetCloakingEnabledAsync(record.OriginalState.IsCloakingEnabled, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add($"No se pudo restaurar el estado de ocultamiento: {ex.Message}");
                }
            }

            var verified = mutatedAny
                ? await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false)
                : current;

            foreach (var device in record.AddedHiddenDevices)
            {
                if (!record.OriginalState.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase)
                    && verified.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Dispositivo aún oculto tras restaurar: {device}");
                }
            }

            foreach (var app in record.AddedApplications)
            {
                if (!record.OriginalState.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase)
                    && verified.AllowedApplications.Contains(app, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Aplicación aún autorizada tras restaurar: {app}");
                }
            }

            if (record.ChangedCloakState && verified.IsCloakingEnabled != record.OriginalState.IsCloakingEnabled)
            {
                errors.Add("El estado global de ocultamiento no coincide con el inicial.");
            }

            if (errors.Count == 0)
            {
                await _store.DeleteAsync(cancellationToken).ConfigureAwait(false);
                var message = hadPreexistingForeignCloak
                    ? "Cambios propios revertidos; se preservó el ocultamiento preexistente de HidHide (propiedad desconocida o sesión previa)."
                    : "Configuración original de HidHide restaurada y verificada.";
                _logger.Log(
                    hadPreexistingForeignCloak ? StructuredLogLevel.Warning : StructuredLogLevel.Information,
                    "IsolationRecovery",
                    hadPreexistingForeignCloak ? "RestorePreservedPreexisting" : "RestoreCompleted",
                    message,
                    result: hadPreexistingForeignCloak ? "PreservedPreexisting" : "Restored",
                    detailsJson: JsonSerializer.Serialize(new
                    {
                        sessionId = record.SessionId,
                        verifiedCloak = verified.IsCloakingEnabled,
                        verifiedHiddenDevices = verified.HiddenDeviceInstancePaths,
                        verifiedAllowedApps = verified.AllowedApplications
                    }));
                return new IsolationSessionOutcome(true, false, message, verified);
            }

            var joined = string.Join(" ", errors);
            _logger.Log(
                StructuredLogLevel.Error,
                "IsolationRecovery",
                "RestoreIncomplete",
                $"Restauración incompleta de HidHide; registro de recuperación conservado: {joined}",
                result: "RecoveryRequired");
            return new IsolationSessionOutcome(false, true, joined, verified);
        }
        catch (Exception ex)
        {
            _logger.Log(
                StructuredLogLevel.Critical,
                "IsolationRecovery",
                "RestoreException",
                $"Error durante recuperación de HidHide; registro conservado: {ex.Message}",
                result: "RecoveryRequired");
            return new IsolationSessionOutcome(false, true, $"Error durante recuperación de HidHide: {ex.Message}", null);
        }
    }
}
