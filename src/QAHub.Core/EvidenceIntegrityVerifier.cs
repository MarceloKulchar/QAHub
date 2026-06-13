using System.Security.Cryptography;
using QAHub.Core.Entities;

namespace QAHub.Core;

public enum EvidenceIntegrityStatus
{
    Ok,
    MissingFile,
    HashMismatch,
    Error
}

public sealed record EvidenceIntegrityResult(
    EvidenceIntegrityStatus Status,
    string ExpectedSha256,
    string? ActualSha256,
    string Message)
{
    public bool IsValid => Status == EvidenceIntegrityStatus.Ok;
}

public static class EvidenceIntegrityVerifier
{
    public static EvidenceIntegrityResult Verify(Evidence evidence)
    {
        try
        {
            if (!File.Exists(evidence.FilePath))
            {
                return new EvidenceIntegrityResult(
                    EvidenceIntegrityStatus.MissingFile,
                    evidence.Sha256,
                    null,
                    "Archivo no encontrado");
            }

            using var stream = File.OpenRead(evidence.FilePath);
            string actual = Convert.ToHexString(SHA256.HashData(stream));
            bool matches = string.Equals(actual, evidence.Sha256, StringComparison.OrdinalIgnoreCase);

            return matches
                ? new EvidenceIntegrityResult(EvidenceIntegrityStatus.Ok, evidence.Sha256, actual, "OK")
                : new EvidenceIntegrityResult(EvidenceIntegrityStatus.HashMismatch, evidence.Sha256, actual, "Hash alterado");
        }
        catch (Exception ex)
        {
            return new EvidenceIntegrityResult(
                EvidenceIntegrityStatus.Error,
                evidence.Sha256,
                null,
                ex.Message);
        }
    }
}

