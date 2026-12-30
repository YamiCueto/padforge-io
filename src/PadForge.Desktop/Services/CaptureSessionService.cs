using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Persistence;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop.Services;

public sealed class CaptureSessionService : IDisposable
{
    private readonly SimulatedInputCaptureSource _simulatedSource;
    private readonly GameInputV4PhysicalCaptureSource _gameInputSource;
    private readonly DirectHidPhysicalCaptureSource _directHidSource;
    private readonly PnPDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly SimulatedVirtualGamepadSink _previewSink;
    private readonly ViGEmVirtualGamepadSink _realViGEmSink;
    private readonly XInputDiagnosticProbe _xinputProbe;
    private readonly DeviceIsolationService _isolationService;
    private readonly Win32PnPDeviceEnumerator _pnpEnumerator;
    private readonly IStructuredLogger _logger;
    private readonly RemappingEngineService _previewEngine;
    private readonly RemappingEngineService _realRoutingEngine;
    private readonly RateLimitedHealthReporter _healthReporter;
    private readonly RouteFaultRecoveryCoordinator _routeFaultRecovery;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly object _gate = new();
    private RemappingCoordinator _previewCoordinator;
    private RemappingCoordinator? _realRoutingCoordinator;
    private long _lastHealthWallTick;
    private TimeSpan _lastHealthCpuTime;
    private CaptureMode _activeMode = CaptureMode.Simulated;
    private int _operationalMode = (int)OperationalMode.Stopped;
    private int _emergencyRequested;
    private bool _isRealRoutingActive;
    private bool _isGameModeActive;
    private bool _isSupervisedDiagnosticActive;
    private bool _isExternalIsolationVerified;
    private bool _allowSupervisedDiagnosticSession;
    private bool _lastActivationCanOfferSupervised;
    private bool _disposed;

    public CaptureSessionService(
        SimulatedInputCaptureSource simulatedSource,
        GameInputV4PhysicalCaptureSource gameInputSource,
        DirectHidPhysicalCaptureSource directHidSource,
        PnPDeviceIdentityResolver identityResolver,
        IMappingEngine mappingEngine,
        SimulatedVirtualGamepadSink previewSink,
        ViGEmVirtualGamepadSink realViGEmSink,
        XInputDiagnosticProbe xinputProbe,
        DeviceIsolationService isolationService,
        IStructuredLogger? logger = null,
        Win32PnPDeviceEnumerator? pnpEnumerator = null)
    {
        _simulatedSource = simulatedSource;
        _gameInputSource = gameInputSource;
        _directHidSource = directHidSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _previewSink = previewSink;
        _realViGEmSink = realViGEmSink;
        _xinputProbe = xinputProbe;
        _isolationService = isolationService;
        _pnpEnumerator = pnpEnumerator ?? new Win32PnPDeviceEnumerator();
        _logger = logger ?? NullStructuredLogger.Instance;

        _previewEngine = new RemappingEngineService(TimeSpan.FromMilliseconds(4));
        _realRoutingEngine = new RemappingEngineService(TimeSpan.FromMilliseconds(2));
        _previewCoordinator = new RemappingCoordinator(
            _simulatedSource,
            _identityResolver,
            _mappingEngine,
            _previewSink,
            _previewEngine.Metrics,
            _logger);
        _healthReporter = new RateLimitedHealthReporter(
            TimeSpan.FromSeconds(30),
            EmitHealthSnapshotAsync,
            (count, ex) => _logger.Log(
                StructuredLogLevel.Warning,
                "Diagnostics",
                "HealthSnapshotError",
                $"Error generando telemetría de salud (acumulados: {count}): {ex.Message}",
                result: "Error"));
        _routeFaultRecovery = new RouteFaultRecoveryCoordinator(
            TryRemoveSingleFaultedVirtualAsync,
            GetHealthyRealRouteIds,
            ExecuteSafeFullTeardownFromRecoveryAsync,
            (mode, message) =>
            {
                SetOperationalMode(mode);
                _logger.Log(
                    mode == OperationalMode.RecoveryRequired ? StructuredLogLevel.Critical : StructuredLogLevel.Warning,
                    "GameMode",
                    "OperationalRecoveryTransition",
                    message,
                    result: mode.ToString());
            },
            _logger);
    }

    public CaptureMode ActiveMode => _activeMode;

    public OperationalMode CurrentOperationalMode => (OperationalMode)Volatile.Read(ref _operationalMode);

    public OperationalStatusInfo CurrentOperationalStatus => OperationalStatusInfo.For(CurrentOperationalMode);

    public bool IsRealRoutingActive => Volatile.Read(ref _isRealRoutingActive);

    public bool IsGameModeActive => Volatile.Read(ref _isGameModeActive);

    public bool IsSupervisedDiagnosticActive => Volatile.Read(ref _isSupervisedDiagnosticActive);

    public bool IsExternalIsolationVerified => Volatile.Read(ref _isExternalIsolationVerified);

    public bool LastActivationCanOfferSupervised => Volatile.Read(ref _lastActivationCanOfferSupervised);

    public bool AllowSupervisedDiagnosticSession
    {
        get => Volatile.Read(ref _allowSupervisedDiagnosticSession);
        set => Volatile.Write(ref _allowSupervisedDiagnosticSession, value);
    }

    public IStructuredLogger Logger => _logger;

    public DeviceIsolationService Isolation => _isolationService;

    public IReadOnlyList<string> ResidualVirtualDeviceIds => _realViGEmSink.ActiveDeviceIds;

    public int PreviewNeutralizeCount => _previewSink.NeutralizeCount;

    public IReadOnlyList<DevicePipelineSnapshot> CurrentDisplaySnapshots =>
        IsRealRoutingActive ? _realRoutingEngine.CurrentSnapshot : _previewEngine.CurrentSnapshot;

    public EngineMetricsSnapshot GetPreviewMetrics() => _previewEngine.GetMetricsSnapshot();

    public EngineMetricsSnapshot GetRealRoutingMetrics() => _realRoutingEngine.GetMetricsSnapshot();

    public IReadOnlyList<XInputSlotSnapshot> ReadXInputSlots() => _xinputProbe.ReadAllSlots();

    public int GameInputDisconnectCount => _gameInputSource.DisconnectCount;

    public int GameInputReconnectCount => _gameInputSource.ReconnectCount;

    public long GameInputCallbackReadings => _gameInputSource.CallbackReadingCount;

    public bool IsGameInputReadingCallbackActive => _gameInputSource.IsReadingCallbackActive;

    public CaptureTimingMetrics GetGameInputChangeMetrics() => _gameInputSource.GetChangeMetrics();

    public CaptureTimingMetrics GetDirectHidAggregateMetrics() => _directHidSource.GetAggregateMetrics();

    public int DirectHidDisconnectCount => _directHidSource.DisconnectCount;

    public int DirectHidReconnectCount => _directHidSource.ReconnectCount;

    public bool IsGameInputRuntimeAvailable => _gameInputSource.IsRuntimeAvailable;

    public int LastGameInputHResult => _gameInputSource.LastInitializeHResult;

    public async Task<IsolationRecoveryRecord?> GetPendingIsolationRecoveryAsync(CancellationToken cancellationToken = default) =>
        await _isolationService.GetPendingRecoveryAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IsolationSessionOutcome> RecoverPendingIsolationAsync(CancellationToken cancellationToken = default)
    {
        var entered = await _sessionGate.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, true, "No se pudo adquirir bloqueo de sesión para recuperar aislamiento (timeout).", null);
        }

        try
        {
            if (IsRealRoutingActive || IsGameModeActive || IsSupervisedDiagnosticActive)
            {
                return new IsolationSessionOutcome(false, true, "Bloqueado: detén primero el enrutamiento o modo juego activo antes de ejecutar recuperación manual.", null);
            }

            var virtualErrors = new List<string>();
            if (_realViGEmSink.ActiveDeviceIds.Count > 0)
            {
                try
                {
                    await RemoveAllRealVirtualsInternalAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    virtualErrors.Add($"Salidas virtuales residuales: {ex.Message}");
                }
            }

            var outcome = await _isolationService.RecoverPendingAsync(cancellationToken).ConfigureAwait(false);
            var remainingVirtuals = _realViGEmSink.ActiveDeviceIds.Count;
            if (remainingVirtuals > 0 || virtualErrors.Count > 0)
            {
                SetOperationalMode(OperationalMode.RecoveryRequired);
                var message = $"{outcome.Message} | Virtuales residuales: {remainingVirtuals}. {string.Join(" | ", virtualErrors)}".Trim();
                return new IsolationSessionOutcome(false, true, message, outcome.VerifiedState);
            }

            SetOperationalMode(outcome.Succeeded ? OperationalMode.Preview : OperationalMode.RecoveryRequired);
            return outcome;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<IsolationSessionOutcome> RestoreOrphanBaselineAsync(
        IReadOnlyList<string> devicesToUnhide,
        bool disableCloak,
        bool allowForeignReset,
        CancellationToken cancellationToken = default)
    {
        var entered = await _sessionGate.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new IsolationSessionOutcome(false, true, "No se pudo adquirir bloqueo de sesión para restaurar estado base (timeout).", null);
        }

        try
        {
            if (IsRealRoutingActive || IsGameModeActive || IsSupervisedDiagnosticActive)
            {
                return new IsolationSessionOutcome(false, true, "Bloqueado: detén primero el enrutamiento activo antes de restaurar el estado base de HidHide.", null);
            }

            var outcome = await _isolationService.ExplicitRestoreBaselineAsync(
                devicesToUnhide,
                disableCloak,
                cancellationToken,
                allowForeignReset).ConfigureAwait(false);
            SetOperationalMode(outcome.Succeeded ? OperationalMode.Preview : OperationalMode.RecoveryRequired);
            return outcome;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task StartPreviewEngineAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        IInputCaptureEventSource? eventSource = _activeMode == CaptureMode.GameInputV4 ? _gameInputSource : null;
        await _previewEngine.StartAsync(_previewCoordinator, eventSource, null, cancellationToken).ConfigureAwait(false);
        if (!IsRealRoutingActive && CurrentOperationalMode is not (OperationalMode.RecoveryRequired or OperationalMode.ActivationBlockedInconclusive))
        {
            SetOperationalMode(OperationalMode.Preview);
        }
    }

    public async Task StopPreviewEngineAsync(CancellationToken cancellationToken = default)
    {
        SetOperationalMode(OperationalMode.Stopping);
        await _previewEngine.StopAsync(neutralizeOutputs: true, cancellationToken).ConfigureAwait(false);
        SetOperationalMode(OperationalMode.Stopped);
    }

    public async Task<string> SwitchPreviewModeAsync(CaptureMode mode, CancellationToken cancellationToken = default)
    {
        await _sessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeMode == mode && _previewEngine.State == EngineLifecycleState.Running)
            {
                return $"Modo {mode} ya activo.";
            }

            SetOperationalMode(OperationalMode.Starting);
            await _previewEngine.StopAsync(neutralizeOutputs: true, cancellationToken).ConfigureAwait(false);
            await _previewSink.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _lastActivationCanOfferSupervised, false);

            lock (_gate)
            {
                _previewCoordinator.ResetTrackedVirtualState();
                _activeMode = mode;
                _previewCoordinator = mode switch
                {
                    CaptureMode.GameInputV4 => CreateGameInputCoordinator(),
                    CaptureMode.DirectHid => CreateDirectHidCoordinator(),
                    _ => new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics, _logger)
                };
            }

            SetOperationalMode(OperationalMode.Preview);
            await StartPreviewEngineAsync(cancellationToken).ConfigureAwait(false);

            return mode switch
            {
                CaptureMode.GameInputV4 => _gameInputSource.IsRuntimeAvailable
                    ? "Captura física GameInput v4 activa (vista previa simulada)."
                    : $"GameInput v4 no disponible (0x{_gameInputSource.LastInitializeHResult:X8}).",
                CaptureMode.DirectHid => "Direct HID activo (alternativa limitada: LT/RT combinados en eje Z).",
                _ => "Modo Simulado activo (salida en vista previa)."
            };
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public void SetProfile(MappingProfile profile)
    {
        lock (_gate)
        {
            _previewCoordinator.SetProfile(profile);
            _realRoutingCoordinator?.SetProfile(profile);
        }
    }

    public void ClearProfile(string targetDeviceKey)
    {
        lock (_gate)
        {
            _previewCoordinator.ClearProfile(targetDeviceKey);
            _realRoutingCoordinator?.ClearProfile(targetDeviceKey);
        }
    }

    public void RequestPnPRescan() => _directHidSource.RequestRescan();

    public bool ToggleSimulatedDisconnect(int slotIndex)
    {
        var currentlyConnected = _simulatedSource.IsConnected(slotIndex);
        _simulatedSource.SetConnected(slotIndex, !currentlyConnected);
        return !currentlyConnected;
    }

    public async Task NeutralizePreviewAllAsync(CancellationToken cancellationToken = default)
    {
        await _previewCoordinator.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<(bool Success, string Message)> StartRealRoutingAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        CancellationToken cancellationToken = default) =>
        StartRoutingCoreAsync(routes, enableIsolation: false, forceAllowSupervised: false, cancellationToken);

    public Task<(bool Success, string Message)> ActivateGameModeAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        bool useHidHideIsolation,
        CancellationToken cancellationToken = default) =>
        StartRoutingCoreAsync(routes, enableIsolation: useHidHideIsolation, forceAllowSupervised: false, cancellationToken);

    public Task<(bool Success, string Message)> StartSupervisedDiagnosticAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        bool useHidHideIsolation,
        CancellationToken cancellationToken = default) =>
        StartRoutingCoreAsync(routes, enableIsolation: useHidHideIsolation, forceAllowSupervised: true, cancellationToken);

    private async Task<(bool Success, string Message)> StartRoutingCoreAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        bool enableIsolation,
        bool forceAllowSupervised,
        CancellationToken cancellationToken)
    {
        if (_activeMode == CaptureMode.Simulated)
        {
            return (false, "Modo Simulado no admite enrutamiento real ni aislamiento HidHide. Cambia a captura física GameInput v4 para continuar.");
        }

        if (routes.Count == 0)
        {
            return (false, "Selecciona al menos un mando físico válido para iniciar el enrutamiento.");
        }

        var distinctKeys = routes.Select(r => r.PersistentKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (distinctKeys.Length != routes.Count)
        {
            return (false, "Bloqueado: no se puede asignar el mismo mando físico a dos rutas simultáneas.");
        }

        if (routes.Count > 2)
        {
            return (false, "Bloqueado: se admiten máximo 2 rutas simultáneas.");
        }

        await _sessionGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        var isolationStarted = false;
        var virtualsAttempted = false;
        try
        {
            Interlocked.Exchange(ref _emergencyRequested, 0);

            if (IsRealRoutingActive)
            {
                return (false, "El enrutamiento ya está activo. Detenlo antes de reconfigurar.");
            }

            if (CurrentOperationalMode == OperationalMode.RecoveryRequired || _realViGEmSink.ActiveDeviceIds.Count > 0)
            {
                SetOperationalMode(OperationalMode.RecoveryRequired);
                return (false, $"Bloqueado: recuperación requerida ({_realViGEmSink.ActiveDeviceIds.Count} salida(s) virtual(es) residual(es)). Ejecuta recuperación antes de volver a activar.");
            }

            if (enableIsolation)
            {
                var install = _isolationService.DetectInstallation();
                if (!install.IsInstalled)
                {
                    return (false, $"No se puede activar Modo Juego con aislamiento: {install.Reason}");
                }
            }

            SetOperationalMode(OperationalMode.Starting);
            _gameInputSource.EnsureInitialized();
            if (!_gameInputSource.IsRuntimeAvailable)
            {
                SetOperationalMode(OperationalMode.Faulted);
                return (false, $"GameInput v4 no está disponible (0x{_gameInputSource.LastInitializeHResult:X8}).");
            }

            await _previewEngine.StopAsync(neutralizeOutputs: true, CancellationToken.None).ConfigureAwait(false);

            var slots = _xinputProbe.ReadAllSlots();
            var freeSlots = slots.Count(s => !s.IsConnected);
            if (freeSlots < routes.Count)
            {
                await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
                return (false, $"Slots XInput insuficientes: {SpanishText.FormatFreeSlots(freeSlots)} y se requieren {SpanishText.FormatRoutes(routes.Count)}.");
            }

            var discoveryFrames = await _gameInputSource.ReadFramesAsync(cancellationToken).ConfigureAwait(false);
            var verifiedByKey = new Dictionary<string, DeviceIdentity>(StringComparer.OrdinalIgnoreCase);

            foreach (var frame in discoveryFrames)
            {
                var identity = _identityResolver.Resolve(frame.Descriptor);
                if (identity.Origin == DeviceOrigin.Physical && identity.IsEligibleForCapture && frame.IsConnected)
                {
                    verifiedByKey[identity.PersistentKey] = identity;
                }
            }

            var selectedIdentities = new List<DeviceIdentity>();
            foreach (var route in routes)
            {
                if (string.IsNullOrWhiteSpace(route.PersistentKey) || !verifiedByKey.TryGetValue(route.PersistentKey, out var verifiedId))
                {
                    await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
                    return (false, $"Bloqueado: el dispositivo '{route.PersistentKey}' no está verificado como Physical activo o es ambiguo/virtual.");
                }

                selectedIdentities.Add(verifiedId);
            }

            var ownedVirtualIds = routes.Select(r => RemappingCoordinator.ToVirtualDeviceId(r.PersistentKey)).ToArray();

            if (Volatile.Read(ref _emergencyRequested) != 0 || cancellationToken.IsCancellationRequested)
            {
                await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
                return (false, "Activación cancelada antes de modificar dispositivos.");
            }

            if (enableIsolation)
            {
                SetOperationalMode(OperationalMode.IsolationPending);
                var exePath = Environment.ProcessPath ?? string.Empty;
                var isoOutcome = await _isolationService.BeginSessionAsync(selectedIdentities, exePath, ownedVirtualIds, cancellationToken).ConfigureAwait(false);
                if (!isoOutcome.Succeeded)
                {
                    if (isoOutcome.RequiresRecovery)
                    {
                        SetOperationalMode(OperationalMode.RecoveryRequired);
                    }
                    else
                    {
                        await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
                    }

                    return (false, isoOutcome.Message);
                }

                isolationStarted = true;
                SetOperationalMode(OperationalMode.IsolationApplied);
            }

            if (Volatile.Read(ref _emergencyRequested) != 0 || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException("Activación cancelada o parada de emergencia solicitada.");
            }

            var routingSessionGeneration = _routeFaultRecovery.BeginSession();
            var coordinator = new RemappingCoordinator(
                _gameInputSource,
                _identityResolver,
                _mappingEngine,
                _realViGEmSink,
                _realRoutingEngine.Metrics,
                _logger,
                ReadConnectedXInputSummaries,
                (virtualId, detail) => OnRoutingFaulted(routingSessionGeneration, virtualId, detail));

            coordinator.SetAllowedPhysicalKeys(distinctKeys);
            foreach (var route in routes)
            {
                coordinator.SetProfile(route.Profile with { TargetDeviceKey = route.PersistentKey });
                var virtualId = RemappingCoordinator.ToVirtualDeviceId(route.PersistentKey);
                coordinator.RegisterOwnedVirtualDevice(virtualId);
                _previewCoordinator.RegisterOwnedVirtualDevice(virtualId);
            }

            var preExistingVirtualIds = enableIsolation ? SnapshotCurrentVirtualInstanceIds() : [];

            virtualsAttempted = true;
            foreach (var virtualId in ownedVirtualIds)
            {
                if (Volatile.Read(ref _emergencyRequested) != 0 || cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException("Activación cancelada durante creación de mandos virtuales.");
                }

                await _realViGEmSink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
                _logger.Log(
                    StructuredLogLevel.Information,
                    "VirtualGamepad",
                    "VirtualCreated",
                    $"Dispositivo virtual '{virtualId}' creado en ViGEmBus.",
                    virtualIdentity: virtualId,
                    result: "Created");
            }

            lock (_gate)
            {
                _realRoutingCoordinator = coordinator;
            }

            var routeText = SpanishText.FormatRoutes(routes.Count);
            if (!enableIsolation)
            {
                await _realRoutingEngine.StartAsync(
                    coordinator,
                    _gameInputSource,
                    RemoveAllRealVirtualsInternalAsync,
                    cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _isRealRoutingActive, true);
                Volatile.Write(ref _isGameModeActive, false);
                Volatile.Write(ref _isExternalIsolationVerified, false);
                SetOperationalMode(OperationalMode.RoutingExperimental);
                await StartHealthTelemetryAsync(routeText).ConfigureAwait(false);
                return (true, $"Enrutamiento experimental activo para {routeText}. Los mandos físicos y virtuales pueden producir entradas duplicadas.");
            }

            Volatile.Write(ref _lastActivationCanOfferSupervised, false);
            await Task.Delay(150, cancellationToken).ConfigureAwait(false);

            var postVirtualIds = SnapshotCurrentVirtualInstanceIds();
            var newlyCreatedVirtualIds = postVirtualIds
                .Where(id => !preExistingVirtualIds.Contains(id))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var finalized = await GameModeOrchestrator.FinalizeIsolationAsync(
                routes.Count,
                (expectedRoutes, ct) => newlyCreatedVirtualIds.Length != expectedRoutes
                    ? Task.FromResult(new ExternalProbeResult(
                        ProbeVerdict.Inconclusive,
                        $"No se pudieron identificar de forma inequívoca los {expectedRoutes} mandos virtuales creados por PADFORGE (observados nuevos: {newlyCreatedVirtualIds.Length}).",
                        Scenario: "INCONCLUSIVE_VIRTUAL_IDENTITY_MISMATCH",
                        RawInputAccessBlocked: false,
                        RawInputAccessLeakDetected: false,
                        AllNonRawLayersIsolated: false))
                    : VerifyExternalIsolationAsync(expectedRoutes, distinctKeys, newlyCreatedVirtualIds, ct),
                () => Volatile.Read(ref _emergencyRequested) != 0,
                _ => RunIndependentCleanupStagesAsync(hadIsolation: true, stopRealEngine: true, isEmergency: Volatile.Read(ref _emergencyRequested) != 0),
                cancellationToken,
                allowSupervisedRawInputPending: forceAllowSupervised || Volatile.Read(ref _allowSupervisedDiagnosticSession),
                enableRoutingAfterIsolationAsync: ct => _realRoutingEngine.StartAsync(
                    coordinator,
                    _gameInputSource,
                    RemoveAllRealVirtualsInternalAsync,
                    ct)).ConfigureAwait(false);

            var supervised = finalized.ResultingMode == OperationalMode.SupervisedDiagnosticActive;
            var offerSupervised = finalized.ResultingMode == OperationalMode.ActivationBlockedInconclusive;
            Volatile.Write(ref _isRealRoutingActive, finalized.Success);
            Volatile.Write(ref _isGameModeActive, finalized.IsGameModeActive);
            Volatile.Write(ref _isSupervisedDiagnosticActive, supervised);
            Volatile.Write(ref _isExternalIsolationVerified, finalized.IsExternalIsolationVerified);
            Volatile.Write(ref _lastActivationCanOfferSupervised, offerSupervised);
            SetOperationalMode(finalized.ResultingMode);

            if (!finalized.Success)
            {
                _logger.Log(StructuredLogLevel.Warning, "GameMode", "ActivationBlocked", finalized.Message, result: finalized.ResultingMode.ToString());
                if (offerSupervised && !_disposed)
                {
                    await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
                }

                return (false, finalized.Message);
            }

            var connectedDescriptors = _gameInputSource.GetConnectedDescriptorsSnapshot();
            var accessiblePhysical = connectedDescriptors
                .Select(d => _identityResolver.Resolve(d).PersistentKey)
                .Where(k => !string.IsNullOrWhiteSpace(k) && verifiedByKey.ContainsKey(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            var accessNote = accessiblePhysical == routes.Count
                ? $"Acceso físico verificado en PADFORGE ({SpanishText.FormatDevices(accessiblePhysical)} disponibles; en reposo hasta recibir pulsaciones)."
                : $"Aviso: {accessiblePhysical}/{routes.Count} mandos físicos visibles tras aislar.";
            var finalMessage = $"{finalized.Message} {accessNote}";
            _logger.Log(
                supervised ? StructuredLogLevel.Warning : StructuredLogLevel.Information,
                "GameMode",
                supervised ? "SupervisedDiagnosticStarted" : "GameModeStarted",
                finalMessage,
                result: finalized.ResultingMode.ToString());
            await StartHealthTelemetryAsync(finalized.ResultingMode.ToString()).ConfigureAwait(false);
            return (true, finalMessage);
        }
        catch (Exception ex)
        {
            var cleanup = await RunIndependentCleanupStagesAsync(
                hadIsolation: isolationStarted || _isolationService.ActiveRecord is not null,
                stopRealEngine: virtualsAttempted,
                isEmergency: Volatile.Read(ref _emergencyRequested) != 0).ConfigureAwait(false);

            SetOperationalMode(cleanup.RequiresRecovery
                ? OperationalMode.RecoveryRequired
                : (Volatile.Read(ref _emergencyRequested) != 0 ? OperationalMode.EmergencyStopped : OperationalMode.Faulted));

            return (false, $"Error iniciando enrutamiento: {ex.Message} — {cleanup.SummaryMessage}");
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<StopOperationResult> StopRealRoutingAsync(CancellationToken cancellationToken = default)
    {
        await _sessionGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            SetOperationalMode(OperationalMode.Stopping);
            var hadIsolation = Volatile.Read(ref _isGameModeActive)
                || Volatile.Read(ref _isSupervisedDiagnosticActive)
                || _isolationService.ActiveRecord is not null;
            var cleanup = await RunIndependentCleanupStagesAsync(hadIsolation, stopRealEngine: true, isEmergency: false).ConfigureAwait(false);
            _logger.Log(
                cleanup.Succeeded ? StructuredLogLevel.Information : StructuredLogLevel.Error,
                "GameMode",
                "StopCompleted",
                cleanup.SummaryMessage,
                result: cleanup.Succeeded ? "OK" : (cleanup.RequiresRecovery ? "RecoveryRequired" : "Incomplete"));

            if (cleanup.RequiresRecovery || !cleanup.Succeeded)
            {
                SetOperationalMode(cleanup.RequiresRecovery ? OperationalMode.RecoveryRequired : OperationalMode.Faulted);
                return cleanup;
            }

            if (!_disposed)
            {
                await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                SetOperationalMode(OperationalMode.Stopped);
            }

            return cleanup;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<StopOperationResult> EmergencyStopAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Exchange(ref _emergencyRequested, 1);
        await _sessionGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            var hadIsolation = Volatile.Read(ref _isGameModeActive)
                || Volatile.Read(ref _isSupervisedDiagnosticActive)
                || _isolationService.ActiveRecord is not null;
            var cleanup = await RunIndependentCleanupStagesAsync(hadIsolation, stopRealEngine: true, isEmergency: true).ConfigureAwait(false);
            SetOperationalMode(cleanup.RequiresRecovery ? OperationalMode.RecoveryRequired : OperationalMode.EmergencyStopped);
            _logger.Log(
                cleanup.Succeeded ? StructuredLogLevel.Warning : StructuredLogLevel.Critical,
                "EmergencyStop",
                "Completed",
                cleanup.SummaryMessage,
                result: cleanup.Succeeded ? "OK" : (cleanup.RequiresRecovery ? "RecoveryRequired" : "Incomplete"));
            return cleanup;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task<StopOperationResult> RunIndependentCleanupStagesAsync(
        bool hadIsolation,
        bool stopRealEngine,
        bool isEmergency,
        bool invalidateRecoverySession = true)
    {
        if (invalidateRecoverySession)
        {
            _routeFaultRecovery.InvalidateSession();
        }

        await _healthReporter.StopAsync().ConfigureAwait(false);
        Volatile.Write(ref _isRealRoutingActive, false);
        Volatile.Write(ref _isGameModeActive, false);
        Volatile.Write(ref _isSupervisedDiagnosticActive, false);
        Volatile.Write(ref _isExternalIsolationVerified, false);

        return await GameModeOrchestrator.ExecuteIndependentCleanupAsync(
            stopRealEngine,
            hadIsolation || _isolationService.ActiveRecord is not null,
            ct => _realRoutingEngine.EmergencyStopAsync(ct),
            ct => _previewCoordinator.NeutralizeAllAsync(ct),
            async ct =>
            {
                await RemoveAllRealVirtualsInternalAsync(ct).ConfigureAwait(false);
                return _realViGEmSink.ActiveDeviceIds.Count;
            },
            ct => _isolationService.EndSessionAsync(ct),
            isEmergency).ConfigureAwait(false);
    }

    private async Task<ExternalProbeResult> VerifyExternalIsolationAsync(
        int expectedRoutes,
        IReadOnlyList<string> expectedPhysicalKeys,
        IReadOnlyList<string> expectedVirtualIds,
        CancellationToken cancellationToken)
    {
        var probePath = ResolveIsolationProbePath();
        if (probePath is null)
        {
            _logger.Log(StructuredLogLevel.Error, "IsolationProbe", "Missing", "PadForge.IsolationProbe.exe no encontrado.", result: "Missing");
            return new ExternalProbeResult(ProbeVerdict.Missing, "PadForge.IsolationProbe.exe no encontrado.", AllNonRawLayersIsolated: false);
        }

        var sw = Stopwatch.StartNew();
        Process? process = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = probePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--mode");
            psi.ArgumentList.Add("game");
            psi.ArgumentList.Add("--expected-routes");
            psi.ArgumentList.Add(expectedRoutes.ToString());
            foreach (var key in expectedPhysicalKeys)
            {
                psi.ArgumentList.Add("--expected-physical-key");
                psi.ArgumentList.Add(key);
            }

            foreach (var virtualId in expectedVirtualIds)
            {
                psi.ArgumentList.Add("--expected-virtual-id");
                psi.ArgumentList.Add(virtualId);
            }

            psi.ArgumentList.Add("--json");

            process = Process.Start(psi);
            if (process is null)
            {
                return new ExternalProbeResult(ProbeVerdict.Inconclusive, "No se pudo iniciar PadForge.IsolationProbe.exe.", AllNonRawLayersIsolated: false);
            }

            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            sw.Stop();

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            var result = ExternalProbeResultParser.Parse(process.ExitCode, stdout, stderr, expectedRoutes, "game", expectedPhysicalKeys, expectedVirtualIds);

            _logger.Log(
                result.Verdict == ProbeVerdict.Pass ? StructuredLogLevel.Information : StructuredLogLevel.Warning,
                "IsolationProbe",
                "Completed",
                $"{result.Verdict} scenario={result.Scenario} exit={process.ExitCode}",
                sw.Elapsed.TotalMilliseconds,
                result: result.Verdict.ToString(),
                detailsJson: string.IsNullOrWhiteSpace(stdout) ? (string.IsNullOrWhiteSpace(stderr) ? null : JsonSerializer.Serialize(new { stderr })) : stdout);

            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            TryTerminateProcess(process);
            _logger.Log(StructuredLogLevel.Warning, "IsolationProbe", "Timeout", "La sonda externa excedió el tiempo límite de 8 s.", sw.Elapsed.TotalMilliseconds, result: "Timeout");
            return new ExternalProbeResult(ProbeVerdict.Timeout, "La sonda externa excedió el tiempo límite de 8 s.", AllNonRawLayersIsolated: false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            TryTerminateProcess(process);
            _logger.Log(StructuredLogLevel.Error, "IsolationProbe", "Exception", ex.Message, sw.Elapsed.TotalMilliseconds, result: "Inconclusive");
            return new ExternalProbeResult(ProbeVerdict.Inconclusive, $"Error ejecutando sonda externa: {ex.Message}", AllNonRawLayersIsolated: false);
        }
        finally
        {
            TryTerminateProcess(process);
            process?.Dispose();
        }
    }

    private static void TryTerminateProcess(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    private static string? ResolveIsolationProbePath() =>
        DistributionPaths.ResolveIsolationProbePath(AppContext.BaseDirectory);

    private RemappingCoordinator CreateGameInputCoordinator()
    {
        _gameInputSource.EnsureInitialized();
        return new RemappingCoordinator(_gameInputSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics, _logger, ReadConnectedXInputSummaries);
    }

    private RemappingCoordinator CreateDirectHidCoordinator()
    {
        _directHidSource.RequestRescan();
        return new RemappingCoordinator(_directHidSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics, _logger, ReadConnectedXInputSummaries);
    }

    private IReadOnlyList<string> ReadConnectedXInputSummaries()
    {
        var slots = _xinputProbe.ReadAllSlots();
        var active = new List<string>();
        foreach (var s in slots.Where(x => x.IsConnected))
        {
            active.Add($"S{s.SlotIndex}(pkt:{s.PacketNumber},btn:{s.Buttons},lt:{s.LeftTrigger},rt:{s.RightTrigger})");
        }

        return active;
    }

    private void SetOperationalMode(OperationalMode mode)
    {
        var previous = (OperationalMode)Interlocked.Exchange(ref _operationalMode, (int)mode);
        if (previous != mode)
        {
            _logger.Log(
                mode is OperationalMode.RecoveryRequired or OperationalMode.Faulted or OperationalMode.EmergencyStopped
                    ? StructuredLogLevel.Warning
                    : StructuredLogLevel.Information,
                "OperationalState",
                "Transition",
                $"{previous} -> {mode}",
                result: mode.ToString());
        }
    }

    private async Task RemoveAllRealVirtualsInternalAsync(CancellationToken cancellationToken)
    {
        var beforeIds = _realViGEmSink.ActiveDeviceIds;
        Exception? removeException = null;
        try
        {
            await _realViGEmSink.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            removeException = ex;
        }

        var remainingIds = _realViGEmSink.ActiveDeviceIds;
        var remainingSet = new HashSet<string>(remainingIds, StringComparer.Ordinal);
        var actuallyRemoved = beforeIds.Where(id => !remainingSet.Contains(id)).ToArray();

        if (actuallyRemoved.Length > 0)
        {
            _logger.Log(
                StructuredLogLevel.Information,
                "VirtualGamepad",
                "VirtualsRemoved",
                $"Eliminados {actuallyRemoved.Length} dispositivos virtuales verificados.",
                result: "Removed");
        }

        lock (_gate)
        {
            foreach (var id in actuallyRemoved)
            {
                _previewCoordinator.UnregisterOwnedVirtualDevice(id);
                _realRoutingCoordinator?.UnregisterOwnedVirtualDevice(id);
            }

            if (remainingIds.Count == 0)
            {
                _realRoutingCoordinator = null;
            }
        }

        if (remainingIds.Count > 0 || removeException is not null)
        {
            var detail = removeException?.Message
                ?? $"Quedan {remainingIds.Count} salidas virtuales residuales sin desconectar: {string.Join(", ", remainingIds)}.";
            _logger.Log(
                StructuredLogLevel.Error,
                "VirtualGamepad",
                "VirtualsRemovalIncomplete",
                detail,
                result: "RecoveryRequired");
            throw removeException ?? new InvalidOperationException(detail);
        }
    }

    public StopOperationResult? LastStopResult { get; private set; }

    public StopOperationResult ShutdownAndDispose()
    {
        if (_disposed)
        {
            return LastStopResult ?? new StopOperationResult(true, false, true, true, true, true, 0, [], "Ya detenido.");
        }

        _disposed = true;
        StopOperationResult stopResult;
        var extraErrors = new List<string>();

        try
        {
            stopResult = EmergencyStopAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            extraErrors.Add($"EmergencyStop: {ex.Message}");
            stopResult = new StopOperationResult(false, true, false, false, false, false, -1, [ex.Message], $"Error durante parada de emergencia: {ex.Message}");
        }

        TryDisposeStage(() => _routeFaultRecovery.Dispose(), "RouteFaultRecovery", extraErrors);
        TryDisposeStage(() => _healthReporter.Dispose(), "HealthReporter", extraErrors);
        TryDisposeStage(() => _previewEngine.Dispose(), "PreviewEngine", extraErrors);
        TryDisposeStage(() => _realRoutingEngine.Dispose(), "RealRoutingEngine", extraErrors);
        TryDisposeStage(() => _previewSink.NeutralizeAllAsync(CancellationToken.None).GetAwaiter().GetResult(), "PreviewSink", extraErrors);
        TryDisposeStage(() => _realViGEmSink.Dispose(), "ViGEmSink", extraErrors);
        TryDisposeStage(() => _gameInputSource.Dispose(), "GameInputSource", extraErrors);
        TryDisposeStage(() => _directHidSource.Dispose(), "DirectHidSource", extraErrors);
        TryDisposeStage(() => _sessionGate.Dispose(), "SessionGate", extraErrors);

        if (extraErrors.Count > 0)
        {
            var combined = stopResult.Errors.Concat(extraErrors).ToArray();
            stopResult = stopResult with
            {
                Succeeded = false,
                Errors = combined,
                SummaryMessage = $"{stopResult.SummaryMessage} | Etapas con error: {string.Join(" | ", extraErrors)}"
            };
        }

        LastStopResult = stopResult;
        return stopResult;
    }

    private void OnRoutingFaulted(long sessionGeneration, string virtualId, string detail)
    {
        if (sessionGeneration != _routeFaultRecovery.CurrentSessionGeneration)
        {
            return;
        }

        _routeFaultRecovery.ScheduleRecovery(virtualId, detail, sessionGeneration);
    }

    private HashSet<string> SnapshotCurrentVirtualInstanceIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in _pnpEnumerator.EnumerateHidGamepads())
        {
            var identity = _identityResolver.Resolve(d);
            if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown
                && !string.IsNullOrWhiteSpace(identity.InstanceId))
            {
                ids.Add(identity.InstanceId);
            }
        }

        return ids;
    }

    private async Task<bool> TryRemoveSingleFaultedVirtualAsync(string virtualId, CancellationToken cancellationToken)
    {
        try
        {
            await _realViGEmSink.RemoveAsync(virtualId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }

        if (_realViGEmSink.ActiveDeviceIds.Contains(virtualId, StringComparer.Ordinal))
        {
            return false;
        }

        lock (_gate)
        {
            _previewCoordinator.UnregisterOwnedVirtualDevice(virtualId);
            _realRoutingCoordinator?.UnregisterOwnedVirtualDevice(virtualId);
        }

        return true;
    }

    private IReadOnlyList<string> GetHealthyRealRouteIds()
    {
        RemappingCoordinator? coordinator;
        lock (_gate)
        {
            coordinator = _realRoutingCoordinator;
        }

        if (coordinator is null)
        {
            return [];
        }

        var faulted = new HashSet<string>(coordinator.FaultedVirtualDeviceIds, StringComparer.Ordinal);
        foreach (var sinkFaulted in _realViGEmSink.FaultedDeviceIds)
        {
            faulted.Add(sinkFaulted);
        }

        return coordinator.ActiveVirtualDeviceIds
            .Where(id => !faulted.Contains(id))
            .ToArray();
    }

    private async Task<StopOperationResult> ExecuteSafeFullTeardownFromRecoveryAsync(CancellationToken cancellationToken)
    {
        var entered = await _sessionGate.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        if (!entered)
        {
            return new StopOperationResult(
                false,
                true,
                false,
                false,
                false,
                false,
                _realViGEmSink.ActiveDeviceIds.Count,
                ["Timeout adquiriendo bloqueo de sesión para recuperación."],
                "Recuperación INCOMPLETA: timeout adquiriendo bloqueo de sesión.");
        }

        try
        {
            var hadIsolation = Volatile.Read(ref _isGameModeActive)
                || Volatile.Read(ref _isSupervisedDiagnosticActive)
                || _isolationService.ActiveRecord is not null;
            return await RunIndependentCleanupStagesAsync(
                hadIsolation,
                stopRealEngine: true,
                isEmergency: false,
                invalidateRecoverySession: false).ConfigureAwait(false);
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task StartHealthTelemetryAsync(string modeTag)
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            _lastHealthCpuTime = proc.TotalProcessorTime;
            _lastHealthWallTick = Stopwatch.GetTimestamp();
        }
        catch
        {
            _lastHealthCpuTime = TimeSpan.Zero;
            _lastHealthWallTick = Stopwatch.GetTimestamp();
        }

        var sessionTag = $"{modeTag}:{Guid.NewGuid():N}"[..Math.Min(modeTag.Length + 9, 40)];
        await _healthReporter.StartAsync(sessionTag).ConfigureAwait(false);
    }

    private Task EmitHealthSnapshotAsync(string sessionTag, CancellationToken cancellationToken)
    {
        if (_disposed || !IsRealRoutingActive || cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        var metrics = _realRoutingEngine.GetMetricsSnapshot();
        var nowTick = Stopwatch.GetTimestamp();
        var wallDeltaMs = _lastHealthWallTick == 0
            ? 0
            : (nowTick - _lastHealthWallTick) * 1000.0 / Stopwatch.Frequency;

        double cpuDeltaMs;
        double workingSetMb;
        double privateMb;
        int threads;
        int handles;

        using (var proc = Process.GetCurrentProcess())
        {
            var cpuNow = proc.TotalProcessorTime;
            cpuDeltaMs = (cpuNow - _lastHealthCpuTime).TotalMilliseconds;
            _lastHealthCpuTime = cpuNow;
            _lastHealthWallTick = nowTick;
            workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            privateMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            threads = proc.Threads.Count;
            handles = proc.HandleCount;
        }

        var payload = JsonSerializer.Serialize(new
        {
            healthSession = sessionTag,
            mode = CurrentOperationalMode.ToString(),
            activeVirtuals = _realViGEmSink.ActiveDeviceIds.Count,
            vigemInitialized = _realViGEmSink.InitializedCount,
            vigemSubmits = _realViGEmSink.SubmitCount,
            vigemNeutralizes = _realViGEmSink.NeutralizeCount,
            vigemRemoved = _realViGEmSink.RemovedCount,
            effectiveSubmits = metrics.EffectiveSubmits,
            skippedUnchangedSubmits = metrics.SkippedUnchangedSubmits,
            virtualInitializations = metrics.VirtualInitializations,
            neutralizationsSucceeded = metrics.NeutralizationsSucceeded,
            virtualRemovalsAfterFailure = metrics.VirtualRemovalsAfterFailure,
            submitErrors = metrics.SubmitErrors,
            giCallbacks = _gameInputSource.CallbackReadingCount,
            giDisconnects = _gameInputSource.DisconnectCount,
            giReconnects = _gameInputSource.ReconnectCount,
            cycleHz = Math.Round(metrics.CycleFrequencyHz, 1),
            cycles = metrics.ProcessedCycles,
            frames = metrics.ProcessedFrames,
            drops = metrics.DroppedEvents,
            errors = metrics.ErrorCount,
            retries = metrics.RetryCount,
            neutralizeFailures = metrics.NeutralizeFailures,
            telemetryErrors = _healthReporter.ErrorCount,
            sinkP95Ms = Math.Round(metrics.SinkSubmit.P95Ms, 3),
            totalP95Ms = Math.Round(metrics.TotalInternal.P95Ms, 3),
            totalP99Ms = Math.Round(metrics.TotalInternal.P99Ms, 3),
            workingSetMb = Math.Round(workingSetMb, 1),
            privateMemoryMb = Math.Round(privateMb, 1),
            threadCount = threads,
            handleCount = handles,
            cpuDeltaMs = Math.Round(cpuDeltaMs, 1),
            wallDeltaMs = Math.Round(wallDeltaMs, 1)
        });

        _logger.Log(
            StructuredLogLevel.Information,
            "Diagnostics",
            "HealthSnapshot",
            $"session={sessionTag} mode={CurrentOperationalMode} hz={metrics.CycleFrequencyHz:F1} effSub={metrics.EffectiveSubmits} skipSub={metrics.SkippedUnchangedSubmits} init={metrics.VirtualInitializations} neut={metrics.NeutralizationsSucceeded} ws={workingSetMb:F1}MB priv={privateMb:F1}MB thr={threads} hnd={handles} err={metrics.ErrorCount} drop={metrics.DroppedEvents}",
            result: "OK",
            detailsJson: payload);

        return Task.CompletedTask;
    }

    private static void TryDisposeStage(Action action, string stageName, List<string> errors)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            errors.Add($"{stageName}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _ = ShutdownAndDispose();
    }
}
