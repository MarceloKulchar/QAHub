using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QAHub.Shell;

// Parte del navegador de casos: mostrar/ocultar el panel, clic derecho y el
// renombrado inline de casos/pasos. Separado de SessionWindow.xaml.cs para
// achicar ese archivo (era un "god-class"); comparten estado por ser partial.
public partial class SessionWindow
{
    // ---- Mostrar / ocultar el navegador ----

    private bool _navCollapsed;
    private GridLength _navWidth = new(232);

    private void NavToggle_Click(object sender, RoutedEventArgs e)
    {
        _navCollapsed = !_navCollapsed;
        if (_navCollapsed)
        {
            _navWidth = NavColumn.Width;       // recordamos el ancho para restaurarlo
            NavColumn.MinWidth = 0;
            NavColumn.Width = new GridLength(0);
            NavPanel.Visibility = Visibility.Collapsed;
            NavSplitter.Visibility = Visibility.Collapsed;
        }
        else
        {
            NavColumn.MinWidth = 170;
            NavColumn.Width = _navWidth.Value > 0 ? _navWidth : new GridLength(232);
            NavPanel.Visibility = Visibility.Visible;
            NavSplitter.Visibility = Visibility.Visible;
        }
    }

    // ---- Clic derecho en el navegador (seleccionar + menú) ----

    /// <summary>El clic derecho primero selecciona el nodo bajo el cursor, para que el menú actúe sobre él.</summary>
    private void CaseTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) is { } item)
            item.IsSelected = true;
    }

    private void NavRename_Click(object sender, RoutedEventArgs e)
    {
        if (CaseTree.SelectedItem is NavNode { CanRename: true } node)
            node.IsEditing = true; // reutiliza la edición inline (commit en NodeEdit_Commit)
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }

    // ---- Buscar casos + expandir/colapsar todos ----

    private void CaseSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _caseSearch = CaseSearchBox.Text.Trim();
        LoadNavigator();
    }

    private void NavExpandAll_Click(object sender, RoutedEventArgs e) => SetAllExpanded(true);
    private void NavCollapseAll_Click(object sender, RoutedEventArgs e) => SetAllExpanded(false);

    private void SetAllExpanded(bool expanded)
    {
        foreach (var node in _caseNodes) node.IsExpanded = expanded;
    }

    // ---- Ejecución por paso (resultado / esperado / real) desde el navegador ----

    private void NavStepResult_Click(object sender, RoutedEventArgs e)
    {
        if (CaseTree.SelectedItem is StepNode { StepId: long sid } && sender is MenuItem { Tag: string tag })
        {
            _store.SetStepResult(sid, tag);
            Log.Info($"Set step #{sid} result = {tag}.");
            LoadCpms();
            RefreshGrid();
        }
    }

    private void NavStepActual_Click(object sender, RoutedEventArgs e)
    {
        if (CaseTree.SelectedItem is not StepNode { StepId: long sid }) return;
        var step = _steps.FirstOrDefault(s => s.Id == sid);
        var prompt = new PromptWindow("QA Hub — Resultado real del paso",
            "¿Qué pasó al ejecutar el paso? (sale en el reporte)", step?.Actual ?? string.Empty) { Owner = this };
        if (prompt.ShowDialog() != true) return;
        _store.SetStepActual(sid, prompt.Value);
        LoadCpms();
        RefreshGrid();
    }

    private void NavStepExpected_Click(object sender, RoutedEventArgs e)
    {
        if (CaseTree.SelectedItem is not StepNode { StepId: long sid }) return;
        var step = _steps.FirstOrDefault(s => s.Id == sid);
        var prompt = new PromptWindow("QA Hub — Resultado esperado del paso",
            "Resultado esperado (suele venir de ALM):", step?.Expected ?? string.Empty) { Owner = this };
        if (prompt.ShowDialog() != true) return;
        _store.SetStepExpected(sid, prompt.Value);
        LoadCpms();
        RefreshGrid();
    }

    // ---- Renombrar inline en el navegador (doble clic en el nombre) ----

    private void CaseTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CaseTree.SelectedItem is NavNode { CanRename: true } node)
        {
            node.IsEditing = true; // muestra el TextBox; el foco lo toma NodeEdit_VisibleChanged
            e.Handled = true;
        }
    }

    private void NodeEdit_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is TextBox tb)
        {
            tb.Focus();
            tb.SelectAll();
        }
    }

    private void NodeEdit_Key(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not NavNode node) return;
        if (e.Key == Key.Enter) { node.IsEditing = false; e.Handled = true; } // dispara LostFocus -> commit
        else if (e.Key == Key.Escape) { node.IsEditing = false; LoadCpms(); RefreshGrid(); e.Handled = true; } // revierte
    }

    private void NodeEdit_Commit(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not NavNode n) return;
        n.IsEditing = false;

        string newName = tb.Text.Trim();
        if (newName.Length == 0) { LoadCpms(); RefreshGrid(); return; }

        switch (n)
        {
            case CaseNode { CpmId: long cid } when cid > 0:
                _store.RenameCpm(cid, newName);
                Log.Info($"Renamed CPM #{cid} inline to '{newName}'.");
                break;
            case CaseNode { IsGeneral: true }:
                // El caso "general" no existe como CPM todavía: nombrarlo lo crea
                // y arrastra ahí las evidencias generales.
                ConvertGeneralToCpm(newName);
                break;
            case StepNode { StepId: long sid }:
                _store.RenameStep(sid, newName);
                Log.Info($"Renamed step #{sid} inline to '{newName}'.");
                break;
        }
        LoadCpms();
        RefreshGrid();
    }
}
