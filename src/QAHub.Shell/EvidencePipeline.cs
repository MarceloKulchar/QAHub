using System.IO;
using System.Security.Cryptography;
using QAHub.Core;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;

namespace QAHub.Shell;

/// <summary>
/// Orquestador del Pilar 1: ejecuta la cadena
///   PNG crudo -> watermark de auditoría -> SHA-256 -> archivo -> registro SQLite.
/// Si no hay sesión activa, crea una automáticamente para no interrumpir jamás
/// el flujo del tester (principio de "Motor Ciego").
/// </summary>
public sealed class EvidencePipeline
{
    private readonly IEvidenceStore _store;
    private readonly IWatermarkService _watermark;

    public EvidencePipeline(IEvidenceStore store, IWatermarkService watermark)
    {
        _store = store;
        _watermark = watermark;
    }

    public TestSession EnsureActiveSession()
    {
        return _store.GetActiveSession()
               ?? _store.CreateSession($"Sesion_{DateTime.Now:yyyyMMdd_HHmmss}", string.Empty);
    }

    public Evidence Process(
        byte[] rawPng,
        string captureKind,
        string note = "",
        long? sourceEvidenceId = null,
        string revisionKind = "capture",
        (int X, int Y, int Width, int Height)? region = null,
        long? cpmId = null,
        long? stepId = null)
    {
        var session = EnsureActiveSession();
        var timestamp = DateTimeOffset.Now;

        string domain = Environment.UserDomainName;
        string user = string.IsNullOrEmpty(domain)
            ? Environment.UserName
            : $"{domain}\\{Environment.UserName}";
        string machine = Environment.MachineName;

        // 1. Watermark destructivo sobre el píxel.
        byte[] finalPng = _watermark.ApplyAuditWatermark(rawPng, timestamp, user, machine);

        return PersistFinalImage(finalPng, session, timestamp, user, machine, captureKind, note, sourceEvidenceId, revisionKind, region, cpmId, stepId);
    }

    public Evidence RegisterFinalImage(
        byte[] finalPng,
        string captureKind,
        string note = "",
        long? sourceEvidenceId = null,
        string revisionKind = "annotation",
        (int X, int Y, int Width, int Height)? region = null,
        long? cpmId = null,
        long? stepId = null)
    {
        var session = EnsureActiveSession();
        var timestamp = DateTimeOffset.Now;

        string domain = Environment.UserDomainName;
        string user = string.IsNullOrEmpty(domain)
            ? Environment.UserName
            : $"{domain}\\{Environment.UserName}";
        string machine = Environment.MachineName;

        return PersistFinalImage(finalPng, session, timestamp, user, machine, captureKind, note, sourceEvidenceId, revisionKind, region, cpmId, stepId);
    }

    private Evidence PersistFinalImage(
        byte[] finalPng,
        TestSession session,
        DateTimeOffset timestamp,
        string user,
        string machine,
        string captureKind,
        string note,
        long? sourceEvidenceId,
        string revisionKind,
        (int X, int Y, int Width, int Height)? region,
        long? cpmId,
        long? stepId)
    {
        // 2. Hash del archivo FINAL (la imagen marcada/anotada es la evidencia oficial).
        string sha256 = Convert.ToHexString(SHA256.HashData(finalPng));

        // 3. Persistencia en la carpeta de la sesión.
        string folder = AppPaths.SessionFolder(session.Id);
        Directory.CreateDirectory(folder);
        string uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        string fileName = $"evidence_{timestamp:yyyyMMdd_HHmmss_fff}_{captureKind}_{revisionKind}_{uniqueSuffix}.png";
        string filePath = Path.Combine(folder, fileName);
        string tempPath = filePath + ".tmp";

        File.WriteAllBytes(tempPath, finalPng);
        File.Move(tempPath, filePath);

        try
        {
            // 4. Registro auditado. Si falla, no dejamos el PNG final como evidencia huérfana.
            return _store.AddEvidence(new Evidence
            {
                SessionId = session.Id,
                FilePath = filePath,
                Sha256 = sha256,
                CapturedAt = timestamp,
                UserName = user,
                MachineName = machine,
                Note = note,
                CaptureKind = captureKind,
                SourceEvidenceId = sourceEvidenceId,
                RevisionKind = revisionKind,
                RegionX = region?.X,
                RegionY = region?.Y,
                RegionWidth = region?.Width,
                RegionHeight = region?.Height,
                // Sin CPM explícito (recaptura/anotación heredan el del origen),
                // la captura cae en el CPM activo de la sesión.
                CpmId = cpmId ?? session.ActiveCpmId,
                // El paso activo solo aplica si la captura también cae en el CPM
                // activo; con CPM explícito, el paso debe venir explícito (o null).
                StepId = stepId ?? (cpmId is null ? session.ActiveStepId : null)
            });
        }
        catch
        {
            TryDelete(filePath);
            throw;
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Cleanup defensivo: la excepción original del pipeline es más importante.
        }
    }
}
