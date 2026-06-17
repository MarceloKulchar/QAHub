using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using QAHub.Core.Entities;
using QAHub.Core.Interfaces;

namespace QAHub.Engine;

/// <summary>
/// Exportador PDF 1.4 escrito a mano, sin librerías de terceros (requisito de
/// entornos bancarios: nada nuevo que evaluar por licencia ni cadena de
/// suministro). Genera la misma estructura que el Word: carátula y secciones
/// por CPM, una evidencia por página. Las imágenes se embeben SIN pérdida
/// (RGB crudo comprimido con Flate), de modo que el reporte no degrada la
/// evidencia visual.
/// </summary>
public sealed class PdfExporter : IExporter
{
    // A4 en puntos PostScript (1 pt = 1/72")
    private const double PageWidth = 595;
    private const double PageHeight = 842;
    private const double Margin = 50;
    private const double ScreenDpi = 96; // px de captura -> puntos

    public string Export(TestSession session, IReadOnlyList<SessionField> fields, IReadOnlyList<Cpm> cpms, IReadOnlyList<Step> steps, IReadOnlyList<Evidence> evidence, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        string safeName = string.Join("_", session.Name.Split(Path.GetInvalidFileNameChars()));
        string outputPath = Path.Combine(outputDirectory, $"Evidencias_{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        var includedEvidence = evidence.Where(ev => ev is { IsExcluded: false, IsDeleted: false }).ToList();
        var sections = EvidenceGrouping.Build(cpms, steps, includedEvidence);

        var pdf = new PdfBuilder();

        // ----- Carátula -----
        var cover = new List<PdfTextLine>
        {
            new("Reporte de Evidencias de Prueba", Bold: true, Size: 18),
            new(string.Empty, false, 10),
            new($"Sesión: {session.Name}", false, 11),
        };
        if (!string.IsNullOrWhiteSpace(session.StoryRef))
            cover.Add(new($"Historia de Usuario / Referencia: {session.StoryRef}", false, 11));
        foreach (var field in fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)))
            cover.Add(new($"{field.Name}: {field.Value}", false, 11));
        cover.Add(new($"Inicio de sesión: {session.CreatedAt:yyyy-MM-dd HH:mm:ss (zzz)}", false, 11));
        if (session.ClosedAt is not null)
            cover.Add(new($"Cierre de sesión: {session.ClosedAt:yyyy-MM-dd HH:mm:ss (zzz)}", false, 11));
        cover.Add(new($"Total de evidencias incluidas: {includedEvidence.Count}", false, 11));
        int excludedCount = evidence.Count(ev => ev.IsExcluded);
        if (excludedCount > 0)
            cover.Add(new($"Evidencias excluidas del reporte: {excludedCount}", false, 11));
        cover.Add(new(string.Empty, false, 10));
        if (cpms.Count > 0)
            cover.Add(new(
                $"Resultado: {cpms.Count(c => c.Result == "pass")} Pass · {cpms.Count(c => c.Result == "fail")} Fail · " +
                $"{cpms.Count(c => c.Result == "blocked")} Blocked · {cpms.Count(c => c.Result == "skipped")} Skipped · " +
                $"{cpms.Count(c => c.Result is null or "pending" or "")} Pending", false, 11));
        foreach (var section in sections)
            cover.Add(new($"{section.Title}: {section.TotalItems} evidencia(s)", false, 11));
        cover.Add(new(string.Empty, false, 10));
        cover.Add(new($"Generado: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss (zzz)}", false, 11));
        pdf.AddPage(cover, imagePath: null);

        // ----- Una página por evidencia, encabezada con su CPM y paso -----
        int index = 1;
        foreach (var section in sections)
        {
            string sectionHead = section.Cpm is { } sc
                ? $"{section.Title}  [{EvidenceGrouping.ResultLabel(sc.Result)}]" +
                  (string.IsNullOrWhiteSpace(sc.StoryRef) ? "" : $"  ·  HU: {sc.StoryRef}")
                : section.Title;

            if (section.TotalItems == 0)
            {
                pdf.AddPage(new List<PdfTextLine>
                {
                    new(sectionHead, true, 14),
                    new("(Sin evidencias incluidas en este CPM)", false, 11)
                }, imagePath: null);
                continue;
            }

            foreach (var step in section.Steps)
            {
                foreach (var ev in step.Items)
                {
                    var lines = new List<PdfTextLine>
                    {
                        new(sectionHead, true, 13)
                    };
                    if (step.Title is not null)
                        lines.Add(new(step.Title, true, 11));
                    if (step.Step is { } st)
                    {
                        lines.Add(new($"Resultado del paso: {EvidenceGrouping.ResultLabel(st.Result)}", false, 9));
                        if (!string.IsNullOrWhiteSpace(st.Expected)) lines.AddRange(Wrap($"Esperado: {st.Expected}", 9));
                        if (!string.IsNullOrWhiteSpace(st.Actual)) lines.AddRange(Wrap($"Real: {st.Actual}", 9));
                    }
                    lines.Add(new($"Evidencia {index} — {ev.CapturedAt:yyyy-MM-dd HH:mm:ss (zzz)}", true, 12));
                    lines.Add(new($"Usuario: {ev.UserName}  |  Equipo: {ev.MachineName}", false, 9));
                    lines.Add(new($"Tipo: {ev.CaptureKind}  |  Revisión: {ev.RevisionKind}", false, 9));
                    if (ev is { RegionX: int rx, RegionY: int ry, RegionWidth: int rw, RegionHeight: int rh })
                        lines.Add(new($"Región: {rw}x{rh} px en {rx},{ry}", false, 9));
                    if (ev.SourceEvidenceId is not null)
                        lines.Add(new($"Derivada de evidencia #{ev.SourceEvidenceId}", false, 9));
                    lines.Add(new($"SHA-256: {ev.Sha256}", false, 8));
                    if (!string.IsNullOrWhiteSpace(ev.Note))
                        lines.AddRange(Wrap($"Descripción: {ev.Note}", 9));
                    if (!string.IsNullOrWhiteSpace(ev.TechNote))
                        lines.AddRange(Wrap($"Detalle técnico: {ev.TechNote}", 8));

                    if (!File.Exists(ev.FilePath))
                        lines.Add(new($"[Archivo no encontrado: {ev.FilePath}]", false, 9));

                    pdf.AddPage(lines, File.Exists(ev.FilePath) ? ev.FilePath : null);
                    index++;
                }
            }
        }

        File.WriteAllBytes(outputPath, pdf.Build());
        EvidenceManifestWriter.Write(session, fields, cpms, steps, evidence, includedEvidence, outputPath);
        return outputPath;
    }

    /// <summary>Corte de línea aproximado para Helvetica (~0.55 em por carácter promedio).</summary>
    private static IEnumerable<PdfTextLine> Wrap(string text, double size)
    {
        int maxChars = Math.Max(20, (int)((PageWidth - 2 * Margin) / (size * 0.55)));
        var words = text.Split(' ');
        var line = new StringBuilder();
        foreach (var word in words)
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > maxChars)
            {
                yield return new(line.ToString(), false, size);
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0)
            yield return new(line.ToString(), false, size);
    }

    private sealed record PdfTextLine(string Text, bool Bold, double Size);

    /// <summary>
    /// Constructor mínimo de PDF: objetos numerados, tabla xref con offsets en
    /// bytes y trailer. Solo usa Helvetica/Helvetica-Bold (fuentes base-14,
    /// presentes en cualquier visor) con codificación WinAnsi.
    /// </summary>
    private sealed class PdfBuilder
    {
        private const int CatalogNumber = 1;
        private const int PagesNumber = 2;

        // Índice i = cuerpo del objeto número i+1; catalog y pages se completan en Build().
        private readonly List<byte[]> _objects = new()
        {
            Array.Empty<byte>(),
            Array.Empty<byte>(),
            Latin1("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Latin1("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>")
        };

        private readonly List<int> _pageNumbers = new();

        public void AddPage(IReadOnlyList<PdfTextLine> lines, string? imagePath)
        {
            var content = new StringBuilder();
            double y = PageHeight - Margin;

            content.Append("BT\n");
            foreach (var line in lines)
            {
                y -= line.Size + 5;
                content.Append(line.Bold ? "/F2 " : "/F1 ")
                       .Append(Fmt(line.Size)).Append(" Tf 1 0 0 1 ")
                       .Append(Fmt(Margin)).Append(' ').Append(Fmt(y))
                       .Append(" Tm (").Append(Escape(line.Text)).Append(") Tj\n");
            }
            content.Append("ET\n");

            int? imageNumber = null;
            if (imagePath is not null)
            {
                try
                {
                    var (zlibRgb, w, h) = LoadImageRgb(imagePath);
                    imageNumber = AddObject(BuildImageObject(zlibRgb, w, h));

                    double wPt = w * 72.0 / ScreenDpi;
                    double hPt = h * 72.0 / ScreenDpi;
                    double maxW = PageWidth - 2 * Margin;
                    double maxH = y - Margin - 12;
                    double scale = Math.Min(1.0, Math.Min(maxW / wPt, maxH / hPt));
                    wPt *= scale;
                    hPt *= scale;

                    content.Append("q ").Append(Fmt(wPt)).Append(" 0 0 ").Append(Fmt(hPt))
                           .Append(' ').Append(Fmt(Margin)).Append(' ').Append(Fmt(y - 12 - hPt))
                           .Append(" cm /Im1 Do Q\n");
                }
                catch
                {
                    // Imagen ilegible: el reporte sale igual, solo con el texto.
                    content.Append("BT /F1 9 Tf 1 0 0 1 ").Append(Fmt(Margin)).Append(' ').Append(Fmt(y - 16))
                           .Append(" Tm (").Append(Escape($"[No se pudo embeber la imagen: {Path.GetFileName(imagePath)}]"))
                           .Append(") Tj ET\n");
                }
            }

            int contentNumber = AddObject(BuildStream(content.ToString()));
            string resources =
                "<< /Font << /F1 3 0 R /F2 4 0 R >>" +
                (imageNumber is null ? string.Empty : $" /XObject << /Im1 {imageNumber} 0 R >>") +
                " >>";
            int pageNumber = AddObject(Latin1(
                $"<< /Type /Page /Parent {PagesNumber} 0 R /MediaBox [0 0 {Fmt(PageWidth)} {Fmt(PageHeight)}] " +
                $"/Resources {resources} /Contents {contentNumber} 0 R >>"));
            _pageNumbers.Add(pageNumber);
        }

        public byte[] Build()
        {
            string kids = string.Join(" ", _pageNumbers.Select(n => $"{n} 0 R"));
            _objects[PagesNumber - 1] = Latin1($"<< /Type /Pages /Kids [{kids}] /Count {_pageNumbers.Count} >>");
            _objects[CatalogNumber - 1] = Latin1($"<< /Type /Catalog /Pages {PagesNumber} 0 R >>");

            using var output = new MemoryStream();
            void Write(byte[] bytes) => output.Write(bytes, 0, bytes.Length);

            Write(Latin1("%PDF-1.4\n"));
            // Comentario binario recomendado: marca el archivo como no-ASCII.
            Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });

            var offsets = new long[_objects.Count];
            for (int i = 0; i < _objects.Count; i++)
            {
                offsets[i] = output.Position;
                Write(Latin1($"{i + 1} 0 obj\n"));
                Write(_objects[i]);
                Write(Latin1("\nendobj\n"));
            }

            long xrefPosition = output.Position;
            Write(Latin1($"xref\n0 {_objects.Count + 1}\n"));
            Write(Latin1("0000000000 65535 f \n")); // entradas xref: exactamente 20 bytes
            foreach (long offset in offsets)
                Write(Latin1(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n"));

            Write(Latin1($"trailer\n<< /Size {_objects.Count + 1} /Root {CatalogNumber} 0 R >>\nstartxref\n{xrefPosition}\n%%EOF"));
            return output.ToArray();
        }

        private int AddObject(byte[] body)
        {
            _objects.Add(body);
            return _objects.Count;
        }

        private static byte[] BuildStream(string content)
        {
            byte[] data = Latin1(content);
            return Concat(
                Latin1($"<< /Length {data.Length} >>\nstream\n"),
                data,
                Latin1("\nendstream"));
        }

        private static byte[] BuildImageObject(byte[] zlibRgb, int width, int height)
        {
            return Concat(
                Latin1($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} " +
                       $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {zlibRgb.Length} >>\nstream\n"),
                zlibRgb,
                Latin1("\nendstream"));
        }

        /// <summary>PNG/JPG -> RGB de 24 bits sin pérdida, comprimido en formato zlib (FlateDecode).</summary>
        private static (byte[] ZlibRgb, int Width, int Height) LoadImageRgb(string path)
        {
            using var source = new Bitmap(path);
            using var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.DrawImage(source, 0, 0, source.Width, source.Height);
            }

            var locked = bmp.LockBits(
                new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format24bppRgb);
            byte[] rgb;
            try
            {
                int stride = locked.Stride;
                byte[] raw = new byte[stride * bmp.Height];
                System.Runtime.InteropServices.Marshal.Copy(locked.Scan0, raw, 0, raw.Length);

                // GDI entrega BGR con padding por fila; PDF espera RGB contiguo.
                rgb = new byte[bmp.Width * bmp.Height * 3];
                int o = 0;
                for (int row = 0; row < bmp.Height; row++)
                {
                    int rowStart = row * stride;
                    for (int col = 0; col < bmp.Width; col++)
                    {
                        int p = rowStart + col * 3;
                        rgb[o++] = raw[p + 2];
                        rgb[o++] = raw[p + 1];
                        rgb[o++] = raw[p];
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(locked);
            }

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rgb, 0, rgb.Length);
            }
            return (compressed.ToArray(), bmp.Width, bmp.Height);
        }

        private static string Escape(string text) =>
            text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

        private static string Fmt(double value) =>
            value.ToString("0.##", CultureInfo.InvariantCulture);

        // WinAnsi coincide con Latin-1 en todo lo que usamos (acentos y ñ incluidos);
        // Encoding.Latin1 reemplaza con '?' cualquier carácter fuera de rango.
        private static byte[] Latin1(string text) => Encoding.Latin1.GetBytes(text);

        private static byte[] Concat(params byte[][] parts)
        {
            var result = new byte[parts.Sum(p => p.Length)];
            int offset = 0;
            foreach (var part in parts)
            {
                Buffer.BlockCopy(part, 0, result, offset, part.Length);
                offset += part.Length;
            }
            return result;
        }
    }
}
