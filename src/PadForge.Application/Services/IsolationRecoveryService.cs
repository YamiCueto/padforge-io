using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class IsolationRecoveryService
{
    private readonly IHidHideAdapter _adapter;
    private readonly IIsolationRecoveryStore _store;

    public IsolationRecoveryService(IHidHideAdapter adapter, IIsolationRecoveryStore store)
    {
        _adapter = adapter;
        _store = store;
    }

    public async Task<IsolationRecoveryRecord?> GetPendingRecordAsync(CancellationToken cancellationToken)
    {
        var record = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        return record is { IsCompleted: false } ? record : null;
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
        try
        {
            var current = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);

            foreach (var device in record.AddedHiddenDevices)
            {
                if (current.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase)
                    && !record.OriginalState.HiddenDeviceInstancePaths.Contains(device, StringComparer.OrdinalIgnoreCase))
                {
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

            if (record.ChangedCloakState)
            {
                try
                {
                    await _adapter.SetCloakingEnabledAsync(record.OriginalState.IsCloakingEnabled, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add($"No se pudo restaurar el estado de ocultamiento: {ex.Message}");
                }
            }

            var verified = await _adapter.GetStateAsync(cancellationToken).ConfigureAwait(false);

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
                return new IsolationSessionOutcome(true, false, "Configuración original de HidHide restaurada y verificada.", verified);
            }

            return new IsolationSessionOutcome(false, true, string.Join(" ", errors), verified);
        }
        catch (Exception ex)
        {
            return new IsolationSessionOutcome(false, true, $"Error durante recuperación de HidHide: {ex.Message}", null);
        }
    }
}
