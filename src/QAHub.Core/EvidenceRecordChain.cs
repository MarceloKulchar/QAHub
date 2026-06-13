using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QAHub.Core.Entities;

namespace QAHub.Core;

public enum RecordIntegrityStatus
{
    Ok,
    Unsigned,
    RecordTampered,
    ChainBroken
}

public sealed record RecordIntegrityResult(
    long EvidenceId,
    RecordIntegrityStatus Status,
    string Message)
{
    public bool IsValid => Status == RecordIntegrityStatus.Ok;
}

/// <summary>
/// Firma cada registro de evidencia con HMAC-SHA256 (clave local protegida con
/// DPAPI en el Shell) y lo encadena al registro anterior de su sesión. Esto
/// extiende la cadena de integridad al propio SQLite: editar un registro con
/// un editor de SQLite invalida su HMAC, y borrar un registro intermedio rompe
/// la cadena del registro siguiente.
///
/// El HMAC cubre solo los campos inmutables de la evidencia. Quedan fuera
/// `note` e `is_excluded`, que son editables por diseño y ya quedan trazados
/// en el manifest de exportación.
///
/// Limitación documentada: borrar el ÚLTIMO registro de una sesión no es
/// detectable solo con la cadena (no hay registro posterior que lo referencie).
/// </summary>
public static class EvidenceRecordChain
{
    // Separador de campos: el separador de unidad ASCII no puede aparecer en
    // rutas, hashes hex ni nombres de usuario/máquina de Windows.
    private const char Separator = '\u001F';

    public const string PayloadVersion = "QAHub.RecordHmac.v1";

    public static string ComputeHmac(Evidence e, string prevRecordHmac, byte[] key)
    {
        string payload = string.Join(Separator,
            PayloadVersion,
            e.Id.ToString(CultureInfo.InvariantCulture),
            e.SessionId.ToString(CultureInfo.InvariantCulture),
            e.FilePath,
            e.Sha256,
            e.CapturedAt.ToString("O", CultureInfo.InvariantCulture),
            e.UserName,
            e.MachineName,
            e.CaptureKind,
            e.SourceEvidenceId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            e.RevisionKind,
            e.RegionX?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            e.RegionY?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            e.RegionWidth?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            e.RegionHeight?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            prevRecordHmac);

        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(payload)));
    }

    /// <summary>
    /// Verifica la cadena de una sesión. <paramref name="orderedEvidence"/>
    /// debe venir en orden de inserción (id ascendente), tal como lo devuelve
    /// <see cref="Interfaces.IEvidenceStore.GetEvidence"/>.
    /// </summary>
    public static IReadOnlyList<RecordIntegrityResult> VerifyChain(
        IReadOnlyList<Evidence> orderedEvidence, byte[] key)
    {
        var results = new List<RecordIntegrityResult>(orderedEvidence.Count);
        string expectedPrev = string.Empty;

        foreach (var e in orderedEvidence)
        {
            if (string.IsNullOrEmpty(e.RecordHmac))
            {
                results.Add(new(e.Id, RecordIntegrityStatus.Unsigned,
                    "Registro sin firma (creado antes de la cadena de integridad)"));
            }
            else if (!string.Equals(e.PrevRecordHmac, expectedPrev, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new(e.Id, RecordIntegrityStatus.ChainBroken,
                    "Cadena rota: falta o cambió un registro anterior de la sesión"));
            }
            else if (!string.Equals(ComputeHmac(e, e.PrevRecordHmac, key), e.RecordHmac, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new(e.Id, RecordIntegrityStatus.RecordTampered,
                    "HMAC inválido: el registro fue modificado en la base"));
            }
            else
            {
                results.Add(new(e.Id, RecordIntegrityStatus.Ok, "OK"));
            }

            expectedPrev = e.RecordHmac;
        }

        return results;
    }
}
