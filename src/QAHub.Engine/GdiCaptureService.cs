using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using QAHub.Core.Interfaces;

namespace QAHub.Engine;

/// <summary>
/// Captura GDI+ (Graphics.CopyFromScreen) del escritorio virtual completo.
/// Requiere que el proceso sea DPI-aware PerMonitorV2 (ver app.manifest del Shell)
/// para que SystemInformation.VirtualScreen devuelva píxeles físicos reales y
/// las coordenadas no se corran con escalados mixtos 125%/150%.
///
/// Nota de evolución (Fase 6+): migrar a Windows.Graphics.Capture para soportar
/// ventanas con aceleración HW / contenido protegido. GDI+ cubre el MVP.
/// </summary>
public sealed class GdiCaptureService : ICaptureService
{
    public byte[] CaptureFullScreen()
    {
        var bounds = SystemInformation.VirtualScreen; // px físicos con PerMonitorV2

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        return ToPng(bitmap);
    }

    public byte[] CropRegion(byte[] sourcePng, int x, int y, int width, int height)
    {
        using var ms = new MemoryStream(sourcePng);
        using var source = new Bitmap(ms);

        // Clamp defensivo: la selección nunca debe salirse del bitmap.
        x = Math.Clamp(x, 0, source.Width - 1);
        y = Math.Clamp(y, 0, source.Height - 1);
        width = Math.Clamp(width, 1, source.Width - x);
        height = Math.Clamp(height, 1, source.Height - y);

        using var cropped = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(cropped))
        {
            g.DrawImage(source,
                new Rectangle(0, 0, width, height),
                new Rectangle(x, y, width, height),
                GraphicsUnit.Pixel);
        }

        return ToPng(cropped);
    }

    private static byte[] ToPng(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}
