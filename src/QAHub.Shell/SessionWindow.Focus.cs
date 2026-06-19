using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QAHub.Core.Entities;

namespace QAHub.Shell;

// Vista enfocada de un solo caso ("entrar al caso"): la zona central muestra solo
// ese caso, con un encabezado propio y acciones (+captura, +paso, resultado, HU,
// exportar). Así queda claro a qué CPM va cada captura. Sin foco = overview (todos).
public partial class SessionWindow
{
    /// <summary>El caso enfocado como CPM real, o null si es el caso "general" / overview.</summary>
    private Cpm? FocusedCpm => _navCpmFilter is long id ? _cpms.FirstOrDefault(c => c.Id == id) : null;

    /// <summary>Agrupación de la galería: en overview por CPM → paso; enfocada solo por paso.</summary>
    private void SetFocusGrouping(bool focused)
    {
        _view.GroupDescriptions.Clear();
        if (!focused)
            _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EvidenceRow.CpmHeader)));
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EvidenceRow.StepHeader)));
    }

    /// <summary>Fundido rápido de la galería al entrar/salir de foco o cambiar de caso (menos brusco).</summary>
    private void FadeGallery()
    {
        if (EvidenceList is null) return;
        EvidenceList.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.35, 1.0, new Duration(TimeSpan.FromMilliseconds(140))));
    }

    /// <summary>Entra a un caso (y opcionalmente un paso): filtra, activa y muestra el encabezado.</summary>
    private void EnterFocus(long? cpmId, long? stepId)
    {
        _focused = true;
        _navCpmFilter = cpmId;
        _navStepFilter = stepId;
        _store.SetActiveCpm(_session.Id, cpmId);
        _store.SetActiveStep(_session.Id, stepId);
        _session.ActiveCpmId = cpmId;
        _session.ActiveStepId = stepId;

        SetFocusGrouping(true);
        UpdateFocusHeader();
        UpdateScopeBreadcrumb();
        _view.Refresh();
        UpdatePreview(SelectedRow);
        FadeGallery();
    }

    /// <summary>Vuelve al overview (todos los casos); las capturas pasan a ser "general".</summary>
    private void ExitFocus()
    {
        _focused = false;
        _navCpmFilter = null;
        _navStepFilter = null;
        _store.SetActiveCpm(_session.Id, null);
        _session.ActiveCpmId = null;
        _session.ActiveStepId = null;

        // Deseleccionar el nodo del árbol: si no, volver a clickear el MISMO caso
        // no re-dispararía SelectedItemChanged y no se podría re-entrar.
        if (SelectedContainer(CaseTree) is { } tvi) tvi.IsSelected = false;

        SetFocusGrouping(false);
        UpdateFocusHeader();
        UpdateScopeBreadcrumb();
        _view.Refresh();
        UpdatePreview(SelectedRow);
        FadeGallery();
    }

    /// <summary>Busca recursivamente el TreeViewItem seleccionado (caso o paso).</summary>
    private static TreeViewItem? SelectedContainer(ItemsControl parent)
    {
        foreach (var item in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem tvi) continue;
            if (tvi.IsSelected) return tvi;
            if (SelectedContainer(tvi) is { } child) return child;
        }
        return null;
    }

    /// <summary>Refresca el encabezado del caso enfocado (nombre + resultado).</summary>
    private void UpdateFocusHeader()
    {
        if (FocusHeader is null) return;
        FocusHeader.Visibility = _focused ? Visibility.Visible : Visibility.Collapsed;
        // En foco, la captura vive en el header del caso → ocultamos la barra genérica duplicada.
        if (CaptureBar is not null) CaptureBar.Visibility = _focused ? Visibility.Collapsed : Visibility.Visible;
        if (!_focused) return;

        var cpm = FocusedCpm;
        FocusCaseName.Text = cpm?.Name ?? "Sin CPM (generales)";

        string result = cpm is null ? string.Empty : ResultLabel(cpm.Result);
        FocusResultText.Text = result;
        FocusResultBadge.Background = ResultBrush(result);
        FocusResultBadge.Visibility = result.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Brush ResultBrush(string result) => result switch
    {
        "Pass" => new SolidColorBrush(Color.FromRgb(0x1B, 0x7F, 0x3B)),
        "Fail" => new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x2B)),
        "Blocked" => new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)),
        "Skipped" => new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
        _ => new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAF)) // Sin evaluar
    };

    // ---- Acciones del encabezado del caso enfocado ----

    private void FocusMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void FocusAddStep_Click(object sender, RoutedEventArgs e) => AddStepToCpm(_navCpmFilter);

    /// <summary>Crea un paso en el caso indicado (o avisa si es el caso general).</summary>
    private void AddStepToCpm(long? cpmId)
    {
        if (cpmId is not long id)
        {
            MessageBox.Show(this, "El caso \"general\" no tiene pasos. Convertilo en un caso real primero (Renombrar).",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var prompt = new PromptWindow("QA Hub — Nuevo paso", "Nombre del paso:") { Owner = this };
        if (prompt.ShowDialog() != true) return;

        var step = _store.CreateStep(id, prompt.Value);
        LoadCpms();
        RefreshGrid();
        EnterFocus(id, step.Id); // queda enfocado en el paso recién creado
        Log.Info($"Created step #{step.Id} in CPM #{id} from focused view.");
    }

    private void FocusAddCapture_Click(object sender, RoutedEventArgs e)
    {
        _store.SetActiveCpm(_session.Id, _navCpmFilter);
        _store.SetActiveStep(_session.Id, _navStepFilter);
        _session.ActiveCpmId = _navCpmFilter;
        _session.ActiveStepId = _navStepFilter;
        CaptureRegionButton_Click(sender, e); // captura región en el caso ya activo
    }

    private void FocusSetResult_Click(object sender, RoutedEventArgs e)
    {
        if (FocusedCpm is not { } cpm || (sender as MenuItem)?.Tag is not string result) return;
        _store.SetCpmResult(cpm.Id, result);
        Log.Info($"Set CPM #{cpm.Id} result = {result} (focused).");
        LoadCpms();
        RefreshGrid();
        UpdateFocusHeader();
    }

    private void FocusSetStoryRef_Click(object sender, RoutedEventArgs e)
    {
        if (FocusedCpm is not { } cpm) return;
        var prompt = new PromptWindow("QA Hub — HU / Referencia del caso",
            "Historia de usuario o requerimiento vinculado a este CPM:", cpm.StoryRef) { Owner = this };
        if (prompt.ShowDialog() != true) return;

        _store.SetCpmStoryRef(cpm.Id, prompt.Value);
        Log.Info($"Set CPM #{cpm.Id} story ref = '{prompt.Value}' (focused).");
        LoadCpms();
        RefreshGrid();
    }

    private void FocusRename_Click(object sender, RoutedEventArgs e)
    {
        if (FocusedCpm is { } cpm)
        {
            var prompt = new PromptWindow("QA Hub — Renombrar caso", "Nuevo nombre del caso:", cpm.Name) { Owner = this };
            if (prompt.ShowDialog() != true) return;
            _store.RenameCpm(cpm.Id, prompt.Value);
            Log.Info($"Renamed CPM #{cpm.Id} to '{prompt.Value}' (focused).");
            LoadCpms();
            RefreshGrid();
            UpdateFocusHeader();
            return;
        }

        // Caso general: nombrarlo lo convierte en un CPM real y se entra a él.
        var ask = new PromptWindow("QA Hub — Convertir en CPM",
            "Nombre del nuevo CPM (se moverán ahí las evidencias generales):") { Owner = this };
        if (ask.ShowDialog() != true) return;

        var newCpm = ConvertGeneralToCpm(ask.Value);
        LoadCpms();
        RefreshGrid();
        EnterFocus(newCpm.Id, null);
    }
}
