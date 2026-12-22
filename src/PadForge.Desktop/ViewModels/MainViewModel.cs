using System.Windows.Threading;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Simulation;

namespace PadForge.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly SimulatedInputCaptureSource _captureSource;
    private readonly SimulatedVirtualGamepadSink _virtualSink;
    private readonly RemappingCoordinator _coordinator;
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _shutdownCts = new();
    private bool _isRunning = true;
    private bool _remapEnabled = true;
    private long _sampleCount;
    private string _modeBanner = "MODO SIMULADO — EMULACIÓN REAL DESHABILITADA";
    private string _statusMessage = "Simulación activa (2 mandos físicos simulados -> salidas virtuales en memoria)";
    private string _primaryDeviceKey = string.Empty;
    private bool _isTickInFlight;

    public MainViewModel(
        SimulatedInputCaptureSource captureSource,
        SimulatedVirtualGamepadSink virtualSink,
        RemappingCoordinator coordinator)
    {
        _captureSource = captureSource;
        _virtualSink = virtualSink;
        _coordinator = coordinator;

        Controller1 = new GamepadCardViewModel("Simulated Physical Controller 1");
        Controller2 = new GamepadCardViewModel("Simulated Physical Controller 2");

        ToggleSimulationCommand = new RelayCommand(ToggleSimulation);
        ToggleRemapCommand = new RelayCommand(ToggleRemap);
        ToggleDisconnectController1Command = new RelayCommand(() => ToggleDisconnect(0));
        ToggleDisconnectController2Command = new RelayCommand(() => ToggleDisconnect(1));
        NeutralizeAllCommand = new RelayCommand(() => _ = NeutralizeAllAsync());

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _timer.Tick += async (_, _) => await StepSimulationAsync();
        _timer.Start();

        _ = StepSimulationAsync();
    }

    public GamepadCardViewModel Controller1 { get; }

    public GamepadCardViewModel Controller2 { get; }

    public RelayCommand ToggleSimulationCommand { get; }

    public RelayCommand ToggleRemapCommand { get; }

    public RelayCommand ToggleDisconnectController1Command { get; }

    public RelayCommand ToggleDisconnectController2Command { get; }

    public RelayCommand NeutralizeAllCommand { get; }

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

    public async Task StepSimulationAsync()
    {
        if (_isTickInFlight || _shutdownCts.IsCancellationRequested)
        {
            return;
        }

        _isTickInFlight = true;
        try
        {
            var snapshots = await _coordinator.ProcessOnceAsync(_shutdownCts.Token);
            if (snapshots.Count > 0)
            {
                if (string.IsNullOrEmpty(_primaryDeviceKey) && snapshots[0].Identity.IsEligibleForCapture)
                {
                    _primaryDeviceKey = snapshots[0].Identity.PersistentKey;
                    ApplyRemapSelection();
                }

                Controller1.UpdateFrom(snapshots[0]);
            }

            if (snapshots.Count > 1)
            {
                Controller2.UpdateFrom(snapshots[1]);
            }

            SampleCount++;
            OnPropertyChanged(nameof(NeutralizeCount));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _isTickInFlight = false;
        }
    }

    private void ToggleSimulation()
    {
        IsRunning = !IsRunning;
        if (IsRunning)
        {
            _timer.Start();
            StatusMessage = "Simulación activa.";
        }
        else
        {
            _timer.Stop();
            StatusMessage = "Simulación en pausa.";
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

    private void ApplyRemapSelection()
    {
        if (string.IsNullOrEmpty(_primaryDeviceKey))
        {
            return;
        }

        if (RemapEnabled)
        {
            var swapProfile = new MappingProfile(
                "simulated-swap-ab-triggers",
                "Simulated Swap A/B & Triggers",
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
        var currentlyConnected = _captureSource.IsConnected(slotIndex);
        _captureSource.SetConnected(slotIndex, !currentlyConnected);
        StatusMessage = !currentlyConnected
            ? $"Mando {slotIndex + 1} reconectado (simulado)."
            : $"Mando {slotIndex + 1} desconectado: salida virtual neutralizada.";
        _ = StepSimulationAsync();
    }

    private async Task NeutralizeAllAsync()
    {
        await _coordinator.NeutralizeAllAsync(_shutdownCts.Token);
        OnPropertyChanged(nameof(NeutralizeCount));
        StatusMessage = "Todas las salidas virtuales han sido neutralizadas.";
    }

    public void Dispose()
    {
        _timer.Stop();
        _shutdownCts.Cancel();
        _virtualSink.NeutralizeAllAsync(CancellationToken.None).GetAwaiter().GetResult();
        _shutdownCts.Dispose();
    }
}
