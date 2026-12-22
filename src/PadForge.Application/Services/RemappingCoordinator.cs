using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class RemappingCoordinator
{
    private readonly IInputCaptureSource _captureSource;
    private readonly IDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly IVirtualGamepadSink _virtualSink;
    private readonly Dictionary<string, MappingProfile> _profiles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _activeVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _neutralizedVirtualDeviceIds = new(StringComparer.Ordinal);

    public RemappingCoordinator(
        IInputCaptureSource captureSource,
        IDeviceIdentityResolver identityResolver,
        IMappingEngine mappingEngine,
        IVirtualGamepadSink virtualSink)
    {
        _captureSource = captureSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _virtualSink = virtualSink;
    }

    public void SetProfile(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profiles[profile.TargetDeviceKey] = profile;
    }

    public void ClearProfile(string targetDeviceKey)
    {
        _profiles.Remove(targetDeviceKey);
    }

    public async Task<IReadOnlyList<DevicePipelineSnapshot>> ProcessOnceAsync(CancellationToken cancellationToken)
    {
        var frames = await _captureSource.ReadFramesAsync(cancellationToken).ConfigureAwait(false);
        var snapshots = new List<DevicePipelineSnapshot>(frames.Count);
        var seenPhysicalKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var frame in frames)
        {
            var identity = _identityResolver.Resolve(frame.Descriptor);

            if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
            {
                snapshots.Add(new DevicePipelineSnapshot(
                    identity,
                    frame.State,
                    GamepadState.Neutral,
                    frame.IsConnected,
                    DeviceProcessingStatus.IgnoredVirtual,
                    null,
                    frame.TimestampTicks,
                    frame.Descriptor));
                continue;
            }

            if (!identity.IsEligibleForCapture)
            {
                snapshots.Add(new DevicePipelineSnapshot(
                    identity,
                    frame.State,
                    GamepadState.Neutral,
                    frame.IsConnected,
                    DeviceProcessingStatus.IgnoredAmbiguous,
                    null,
                    frame.TimestampTicks,
                    frame.Descriptor));
                continue;
            }

            seenPhysicalKeys.Add(identity.PersistentKey);
            var virtualId = ToVirtualDeviceId(identity.PersistentKey);

            if (!frame.IsConnected)
            {
                if (_activeVirtualDeviceIds.Contains(virtualId) && _neutralizedVirtualDeviceIds.Add(virtualId))
                {
                    await _virtualSink.NeutralizeAsync(virtualId, cancellationToken).ConfigureAwait(false);
                }

                snapshots.Add(new DevicePipelineSnapshot(
                    identity,
                    GamepadState.Neutral,
                    GamepadState.Neutral,
                    false,
                    DeviceProcessingStatus.DisconnectedNeutralized,
                    _profiles.TryGetValue(identity.PersistentKey, out var disconnectedProfile)
                        ? disconnectedProfile.ProfileId
                        : null,
                    frame.TimestampTicks,
                    frame.Descriptor));
                continue;
            }

            await _virtualSink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
            _activeVirtualDeviceIds.Add(virtualId);
            _neutralizedVirtualDeviceIds.Remove(virtualId);

            var activeProfile = _profiles.TryGetValue(identity.PersistentKey, out var configured)
                ? configured
                : MappingProfile.Identity("identity", "Passthrough", identity.PersistentKey);

            var mapped = _mappingEngine.Apply(frame.State, activeProfile);
            await _virtualSink.SubmitAsync(virtualId, mapped, cancellationToken).ConfigureAwait(false);

            snapshots.Add(new DevicePipelineSnapshot(
                identity,
                frame.State,
                mapped,
                true,
                DeviceProcessingStatus.Mapped,
                activeProfile.ProfileId,
                frame.TimestampTicks,
                frame.Descriptor));
        }

        foreach (var virtualId in _activeVirtualDeviceIds)
        {
            var physicalKey = virtualId.StartsWith("virtual:", StringComparison.Ordinal)
                ? virtualId["virtual:".Length..]
                : virtualId;

            if (!seenPhysicalKeys.Contains(physicalKey) && _neutralizedVirtualDeviceIds.Add(virtualId))
            {
                await _virtualSink.NeutralizeAsync(virtualId, cancellationToken).ConfigureAwait(false);
            }
        }

        return snapshots;
    }

    public async Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        foreach (var virtualId in _activeVirtualDeviceIds)
        {
            _neutralizedVirtualDeviceIds.Add(virtualId);
        }

        await _virtualSink.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string ToVirtualDeviceId(string persistentKey) => $"virtual:{persistentKey}";
}
