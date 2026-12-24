using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Dialogs;
using PesajeProCamion.App.UI.Main;
using PesajeProCamion.Data.Configuration;
using PesajeProCamion.Data.Migration;
using PesajeProCamion.Data.Schema;
using PesajeProCamion.Domain.Diagnostics;

namespace PesajeProCamion.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Soporte CLI para migración directa desatendida: --migrate "<origen.gdb>" "<destino.fdb>"
        if (args.Length >= 3 && string.Equals(args[0], "--migrate", StringComparison.OrdinalIgnoreCase))
        {
            return RunCliMigrationAsync(args[1], args[2]).GetAwaiter().GetResult();
        }

        // Soporte CLI para diagnóstico remoto UNC/TCP: --probe "<ruta_unc_o_host>" [usuario] [clave]
        if (args.Length >= 2 && string.Equals(args[0], "--probe", StringComparison.OrdinalIgnoreCase))
        {
            string u = args.Length >= 3 ? args[2] : "SYSDBA";
            string p = args.Length >= 4 ? args[3] : "masterkey";
            return RunCliProbeAsync(args[1], u, p).GetAwaiter().GetResult();
        }

        bool testMode = args.Any(a => string.Equals(a, "/TEST", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--test", StringComparison.OrdinalIgnoreCase));
        bool noSplash = args.Any(a => string.Equals(a, "--nosplash", StringComparison.OrdinalIgnoreCase));

        ApplicationConfiguration.Initialize();
        RegisterGlobalExceptionHandlers();
        AppLogger.Info("Startup", $"Iniciando PesajeProCamion {AppVersionInfo.Tag} (TestMode={testMode}, Portable={AppConfigStore.IsPortableMode}).");

        using var singleUiMutex = !testMode
            ? new Mutex(true, @"Local\PesajeProCamion_ActiveUiSession", out bool isPrimaryUiInstance)
            : null;
        bool hasPrimaryMutex = testMode || singleUiMutex is not null;
        bool allowSerialOpen = true;
        if (!testMode && singleUiMutex is not null && !WaitHandleIsPrimary(singleUiMutex))
        {
            hasPrimaryMutex = false;
            DialogResult dupChoice = MessageBox.Show(
                "Ya existe otra instancia de PesajeProCamion ejecutándose en este equipo (posiblemente ocupando el visor serial COM).\r\n\r\n" +
                "¿Desea abrir esta segunda ventana SIN bloquear el puerto COM (Modo Consulta / Simulación)?\r\n\r\n" +
                "• Sí = Abrir sin ocupar puerto COM (recomendado).\r\n" +
                "• No = Intentar abrir puerto COM normalmente.\r\n" +
                "• Cancelar = Cerrar esta segunda ventana.",
                "Instancia Activa — Protección Puerto COM",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Information);

            if (dupChoice == DialogResult.Cancel)
            {
                return 0;
            }
            if (dupChoice == DialogResult.Yes)
            {
                allowSerialOpen = false;
            }
        }

        SplashForm? splash = null;
        if (!noSplash)
        {
            splash = new SplashForm();
            splash.Show();
            splash.UpdateProgress(30, "Cargando configuración local y políticas...");
        }

        DatabaseSettings settings = AppConfigStore.LoadDatabaseSettings();
        splash?.UpdateProgress(65, $"Verificando conexión Firebird ({settings.DataSource}:{settings.Port})...");
        TryEnsureDefaultDatabase(settings);

        using var services = new AppServices(settings, testMode) { AllowSerialOpen = allowSerialOpen };
        void ForceReleaseSerialOnExit(object? _, EventArgs __) => services.Scale.Close();
        EventHandler appExitHandler = ForceReleaseSerialOnExit;
        EventHandler procExitHandler = ForceReleaseSerialOnExit;
        SessionEndingEventHandler sessionEndHandler = (_, _) => services.Scale.Close();
        Application.ApplicationExit += appExitHandler;
        AppDomain.CurrentDomain.ProcessExit += procExitHandler;
        SystemEvents.SessionEnding += sessionEndHandler;

        try
        {
            splash?.UpdateProgress(100, "Interfaz corporativa lista.");
            splash?.Close();
            splash?.Dispose();

            using var login = new LoginForm(services);
            if (login.ShowDialog() != DialogResult.OK || services.UsuarioActual is null)
            {
                return 0;
            }

            using var main = new MainShellForm(services, login.SelectedModuleId);
            Application.Run(main);
            return 0;
        }
        finally
        {
            services.Scale.Close();
            Application.ApplicationExit -= appExitHandler;
            AppDomain.CurrentDomain.ProcessExit -= procExitHandler;
            SystemEvents.SessionEnding -= sessionEndHandler;
            if (hasPrimaryMutex && singleUiMutex is not null)
            {
                try { singleUiMutex.ReleaseMutex(); } catch (ApplicationException) { /* mutex ya liberado */ }
            }
        }
    }

    private static bool WaitHandleIsPrimary(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private static void RegisterGlobalExceptionHandlers()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowFatalModal("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                AppLogger.Critical("AppDomain", "Excepción crítica no controlada.", ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLogger.ErrorCorrelated("TaskScheduler", "Excepción asíncrona no observada.", e.Exception);
            e.SetObserved();
        };
    }

    private static void ShowFatalModal(string source, Exception ex)
    {
        string corrId = AppLogger.Critical(source, "Error inesperado en tiempo de ejecución.", ex);
        DialogResult res = MessageBox.Show(
            $"Se produjo un error inesperado al procesar la operación.\r\n\r\nCódigo de referencia: {corrId}\r\nEl detalle técnico sanitizado quedó registrado en los Logs de Errores.\r\n¿Desea abrir el Visor de Logs ahora?",
            "Control de Errores — PesajeProCamion",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Error);
        if (res == DialogResult.Yes)
        {
            using var dlg = new ErrorLogViewerDialog();
            dlg.ShowDialog();
        }
    }

    private static void TryEnsureDefaultDatabase(DatabaseSettings settings)
    {
        try
        {
            if (string.Equals(settings.DataSource, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(settings.DatabasePath))
                {
                    FirebirdSchemaManager.EnsureDatabaseInitializedAsync(settings).GetAwaiter().GetResult();
                }
                else
                {
                    FirebirdSchemaManager.EnsureBarriagadaAdminAsync(settings).GetAwaiter().GetResult();
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Startup", $"BD por defecto no inicializada en arranque: {ex.Message}");
        }
    }

    private static async Task<int> RunCliMigrationAsync(string gdbPath, string fdbPath)
    {
        var target = new DatabaseSettings
        {
            DataSource = "localhost",
            Port = 3050,
            DatabasePath = Path.GetFullPath(fdbPath),
            UserId = "SYSDBA",
            Password = "masterkey"
        };

        MigrationAuditReport report = await Ods9Migrator.MigrateAsync(gdbPath, target, hashPasswords: true, overwriteTarget: true).ConfigureAwait(false);
        Console.WriteLine($"ODS {report.SourceOdsVersion} -> Firebird OK: {report.TargetDatabase}");
        foreach ((string tbl, int count) in report.TableRowCounts.OrderBy(k => k.Key))
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {tbl,-16}: {count}"));
        }
        foreach (string finding in report.Findings)
        {
            Console.WriteLine($"  [AUDIT] {finding}");
        }
        return 0;
    }

    private static async Task<int> RunCliProbeAsync(string rawPath, string user, string password)
    {
        var baseSettings = new DatabaseSettings
        {
            DataSource = "localhost",
            Port = 3050,
            DatabasePath = rawPath,
            UserId = user,
            Password = password
        };
        DatabaseProbeResult res = await RemoteDatabaseResolver.ResolveAndProbeAsync(baseSettings, rawPath, autoDetectDialectAndCharset: true).ConfigureAwait(false);
        foreach (string line in res.AttemptLog)
        {
            Console.WriteLine(line);
        }
        Console.WriteLine(res.Success
            ? $"PROBE_OK host={res.ResolvedSettings.DataSource} db={res.ResolvedSettings.DatabasePath} dialect={res.ResolvedSettings.Dialect} charset={res.ResolvedSettings.Charset} pesajes={res.TotalPesajes}"
            : $"PROBE_FAIL {res.ErrorMessage}");
        return res.Success ? 0 : 2;
    }
}
