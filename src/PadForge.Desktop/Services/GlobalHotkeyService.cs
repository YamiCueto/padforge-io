using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace PadForge.Desktop.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4F50;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;

    private HwndSource? _source;
    private Action? _callback;
    private int _isExecuting;
    private bool _registered;

    public bool IsRegistered => _registered;

    public string StatusMessage { get; private set; } = "Atajo global no registrado.";

    public (bool Success, string Message) Register(Window window, string hotkeyText, Action callback)
    {
        Unregister();
        _callback = callback;

        if (!TryParseHotkey(hotkeyText, out var mods, out var vk))
        {
            StatusMessage = $"Formato de atajo global no válido: '{hotkeyText}'.";
            return (false, StatusMessage);
        }

        var helper = new WindowInteropHelper(window);
        var handle = helper.EnsureHandle();
        _source = HwndSource.FromHwnd(handle);
        if (_source is null)
        {
            StatusMessage = "No se pudo obtener el identificador de ventana para el atajo global.";
            return (false, StatusMessage);
        }

        _source.AddHook(WndProc);
        if (!RegisterHotKey(handle, HotkeyId, mods | ModNoRepeat, vk))
        {
            var err = Marshal.GetLastWin32Error();
            _source.RemoveHook(WndProc);
            _source = null;
            StatusMessage = err == 1409
                ? $"Conflicto: '{hotkeyText}' ya está ocupado por otra aplicación (Win32 1409)."
                : $"No se pudo registrar el atajo global '{hotkeyText}' (Win32 {err}).";
            return (false, StatusMessage);
        }

        _registered = true;
        StatusMessage = $"Atajo global activo: {hotkeyText}.";
        return (true, StatusMessage);
    }

    public void Unregister()
    {
        if (_source is not null)
        {
            if (_registered)
            {
                UnregisterHotKey(_source.Handle, HotkeyId);
                _registered = false;
            }

            _source.RemoveHook(WndProc);
            _source = null;
        }
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        Key parsedKey = Key.None;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || raw.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModControl;
            }
            else if (raw.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModAlt;
            }
            else if (raw.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModShift;
            }
            else if (Enum.TryParse<Key>(raw, ignoreCase: true, out var key))
            {
                parsedKey = key;
            }
        }

        if (parsedKey == Key.None)
        {
            return false;
        }

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(parsedKey);
        return virtualKey != 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            if (Interlocked.CompareExchange(ref _isExecuting, 1, 0) == 0)
            {
                try
                {
                    _callback?.Invoke();
                }
                finally
                {
                    Volatile.Write(ref _isExecuting, 0);
                }
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose() => Unregister();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
