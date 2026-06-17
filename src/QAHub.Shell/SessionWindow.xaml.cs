using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QAHub.Core;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;

namespace QAHub.Shell;

public partial class SessionWindow : Window
{
    private readonly IEvidenceStore _store;
    private readonly IExporter _wordExporter;
    private readonly IExporter _pdfExporter;
    private readonly EvidencePipeline _pipeline;
    private readonly ICaptureService _capture;
    private readonly AppConfig _config;
    private readonly Action? _showSettings;

    private TestSession _session = null!;
    private readonly ObservableCollection<EvidenceRow> _rows = new();
    private IReadOnlyList<Cpm> _cpms = Array.Empty<Cpm>();
    private IReadOnlyList<Step> _steps = Array.Empty<Step>();
    private bool _capturing;     // evita reentradas de los botones de captura
    private bool _showDeleted;   // mostrar evidencias eliminadas lógicamente
    private EvidenceRow? _dragRow; // fila tomada para reordenar por arrastre
    private ListCollectionView _view = null!;     // vista agrupada/filtrada (galería)
    private string _search = string.Empty;        // texto del filtro
    private readonly ObservableCollection<CaseNode> _caseNodes = new(); // árbol del navegador
    private bool _focused;                          // true = vista enfocada en un solo caso
    private string _caseSearch = string.Empty;      // filtro del buscador de casos (navegador)
    private long? _navCpmFilter;                   // caso enfocado (null = caso "general")
    private long? _navStepFilter;                  // paso enfocado dentro del caso (opcional)
    private bool _navSelecting;                    // evita reentradas al seleccionar en el árbol

    public SessionWindow(
        IEvidenceStore store,
        IExporter wordExporter,
        IExporter pdfExporter,
        EvidencePipeline pipeline,
        ICaptureService capture,
        AppConfig config,
        Action? showSettings = null)
    {
        InitializeComponent();
        _store = store;
        _wordExporter = wordExporter;
        _pdfExporter = pdfExporter;
        _pipeline = pipeline;
        _capture = capture;
        _config = config;
        _showSettings = showSettings;

        UpdateHotkeysLabel(config);

        // Vista agrupada por CPM (cada grupo = una tarjeta). Sin SortDescriptions:
        // se preserva el orden de _rows dentro de cada grupo (lo controla sort_order
        // al cargar y el reordenamiento por arrastre).
        _view = new ListCollectionView(_rows);
        SetFocusGrouping(false); // overview: agrupa por CPM → paso
        // Los tiles fantasma (placeholders) ignoran la búsqueda pero respetan el filtro del navegador.
        _view.Filter = o => o is not EvidenceRow r || (MatchesNav(r) && (r.IsPlaceholder || MatchesSearch(r)));
        EvidenceList.ItemsSource = _view;

        CaseTree.ItemsSource = _caseNodes;

        LoadSession();

        SessionNameBox.LostFocus += (_, _) => SaveSessionHeader();
    }

    public void UpdateHotkeysLabel(AppConfig config)
    {
        // Los atajos se muestran alineados a la derecha dentro del menú de captura
        // (memoria muscular natural), en vez de texto suelto en la barra.
        MenuCaptureRegion.InputGestureText = config.HotkeyRegion;
        MenuCaptureFull.InputGestureText = config.HotkeyFullScreen;
    }

    private void SaveSessionHeader()
    {
        string name = string.IsNullOrWhiteSpace(SessionNameBox.Text) ? _session.Name : SessionNameBox.Text.Trim();
        if (name == _session.Name) return;

        _store.UpdateSession(_session.Id, name, _session.StoryRef);
        _session.Name = name;
        Title = $"QA Hub — {_session.Name} ({_rows.Count} evidencias)";
    }

    private void LoadSession()
    {
        _session = _pipeline.EnsureActiveSession();
        SessionNameBox.Text = _session.Name;
        LoadCpms();
        RefreshGrid();
        UpdateReportFieldsButton();
    }

    /// <summary>Recarga los CPM y pasos de la sesión (el activo se ve en el navegador y la barra).</summary>
    private void LoadCpms()
    {
        _cpms = _store.GetCpms(_session.Id);
        _steps = _store.GetStepsForSession(_session.Id);
        UpdateScopeBreadcrumb();
    }

    /// <summary>
    /// Reconstruye la "miga de pan" (breadcrumb) del alcance actual:
    /// Todos los casos › Caso › Paso. Los segmentos anteriores son clickeables para
    /// "subir" de nivel. El nivel mostrado es a la vez el destino de las capturas.
    /// </summary>
    private void UpdateScopeBreadcrumb()
    {
        if (ScopeBreadcrumb is null) return;
        ScopeBreadcrumb.Children.Clear();

        bool atRoot = !_focused;
        ScopeBreadcrumb.Children.Add(Crumb("Todos los casos", clickable: !atRoot,
            isCurrent: atRoot, () => NavShowAll_Click(this, new RoutedEventArgs())));

        if (_focused)
        {
            string caseName = _navCpmFilter is long cpmId
                ? _cpms.FirstOrDefault(c => c.Id == cpmId)?.Name ?? "Sin CPM"
                : "Sin CPM (generales)";
            ScopeBreadcrumb.Children.Add(Chevron());
            ScopeBreadcrumb.Children.Add(Crumb(caseName, clickable: _navStepFilter is not null,
                isCurrent: _navStepFilter is null, () => EnterFocus(_navCpmFilter, null)));
        }

        if (_navStepFilter is long stepId)
        {
            string stepName = _steps.FirstOrDefault(s => s.Id == stepId)?.Name ?? "—";
            ScopeBreadcrumb.Children.Add(Chevron());
            ScopeBreadcrumb.Children.Add(Crumb(stepName, clickable: false, isCurrent: true, null));
        }
    }

    /// <summary>Segmento del breadcrumb: link clickeable (subir) o nivel actual (negrita).</summary>
    private TextBlock Crumb(string text, bool clickable, bool isCurrent, Action? onClick)
    {
        var tb = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (clickable)
        {
            tb.Foreground = ThemeManager.Get("Theme.Accent");
            tb.Cursor = Cursors.Hand;
            tb.TextDecorations = TextDecorations.Underline;
            if (onClick is not null) tb.MouseLeftButtonUp += (_, _) => onClick();
        }
        else
        {
            tb.Foreground = ThemeManager.Get(isCurrent ? "Theme.Text" : "Theme.TextMuted");
        }
        return tb;
    }

    private TextBlock Chevron() => new()
    {
        Text = "  ›  ",
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 12,
        Foreground = ThemeManager.Get("Theme.TextMuted")
    };

    private void NewCpmButton_Click(object sender, RoutedEventArgs e)
    {
        var prompt = new PromptWindow("QA Hub — Nuevo CPM",
            "Nombre del CPM (caso de prueba). Las próximas capturas se asignarán a él:")
        { Owner = this };

        if (prompt.ShowDialog() != true) return;

        var cpm = _store.CreateCpm(_session.Id, prompt.Value);
        _session.ActiveCpmId = cpm.Id;
        _session.ActiveStepId = null;
        LoadCpms();
        RefreshGrid();
        Log.Info($"Created CPM #{cpm.Id} ({cpm.Name}) in session #{_session.Id}.");
    }

    /// <summary>Crea varios casos (y sus pasos) de un saque, pegando una lista.</summary>
    private void BulkCasesButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new BulkCasesWindow(_config.AlmToolsPath) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Cases.Count == 0) return;

        long? firstCpmId = null;
        int steps = 0;
        foreach (var c in dialog.Cases)
        {
            var cpm = _store.CreateCpm(_session.Id, c.Name);
            firstCpmId ??= cpm.Id;
            // Referencia (HU / metadata de ALM) si vino en la importación.
            if (!string.IsNullOrWhiteSpace(c.Reference))
                _store.SetCpmStoryRef(cpm.Id, c.Reference);
            for (int i = 0; i < c.Steps.Count; i++)
            {
                var st = _store.CreateStep(cpm.Id, c.Steps[i]);
                // Resultado esperado (de ALM), si vino.
                if (c.StepExpected is { } exp && i < exp.Count && exp[i].Length > 0)
                    _store.SetStepExpected(st.Id, exp[i]);
                steps++;
            }
        }

        // Dejamos activo el primer caso creado, listo para capturar.
        _session.ActiveCpmId = firstCpmId;
        _session.ActiveStepId = null;
        LoadCpms();
        RefreshGrid();
        Log.Info($"Bulk-created {dialog.Cases.Count} CPM(s) and {steps} step(s) in session #{_session.Id}.");
    }

    // ---------------- Acciones desde la tarjeta de un CPM (botón ⋮) ----------------

    /// <summary>Abre el menú "⋮" de la tarjeta.</summary>
    private void CardMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>Nombre del grupo (tarjeta) cuyo botón o menú disparó la acción.</summary>
    private static string? HeaderGroupName(object sender) =>
        sender is FrameworkElement { DataContext: CollectionViewGroup g } ? g.Name as string : null;

    /// <summary>CPM de la tarjeta cuyo menú disparó la acción (o null si es la sección general).</summary>
    private Cpm? CpmFromHeaderMenu(object sender)
    {
        if (HeaderGroupName(sender) is string name && name.StartsWith("CPM: ", StringComparison.Ordinal))
            return _cpms.FirstOrDefault(c => c.Name == name["CPM: ".Length..]);
        return null;
    }

    private void AddStepFromHeader_Click(object sender, RoutedEventArgs e)
    {
        if (CpmFromHeaderMenu(sender) is not { } cpm)
        {
            MessageBox.Show(this, "Los pasos viven dentro de un CPM. Primero convertí esta sección en un CPM (Renombrar…).",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var prompt = new PromptWindow("QA Hub — Nuevo paso",
            $"Nombre del paso para el CPM \"{cpm.Name}\":") { Owner = this };
        if (prompt.ShowDialog() != true) return;

        var step = _store.CreateStep(cpm.Id, prompt.Value);
        // Crear el paso activa su CPM y lo deja como paso activo.
        _store.SetActiveCpm(_session.Id, cpm.Id);
        _store.SetActiveStep(_session.Id, step.Id);
        _session.ActiveCpmId = cpm.Id;
        _session.ActiveStepId = step.Id;
        LoadCpms();
        RefreshGrid();
        Log.Info($"Created step #{step.Id} in CPM #{cpm.Id} from card menu.");
    }

    /// <summary>Activa el CPM de la tarjeta y dispara una captura de región hacia él.</summary>
    private void AddCaptureFromHeader_Click(object sender, RoutedEventArgs e)
    {
        long? cpmId = CpmFromHeaderMenu(sender)?.Id;
        _store.SetActiveCpm(_session.Id, cpmId);
        _session.ActiveCpmId = cpmId;
        _session.ActiveStepId = null;
        LoadCpms();
        CaptureRegionButton_Click(sender, e); // captura región en el CPM ya activo
    }

    private void OpenFolderFromHeader_Click(object sender, RoutedEventArgs e) => OpenSessionFolder();

    private void ActivateCpmFromHeader_Click(object sender, RoutedEventArgs e)
    {
        // La sección general también se puede "activar" (capturar sin CPM).
        long? cpmId = CpmFromHeaderMenu(sender)?.Id;
        _store.SetActiveCpm(_session.Id, cpmId);
        _session.ActiveCpmId = cpmId;
        _session.ActiveStepId = null;
        LoadCpms();
        Log.Info($"Activated {(cpmId is null ? "general (no CPM)" : $"CPM #{cpmId}")} from card menu.");
    }

    private void RenameCpmFromHeader_Click(object sender, RoutedEventArgs e)
    {
        if (CpmFromHeaderMenu(sender) is { } cpm)
        {
            var prompt = new PromptWindow("QA Hub — Renombrar CPM", "Nuevo nombre del CPM:", cpm.Name) { Owner = this };
            if (prompt.ShowDialog() != true) return;
            _store.RenameCpm(cpm.Id, prompt.Value);
            Log.Info($"Renamed CPM #{cpm.Id} to '{prompt.Value}'.");
            LoadCpms();
            RefreshGrid();
            return;
        }

        // Sección general: renombrarla = crear un CPM y mover ahí las evidencias generales.
        if (HeaderGroupName(sender) is not string name || !name.StartsWith("Sin CPM", StringComparison.Ordinal))
            return;

        var ask = new PromptWindow("QA Hub — Convertir en CPM",
            "Nombre del nuevo CPM (se moverán ahí las evidencias generales):") { Owner = this };
        if (ask.ShowDialog() != true) return;

        ConvertGeneralToCpm(ask.Value);
        LoadCpms();
        RefreshGrid();
    }

    /// <summary>
    /// Convierte la sección "Sin CPM" en un caso real: crea el CPM y mueve ahí todas
    /// las evidencias generales (sin CPM o con un CPM ya inexistente). La asignación de
    /// CPM es mutable y queda fuera del HMAC, así que no rompe la cadena.
    /// </summary>
    private Cpm ConvertGeneralToCpm(string name)
    {
        var newCpm = _store.CreateCpm(_session.Id, name);
        foreach (var ev in _store.GetEvidence(_session.Id, includeDeleted: true)
                                 .Where(ev => ev.CpmId is null || _cpms.All(c => c.Id != ev.CpmId)))
            _store.AssignEvidenceCpm(ev.Id, newCpm.Id);
        _session.ActiveCpmId = newCpm.Id;
        _session.ActiveStepId = null;
        Log.Info($"Converted general section into CPM #{newCpm.Id} ('{name}').");
        return newCpm;
    }

    /// <summary>Setea el resultado de prueba (Pass/Fail/Blocked/Skipped) del CPM de la tarjeta.</summary>
    private void SetResultFromHeader_Click(object sender, RoutedEventArgs e)
    {
        if (CpmFromHeaderMenu(sender) is not { } cpm) return;
        if ((sender as MenuItem)?.Tag is not string result) return;

        _store.SetCpmResult(cpm.Id, result);
        Log.Info($"Set CPM #{cpm.Id} result = {result}.");
        LoadCpms();
        RefreshGrid();
    }

    private void SetStoryRefFromHeader_Click(object sender, RoutedEventArgs e)
    {
        if (CpmFromHeaderMenu(sender) is not { } cpm) return;
        var prompt = new PromptWindow("QA Hub — HU / Referencia del caso",
            "Historia de usuario o requerimiento vinculado a este CPM:", cpm.StoryRef) { Owner = this };
        if (prompt.ShowDialog() != true) return;

        _store.SetCpmStoryRef(cpm.Id, prompt.Value);
        Log.Info($"Set CPM #{cpm.Id} story ref = '{prompt.Value}'.");
        LoadCpms();
        RefreshGrid();
    }

    private void RenameStepFromHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: CollectionViewGroup g } || g.Name is not string name
            || !name.StartsWith("Paso: ", StringComparison.Ordinal))
            return;

        string stepName = name["Paso: ".Length..];
        if (_steps.FirstOrDefault(s => s.Name == stepName) is not { } step) return;

        var prompt = new PromptWindow("QA Hub — Renombrar paso", "Nuevo nombre del paso:", step.Name) { Owner = this };
        if (prompt.ShowDialog() != true) return;

        _store.RenameStep(step.Id, prompt.Value);
        Log.Info($"Renamed step #{step.Id} to '{prompt.Value}'.");
        LoadCpms();
        RefreshGrid();
    }

    /// <summary>Etiqueta legible (ISTQB) del resultado guardado de un CPM.</summary>
    internal static string ResultLabel(string? result) => result switch
    {
        "pass" => "Pass",
        "fail" => "Fail",
        "blocked" => "Blocked",
        "skipped" => "Skipped",
        _ => "Sin evaluar"   // resultado de prueba sin asignar (distinto de la integridad "Pendiente")
    };

    public void RefreshGrid()
    {
        var cpmNames = _cpms.ToDictionary(c => c.Id, c => c.Name);
        var stepNames = _steps.ToDictionary(s => s.Id, s => s.Name);
        var cpmResults = _cpms.ToDictionary(c => c.Id, c => ResultLabel(c.Result));
        var all = _store.GetEvidence(_session.Id, includeDeleted: _showDeleted).ToList();

        _rows.Clear();

        // Construcción explícita por CPM → paso, manteniendo VISIBLES los pasos y
        // CPMs vacíos (con un tile fantasma). Así, mover la última evidencia de un
        // paso no hace "desaparecer" el paso.
        foreach (var cpm in _cpms)
        {
            string cpmHeader = $"CPM: {cpm.Name}";
            string result = ResultLabel(cpm.Result);
            var cpmEv = all.Where(e => e.CpmId == cpm.Id).ToList();
            var cpmSteps = _steps.Where(s => s.CpmId == cpm.Id).ToList();

            foreach (var step in cpmSteps)
            {
                string stepHeader = $"Paso: {step.Name}";
                var stepEv = cpmEv.Where(e => e.StepId == step.Id).ToList();
                if (stepEv.Count > 0)
                    foreach (var e in stepEv) _rows.Add(new EvidenceRow(e, cpmNames, stepNames, cpmResults));
                else
                    _rows.Add(EvidenceRow.Placeholder(cpm.Id, cpmHeader, step.Id, stepHeader, result));
            }

            // Evidencia del CPM sin paso (o con un paso ya inexistente).
            var noStep = cpmEv.Where(e => e.StepId is null || cpmSteps.All(s => s.Id != e.StepId)).ToList();
            foreach (var e in noStep) _rows.Add(new EvidenceRow(e, cpmNames, stepNames, cpmResults));

            // CPM totalmente vacío (sin pasos y sin evidencia): tile fantasma.
            if (cpmSteps.Count == 0 && cpmEv.Count == 0)
                _rows.Add(EvidenceRow.Placeholder(cpm.Id, cpmHeader, null, string.Empty, result));
        }

        // Evidencias generales (sin CPM o de un CPM inexistente).
        var general = all.Where(e => e.CpmId is null || _cpms.All(c => c.Id != e.CpmId)).ToList();
        foreach (var e in general) _rows.Add(new EvidenceRow(e, cpmNames, stepNames, cpmResults));

        int visibles = _rows.Count(r => !r.IsPlaceholder && !r.IsDeleted);
        Title = $"QA Hub — {_session.Name} ({visibles} evidencias)";
        LoadNavigator();

        string activeCpm = _session.ActiveCpmId is long acid
            ? _cpms.FirstOrDefault(c => c.Id == acid)?.Name ?? "—"
            : "Sin CPM";
        StatusActiveCpm.Text = $"·  CPM activo: {activeCpm}";
        StatusCounts.Text = $"·  {_cpms.Count} caso(s) · {visibles} evidencia(s)";
        UpdateSessionSummary();

        RefreshRecordChain();
        UpdatePreview(SelectedRow);
        EvidenceChanged?.Invoke(); // sincroniza el navegador de captura rápida (si está abierto)
    }

    /// <summary>
    /// Tablero de la sesión: desglosa los casos por resultado ISTQB (con color) y
    /// muestra el progreso = casos con resultado asignado sobre el total.
    /// </summary>
    private void UpdateSessionSummary()
    {
        if (StatusResults is null) return;

        int pass = 0, fail = 0, blocked = 0, skipped = 0, pending = 0;
        foreach (var cpm in _cpms)
            switch (ResultLabel(cpm.Result))
            {
                case "Pass": pass++; break;
                case "Fail": fail++; break;
                case "Blocked": blocked++; break;
                case "Skipped": skipped++; break;
                default: pending++; break;
            }

        StatusResults.Inlines.Clear();
        StatusResults.Inlines.Add(new Run("·  "){ Foreground = ThemeManager.Get("Theme.TextMuted") });
        AddResult("✓", pass, Color.FromRgb(0x43, 0xA0, 0x46));
        AddResult("✗", fail, Color.FromRgb(0xE5, 0x39, 0x35));
        AddResult("⛔", blocked, Color.FromRgb(0xFB, 0x8C, 0x00));
        AddResult("⏭", skipped, Color.FromRgb(0x8A, 0x93, 0xA0));
        AddResult("⏳", pending, Color.FromRgb(0x8A, 0x93, 0xA0));

        int total = _cpms.Count;
        int done = pass + fail + blocked + skipped;
        double pct = total == 0 ? 0 : done * 100.0 / total;
        StatusProgress.Value = pct;
        StatusProgress.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;
        StatusProgressLabel.Text = total == 0 ? string.Empty : $"{done}/{total} evaluados";

        void AddResult(string glyph, int count, Color color)
        {
            StatusResults.Inlines.Add(new Run($"{glyph} {count}   ")
            {
                Foreground = count > 0 ? new SolidColorBrush(color) : ThemeManager.Get("Theme.TextMuted")
            });
        }
    }

    private void ShowDeletedCheck_Changed(object sender, RoutedEventArgs e)
    {
        _showDeleted = ShowDeletedMenuItem.IsChecked;
        RefreshGrid();
    }


    /// <summary>
    /// Filtro de la galería según el foco: en overview (sin foco) se ve todo; al
    /// entrar a un caso, solo ese caso (y opcionalmente un paso). El caso "general"
    /// (CpmId null) matchea las evidencias sin CPM.
    /// </summary>
    private bool MatchesNav(EvidenceRow r)
    {
        if (!_focused) return true;                       // overview: todo
        if (r.CpmId != _navCpmFilter) return false;       // null == null → caso general
        return _navStepFilter is null || r.StepId == _navStepFilter;
    }

    // ---------------- Navegador de Casos (panel izquierdo) ----------------

    /// <summary>Reconstruye el árbol de Casos → Pasos con resultado y conteos.</summary>
    private void LoadNavigator()
    {
        // Conteos por (cpm) y (cpm, paso) sobre evidencias reales no eliminadas.
        var real = _rows.Where(r => !r.IsPlaceholder && !r.IsDeleted).ToList();

        _navSelecting = true;
        _caseNodes.Clear();
        foreach (var cpm in _cpms)
        {
            // Buscador de casos: si hay filtro, solo los que coinciden por nombre.
            if (_caseSearch.Length > 0 &&
                !cpm.Name.Contains(_caseSearch, StringComparison.OrdinalIgnoreCase))
                continue;

            var node = new CaseNode
            {
                CpmId = cpm.Id,
                Name = cpm.Name,
                Result = ResultLabel(cpm.Result),
                Count = real.Count(r => r.CpmId == cpm.Id),
                IsActive = _session.ActiveCpmId == cpm.Id
            };
            foreach (var step in _steps.Where(s => s.CpmId == cpm.Id))
                node.Steps.Add(new StepNode
                {
                    CpmId = cpm.Id,
                    StepId = step.Id,
                    Name = step.Name,
                    Count = real.Count(r => r.StepId == step.Id),
                    // Solo mostramos badge si el paso tiene un resultado real (no "pending").
                    Result = step.Result is "pass" or "fail" or "blocked" or "skipped" ? ResultLabel(step.Result) : string.Empty
                });
            // "+ paso" al final del caso (siempre el último), para sumar otro paso.
            node.Steps.Add(new StepNode { CpmId = cpm.Id, StepId = null, IsAddStep = true, Name = "➕ Agregar paso" });
            _caseNodes.Add(node);
        }

        const string generalName = "Sin CPM (generales)";
        bool hasGeneral = real.Any(r => r.CpmId is null);
        bool generalMatches = _caseSearch.Length == 0 ||
            generalName.Contains(_caseSearch, StringComparison.OrdinalIgnoreCase);
        if (hasGeneral && generalMatches)
            _caseNodes.Add(new CaseNode
            {
                CpmId = null,
                Name = generalName,
                Result = string.Empty,
                Count = real.Count(r => r.CpmId is null)
            });
        _navSelecting = false;
    }

    private void CaseTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_navSelecting) return;
        switch (e.NewValue)
        {
            // El nodo "➕ Agregar paso": no entra al caso, crea un paso nuevo.
            case StepNode { IsAddStep: true } add:
                AddStepToCpm(add.CpmId);
                return;
            case CaseNode c:
                c.IsExpanded = true;       // "entrar" al caso muestra sus pasos
                EnterFocus(c.CpmId, null);
                break;
            case StepNode s:
                EnterFocus(s.CpmId, s.StepId);
                break;
            default: return;
        }
    }

    private void NavShowAll_Click(object sender, RoutedEventArgs e) => ExitFocus();

    // Nota: el toggle del panel, el clic derecho y el renombrado inline del
    // navegador viven en SessionWindow.Navigator.cs (misma clase, partial).

    /// <summary>Filtro de la galería: por nota, CPM, paso, estado, tipo, hash o #.</summary>
    private bool MatchesSearch(EvidenceRow r)
    {
        if (_search.Length == 0) return true;
        return Contains(r.Note) || Contains(r.CpmLabel) || Contains(r.StepHeader)
            || Contains(r.IntegrityLabel) || Contains(r.RecordLabel) || Contains(r.RevisionLabel)
            || Contains(r.CaptureKind) || Contains(r.Sha256) || Contains($"#{r.Id}");

        bool Contains(string? value) =>
            value is not null && value.Contains(_search, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Verifica HMAC/cadena de los registros SQLite y refleja el estado por fila.</summary>
    private void RefreshRecordChain()
    {
        try
        {
            var results = _store.VerifyRecordChain(_session.Id)
                .ToDictionary(r => r.EvidenceId);
            foreach (var row in _rows)
            {
                if (results.TryGetValue(row.Id, out var result))
                    row.SetRecordStatus(result);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Record chain verification failed.", ex);
        }
    }

    private void VerifyAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows)
            row.RefreshIntegrity();

        RefreshRecordChain();
        UpdatePreview(SelectedRow); // los tiles se actualizan solos vía INotifyPropertyChanged

        // Resumen tangible: cuántos archivos y cuántos registros están sanos.
        int total = _rows.Count;
        int fileOk = _rows.Count(r => r.IntegrityLabel == "OK");
        int fileBad = total - fileOk;
        int recOk = _rows.Count(r => r.RecordLabel is "OK" or "Sin firma");
        int recBad = total - recOk;

        MessageBox.Show(this,
            $"Verificación de integridad de {total} evidencia(s):\n\n" +
            $"ARCHIVOS (recalcula el SHA-256 de cada PNG y lo compara con el guardado):\n" +
            $"   • OK: {fileOk}\n" +
            $"   • Con problema (alterada / sin archivo): {fileBad}\n\n" +
            $"REGISTROS (revalida el HMAC de cada fila y la cadena de la base):\n" +
            $"   • OK: {recOk}\n" +
            $"   • Con problema (alterado / cadena rota): {recBad}\n\n" +
            "Las columnas \"Archivo\" y \"Registro\" muestran el detalle por evidencia.",
            "QA Hub — Verificar todo",
            MessageBoxButton.OK,
            recBad == 0 && fileBad == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => _showSettings?.Invoke();

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e) => OpenSessionFolder();

    private void OpenSessionFolder()
    {
        string folder = AppPaths.SessionFolder(_session.Id);
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
    }

    private void ExportWordButton_Click(object sender, RoutedEventArgs e) => ExportReport(_wordExporter, "Word");

    private void ExportPdfButton_Click(object sender, RoutedEventArgs e) => ExportReport(_pdfExporter, "PDF");

    /// <summary>Edita los campos de la carátula (Proyecto/QA/Legajo/Ambiente…) que salen en Word/PDF.</summary>
    private void ReportFieldsButton_Click(object sender, RoutedEventArgs e)
    {
        var current = _store.GetSessionFields(_session.Id);
        var dialog = new ReportFieldsWindow(current) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        _store.SetSessionFields(_session.Id, dialog.Fields);
        UpdateReportFieldsButton();
        Log.Info($"Updated {dialog.Fields.Count} report cover field(s) for session #{_session.Id}.");
    }

    /// <summary>Muestra en el botón cuántos campos de carátula hay cargados.</summary>
    private void UpdateReportFieldsButton()
    {
        int n = _store.GetSessionFields(_session.Id).Count;
        ReportFieldsMenuItem.Header = n == 0 ? "Carátula…" : $"Carátula… ({n})";
    }

    /// <summary>Exporta los CPM elegidos de la sesión en un solo documento, seccionado por CPM y paso.</summary>
    private void ExportReport(IExporter exporter, string formatName)
    {
        var evidence = _store.GetEvidence(_session.Id);
        if (evidence.All(ev => ev.IsExcluded))
        {
            MessageBox.Show(this, "La sesión no tiene evidencias incluidas para exportar.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var allCpms = _store.GetCpms(_session.Id);
        bool hasGeneral = evidence.Any(ev => ev.CpmId is null || allCpms.All(c => c.Id != ev.CpmId));

        // Elegir qué CPMs entran en el reporte.
        var scope = new ExportScopeWindow(allCpms, hasGeneral) { Owner = this };
        if (scope.ShowDialog() != true) return;

        var cpms = allCpms.Where(c => scope.SelectedCpmIds.Contains(c.Id)).ToList();
        var selectedEvidence = evidence.Where(ev =>
            (ev.CpmId is long id && scope.SelectedCpmIds.Contains(id)) ||
            (scope.IncludeGeneral && (ev.CpmId is null || allCpms.All(c => c.Id != ev.CpmId)))).ToList();

        if (selectedEvidence.All(ev => ev.IsExcluded || ev.IsDeleted))
        {
            MessageBox.Show(this, "Lo seleccionado no tiene evidencias incluidas para exportar.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var fields = _store.GetSessionFields(_session.Id);
            var steps = _store.GetStepsForSession(_session.Id)
                .Where(s => scope.SelectedCpmIds.Contains(s.CpmId)).ToList();
            string output = exporter.Export(_session, fields, cpms, steps, selectedEvidence, AppPaths.SessionFolder(_session.Id));
            string manifest = Path.Combine(
                Path.GetDirectoryName(output)!,
                Path.GetFileNameWithoutExtension(output) + ".manifest.json");
            Log.Info($"Exported {formatName} report: {output}.");
            var result = MessageBox.Show(this,
                $"Reporte {formatName} generado:\n{output}\n\nManifest:\n{manifest}\n\n¿Abrir el documento?",
                "QA Hub", MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (result == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo { FileName = output, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not export {formatName} report.", ex);
            MessageBox.Show(this, $"Error al exportar:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------------- Captura e importación desde la ventana ----------------

    /// <summary>Abre el menú con todas las formas de capturar e importar.</summary>
    private void CaptureMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>
    /// Captura full-screen desde la UI: la ventana se oculta sola para no
    /// salir en la evidencia y se restaura al terminar.
    /// </summary>
    private async void CaptureFullButton_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing) return;
        _capturing = true;
        Hide();
        try
        {
            await Task.Delay(250); // dar tiempo a que la ventana desaparezca del escritorio
            byte[] raw = _capture.CaptureFullScreen();
            Show();
            RegisterCapture(raw, "full", region: null);
        }
        catch (Exception ex)
        {
            Show();
            Log.Error("Full-screen capture from session window failed.", ex);
            MessageBox.Show(this, $"Error de captura:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _capturing = false;
            Activate();
        }
    }

    private async void CaptureRegionButton_Click(object sender, RoutedEventArgs e)
        => await CaptureRegionInternalAsync();

    /// <summary>Núcleo de la captura de región (reusable desde el botón y el navegador flotante).</summary>
    private async Task CaptureRegionInternalAsync()
    {
        if (_capturing) return;
        _capturing = true;
        Hide();
        try
        {
            await Task.Delay(250);
            byte[] frozen = _capture.CaptureFullScreen();

            var overlay = new RegionOverlayWindow(frozen);
            if (overlay.ShowDialog() == true && overlay.SelectedRegion is { } r)
            {
                byte[] cropped = _capture.CropRegion(frozen, r.X, r.Y, r.Width, r.Height);
                Show();
                RegisterCapture(cropped, "region", region: r);
            }
            else
            {
                Show();
            }
        }
        catch (Exception ex)
        {
            Show();
            Log.Error("Region capture from session window failed.", ex);
            MessageBox.Show(this, $"Error de captura:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _capturing = false;
            Activate();
        }
    }

    /// <summary>
    /// Registra una captura recién tomada. Si está activo "Anotar al capturar"
    /// (estilo ALM), abre el editor sobre la imagen congelada y registra lo
    /// dibujado; si se cancela, no guarda nada. El watermark + SHA-256 + cadena
    /// se aplican siempre sobre la imagen final en el pipeline.
    /// </summary>
    private void RegisterCapture(byte[] capturedPng, string captureKind, (int X, int Y, int Width, int Height)? region)
    {
        byte[] finalPng = capturedPng;

        if (_config.AnnotateAfterCapture)
        {
            var editor = new AnnotationWindow(capturedPng) { Owner = this };
            if (editor.ShowDialog() != true || editor.ResultPng is not { } annotated)
            {
                Log.Info("Capture discarded: annotation cancelled.");
                return;
            }
            finalPng = annotated;
        }

        var evidence = _pipeline.Process(finalPng, captureKind, region: region);
        Log.Info($"Captured {captureKind} evidence #{evidence.Id} from session window (annotated={_config.AnnotateAfterCapture}).");
        RefreshGridAndSelect(evidence.Id);
    }

    /// <summary>
    /// Registra imágenes existentes como evidencia ("cargar"): pasan por el
    /// mismo pipeline que una captura (watermark + SHA-256 + cadena HMAC).
    /// </summary>
    private void ImportImageButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar imágenes como evidencia",
            Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp|Todos los archivos|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;

        long lastId = 0;
        var errors = new List<string>();
        foreach (string file in dialog.FileNames)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(file);
                var evidence = _pipeline.Process(
                    bytes, "full", $"Importada de {Path.GetFileName(file)}", revisionKind: "import");
                lastId = evidence.Id;
                Log.Info($"Imported {file} as evidence #{evidence.Id}.");
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
                Log.Error($"Could not import {file}.", ex);
            }
        }

        if (lastId > 0) RefreshGridAndSelect(lastId);
        if (errors.Count > 0)
            MessageBox.Show(this, "Algunas imágenes no se pudieron importar:\n" + string.Join("\n", errors),
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// Lanza la Herramienta de Recortes de Windows (ms-screenclip:), que ya trae
    /// selección de zona y herramientas de boceto (flechas, lápiz, formas). Su
    /// salida va al portapapeles; al volver, QA Hub registra esa imagen por el
    /// pipeline (watermark + SHA-256 + cadena HMAC), igual que una captura propia.
    /// </summary>
    private void WinSnipButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "ms-screenclip:", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Could not launch Windows snip (ms-screenclip:).", ex);
            MessageBox.Show(this,
                "No se pudo abrir Recortes de Windows.\n" +
                "Podés usar Win+Shift+S y luego el botón \"Pegar del portapapeles\".",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var done = MessageBox.Show(this,
            "Se abrió Recortes de Windows.\n\n" +
            "1) Seleccioná la zona a capturar.\n" +
            "2) Dibujá flechas/formas con las herramientas de Recortes.\n" +
            "3) Copiá la imagen (Ctrl+C o el botón Copiar).\n" +
            "4) Volvé acá y presioná Aceptar para registrarla como evidencia.",
            "QA Hub — Recortar y anotar", MessageBoxButton.OKCancel, MessageBoxImage.Information);

        if (done == MessageBoxResult.OK)
            RegisterClipboardImage("Recorte anotado con la Herramienta de Recortes de Windows");
    }

    private void PasteClipboardButton_Click(object sender, RoutedEventArgs e)
        => RegisterClipboardImage("Imagen pegada desde el portapapeles");

    /// <summary>
    /// Registra como evidencia la imagen que esté en el portapapeles. Mismo
    /// pipeline que una captura: la marca de agua se aplica sobre la imagen ya
    /// anotada (es la evidencia oficial) y de ahí salen el SHA-256 y el HMAC.
    /// </summary>
    private void RegisterClipboardImage(string note)
    {
        byte[]? png = TryGetClipboardPng();
        if (png is null)
        {
            MessageBox.Show(this,
                "No hay ninguna imagen en el portapapeles.\n\n" +
                "Usá Recortes de Windows (o Win+Shift+S), seleccioná y dibujá, " +
                "copiá la imagen (Ctrl+C) y volvé a intentar.",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var evidence = _pipeline.Process(png, "full", note, revisionKind: "import");
            Log.Info($"Registered clipboard image as evidence #{evidence.Id}.");
            RefreshGridAndSelect(evidence.Id);
        }
        catch (Exception ex)
        {
            Log.Error("Could not register clipboard image.", ex);
            MessageBox.Show(this, $"No se pudo registrar la imagen:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static byte[]? TryGetClipboardPng()
    {
        try
        {
            if (!Clipboard.ContainsImage()) return null;
            if (Clipboard.GetImage() is not { } source) return null;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            Log.Error("Could not read image from clipboard.", ex);
            return null;
        }
    }

    // ---------------- Menú contextual (clic derecho sobre una evidencia) ----------------

    /// <summary>Evidencias reales seleccionadas (excluye tiles fantasma; Ctrl/Shift/Ctrl+A).</summary>
    private List<EvidenceRow> SelectedRows =>
        EvidenceList.SelectedItems.OfType<EvidenceRow>().Where(r => !r.IsPlaceholder).ToList();

    private void EvidenceList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu }) return;

        menu.Items.Clear();
        var rows = SelectedRows;

        // Sin selección real: solo ofrecemos pegar/importar (sobre el CPM/paso activo).
        if (rows.Count == 0)
        {
            menu.Items.Add(MenuAction("Pegar imagen del portapapeles", true,
                () => RegisterClipboardImage("Imagen pegada desde el portapapeles")));
            menu.Items.Add(MenuAction("Importar imagen…", true, ImportFromContextMenu));
            return;
        }

        bool single = rows.Count == 1;
        var row = rows[0];
        bool fileExists = single && File.Exists(row.FilePath);
        string suffix = single ? "" : $" ({rows.Count})";

        // --- Archivo / ver ---
        menu.Items.Add(MenuAction("Ver grande (zoom)", fileExists, ShowLightbox, "🔍"));
        menu.Items.Add(MenuAction("Abrir imagen (visor externo)", fileExists, OpenSelectedEvidence, "↗"));
        menu.Items.Add(new Separator());

        // --- Edición ---
        menu.Items.Add(MenuAction("Anotar (flechas, formas, texto)", fileExists, AnnotateSelected, "✎"));
        menu.Items.Add(MenuAction("Recapturar", single, RecaptureSelected, "⟳"));

        var move = new MenuItem { Header = $"Mover a CPM{suffix}", Icon = MenuGlyph("→") };
        AddMoveCpmOption(move, rows, null, "— Sin CPM —");
        foreach (var cpm in _cpms)
            AddMoveCpmOption(move, rows, cpm.Id, cpm.Name);
        menu.Items.Add(move);

        // Mover a paso: solo si todas las seleccionadas comparten CPM y ese CPM tiene pasos.
        long? sharedCpm = rows.Select(r => r.CpmId).Distinct().Count() == 1 ? rows[0].CpmId : null;
        var cpmSteps = sharedCpm is long scpm ? _steps.Where(s => s.CpmId == scpm).ToList() : new List<Step>();
        var moveStep = new MenuItem { Header = $"Mover a paso{suffix}", IsEnabled = cpmSteps.Count > 0, Icon = MenuGlyph("→") };
        AddMoveStepOption(moveStep, rows, null, "— Sin paso —");
        foreach (var step in cpmSteps)
            AddMoveStepOption(moveStep, rows, step.Id, step.Name);
        menu.Items.Add(moveStep);
        menu.Items.Add(new Separator());

        // --- Portapapeles ---
        menu.Items.Add(MenuAction("Copiar imagen", fileExists, CopySelectedImage, "⎘"));
        menu.Items.Add(MenuAction("Copiar SHA-256", single, CopySelectedSha, "⎘"));
        menu.Items.Add(MenuAction("Pegar imagen del portapapeles", true,
            () => RegisterClipboardImage("Imagen pegada desde el portapapeles"), "📋"));
        menu.Items.Add(new Separator());

        // --- Verificación / destructivas ---
        menu.Items.Add(MenuAction($"Verificar{suffix}", true, VerifySelected, "✓"));
        bool anyDeleted = rows.Any(r => r.IsDeleted);
        menu.Items.Add(MenuAction(anyDeleted ? $"Restaurar{suffix}" : $"Eliminar{suffix}", true, DeleteSelected,
            "🗑", destructive: !anyDeleted));
    }

    private void ImportFromContextMenu() => ImportImageButton_Click(this, new RoutedEventArgs());

    private static readonly System.Windows.Media.Brush DestructiveBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC4, 0x2B, 0x2B));

    private static TextBlock MenuGlyph(string glyph) =>
        new() { Text = glyph, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };

    private static MenuItem MenuAction(string header, bool enabled, Action action, string? icon = null, bool destructive = false)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (icon is not null) item.Icon = MenuGlyph(icon);
        if (destructive) item.Foreground = DestructiveBrush;
        item.Click += (_, _) => action();
        return item;
    }

    private void AddMoveCpmOption(MenuItem parent, IReadOnlyList<EvidenceRow> rows, long? cpmId, string name)
    {
        bool allAlready = rows.All(r => r.CpmId == cpmId);
        var item = new MenuItem
        {
            Header = name,
            IsChecked = allAlready,
            IsEnabled = !allAlready
        };
        item.Click += (_, _) =>
        {
            foreach (var row in rows)
            {
                _store.AssignEvidenceCpm(row.Id, cpmId);
                // Cambiar de CPM invalida el paso anterior (los pasos son de un CPM).
                if (row.StepId is not null)
                    _store.AssignEvidenceStep(row.Id, null);
            }
            Log.Info($"Moved {rows.Count} evidence(s) to CPM {(cpmId is null ? "none" : $"#{cpmId}")}.");
            RefreshGridAndSelect(rows[0].Id);
        };
        parent.Items.Add(item);
    }

    private void AddMoveStepOption(MenuItem parent, IReadOnlyList<EvidenceRow> rows, long? stepId, string name)
    {
        bool allAlready = rows.All(r => r.StepId == stepId);
        var item = new MenuItem { Header = name, IsChecked = allAlready, IsEnabled = !allAlready };
        item.Click += (_, _) =>
        {
            foreach (var row in rows)
                _store.AssignEvidenceStep(row.Id, stepId);
            Log.Info($"Moved {rows.Count} evidence(s) to step {(stepId is null ? "none" : $"#{stepId}")}.");
            RefreshGridAndSelect(rows[0].Id);
        };
        parent.Items.Add(item);
    }

    private void CloseSessionButton_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(this,
            $"¿Cerrar la sesión \"{_session.Name}\"?\nLa próxima captura creará una sesión nueva.",
            "QA Hub", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        _store.CloseSession(_session.Id);
        Close();
    }

    private void EvidenceList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview(SelectedRow);

    // Doble clic abre el editor de anotación (ver grande + dibujar/escribir).
    // Si solo se quiere mirar, está "Ver grande (zoom)" en el menú.
    private void EvidenceList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AnnotateSelected();

    /// <summary>Abre la evidencia seleccionada en el visor grande dentro de la app.</summary>
    private void ShowLightbox()
    {
        if (SelectedRow is not { } row || !File.Exists(row.FilePath)) return;
        try
        {
            new LightboxWindow(row.FilePath) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open lightbox for evidence #{row.Id}.", ex);
        }
    }

    private void NoteBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { } row) return;
        if (NoteBox.Text == row.Note) return;
        _store.UpdateNote(row.Id, NoteBox.Text);
        row.Note = NoteBox.Text; // refresca el caption del tile (PropertyChanged)
        Log.Info($"Updated note for evidence #{row.Id}.");
    }

    private void TechNoteBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { } row) return;
        if (TechNoteBox.Text == row.TechNote) return;
        _store.UpdateTechNote(row.Id, TechNoteBox.Text);
        row.TechNote = TechNoteBox.Text;
        Log.Info($"Updated tech note for evidence #{row.Id}.");
    }

    // ---------------- Reordenar / mover arrastrando un tile ----------------
    // Arrastrar dentro de la misma sección (CPM + paso) reordena en vivo.
    // Soltar sobre una evidencia de OTRO paso o CPM mueve la evidencia ahí.

    private Point _dragStart;

    private void EvidenceList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Recordamos la fila y el punto; el arrastre recién arranca al superar un
        // umbral en MouseMove, para no interferir con el click de selección.
        // Los tiles fantasma (placeholders) no se arrastran, pero sí reciben drops.
        _dragRow = RowFrom(e.OriginalSource as DependencyObject) is { IsPlaceholder: false } r ? r : null;
        _dragStart = e.GetPosition(EvidenceList);
    }

    private void EvidenceList_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragRow is null) return;

        var pos = e.GetPosition(EvidenceList);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        DragDrop.DoDragDrop(EvidenceList, _dragRow, DragDropEffects.Move);
    }

    private void EvidenceList_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        // NO reordenamos en vivo: mutar _rows (colección agrupada y virtualizada)
        // durante un arrastre activo crashea WPF. El reorden se hace al soltar (Drop).
        e.Effects = _dragRow is null ? DragDropEffects.None : DragDropEffects.Move;
    }

    private void EvidenceList_Drop(object sender, DragEventArgs e)
    {
        if (_dragRow is null) return;
        var moved = _dragRow;
        _dragRow = null;

        var target = RowFrom(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(target, moved)) return;

        // Mover una imagen NUNCA debe tumbar la app: si algo falla, lo logueamos y
        // re-sincronizamos la vista con la base, en vez de dejar propagar la excepción.
        try
        {
            if (target.CpmId != moved.CpmId)
            {
                // Soltado sobre otro CPM: hereda el CPM y el paso del destino.
                _store.AssignEvidenceCpm(moved.Id, target.CpmId);
                _store.AssignEvidenceStep(moved.Id, target.StepId);
                Log.Info($"Moved evidence #{moved.Id} to CPM of #{target.Id} by drag.");
            }
            else if (target.StepId != moved.StepId)
            {
                // Soltado sobre otro paso del mismo CPM.
                _store.AssignEvidenceStep(moved.Id, target.StepId);
                Log.Info($"Moved evidence #{moved.Id} to step of #{target.Id} by drag.");
            }
            else
            {
                // Reorden dentro de la MISMA sección: recalculamos el orden sobre una
                // lista plana (sin placeholders) y lo persistimos. La imagen movida
                // queda justo antes de la de destino.
                var order = _rows.Where(r => !r.IsPlaceholder).Select(r => r.Id).ToList();
                if (order.Remove(moved.Id))
                {
                    int insertAt = order.IndexOf(target.Id);
                    if (insertAt < 0) insertAt = order.Count;
                    order.Insert(insertAt, moved.Id);
                    _store.ReorderEvidence(_session.Id, order);
                    Log.Info($"Reordered evidence #{moved.Id} before #{target.Id} by drag.");
                }
            }

            RefreshGridAndSelect(moved.Id);
        }
        catch (Exception ex)
        {
            Log.Error($"Drag move of evidence #{moved.Id} failed.", ex);
            try { RefreshGrid(); } catch { /* la causa ya quedó logueada */ }
        }
    }

    /// <summary>Sube por el árbol visual hasta el ListBoxItem y devuelve su EvidenceRow.</summary>
    private static EvidenceRow? RowFrom(DependencyObject? source)
    {
        while (source is not null and not ListBoxItem)
            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        return (source as ListBoxItem)?.DataContext as EvidenceRow;
    }

    private void OpenSelectedEvidence()
    {
        if (SelectedRow is not { } row || !File.Exists(row.FilePath)) return;
        Process.Start(new ProcessStartInfo { FileName = row.FilePath, UseShellExecute = true });
    }

    // --- Acciones rápidas al pasar el cursor sobre un tile (hover) ---
    private void TileAnnotate_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EvidenceRow { IsPlaceholder: false } row)
            AnnotateRow(row);
    }

    private void TileCopy_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EvidenceRow { IsPlaceholder: false } row)
            CopyRowImage(row);
    }

    /// <summary>Editor de anotaciones integrado (flechas/formas/colores), estilo Recortes.</summary>
    private void AnnotateSelected()
    {
        if (SelectedRow is { } row) AnnotateRow(row);
    }

    private void AnnotateRow(EvidenceRow row)
    {
        if (!File.Exists(row.FilePath)) return;

        try
        {
            var editor = new AnnotationWindow(row.FilePath) { Owner = this };
            if (editor.ShowDialog() != true || editor.ResultPng is not { } annotatedPng)
                return;

            var evidence = _pipeline.RegisterFinalImage(
                annotatedPng,
                row.CaptureKind,
                $"Anotada desde evidencia #{row.Id}",
                row.Id,
                "annotation",
                row.Region,
                row.CpmId,
                row.StepId);

            // La anotada reemplaza a la original: ocultamos la fuente (borrado lógico,
            // recuperable con "Mostrar eliminadas"). Nunca se borra el archivo físico.
            _store.SetDeleted(row.Id, true);

            Log.Info($"Annotated evidence #{row.Id} into new evidence #{evidence.Id}; original hidden.");
            RefreshGridAndSelect(evidence.Id);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not annotate evidence #{row.Id}.", ex);
            MessageBox.Show(this, $"Error al anotar:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RecaptureSelected()
    {
        if (SelectedRow is not { } row) return;

        try
        {
            Evidence evidence;
            if (row.CaptureKind == "region")
            {
                (int X, int Y, int Width, int Height)? region = null;

                if (row.Region is { } saved)
                {
                    var choice = MessageBox.Show(this,
                        $"La evidencia #{row.Id} tiene guardada su región original " +
                        $"({saved.Width}x{saved.Height} px en {saved.X},{saved.Y}).\n\n" +
                        "Sí: recapturar automáticamente la misma región.\n" +
                        "No: seleccionar una región nueva.",
                        "QA Hub", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

                    if (choice == MessageBoxResult.Cancel) return;
                    if (choice == MessageBoxResult.Yes) region = saved;
                }

                if (region is null)
                    MessageBox.Show(this,
                        "Seleccione nuevamente la región para crear una recaptura vinculada.",
                        "QA Hub", MessageBoxButton.OK, MessageBoxImage.Information);

                byte[] frozen = _capture.CaptureFullScreen();

                if (region is null)
                {
                    var overlay = new RegionOverlayWindow(frozen);
                    if (overlay.ShowDialog() != true || overlay.SelectedRegion is not { } selected)
                        return;
                    region = selected;
                }

                var r = region.Value;
                byte[] cropped = _capture.CropRegion(frozen, r.X, r.Y, r.Width, r.Height);
                evidence = _pipeline.Process(cropped, "region", $"Recaptura de evidencia #{row.Id}", row.Id, "recapture", r, row.CpmId, row.StepId);
            }
            else
            {
                byte[] raw = _capture.CaptureFullScreen();
                evidence = _pipeline.Process(raw, "full", $"Recaptura de evidencia #{row.Id}", row.Id, "recapture", cpmId: row.CpmId, stepId: row.StepId);
            }

            Log.Info($"Recaptured evidence #{row.Id} into new evidence #{evidence.Id}.");
            RefreshGridAndSelect(evidence.Id);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not recapture evidence #{row.Id}.", ex);
            MessageBox.Show(this, $"Error al recapturar:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Eliminar = borrado lógico reversible (sobre todas las seleccionadas): salen
    /// del reporte y de la grilla, pero archivo y registro se conservan (la cadena
    /// HMAC sigue intacta). Nunca borramos físicamente desde la app. Si todas las
    /// seleccionadas ya estaban eliminadas, la acción las restaura.
    /// </summary>
    private void DeleteSelected()
    {
        var rows = SelectedRows;
        if (rows.Count == 0) return;

        bool delete = rows.Any(r => !r.IsDeleted); // hay activas -> eliminar; todas borradas -> restaurar
        if (delete)
        {
            string msg = rows.Count == 1
                ? $"¿Eliminar la evidencia #{rows[0].Id}?\n\n"
                : $"¿Eliminar {rows.Count} evidencias?\n\n";
            var confirm = MessageBox.Show(this,
                msg + "Salen del reporte y de la lista, pero los archivos y registros se conservan " +
                "(no rompe la cadena de integridad). Reversible con \"Mostrar eliminadas\".",
                "QA Hub", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        foreach (var row in rows)
            _store.SetDeleted(row.Id, delete);
        Log.Info($"{(delete ? "Soft-deleted" : "Restored")} {rows.Count} evidence(s).");
        RefreshGrid();
    }

    private void CopySelectedSha()
    {
        if (SelectedRow is not { } row) return;
        Clipboard.SetText(row.Sha256);
        Log.Info($"SHA-256 copied for evidence #{row.Id}.");
    }

    /// <summary>
    /// Copia la imagen (la evidencia oficial con watermark) al portapapeles para
    /// pegarla con Ctrl+V en otro sistema. No altera el archivo ni la cadena.
    /// </summary>
    private void CopySelectedImage()
    {
        if (SelectedRow is { } row) CopyRowImage(row);
    }

    private void CopyRowImage(EvidenceRow row)
    {
        if (!File.Exists(row.FilePath)) return;

        try
        {
            var image = LoadPreview(row.FilePath)
                ?? throw new InvalidOperationException("No se pudo leer la imagen.");

            // DataObject con bitmap + archivo: bitmap para pegar en Word/ALM/ticket,
            // FileDrop para pegar como archivo en el Explorador.
            var data = new DataObject();
            data.SetImage(image);
            var files = new System.Collections.Specialized.StringCollection { row.FilePath };
            data.SetFileDropList(files);
            Clipboard.SetDataObject(data, copy: true);

            Log.Info($"Copied evidence #{row.Id} image to clipboard.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not copy evidence #{row.Id} image to clipboard.", ex);
            MessageBox.Show(this, $"No se pudo copiar la imagen:\n{ex.Message}",
                "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void VerifySelected()
    {
        var rows = SelectedRows;
        if (rows.Count == 0) return;

        foreach (var row in rows)
            row.RefreshIntegrity();   // archivo: SHA-256 actual vs guardado
        RefreshRecordChain();         // registro: HMAC de cada fila + cadena de la base
        UpdatePreview(SelectedRow);   // los tiles se actualizan solos vía INotifyPropertyChanged

        if (rows.Count == 1)
        {
            var row = rows[0];
            bool ok = row.IntegrityLabel == "OK" && row.RecordLabel is "OK" or "Sin firma";
            MessageBox.Show(this,
                $"Evidencia #{row.Id}\n\n" +
                $"ARCHIVO: {row.IntegrityLabel}\n" +
                "   Recalcula el SHA-256 del PNG en disco y lo compara con el hash\n" +
                "   registrado al capturar. Detecta si el archivo fue modificado o falta.\n\n" +
                $"REGISTRO: {row.RecordLabel}\n" +
                "   Revalida el HMAC del registro y su lugar en la cadena de la base.\n" +
                "   Detecta si alguien editó o borró filas de qahub.db por fuera de la app.",
                "QA Hub — Verificar evidencia",
                MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        else
        {
            int fileOk = rows.Count(r => r.IntegrityLabel == "OK");
            int recOk = rows.Count(r => r.RecordLabel is "OK" or "Sin firma");
            bool allOk = fileOk == rows.Count && recOk == rows.Count;
            MessageBox.Show(this,
                $"{rows.Count} evidencias verificadas:\n\n" +
                $"   • Archivos OK: {fileOk}/{rows.Count}\n" +
                $"   • Registros OK: {recOk}/{rows.Count}\n\n" +
                "Ver las columnas \"Archivo\" y \"Registro\" para el detalle.",
                "QA Hub — Verificar",
                MessageBoxButton.OK,
                allOk ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
    }

    private EvidenceRow? SelectedRow =>
        EvidenceList.SelectedItem is EvidenceRow { IsPlaceholder: false } r ? r : null;

    private static readonly System.Windows.Media.Brush OkBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x7F, 0x3B));
    private static readonly System.Windows.Media.Brush WarnBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0x62, 0x00));
    private static readonly System.Windows.Media.Brush BadBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC4, 0x2B, 0x2B));

    private GridLength _previewWidth = new(320);

    /// <summary>La vista previa solo se muestra cuando hay una evidencia seleccionada.</summary>
    private void SetPreviewVisible(bool visible)
    {
        if (PreviewColumn is null) return;
        if (visible)
        {
            if (PreviewColumn.Width.Value == 0) PreviewColumn.Width = _previewWidth;
            PreviewColumn.MinWidth = 220;
            PreviewPanel.Visibility = Visibility.Visible;
            PreviewSplitter.Visibility = Visibility.Visible;
        }
        else
        {
            if (PreviewColumn.Width.Value > 0) _previewWidth = PreviewColumn.Width; // recordar el ancho
            PreviewColumn.MinWidth = 0;
            PreviewColumn.Width = new GridLength(0);
            PreviewPanel.Visibility = Visibility.Collapsed;
            PreviewSplitter.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdatePreview(EvidenceRow? row)
    {
        SetPreviewVisible(row is not null);

        if (row is null)
        {
            PreviewImage.Source = null;
            MetaEmpty.Visibility = Visibility.Visible;
            MetaGrid.Visibility = Visibility.Collapsed;
            MetaMulti.Visibility = Visibility.Collapsed;
            NoteBox.Text = string.Empty;
            NoteBox.IsEnabled = false;
            TechNoteBox.Text = string.Empty;
            TechNoteBox.IsEnabled = false;
            return;
        }

        int selCount = EvidenceList.SelectedItems.OfType<EvidenceRow>().Count(r => !r.IsPlaceholder);
        MetaMulti.Visibility = selCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        MetaMulti.Text = $"{selCount} evidencias seleccionadas";

        MetaEmpty.Visibility = Visibility.Collapsed;
        MetaGrid.Visibility = Visibility.Visible;

        MetaArchivo.Text = Path.GetFileName(row.FilePath);
        MetaCpmPaso.Text = row.StepHeader.Length > 0
            ? $"{row.CpmLabel} · {row.StepHeader["Paso: ".Length..]}"
            : row.CpmLabel;
        MetaTipo.Text = row.CaptureKind == "region" ? "◱  Región" : "🖥  Pantalla completa";
        MetaUsoRev.Text = $"{row.UsageLabel} · {row.RevisionLabel}" +
                          (row.SourceEvidenceId is null ? "" : $" (de #{row.SourceEvidenceId})");

        MetaFileStatus.Text = row.IntegrityLabel;
        MetaFileStatus.Foreground = StatusBrush(row.IntegrityLabel);
        MetaRecordStatus.Text = row.RecordLabel;
        MetaRecordStatus.Foreground = StatusBrush(row.RecordLabel);

        bool hasRegion = row.Region is not null;
        MetaRegionLabel.Visibility = MetaRegion.Visibility = hasRegion ? Visibility.Visible : Visibility.Collapsed;
        if (row.Region is { } reg) MetaRegion.Text = $"{reg.Width}x{reg.Height} px en {reg.X},{reg.Y}";

        // SHA-256 truncado (inicio…fin); el botón al lado copia el completo.
        MetaSha.Text = row.Sha256.Length >= 12 ? $"{row.Sha256[..6]}…{row.Sha256[^6..]}" : row.Sha256;
        MetaSha.ToolTip = row.Sha256;

        NoteBox.IsEnabled = selCount == 1;
        NoteBox.Text = row.Note;
        TechNoteBox.IsEnabled = selCount == 1;
        TechNoteBox.Text = row.TechNote;
        PreviewImage.Source = LoadPreview(row.FilePath);
    }

    private static System.Windows.Media.Brush StatusBrush(string label) => label switch
    {
        "OK" => OkBrush,
        "Pendiente" or "Sin firma" => WarnBrush,
        "Alterada" or "Sin archivo" or "Alterado" or "Cadena rota" or "Error" => BadBrush,
        _ => WarnBrush
    };

    private void CopyShaButton_Click(object sender, RoutedEventArgs e) => CopySelectedSha();

    private void RefreshGridAndSelect(long evidenceId)
    {
        RefreshGrid();
        var row = _rows.FirstOrDefault(r => r.Id == evidenceId);
        if (row is not null)
        {
            EvidenceList.SelectedItem = row;
            // ScrollIntoView sobre lista agrupada/virtualizada puede tirar en ciertos
            // estados; el scroll es cosmético, no vale la pena romper por él.
            try { EvidenceList.ScrollIntoView(row); }
            catch (Exception ex) { Log.Error("ScrollIntoView tras mover evidencia falló.", ex); }
        }
    }

    private static BitmapImage? LoadPreview(string filePath)
    {
        if (!File.Exists(filePath)) return null;

        try
        {
            using var stream = File.OpenRead(filePath);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load preview: {filePath}", ex);
            return null;
        }
    }

    /// <summary>
    /// Pieza de presentación de una evidencia (tile de la galería). La
    /// miniatura y la verificación del archivo se cargan de forma perezosa:
    /// el estado de archivo arranca en "Pendiente" para que sesiones grandes
    /// abran al instante sin re-hashear todos los PNG.
    /// </summary>
    public sealed class EvidenceRow : INotifyPropertyChanged
    {
        private BitmapImage? _thumbnail;
        private string _note;

        public long Id { get; }
        public DateTimeOffset CapturedAt { get; }
        public string CaptureKind { get; }
        public string FilePath { get; }
        public string Sha256 { get; }
        public string Sha256Short { get; }
        public bool IsExcluded { get; set; }
        public bool IsDeleted { get; }
        public long? SourceEvidenceId { get; }
        public string RevisionKind { get; }

        /// <summary>Región original (px del escritorio virtual) si la evidencia es de tipo región.</summary>
        public (int X, int Y, int Width, int Height)? Region { get; }

        public long? CpmId { get; }
        public string CpmLabel { get; }
        public long? StepId { get; }

        /// <summary>Resultado de prueba del CPM (Pass/Fail/Blocked/Skipped/Sin evaluar), denormalizado.</summary>
        public string CpmResult { get; private init; } = "Sin evaluar";

        /// <summary>Clave de agrupación de la galería (nombre del CPM o "Sin CPM").</summary>
        public string CpmHeader { get; }

        /// <summary>Sub-clave de agrupación por paso ("" = sin paso; el header se oculta).</summary>
        public string StepHeader { get; }

        /// <summary>
        /// Tile fantasma que mantiene visible un CPM/paso vacío (sin evidencia real).
        /// No es seleccionable como evidencia, pero sí sirve de destino de arrastre.
        /// </summary>
        public bool IsPlaceholder { get; private init; }

        /// <summary>Título corto del tile.</summary>
        public string Title => $"#{Id} · {CapturedAt:HH:mm:ss}";

        public string Note
        {
            get => _note;
            set { _note = value; Raise(nameof(Note)); }
        }

        /// <summary>Detalle técnico (locator/código) editable en la vista previa.</summary>
        public string TechNote { get; set; } = string.Empty;

        public string RevisionLabel { get; private set; } = string.Empty;
        public string UsageLabel { get; private set; } = string.Empty;
        public string IntegrityLabel { get; private set; } = "Pendiente";
        public string RecordLabel { get; private set; } = "Pendiente";

        /// <summary>Miniatura, decodificada en chico y cargada al primer uso (binding).</summary>
        public BitmapImage? Thumbnail
        {
            get
            {
                if (_thumbnail is null && File.Exists(FilePath))
                    _thumbnail = LoadThumbnail(FilePath);
                return _thumbnail;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public EvidenceRow(
            Evidence e,
            IReadOnlyDictionary<long, string> cpmNames,
            IReadOnlyDictionary<long, string> stepNames,
            IReadOnlyDictionary<long, string> cpmResults)
        {
            CpmResult = e.CpmId is long crid && cpmResults.TryGetValue(crid, out var res) ? res : "Sin evaluar";
            TechNote = e.TechNote;
            Id = e.Id;
            CapturedAt = e.CapturedAt;
            CaptureKind = e.CaptureKind;
            FilePath = e.FilePath;
            Sha256 = e.Sha256;
            _note = e.Note;
            IsExcluded = e.IsExcluded;
            IsDeleted = e.IsDeleted;
            SourceEvidenceId = e.SourceEvidenceId;
            RevisionKind = e.RevisionKind;
            Region = e is { RegionX: int x, RegionY: int y, RegionWidth: int w, RegionHeight: int h }
                ? (x, y, w, h)
                : null;
            CpmId = e.CpmId;
            CpmLabel = e.CpmId is long cpmId && cpmNames.TryGetValue(cpmId, out var cpmName)
                ? cpmName
                : "—";
            CpmHeader = e.CpmId is long id && cpmNames.TryGetValue(id, out var name)
                ? $"CPM: {name}"
                : "Sin CPM (generales)";
            StepId = e.StepId;
            StepHeader = e.StepId is long sid && stepNames.TryGetValue(sid, out var stepName)
                ? $"Paso: {stepName}"
                : string.Empty;
            Sha256Short = e.Sha256.Length > 16 ? e.Sha256[..16] + "..." : e.Sha256;
            RefreshLabels();
            // La integridad del archivo NO se calcula acá (queda "Pendiente").
        }

        private EvidenceRow(long? cpmId, string cpmHeader, long? stepId, string stepHeader, string cpmResult)
        {
            IsPlaceholder = true;
            CpmId = cpmId;
            CpmHeader = cpmHeader;
            StepId = stepId;
            StepHeader = stepHeader;
            CpmResult = cpmResult;
            FilePath = string.Empty;
            Sha256 = string.Empty;
            Sha256Short = string.Empty;
            CaptureKind = string.Empty;
            RevisionKind = string.Empty;
            CpmLabel = string.Empty;
            _note = string.Empty;
            IntegrityLabel = string.Empty;
            RecordLabel = string.Empty;
        }

        /// <summary>Crea un tile fantasma para un CPM/paso vacío (mantiene la sección visible).</summary>
        public static EvidenceRow Placeholder(long? cpmId, string cpmHeader, long? stepId, string stepHeader, string cpmResult) =>
            new(cpmId, cpmHeader, stepId, stepHeader, cpmResult);

        public void SetRecordStatus(RecordIntegrityResult result)
        {
            RecordLabel = result.Status switch
            {
                RecordIntegrityStatus.Ok => "OK",
                RecordIntegrityStatus.Unsigned => "Sin firma",
                RecordIntegrityStatus.RecordTampered => "Alterado",
                RecordIntegrityStatus.ChainBroken => "Cadena rota",
                _ => "Error"
            };
            Raise(nameof(RecordLabel));
        }

        public void RefreshLabels()
        {
            RevisionLabel = RevisionKind switch
            {
                "recapture" => "Recaptura",
                "annotation" => "Anotada",
                "import" => "Importada",
                _ => "Original"
            };
            UsageLabel = IsDeleted ? "Eliminada" : IsExcluded ? "Excluida" : "Incluida";
            Raise(nameof(RevisionLabel));
            Raise(nameof(UsageLabel));
        }

        public void RefreshIntegrity()
        {
            var result = EvidenceIntegrityVerifier.Verify(new Evidence
            {
                Id = Id,
                FilePath = FilePath,
                Sha256 = Sha256
            });

            IntegrityLabel = result.Status switch
            {
                EvidenceIntegrityStatus.Ok => "OK",
                EvidenceIntegrityStatus.MissingFile => "Sin archivo",
                EvidenceIntegrityStatus.HashMismatch => "Alterada",
                _ => "Error"
            };

            Raise(nameof(IntegrityLabel));
        }

        private void Raise(string property) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

        private static BitmapImage? LoadThumbnail(string filePath)
        {
            try
            {
                using var stream = File.OpenRead(filePath);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 240; // miniatura liviana (memoria acotada)
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }
    }
}
