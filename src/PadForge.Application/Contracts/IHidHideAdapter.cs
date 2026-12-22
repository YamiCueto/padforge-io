using PadForge.Application.Models;

namespace PadForge.Application.Contracts;

public interface IHidHideAdapter
{
    IReadOnlyList<IsolationOperationLogEntry> RecentLogs { get; }

    HidHideInstallationInfo DetectInstallation();

    Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<IsolationGamingDevice>> ListGamingDevicesAsync(CancellationToken cancellationToken);

    Task RegisterApplicationAsync(string executablePath, CancellationToken cancellationToken);

    Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken);

    Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken);

    Task UnhideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken);

    Task SetCloakingEnabledAsync(bool enabled, CancellationToken cancellationToken);
}
