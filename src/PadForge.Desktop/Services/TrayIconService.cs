using System.Drawing;
using System.Windows.Forms;

namespace PadForge.Desktop.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _toggleGameModeItem;

    public TrayIconService(
        Action showWindow,
        Action toggleGameMode,
        Action emergencyStop,
        Action exitAndRestore)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Mostrar PADFORGE", null, (_, _) => showWindow());
        _toggleGameModeItem = new ToolStripMenuItem("Activar modo juego", null, (_, _) => toggleGameMode());
        menu.Items.Add(_toggleGameModeItem);
        menu.Items.Add("Parada de emergencia", null, (_, _) => emergencyStop());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir y restaurar dispositivos", null, (_, _) => exitAndRestore());

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PADFORGE — Vista previa",
            ContextMenuStrip = menu,
            Visible = false
        };
        _notifyIcon.DoubleClick += (_, _) => showWindow();
    }

    public bool IsVisible
    {
        get => _notifyIcon.Visible;
        set => _notifyIcon.Visible = value;
    }

    public void UpdateStatus(string title, bool isGameModeActive)
    {
        var text = $"PADFORGE — {title}";
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
        _toggleGameModeItem.Text = isGameModeActive ? "Desactivar modo juego" : "Activar modo juego";
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
