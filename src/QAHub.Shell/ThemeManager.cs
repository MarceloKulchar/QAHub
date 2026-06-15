using System.Windows;
using System.Windows.Media;

namespace QAHub.Shell;

/// <summary>
/// Tema claro/oscuro de la UI. Inyecta pinceles con nombre en los recursos de
/// la aplicación; las ventanas los consumen con {DynamicResource Theme.*}, así
/// el cambio es inmediato sin reiniciar. No afecta el reporte exportado.
/// </summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var r = Application.Current.Resources;

        void Set(string key, string light, string darkHex) =>
            r[key] = Brush(dark ? darkHex : light);

        Set("Theme.Window",     "#FAFBFD", "#1E2127");
        Set("Theme.Surface",    "#FFFFFF", "#2A2E37");
        Set("Theme.SurfaceAlt", "#F2F6FC", "#333845");
        Set("Theme.PreviewBg",  "#F3F3F3", "#23262D");
        Set("Theme.Border",     "#D5DCE6", "#3C424E");
        Set("Theme.Text",       "#1E2127", "#E6E8EC");
        Set("Theme.TextMuted",  "#8A93A0", "#9AA3AF");
        Set("Theme.Accent",     "#2D6CDF", "#3B7BEF");
        Set("Theme.AccentHover", "#3C79E8", "#4E8AF5"); // accent un poco más claro al pasar el mouse
        Set("Theme.AccentText", "#FFFFFF", "#FFFFFF");
        Set("Theme.AccentBorder", "#1F55B8", "#2A5FC4");
        Set("Theme.Selection",  "#EAF1FE", "#34405C");
        // Superposiciones translúcidas para hover/pressed: NO pisan el color base
        // del control (sirven igual para botones de color), y se adaptan al tema.
        Set("Theme.Hover",      "#14000000", "#1FFFFFFF");
        Set("Theme.Pressed",    "#28000000", "#33FFFFFF");
    }

    /// <summary>Pincel temático actual (o un fallback) para ventanas creadas por código.</summary>
    public static Brush Get(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
