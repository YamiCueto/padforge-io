using System.Windows;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.Desktop;

public partial class App : System.Windows.Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var captureSource = new SimulatedInputCaptureSource();
        var identityResolver = new PnPDeviceIdentityResolver();
        var mappingEngine = new DeterministicMappingEngine();
        var virtualSink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(
            captureSource,
            identityResolver,
            mappingEngine,
            virtualSink);

        _mainViewModel = new MainViewModel(captureSource, virtualSink, coordinator);

        var mainWindow = new MainWindow
        {
            DataContext = _mainViewModel
        };
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        base.OnExit(e);
    }
}
