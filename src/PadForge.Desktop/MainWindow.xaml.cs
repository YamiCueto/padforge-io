using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PadForge.Desktop.Services;
using PadForge.Desktop.ViewModels;

namespace PadForge.Desktop;

public partial class MainWindow : Window
{
    private readonly GlobalHotkeyService _globalHotkey = new();
    private TrayIconService? _trayIcon;
    private bool _explicitExit;
    private string _exitReason = "UserExit";

    public string ExitReason => _exitReason;

    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        SourceInitialized += OnSourceInitialized;
        StateChanged += OnWindowStateChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldVm)
        {
            oldVm.GlobalHotkeyRegistrationRequested -= RegisterGlobalHotkey;
            oldVm.OperationalStatusChanged -= SyncTrayStatus;
        }

        if (e.NewValue is MainViewModel vm)
        {
            vm.GlobalHotkeyRegistrationRequested += RegisterGlobalHotkey;
            vm.OperationalStatusChanged += SyncTrayStatus;

            _trayIcon ??= new TrayIconService(
                showWindow: () => Dispatcher.Invoke(RestoreFromTray),
                toggleGameMode: () => Dispatcher.Invoke(() => vm.ToggleGameModeCommand.Execute(null)),
                emergencyStop: () => Dispatcher.Invoke(() => vm.EmergencyStopCommand.Execute(null)),
                exitAndRestore: () => Dispatcher.Invoke(() =>
                {
                    _explicitExit = true;
                    _exitReason = "TrayExit";
                    Close();
                }));
            SyncTrayStatus();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            RegisterGlobalHotkey(vm.GlobalEmergencyHotkeyText);
        }
    }

    private void RegisterGlobalHotkey(string hotkeyText)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        var (_, message) = _globalHotkey.Register(this, hotkeyText, () =>
        {
            Dispatcher.Invoke(() => vm.EmergencyStopCommand.Execute(null));
        });
        vm.GlobalHotkeyStatus = message;
    }

    private void SyncTrayStatus()
    {
        if (DataContext is MainViewModel vm && _trayIcon is not null)
        {
            _trayIcon.UpdateStatus(vm.OperationalTitle, vm.TrayToggleActionLabel);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.MinimizeToTray && WindowState == WindowState.Minimized && _trayIcon is not null)
        {
            _trayIcon.IsVisible = true;
            Hide();
        }
    }

    public void RestoreFromTray()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
        }

        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        if (vm.MatchesEmergencyHotkey(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            vm.EmergencyStopCommand.Execute(null);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        var isSessionEnding = System.Windows.Application.Current is App { IsWindowsSessionEnding: true };
        if (!_explicitExit && !isSessionEnding && DataContext is MainViewModel vm && vm.HasUnsavedEditorChanges)
        {
            var result = MessageBox.Show(
                "Tienes cambios sin guardar en el Editor de mapeo. ¿Salir y descartarlos?",
                "Cambios pendientes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        _globalHotkey.Dispose();
        _trayIcon?.Dispose();
    }
}
