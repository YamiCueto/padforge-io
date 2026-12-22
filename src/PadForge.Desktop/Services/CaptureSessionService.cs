using System.Diagnostics;
using System.IO;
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
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly object _gate = new();
    private RemappingCoordinator _previewCoordinator;
    private RemappingCoordinator? _realRoutingCoordinator;
    private CaptureMode _activeMode = CaptureMode.Simulated;
    private int _operationalMode = (int)OperationalMode.Stopped;
    private int _emergencyRequested;
    private bool _isRealRoutingActive;
    private bool _isGameModeActive;
    private bool _isExternalIsolationVerified;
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

    public bool IsExternalIsolationVerified => Volatile.Read(ref _isExternalIsolationVerified);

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
        await _sessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var outcome = await _isolationService.RecoverPendingAsync(cancellationToken).ConfigureAwait(false);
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

            virtualsAttempted = true;
            foreach (var virtualId in ownedVirtualIds)
            {
                if (Volatile.Read(ref _emergencyRequested) != 0 || cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException("Activación cancelada durante creación de mandos virtuales.");
                }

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
            Volatile.Write(ref _isGameModeActive, false);
            Volatile.Write(ref _isExternalIsolationVerified, false);

            var routeText = SpanishText.FormatRoutes(routes.Count);
            if (!enableIsolation)
            {
                SetOperationalMode(OperationalMode.RoutingExperimental);
                return (true, $"Enrutamiento experimental activo para {routeText}. Los mandos físicos y virtuales pueden producir entradas duplicadas.");
            }

            var finalized = await GameModeOrchestrator.FinalizeIsolationAsync(
                routes.Count,
                VerifyExternalIsolationAsync,
                () => Volatile.Read(ref _emergencyRequested) != 0,
                _ => RunIndependentCleanupStagesAsync(hadIsolation: true, stopRealEngine: true, isEmergency: Volatile.Read(ref _emergencyRequested) != 0),
                cancellationToken).ConfigureAwait(false);

            Volatile.Write(ref _isRealRoutingActive, finalized.Success);
            Volatile.Write(ref _isGameModeActive, finalized.IsGameModeActive);
            Volatile.Write(ref _isExternalIsolationVerified, finalized.IsExternalIsolationVerified);
            SetOperationalMode(finalized.ResultingMode);

            if (!finalized.Success)
            {
                return (false, finalized.Message);
            }

            var accessCheck = await _gameInputSource.ReadFramesAsync(CancellationToken.None).ConfigureAwait(false);
            var accessiblePhysical = accessCheck.Count(f => f.IsConnected && verifiedByKey.ContainsKey(_identityResolver.Resolve(f.Descriptor).PersistentKey));
            var accessNote = accessiblePhysical == routes.Count
                ? $"Acceso físico verificado en PADFORGE ({SpanishText.FormatDevices(accessiblePhysical)} disponibles; en reposo hasta recibir pulsaciones)."
                : $"Aviso: {accessiblePhysical}/{routes.Count} mandos físicos visibles tras aislar.";
            return (true, $"{finalized.Message} {accessNote}");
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
            var hadIsolation = Volatile.Read(ref _isGameModeActive) || _isolationService.ActiveRecord is not null;
            var cleanup = await RunIndependentCleanupStagesAsync(hadIsolation, stopRealEngine: true, isEmergency: false).ConfigureAwait(false);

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
            var hadIsolation = Volatile.Read(ref _isGameModeActive) || _isolationService.ActiveRecord is not null;
            var cleanup = await RunIndependentCleanupStagesAsync(hadIsolation, stopRealEngine: true, isEmergency: true).ConfigureAwait(false);
            SetOperationalMode(cleanup.RequiresRecovery ? OperationalMode.RecoveryRequired : OperationalMode.EmergencyStopped);
            return cleanup;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task<StopOperationResult> RunIndependentCleanupStagesAsync(bool hadIsolation, bool stopRealEngine, bool isEmergency)
    {
        Volatile.Write(ref _isRealRoutingActive, false);
        Volatile.Write(ref _isGameModeActive, false);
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

    private static async Task<ExternalProbeResult> VerifyExternalIsolationAsync(int expectedRoutes, CancellationToken cancellationToken)
    {
        var probePath = ResolveIsolationProbePath();
        if (probePath is null)
        {
            return new ExternalProbeResult(ProbeVerdict.Missing, "PadForge.IsolationProbe.exe no encontrado.");
        }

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

            using var process = Process.Start(psi);
            if (process is null)
            {
                return new ExternalProbeResult(ProbeVerdict.Inconclusive, "No se pudo iniciar PadForge.IsolationProbe.exe.");
            }

            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

            return process.ExitCode switch
            {
                0 => new ExternalProbeResult(ProbeVerdict.Pass, "PASS"),
                1 => new ExternalProbeResult(ProbeVerdict.Fail, "La sonda externa detectó visibilidad no deseada o discrepancia en XInput."),
                _ => new ExternalProbeResult(ProbeVerdict.Inconclusive, $"La sonda externa devolvió resultado inconcluso (EXIT={process.ExitCode}).")
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ExternalProbeResult(ProbeVerdict.Timeout, "La sonda externa excedió el tiempo límite de 8 s.");
        }
        catch (Exception ex)
        {
            return new ExternalProbeResult(ProbeVerdict.Inconclusive, $"Error ejecutando sonda externa: {ex.Message}");
        }
    }

    private static string? ResolveIsolationProbePath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "tools", "PadForge.IsolationProbe", "bin", "Release", "net10.0-windows", "PadForge.IsolationProbe.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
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
        _sessionGate.Dispose();
    }
}
