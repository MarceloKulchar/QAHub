using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace QAHub.Shell;

/// <summary>
/// Editor de anotaciones integrado (estilo Herramienta de Recortes): flechas,
/// rectángulos y elipses de colores sobre la evidencia, con deshacer. A
/// diferencia de Recortes, el resultado nunca sale del control de QA Hub: se
/// renderiza al tamaño de píxel original y vuelve al pipeline (watermark ya
/// presente + SHA-256 + cadena HMAC) como evidencia "annotation".
/// </summary>
public sealed class AnnotationWindow : Window
{
    private enum Tool { Arrow, Rectangle, Ellipse, Text, Redact }

    private const double MinZoom = 0.2;
    private const double MaxZoom = 6.0;

    private readonly Canvas _canvas;
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly Stack<UIElement> _undo = new();
    private TextBlock? _zoomLabel;

    private Tool _tool = Tool.Arrow;
    private Brush _color = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));
    private double _thickness = 3;

    private Point _start;
    private Shape? _draft;

    /// <summary>PNG anotado al tamaño de píxel original, o null si se canceló.</summary>
    public byte[]? ResultPng { get; private set; }

    /// <summary>Anota una evidencia ya guardada (desde su archivo).</summary>
    public AnnotationWindow(string imagePath) : this(LoadBitmap(imagePath)) { }

    /// <summary>
    /// Anota una imagen recién capturada en memoria (estilo ALM: congela y
    /// permite dibujar antes de guardar). El watermark/hash se aplican después,
    /// sobre el resultado, en el pipeline.
    /// </summary>
    public AnnotationWindow(byte[] png) : this(LoadBitmap(png)) { }

    private AnnotationWindow(BitmapSource bitmap)
    {
        Title = "QA Hub — Anotar evidencia";
        Background = ThemeManager.Get("Theme.Window");
        Foreground = ThemeManager.Get("Theme.Text"); // se hereda a labels/radios/combos
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _pixelWidth = bitmap.PixelWidth;
        _pixelHeight = bitmap.PixelHeight;

        // Canvas a tamaño de píxel: las coordenadas de dibujo SON píxeles de la
        // imagen, así el render final no depende del DPI del monitor.
        _canvas = new Canvas
        {
            Width = _pixelWidth,
            Height = _pixelHeight,
            Cursor = Cursors.Cross,
            Background = Brushes.Transparent,
            // El zoom es LayoutTransform: agranda el lienzo visualmente, pero
            // GetPosition(_canvas) sigue devolviendo coordenadas en píxeles reales,
            // así el render final y las anotaciones quedan siempre alineados.
            LayoutTransform = _zoom
        };
        _canvas.Children.Add(new Image
        {
            Source = bitmap,
            Width = _pixelWidth,
            Height = _pixelHeight,
            Stretch = Stretch.Fill
        });
        _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseLeftButtonUp += OnCanvasMouseUp;

        // Layout en 3 filas: herramientas (arriba), lienzo (centro, scrolleable),
        // acciones (abajo). Grid en vez de DockPanel para que nada se estire de
        // forma inesperada.
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var toolbar = BuildTopToolbar();
        Grid.SetRow(toolbar, 0);
        root.Children.Add(toolbar);

        // Lienzo centrado dentro del scroll, con borde para que se vean los límites.
        var canvasHost = new Border
        {
            Background = ThemeManager.Get("Theme.PreviewBg"),
            BorderBrush = ThemeManager.Get("Theme.Border"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _canvas
        };
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10),
            Content = canvasHost
        };
        // Ctrl+rueda = zoom (la rueda sola sigue haciendo scroll para imágenes altas).
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            ApplyZoom(e.Delta > 0 ? 1.15 : 1 / 1.15);
            e.Handled = true;
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var actions = BuildBottomBar();
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);

        Content = root;

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(_pixelWidth + 80, workArea.Width * 0.92);
        Height = Math.Min(_pixelHeight + 170, workArea.Height * 0.92);
        MinWidth = 620;
        MinHeight = 420;
    }

    // ---------------- Barras ----------------

    /// <summary>Herramientas de dibujo (arriba). WrapPanel para que ajusten en ventanas angostas.</summary>
    private UIElement BuildTopToolbar()
    {
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 6) };

        bar.Children.Add(ToolRadio("Flecha", Tool.Arrow, isChecked: true));
        bar.Children.Add(ToolRadio("Rectángulo", Tool.Rectangle));
        bar.Children.Add(ToolRadio("Elipse", Tool.Ellipse));
        bar.Children.Add(ToolRadio("Texto", Tool.Text));
        var redact = ToolRadio("Censurar", Tool.Redact);
        redact.ToolTip = "Tapa datos sensibles con una caja negra opaca (irreversible). Queda en la evidencia antes del hash.";
        bar.Children.Add(redact);

        bar.Children.Add(new TextBlock
        {
            Text = "Color:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 6, 0)
        });
        bar.Children.Add(ColorCombo());

        bar.Children.Add(new TextBlock
        {
            Text = "Grosor:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 6, 0)
        });
        bar.Children.Add(ThicknessCombo());

        var undo = new Button { Content = "↶ Deshacer", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(14, 0, 0, 0) };
        undo.Click += (_, _) =>
        {
            if (_undo.Count > 0)
                _canvas.Children.Remove(_undo.Pop());
        };
        bar.Children.Add(undo);

        // Zoom: − / % / +  (Ctrl+rueda también funciona sobre el lienzo).
        var zoomOut = new Button { Content = "−", Width = 28, Padding = new Thickness(0, 4, 0, 4), Margin = new Thickness(14, 0, 0, 0), ToolTip = "Alejar (Ctrl+rueda)" };
        zoomOut.Click += (_, _) => ApplyZoom(1 / 1.15);
        bar.Children.Add(zoomOut);

        _zoomLabel = new TextBlock
        {
            Text = "100%",
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Width = 46,
            Cursor = Cursors.Hand,
            ToolTip = "Clic para restablecer a 100%"
        };
        _zoomLabel.MouseLeftButtonUp += (_, _) => SetZoom(1.0);
        bar.Children.Add(_zoomLabel);

        var zoomIn = new Button { Content = "+", Width = 28, Padding = new Thickness(0, 4, 0, 4), ToolTip = "Acercar (Ctrl+rueda)" };
        zoomIn.Click += (_, _) => ApplyZoom(1.15);
        bar.Children.Add(zoomIn);

        return new Border
        {
            Background = ThemeManager.Get("Theme.Surface"),
            BorderBrush = ThemeManager.Get("Theme.Border"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = bar
        };
    }

    /// <summary>Acciones (abajo, alineadas a la derecha).</summary>
    private UIElement BuildBottomBar()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 8, 12, 12)
        };

        var save = new Button
        {
            Content = "Guardar como nueva evidencia",
            Padding = new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 8, 0),
            FontWeight = FontWeights.SemiBold,
            Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x6C, 0xDF)),
            Foreground = Brushes.White,
            IsDefault = true
        };
        save.Click += (_, _) => Save();

        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(16, 6, 16, 6), IsCancel = true };

        panel.Children.Add(save);
        panel.Children.Add(cancel);

        // Copiar imagen al portapapeles (no cierra el editor) — a la izquierda.
        var copy = new Button
        {
            Content = "Copiar imagen",
            Padding = new Thickness(16, 6, 16, 6),
            ToolTip = "Copia la imagen con las anotaciones actuales al portapapeles"
        };
        copy.Click += (_, _) => CopyToClipboard(copy);

        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(12, 8, 12, 12) };
        DockPanel.SetDock(copy, Dock.Left);
        DockPanel.SetDock(panel, Dock.Right);
        panel.Margin = new Thickness(0); // el margen ya lo pone el DockPanel
        bar.Children.Add(copy);
        bar.Children.Add(panel);

        return new Border
        {
            Background = ThemeManager.Get("Theme.Surface"),
            BorderBrush = ThemeManager.Get("Theme.Border"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = bar
        };
    }

    /// <summary>Multiplica el zoom actual (rueda/botones), con tope min/máx.</summary>
    private void ApplyZoom(double factor) => SetZoom(_zoom.ScaleX * factor);

    /// <summary>Fija el zoom absoluto y refresca la etiqueta de porcentaje.</summary>
    private void SetZoom(double value)
    {
        value = Math.Clamp(value, MinZoom, MaxZoom);
        _zoom.ScaleX = _zoom.ScaleY = value;
        if (_zoomLabel is not null) _zoomLabel.Text = $"{value * 100:0}%";
    }

    private RadioButton ToolRadio(string label, Tool tool, bool isChecked = false)
    {
        var radio = new RadioButton
        {
            Content = label,
            GroupName = "tool",
            IsChecked = isChecked,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        radio.Checked += (_, _) => _tool = tool;
        return radio;
    }

    private ComboBox ColorCombo()
    {
        var options = new (string Name, Color Color)[]
        {
            ("Rojo", Color.FromRgb(0xE5, 0x39, 0x35)),
            ("Amarillo", Color.FromRgb(0xFD, 0xD8, 0x35)),
            ("Verde", Color.FromRgb(0x43, 0xA0, 0x46)),
            ("Azul", Color.FromRgb(0x1E, 0x88, 0xE5)),
            ("Negro", Color.FromRgb(0x21, 0x21, 0x21))
        };

        var combo = new ComboBox { VerticalAlignment = VerticalAlignment.Center, Width = 110 };
        foreach (var (name, color) in options)
        {
            var swatch = new System.Windows.Shapes.Rectangle
            {
                Width = 12,
                Height = 12,
                Fill = new SolidColorBrush(color),
                Margin = new Thickness(0, 0, 6, 0)
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(swatch);
            panel.Children.Add(new TextBlock { Text = name });
            combo.Items.Add(new ComboBoxItem { Content = panel, Tag = color });
        }
        combo.SelectedIndex = 0;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: Color color })
                _color = new SolidColorBrush(color);
        };
        return combo;
    }

    private ComboBox ThicknessCombo()
    {
        var combo = new ComboBox { VerticalAlignment = VerticalAlignment.Center, Width = 56 };
        foreach (double value in new[] { 2d, 3d, 5d, 8d })
            combo.Items.Add(new ComboBoxItem { Content = value.ToString("0"), Tag = value });
        combo.SelectedIndex = 1;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: double value })
                _thickness = value;
        };
        return combo;
    }

    // ---------------- Dibujo ----------------

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(_canvas);

        if (_tool == Tool.Text)
        {
            PlaceText(point);
            return; // el texto no se arrastra
        }

        _start = point;
        _draft = CreateShape();
        _canvas.Children.Add(_draft);
        UpdateDraft(_start);
        _canvas.CaptureMouse();
    }

    /// <summary>Coloca un cuadro de texto editable en el punto; al terminar queda como anotación.</summary>
    private void PlaceText(Point at)
    {
        var box = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = _color,
            FontSize = 10 + _thickness * 4,
            FontWeight = FontWeights.SemiBold,
            MinWidth = 40,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Tag = "annotation-text"
        };
        Canvas.SetLeft(box, at.X);
        Canvas.SetTop(box, at.Y);
        _canvas.Children.Add(box);
        _undo.Push(box);

        // Si queda vacío al perder foco, se descarta.
        box.LostFocus += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                _canvas.Children.Remove(box);
                if (_undo.Count > 0 && ReferenceEquals(_undo.Peek(), box)) _undo.Pop();
            }
        };

        box.Loaded += (_, _) => box.Focus();
        box.Focus();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_draft is null || e.LeftButton != MouseButtonState.Pressed) return;
        UpdateDraft(e.GetPosition(_canvas));
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draft is null) return;
        _canvas.ReleaseMouseCapture();

        var end = e.GetPosition(_canvas);
        UpdateDraft(end);

        // Trazos de menos de 4 px se tratan como click accidental.
        if (Math.Abs(end.X - _start.X) < 4 && Math.Abs(end.Y - _start.Y) < 4)
            _canvas.Children.Remove(_draft);
        else
            _undo.Push(_draft);

        _draft = null;
    }

    private Shape CreateShape() => _tool switch
    {
        Tool.Rectangle => new System.Windows.Shapes.Rectangle
        {
            Stroke = _color,
            StrokeThickness = _thickness
        },
        // Censura: caja negra OPACA que tapa los datos (irreversible, a prueba de auditoría).
        Tool.Redact => new System.Windows.Shapes.Rectangle
        {
            Fill = Brushes.Black,
            Stroke = Brushes.Black,
            StrokeThickness = 1
        },
        Tool.Ellipse => new Ellipse
        {
            Stroke = _color,
            StrokeThickness = _thickness
        },
        _ => new System.Windows.Shapes.Path
        {
            Stroke = _color,
            Fill = _color, // la punta de la flecha es un triángulo relleno
            StrokeThickness = _thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        }
    };

    private void UpdateDraft(Point current)
    {
        if (_draft is System.Windows.Shapes.Path path)
        {
            path.Data = BuildArrowGeometry(_start, current, _thickness);
            return;
        }

        Canvas.SetLeft(_draft!, Math.Min(_start.X, current.X));
        Canvas.SetTop(_draft!, Math.Min(_start.Y, current.Y));
        _draft!.Width = Math.Abs(current.X - _start.X);
        _draft.Height = Math.Abs(current.Y - _start.Y);
    }

    private static Geometry BuildArrowGeometry(Point from, Point to, double thickness)
    {
        var direction = to - from;
        if (direction.Length < 1)
            direction = new Vector(1, 0);
        direction.Normalize();
        var perpendicular = new Vector(-direction.Y, direction.X);

        double headLength = Math.Max(12, thickness * 4);
        double headWidth = headLength * 0.7;
        Point headBase = to - direction * headLength;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            // Cuerpo: línea hasta la base de la punta (no hasta el final, para
            // que el trazo no asome por delante del triángulo).
            ctx.BeginFigure(from, isFilled: false, isClosed: false);
            ctx.LineTo(headBase, isStroked: true, isSmoothJoin: false);

            // Punta: triángulo relleno.
            ctx.BeginFigure(to, isFilled: true, isClosed: true);
            ctx.LineTo(headBase + perpendicular * (headWidth / 2), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(headBase - perpendicular * (headWidth / 2), isStroked: true, isSmoothJoin: false);
        }
        geometry.Freeze();
        return geometry;
    }

    // ---------------- Guardado ----------------

    private void Save()
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(RenderCanvas()));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        ResultPng = ms.ToArray();
        DialogResult = true;
    }

    /// <summary>
    /// Renderiza el lienzo (imagen + anotaciones) a 1:1 (píxeles reales), sin el zoom
    /// de pantalla: resetea el LayoutTransform, renderiza y lo restaura. Reutilizado
    /// por Guardar y por Copiar imagen.
    /// </summary>
    private RenderTargetBitmap RenderCanvas()
    {
        double shownZoom = _zoom.ScaleX;
        _zoom.ScaleX = _zoom.ScaleY = 1.0;

        var bitmap = new RenderTargetBitmap(_pixelWidth, _pixelHeight, 96, 96, PixelFormats.Pbgra32);
        _canvas.Measure(new Size(_pixelWidth, _pixelHeight));
        _canvas.Arrange(new Rect(0, 0, _pixelWidth, _pixelHeight));
        _canvas.UpdateLayout();
        bitmap.Render(_canvas);

        _zoom.ScaleX = _zoom.ScaleY = shownZoom; // restaura la vista por si el usuario sigue editando
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Copia la imagen con las anotaciones actuales al portapapeles (sin cerrar el editor).</summary>
    private void CopyToClipboard(Button source)
    {
        try
        {
            Clipboard.SetImage(RenderCanvas());

            // Feedback breve en el propio botón (sin diálogos molestos).
            object original = source.Content;
            source.Content = "✓ Copiada";
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) => { source.Content = original; timer.Stop(); };
            timer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudo copiar la imagen al portapapeles.\n" + ex.Message,
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static BitmapImage LoadBitmap(string path)
    {
        // Carga sin lock del archivo (OnLoad) para no bloquear verificaciones.
        using var stream = File.OpenRead(path);
        return LoadBitmap(stream);
    }

    private static BitmapImage LoadBitmap(byte[] png)
    {
        using var stream = new MemoryStream(png);
        return LoadBitmap(stream);
    }

    private static BitmapImage LoadBitmap(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
