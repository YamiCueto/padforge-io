using System.IO;
using System.Windows;
using System.Windows.Threading;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Desktop.ViewModels;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Logging;
using PadForge.Infrastructure.Persistence;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop;

public partial class App : System.Windows.Application
{
    private SingleInstanceLease? _singleInstance;
    private CancellationTokenSource? _activationCts;
    private MainViewModel? _mainViewModel;
    private JsonlFileLogger? _logger;
    private MainWindow? _mainWindow;
    private int _shutdownStarted;
    private bool _isWindowsSessionEnding;

    public bool IsWindowsSessionEnding => _isWindowsSessionEnding;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = SingleInstanceLease.TryAcquire();
        if (!_singleInstance.IsPrimaryInstance)
        {
            SingleInstanceLease.SignalExistingInstance();
            MessageBox.Show(
                "PADFORGE ya está en ejecución. No se permiten múltiples instancias para evitar sesiones de aislamiento concurrentes.",
                "Instancia existente",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        SessionEnding += OnSessionEnding;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var profilesDir = DistributionPaths.ResolveMutableProfilesDirectory(
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var preferencesPath = Path.Combine(profilesDir, "state", "device-preferences.json");

        _logger = new JsonlFileLogger();
        _logger.Log(StructuredLogLevel.Information, "App", "Startup", "PADFORGE iniciado en modo seguro (enrutamiento y HidHide desactivados).");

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
        var hidHideAdapter = new HidHideCliAdapter(hidHideDetector, logger: _logger);
        var recoveryStore = new JsonIsolationRecoveryStore();
        var recoveryService = new IsolationRecoveryService(hidHideAdapter, recoveryStore, _logger);
        var isolationService = new DeviceIsolationService(hidHideAdapter, recoveryStore, recoveryService, _logger);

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
            isolationService,
            _logger);

        _mainWindow = new MainWindow
        {
            DataContext = _mainViewModel
        };
        MainWindow = _mainWindow;
        _mainWindow.Show();

        _activationCts = new CancellationTokenSource();
        _ = _singleInstance.WaitForActivationAsync(() =>
        {
            Dispatcher.BeginInvoke(() => _mainWindow?.RestoreFromTray());
        }, _activationCts.Token);
    }

    public void PerformOrderlyShutdown(string reason)
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) != 0)
        {
            return;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        _logger?.Log(StructuredLogLevel.Information, "App", "ShutdownRequested", $"Cierre solicitado ({reason}).", result: reason);

        try
        {
            _activationCts?.Cancel();
            var stopResult = _mainViewModel?.ShutdownAndDispose();
            sw.Stop();
            var ok = stopResult is null || (stopResult.Succeeded && !stopResult.RequiresRecovery);
            var resultTag = stopResult is null
                ? "OK"
                : (ok ? "OK" : (stopResult.RequiresRecovery ? "RecoveryRequired" : "Incomplete"));
            var message = stopResult is null
                ? $"Cierre completado ({reason})."
                : $"Cierre finalizado ({reason}): {stopResult.SummaryMessage}";
            _logger?.Log(
                ok ? StructuredLogLevel.Information : (stopResult!.RequiresRecovery ? StructuredLogLevel.Critical : StructuredLogLevel.Error),
                "App",
                "ShutdownCompleted",
                message,
                sw.Elapsed.TotalMilliseconds,
                result: resultTag,
                detailsJson: stopResult is null
                    ? null
                    : System.Text.Json.JsonSerializer.Serialize(new
                    {
                        stopResult.Succeeded,
                        stopResult.RequiresRecovery,
                        stopResult.EngineStoppedSucceeded,
                        stopResult.NeutralizeSucceeded,
                        stopResult.VirtualsRemovedSucceeded,
                        stopResult.HidHideRestoredSucceeded,
                        stopResult.RemainingVirtualCount,
                        stopResult.Errors
                    }));
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Log(StructuredLogLevel.Error, "App", "ShutdownCompleted", $"Error durante cierre ({reason}): {ex.Message}", sw.Elapsed.TotalMilliseconds, result: "Error");
        }
        finally
        {
            FlushAndDisposeLogger();
            _activationCts?.Dispose();
            _activationCts = null;
            _singleInstance?.Dispose();
            _singleInstance = null;
        }
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        _isWindowsSessionEnding = true;
        PerformOrderlyShutdown($"WindowsSessionEnding:{e.ReasonSessionEnding}");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.Log(StructuredLogLevel.Critical, "App", "UnhandledDispatcherException", e.Exception.Message, result: "Faulted");
        FlushLoggerBounded();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.Log(StructuredLogLevel.Error, "App", "UnobservedTaskException", e.Exception.Message, result: "Observed");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        PerformOrderlyShutdown(_mainWindow?.ExitReason ?? "ApplicationExit");
        base.OnExit(e);
    }

    private void FlushLoggerBounded()
    {
        if (_logger is null)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            _logger.FlushAsync(cts.Token).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }

    private void FlushAndDisposeLogger()
    {
        if (_logger is null)
        {
            return;
        }

        FlushLoggerBounded();
        _logger.Dispose();
        _logger = null;
    }
}
