using System.Windows;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop;

public partial class App : System.Windows.Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var simulatedSource = new SimulatedInputCaptureSource();
        var identityResolver = new PnPDeviceIdentityResolver();
        var enumerator = new Win32PnPDeviceEnumerator();
        var physicalSource = new DirectHidPhysicalCaptureSource(enumerator, identityResolver);
        var mappingEngine = new DeterministicMappingEngine();
        var virtualSink = new SimulatedVirtualGamepadSink();
        var xinputProbe = new XInputDiagnosticProbe();

        _mainViewModel = new MainViewModel(
            simulatedSource,
            physicalSource,
            identityResolver,
            mappingEngine,
            virtualSink,
            xinputProbe);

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
