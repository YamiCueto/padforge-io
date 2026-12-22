using System.IO;
using System.Windows;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Persistence;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop;

public partial class App : System.Windows.Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var profilesDir = ResolveProfilesDirectory();
        var preferencesPath = Path.Combine(profilesDir, "state", "device-preferences.json");

        var simulatedSource = new SimulatedInputCaptureSource();
        var identityResolver = new PnPDeviceIdentityResolver();
        var enumerator = new Win32PnPDeviceEnumerator();
        var gameInputSource = new GameInputV4PhysicalCaptureSource(enumerator);
        var directHidSource = new DirectHidPhysicalCaptureSource(enumerator, identityResolver);
        var mappingEngine = new DeterministicMappingEngine();
        var virtualSink = new SimulatedVirtualGamepadSink();
        var experimentalViGEmSink = new ViGEmVirtualGamepadSink();
        var xinputProbe = new XInputDiagnosticProbe();
        var profileStore = new JsonProfileStore(profilesDir);
        var preferencesStore = new JsonDevicePreferencesStore(preferencesPath);
        var hidHideDetector = new HidHideInstallationDetector();
        var hidHideAdapter = new HidHideCliAdapter(hidHideDetector);
        var recoveryStore = new JsonIsolationRecoveryStore();
        var recoveryService = new IsolationRecoveryService(hidHideAdapter, recoveryStore);
        var isolationService = new DeviceIsolationService(hidHideAdapter, recoveryStore, recoveryService);

        _mainViewModel = new MainViewModel(
            simulatedSource,
            gameInputSource,
            directHidSource,
            identityResolver,
            mappingEngine,
            virtualSink,
            experimentalViGEmSink,
            xinputProbe,
            profileStore,
            preferencesStore,
            isolationService);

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

    private static string ResolveProfilesDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "profiles");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PADFORGE-IO", "profiles");
    }
}
