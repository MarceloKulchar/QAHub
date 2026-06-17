using System.IO;
using System.Windows;
using System.Windows.Threading;
using QAHub.Core;
using QAHub.Core.Interfaces;
using QAHub.Engine;
using WinForms = System.Windows.Forms;

namespace QAHub.Shell;

/// <summary>
/// Punto de entrada del "Motor Ciego". La app no tiene ventana principal:
/// vive en la bandeja del sistema y responde a hotkeys globales. La ventana
/// de sesión solo aparece a demanda.
///
/// Composición manual de servicios (MVP). Camino de evolución: migrar a
/// Microsoft.Extensions.Hosting + DI cuando se integren los Pilares 2 y 3.
/// </summary>
public partial class App : Application
{
    // --- Servicios (composición manual del MVP) ---
    private ICaptureService _capture = null!;
    private IWatermarkService _watermark = null!;
    private IEvidenceStore _store = null!;
    private IExporter _wordExporter = null!;
    private IExporter _pdfExporter = null!;
    private EvidencePipeline _pipeline = null!;
    private AppConfig _config = null!;

    private GlobalHotkeyManager? _hotkeys;
    private WinForms.NotifyIcon? _trayIcon;
    private SessionWindow? _sessionWindow;
    private bool _capturing; // evita reentradas si el usuario martilla el hotkey

    private Mutex? _instanceMutex;

    // Señal entre procesos: un segundo lanzamiento "despierta" a la instancia viva
    // para que muestre su ventana, en vez de abrir un cartel y cerrarse.
    private const string ShowWindowSignal = @"Local\QAHub_ShowWindow";
    private EventWaitHandle? _showEvent;

    /// <summary>Escucha pedidos de "mostrar ventana" de futuros lanzamientos (instancia única amigable).</summary>
    private void StartShowWindowListener()
    {
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowSignal);
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        _showEvent.WaitOne();
                        Dispatcher.Invoke(ShowSessionWindow);
                    }
                    catch { /* durante el cierre el Dispatcher puede no estar disponible */ }
                }
            })
            { IsBackground = true, Name = "QAHub-ShowWindowListener" };
            thread.Start();
        }
        catch (Exception ex)
        {
            Log.Error("Could not start the show-window listener.", ex);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        RegisterExceptionLogging();
        base.OnStartup(e);
        Log.Info("QA Hub startup.");

        // Instancia única: dos procesos competirían por los hotkeys globales
        // (el segundo fallaría silenciosamente al registrarlos).
        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\QAHub_SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // No somos dueños del mutex: disponer sin liberar (ReleaseMutex lanzaría).
            _instanceMutex.Dispose();
            _instanceMutex = null;

            // En vez de un cartel que parece un crash, le pedimos a la instancia que
            // ya corre que traiga su ventana al frente (UX de instancia única estándar).
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowWindowSignal, out var ev)) { ev.Set(); ev.Dispose(); }
            }
            catch { /* si no se puede señalar, igual salimos sin molestar */ }

            Log.Info("Second instance: asked the running one to show its window, then exiting.");
            Shutdown();
            return;
        }

        // Primera instancia: escuchamos pedidos de "mostrar ventana" de futuros lanzamientos.
        StartShowWindowListener();

        try
        {
            AppPaths.EnsureCreated();
            _config = AppConfig.Load();
            ThemeManager.Apply(_config.DarkMode);

            // Clave de la cadena de registros: si DPAPI no está disponible, la app
            // sigue operando (capturar nunca se bloquea) pero los registros quedan
            // sin firma y "Verificar todo" lo reporta.
            byte[]? integrityKey = null;
            try
            {
                integrityKey = DpapiIntegrityKey.GetOrCreate();
            }
            catch (Exception ex)
            {
                Log.Error("Integrity key unavailable; evidence records will be stored unsigned.", ex);
            }

            _capture = new GdiCaptureService();
            _watermark = new AuditWatermarkService();
            _store = new SqliteEvidenceStore(AppPaths.Database, integrityKey);
            _wordExporter = new DocxExporter();
            _pdfExporter = new PdfExporter();
            _pipeline = new EvidencePipeline(_store, _watermark);

            InitializeTrayIcon();
            RegisterHotkeys();

            // Abrir la ventana de sesión directamente al iniciar (además de quedar en
            // la bandeja). El usuario espera ver el programa, no solo el ícono.
            ShowSessionWindow();

            Toast.Show("QA Hub activo",
                $"{_config.HotkeyFullScreen}: pantalla completa  |  {_config.HotkeyRegion}: región");
        }
        catch (Exception fatal)
        {
            ReportFatalStartup(fatal);
        }
    }

    /// <summary>
    /// Un fallo de arranque (DB, migración, recursos) no debe morir en silencio:
    /// lo dejamos en el log, en un archivo de texto visible y en un cuadro de
    /// diálogo, así se puede diagnosticar (sobre todo en VDIs sin consola).
    /// </summary>
    private void ReportFatalStartup(Exception fatal)
    {
        Log.Error("Fatal startup error.", fatal);
        string details = $"QA Hub no pudo iniciar.\n\n{fatal.GetType().Name}: {fatal.Message}\n\n{fatal}";
        try
        {
            string file = Path.Combine(AppPaths.LogsRoot, "startup-error.txt");
            File.WriteAllText(file, $"{DateTimeOffset.Now:O}\n{details}");
        }
        catch { /* si ni siquiera podemos escribir, igual mostramos el diálogo */ }

        MessageBox.Show(details, "QA Hub — Error de arranque", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown();
    }

    // ---------------- Bandeja del sistema ----------------

    private void InitializeTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Ver sesión actual", null, (_, _) => ShowSessionWindow());
        menu.Items.Add("Configuración", null, (_, _) => Dispatcher.Invoke(ShowSettingsWindow));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Capturar pantalla completa", null, (_, _) => Dispatcher.Invoke(CaptureFullScreen));
        menu.Items.Add("Capturar región", null, (_, _) => Dispatcher.Invoke(CaptureRegion));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Shutdown());

        _trayIcon = new WinForms.NotifyIcon
        {
            // MVP: ícono del sistema. Fase 6: reemplazar por .ico corporativo embebido.
            Icon = System.Drawing.SystemIcons.Application,
            Text = "QA Hub — Recolector de evidencia",
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.DoubleClick += (_, _) => ShowSessionWindow();
    }

    private void ShowSessionWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (_sessionWindow is { IsLoaded: true })
            {
                if (_sessionWindow.WindowState == WindowState.Minimized)
                    _sessionWindow.WindowState = WindowState.Normal;
                _sessionWindow.RefreshGrid();
                _sessionWindow.Show();
                _sessionWindow.Activate();
                // "Rebote" de Topmost para traerla realmente al frente.
                _sessionWindow.Topmost = true;
                _sessionWindow.Topmost = false;
                return;
            }

            _sessionWindow = new SessionWindow(_store, _wordExporter, _pdfExporter, _pipeline, _capture, _config, ShowSettingsWindow);
            _sessionWindow.Closed += (_, _) => _sessionWindow = null;
            _sessionWindow.Show();
        });
    }

    private void ShowSettingsWindow()
    {
        var settings = new SettingsWindow(_config)
        {
            Owner = _sessionWindow
        };

        if (settings.ShowDialog() != true)
            return;

        RegisterHotkeys();
        _sessionWindow?.UpdateHotkeysLabel(_config);
        Toast.Show("Configuración guardada", "Los atajos se registraron nuevamente.");
        Log.Info("Configuration saved and hotkeys reloaded.");
    }

    // ---------------- Hotkeys ----------------

    private void RegisterHotkeys()
    {
        _hotkeys?.Dispose();
        _hotkeys = new GlobalHotkeyManager();

        bool okFull = _hotkeys.TryRegister(_config.HotkeyFullScreen, () => Dispatcher.Invoke(CaptureFullScreen));
        bool okRegion = _hotkeys.TryRegister(_config.HotkeyRegion, () => Dispatcher.Invoke(CaptureRegion));

        if (!okFull || !okRegion)
        {
            // Conflicto: otro proceso posee el atajo. No abortamos: informamos y
            // el usuario puede capturar desde el menú de bandeja o cambiar
            // config.json (%LOCALAPPDATA%\QAHub\config.json) y reiniciar.
            string failed = string.Join(", ",
                new[] { okFull ? null : _config.HotkeyFullScreen, okRegion ? null : _config.HotkeyRegion }
                    .Where(s => s is not null));

            Toast.Show("Conflicto de atajos",
                $"No se pudo registrar: {failed}. Otro programa ya usa ese atajo. " +
                "Edite config.json y reinicie, o use el menú de la bandeja.", isError: true);
            Log.Error($"Hotkey registration conflict: {failed}.");
        }
        else
        {
            Log.Info($"Hotkeys registered: {_config.HotkeyFullScreen}, {_config.HotkeyRegion}.");
        }
    }

    // ---------------- Flujos de captura ----------------

    /// <summary>
    /// Captura full-screen: NUNCA muestra UI, no roba el foco, solo confirma
    /// con un balloon tip. Este es el contrato del "Motor Ciego".
    /// </summary>
    private void CaptureFullScreen()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            byte[] raw = _capture.CaptureFullScreen();
            var evidence = _pipeline.Process(raw, "full");

            Toast.Show("Evidencia capturada",
                $"#{evidence.Id} guardada en la sesión activa.");
            Log.Info($"Captured full-screen evidence #{evidence.Id}: {evidence.FilePath}.");

            _sessionWindow?.RefreshGrid();
        }
        catch (Exception ex)
        {
            Toast.Show("Error de captura", ex.Message, isError: true);
            Log.Error("Full-screen capture failed.", ex);
        }
        finally
        {
            _capturing = false;
        }
    }

    /// <summary>
    /// Captura por región: congela la pantalla (screenshot previo) y muestra
    /// el overlay de selección sobre esa imagen estática.
    /// </summary>
    private void CaptureRegion()
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            byte[] frozen = _capture.CaptureFullScreen();

            var overlay = new RegionOverlayWindow(frozen);
            bool? result = overlay.ShowDialog();

            if (result == true && overlay.SelectedRegion is { } r)
            {
                byte[] cropped = _capture.CropRegion(frozen, r.X, r.Y, r.Width, r.Height);

                // Mismo comportamiento que el botón "Capturar región" de la
                // ventana: si está activo "Anotar al capturar", se abre el editor
                // sobre la región congelada antes de guardar. (La región ya es un
                // flujo interactivo, así que no rompe el contrato del Motor Ciego;
                // la captura full-screen por hotkey sigue siendo 100% ciega.)
                byte[] finalPng = cropped;
                if (_config.AnnotateAfterCapture)
                {
                    var editor = new AnnotationWindow(cropped) { Owner = _sessionWindow };
                    if (editor.ShowDialog() != true || editor.ResultPng is not { } annotated)
                    {
                        Log.Info("Region capture (hotkey) discarded: annotation cancelled.");
                        return;
                    }
                    finalPng = annotated;
                }

                var evidence = _pipeline.Process(finalPng, "region", region: r);

                Toast.Show("Evidencia capturada",
                    $"#{evidence.Id} (región {r.Width}x{r.Height}px) guardada.");
                Log.Info($"Captured region evidence #{evidence.Id}: {evidence.FilePath}.");

                _sessionWindow?.RefreshGrid();
            }
        }
        catch (Exception ex)
        {
            Toast.Show("Error de captura", ex.Message, isError: true);
            Log.Error("Region capture failed.", ex);
        }
        finally
        {
            _capturing = false;
        }
    }

    // ---------------- Cierre limpio ----------------

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeys?.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        _showEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        Log.Info("QA Hub exit.");

        base.OnExit(e);
    }

    private void RegisterExceptionLogging()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled AppDomain exception.", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled dispatcher exception.", e.Exception);
        try
        {
            File.WriteAllText(Path.Combine(AppPaths.LogsRoot, "last-error.txt"),
                $"{DateTimeOffset.Now:O}\n{e.Exception}");
        }
        catch { /* best effort */ }
        // Cuadro visible (un toast puede no aparecer si la bandeja aún no está lista).
        MessageBox.Show($"Ocurrió un error inesperado:\n\n{e.Exception.Message}\n\n" +
            "El detalle quedó en %LOCALAPPDATA%\\QAHub\\logs\\last-error.txt",
            "QA Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
