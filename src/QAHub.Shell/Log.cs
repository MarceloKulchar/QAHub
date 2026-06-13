using System.IO;
using QAHub.Core;

namespace QAHub.Shell;

internal static class Log
{
    private static readonly object Sync = new();

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            AppPaths.EnsureCreated();
            string path = Path.Combine(AppPaths.LogsRoot, $"qahub-{DateTime.Now:yyyyMMdd}.log");
            string line = $"{DateTimeOffset.Now:O} [{level}] {message}";
            if (exception is not null)
                line += Environment.NewLine + exception;

            lock (Sync)
            {
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never interrupt capture or startup.
        }
    }
}
