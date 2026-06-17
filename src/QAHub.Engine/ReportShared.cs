using System.Text.Json;
using System.Text.Json.Serialization;
using QAHub.Core;
using QAHub.Core.Entities;

namespace QAHub.Engine;

/// <summary>Sub-sección de un paso dentro de un CPM (Title null = evidencias sin paso). <c>Step</c> trae resultado/esperado/real.</summary>
internal sealed record StepSection(string? Title, IReadOnlyList<Evidence> Items, Step? Step = null);

/// <summary>Sección de un CPM, con sus pasos. <c>Cpm</c> es null para la sección general.</summary>
internal sealed record CpmSection(string Title, IReadOnlyList<StepSection> Steps, Cpm? Cpm)
{
    public int TotalItems => Steps.Sum(s => s.Items.Count);
}

/// <summary>
/// Agrupa evidencias incluidas en secciones por CPM (en orden de creación) y,
/// dentro de cada CPM, por paso (en orden de creación), más una sub-sección
/// final sin paso. Hay una sección "Evidencias generales" para las que no
/// tienen CPM. Los CPM/pasos sin evidencia igual aparecen (visibilizan lo que
/// quedó sin evidenciar). Lo usan ambos exportadores para que Word y PDF tengan
/// exactamente la misma estructura.
/// </summary>
internal static class EvidenceGrouping
{
    public const string GeneralTitle = "Evidencias generales";

    public static IReadOnlyList<CpmSection> Build(
        IReadOnlyList<Cpm> cpms, IReadOnlyList<Step> steps, IReadOnlyList<Evidence> includedEvidence)
    {
        var sections = new List<CpmSection>();

        foreach (var cpm in cpms)
        {
            var inCpm = includedEvidence.Where(ev => ev.CpmId == cpm.Id).ToList();
            sections.Add(new CpmSection($"CPM: {cpm.Name}", BuildSteps(cpm.Id, steps, inCpm), cpm));
        }

        var general = includedEvidence
            .Where(ev => ev.CpmId is null || cpms.All(c => c.Id != ev.CpmId))
            .ToList();
        if (general.Count > 0 || cpms.Count == 0)
            sections.Add(new CpmSection(GeneralTitle, new[] { new StepSection(null, general) }, null));

        return sections;
    }

    /// <summary>Etiqueta de resultado de prueba legible (ISTQB) a partir del valor guardado.</summary>
    public static string ResultLabel(string? result) => result switch
    {
        "pass" => "Pass",
        "fail" => "Fail",
        "blocked" => "Blocked",
        "skipped" => "Skipped",
        _ => "Pending"
    };

    private static IReadOnlyList<StepSection> BuildSteps(
        long cpmId, IReadOnlyList<Step> steps, IReadOnlyList<Evidence> cpmEvidence)
    {
        var cpmSteps = steps.Where(s => s.CpmId == cpmId).ToList();
        var result = new List<StepSection>();

        foreach (var step in cpmSteps)
            result.Add(new StepSection($"Paso: {step.Name}",
                cpmEvidence.Where(ev => ev.StepId == step.Id).ToList(), step));

        var noStep = cpmEvidence
            .Where(ev => ev.StepId is null || cpmSteps.All(s => s.Id != ev.StepId))
            .ToList();
        // Solo agregamos la sub-sección "sin paso" si hace falta (hay evidencia
        // sin paso, o el CPM no tiene pasos definidos).
        if (noStep.Count > 0 || cpmSteps.Count == 0)
            result.Add(new StepSection(cpmSteps.Count == 0 ? null : "Sin paso", noStep));

        return result;
    }
}

/// <summary>
/// Manifest JSON de auditoría que acompaña a cada reporte exportado
/// (Word o PDF). Contiene la verificación de integridad al momento de
/// exportar, los HMAC de la cadena de registros y la estructura de CPMs.
/// </summary>
internal static class EvidenceManifestWriter
{
    public static void Write(
        TestSession session,
        IReadOnlyList<SessionField> fields,
        IReadOnlyList<Cpm> cpms,
        IReadOnlyList<Step> steps,
        IReadOnlyList<Evidence> allEvidence,
        IReadOnlyList<Evidence> includedEvidence,
        string reportPath)
    {
        string manifestPath = Path.Combine(
            Path.GetDirectoryName(reportPath)!,
            Path.GetFileNameWithoutExtension(reportPath) + ".manifest.json");

        var manifest = new
        {
            schema = "QAHub.EvidenceManifest.v7",
            generated_at = DateTimeOffset.Now,
            report_file = Path.GetFileName(reportPath),
            total_evidence = allEvidence.Count,
            included_evidence = includedEvidence.Count,
            excluded_evidence = allEvidence.Count(ev => ev.IsExcluded),
            deleted_evidence = allEvidence.Count(ev => ev.IsDeleted),
            session = new
            {
                session.Id,
                session.Name,
                session.StoryRef,
                session.CreatedAt,
                session.ClosedAt
            },
            session_fields = fields.Select(f => new { f.Name, f.Value }),
            cpms = cpms.Select(c => new
            {
                c.Id,
                c.Name,
                c.CreatedAt,
                story_ref = c.StoryRef,
                result = EvidenceGrouping.ResultLabel(c.Result),
                evidence_count = allEvidence.Count(ev => ev.CpmId == c.Id)
            }),
            result_summary = new
            {
                pass = cpms.Count(c => c.Result == "pass"),
                fail = cpms.Count(c => c.Result == "fail"),
                blocked = cpms.Count(c => c.Result == "blocked"),
                skipped = cpms.Count(c => c.Result == "skipped"),
                pending = cpms.Count(c => c.Result is null or "pending" or "")
            },
            steps = steps.Select(s => new
            {
                s.Id,
                s.CpmId,
                s.Name,
                result = EvidenceGrouping.ResultLabel(s.Result),
                expected = s.Expected,
                actual = s.Actual,
                evidence_count = allEvidence.Count(ev => ev.StepId == s.Id)
            }),
            evidence = allEvidence.Select((ev, i) =>
            {
                var integrity = EvidenceIntegrityVerifier.Verify(ev);
                return new
                {
                    index = i + 1,
                    ev.Id,
                    ev.SessionId,
                    cpm_id = ev.CpmId,
                    step_id = ev.StepId,
                    ev.FilePath,
                    ev.Sha256,
                    ev.CapturedAt,
                    ev.UserName,
                    ev.MachineName,
                    ev.CaptureKind,
                    ev.IsExcluded,
                    is_deleted = ev.IsDeleted,
                    sort_order = ev.SortOrder,
                    ev.SourceEvidenceId,
                    ev.RevisionKind,
                    ev.Note,
                    tech_note = ev.TechNote,
                    region = ev.RegionX is null ? null : new
                    {
                        x = ev.RegionX,
                        y = ev.RegionY,
                        width = ev.RegionWidth,
                        height = ev.RegionHeight
                    },
                    // HMACs almacenados de la cadena de registros: un auditor con
                    // acceso a la clave puede re-verificarlos fuera de línea.
                    record_chain = new
                    {
                        prev_record_hmac = ev.PrevRecordHmac,
                        record_hmac = ev.RecordHmac
                    },
                    integrity = new
                    {
                        integrity.Status,
                        integrity.ExpectedSha256,
                        integrity.ActualSha256,
                        integrity.Message
                    }
                };
            })
        };

        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, options));
    }
}
