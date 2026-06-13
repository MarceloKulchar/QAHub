using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QAHub.Shell;

/// <summary>
/// Visor "lightbox" dentro de la app: muestra la evidencia a tamaño grande
/// sobre un fondo oscuro. Clic o doble clic alterna entre ajustar a la ventana
/// y verla al 100% (con scroll); Esc o clic derecho cierra. No sale a un visor
/// externo, así la evidencia nunca deja el control de QA Hub.
/// </summary>
public sealed class LightboxWindow : Window
{
    private readonly Image _image;
    private readonly ScrollViewer _scroll;
    private readonly double _pixelWidth;
    private readonly double _pixelHeight;
    private bool _actualSize;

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
            StretchDirection = StretchDirection.DownOnly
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
            Text = "Clic = 100% / ajustar  ·  Esc = cerrar",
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
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void ToggleZoom()
    {
        _actualSize = !_actualSize;
        if (_actualSize)
        {
            // 100%: tamaño de píxel real, con scroll.
            _image.Stretch = Stretch.None;
            _image.Width = _pixelWidth;
            _image.Height = _pixelHeight;
        }
        else
        {
            _image.Stretch = Stretch.Uniform;
            _image.Width = double.NaN;
            _image.Height = double.NaN;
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
