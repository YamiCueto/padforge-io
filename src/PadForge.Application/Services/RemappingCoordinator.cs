using System.Collections.Concurrent;
using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class RemappingCoordinator
{
    public const int MaxNeutralizeRetries = 3;
    public const int MaxConsecutiveSubmitFailures = 3;

    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private readonly IInputCaptureSource _captureSource;
    private readonly IDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly IVirtualGamepadSink _virtualSink;
    private readonly EngineMetrics? _metrics;
    private readonly IStructuredLogger _logger;
    private readonly Func<IReadOnlyList<string>>? _xinputTraceReader;
    private readonly Action<string, string>? _onRouteFaulted;
    private readonly long _submitErrorLogCooldownTicks;
    private readonly ConcurrentDictionary<string, MappingProfile> _profiles = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _ownedVirtualDeviceKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GamepadState> _lastLoggedInputByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _neutralizedVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _faultedVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _quarantinedVirtualDeviceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _faultedPhysicalKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _neutralizeAttempts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _consecutiveSubmitFailures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastSubmitErrorLogTick = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _virtualGenerationById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SubmittedStateEntry> _lastSubmittedStateByVirtualId = new(StringComparer.Ordinal);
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
        Func<IReadOnlyList<string>>? xinputTraceReader = null,
        Action<string, string>? onRouteFaulted = null,
        TimeSpan? submitErrorLogCooldown = null)
    {
        _captureSource = captureSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _virtualSink = virtualSink;
        _metrics = metrics;
        _logger = logger ?? NullStructuredLogger.Instance;
        _xinputTraceReader = xinputTraceReader;
        _onRouteFaulted = onRouteFaulted;
        var cooldown = submitErrorLogCooldown ?? TimeSpan.FromSeconds(5);
        _submitErrorLogCooldownTicks = Math.Max(0L, (long)(cooldown.TotalSeconds * Stopwatch.Frequency));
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

    public IReadOnlyList<string> FaultedVirtualDeviceIds
    {
        get
        {
            lock (_filterGate)
            {
                return _faultedVirtualDeviceIds.ToArray();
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

    public void NotifyVirtualRecreated(string virtualId)
    {
        lock (_filterGate)
        {
            var nextGen = GetNextVirtualGeneration(virtualId);
            _virtualGenerationById[virtualId] = nextGen;
            _lastSubmittedStateByVirtualId.Remove(virtualId);
            _neutralizedVirtualDeviceIds.Remove(virtualId);
            _neutralizeAttempts.Remove(virtualId);
            _faultedVirtualDeviceIds.Remove(virtualId);
            _quarantinedVirtualDeviceIds.Remove(virtualId);
            _consecutiveSubmitFailures.Remove(virtualId);
            _lastSubmitErrorLogTick.Remove(virtualId);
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
                    var outcome = await TryNeutralizeOrRemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    _faultedPhysicalKeys.Remove(identity.PersistentKey);
                    var status = outcome switch
                    {
                        NeutralizeOutcome.Succeeded => DeviceProcessingStatus.DisconnectedNeutralized,
                        NeutralizeOutcome.RemovedAfterFailure => DeviceProcessingStatus.NeutralizeFailedRemoved,
                        NeutralizeOutcome.Faulted => DeviceProcessingStatus.NeutralizeFaulted,
                        _ => DeviceProcessingStatus.NeutralizeFaulted
                    };
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        false,
                        status,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                if (frame.ReadStatus == CaptureReadStatus.PersistentError)
                {
                    _metrics?.RecordError(frame.DiagnosticError ?? $"Persistent read error (0x{frame.ErrorHResult:X8})");
                    _faultedPhysicalKeys.Add(identity.PersistentKey);
                    var outcome = await TryNeutralizeOrRemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    var status = outcome switch
                    {
                        NeutralizeOutcome.Succeeded => DeviceProcessingStatus.ErrorNeutralized,
                        NeutralizeOutcome.RemovedAfterFailure => DeviceProcessingStatus.NeutralizeFailedRemoved,
                        _ => DeviceProcessingStatus.NeutralizeFaulted
                    };
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        true,
                        status,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                if (frame.ReadStatus == CaptureReadStatus.TransientError)
                {
                    _metrics?.RecordError(frame.DiagnosticError ?? $"Transient read error (0x{frame.ErrorHResult:X8})");
                    var heldProfileId = GetAssignedProfileId(identity.PersistentKey);
                    var heldState = _faultedPhysicalKeys.Contains(identity.PersistentKey) ? GamepadState.Neutral : frame.State;
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        heldState,
                        heldState,
                        true,
                        DeviceProcessingStatus.TransientErrorHeld,
                        heldProfileId,
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                if (_faultedPhysicalKeys.Contains(identity.PersistentKey) && frame.ReadStatus == CaptureReadStatus.Idle)
                {
                    var outcome = await TryNeutralizeOrRemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    var status = outcome switch
                    {
                        NeutralizeOutcome.Succeeded => DeviceProcessingStatus.ErrorNeutralized,
                        NeutralizeOutcome.RemovedAfterFailure => DeviceProcessingStatus.NeutralizeFailedRemoved,
                        _ => DeviceProcessingStatus.NeutralizeFaulted
                    };
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        GamepadState.Neutral,
                        GamepadState.Neutral,
                        true,
                        status,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                if (frame.ReadStatus is CaptureReadStatus.Valid or CaptureReadStatus.Recovered)
                {
                    _faultedPhysicalKeys.Remove(identity.PersistentKey);
                }

                if (_quarantinedVirtualDeviceIds.Contains(virtualId))
                {
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        frame.State,
                        GamepadState.Neutral,
                        true,
                        DeviceProcessingStatus.NeutralizeFailedRemoved,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                if (_faultedVirtualDeviceIds.Contains(virtualId))
                {
                    snapshots.Add(new DevicePipelineSnapshot(
                        identity,
                        frame.State,
                        GamepadState.Neutral,
                        true,
                        DeviceProcessingStatus.NeutralizeFaulted,
                        GetAssignedProfileId(identity.PersistentKey),
                        frame.TimestampTicks,
                        frame.Descriptor));
                    continue;
                }

                var activeProfile = _profiles.TryGetValue(identity.PersistentKey, out var configured)
                    ? configured
                    : MappingProfile.Identity("identity", "Passthrough", identity.PersistentKey);

                long currentVirtualGen;
                bool wasActive;
                lock (_filterGate)
                {
                    wasActive = _activeVirtualDeviceIds.Contains(virtualId);
                }

                if (!wasActive)
                {
                    await _virtualSink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
                    _metrics?.RecordVirtualInitialization();
                    lock (_filterGate)
                    {
                        _activeVirtualDeviceIds.Add(virtualId);
                        currentVirtualGen = GetNextVirtualGeneration(virtualId);
                        _virtualGenerationById[virtualId] = currentVirtualGen;
                        _lastSubmittedStateByVirtualId.Remove(virtualId);
                    }
                }
                else
                {
                    lock (_filterGate)
                    {
                        currentVirtualGen = _virtualGenerationById.TryGetValue(virtualId, out var g) ? g : 1;
                    }
                }

                _neutralizedVirtualDeviceIds.Remove(virtualId);
                _neutralizeAttempts.Remove(virtualId);

                var profStart = Stopwatch.GetTimestamp();
                var mapped = _mappingEngine.Apply(frame.State, activeProfile);
                var profEnd = Stopwatch.GetTimestamp();
                profileMs += (profEnd - profStart) * TicksToMs;

                var submitResult = "SkippedUnchanged";
                double singleSubmitMs = 0;
                bool shouldSubmit;
                lock (_filterGate)
                {
                    shouldSubmit = !_lastSubmittedStateByVirtualId.TryGetValue(virtualId, out var lastSubmitted)
                        || lastSubmitted.VirtualGeneration != currentVirtualGen
                        || lastSubmitted.State != mapped;
                }

                if (shouldSubmit)
                {
                    var subStart = Stopwatch.GetTimestamp();
                    try
                    {
                        await _virtualSink.SubmitAsync(virtualId, mapped, cancellationToken).ConfigureAwait(false);
                        lock (_filterGate)
                        {
                            _lastSubmittedStateByVirtualId[virtualId] = new SubmittedStateEntry(currentVirtualGen, mapped);
                            _consecutiveSubmitFailures.Remove(virtualId);
                        }

                        _metrics?.RecordEffectiveSubmit();
                        submitResult = "OK";
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        int failures;
                        bool shouldLog;
                        var nowTick = Stopwatch.GetTimestamp();
                        lock (_filterGate)
                        {
                            _consecutiveSubmitFailures.TryGetValue(virtualId, out var prevFailures);
                            failures = prevFailures + 1;
                            _consecutiveSubmitFailures[virtualId] = failures;
                            shouldLog = failures == 1
                                || failures >= MaxConsecutiveSubmitFailures
                                || !_lastSubmitErrorLogTick.TryGetValue(virtualId, out var lastLog)
                                || nowTick - lastLog >= _submitErrorLogCooldownTicks;
                            if (shouldLog)
                            {
                                _lastSubmitErrorLogTick[virtualId] = nowTick;
                            }
                        }

                        submitResult = $"Error:{ex.Message}";
                        _metrics?.RecordSubmitError($"Submit '{virtualId}' attempt {failures} failed: {ex.Message}");
                        if (shouldLog)
                        {
                            _logger.Log(
                                StructuredLogLevel.Error,
                                "Remapping",
                                "SubmitReportFailed",
                                $"Error enviando reporte a '{virtualId}' (consecutivo {failures}): {ex.Message}",
                                physicalIdentity: identity.PersistentKey,
                                virtualIdentity: virtualId,
                                profileId: activeProfile.ProfileId,
                                result: submitResult);
                        }

                        var failureStatus = DeviceProcessingStatus.SubmitFailed;
                        if (failures >= MaxConsecutiveSubmitFailures)
                        {
                            failureStatus = await HandlePersistentSubmitFailureAsync(virtualId, cancellationToken).ConfigureAwait(false);
                        }

                        snapshots.Add(new DevicePipelineSnapshot(
                            identity,
                            frame.State,
                            failureStatus == DeviceProcessingStatus.SubmitFailed ? mapped : GamepadState.Neutral,
                            true,
                            failureStatus,
                            activeProfile.ProfileId,
                            frame.TimestampTicks,
                            frame.Descriptor));
                        continue;
                    }

                    var subEnd = Stopwatch.GetTimestamp();
                    singleSubmitMs = (subEnd - subStart) * TicksToMs;
                    submitMs += singleSubmitMs;
                }
                else
                {
                    _metrics?.RecordSkippedUnchangedSubmit();
                }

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

            foreach (var virtualId in ActiveVirtualDeviceIds)
            {
                var physicalKey = virtualId.StartsWith("virtual:", StringComparison.Ordinal)
                    ? virtualId["virtual:".Length..]
                    : virtualId;

                if (!seenPhysicalKeys.Contains(physicalKey))
                {
                    await TryNeutralizeOrRemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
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
                lock (_filterGate)
                {
                    _lastSubmittedStateByVirtualId.Clear();
                }

                _metrics?.RecordNeutralizationSucceeded();
                return;
            }

            Exception? lastException = null;
            foreach (var virtualId in ids)
            {
                var outcome = await TryNeutralizeOrRemoveAsync(virtualId, cancellationToken, throwOnCancel: true).ConfigureAwait(false);
                if (outcome != NeutralizeOutcome.Succeeded && lastException is null)
                {
                    lastException = new InvalidOperationException($"Failed to neutralize '{virtualId}' (outcome={outcome}).");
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
            _faultedVirtualDeviceIds.Clear();
            _quarantinedVirtualDeviceIds.Clear();
            _neutralizeAttempts.Clear();
            _consecutiveSubmitFailures.Clear();
            _lastSubmitErrorLogTick.Clear();
            _faultedPhysicalKeys.Clear();
            _lastSubmittedStateByVirtualId.Clear();
        }
    }

    private async Task<DeviceProcessingStatus> HandlePersistentSubmitFailureAsync(
        string virtualId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _virtualSink.NeutralizeAsync(virtualId, cancellationToken).ConfigureAwait(false);
            _metrics?.RecordNeutralizationSucceeded();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _metrics?.RecordNeutralizeFailure($"Pre-removal neutralize '{virtualId}' failed: {ex.Message}");
        }

        try
        {
            await _virtualSink.RemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
            lock (_filterGate)
            {
                _activeVirtualDeviceIds.Remove(virtualId);
                _neutralizedVirtualDeviceIds.Remove(virtualId);
                _neutralizeAttempts.Remove(virtualId);
                _consecutiveSubmitFailures.Remove(virtualId);
                _lastSubmittedStateByVirtualId.Remove(virtualId);
                _quarantinedVirtualDeviceIds.Add(virtualId);
                _virtualGenerationById[virtualId] = GetNextVirtualGeneration(virtualId);
            }

            _metrics?.RecordVirtualRemovalAfterFailure();
            _logger.Log(
                StructuredLogLevel.Warning,
                "Remapping",
                "VirtualQuarantinedAfterSubmitFailures",
                $"Salida virtual '{virtualId}' neutralizada/retirada y puesta en cuarentena tras {MaxConsecutiveSubmitFailures} fallos consecutivos de envío.",
                virtualIdentity: virtualId,
                result: "Quarantined");
            return DeviceProcessingStatus.NeutralizeFailedRemoved;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            lock (_filterGate)
            {
                _faultedVirtualDeviceIds.Add(virtualId);
            }

            var detail = $"Fallo persistente de envío y no se pudo retirar '{virtualId}': {ex.Message}";
            _metrics?.RecordNeutralizeFailure(detail);
            _logger.Log(
                StructuredLogLevel.Critical,
                "Remapping",
                "VirtualRemovalFailed",
                detail,
                virtualIdentity: virtualId,
                result: "Faulted");
            _onRouteFaulted?.Invoke(virtualId, detail);
            return DeviceProcessingStatus.NeutralizeFaulted;
        }
    }

    private async Task<NeutralizeOutcome> TryNeutralizeOrRemoveAsync(
        string virtualId,
        CancellationToken cancellationToken,
        bool throwOnCancel = false)
    {
        lock (_filterGate)
        {
            if (!_activeVirtualDeviceIds.Contains(virtualId) || _neutralizedVirtualDeviceIds.Contains(virtualId))
            {
                return NeutralizeOutcome.Succeeded;
            }

            if (_faultedVirtualDeviceIds.Contains(virtualId))
            {
                return NeutralizeOutcome.Faulted;
            }
        }

        _neutralizeAttempts.TryGetValue(virtualId, out var attempts);
        if (attempts >= MaxNeutralizeRetries)
        {
            return await TryControlledRemoveAfterFailureAsync(virtualId, cancellationToken, throwOnCancel).ConfigureAwait(false);
        }

        try
        {
            if (attempts > 0)
            {
                _metrics?.RecordRetry();
            }

            await _virtualSink.NeutralizeAsync(virtualId, cancellationToken).ConfigureAwait(false);
            lock (_filterGate)
            {
                _neutralizedVirtualDeviceIds.Add(virtualId);
                _neutralizeAttempts.Remove(virtualId);
                _lastSubmittedStateByVirtualId.Remove(virtualId);
            }

            _metrics?.RecordNeutralizationSucceeded();
            return NeutralizeOutcome.Succeeded;
        }
        catch (OperationCanceledException)
        {
            if (throwOnCancel)
            {
                throw;
            }

            return NeutralizeOutcome.RetryPending;
        }
        catch (Exception ex)
        {
            var nextAttempts = attempts + 1;
            _neutralizeAttempts[virtualId] = nextAttempts;
            _metrics?.RecordNeutralizeFailure($"Neutralize '{virtualId}' attempt {nextAttempts} failed: {ex.Message}");
            _logger.Log(
                StructuredLogLevel.Error,
                "Remapping",
                "NeutralizeFailed",
                $"Neutralización fallida para '{virtualId}' (intento {nextAttempts}): {ex.Message}",
                virtualIdentity: virtualId,
                result: "Failed");

            if (nextAttempts >= MaxNeutralizeRetries)
            {
                return await TryControlledRemoveAfterFailureAsync(virtualId, cancellationToken, throwOnCancel).ConfigureAwait(false);
            }

            return NeutralizeOutcome.RetryPending;
        }
    }

    private async Task<NeutralizeOutcome> TryControlledRemoveAfterFailureAsync(
        string virtualId,
        CancellationToken cancellationToken,
        bool throwOnCancel)
    {
        try
        {
            await _virtualSink.RemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
            lock (_filterGate)
            {
                _activeVirtualDeviceIds.Remove(virtualId);
                _neutralizedVirtualDeviceIds.Remove(virtualId);
                _neutralizeAttempts.Remove(virtualId);
                _lastSubmittedStateByVirtualId.Remove(virtualId);
                _virtualGenerationById[virtualId] = GetNextVirtualGeneration(virtualId);
            }

            _metrics?.RecordVirtualRemovalAfterFailure();
            _logger.Log(
                StructuredLogLevel.Warning,
                "Remapping",
                "VirtualRemovedAfterNeutralizeFailure",
                $"Salida virtual '{virtualId}' desconectada de forma controlada tras {MaxNeutralizeRetries} fallos de neutralización.",
                virtualIdentity: virtualId,
                result: "RemovedAfterFailure");
            return NeutralizeOutcome.RemovedAfterFailure;
        }
        catch (OperationCanceledException)
        {
            if (throwOnCancel)
            {
                throw;
            }

            return NeutralizeOutcome.Faulted;
        }
        catch (Exception ex)
        {
            lock (_filterGate)
            {
                _faultedVirtualDeviceIds.Add(virtualId);
            }

            var detail = $"No se pudo neutralizar ni eliminar '{virtualId}': {ex.Message}";
            _metrics?.RecordNeutralizeFailure(detail);
            _logger.Log(
                StructuredLogLevel.Critical,
                "Remapping",
                "VirtualRemovalFailed",
                detail,
                virtualIdentity: virtualId,
                result: "Faulted");
            _onRouteFaulted?.Invoke(virtualId, detail);
            return NeutralizeOutcome.Faulted;
        }
    }

    private long GetNextVirtualGeneration(string virtualId) =>
        _virtualGenerationById.TryGetValue(virtualId, out var current) ? current + 1 : 1;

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

    private readonly record struct SubmittedStateEntry(long VirtualGeneration, GamepadState State);

    private enum NeutralizeOutcome
    {
        Succeeded = 0,
        RetryPending = 1,
        RemovedAfterFailure = 2,
        Faulted = 3
    }
}
