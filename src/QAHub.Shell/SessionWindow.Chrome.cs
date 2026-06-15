using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QAHub.Shell;

// Barra de título propia (WindowStyle=None + WindowChrome): botones de ventana,
// maximizar/restaurar y acciones de la barra superior (notificaciones, ayuda).
public partial class SessionWindow
{
    // Glifos Segoe MDL2: maximizar (E922) y restaurar (E923).
    private static readonly string MaximizeGlyph = ((char)0xE922).ToString();
    private static readonly string RestoreGlyph = ((char)0xE923).ToString();

    // Esquinas redondeadas de la ventana en Windows 11 (no-op en Win10).
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
            const int DWMWCP_ROUND = 2;
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { /* anterior a Win11: se ignora */ }

        // Sin esto, una ventana sin borde al maximizar se extiende sobre la barra
        // de tareas y recorta el contenido de abajo. Limitamos el tamaño máximo al
        // área de trabajo del monitor.
        ((HwndSource)PresentationSource.FromVisual(this)!).AddHook(MaximizeHook);
    }

    // ---- Maximizar respetando la barra de tareas (WM_GETMINMAXINFO) ----

    private const int WM_GETMINMAXINFO = 0x0024;
    private const int MONITOR_DEFAULTTONEAREST = 0x2;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int CbSize; public RECT Monitor; public RECT Work; public int Flags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);

    private IntPtr MaximizeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;

        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero)
        {
            var info = new MONITORINFO { CbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.MaxPosition.X = info.Work.Left - info.Monitor.Left;
                mmi.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
                mmi.MaxSize.X = info.Work.Right - info.Work.Left;
                mmi.MaxSize.Y = info.Work.Bottom - info.Work.Top;
                mmi.MinTrackSize.X = (int)MinWidth;
                mmi.MinTrackSize.Y = (int)MinHeight;
                Marshal.StructureToPtr(mmi, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    private void TitleBar_Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void TitleBar_MaxRestore(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void TitleBar_Close(object sender, RoutedEventArgs e) => Close();

    // Cambia el glifo/tooltip del botón según el estado (el tamaño al maximizar lo
    // limita MaximizeHook a través de WM_GETMINMAXINFO).
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool max = WindowState == WindowState.Maximized;
        if (MaxRestoreButton is not null)
        {
            MaxRestoreButton.Content = max ? RestoreGlyph : MaximizeGlyph;
            MaxRestoreButton.ToolTip = max ? "Restaurar" : "Maximizar";
        }
    }

    private void HelpButton_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this,
            "QA Hub — Recolector de evidencia de QA con integridad (SHA-256 + cadena HMAC, DPAPI).\n\n" +
            "Atajos: Ctrl+Shift+F9 (pantalla), Ctrl+Shift+F10 (región).\n" +
            "La guía completa está en el README del proyecto.",
            "QA Hub — Ayuda", MessageBoxButton.OK, MessageBoxImage.Information);
}
