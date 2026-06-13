using System.Windows;
using System.Windows.Controls;
using QAHub.Core.Entities;

namespace QAHub.Shell;

/// <summary>
/// Permite elegir qué CPMs (y las evidencias "sin CPM") entran en el reporte
/// exportado. Por defecto van todos marcados.
/// </summary>
public sealed class ExportScopeWindow : Window
{
    private readonly List<(long Id, CheckBox Check)> _cpmChecks = new();
    private readonly CheckBox? _generalCheck;

    /// <summary>Ids de CPM seleccionados para exportar.</summary>
    public HashSet<long> SelectedCpmIds { get; private set; } = new();

    /// <summary>Si se incluyen las evidencias sin CPM (generales).</summary>
    public bool IncludeGeneral { get; private set; }

    public ExportScopeWindow(IReadOnlyList<Cpm> cpms, bool hasGeneral)
    {
        Title = "QA Hub — Qué exportar";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = ThemeManager.Get("Theme.Window");
        Foreground = ThemeManager.Get("Theme.Text");

        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };

        var help = new TextBlock
        {
            Text = "Elegí qué casos (CPM) incluir en el reporte. Las evidencias excluidas/eliminadas nunca salen.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeManager.Get("Theme.TextMuted"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var ok = new Button { Content = "Exportar", IsDefault = true, Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            SelectedCpmIds = _cpmChecks.Where(c => c.Check.IsChecked == true).Select(c => c.Id).ToHashSet();
            IncludeGeneral = _generalCheck?.IsChecked == true;
            if (SelectedCpmIds.Count == 0 && !IncludeGeneral)
            {
                MessageBox.Show(this, "Elegí al menos un CPM (o las evidencias generales).",
                    "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(16, 5, 16, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var all = new Button { Content = "Todos", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
        all.Click += (_, _) => SetAll(true);
        var none = new Button { Content = "Ninguno", Padding = new Thickness(10, 3, 10, 3) };
        none.Click += (_, _) => SetAll(false);
        toolbar.Children.Add(all);
        toolbar.Children.Add(none);
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        var list = new StackPanel();
        foreach (var cpm in cpms)
        {
            var check = new CheckBox { Content = cpm.Name, IsChecked = true, Margin = new Thickness(0, 3, 0, 3) };
            _cpmChecks.Add((cpm.Id, check));
            list.Children.Add(check);
        }
        if (hasGeneral)
        {
            _generalCheck = new CheckBox { Content = "Evidencias generales (sin CPM)", IsChecked = true, Margin = new Thickness(0, 3, 0, 3) };
            list.Children.Add(_generalCheck);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        Content = root;
    }

    private void SetAll(bool value)
    {
        foreach (var (_, check) in _cpmChecks) check.IsChecked = value;
        if (_generalCheck is not null) _generalCheck.IsChecked = value;
    }
}
