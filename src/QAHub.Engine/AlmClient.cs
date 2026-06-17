using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QAHub.Engine;

/// <summary>Un paso tal como lo devuelve fetch_test (id, orden, nombre, descripción, esperado).</summary>
public sealed record AlmStep(string Id, int Order, string Name, string Description, string Expected);

/// <summary>Un test de ALM leído por Test ID (sus design steps).</summary>
public sealed record AlmTest(string TestId, IReadOnlyList<AlmStep> Steps);

/// <summary>
/// Parser puro (testeable, sin proceso) de la salida JSON de <c>fetch_test</c>.
/// El JSON usa kebab-case ("step-order", "parent-id") y números como string.
/// </summary>
public static class AlmTestParser
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static AlmTest Parse(string json)
    {
        var resp = JsonSerializer.Deserialize<FetchResponse>(json, Options)
            ?? throw new InvalidDataException("Respuesta vacía de fetch_test.");
        if (!resp.Success)
            throw new InvalidDataException(resp.Message ?? "fetch_test devolvió un error.");

        var steps = (resp.Steps ?? new List<StepDto>())
            .Select(s => new AlmStep(
                s.Id ?? string.Empty,
                int.TryParse(s.Order, out int o) ? o : 0,
                (s.Name ?? string.Empty).Trim(),
                (s.Description ?? string.Empty).Trim(),
                (s.Expected ?? string.Empty).Trim()))
            .OrderBy(s => s.Order)
            .ToList();

        return new AlmTest(resp.TestId ?? string.Empty, steps);
    }

    /// <summary>Mapea un test de ALM al modelo de importación de QAHub (mismo flujo que el Excel).</summary>
    public static ImportedCase ToImportedCase(AlmTest test)
    {
        // fetch_test no devuelve el nombre del caso: usamos "ALM <id>" y el Test ID como referencia/HU.
        var steps = test.Steps
            .Select(s => new ImportedStep(s.Description.Length > 0 ? s.Description : s.Name, s.Expected))
            .ToList();
        return new ImportedCase($"ALM {test.TestId}", steps, $"ALM {test.TestId}");
    }

    private sealed class FetchResponse
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("test_id")] public string? TestId { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
        [JsonPropertyName("steps")] public List<StepDto>? Steps { get; set; }
    }

    private sealed class StepDto
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("step-order")] public string? Order { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("expected")] public string? Expected { get; set; }
    }
}

/// <summary>
/// Puente con ALM: invoca las utilidades de línea de comando ya validadas por el
/// equipo (fetch_test / update_test). Ellas resuelven red + sesión/credenciales,
/// así QAHub NO guarda credenciales de ALM. Imprimen JSON a stdout (exit 0 = ok).
/// </summary>
public sealed class AlmClient
{
    private readonly string _toolsDir;

    /// <param name="toolsDirectory">Carpeta donde están fetch_test_*.exe / update_test_*.exe (vacío = junto al ejecutable).</param>
    public AlmClient(string toolsDirectory = "")
    {
        _toolsDir = string.IsNullOrWhiteSpace(toolsDirectory) ? AppContext.BaseDirectory : toolsDirectory;
    }

    /// <summary>Lee un test de ALM por Test ID (corre fetch_test y parsea su salida).</summary>
    public AlmTest FetchTest(string testId)
    {
        string stdout = Run(FindTool("fetch_test"), testId.Trim());
        return AlmTestParser.Parse(stdout);
    }

    /// <summary>Lee un test y lo mapea al modelo de importación de QAHub.</summary>
    public ImportedCase ImportTest(string testId) => AlmTestParser.ToImportedCase(FetchTest(testId));

    /// <summary>Aplica un update de design steps (JSON con el esquema de update_test). Devuelve el stdout.</summary>
    public string RunUpdate(string updatesJson)
    {
        string file = Path.Combine(Path.GetTempPath(), $"qahub_alm_update_{Guid.NewGuid():N}.json");
        File.WriteAllText(file, updatesJson);
        try { return Run(FindTool("update_test"), $"\"{file}\""); }
        finally { try { File.Delete(file); } catch { /* best effort */ } }
    }

    private static string Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"No se pudo iniciar {Path.GetFileName(exe)}.");
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(30000))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException($"{Path.GetFileName(exe)} no respondió a tiempo.");
        }
        if (p.ExitCode != 0)
            throw new InvalidOperationException(
                $"{Path.GetFileName(exe)} devolvió error (exit {p.ExitCode}).\n{stdout}\n{stderr}".Trim());
        return stdout;
    }

    private string FindTool(string prefix)
    {
        // Acepta nombres versionados: fetch_test_v1.0.0.exe, etc.
        var match = Directory.EnumerateFiles(_toolsDir, prefix + "*.exe").FirstOrDefault();
        return match ?? throw new FileNotFoundException(
            $"No se encontró {prefix}*.exe en \"{_toolsDir}\". Configurá la carpeta de utilidades de ALM en Configuración.");
    }
}
