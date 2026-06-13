using System.IO;
using System.Security.Cryptography;
using QAHub.Core;

namespace QAHub.Shell;

/// <summary>
/// Clave HMAC de 256 bits para la cadena de integridad de registros
/// (<see cref="EvidenceRecordChain"/>), protegida en reposo con DPAPI en
/// alcance de usuario actual: la misma identidad de Windows que captura la
/// evidencia, sin secretos en texto plano y sin elevación. Un editor local de
/// SQLite no puede recalcular HMACs válidos sin ejecutar código bajo la sesión
/// del usuario.
/// </summary>
public static class DpapiIntegrityKey
{
    private static readonly byte[] Entropy = "QAHub.IntegrityKey.v1"u8.ToArray();

    public static byte[] GetOrCreate()
    {
        string path = AppPaths.IntegrityKeyFile;
        if (File.Exists(path))
        {
            try
            {
                return ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            }
            catch (CryptographicException ex)
            {
                // Clave ilegible (perfil restaurado o archivo copiado de otro
                // usuario). Se conserva para peritaje y se genera una nueva;
                // los registros firmados con la clave anterior pasarán a
                // reportarse como no verificables.
                string quarantine = path + $".invalid_{DateTime.Now:yyyyMMdd_HHmmss}";
                File.Move(path, quarantine, overwrite: true);
                Log.Error($"Integrity key unreadable; quarantined as {quarantine}.", ex);
            }
        }

        byte[] key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser));
        Log.Info("New integrity key generated and protected with DPAPI (current user).");
        return key;
    }
}
