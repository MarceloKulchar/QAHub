using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using QAHub.Core;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace QAHub.Engine;

/// <summary>
/// Genera el reporte consolidado de evidencias en .docx usando Open XML SDK
/// (sin dependencia de Office instalado en la máquina, requisito para entornos
/// donde Office se virtualiza o no está disponible en servidores de prueba).
/// </summary>
public sealed class DocxExporter : IExporter
{
    private const long EmuPerInch = 914400L;
    private const double MaxImageWidthInches = 6.3; // ancho útil A4 con márgenes estándar

    public string Export(TestSession session, IReadOnlyList<SessionField> fields, IReadOnlyList<Cpm> cpms, IReadOnlyList<Step> steps, IReadOnlyList<Evidence> evidence, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        string safeName = string.Join("_", session.Name.Split(Path.GetInvalidFileNameChars()));
        string outputPath = Path.Combine(outputDirectory, $"Evidencias_{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.docx");
        var includedEvidence = evidence.Where(ev => ev is { IsExcluded: false, IsDeleted: false }).ToList();
        var sections = EvidenceGrouping.Build(cpms, steps, includedEvidence);

        using var doc = WordprocessingDocument.Create(outputPath, WordprocessingDocumentType.Document);
        var mainPart = doc.AddMainDocumentPart();
        mainPart.Document = new Document(new Body());
        var body = mainPart.Document.Body!;

        // ----- Carátula -----
        body.Append(Heading("Reporte de Evidencias de Prueba", 32, bold: true));
        body.Append(TextParagraph($"Sesión: {session.Name}"));
        if (!string.IsNullOrWhiteSpace(session.StoryRef))
            body.Append(TextParagraph($"Historia de Usuario / Referencia: {session.StoryRef}"));
        foreach (var field in fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)))
            body.Append(TextParagraph($"{field.Name}: {field.Value}"));
        body.Append(TextParagraph($"Inicio de sesión: {session.CreatedAt:yyyy-MM-dd HH:mm:ss (zzz)}"));
        if (session.ClosedAt is not null)
            body.Append(TextParagraph($"Cierre de sesión: {session.ClosedAt:yyyy-MM-dd HH:mm:ss (zzz)}"));
        body.Append(TextParagraph($"Total de evidencias incluidas: {includedEvidence.Count}"));
        int excludedCount = evidence.Count(ev => ev.IsExcluded);
        if (excludedCount > 0)
            body.Append(TextParagraph($"Evidencias excluidas del reporte: {excludedCount}"));
        // Resumen de resultados (ISTQB) de los CPM del reporte.
        if (cpms.Count > 0)
            body.Append(TextParagraph(
                $"Resultado: {cpms.Count(c => c.Result == "pass")} Pass · " +
                $"{cpms.Count(c => c.Result == "fail")} Fail · " +
                $"{cpms.Count(c => c.Result == "blocked")} Blocked · " +
                $"{cpms.Count(c => c.Result == "skipped")} Skipped · " +
                $"{cpms.Count(c => c.Result is null or "pending" or "")} Pending"));
        foreach (var section in sections)
            body.Append(TextParagraph($"{section.Title}: {section.TotalItems} evidencia(s)"));
        body.Append(TextParagraph($"Generado: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss (zzz)}"));
        body.Append(PageBreak());

        // ----- Secciones por CPM y, dentro, por paso -----
        int index = 1;
        for (int g = 0; g < sections.Count; g++)
        {
            var section = sections[g];
            body.Append(Heading(section.Title, 28, bold: true));
            if (section.Cpm is { } sc)
            {
                body.Append(TextParagraph($"Resultado: {EvidenceGrouping.ResultLabel(sc.Result)}", fontSizeHalfPoints: 22));
                if (!string.IsNullOrWhiteSpace(sc.StoryRef))
                    body.Append(TextParagraph($"HU / Ref.: {sc.StoryRef}", fontSizeHalfPoints: 20));
            }

            if (section.TotalItems == 0)
                body.Append(TextParagraph("(Sin evidencias incluidas en este CPM)"));

            foreach (var step in section.Steps)
            {
                if (step.Title is not null)
                    body.Append(Heading(step.Title, 24, bold: true));

                // Resultado de ejecución del paso + esperado/real (ISTQB / ALM).
                if (step.Step is { } st)
                {
                    body.Append(TextParagraph($"Resultado del paso: {EvidenceGrouping.ResultLabel(st.Result)}", fontSizeHalfPoints: 20));
                    if (!string.IsNullOrWhiteSpace(st.Expected))
                        body.Append(TextParagraph($"Esperado: {st.Expected}", fontSizeHalfPoints: 18));
                    if (!string.IsNullOrWhiteSpace(st.Actual))
                        body.Append(TextParagraph($"Real: {st.Actual}", fontSizeHalfPoints: 18));
                }

                foreach (var ev in step.Items)
                {
                    body.Append(Heading($"Evidencia {index} — {ev.CapturedAt:HH:mm:ss}", 22, bold: true));
                    string regionInfo = ev is { RegionX: int rx, RegionY: int ry, RegionWidth: int rw, RegionHeight: int rh }
                        ? $"  |  Región: {rw}x{rh} px en {rx},{ry}"
                        : string.Empty;
                    body.Append(TextParagraph(
                        $"Capturada: {ev.CapturedAt:yyyy-MM-dd HH:mm:ss (zzz)}  |  Usuario: {ev.UserName}  |  Equipo: {ev.MachineName}  |  Tipo: {ev.CaptureKind}  |  Revisión: {ev.RevisionKind}{regionInfo}"));
                    if (ev.SourceEvidenceId is not null)
                        body.Append(TextParagraph($"Derivada de evidencia #{ev.SourceEvidenceId}"));
                    body.Append(TextParagraph($"SHA-256: {ev.Sha256}", fontSizeHalfPoints: 16));

                    if (!string.IsNullOrWhiteSpace(ev.Note))
                        body.Append(TextParagraph($"Descripción: {ev.Note}"));
                    if (!string.IsNullOrWhiteSpace(ev.TechNote))
                        body.Append(TextParagraph($"Detalle técnico: {ev.TechNote}", fontSizeHalfPoints: 18));

                    if (File.Exists(ev.FilePath))
                    {
                        // Un PNG corrupto/ilegible no debe tumbar la exportación.
                        try { body.Append(ImageParagraph(mainPart, ev.FilePath)); }
                        catch { body.Append(TextParagraph($"[No se pudo embeber la imagen: {Path.GetFileName(ev.FilePath)}]")); }
                    }
                    else
                    {
                        body.Append(TextParagraph($"[Archivo no encontrado: {ev.FilePath}]"));
                    }

                    body.Append(TextParagraph(string.Empty));
                    index++;
                }
            }

            if (g < sections.Count - 1)
                body.Append(PageBreak());
        }

        mainPart.Document.Save();
        EvidenceManifestWriter.Write(session, fields, cpms, steps, evidence, includedEvidence, outputPath);
        return outputPath;
    }

    // ---------- Helpers de párrafos ----------

    private static Paragraph Heading(string text, int fontSizeHalfPoints, bool bold)
    {
        var runProps = new RunProperties(new FontSize { Val = fontSizeHalfPoints.ToString() });
        if (bold) runProps.Append(new Bold());

        return new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { After = "160" }),
            new Run(runProps, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static Paragraph TextParagraph(string text, int fontSizeHalfPoints = 20)
    {
        return new Paragraph(
            new Run(
                new RunProperties(new FontSize { Val = fontSizeHalfPoints.ToString() }),
                new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static Paragraph PageBreak() =>
        new(new Run(new Break { Type = BreakValues.Page }));

    // ---------- Inserción de imagen ----------

    private static Paragraph ImageParagraph(MainDocumentPart mainPart, string imagePath)
    {
        // Dimensiones PRIMERO: si la imagen es inválida, esto lanza antes de
        // crear el ImagePart, así no queda una relación huérfana en el .docx.
        long widthEmu, heightEmu;
        using (var img = System.Drawing.Image.FromFile(imagePath))
        {
            double widthInches = img.Width / Math.Max(img.HorizontalResolution, 1f);
            double heightInches = img.Height / Math.Max(img.VerticalResolution, 1f);

            if (widthInches > MaxImageWidthInches)
            {
                double scale = MaxImageWidthInches / widthInches;
                widthInches *= scale;
                heightInches *= scale;
            }

            widthEmu = (long)(widthInches * EmuPerInch);
            heightEmu = (long)(heightInches * EmuPerInch);
        }

        var imagePart = mainPart.AddImagePart(ImagePartType.Png);
        using (var stream = File.OpenRead(imagePath))
        {
            imagePart.FeedData(stream);
        }
        string relId = mainPart.GetIdOfPart(imagePart);

        var drawing = BuildInlineDrawing(relId, widthEmu, heightEmu);
        return new Paragraph(new Run(drawing));
    }

    private static Drawing BuildInlineDrawing(string relationshipId, long cx, long cy)
    {
        uint docPrId = (uint)Random.Shared.Next(1, int.MaxValue);

        return new Drawing(
            new DW.Inline(
                new DW.Extent { Cx = cx, Cy = cy },
                new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
                new DW.DocProperties { Id = docPrId, Name = $"Evidencia_{docPrId}" },
                new DW.NonVisualGraphicFrameDrawingProperties(
                    new A.GraphicFrameLocks { NoChangeAspect = true }),
                new A.Graphic(
                    new A.GraphicData(
                        new PIC.Picture(
                            new PIC.NonVisualPictureProperties(
                                new PIC.NonVisualDrawingProperties { Id = 0U, Name = "evidence.png" },
                                new PIC.NonVisualPictureDrawingProperties()),
                            new PIC.BlipFill(
                                new A.Blip { Embed = relationshipId },
                                new A.Stretch(new A.FillRectangle())),
                            new PIC.ShapeProperties(
                                new A.Transform2D(
                                    new A.Offset { X = 0L, Y = 0L },
                                    new A.Extents { Cx = cx, Cy = cy }),
                                new A.PresetGeometry(new A.AdjustValueList())
                                { Preset = A.ShapeTypeValues.Rectangle }))
                    )
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })
            )
            {
                DistanceFromTop = 0U,
                DistanceFromBottom = 0U,
                DistanceFromLeft = 0U,
                DistanceFromRight = 0U
            });
    }

}
