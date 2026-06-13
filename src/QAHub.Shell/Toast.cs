using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QAHub.Shell;

/// <summary>
/// Notificación visual propia del QA Hub.
///
/// Por qué no usar NotifyIcon.ShowBalloonTip: en Windows 10/11 los globos se
/// enrutan por el Centro de Actividades y son suprimidos por la Asistencia de
/// Concentración, el modo "no molestar" o las GPO corporativas que deshabilitan
/// notificaciones toast (escenario habitual en banca). El feedback del Motor
/// Ciego no puede depender de una política que no controlamos.
///
/// Esta ventana:
///  - NUNCA roba el foco (ShowActivated=false + WS_EX_NOACTIVATE).
///  - NUNCA intercepta clicks (WS_EX_TRANSPARENT: el mouse la atraviesa).
///  - No aparece en la barra de tareas ni en Alt+Tab (WS_EX_TOOLWINDOW).
///  - Se desvanece sola tras ~2 segundos.
/// </summary>
public static class Toast
{
    private static int _openCount;

    public static void Show(string title, string message, bool isError = false)
    {
        var window = new ToastWindow(title, message, isError);
        window.Show();
    }

    private sealed class ToastWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TRANSPARENT = 0x00000020;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly int _slot;

        public ToastWindow(string title, string message, bool isError)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;   // clave: jamás tomar el foco
            Focusable = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;

            var accent = isError
                ? Color.FromRgb(214, 69, 65)    // rojo error
                : Color.FromRgb(46, 160, 67);   // verde confirmación

            var panel = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
            panel.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            });
            panel.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush(Color.FromRgb(210, 210, 210)),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 320,
                Margin = new Thickness(0, 3, 0, 0)
            });

            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 28, 28, 30)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(6),
                Child = panel
            };

            _slot = _openCount++;

            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE,
                    exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
            };

            Loaded += (_, _) =>
            {
                // Esquina inferior derecha del área de trabajo del monitor primario,
                // apilando hacia arriba si hay varios toasts simultáneos.
                var wa = SystemParameters.WorkArea;
                Left = wa.Right - ActualWidth - 16;
                Top = wa.Bottom - (ActualHeight + 12) * (_slot % 4 + 1) - 4;

                var fade = new DoubleAnimation
                {
                    From = 1.0,
                    To = 0.0,
                    BeginTime = TimeSpan.FromMilliseconds(isError ? 3500 : 1800),
                    Duration = TimeSpan.FromMilliseconds(350)
                };
                fade.Completed += (_, _) => Close();
                BeginAnimation(OpacityProperty, fade);
            };

            Closed += (_, _) => _openCount = Math.Max(0, _openCount - 1);
        }
    }
}
