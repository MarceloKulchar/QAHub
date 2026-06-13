using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using QAHub.Core.Interfaces;

namespace QAHub.Engine;

/// <summary>
/// Estampa la banda de auditoría DESTRUCTIVAMENTE sobre el píxel (decisión para
/// banca: el hash SHA-256 se calcula sobre la imagen final ya marcada, de modo
/// que cualquier alteración posterior del archivo rompe la cadena de integridad).
/// </summary>
public sealed class AuditWatermarkService : IWatermarkService
{
    private const int BandHeight = 28;

    public byte[] ApplyAuditWatermark(byte[] png, DateTimeOffset timestamp, string user, string machine)
    {
        using var input = new MemoryStream(png);
        using var bitmap = new Bitmap(input);

        string text = $"QA Hub  |  {user}  |  {machine}  |  {timestamp:yyyy-MM-dd HH:mm:ss (zzz)}";

        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var band = new Rectangle(0, bitmap.Height - BandHeight, bitmap.Width, BandHeight);

            using var bandBrush = new SolidBrush(Color.FromArgb(190, 12, 12, 12));
            g.FillRectangle(bandBrush, band);

            using var font = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter
            };

            var textRect = new RectangleF(band.X + 8, band.Y, band.Width - 16, band.Height);
            g.DrawString(text, font, textBrush, textRect, format);
        }

        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        return output.ToArray();
    }
}
