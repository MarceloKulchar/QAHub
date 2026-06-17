namespace QAHub.Core.Entities;

/// <summary>
/// Sesión de prueba: agrupa la evidencia capturada durante la ejecución
/// de un ciclo de pruebas. En fases futuras se vinculará a una HU/Run de ALM.
/// </summary>
public sealed class TestSession
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Referencia libre a la HU (en el Pilar 3 será el ID real de ALM).</summary>
    public string StoryRef { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>CPM al que se asignan las nuevas capturas; null = sin CPM (evidencias generales).</summary>
    public long? ActiveCpmId { get; set; }

    /// <summary>Paso (dentro del CPM activo) al que se asignan las nuevas capturas; null = sin paso.</summary>
    public long? ActiveStepId { get; set; }

    public bool IsActive => ClosedAt is null;
}

/// <summary>
/// Caso de prueba (CPM) dentro de una sesión. Agrupa evidencias para que el
/// reporte consolidado salga seccionado por CPM en un solo Word/PDF.
/// </summary>
public sealed class Cpm
{
    public long Id { get; set; }
    public long SessionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Referencia a la HU/requerimiento de ESTE caso (trazabilidad ISTQB).</summary>
    public string StoryRef { get; set; } = string.Empty;

    /// <summary>Resultado de la prueba: "pending" | "pass" | "fail" | "blocked" | "skipped".</summary>
    public string Result { get; set; } = "pending";
}

/// <summary>
/// Paso de prueba dentro de un CPM. Sub-agrupa la evidencia (p. ej. "Paso 1:
/// login"); en el reporte cada CPM se secciona por paso.
/// </summary>
public sealed class Step
{
    public long Id { get; set; }
    public long CpmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public long SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Resultado de ejecución del paso: "pending" | "pass" | "fail" | "blocked" | "skipped" (ISTQB / ALM).</summary>
    public string Result { get; set; } = "pending";

    /// <summary>Resultado esperado del paso (suele venir de ALM "Expected Result"). Sale en el reporte.</summary>
    public string Expected { get; set; } = string.Empty;

    /// <summary>Resultado real observado al ejecutar el paso (lo carga el tester). Sale en el reporte.</summary>
    public string Actual { get; set; } = string.Empty;
}

/// <summary>
/// Una pieza de evidencia (captura de pantalla) con su cadena de integridad:
/// archivo -> hash SHA-256 -> registro auditado en SQLite.
/// </summary>
public sealed class Evidence
{
    public long Id { get; set; }
    public long SessionId { get; set; }

    /// <summary>Ruta absoluta del PNG final (ya con marca de agua).</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>SHA-256 (hex) del archivo final. Argumento de integridad ante auditoría.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public DateTimeOffset CapturedAt { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string MachineName { get; set; } = string.Empty;

    /// <summary>Descripción opcional que el tester puede agregar (sale en el reporte).</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>
    /// Detalle técnico opcional (locator XPath/CSS, fragmento de código que falló)
    /// para vincular la evidencia con la automatización. Mutable, fuera del HMAC.
    /// </summary>
    public string TechNote { get; set; } = string.Empty;

    /// <summary>Tipo de captura: "full" | "region".</summary>
    public string CaptureKind { get; set; } = "full";

    /// <summary>Indica si la evidencia queda fuera del reporte sin borrar el archivo ni el registro.</summary>
    public bool IsExcluded { get; set; }

    /// <summary>Evidencia de origen cuando esta pieza es una recaptura o una copia anotada.</summary>
    public long? SourceEvidenceId { get; set; }

    /// <summary>Tipo de revisión: "capture" | "recapture" | "annotation".</summary>
    public string RevisionKind { get; set; } = "capture";

    /// <summary>
    /// Coordenadas de la región capturada, en píxeles físicos del escritorio
    /// virtual congelado. Null en capturas de pantalla completa. Permiten
    /// recapturar automáticamente la misma región exacta.
    /// </summary>
    public int? RegionX { get; set; }
    public int? RegionY { get; set; }
    public int? RegionWidth { get; set; }
    public int? RegionHeight { get; set; }

    /// <summary>
    /// CPM al que pertenece la evidencia; null = general. Reasignable por el
    /// tester, por eso queda fuera del HMAC (igual que la nota y la exclusión)
    /// y trazado en el manifest.
    /// </summary>
    public long? CpmId { get; set; }

    /// <summary>Paso (dentro del CPM) al que pertenece; null = sin paso. Mutable, fuera del HMAC.</summary>
    public long? StepId { get; set; }

    /// <summary>
    /// Posición de presentación dentro de la sesión (reordenable por el tester
    /// arrastrando filas). Mutable: fuera del HMAC, como la nota.
    /// </summary>
    public long SortOrder { get; set; }

    /// <summary>
    /// Borrado lógico: la evidencia se oculta y queda fuera del reporte, pero
    /// el registro y el archivo se conservan (la cadena HMAC queda intacta y
    /// el manifest la traza). Nunca se hace DELETE físico desde la app.
    /// </summary>
    public bool IsDeleted { get; set; }

    /// <summary>HMAC del registro anterior de la sesión en la cadena de integridad ('' si es el primero).</summary>
    public string PrevRecordHmac { get; set; } = string.Empty;

    /// <summary>HMAC-SHA256 de este registro ('' si fue creado antes de la cadena o sin clave disponible).</summary>
    public string RecordHmac { get; set; } = string.Empty;
}

/// <summary>
/// Campo configurable del reporte (p. ej. "QA", "Legajo", "Ambiente"). Se
/// imprimen en la carátula del Word/PDF y quedan trazados en el manifest.
/// </summary>
public sealed record SessionField(string Name, string Value);
