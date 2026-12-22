using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PadForge.Desktop.ViewModels;

namespace PadForge.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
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
        if (DataContext is MainViewModel vm && vm.HasUnsavedEditorChanges)
        {
            var result = MessageBox.Show(
                "Tienes cambios sin guardar en el Editor de mapeo. ¿Salir y descartarlos?",
                "Cambios pendientes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
            }
        }
    }
}
