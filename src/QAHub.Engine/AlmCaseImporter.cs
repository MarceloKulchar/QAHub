using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace QAHub.Engine;

/// <summary>
/// Un caso de prueba importado desde ALM, con sus pasos en orden y una
/// referencia armada con la metadata de ALM (Test ID, Prioridad, Tipo, Estado)
/// que se carga como "HU / Referencia" del CPM y sale en el reporte.
/// </summary>
/// <summary>Un paso importado: nombre (acción) + resultado esperado de ALM.</summary>
public sealed record ImportedStep(string Name, string Expected);

public sealed record ImportedCase(string Name, IReadOnlyList<ImportedStep> Steps, string Reference);

/// <summary>
/// Importa casos de prueba desde un export de ALM/Quality Center en Excel (.xlsx).
/// Reconoce las columnas por nombre de encabezado: "Nombre Test" = caso;
/// "Description (Design Steps)" / "Step Name (Design Steps)" = pasos; y arma una
/// referencia con "Test ID", "Prioridad", "Tipo" y "Estado". Cada fila con
/// "Nombre Test" cargado abre un caso nuevo; las siguientes son pasos del caso.
/// Usa el mismo Open XML SDK que el exportador (sin dependencias nuevas).
/// </summary>
public static class AlmCaseImporter
{
    public static IReadOnlyList<ImportedCase> Parse(string xlsxPath)
    {
        using var stream = File.OpenRead(xlsxPath);
        return Parse(stream);
    }

    public static IReadOnlyList<ImportedCase> Parse(Stream xlsx)
    {
        using var doc = SpreadsheetDocument.Open(xlsx, false);
        var wb = doc.WorkbookPart ?? throw new InvalidDataException("El Excel no tiene contenido.");
        var sst = wb.SharedStringTablePart?.SharedStringTable;
        var sheet = wb.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault()
            ?? throw new InvalidDataException("El Excel no tiene hojas.");
        var ws = ((WorksheetPart)wb.GetPartById(sheet.Id!)).Worksheet;
        var rows = ws.GetFirstChild<SheetData>()?.Elements<Row>().ToList() ?? new List<Row>();
        if (rows.Count < 2) return Array.Empty<ImportedCase>();

        var header = RowByColumn(rows[0], sst); // letra de columna -> texto del encabezado
        string? colCase = FindContains(header, "nombre test");
        string? colDesc = FindContains(header, "description (design");
        string? colStep = FindContains(header, "step name");
        string? colExpected = FindContains(header, "expected result");
        string? colTestId = FindContains(header, "test id");
        string? colPrio = FindContains(header, "prioridad");
        string? colTipo = FindExact(header, "tipo");
        string? colEstado = FindExact(header, "estado");
        if (colCase is null)
            throw new InvalidDataException(
                "No se encontró la columna \"Nombre Test\". ¿Es un export de casos de ALM?");

        var cases = new List<(string Name, List<ImportedStep> Steps, string Reference)>();
        foreach (var row in rows.Skip(1))
        {
            var cells = RowByColumn(row, sst);

            string caseName = Get(cells, colCase).Trim();
            if (caseName.Length > 0)
                cases.Add((caseName, new List<ImportedStep>(), BuildReference(cells, colTestId, colPrio, colTipo, colEstado)));

            if (cases.Count == 0) continue; // pasos antes del primer caso: se ignoran

            string desc = colDesc is null ? "" : Get(cells, colDesc).Trim();
            string stepName = colStep is null ? "" : Get(cells, colStep).Trim();
            string expected = colExpected is null ? "" : Get(cells, colExpected).Trim();
            string step = desc.Length > 0 ? desc : stepName; // la descripción es la acción real
            if (step.Length > 0) cases[^1].Steps.Add(new ImportedStep(step, expected));
        }

        return cases.Select(c => new ImportedCase(c.Name, c.Steps, c.Reference)).ToList();
    }

    /// <summary>Arma la referencia del caso con la metadata de ALM disponible.</summary>
    private static string BuildReference(
        IReadOnlyDictionary<string, string> cells, string? colTestId, string? colPrio, string? colTipo, string? colEstado)
    {
        var parts = new List<string>();
        string id = Get(cells, colTestId).Trim();
        if (id.Length > 0) parts.Add($"ALM {id}");
        Add(parts, "Prioridad", Get(cells, colPrio));
        Add(parts, "Tipo", Get(cells, colTipo));
        Add(parts, "Estado", Get(cells, colEstado));
        return string.Join("  ·  ", parts);

        static void Add(List<string> parts, string label, string value)
        {
            value = value.Trim();
            if (value.Length > 0) parts.Add($"{label}: {value}");
        }
    }

    private static string? FindContains(IReadOnlyDictionary<string, string> header, string contains)
    {
        foreach (var kv in header)
            if (kv.Value.Trim().Contains(contains, StringComparison.OrdinalIgnoreCase))
                return kv.Key;
        return null;
    }

    private static string? FindExact(IReadOnlyDictionary<string, string> header, string name)
    {
        foreach (var kv in header)
            if (kv.Value.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                return kv.Key;
        return null;
    }

    private static string Get(IReadOnlyDictionary<string, string> cells, string? col) =>
        col is not null && cells.TryGetValue(col, out var v) ? v : string.Empty;

    /// <summary>Mapa letra-de-columna → texto de la celda para una fila.</summary>
    private static Dictionary<string, string> RowByColumn(Row row, SharedStringTable? sst)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in row.Elements<Cell>())
        {
            string col = ColumnLetters(cell.CellReference?.Value ?? string.Empty);
            if (col.Length > 0) map[col] = CellText(cell, sst);
        }
        return map;
    }

    private static string CellText(Cell cell, SharedStringTable? sst)
    {
        if (cell.DataType?.Value == CellValues.SharedString)
        {
            if (cell.CellValue is null || sst is null) return string.Empty;
            return int.TryParse(cell.CellValue.InnerText, out int idx) && idx < sst.Count()
                ? sst.ElementAt(idx).InnerText
                : string.Empty;
        }
        if (cell.DataType?.Value == CellValues.InlineString)
            return cell.InlineString?.InnerText ?? string.Empty;
        return cell.CellValue?.InnerText ?? string.Empty;
    }

    private static string ColumnLetters(string cellReference) =>
        new(cellReference.TakeWhile(char.IsLetter).ToArray());
}
