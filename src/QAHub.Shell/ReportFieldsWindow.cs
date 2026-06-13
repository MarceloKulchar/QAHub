using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using QAHub.Core.Entities;

namespace QAHub.Shell;

/// <summary>
/// Editor de campos configurables del reporte (p. ej. "QA", "Legajo",
/// "Ambiente"). Son pares nombre/valor que se imprimen en la carátula del
/// Word/PDF y quedan trazados en el manifest. La grilla permite editar ambas
/// columnas, agregar filas y quitar la seleccionada.
/// </summary>
public sealed class ReportFieldsWindow : Window
{
    private readonly ObservableCollection<FieldRow> _rows = new();
    private readonly DataGrid _grid;

    /// <summary>Campos resultantes (sin filas con nombre vacío), en orden.</summary>
    public IReadOnlyList<SessionField> Fields { get; private set; } = Array.Empty<SessionField>();

    public ReportFieldsWindow(IReadOnlyList<SessionField> current)
    {
        Title = "QA Hub — Campos del reporte";
        Width = 460;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = ThemeManager.Get("Theme.Window");
        Foreground = ThemeManager.Get("Theme.Text");

        foreach (var field in current)
            _rows.Add(new FieldRow { Name = field.Name, Value = field.Value });

        var root = new DockPanel { Margin = new Thickness(14), LastChildFill = true };

        var help = new TextBlock
        {
            Text = "Campos que se imprimen en la carátula del reporte. Ejemplos: QA, Legajo, Ambiente.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.DimGray,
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
        var ok = new Button { Content = "Guardar", IsDefault = true, Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            // Forzar el commit de la celda en edición: si el usuario tipeó y
            // apretó Guardar sin salir de la celda, el valor todavía no llegó
            // al objeto enlazado.
            _grid!.CommitEdit(DataGridEditingUnit.Cell, true);
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            // Filas a medio completar: valor sin nombre no tiene sentido (no hay
            // etiqueta para la carátula).
            if (_rows.Any(r => string.IsNullOrWhiteSpace(r.Name) && !string.IsNullOrWhiteSpace(r.Value)))
            {
                MessageBox.Show(this,
                    "Hay un campo con valor pero sin nombre. Completá el nombre (p. ej. \"QA\", \"Legajo\") o quitá esa fila.",
                    "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Las filas totalmente vacías se descartan en silencio.
            Fields = _rows
                .Where(r => !string.IsNullOrWhiteSpace(r.Name))
                .Select(r => new SessionField(r.Name.Trim(), (r.Value ?? string.Empty).Trim()))
                .ToList();
            DialogResult = true;
        };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(16, 5, 16, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var add = new Button { Content = "+ Agregar", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        add.Click += (_, _) =>
        {
            var row = new FieldRow { Name = string.Empty, Value = string.Empty };
            _rows.Add(row);
            _grid!.SelectedItem = row;
        };
        var remove = new Button { Content = "Quitar", Padding = new Thickness(12, 4, 12, 4) };
        remove.Click += (_, _) =>
        {
            if (_grid!.SelectedItem is FieldRow row)
                _rows.Remove(row);
        };
        toolbar.Children.Add(add);
        toolbar.Children.Add(remove);
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        _grid = new DataGrid
        {
            ItemsSource = _rows,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal
        };
        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "Campo",
            Binding = new System.Windows.Data.Binding(nameof(FieldRow.Name)) { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
            Width = new DataGridLength(160)
        });
        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "Valor",
            Binding = new System.Windows.Data.Binding(nameof(FieldRow.Value)) { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        root.Children.Add(_grid);

        Content = root;
    }

    private sealed class FieldRow
    {
        public string Name { get; set; } = string.Empty;
        public string? Value { get; set; } = string.Empty;
    }
}
