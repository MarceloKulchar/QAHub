using System.Text;

namespace AlmProbe;

// AlmProbe — spike de integración con ALM (OpenText / Micro Focus Quality Center)
// a través de OTA (Open Test Architecture, COM: ProgID "TDApiOle80.TDConnection").
//
// Responde, con un sí o un no, la única pregunta que destraba la decisión de QAHub:
//
//   ¿Puede una app LOCAL adjuntar un archivo de evidencia a una CORRIDA (Run) del
//   Test Lab de ALM, usando el cliente ALM ya instalado, sin guardar credenciales?
//
// Si la respuesta es SÍ, QAHub puede automatizar exactamente la parte más tediosa:
// subir la evidencia a ALM. Si es NO, el log dice en qué paso pega la pared
// (red, autenticación/política, permisos) para decidir con datos, no a ciegas.
//
// No toca QAHub. No persiste credenciales: la contraseña se pide en runtime, sin
// eco, vive solo en memoria durante la corrida y no se acepta por argumento.

internal static class Program
{
    private const string DefaultUrl = "http://alm.bancogalicia.com.ar:8080/qcbin";
    private const string DefaultDomain = "DEFAULT";
    private const string DefaultProject = "Calidad_2026";

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var opt = ParseArgs(args);
        if (opt.ContainsKey("help") || opt.ContainsKey("h"))
        {
            PrintUsage();
            return 0;
        }

        Console.WriteLine("== AlmProbe — ¿se puede escribir evidencia en el Test Lab de ALM (OTA)? ==");
        Console.WriteLine();

        string url     = Ask(opt, "url",     "URL de qcbin", DefaultUrl);
        string domain  = Ask(opt, "domain",  "Dominio",      DefaultDomain);
        string project = Ask(opt, "project", "Proyecto",     DefaultProject);
        string user    = Ask(opt, "user",    "Usuario ALM",  Environment.UserName);
        string runId   = Ask(opt, "run",     "ID de Run del Test Lab para la prueba", null);
        string file    = Ask(opt, "file",    "Archivo de evidencia a adjuntar",       null);

        if (string.IsNullOrWhiteSpace(runId) || string.IsNullOrWhiteSpace(file))
        {
            Console.WriteLine("Faltan --run y/o --file: son obligatorios para la prueba de adjunto.");
            return 2;
        }
        if (!File.Exists(file))
        {
            Console.WriteLine($"No existe el archivo: {file}");
            return 2;
        }

        Console.Write($"Contraseña de '{user}' (no se guarda): ");
        string pass = ReadSecret();

        Console.WriteLine();
        Console.WriteLine($"Proceso: {(Environment.Is64BitProcess ? "x64" : "x86")}  ·  destino: {domain}/{project}");
        Console.WriteLine("----------------------------------------------------------------------");

        dynamic? tdc = null;
        int lastOk = 0;
        try
        {
            // 1/6 · ¿Está OTA registrado como COM para este bitness?
            Type? t = Type.GetTypeFromProgID("TDApiOle80.TDConnection");
            if (t is null)
            {
                Console.WriteLine("✗ 1/6  OTA NO registrado para este bitness (ProgID 'TDApiOle80.TDConnection' no existe).");
                Console.WriteLine("       → Probá el otro bitness:  -p:PlatformTarget=x64  (o x86).");
                Console.WriteLine("       → O el cliente ALM no está instalado / OTA no se registró (regsvr32 OTAClient.dll).");
                return 3;
            }
            Console.WriteLine("✓ 1/6  OTA registrado (TDConnection disponible).");
            lastOk = 1;

            tdc = Activator.CreateInstance(t)!;

            // 2/6 · Inicializar la conexión contra el servidor.
            tdc.InitConnectionEx(url);
            Console.WriteLine($"✓ 2/6  Servidor alcanzado: {url}");
            lastOk = 2;

            // 3/6 · Login. Acá pega la POLÍTICA del banco si bloquea OTA o si exige SSO.
            tdc.Login(user, pass);
            Console.WriteLine($"✓ 3/6  Login OK como '{user}' (LoggedIn={tdc.LoggedIn}).");
            lastOk = 3;

            // 4/6 · Conectar a dominio/proyecto.
            tdc.Connect(domain, project);
            Console.WriteLine($"✓ 4/6  Conectado a {domain}/{project} (Connected={tdc.Connected}).");
            lastOk = 4;

            // 5/6 · Ubicar la corrida del Test Lab por ID.
            dynamic? run = FindRun(tdc, runId);
            if (run is null)
            {
                Console.WriteLine($"✗ 5/6  No se encontró ninguna Run con ID {runId}.");
                Console.WriteLine("       → El login y la conexión SÍ funcionaron (eso ya es la mitad de la respuesta).");
                Console.WriteLine("       → Verificá el 'Run ID' en ALM → Test Lab → pestaña Last Run / Runs.");
                return 4;
            }
            string runName = SafeGet(() => (string)run!.Name, "(sin nombre)");
            Console.WriteLine($"✓ 5/6  Run #{runId} encontrada: '{runName}'.");
            lastOk = 5;

            // 6/6 · Adjuntar el archivo a la corrida y postear (la prueba de fuego).
            dynamic af = run!.Attachments;
            dynamic at = af.AddItem(DBNull.Value);
            at.FileName = Path.GetFullPath(file);
            at.Type = 1; // TDATT_FILE
            at.Post();
            Console.WriteLine($"✓ 6/6  Evidencia adjuntada y posteada: {Path.GetFileName(file)}");
            lastOk = 6;

            Console.WriteLine("======================================================================");
            Console.WriteLine("  RESULTADO: ✓ SÍ se puede escribir evidencia en el Test Lab vía OTA.");
            Console.WriteLine("  La pared es de papel: QAHub PUEDE automatizar la carga a ALM.");
            Console.WriteLine($"  Verificalo en ALM → Test Lab → Run #{runId} → pestaña Attachments.");
            Console.WriteLine("======================================================================");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"✗ Cortó después del paso {lastOk}/6.");
            Console.WriteLine($"  {ex.GetType().FullName}");
            Console.WriteLine($"  {ex.Message}");
            Console.WriteLine();
            Console.WriteLine("  Interpretación según dónde cortó:");
            Console.WriteLine("   • Paso 1: OTA no instalado/registrado, o bitness equivocado (probá x64/x86).");
            Console.WriteLine("   • Paso 2: red/URL/SSL — no llega al qcbin desde acá.");
            Console.WriteLine("   • Paso 3 (Login): la PARED importante. La política del banco bloquea auth por");
            Console.WriteLine("     OTA, o exige SSO/credenciales distintas. Si pega acá, hay que ir por REST con");
            Console.WriteLine("     token o pedir un wrapper 'attach_evidence.exe' al equipo de ALM.");
            Console.WriteLine("   • Paso 5/6: conexión OK pero falta permiso de adjunto o el Run ID es inválido.");
            return 1;
        }
        finally
        {
            try
            {
                if (tdc is not null)
                {
                    if ((bool)tdc.Connected) tdc.Disconnect();
                    if ((bool)tdc.LoggedIn) tdc.Logout();
                    tdc.ReleaseConnection();
                }
            }
            catch { /* cierre best-effort */ }
        }
    }

    /// <summary>Ubica la Run por ID: primero por indexador del factory; si falla, por filtro.</summary>
    private static dynamic? FindRun(dynamic tdc, string runId)
    {
        dynamic runFactory = tdc.RunFactory;

        // Camino 1: indexador por ID (propiedad Item del factory).
        try
        {
            var r = runFactory[Convert.ToInt32(runId)];
            if (r is not null) return r;
        }
        catch { /* probamos por filtro */ }

        // Camino 2: filtro por RN_RUN_ID (las listas de OTA son 1-based).
        try
        {
            dynamic filter = runFactory.Filter;
            filter["RN_RUN_ID"] = runId;
            dynamic list = filter.NewList();
            if ((int)list.Count >= 1) return list[1];
        }
        catch { /* sin resultado */ }

        return null;
    }

    private static T SafeGet<T>(Func<T> get, T fallback)
    {
        try { return get(); } catch { return fallback; }
    }

    // ---------- entrada ----------

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            string key = args[i][2..];
            string val = (i + 1 < args.Length && !args[i + 1].StartsWith("--")) ? args[++i] : "true";
            d[key] = val;
        }
        return d;
    }

    private static string Ask(Dictionary<string, string> opt, string key, string label, string? def)
    {
        if (opt.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) && v != "true") return v;
        string suffix = def is null ? "" : $" [{def}]";
        Console.Write($"{label}{suffix}: ");
        string? line = Console.ReadLine();
        return string.IsNullOrWhiteSpace(line) ? def ?? string.Empty : line.Trim();
    }

    private static string ReadSecret()
    {
        var sb = new StringBuilder();
        ConsoleKeyInfo k;
        while ((k = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter)
        {
            if (k.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
            }
            else if (!char.IsControl(k.KeyChar))
            {
                sb.Append(k.KeyChar);
                Console.Write('*');
            }
        }
        Console.WriteLine();
        return sb.ToString();
    }

    private static void PrintUsage()
    {
        Console.WriteLine("AlmProbe — prueba si se puede adjuntar evidencia a una Run del Test Lab de ALM (OTA).");
        Console.WriteLine();
        Console.WriteLine("Uso:");
        Console.WriteLine("  dotnet run --project tools/AlmProbe -- --run <RUN_ID> --file <ruta>");
        Console.WriteLine();
        Console.WriteLine("Opcionales (si no se pasan, se preguntan):");
        Console.WriteLine($"  --url <qcbin>     (def: {DefaultUrl})");
        Console.WriteLine($"  --domain <dom>    (def: {DefaultDomain})");
        Console.WriteLine($"  --project <proj>  (def: {DefaultProject})");
        Console.WriteLine("  --user <usuario>  (def: usuario de Windows)");
        Console.WriteLine();
        Console.WriteLine("La contraseña SIEMPRE se pide en runtime (sin eco), no se guarda ni se acepta por argumento.");
    }
}
