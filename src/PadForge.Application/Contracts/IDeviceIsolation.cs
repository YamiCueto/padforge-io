using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IDeviceIsolation
{
    Task<bool> IsIsolatedAsync(DeviceIdentity identity, CancellationToken cancellationToken);

    Task<IsolationResult> IsolateAsync(DeviceIdentity identity, CancellationToken cancellationToken);

    Task ReleaseAsync(DeviceIdentity identity, CancellationToken cancellationToken);

    Task ReleaseAllAsync(CancellationToken cancellationToken);
}
