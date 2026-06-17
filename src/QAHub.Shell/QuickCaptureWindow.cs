using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using QAHub.Core.Entities;

namespace QAHub.Shell;

/// <summary>
/// Navegador de Captura Rápida en forma de "píldora" flotante (siempre encima,
/// arrastrable, sin bordes). Compacta: cámara + navegación de pasos (ida/vuelta)
/// + expandir + cerrar. Expandida: además selector de caso, pegar/paso/renombrar,
/// exportar y miniaturas (cada una con ⋮). Espeja el caso/paso con la sesión.
/// </summary>
public sealed class QuickCaptureWindow : Window
{
    // Glifos Segoe MDL2 (por código, para no pegar caracteres literales).
    private static readonly string GlyphCamera = ((char)0xE722).ToString();
    private static readonly string GlyphPrev = ((char)0xE76B).ToString();
    private static readonly string GlyphNext = ((char)0xE76C).ToString();
    private static readonly string GlyphExpand = ((char)0xE740).ToString();
    private static readonly string GlyphCollapse = ((char)0xE73F).ToString();
    private static readonly string GlyphClose = ((char)0xE8BB).ToString();

    private readonly SessionWindow _owner;

    private readonly ComboBox _cpmCombo = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox _cpmSearchBox = new() { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(6, 3, 6, 3), ToolTip = "Escribí para buscar un caso" };
    private readonly Button _prev = new() { Content = GlyphPrev, ToolTip = "Paso anterior" };
    private readonly Button _next = new() { Content = GlyphNext, ToolTip = "Paso siguiente" };
    private readonly TextBlock _stepLabel = new()
    {
        TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, FontWeight = FontWeights.SemiBold,
        MinWidth = 150, MaxWidth = 240, Margin = new Thickness(4, 0, 4, 0)
    };
    private readonly Button _captureBtn = new() { Content = GlyphCamera, Width = 52, Height = 52, ToolTip = "Capturar región en este paso" };
    private readonly Button _expandToggle = new() { Content = GlyphExpand, ToolTip = "Mostrar más" };
    private readonly Button _closeBtn = new() { Content = GlyphClose, ToolTip = "Cerrar" };

    private readonly Button _pasteBtn = new() { Content = "Pegar", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _addStep = new() { Content = "+ Paso", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _renameStep = new() { Content = "Renombrar", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _wordBtn = new() { Content = "Word", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _pdfBtn = new() { Content = "PDF", Padding = new Thickness(10, 4, 10, 4) };

    private readonly TextBlock _countLabel = new() { Margin = new Thickness(0, 8, 0, 4), FontSize = 11 };
    private readonly WrapPanel _thumbs = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _expandedPanel = new();

    private bool _loading;
    private bool _expanded;
    private long? _cpmId;
    private List<Step> _steps = new();
    private int _stepIndex;

    public QuickCaptureWindow(SessionWindow owner)
    {
        _owner = owner;

        Title = "QA Hub — Captura Rápida";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        BuildLayout();

        var work = SystemParameters.WorkArea;
        Left = work.Right - 460;
        Top = work.Top + 90;

        _captureBtn.Style = Res("CircleAccentButton");
        foreach (var b in new[] { _prev, _next, _expandToggle, _closeBtn }) b.Style = Res("PillIconButton");

        _cpmCombo.SelectionChanged += (_, _) => { if (!_loading) { _stepIndex = 0; SelectCpm(SelectedComboCpm(), activate: true); } };
        _cpmSearchBox.TextChanged += (_, _) => FilterCombo(_cpmSearchBox.Text, openDropdown: true);
        _prev.Click += (_, _) => { if (_stepIndex > 0) { _stepIndex--; UpdateStepUi(activate: true); } };
        _next.Click += (_, _) => { if (_stepIndex < _steps.Count - 1) { _stepIndex++; UpdateStepUi(activate: true); } };
        _captureBtn.Click += async (_, _) => { if (_cpmId is long id) await _owner.CaptureRegionForQuickAsync(id, CurrentStepId, this); };
        _pasteBtn.Click += (_, _) => { if (_cpmId is long id) WithoutTopmost(() => _owner.PasteForQuick(id, CurrentStepId)); };
        _addStep.Click += (_, _) =>
        {
            if (_cpmId is not long id) return;
            WithoutTopmost(() => _owner.AddStepForQuick(id));
            _stepIndex = Math.Max(0, _steps.Count - 1);
            UpdateStepUi(activate: true);
        };
        _renameStep.Click += (_, _) => { if (CurrentStepId is long sid) { WithoutTopmost(() => _owner.RenameStepForQuick(sid)); UpdateStepUi(activate: false); } };
        _wordBtn.Click += (_, _) => WithoutTopmost(_owner.ExportWordFromQuick);
        _pdfBtn.Click += (_, _) => WithoutTopmost(_owner.ExportPdfFromQuick);
        _expandToggle.Click += (_, _) => SetExpanded(!_expanded);
        _closeBtn.Click += (_, _) => Close();

        _owner.EvidenceChanged += OnEvidenceChanged;
        Closed += (_, _) => _owner.EvidenceChanged -= OnEvidenceChanged;

        InitSelection();
        SetExpanded(false); // arranca como píldora compacta
    }

    private long? CurrentStepId => _steps.Count > 0 ? _steps[_stepIndex].Id : null;
    private static Style Res(string key) => (Style)Application.Current.FindResource(key);

    private void WithoutTopmost(Action action)
    {
        Topmost = false;
        try { action(); }
        finally { Topmost = true; }
    }

    private void BuildLayout()
    {
        // Fila compacta (siempre visible): cámara · ‹ paso › · | · expandir · cerrar
        var sep = new Border { Width = 1, Height = 26, Background = ThemeManager.Get("Theme.Border"), Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        var compact = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        compact.Children.Add(_captureBtn);
        compact.Children.Add(new Border { Width = 8 });
        compact.Children.Add(_prev);
        compact.Children.Add(_stepLabel);
        compact.Children.Add(_next);
        compact.Children.Add(sep);
        compact.Children.Add(_expandToggle);
        compact.Children.Add(_closeBtn);

        // Panel expandido (colapsable)
        BuildExpandedPanel();

        var stack = new StackPanel();
        stack.Children.Add(compact);
        stack.Children.Add(_expandedPanel);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(26),
            Background = ThemeManager.Get("Theme.Surface"),
            BorderBrush = ThemeManager.Get("Theme.Border"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(18), // espacio para la sombra
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.30, Direction = 270 },
            Child = stack
        };
        // Arrastrar desde cualquier zona vacía de la píldora.
        pill.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } } };

        Content = pill;
    }

    private void BuildExpandedPanel()
    {
        _expandedPanel.Margin = new Thickness(2, 10, 2, 2);
        _expandedPanel.Children.Add(new Border { Height = 1, Background = ThemeManager.Get("Theme.Border"), Margin = new Thickness(0, 0, 0, 10) });

        _expandedPanel.Children.Add(new TextBlock { Text = "Caso (CPM)", FontSize = 11, Foreground = ThemeManager.Get("Theme.TextMuted"), Margin = new Thickness(0, 0, 0, 2) });
        _expandedPanel.Children.Add(_cpmSearchBox);
        _expandedPanel.Children.Add(_cpmCombo);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        actions.Children.Add(_pasteBtn);
        actions.Children.Add(_addStep);
        actions.Children.Add(_renameStep);
        actions.Children.Add(_wordBtn);
        actions.Children.Add(_pdfBtn);
        _expandedPanel.Children.Add(actions);

        _expandedPanel.Children.Add(_countLabel);
        _expandedPanel.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 84,
            MaxWidth = 360,
            Content = _thumbs
        });
    }

    private void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        _expandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        _expandToggle.Content = expanded ? GlyphCollapse : GlyphExpand;
        _expandToggle.ToolTip = expanded ? "Reducir" : "Mostrar más";
    }

    private void InitSelection()
    {
        BuildCpmItems();
        var (cpmId, stepId) = _owner.CurrentTarget;
        long? start = cpmId ?? _owner.CurrentCpms.FirstOrDefault()?.Id;

        _stepIndex = 0;
        if (start is long sc && stepId is long st)
        {
            int i = _owner.StepsOf(sc).ToList().FindIndex(s => s.Id == st);
            if (i >= 0) _stepIndex = i;
        }
        SelectCpm(start, activate: true);
    }

    private void BuildCpmItems()
    {
        _loading = true;
        _cpmCombo.Items.Clear();
        foreach (var cpm in _owner.CurrentCpms)
            _cpmCombo.Items.Add(new ComboBoxItem { Content = $"CPM: {cpm.Name}", Tag = cpm.Id });
        _loading = false;
        FilterCombo(_cpmSearchBox.Text, openDropdown: false); // re-aplica el filtro tras reconstruir
    }

    /// <summary>Filtra los casos del combo por texto (oculta los que no coinciden).</summary>
    private void FilterCombo(string text, bool openDropdown)
    {
        text = text.Trim();
        foreach (var item in _cpmCombo.Items)
            if (item is ComboBoxItem ci)
                ci.Visibility = text.Length == 0
                    || (ci.Content?.ToString()?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                    ? Visibility.Visible : Visibility.Collapsed;
        if (openDropdown) _cpmCombo.IsDropDownOpen = text.Length > 0;
    }

    private long? SelectedComboCpm() => (_cpmCombo.SelectedItem as ComboBoxItem)?.Tag as long?;

    private void SelectCpm(long? cpmId, bool activate)
    {
        if (cpmId is null || _owner.CurrentCpms.All(c => c.Id != cpmId))
            cpmId = _owner.CurrentCpms.FirstOrDefault()?.Id;

        _cpmId = cpmId;

        _loading = true;
        _cpmCombo.SelectedIndex = IndexOfCpm(cpmId);
        _loading = false;

        _steps = cpmId is long id ? _owner.StepsOf(id).ToList() : new List<Step>();
        if (_stepIndex >= _steps.Count) _stepIndex = Math.Max(0, _steps.Count - 1);
        if (_stepIndex < 0) _stepIndex = 0;

        UpdateStepUi(activate);
    }

    private int IndexOfCpm(long? cpmId)
    {
        if (cpmId is null) return -1;
        int i = 0;
        foreach (var item in _cpmCombo.Items)
        {
            if (item is ComboBoxItem { Tag: long id } && id == cpmId) return i;
            i++;
        }
        return -1;
    }

    private void UpdateStepUi(bool activate)
    {
        bool hasCpm = _cpmId is not null;
        bool hasSteps = _steps.Count > 0;

        _stepLabel.Text = !hasCpm ? "Sin casos"
            : !hasSteps ? "Sin pasos"
            : $"Paso {_stepIndex + 1} de {_steps.Count}: {_steps[_stepIndex].Name}";

        _prev.IsEnabled = hasSteps && _stepIndex > 0;
        _next.IsEnabled = hasSteps && _stepIndex < _steps.Count - 1;
        _addStep.IsEnabled = hasCpm;
        _renameStep.IsEnabled = hasSteps;
        _captureBtn.IsEnabled = hasCpm;
        _pasteBtn.IsEnabled = hasCpm;

        if (activate && _cpmId is long id) _owner.SetActiveTarget(id, CurrentStepId);

        RefreshEvidence();
    }

    private void RefreshEvidence()
    {
        _thumbs.Children.Clear();
        if (_cpmId is not long id)
        {
            _countLabel.Text = "Creá un caso para empezar a capturar.";
            return;
        }

        var evidence = _owner.EvidenceOf(id, CurrentStepId);
        _countLabel.Text = $"Evidencias en este {(_steps.Count > 0 ? "paso" : "caso")}: {evidence.Count}";
        foreach (var ev in evidence)
            if (BuildThumb(ev) is { } thumb)
                _thumbs.Children.Add(thumb);
    }

    private FrameworkElement? BuildThumb(Evidence ev)
    {
        if (LoadThumb(ev.FilePath) is not { } src) return null;

        var img = new Image { Source = src, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Cursor = Cursors.Hand };
        img.MouseLeftButtonUp += (_, _) => WithoutTopmost(() => _owner.OpenEvidenceLarge(ev.Id));

        var menuBtn = new Button
        {
            Content = "⋮", FontWeight = FontWeights.Bold, Width = 18, Height = 18, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 1, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x28, 0x30)), Foreground = Brushes.White,
            BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed, ContextMenu = BuildThumbMenu(ev)
        };
        menuBtn.Click += (_, _) => { if (menuBtn.ContextMenu is { } m) { m.PlacementTarget = menuBtn; m.IsOpen = true; } };

        var grid = new Grid { Width = 72, Height = 54 };
        grid.Children.Add(img);
        grid.Children.Add(menuBtn);

        var border = new Border
        {
            Margin = new Thickness(0, 0, 6, 6), BorderBrush = ThemeManager.Get("Theme.Border"), BorderThickness = new Thickness(1),
            Background = ThemeManager.Get("Theme.PreviewBg"), Child = grid, ToolTip = $"#{ev.Id} · clic = ver grande · ⋮ = acciones"
        };
        border.MouseEnter += (_, _) => menuBtn.Visibility = Visibility.Visible;
        border.MouseLeave += (_, _) => menuBtn.Visibility = Visibility.Collapsed;
        return border;
    }

    private ContextMenu BuildThumbMenu(Evidence ev)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Ver grande", () => WithoutTopmost(() => _owner.OpenEvidenceLarge(ev.Id))));
        menu.Items.Add(Item("Copiar imagen", () => _owner.CopyEvidenceImage(ev.Id)));
        menu.Items.Add(Item("Anotar", () => WithoutTopmost(() => _owner.AnnotateEvidence(ev.Id))));
        menu.Items.Add(new Separator());
        var del = Item("Eliminar", () => _owner.DeleteEvidence(ev.Id));
        del.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x2B));
        menu.Items.Add(del);
        return menu;

        static MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => action();
            return mi;
        }
    }

    private void OnEvidenceChanged()
    {
        BuildCpmItems();
        SelectCpm(_cpmId, activate: false);
    }

    private static BitmapImage? LoadThumb(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 96;
            img.StreamSource = stream;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }
}
