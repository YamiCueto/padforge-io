using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IDevicePreferencesStore
{
    Task<IReadOnlyList<DevicePreferences>> LoadAllAsync(CancellationToken cancellationToken);

    Task SaveAllAsync(IReadOnlyList<DevicePreferences> preferences, CancellationToken cancellationToken);
}
