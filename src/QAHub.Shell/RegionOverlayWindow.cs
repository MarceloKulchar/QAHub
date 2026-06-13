using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace QAHub.Shell;

/// <summary>
/// Ventana overlay a pantalla completa (escritorio virtual) para seleccionar
/// una región con click-and-drag.
///
/// Truco clave: el screenshot del escritorio se toma ANTES de mostrar este
/// overlay, y se usa como fondo. Eso "congela" la pantalla, garantiza que el
/// overlay no aparezca en la captura, y permite mapear la selección por
/// proporción (DIPs de la ventana -> píxeles del bitmap) sin pelear con el
/// DPI por monitor.
///
/// ESC o click-derecho cancelan.
/// </summary>
public sealed class RegionOverlayWindow : Window
{
    private readonly int _bitmapPixelWidth;
    private readonly int _bitmapPixelHeight;

    private readonly Canvas _canvas;
    private readonly Rectangle _selectionRect;
    private System.Windows.Point _startPoint;
    private bool _dragging;

    /// <summary>Región seleccionada en píxeles físicos del bitmap, o null si se canceló.</summary>
    public (int X, int Y, int Width, int Height)? SelectedRegion { get; private set; }

    public RegionOverlayWindow(byte[] frozenScreenPng)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;

        // Cubrir el escritorio virtual completo (DIPs según el monitor primario).
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        var bitmap = LoadBitmap(frozenScreenPng);
        _bitmapPixelWidth = bitmap.PixelWidth;
        _bitmapPixelHeight = bitmap.PixelHeight;

        _canvas = new Canvas();

        var background = new Image
        {
            Source = bitmap,
            Stretch = Stretch.Fill
        };
        // El Image llena el canvas vía binding a tamaño de ventana en Loaded.
        _canvas.Children.Add(background);

        // Velo oscuro para indicar "modo selección".
        var veil = new Rectangle
        {
            Fill = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0))
        };
        _canvas.Children.Add(veil);

        _selectionRect = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0, 160, 255)),
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(40, 0, 160, 255)),
            Visibility = Visibility.Collapsed
        };
        _canvas.Children.Add(_selectionRect);

        Content = _canvas;

        Loaded += (_, _) =>
        {
            background.Width = ActualWidth;
            background.Height = ActualHeight;
            veil.Width = ActualWidth;
            veil.Height = ActualHeight;
            Activate();
            Focus();
        };

        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonDown += (_, _) => Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Cancel(); };
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _startPoint = e.GetPosition(_canvas);
        _selectionRect.Visibility = Visibility.Visible;
        Canvas.SetLeft(_selectionRect, _startPoint.X);
        Canvas.SetTop(_selectionRect, _startPoint.Y);
        _selectionRect.Width = 0;
        _selectionRect.Height = 0;
        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;

        var current = e.GetPosition(_canvas);
        double x = Math.Min(current.X, _startPoint.X);
        double y = Math.Min(current.Y, _startPoint.Y);
        double w = Math.Abs(current.X - _startPoint.X);
        double h = Math.Abs(current.Y - _startPoint.Y);

        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = w;
        _selectionRect.Height = h;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        var end = e.GetPosition(_canvas);
        double xDip = Math.Min(end.X, _startPoint.X);
        double yDip = Math.Min(end.Y, _startPoint.Y);
        double wDip = Math.Abs(end.X - _startPoint.X);
        double hDip = Math.Abs(end.Y - _startPoint.Y);

        // Selecciones de menos de 5 DIPs se tratan como click accidental.
        if (wDip < 5 || hDip < 5)
        {
            Cancel();
            return;
        }

        // Mapeo proporcional DIPs -> píxeles del bitmap congelado.
        double scaleX = _bitmapPixelWidth / ActualWidth;
        double scaleY = _bitmapPixelHeight / ActualHeight;

        SelectedRegion = (
            X: (int)Math.Round(xDip * scaleX),
            Y: (int)Math.Round(yDip * scaleY),
            Width: Math.Max(1, (int)Math.Round(wDip * scaleX)),
            Height: Math.Max(1, (int)Math.Round(hDip * scaleY))
        );

        DialogResult = true;
        Close();
    }

    private void Cancel()
    {
        SelectedRegion = null;
        DialogResult = false;
        Close();
    }

    private static BitmapImage LoadBitmap(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
