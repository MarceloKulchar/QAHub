using System.IO;
using System.Threading.Tasks;
using System.Windows;
using QAHub.Core.Entities;

namespace QAHub.Shell;

// Soporte para el "Navegador de Captura Rápida" (QuickCaptureWindow): un panel
// flotante que deja elegir un caso, recorrer sus pasos (ida y vuelta) y capturar
// o pegar evidencia directo en el paso actual, sin volver a la ventana grande.
public partial class SessionWindow
{
    private QuickCaptureWindow? _quickWindow;

    /// <summary>Se dispara tras cualquier refresco (incluye capturas por hotkey) para que el flotante se actualice.</summary>
    public event Action? EvidenceChanged;

    /// <summary>Casos (CPM) reales de la sesión, para poblar el selector del flotante.</summary>
    public IReadOnlyList<Cpm> CurrentCpms => _cpms;

    /// <summary>Pasos de un caso (en orden), para navegarlos en el flotante.</summary>
    public IReadOnlyList<Step> StepsOf(long cpmId) =>
        _steps.Where(s => s.CpmId == cpmId).ToList();

    /// <summary>Evidencias reales (no eliminadas) de un caso/paso, para el contador y las miniaturas.</summary>
    public IReadOnlyList<Evidence> EvidenceOf(long cpmId, long? stepId) =>
        _store.GetEvidence(_session.Id)
              .Where(e => e.CpmId == cpmId && e.StepId == stepId && !e.IsDeleted)
              .ToList();

    /// <summary>El caso/paso enfocado actual (para que el flotante arranque donde está la ventana grande).</summary>
    public (long? CpmId, long? StepId) CurrentTarget => (_navCpmFilter, _navStepFilter);

    /// <summary>Activa un caso/paso y lo refleja en la ventana grande (entra al caso).</summary>
    public void SetActiveTarget(long? cpmId, long? stepId) => EnterFocus(cpmId, stepId);

    /// <summary>Pega la imagen del portapapeles como evidencia del caso/paso indicado.</summary>
    public void PasteForQuick(long? cpmId, long? stepId)
    {
        SetActiveTarget(cpmId, stepId);
        RegisterClipboardImage("Imagen pegada (captura rápida)");
    }

    /// <summary>Captura una región hacia el caso/paso indicado, ocultando además el flotante.</summary>
    public async Task CaptureRegionForQuickAsync(long? cpmId, long? stepId, Window floating)
    {
        SetActiveTarget(cpmId, stepId);
        floating.Hide(); // que el panel no salga en la captura
        try
        {
            await CaptureRegionInternalAsync();
        }
        finally
        {
            floating.Show();
            floating.Activate();
        }
    }

    /// <summary>Crea un paso en el caso (desde el flotante); abre el prompt sobre la ventana grande.</summary>
    public void AddStepForQuick(long cpmId) => AddStepToCpm(cpmId);

    /// <summary>Renombra un paso por id (desde el flotante).</summary>
    public void RenameStepForQuick(long stepId)
    {
        var step = _steps.FirstOrDefault(s => s.Id == stepId);
        if (step is null) return;
        var prompt = new PromptWindow("QA Hub — Renombrar paso", "Nuevo nombre del paso:", step.Name) { Owner = this };
        if (prompt.ShowDialog() != true) return;
        _store.RenameStep(stepId, prompt.Value);
        Log.Info($"Renamed step #{stepId} from quick navigator.");
        LoadCpms();
        RefreshGrid();
    }

    public void ExportWordFromQuick() => ExportReport(_wordExporter, "Word");
    public void ExportPdfFromQuick() => ExportReport(_pdfExporter, "PDF");

    /// <summary>Acciones por-evidencia disparadas desde las miniaturas del flotante.</summary>
    public void OpenEvidenceLarge(long evidenceId)
    {
        if (QuickRow(evidenceId) is { } row && File.Exists(row.FilePath))
        {
            try { new LightboxWindow(row.FilePath) { Owner = this }.ShowDialog(); }
            catch (Exception ex) { Log.Error($"Quick lightbox failed for evidence #{evidenceId}.", ex); }
        }
    }

    public void CopyEvidenceImage(long evidenceId)
    {
        if (QuickRow(evidenceId) is { } row) CopyRowImage(row);
    }

    public void AnnotateEvidence(long evidenceId)
    {
        if (QuickRow(evidenceId) is { } row) AnnotateRow(row);
    }

    public void DeleteEvidence(long evidenceId)
    {
        _store.SetDeleted(evidenceId, true); // borrado lógico reversible (no toca el archivo ni la cadena)
        Log.Info($"Soft-deleted evidence #{evidenceId} from quick navigator.");
        RefreshGrid();
    }

    private EvidenceRow? QuickRow(long id) => _rows.FirstOrDefault(r => r.Id == id && !r.IsPlaceholder);

    private void QuickCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_quickWindow is { IsLoaded: true })
        {
            _quickWindow.Activate();
            return;
        }
        _quickWindow = new QuickCaptureWindow(this);
        _quickWindow.Closed += (_, _) => _quickWindow = null;
        _quickWindow.Show(); // sin modal: queda flotando encima
    }
}
