namespace QAHub.Core;

/// <summary>
/// Rutas de la aplicación. Todo vive bajo %LOCALAPPDATA%\QAHub para no requerir
/// elevación ni escribir fuera del perfil del usuario (requisito de entornos bancarios).
/// </summary>
public static class AppPaths
{
    public static string Root =>
        Environment.GetEnvironmentVariable("QAHUB_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QAHub");

    public static string Database => Path.Combine(Root, "qahub.db");

    public static string ConfigFile => Path.Combine(Root, "config.json");

    /// <summary>Clave HMAC de la cadena de registros, protegida en reposo con DPAPI.</summary>
    public static string IntegrityKeyFile => Path.Combine(Root, "integrity.key");

    public static string SessionsRoot => Path.Combine(Root, "sessions");

    public static string LogsRoot => Path.Combine(Root, "logs");

    public static string SessionFolder(long sessionId) =>
        Path.Combine(SessionsRoot, $"session_{sessionId:D6}");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SessionsRoot);
        Directory.CreateDirectory(LogsRoot);
    }
}
