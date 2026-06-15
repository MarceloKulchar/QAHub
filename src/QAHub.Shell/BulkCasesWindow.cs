using System.Text;
using System.Windows;
using System.Windows.Controls;
using QAHub.Engine;

namespace QAHub.Shell;

/// <summary>
/// Crea varios casos (CPM) y sus pasos pegando una lista. Una línea sin sangría
/// es un caso; una línea con sangría o viñeta es un paso del caso anterior. Útil
/// para arrancar una sesión desde un plan de pruebas sin crear todo a mano.
/// </summary>
public sealed class BulkCasesWindow : Window
{
    private readonly TextBox _input;
    private readonly TextBlock _preview;

    // Importación de ALM: conserva la metadata (referencia por caso) mientras el
    // texto no se edite. Si el usuario cambia el texto, se vuelve al parseo simple.
    private IReadOnlyList<BulkCase>? _almImport;
    private string _almImportText = string.Empty;

    /// <summary>Casos interpretados (vacío si se canceló).</summary>
    public IReadOnlyList<BulkCase> Cases { get; private set; } = Array.Empty<BulkCase>();

    public BulkCasesWindow()
    {
        Title = "QA Hub — Crear casos en lote";
        Width = 520;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = ThemeManager.Get("Theme.Window");
        Foreground = ThemeManager.Get("Theme.Text");

        // El TextBox y el preview se crean primero (los usan los lambdas de abajo).
        _input = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            Padding = new Thickness(6),
            Text = "Login con usuario válido\n\tIngresar credenciales\n\tVer dashboard\nLogin bloqueado\n\tUsuario inexistente"
        };
        _preview = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeManager.Get("Theme.TextMuted")
        };

        var root = new DockPanel { Margin = new Thickness(14), LastChildFill = true };

        var help = new TextBlock
        {
            Text = "Pegá una lista: cada línea sin sangría es un caso; con sangría o viñeta (-, *) es un paso.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeManager.Get("Theme.TextMuted"),
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(help, Dock.Top);
        root.Children.Add(help);

        // Pie con preview + botones.
        var bottom = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(_preview, Dock.Left);
        bottom.Children.Add(_preview);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        var ok = new Button
        {
            Content = "Crear",
            IsDefault = true,
            Padding = new Thickness(16, 5, 16, 5),
            Margin = new Thickness(0, 0, 8, 0),
            IsEnabled = false
        };
        ok.Click += (_, _) =>
        {
            // Si la importación de ALM sigue intacta, usamos esos casos (con referencia);
            // si el usuario editó el texto, parseamos lo escrito.
            Cases = _almImport ?? BulkCaseParser.Parse(_input.Text);
            if (Cases.Count > 0) DialogResult = true;
        };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(16, 5, 16, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);
        root.Children.Add(bottom);

        // Importar desde un export de ALM (Excel): llena el cuadro con los casos/pasos.
        var importBtn = new Button
        {
            Content = "📄  Importar de Excel (ALM)…",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 0, 8)
        };
        importBtn.Click += (_, _) => ImportFromExcel(ok);
        DockPanel.SetDock(importBtn, Dock.Top);
        root.Children.Add(importBtn);

        _input.TextChanged += (_, _) =>
        {
            if (_input.Text != _almImportText) _almImport = null; // editado a mano: se pierde la metadata
            UpdatePreview(ok);
        };
        root.Children.Add(_input);

        Content = root;
        Loaded += (_, _) => { _input.Focus(); _input.SelectAll(); UpdatePreview(ok); };
    }

    private void UpdatePreview(Button ok)
    {
        var cases = BulkCaseParser.Parse(_input.Text);
        int steps = cases.Sum(c => c.Steps.Count);
        _preview.Text = $"Se crearán {cases.Count} caso(s) y {steps} paso(s).";
        ok.IsEnabled = cases.Count > 0;
    }

    /// <summary>Abre un .xlsx de ALM, lo interpreta y vuelca los casos/pasos al cuadro (editable antes de crear).</summary>
    private void ImportFromExcel(Button ok)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar casos de ALM (Excel)",
            Filter = "Excel de ALM (*.xlsx)|*.xlsx|Todos los archivos (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var cases = AlmCaseImporter.Parse(dlg.FileName);
            if (cases.Count == 0)
            {
                MessageBox.Show(this, "No se encontraron casos en el Excel.", "QA Hub",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sb = new StringBuilder();
            foreach (var c in cases)
            {
                sb.AppendLine(c.Name);
                foreach (var step in c.Steps) sb.Append('\t').AppendLine(step);
            }
            string text = sb.ToString().TrimEnd();

            // Conservamos los casos CON su referencia de ALM; el cuadro es solo para revisar.
            _almImport = cases.Select(c => new BulkCase(c.Name, c.Steps, c.Reference)).ToList();
            _almImportText = text;
            _input.Text = text; // dispara TextChanged: como text == _almImportText, no se descarta
            UpdatePreview(ok);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"No se pudo leer el Excel:\n{ex.Message}", "QA Hub",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
