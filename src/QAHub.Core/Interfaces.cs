using QAHub.Core.Entities;

namespace QAHub.Core.Interfaces;

/// <summary>
/// Puerto de captura. La implementación vive en QAHub.Engine.
/// Devuelve PNG en memoria; el pipeline (watermark + hash + persistencia)
/// lo procesa después. Las coordenadas de región son píxeles físicos
/// relativos al origen del escritorio virtual.
/// </summary>
public interface ICaptureService
{
    /// <summary>Captura todo el escritorio virtual (multi-monitor) como PNG.</summary>
    byte[] CaptureFullScreen();

    /// <summary>Recorta una región (px físicos) de un PNG previamente capturado.</summary>
    byte[] CropRegion(byte[] sourcePng, int x, int y, int width, int height);
}

/// <summary>Estampa la banda de auditoría (usuario, máquina, fecha/hora) sobre el PNG.</summary>
public interface IWatermarkService
{
    byte[] ApplyAuditWatermark(byte[] png, DateTimeOffset timestamp, string user, string machine);
}

/// <summary>Persistencia local de sesiones y evidencia (SQLite).</summary>
public interface IEvidenceStore
{
    TestSession CreateSession(string name, string storyRef);
    TestSession? GetActiveSession();
    void UpdateSession(long sessionId, string name, string storyRef);
    void CloseSession(long sessionId);
    IReadOnlyList<TestSession> GetSessions();

    /// <summary>Crea un CPM (caso de prueba) dentro de la sesión y lo deja como activo.</summary>
    Cpm CreateCpm(long sessionId, string name);
    IReadOnlyList<Cpm> GetCpms(long sessionId);

    /// <summary>Renombra un CPM.</summary>
    void RenameCpm(long cpmId, string name);

    /// <summary>Define el resultado de prueba del CPM ("pending"|"pass"|"fail"|"blocked"|"skipped").</summary>
    void SetCpmResult(long cpmId, string result);

    /// <summary>Define la HU/referencia del CPM.</summary>
    void SetCpmStoryRef(long cpmId, string storyRef);

    /// <summary>Define a qué CPM se asignan las próximas capturas (null = sin CPM). Limpia el paso activo.</summary>
    void SetActiveCpm(long sessionId, long? cpmId);

    /// <summary>Crea un paso dentro de un CPM.</summary>
    Step CreateStep(long cpmId, string name);

    /// <summary>Renombra un paso.</summary>
    void RenameStep(long stepId, string name);

    /// <summary>Resultado de ejecución del paso ("pending"|"pass"|"fail"|"blocked"|"skipped").</summary>
    void SetStepResult(long stepId, string result);

    /// <summary>Resultado esperado del paso (suele venir de ALM).</summary>
    void SetStepExpected(long stepId, string expected);

    /// <summary>Resultado real observado al ejecutar el paso.</summary>
    void SetStepActual(long stepId, string actual);

    /// <summary>Pasos de un CPM, en orden.</summary>
    IReadOnlyList<Step> GetSteps(long cpmId);

    /// <summary>Todos los pasos de una sesión (de todos sus CPM).</summary>
    IReadOnlyList<Step> GetStepsForSession(long sessionId);

    /// <summary>Define a qué paso se asignan las próximas capturas (null = sin paso).</summary>
    void SetActiveStep(long sessionId, long? stepId);

    /// <summary>Reasigna una evidencia a otro paso (null = sin paso). No afecta el HMAC.</summary>
    void AssignEvidenceStep(long evidenceId, long? stepId);

    Evidence AddEvidence(Evidence evidence);

    /// <summary>Evidencias en orden de presentación (sort_order); por defecto oculta las eliminadas.</summary>
    IReadOnlyList<Evidence> GetEvidence(long sessionId, bool includeDeleted = false);

    void UpdateNote(long evidenceId, string note);

    /// <summary>Detalle técnico (locator/código) de la evidencia. No afecta el HMAC.</summary>
    void UpdateTechNote(long evidenceId, string techNote);

    void SetExcluded(long evidenceId, bool isExcluded);

    /// <summary>Reasigna una evidencia a otro CPM (null = general). No afecta el HMAC.</summary>
    void AssignEvidenceCpm(long evidenceId, long? cpmId);

    /// <summary>
    /// Borrado lógico reversible: oculta la evidencia y la deja fuera del
    /// reporte sin tocar registro ni archivo (la cadena HMAC sigue intacta).
    /// </summary>
    void SetDeleted(long evidenceId, bool isDeleted);

    /// <summary>Persiste el nuevo orden de presentación (ids en el orden deseado).</summary>
    void ReorderEvidence(long sessionId, IReadOnlyList<long> orderedIds);

    /// <summary>Campos configurables del reporte ("QA", "Legajo", ...), en orden.</summary>
    IReadOnlyList<SessionField> GetSessionFields(long sessionId);

    /// <summary>Reemplaza el set completo de campos del reporte de la sesión.</summary>
    void SetSessionFields(long sessionId, IReadOnlyList<SessionField> fields);

    /// <summary>
    /// Verifica el HMAC y la cadena de los registros de una sesión (no los
    /// archivos PNG; para eso está <see cref="EvidenceIntegrityVerifier"/>).
    /// </summary>
    IReadOnlyList<RecordIntegrityResult> VerifyRecordChain(long sessionId);
}

/// <summary>
/// Exportador de reporte consolidado (Word u PDF). Las evidencias se agrupan
/// en secciones por CPM; las que no tienen CPM van a una sección general.
/// </summary>
public interface IExporter
{
    /// <returns>Ruta del documento generado.</returns>
    string Export(
        TestSession session,
        IReadOnlyList<SessionField> fields,
        IReadOnlyList<Cpm> cpms,
        IReadOnlyList<Step> steps,
        IReadOnlyList<Evidence> evidence,
        string outputDirectory);
}
