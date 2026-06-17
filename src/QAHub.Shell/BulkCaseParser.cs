namespace QAHub.Shell;

/// <summary>
/// Un caso (CPM) con sus pasos y, opcional, una referencia (HU/ALM) y el
/// resultado esperado de cada paso (lista paralela a <see cref="Steps"/>, de ALM).
/// </summary>
public sealed record BulkCase(
    string Name,
    IReadOnlyList<string> Steps,
    string? Reference = null,
    IReadOnlyList<string>? StepExpected = null);

/// <summary>
/// Convierte una lista de texto en casos + pasos para crearlos de un saque.
/// Regla: una línea SIN sangría (y sin viñeta) es un caso nuevo; una línea con
/// sangría inicial o que empieza con viñeta (-, *, •, ·) es un paso del último
/// caso. Las líneas vacías se ignoran. Se quita un eventual prefijo "Paso N:".
/// </summary>
public static class BulkCaseParser
{
    private static readonly char[] Bullets = { '-', '*', '•', '·', '–', '—' };

    public static IReadOnlyList<BulkCase> Parse(string? text)
    {
        var cases = new List<(string Name, List<string> Steps)>();
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<BulkCase>();

        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            bool indented = char.IsWhiteSpace(raw[0]);
            string trimmed = raw.Trim();
            bool bulleted = Bullets.Contains(trimmed[0]);
            bool isStep = (indented || bulleted) && cases.Count > 0;

            if (isStep)
            {
                string step = StripBullet(trimmed);
                step = StripStepPrefix(step);
                if (step.Length > 0) cases[^1].Steps.Add(step);
            }
            else
            {
                cases.Add((StripBullet(trimmed), new List<string>()));
            }
        }

        return cases.Select(c => new BulkCase(c.Name, c.Steps)).ToList();
    }

    private static string StripBullet(string s)
    {
        if (s.Length > 0 && Bullets.Contains(s[0]))
            s = s[1..].TrimStart();
        return s;
    }

    /// <summary>Quita un prefijo tipo "Paso 3:" o "Paso 3 -" si está presente.</summary>
    private static string StripStepPrefix(string s)
    {
        const string word = "paso";
        if (!s.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return s;

        int i = word.Length;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        int digitsStart = i;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        if (i == digitsStart) return s; // "paso" sin número: no es un prefijo

        while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] is ':' or '-' or '.' or ')')) i++;
        return i < s.Length ? s[i..] : s;
    }
}
