using System.Collections.Concurrent;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Infrastructure.Simulation;

public sealed class SimulatedDeviceIsolation : IDeviceIsolation
{
    private readonly ConcurrentDictionary<string, byte> _isolatedKeys = new(StringComparer.Ordinal);

    public Task<bool> IsIsolatedAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var isIsolated = identity.IsEligibleForCapture
            && _isolatedKeys.ContainsKey(identity.PersistentKey);
        return Task.FromResult(isIsolated);
    }

    public Task<IsolationResult> IsolateAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!identity.IsEligibleForCapture)
        {
            return Task.FromResult(new IsolationResult(
                false,
                "Device is not an eligible physical input device."));
        }

        _isolatedKeys[identity.PersistentKey] = 0;
        return Task.FromResult(new IsolationResult(true, "Simulated isolation applied."));
    }

    public Task ReleaseAsync(DeviceIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(identity.PersistentKey))
        {
            _isolatedKeys.TryRemove(identity.PersistentKey, out _);
        }

        return Task.CompletedTask;
    }

    public Task ReleaseAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _isolatedKeys.Clear();
        return Task.CompletedTask;
    }
}
