using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AstroHybrid.App.Launcher;
using AstroHybrid.App.Models;
using AstroHybrid.App.Services;

namespace AstroHybrid.App
{
    // Entry point. The launcher is the classic PC-port pattern: a title window (Play / Options / Quit) and a
    // tabbed "Setup" dialog with Set To Default / Ok / Cancel, as Tomb Raider (2013-2018), the Sony PC ports
    // and GR2port use. Command-line modes stay compatible with RecompLauncher and scripts:
    //   --setup "<dump>"   headless setup     --play / -nolauncher   start the game with the saved settings
    //   --remove-game      remove the build   --options              open only the Setup dialog
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Fatal(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, e) => { Log.Exception(e.Exception); e.SetObserved(); };

            var root = RootDirectory;
            Directory.CreateDirectory(Path.Combine(root, "Build"));

            if (args.Length == 2 && args[0] == "--setup")
                return RunSync(() => HeadlessSetupAsync(root, args[1]));
            if (args.Length == 1 && (args[0] == "--play" || args[0].Equals("-nolauncher", StringComparison.OrdinalIgnoreCase)))
                return RunSync(() => HeadlessPlayAsync(root));
            // --env: prints the environment Play gives the game (KEY=VALUE lines), for benchmarks and bug reports.
            if (args.Length == 1 && args[0] == "--env")
            {
                var settings = new SettingsManager(root).Load();
                var hardware = new HardwareDetector().DetectHardware();
                hardware.SelectGpu(settings.Gpu);
                foreach (var kvp in new LauncherService(root).GameEnvironment(settings, hardware))
                    Console.Out.WriteLine($"{kvp.Key}={kvp.Value}");
                return 0;
            }
            if (args.Length == 1 && args[0] == "--remove-game")
                return RunSync(async () => { await new InstallationManager(root).UninstallAsync(true); return 0; });

            // --update-rarity: only the trophy rarity update window (PSNProfiles), then exit.
            if (args.Length == 1 && args[0] == "--update-rarity")
            {
                using var update = new RarityUpdateDialog(Path.Combine(root, "Build", Trophies.RarityFile));
                return update.ShowDialog() == DialogResult.OK ? 0 : 1;
            }

            var context = new LauncherContext(root);
            int optionsAt = Array.IndexOf(args, "--options");
            if (optionsAt >= 0)
            {
                // --options [tab]: only the Setup dialog, optionally on a tab ("Trophies", "Game Files", ...).
                using var dialog = new SetupDialog(context, optionsAt + 1 < args.Length ? args[optionsAt + 1] : null);
                return dialog.ShowDialog() == DialogResult.OK ? 0 : 1;
            }

            using var title = new TitleWindow(context);
            Application.Run(title);
            return 0;
        }

        private static int RunSync(Func<Task<int>> work)
        {
            try { return Task.Run(work).GetAwaiter().GetResult(); }
            catch (Exception ex) { Log.Exception(ex); return 2; }
        }

        private static async Task<int> HeadlessSetupAsync(string root, string dump)
        {
            var log = Path.Combine(root, "Logs", "setup.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            var progress = new SyncProgress<(int Percent, string Message)>(p =>
            {
                File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {p.Percent,3}% {p.Message}\r\n");
                // "progress 0.40 Text" lines for RecompLauncher's setup screen.
                try
                {
                    Console.Out.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "progress {0:0.00} {1}", Math.Max(0, Math.Min(100, p.Percent)) / 100.0, p.Message));
                    Console.Out.Flush();
                }
                catch { }
            });
            try
            {
                var features = await new GameSetup(root).RunAsync(dump, progress);
                var manager = new SettingsManager(root);
                var settings = manager.Load();
                settings.FirstRunComplete = true;
                settings.ApplyBestOnStart = true;
                settings.GameDumpPath = dump;
                settings.GameVersion = features.Version;
                settings.GameTitleId = features.TitleId;
                manager.Save(settings);
                return 0;
            }
            catch (Exception ex)
            {
                File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] FAILED: {ex}\r\n");
                return 2;
            }
        }

        private static async Task<int> HeadlessPlayAsync(string root)
        {
            var manager = new SettingsManager(root);
            var settings = manager.Load();
            settings.ApplyBestOnStart = false;
            if (string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE"), "bigpicture", StringComparison.OrdinalIgnoreCase))
                settings.Fullscreen = true;
            var hardware = new HardwareDetector().DetectHardware();
            hardware.SelectGpu(settings.Gpu);
            settings.Sanitize(hardware.SupportsDlss, hardware.SupportsFrameGeneration, hardware.SupportsReflex,
                              hardware.MaxFrameGenMultiplier, supportsXess: hardware.SupportsXess);
            // No window to show shader preparation in: compile while playing.
            return await new LauncherService(root).LaunchGameAsync(settings, hardware, prepareShaders: null);
        }

        private static void Fatal(Exception? ex)
        {
            Log.Exception(ex);
            MessageBox.Show($"An unexpected error occurred:\n{ex?.Message}", "Astro Bot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // The game folder: the first folder from the exe upwards that holds Run-AstroHybrid.bat, so the
        // launcher works from the release layout and from its own build folder; else the exe's folder.
        public static string RootDirectory
        {
            get
            {
                var exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                for (var dir = new DirectoryInfo(exeDir); dir != null; dir = dir.Parent)
                    if (File.Exists(Path.Combine(dir.FullName, "Run-AstroHybrid.bat")))
                        return dir.FullName;
                return exeDir;
            }
        }
    }

    // IProgress that reports on the calling thread (headless modes have no synchronization context).
    internal sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _report;
        private readonly object _gate = new();
        public SyncProgress(Action<T> report) => _report = report;
        public void Report(T value) { lock (_gate) _report(value); }
    }

    public static class Log
    {
        public static void Debug(string message)
        {
            try
            {
                var path = Path.Combine(Program.RootDirectory, "Logs", "astrohybrid-debug.log");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
            }
            catch { }
        }

        public static void Exception(Exception? ex)
        {
            try
            {
                var path = Path.Combine(Program.RootDirectory, "Logs", "astrohybrid-error.log");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
            }
            catch { }
            Debug($"ERROR (details also in astrohybrid-error.log): {ex}");
        }
    }
}
