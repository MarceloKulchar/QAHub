using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace QAHub.Shell;

/// <summary>
/// Hotkeys globales con RegisterHotKey (user32.dll) sobre una ventana
/// message-only invisible. Esta es la vía "limpia" de Windows: a diferencia
/// de los hooks de teclado de bajo nivel (SetWindowsHookEx WH_KEYBOARD_LL),
/// NO intercepta el teclado completo, por lo que los EDR bancarios no lo
/// clasifican como keylogger, y el sistema entrega el WM_HOTKEY sin robar
/// el foco de la aplicación activa.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    // Modificadores de RegisterHotKey
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = new();
    private int _nextId = 1;
    private bool _disposed;

    public GlobalHotkeyManager()
    {
        // Ventana message-only: existe solo para recibir mensajes, jamás es visible
        // ni participa del Z-order, por lo que no puede afectar el foco del usuario.
        var parameters = new HwndSourceParameters("QAHubHotkeySink")
        {
            Width = 0,
            Height = 0,
            ParentWindow = HWND_MESSAGE,
            WindowStyle = 0x40000000 // WS_CHILD: requerido al declarar parent HWND_MESSAGE
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// Registra un hotkey desde un string tipo "Ctrl+Shift+F9".
    /// </summary>
    /// <returns>true si Windows aceptó el registro; false si otro proceso ya lo posee.</returns>
    public bool TryRegister(string hotkeyDefinition, Action callback)
    {
        if (!TryParse(hotkeyDefinition, out uint modifiers, out uint vk))
            return false;

        int id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, modifiers | MOD_NOREPEAT, vk))
            return false;

        _handlers[id] = callback;
        return true;
    }

    public static bool IsValidDefinition(string hotkeyDefinition) =>
        TryParse(hotkeyDefinition, out _, out _);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    private static bool TryParse(string definition, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;

        foreach (var raw in definition.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": modifiers |= MOD_CONTROL; break;
                case "ALT": modifiers |= MOD_ALT; break;
                case "SHIFT": modifiers |= MOD_SHIFT; break;
                case "WIN" or "WINDOWS": modifiers |= MOD_WIN; break;
                default:
                    // La tecla principal se resuelve con el enum Keys de WinForms,
                    // que mapea directo a Virtual-Key codes.
                    if (Enum.TryParse<System.Windows.Forms.Keys>(raw, ignoreCase: true, out var key))
                        vk = (uint)key;
                    else
                        return false;
                    break;
            }
        }

        return vk != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var id in _handlers.Keys)
            UnregisterHotKey(_source.Handle, id);

        _handlers.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
