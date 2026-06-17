using System.IO;
using System.Text.Json;
using QAHub.Core;

namespace QAHub.Shell;

/// <summary>
/// Configuración de la app persistida en %LOCALAPPDATA%\QAHub\config.json.
/// Los hotkeys usan teclas de función (F9/F10) por defecto para minimizar
/// colisiones con atajos de las aplicaciones bancarias bajo prueba.
/// </summary>
public sealed class AppConfig
{
    public string HotkeyFullScreen { get; set; } = "Ctrl+Shift+F9";
    public string HotkeyRegion { get; set; } = "Ctrl+Shift+F10";

    /// <summary>
    /// Al capturar desde la ventana (no por hotkey), abrir el editor de
    /// anotaciones sobre la imagen recién tomada (estilo ALM: congela y permite
    /// dibujar antes de guardar). El "Motor Ciego" por hotkey nunca abre UI.
    /// </summary>
    public bool AnnotateAfterCapture { get; set; } = true;

    /// <summary>Tema oscuro de la interfaz (no afecta el reporte exportado).</summary>
    public bool DarkMode { get; set; }

    /// <summary>
    /// Carpeta con las utilidades de ALM (fetch_test_*.exe / update_test_*.exe).
    /// Si está vacía, se buscan junto al ejecutable de QAHub. Se usa para
    /// "Importar de ALM por Test ID" (las utilidades resuelven red+sesión).
    /// </summary>
    public string AlmToolsPath { get; set; } = string.Empty;

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile));
                if (cfg is not null) return cfg;
            }
        }
        catch (Exception ex)
        {
            // Config corrupta: se regenera con defaults. No es motivo para no arrancar.
            Log.Error("Config corrupta; se regeneran valores por defecto.", ex);
        }

        var fresh = new AppConfig();
        fresh.Save();
        return fresh;
    }

    public void Save()
    {
        AppPaths.EnsureCreated();
        File.WriteAllText(AppPaths.ConfigFile,
            JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
