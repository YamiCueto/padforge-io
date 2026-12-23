using System.Collections.Concurrent;
using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class RemappingCoordinator
{
    public const int MaxNeutralizeRetries = 3;

    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private readonly IInputCaptureSource _captureSource;
    private readonly IDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly IVirtualGamepadSink _virtualSink;
    private readonly EngineMetrics? _metrics;
    private readonly IStructuredLogger _logger;
    private readonly Func<IReadOnlyList<string>>? _xinputTraceReader;
    private readonly ConcurrentDictionary<string, MappingProfile> _profiles = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _ownedVirtualDeviceKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GamepadState> _lastLoggedInputByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _neutralizedVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _faultedPhysicalKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _neutralizeAttempts = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _processGate = new(1, 1);
    private HashSet<string>? _allowedPhysicalKeys;
    private readonly object _filterGate = new();

    public RemappingCoordinator(
        IInputCaptureSource captureSource,
        IDeviceIdentityResolver identityResolver,
        IMappingEngine mappingEngine,
        IVirtualGamepadSink virtualSink,
        EngineMetrics? metrics = null,
        IStructuredLogger? logger = null,
        Func<IReadOnlyList<string>>? xinputTraceReader = null)
    {
        _captureSource = captureSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _virtualSink = virtualSink;
        _metrics = metrics;
        _logger = logger ?? NullStructuredLogger.Instance;
        _xinputTraceReader = xinputTraceReader;
    }

    public IReadOnlyList<string> ActiveVirtualDeviceIds
    {
        get
        {
            lock (_filterGate)
            {
                return _activeVirtualDeviceIds.ToArray();
            }
        }
    }

    public void SetProfile(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profiles[profile.TargetDeviceKey] = profile;
    }

    public void ClearProfile(string targetDeviceKey)
    {
        _profiles.TryRemove(targetDeviceKey, out _);
    }

    public void RegisterOwnedVirtualDevice(string deviceKey)
    {
        if (!string.IsNullOrWhiteSpace(deviceKey))
        {
            _ownedVirtualDeviceKeys[deviceKey] = 1;
        }
    }

    public void UnregisterOwnedVirtualDevice(string deviceKey)
    {
        if (!string.IsNullOrWhiteSpace(deviceKey))
        {
            _ownedVirtualDeviceKeys.TryRemove(deviceKey, out _);
        }
    }

    public void SetAllowedPhysicalKeys(IEnumerable<string> persistentKeys)
    {
        lock (_filterGate)
        {
            _allowedPhysicalKeys = new HashSet<string>(persistentKeys, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void ClearAllowedPhysicalKeys()
    {
        lock (_filterGate)
        {
            _allowedPhysicalKeys = null;
        }
    }

    public async Task<IReadOnlyList<DevicePipelineSnapshot>> ProcessOnceAsync(CancellationToken cancellationToken)
    {
        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cycleStart = Stopwatch.GetTimestamp();
            var frames = await _captureSource.ReadFramesAsync(cancellationToken).ConfigureAwait(false);
            var afterRead = Stopwatch.GetTimestamp();

            double profileMs = 0;
            double submitMs = 0;
            var snapshots = new List<DevicePipelineSnapshot>(frames.Count);
            var seenPhysicalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var frame in frames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var identity = _identityResolver.Resolve(frame.Descriptor);

                if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown
                    || IsOwnedVirtual(identity, frame.Descriptor))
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

                if (!IsAllowedPhysicalKey(identity.PersistentKey))
                {
                    continue;
                }

                seenPhysicalKeys.Add(identity.PersistentKey);
                var virtualId = ToVirtualDeviceId(identity.PersistentKey);

                if (!frame.IsConnected || frame.ReadStatus == CaptureReadStatus.Disconnected)
                {
                    await TryNeutralizeTransactionallyAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    _faultedPhysicalKeys.Remove(identity.PersistentKey);
                    var disconnectedSnapshot = new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        false,
                        DeviceProcessingStatus.DisconnectedNeutralized,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor);
                    snapshots.Add(disconnectedSnapshot);
                    continue;
                }

                if (frame.ReadStatus == CaptureReadStatus.PersistentError)
                {
                    _metrics?.RecordError(frame.DiagnosticError ?? $"Persistent read error (0x{frame.ErrorHResult:X8})");
                    _faultedPhysicalKeys.Add(identity.PersistentKey);
                    await TryNeutralizeTransactionallyAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    var errorSnapshot = new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        true,
                        DeviceProcessingStatus.ErrorNeutralized,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor);
                    snapshots.Add(errorSnapshot);
                    continue;
                }

                if (frame.ReadStatus == CaptureReadStatus.TransientError)
                {
                    _metrics?.RecordError(frame.DiagnosticError ?? $"Transient read error (0x{frame.ErrorHResult:X8})");
                    var heldProfileId = GetAssignedProfileId(identity.PersistentKey);
                    var heldState = _faultedPhysicalKeys.Contains(identity.PersistentKey) ? GamepadState.Neutral : frame.State;
                    var heldSnapshot = new DevicePipelineSnapshot(
                        identity,
                        heldState,
                        heldState,
                        true,
                        DeviceProcessingStatus.TransientErrorHeld,
                        heldProfileId,
                        frame.TimestampTicks,
                        frame.Descriptor);
                    snapshots.Add(heldSnapshot);
                    continue;
                }

                if (_faultedPhysicalKeys.Contains(identity.PersistentKey) && frame.ReadStatus == CaptureReadStatus.Idle)
                {
                    await TryNeutralizeTransactionallyAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    var waitingSnapshot = new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        true,
                        DeviceProcessingStatus.ErrorNeutralized,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor);
                    snapshots.Add(waitingSnapshot);
                    continue;
                }

                if (frame.ReadStatus is CaptureReadStatus.Valid or CaptureReadStatus.Recovered)
                {
                    _faultedPhysicalKeys.Remove(identity.PersistentKey);
                }

                var wasActive = _activeVirtualDeviceIds.Contains(virtualId);
                if (!wasActive)
                {
                    await _virtualSink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    lock (_filterGate)
                    {
                        _activeVirtualDeviceIds.Add(virtualId);
                    }
                }

                _neutralizedVirtualDeviceIds.Remove(virtualId);
                _neutralizeAttempts.Remove(virtualId);

                var activeProfile = _profiles.TryGetValue(identity.PersistentKey, out var configured)
                    ? configured
                    : MappingProfile.Identity("identity", "Passthrough", identity.PersistentKey);

                var profStart = Stopwatch.GetTimestamp();
                var mapped = _mappingEngine.Apply(frame.State, activeProfile);
                var profEnd = Stopwatch.GetTimestamp();
                profileMs += (profEnd - profStart) * TicksToMs;

                var subStart = Stopwatch.GetTimestamp();
                var submitResult = "OK";
                try
                {
                    await _virtualSink.SubmitAsync(virtualId, mapped, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    submitResult = $"Error:{ex.Message}";
                    _logger.Log(
                        StructuredLogLevel.Error,
                        "Remapping",
                        "SubmitReportFailed",
                        $"Error enviando reporte a '{virtualId}': {ex.Message}",
                        physicalIdentity: identity.PersistentKey,
                        virtualIdentity: virtualId,
                        profileId: activeProfile.ProfileId,
                        result: submitResult);
                    throw;
                }

                var subEnd = Stopwatch.GetTimestamp();
                var singleSubmitMs = (subEnd - subStart) * TicksToMs;
                submitMs += singleSubmitMs;

                if (_logger.IsRemapTraceEnabled)
                {
                    var changed = !_lastLoggedInputByKey.TryGetValue(identity.PersistentKey, out var previous)
                        || previous.Buttons != frame.State.Buttons
                        || previous.Triggers.Left != frame.State.Triggers.Left
                        || previous.Triggers.Right != frame.State.Triggers.Right;

                    if (changed)
                    {
                        _lastLoggedInputByKey[identity.PersistentKey] = frame.State;
                        var xinputObserved = _xinputTraceReader is null ? null : string.Join(", ", _xinputTraceReader());
                        var s80Tag = string.Equals(activeProfile.ProfileId, "data-frog-s80-efootball", StringComparison.OrdinalIgnoreCase)
                            ? " [DataFrogS80:X->Y,Y->X,A->B,B->A]"
                            : string.Empty;
                        _logger.Log(
                            StructuredLogLevel.Trace,
                            "RemapTrace",
                            "InputTransformed",
                            $"IN=[{frame.State.Buttons}] LT={frame.State.Triggers.Left} RT={frame.State.Triggers.Right} -> OUT=[{mapped.Buttons}] LT={mapped.Triggers.Left} RT={mapped.Triggers.Right}{s80Tag}",
                            durationMs: singleSubmitMs,
                            physicalIdentity: identity.PersistentKey,
                            virtualIdentity: virtualId,
                            profileId: activeProfile.ProfileId,
                            result: submitResult,
                            detailsJson: xinputObserved is null ? null : $"{{\"xinputObserved\":\"{xinputObserved.Replace("\"", "\\\"")}\"}}");
                    }
                }

                var mappedSnapshot = new DevicePipelineSnapshot(
                    identity,
                    frame.State,
                    mapped,
                    true,
                    DeviceProcessingStatus.Mapped,
                    activeProfile.ProfileId,
                    frame.TimestampTicks,
                    frame.Descriptor);
                snapshots.Add(mappedSnapshot);
            }

            foreach (var virtualId in ActiveVirtualDeviceIds)
            {
                var physicalKey = virtualId.StartsWith("virtual:", StringComparison.Ordinal)
                    ? virtualId["virtual:".Length..]
                    : virtualId;

                if (!seenPhysicalKeys.Contains(physicalKey))
                {
                    await TryNeutralizeTransactionallyAsync(virtualId, cancellationToken).ConfigureAwait(false);
                }
            }

            var cycleEnd = Stopwatch.GetTimestamp();
            var inputMs = (afterRead - cycleStart) * TicksToMs;
            var totalMs = (cycleEnd - cycleStart) * TicksToMs;
            _metrics?.RecordCycle(cycleEnd, frames.Count, inputMs, profileMs, submitMs, totalMs);

            if (_captureSource is IInputCaptureEventSource eventSource)
            {
                _metrics?.SetDroppedEvents(eventSource.DroppedEventCount);
            }

            return snapshots;
        }
        finally
        {
            _processGate.Release();
        }
    }

    public async Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        await _processGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ids = ActiveVirtualDeviceIds;
            if (ids.Count == 0)
            {
                await _virtualSink.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            Exception? lastException = null;
            foreach (var virtualId in ids)
            {
                var succeeded = await TryNeutralizeTransactionallyAsync(virtualId, cancellationToken, throwOnCancel: true).ConfigureAwait(false);
                if (!succeeded && lastException is null)
                {
                    lastException = new InvalidOperationException($"Failed to neutralize '{virtualId}'.");
                }
            }

            if (lastException is not null)
            {
                _metrics?.RecordNeutralizeFailure(lastException.Message);
            }
        }
        finally
        {
            _processGate.Release();
        }
    }

    public void ResetTrackedVirtualState()
    {
        lock (_filterGate)
        {
            _activeVirtualDeviceIds.Clear();
            _neutralizedVirtualDeviceIds.Clear();
            _neutralizeAttempts.Clear();
            _faultedPhysicalKeys.Clear();
        }
    }

    private async Task<bool> TryNeutralizeTransactionallyAsync(
        string virtualId,
        CancellationToken cancellationToken,
        bool throwOnCancel = false)
    {
        if (!_activeVirtualDeviceIds.Contains(virtualId) || _neutralizedVirtualDeviceIds.Contains(virtualId))
        {
            return true;
        }

        _neutralizeAttempts.TryGetValue(virtualId, out var attempts);
        if (attempts >= MaxNeutralizeRetries)
        {
            return false;
        }

        try
        {
            if (attempts > 0)
            {
                _metrics?.RecordRetry();
            }

            await _virtualSink.NeutralizeAsync(virtualId, cancellationToken).ConfigureAwait(false);
            _neutralizedVirtualDeviceIds.Add(virtualId);
            _neutralizeAttempts.Remove(virtualId);
            return true;
        }
        catch (OperationCanceledException)
        {
            if (throwOnCancel)
            {
                throw;
            }

            return false;
        }
        catch (Exception ex)
        {
            _neutralizeAttempts[virtualId] = attempts + 1;
            _metrics?.RecordNeutralizeFailure($"Neutralize '{virtualId}' attempt {attempts + 1} failed: {ex.Message}");
            _logger.Log(
                StructuredLogLevel.Error,
                "Remapping",
                "NeutralizeFailed",
                $"Neutralización fallida para '{virtualId}' (intento {attempts + 1}): {ex.Message}",
                virtualIdentity: virtualId,
                result: "Failed");
            return false;
        }
    }

    private bool IsOwnedVirtual(DeviceIdentity identity, DeviceDescriptor descriptor)
    {
        if (_ownedVirtualDeviceKeys.IsEmpty)
        {
            return false;
        }

        return _ownedVirtualDeviceKeys.ContainsKey(identity.PersistentKey)
            || _ownedVirtualDeviceKeys.ContainsKey(identity.InstanceId)
            || (!string.IsNullOrWhiteSpace(descriptor.InstanceId) && _ownedVirtualDeviceKeys.ContainsKey(descriptor.InstanceId));
    }

    private bool IsAllowedPhysicalKey(string persistentKey)
    {
        lock (_filterGate)
        {
            return _allowedPhysicalKeys is null || _allowedPhysicalKeys.Contains(persistentKey);
        }
    }

    private string? GetAssignedProfileId(string persistentKey) =>
        _profiles.TryGetValue(persistentKey, out var profile) ? profile.ProfileId : null;

    public static string ToVirtualDeviceId(string persistentKey) => $"virtual:{persistentKey}";
}
