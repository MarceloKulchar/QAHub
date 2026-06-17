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
    private readonly string _almToolsDir;

    // Importación de ALM: conserva la metadata (referencia por caso) mientras el
    // texto no se edite. Si el usuario cambia el texto, se vuelve al parseo simple.
    private IReadOnlyList<BulkCase>? _almImport;
    private string _almImportText = string.Empty;

    /// <summary>Casos interpretados (vacío si se canceló).</summary>
    public IReadOnlyList<BulkCase> Cases { get; private set; } = Array.Empty<BulkCase>();

    public BulkCasesWindow(string almToolsDir = "")
    {
        _almToolsDir = almToolsDir;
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

        // Importadores (Excel de diseño o directo de ALM por Test ID): llenan el cuadro.
        var importRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var importExcel = new Button
        {
            Content = "📄  Importar de Excel (ALM)…",
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        importExcel.Click += (_, _) => ImportFromExcel(ok);
        var importAlm = new Button
        {
            Content = "🔌  Importar de ALM (Test ID)…",
            Padding = new Thickness(12, 5, 12, 5),
            ToolTip = "Lee los casos directo de ALM por Test ID (usa las utilidades fetch_test)"
        };
        importAlm.Click += (_, _) => ImportFromAlm(ok);
        importRow.Children.Add(importExcel);
        importRow.Children.Add(importAlm);
        DockPanel.SetDock(importRow, Dock.Top);
        root.Children.Add(importRow);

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
            ApplyImported(cases, ok);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"No se pudo leer el Excel:\n{ex.Message}", "QA Hub",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Lee casos de ALM directo por Test ID (corre fetch_test) y los vuelca al cuadro.</summary>
    private void ImportFromAlm(Button ok)
    {
        var prompt = new PromptWindow("QA Hub — Importar de ALM",
            "Test IDs de ALM (separados por coma, espacio o salto de línea):") { Owner = this };
        if (prompt.ShowDialog() != true) return;

        var ids = prompt.Value
            .Split(new[] { ',', ' ', '\n', '\r', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct()
            .ToList();
        if (ids.Count == 0) return;

        var client = new AlmClient(_almToolsDir);
        var cases = new List<ImportedCase>();
        var errors = new List<string>();
        foreach (var id in ids)
        {
            try { cases.Add(client.ImportTest(id)); }
            catch (Exception ex) { errors.Add($"#{id}: {ex.Message}"); }
        }

        if (cases.Count > 0) ApplyImported(cases, ok);

        if (errors.Count > 0)
            MessageBox.Show(this, "Algunos Test IDs no se pudieron leer:\n\n" + string.Join("\n", errors),
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (cases.Count == 0)
            MessageBox.Show(this, "No se importó ningún caso.", "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Vuelca una lista de casos importados al cuadro (nombres) conservando referencia + esperado por paso.</summary>
    private void ApplyImported(IReadOnlyList<ImportedCase> cases, Button ok)
    {
        var sb = new StringBuilder();
        foreach (var c in cases)
        {
            sb.AppendLine(c.Name);
            foreach (var step in c.Steps) sb.Append('\t').AppendLine(step.Name);
        }
        string text = sb.ToString().TrimEnd();

        _almImport = cases.Select(c => new BulkCase(
            c.Name,
            c.Steps.Select(s => s.Name).ToList(),
            c.Reference,
            c.Steps.Select(s => s.Expected).ToList())).ToList();
        _almImportText = text;
        _input.Text = text; // dispara TextChanged: como text == _almImportText, no se descarta
        UpdatePreview(ok);
    }
}
