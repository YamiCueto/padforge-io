using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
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
    private readonly RemappingEngineService _previewEngine;
    private readonly RemappingEngineService _realRoutingEngine;
    private readonly object _gate = new();
    private RemappingCoordinator _previewCoordinator;
    private RemappingCoordinator? _realRoutingCoordinator;
    private CaptureMode _activeMode = CaptureMode.Simulated;
    private int _operationalMode = (int)OperationalMode.Stopped;
    private bool _isRealRoutingActive;
    private bool _isGameModeActive;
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
        DeviceIsolationService isolationService)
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

        _previewEngine = new RemappingEngineService(TimeSpan.FromMilliseconds(4));
        _realRoutingEngine = new RemappingEngineService(TimeSpan.FromMilliseconds(2));
        _previewCoordinator = new RemappingCoordinator(
            _simulatedSource,
            _identityResolver,
            _mappingEngine,
            _previewSink,
            _previewEngine.Metrics);
    }

    public CaptureMode ActiveMode => _activeMode;

    public OperationalMode CurrentOperationalMode => (OperationalMode)Volatile.Read(ref _operationalMode);

    public OperationalStatusInfo CurrentOperationalStatus => OperationalStatusInfo.For(CurrentOperationalMode);

    public bool IsRealRoutingActive => Volatile.Read(ref _isRealRoutingActive);

    public bool IsGameModeActive => Volatile.Read(ref _isGameModeActive);

    public DeviceIsolationService Isolation => _isolationService;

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
        var outcome = await _isolationService.RecoverPendingAsync(cancellationToken).ConfigureAwait(false);
        SetOperationalMode(outcome.Succeeded ? OperationalMode.Preview : OperationalMode.RecoveryRequired);
        return outcome;
    }

    public async Task StartPreviewEngineAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        IInputCaptureEventSource? eventSource = _activeMode == CaptureMode.GameInputV4 ? _gameInputSource : null;
        await _previewEngine.StartAsync(_previewCoordinator, eventSource, null, cancellationToken).ConfigureAwait(false);
        if (!IsRealRoutingActive && CurrentOperationalMode != OperationalMode.RecoveryRequired)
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
        if (_activeMode == mode && _previewEngine.State == EngineLifecycleState.Running)
        {
            return $"Modo {mode} ya activo.";
        }

        SetOperationalMode(OperationalMode.Starting);
        await _previewEngine.StopAsync(neutralizeOutputs: true, cancellationToken).ConfigureAwait(false);
        await _previewSink.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            _activeMode = mode;
            _previewCoordinator = mode switch
            {
                CaptureMode.GameInputV4 => CreateGameInputCoordinator(),
                CaptureMode.DirectHid => CreateDirectHidCoordinator(),
                _ => new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics)
            };
        }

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
        StartRoutingCoreAsync(routes, enableIsolation: false, cancellationToken);

    public Task<(bool Success, string Message)> ActivateGameModeAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        bool useHidHideIsolation,
        CancellationToken cancellationToken = default) =>
        StartRoutingCoreAsync(routes, enableIsolation: useHidHideIsolation, cancellationToken);

    private async Task<(bool Success, string Message)> StartRoutingCoreAsync(
        IReadOnlyList<(string PersistentKey, MappingProfile Profile)> routes,
        bool enableIsolation,
        CancellationToken cancellationToken)
    {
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

        if (IsRealRoutingActive)
        {
            return (false, "El enrutamiento ya está activo. Detenlo antes de reconfigurar.");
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

        await _previewEngine.StopAsync(neutralizeOutputs: true, cancellationToken).ConfigureAwait(false);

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
        }

        var coordinator = new RemappingCoordinator(
            _gameInputSource,
            _identityResolver,
            _mappingEngine,
            _realViGEmSink,
            _realRoutingEngine.Metrics);

        coordinator.SetAllowedPhysicalKeys(distinctKeys);
        foreach (var route in routes)
        {
            coordinator.SetProfile(route.Profile with { TargetDeviceKey = route.PersistentKey });
            var virtualId = RemappingCoordinator.ToVirtualDeviceId(route.PersistentKey);
            coordinator.RegisterOwnedVirtualDevice(virtualId);
            _previewCoordinator.RegisterOwnedVirtualDevice(virtualId);
        }

        try
        {
            foreach (var virtualId in ownedVirtualIds)
            {
                await _realViGEmSink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
            }

            lock (_gate)
            {
                _realRoutingCoordinator = coordinator;
            }

            await _realRoutingEngine.StartAsync(
                coordinator,
                _gameInputSource,
                RemoveAllRealVirtualsInternalAsync,
                cancellationToken).ConfigureAwait(false);

            Volatile.Write(ref _isRealRoutingActive, true);
            Volatile.Write(ref _isGameModeActive, enableIsolation);
            SetOperationalMode(enableIsolation ? OperationalMode.GameModeActive : OperationalMode.RoutingExperimental);

            var routeText = SpanishText.FormatRoutes(routes.Count);
            return enableIsolation
                ? (true, $"Modo juego activo para {routeText} con aislamiento HidHide verificado.")
                : (true, $"Enrutamiento experimental activo para {routeText}. Los mandos físicos y virtuales pueden producir entradas duplicadas.");
        }
        catch (Exception ex)
        {
            await EmergencyStopAsync(CancellationToken.None).ConfigureAwait(false);
            return (false, $"Error iniciando enrutamiento (rollback ejecutado): {ex.Message}");
        }
    }

    public async Task StopRealRoutingAsync(CancellationToken cancellationToken = default)
    {
        SetOperationalMode(OperationalMode.Stopping);
        Volatile.Write(ref _isRealRoutingActive, false);
        var wasGameMode = Volatile.Read(ref _isGameModeActive);
        Volatile.Write(ref _isGameModeActive, false);

        await _realRoutingEngine.StopAsync(neutralizeOutputs: true, cancellationToken).ConfigureAwait(false);
        await RemoveAllRealVirtualsInternalAsync(cancellationToken).ConfigureAwait(false);

        var needsRecovery = false;
        if (wasGameMode || _isolationService.ActiveRecord is not null)
        {
            var restoreOutcome = await _isolationService.EndSessionAsync(cancellationToken).ConfigureAwait(false);
            needsRecovery = !restoreOutcome.Succeeded;
        }

        if (needsRecovery)
        {
            SetOperationalMode(OperationalMode.RecoveryRequired);
            return;
        }

        if (!_disposed)
        {
            await StartPreviewEngineAsync(CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            SetOperationalMode(OperationalMode.Stopped);
        }
    }

    public async Task EmergencyStopAsync(CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref _isRealRoutingActive, false);
        var hadIsolation = Volatile.Read(ref _isGameModeActive) || _isolationService.ActiveRecord is not null;
        Volatile.Write(ref _isGameModeActive, false);

        await _realRoutingEngine.EmergencyStopAsync(cancellationToken).ConfigureAwait(false);
        await _previewCoordinator.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
        await RemoveAllRealVirtualsInternalAsync(cancellationToken).ConfigureAwait(false);

        var needsRecovery = false;
        if (hadIsolation)
        {
            var restoreOutcome = await _isolationService.EndSessionAsync(cancellationToken).ConfigureAwait(false);
            needsRecovery = !restoreOutcome.Succeeded;
        }

        SetOperationalMode(needsRecovery ? OperationalMode.RecoveryRequired : OperationalMode.EmergencyStopped);
    }

    private RemappingCoordinator CreateGameInputCoordinator()
    {
        _gameInputSource.EnsureInitialized();
        return new RemappingCoordinator(_gameInputSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics);
    }

    private RemappingCoordinator CreateDirectHidCoordinator()
    {
        _directHidSource.RequestRescan();
        return new RemappingCoordinator(_directHidSource, _identityResolver, _mappingEngine, _previewSink, _previewEngine.Metrics);
    }

    private void SetOperationalMode(OperationalMode mode) =>
        Volatile.Write(ref _operationalMode, (int)mode);

    private async Task RemoveAllRealVirtualsInternalAsync(CancellationToken cancellationToken)
    {
        var activeIds = _realViGEmSink.ActiveDeviceIds;
        await _realViGEmSink.RemoveAllAsync(cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            foreach (var id in activeIds)
            {
                _previewCoordinator.UnregisterOwnedVirtualDevice(id);
                _realRoutingCoordinator?.UnregisterOwnedVirtualDevice(id);
            }

            _realRoutingCoordinator = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        EmergencyStopAsync(CancellationToken.None).GetAwaiter().GetResult();
        _previewEngine.Dispose();
        _realRoutingEngine.Dispose();
        _previewSink.NeutralizeAllAsync(CancellationToken.None).GetAwaiter().GetResult();
        _realViGEmSink.Dispose();
        _gameInputSource.Dispose();
        _directHidSource.Dispose();
    }
}
