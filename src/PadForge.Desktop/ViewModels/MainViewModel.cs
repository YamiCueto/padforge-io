using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly SimulatedInputCaptureSource _simulatedSource;
    private readonly DirectHidPhysicalCaptureSource _physicalSource;
    private readonly PnPDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly SimulatedVirtualGamepadSink _virtualSink;
    private readonly XInputDiagnosticProbe _xinputProbe;
    private readonly DispatcherTimer _timer;
    private readonly CaptureMetricsTracker _loopMetrics = new();
    private CancellationTokenSource _modeCts = new();
    private RemappingCoordinator _coordinator;
    private bool _isPhysicalMode;
    private bool _isRunning = true;
    private bool _remapEnabled = true;
    private bool _isTickInFlight;
    private long _sampleCount;
    private long _lastDiagnosticTick;
    private string _primaryDeviceKey = string.Empty;
    private string _modeBanner = "MODO SIMULADO — SALIDA VIRTUAL SIMULADA";
    private string _statusMessage = "Simulación activa (2 mandos físicos simulados -> salidas virtuales en memoria)";
    private string _telemetrySummary = "Cadencia de ciclo (NO latencia E2E): inicializando...";
    private string _xinputDiagnostics = "XInput (diagnóstico sin vincular a PnP): pendiente...";
    private string _rejectedSummary = "Nodos rechazados (fail-closed): 0";

    public MainViewModel(
        SimulatedInputCaptureSource simulatedSource,
        DirectHidPhysicalCaptureSource physicalSource,
        PnPDeviceIdentityResolver identityResolver,
        IMappingEngine mappingEngine,
        SimulatedVirtualGamepadSink virtualSink,
        XInputDiagnosticProbe xinputProbe)
    {
        _simulatedSource = simulatedSource;
        _physicalSource = physicalSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _virtualSink = virtualSink;
        _xinputProbe = xinputProbe;

        _coordinator = new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _virtualSink);

        Controllers = [];

        SelectSimulatedModeCommand = new RelayCommand(() => _ = SwitchModeAsync(usePhysical: false));
        SelectPhysicalModeCommand = new RelayCommand(() => _ = SwitchModeAsync(usePhysical: true));
        ToggleSimulationCommand = new RelayCommand(ToggleSimulation);
        ToggleRemapCommand = new RelayCommand(ToggleRemap);
        RescanPnPCommand = new RelayCommand(RescanPnP);
        ToggleDisconnectController1Command = new RelayCommand(() => ToggleDisconnect(0));
        ToggleDisconnectController2Command = new RelayCommand(() => ToggleDisconnect(1));
        NeutralizeAllCommand = new RelayCommand(() => _ = NeutralizeAllAsync());

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _timer.Tick += async (_, _) => await StepAsync();
        _timer.Start();

        _ = StepAsync();
    }

    public ObservableCollection<GamepadCardViewModel> Controllers { get; }

    public RelayCommand SelectSimulatedModeCommand { get; }

    public RelayCommand SelectPhysicalModeCommand { get; }

    public RelayCommand ToggleSimulationCommand { get; }

    public RelayCommand ToggleRemapCommand { get; }

    public RelayCommand RescanPnPCommand { get; }

    public RelayCommand ToggleDisconnectController1Command { get; }

    public RelayCommand ToggleDisconnectController2Command { get; }

    public RelayCommand NeutralizeAllCommand { get; }

    public bool IsPhysicalMode
    {
        get => _isPhysicalMode;
        private set => SetProperty(ref _isPhysicalMode, value);
    }

    public string ModeBanner
    {
        get => _modeBanner;
        private set => SetProperty(ref _modeBanner, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string TelemetrySummary
    {
        get => _telemetrySummary;
        private set => SetProperty(ref _telemetrySummary, value);
    }

    public string XInputDiagnostics
    {
        get => _xinputDiagnostics;
        private set => SetProperty(ref _xinputDiagnostics, value);
    }

    public string RejectedSummary
    {
        get => _rejectedSummary;
        private set => SetProperty(ref _rejectedSummary, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set => SetProperty(ref _isRunning, value);
    }

    public bool RemapEnabled
    {
        get => _remapEnabled;
        private set => SetProperty(ref _remapEnabled, value);
    }

    public long SampleCount
    {
        get => _sampleCount;
        private set => SetProperty(ref _sampleCount, value);
    }

    public int NeutralizeCount => _virtualSink.NeutralizeCount;

    public async Task SwitchModeAsync(bool usePhysical)
    {
        if (IsPhysicalMode == usePhysical)
        {
            return;
        }

        _timer.Stop();
        _modeCts.Cancel();
        await _virtualSink.NeutralizeAllAsync(CancellationToken.None);
        _modeCts.Dispose();
        _modeCts = new CancellationTokenSource();

        IsPhysicalMode = usePhysical;
        _primaryDeviceKey = string.Empty;
        _loopMetrics.Reset();
        Controllers.Clear();

        if (usePhysical)
        {
            _physicalSource.RequestRescan();
            _coordinator = new RemappingCoordinator(_physicalSource, _identityResolver, _mappingEngine, _virtualSink);
            ModeBanner = "CAPTURA FÍSICA REAL (Direct HID + PnP) — SALIDA VIRTUAL SIMULADA (LT/RT combinados en eje Z)";
            StatusMessage = "Modo Captura Física activo. Solo se procesan dispositivos físicos verificados por árbol PnP.";
        }
        else
        {
            _coordinator = new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _virtualSink);
            ModeBanner = "MODO SIMULADO — SALIDA VIRTUAL SIMULADA";
            StatusMessage = "Modo Simulado activo (2 mandos físicos simulados -> salidas virtuales en memoria).";
        }

        OnPropertyChanged(nameof(NeutralizeCount));
        if (IsRunning)
        {
            _timer.Start();
            await StepAsync();
        }
    }

    public async Task StepAsync()
    {
        if (_isTickInFlight || _modeCts.IsCancellationRequested)
        {
            return;
        }

        _isTickInFlight = true;
        try
        {
            var snapshots = await _coordinator.ProcessOnceAsync(_modeCts.Token);
            var tick = Stopwatch.GetTimestamp();
            _loopMetrics.RecordSample(tick);

            var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rejectedCount = 0;

            foreach (var snapshot in snapshots)
            {
                if (snapshot.Status is DeviceProcessingStatus.IgnoredAmbiguous or DeviceProcessingStatus.IgnoredVirtual)
                {
                    rejectedCount++;
                    continue;
                }

                var cardKey = !string.IsNullOrWhiteSpace(snapshot.Identity.PersistentKey)
                    ? snapshot.Identity.PersistentKey
                    : snapshot.Identity.InstanceId;
                activeKeys.Add(cardKey);

                if (string.IsNullOrEmpty(_primaryDeviceKey) && snapshot.Identity.IsEligibleForCapture)
                {
                    _primaryDeviceKey = snapshot.Identity.PersistentKey;
                    ApplyRemapSelection();
                }

                var card = Controllers.FirstOrDefault(c => string.Equals(c.Key, cardKey, StringComparison.OrdinalIgnoreCase));
                if (card is null)
                {
                    card = new GamepadCardViewModel(cardKey, snapshot.Identity.DisplayName);
                    Controllers.Add(card);
                }

                card.UpdateFrom(snapshot);
            }

            for (var i = Controllers.Count - 1; i >= 0; i--)
            {
                if (!activeKeys.Contains(Controllers[i].Key))
                {
                    Controllers.RemoveAt(i);
                }
            }

            RejectedSummary = $"Nodos rechazados (fail-closed): {rejectedCount}";
            SampleCount++;
            OnPropertyChanged(nameof(NeutralizeCount));

            if (_lastDiagnosticTick == 0 || (tick - _lastDiagnosticTick) * 1000.0 / Stopwatch.Frequency >= 500.0)
            {
                _lastDiagnosticTick = tick;
                UpdateTelemetryAndDiagnostics();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _isTickInFlight = false;
        }
    }

    private void UpdateTelemetryAndDiagnostics()
    {
        var loop = _loopMetrics.GetSnapshot();
        if (IsPhysicalMode)
        {
            var hid = _physicalSource.GetAggregateMetrics();
            TelemetrySummary =
                $"UI Poll: {loop.FrequencyHz:F1} Hz (p95 {loop.P95IntervalMs:F2} ms) | HID Read (NO E2E): {hid.FrequencyHz:F1} Hz avg {hid.AverageIntervalMs:F2} ms p50 {hid.P50IntervalMs:F2} p95 {hid.P95IntervalMs:F2} p99 {hid.P99IntervalMs:F2} max {hid.MaxIntervalMs:F2} ms | Desc: {_physicalSource.DisconnectCount} Recon: {_physicalSource.ReconnectCount}";
        }
        else
        {
            TelemetrySummary =
                $"Ciclo Simulado (NO E2E): {loop.FrequencyHz:F1} Hz avg {loop.AverageIntervalMs:F2} ms p95 {loop.P95IntervalMs:F2} ms p99 {loop.P99IntervalMs:F2} ms max {loop.MaxIntervalMs:F2} ms";
        }

        var slots = _xinputProbe.ReadAllSlots();
        var active = slots.Where(s => s.IsConnected).Select(s => $"S{s.SlotIndex}(pkt:{s.PacketNumber})").ToArray();
        XInputDiagnostics = active.Length == 0
            ? "XInput (diagnóstico sin vincular a PnP): 0/4 conectados"
            : $"XInput (diagnóstico sin vincular a PnP): {active.Length}/4 [{string.Join(", ", active)}]";
    }

    private void ToggleSimulation()
    {
        IsRunning = !IsRunning;
        if (IsRunning)
        {
            _timer.Start();
            StatusMessage = "Captura/simulación activa.";
        }
        else
        {
            _timer.Stop();
            StatusMessage = "Captura/simulación en pausa.";
        }
    }

    private void ToggleRemap()
    {
        RemapEnabled = !RemapEnabled;
        ApplyRemapSelection();
        StatusMessage = RemapEnabled
            ? "Perfil activo en Mando 1: Swap A<->B y LT<->RT."
            : "Perfil en Mando 1: Passthrough (identidad).";
    }

    private void RescanPnP()
    {
        _physicalSource.RequestRescan();
        StatusMessage = "Reescaneo PnP solicitado.";
        _ = StepAsync();
    }

    private void ApplyRemapSelection()
    {
        if (string.IsNullOrEmpty(_primaryDeviceKey))
        {
            return;
        }

        if (RemapEnabled)
        {
            var swapProfile = new MappingProfile(
                "swap-ab-triggers",
                "Swap A/B & Triggers",
                _primaryDeviceKey,
                [
                    new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B),
                    new ButtonMappingRule(GamepadButtons.B, GamepadButtons.A)
                ],
                [
                    new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right),
                    new TriggerMappingRule(TriggerSource.Right, TriggerTarget.Left)
                ]);
            _coordinator.SetProfile(swapProfile);
        }
        else
        {
            _coordinator.ClearProfile(_primaryDeviceKey);
        }
    }

    private void ToggleDisconnect(int slotIndex)
    {
        if (IsPhysicalMode)
        {
            StatusMessage = "La desconexión simulada solo aplica en Modo Simulado.";
            return;
        }

        var currentlyConnected = _simulatedSource.IsConnected(slotIndex);
        _simulatedSource.SetConnected(slotIndex, !currentlyConnected);
        StatusMessage = !currentlyConnected
            ? $"Mando {slotIndex + 1} reconectado (simulado)."
            : $"Mando {slotIndex + 1} desconectado: salida virtual neutralizada.";
        _ = StepAsync();
    }

    private async Task NeutralizeAllAsync()
    {
        await _coordinator.NeutralizeAllAsync(_modeCts.Token);
        OnPropertyChanged(nameof(NeutralizeCount));
        StatusMessage = "Todas las salidas virtuales han sido neutralizadas.";
    }

    public void Dispose()
    {
        _timer.Stop();
        _modeCts.Cancel();
        _virtualSink.NeutralizeAllAsync(CancellationToken.None).GetAwaiter().GetResult();
        _physicalSource.Dispose();
        _modeCts.Dispose();
    }
}
