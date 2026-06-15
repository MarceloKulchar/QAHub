using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QAHub.Shell;

/// <summary>
/// Visor "lightbox" dentro de la app: muestra la evidencia a tamaño grande
/// sobre un fondo oscuro. La rueda del mouse acerca/aleja; el clic alterna entre
/// ajustar a la ventana y verla al 100% (con scroll); Esc o clic derecho cierra.
/// No sale a un visor externo, así la evidencia nunca deja el control de QA Hub.
/// </summary>
public sealed class LightboxWindow : Window
{
    private const double MinZoom = 0.1;
    private const double MaxZoom = 8.0;

    private readonly Image _image;
    private readonly ScrollViewer _scroll;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly double _pixelWidth;
    private readonly double _pixelHeight;
    private bool _fit = true;   // true = ajustar a la ventana
    private double _zoom = 1.0;  // factor cuando NO está en modo ajustar

    public LightboxWindow(string imagePath)
    {
        Title = $"QA Hub — {Path.GetFileName(imagePath)}";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x21));

        var bitmap = LoadFull(imagePath);
        _pixelWidth = bitmap.PixelWidth;
        _pixelHeight = bitmap.PixelHeight;

        _image = new Image
        {
            Source = bitmap,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            LayoutTransform = _scale
        };

        _scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _image,
            Background = Brushes.Transparent
        };

        var hint = new TextBlock
        {
            Text = "Rueda = zoom  ·  Clic = 100% / ajustar  ·  Esc = cerrar",
            Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 11,
            IsHitTestVisible = false
        };

        Content = new Grid { Children = { _scroll, hint } };

        var work = SystemParameters.WorkArea;
        Width = Math.Min(_pixelWidth + 40, work.Width * 0.9);
        Height = Math.Min(_pixelHeight + 60, work.Height * 0.9);
        MinWidth = 400;
        MinHeight = 300;

        _image.MouseLeftButtonUp += (_, _) => ToggleZoom();
        MouseRightButtonUp += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.OemPlus || e.Key == Key.Add) Zoom(1.25);
            else if (e.Key == Key.OemMinus || e.Key == Key.Subtract) Zoom(1 / 1.25);
        };
        // PreviewMouseWheel: nos adelantamos al scroll del ScrollViewer para usar la rueda como zoom.
        _scroll.PreviewMouseWheel += (_, e) => { Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15); e.Handled = true; };
    }

    /// <summary>Acerca/aleja respecto al tamaño real (100%). Sale del modo "ajustar".</summary>
    private void Zoom(double factor)
    {
        if (_fit) _zoom = 1.0;          // partimos del 100% al salir de "ajustar"
        _fit = false;
        _zoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        ApplyZoom();
    }

    private void ToggleZoom()
    {
        _fit = !_fit;
        _zoom = 1.0;
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (_fit)
        {
            _image.Stretch = Stretch.Uniform;
            _image.Width = double.NaN;
            _image.Height = double.NaN;
            _scale.ScaleX = _scale.ScaleY = 1.0;
        }
        else
        {
            // Tamaño de píxel real escalado por _zoom, con scroll.
            _image.Stretch = Stretch.None;
            _image.Width = _pixelWidth;
            _image.Height = _pixelHeight;
            _scale.ScaleX = _scale.ScaleY = _zoom;
        }
    }

    private static BitmapImage LoadFull(string path)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // sin lock del archivo
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
