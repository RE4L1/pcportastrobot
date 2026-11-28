using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AstroHybrid.App.Models;
using AstroHybrid.App.Services;

namespace AstroHybrid.App.Launcher
{
    // Everything the two launcher windows share: the settings file, the PC's hardware, the installation and the
    // game's own key art (read from the player's dump; none is shipped with the launcher).
    public sealed class LauncherContext
    {
        public string Root { get; }
        public SettingsManager SettingsManager { get; }
        public AppSettings Settings { get; private set; }
        public LauncherService Launcher { get; }
        public InstallationManager Installation { get; }

        private HardwareInfo? _hardware;
        private Image? _keyArt;
        private bool _keyArtTried;

        public LauncherContext(string root)
        {
            Root = root;
            SettingsManager = new SettingsManager(root);
            Settings = SettingsManager.Load();
            Launcher = new LauncherService(root);
            Installation = new InstallationManager(root);

            // A game already set up in Build\RunHybrid is used as it is.
            if (!Settings.FirstRunComplete && IsInstalled)
            {
                Settings.FirstRunComplete = true;
                SettingsManager.Save(Settings);
            }
        }

        public HardwareInfo Hardware
        {
            get
            {
                if (_hardware == null)
                {
                    try { _hardware = new HardwareDetector().DetectHardware(); }
                    catch (Exception ex) { Log.Exception(ex); _hardware = new HardwareInfo(); }
                    _hardware.SelectGpu(Settings.Gpu);
                    if (Settings.ApplyBestOnStart && IsInstalled)
                    {
                        Settings.ApplyBestOnStart = false;
                        ApplyBest(Settings, _hardware);
                    }
                    ResolveAuto(Settings, _hardware);
                    Sanitize(Settings);
                    SettingsManager.Save(Settings);
                }
                return _hardware;
            }
        }

        public string RunHybrid => Path.Combine(Root, "Build", "RunHybrid");

        public bool IsInstalled =>
            File.Exists(Path.Combine(RunHybrid, "AstroBot.exe")) && File.Exists(Path.Combine(RunHybrid, "kyty_gpu.dll"));

        public void Reload() => Settings = SettingsManager.Load();

        public void Save(AppSettings settings)
        {
            Sanitize(settings);
            SettingsManager.Save(settings);
            Settings = settings;
        }

        public void Sanitize(AppSettings s)
        {
            var hw = _hardware;
            bool fsrFg = LauncherService.FsrFrameGenRuntimeAvailable(Root);
            if (hw != null)
                s.Sanitize(hw.SupportsDlss, hw.SupportsFrameGeneration, hw.SupportsReflex, hw.MaxFrameGenMultiplier, fsrFg, hw.SupportsXess);
            else
                s.Sanitize(supportsFsrFrameGen: fsrFg);
        }

        // Defaults for this PC (Set To Default): graphics picked for the card and screen, CPU tuning for the processor.
        public AppSettings Defaults()
        {
            var keep = Settings;
            var d = new AppSettings
            {
                InstallPath = keep.InstallPath,
                GameDumpPath = keep.GameDumpPath,
                GameVersion = keep.GameVersion,
                GameTitleId = keep.GameTitleId,
                InstallationManifest = keep.InstallationManifest,
                FirstRunComplete = keep.FirstRunComplete,
                LastLaunched = keep.LastLaunched,
                Language = -1,
            };
            ApplyBest(d, Hardware);
            ResolveAuto(d, Hardware);
            Sanitize(d);
            return d;
        }

        public static void ApplyBest(AppSettings s, HardwareInfo pc)
        {
            var best = PickBest(pc);
            s.Lighting = 0;
            s.Fps = 0;
            s.Speed = 0;
            s.Size = best.Size;
            s.Ultrawide = best.Ultrawide;
            s.Fullscreen = true;
            s.Upscale = best.Upscale;
            s.FrameGenMode = best.FrameGen;
            s.FrameGenTarget = best.Target;
            s.LowLatency = best.LowLatency;
            s.UpscaleAuto = true;
            s.FrameGenAuto = true;
            s.Controller = 0;
            s.RumblePercent = 70;
            s.Rumble = RumbleSetting.ToLegacyIndex(70);
            s.CpuTuning = 1; // runtime defaults; the experimental profile measured no gain
        }

        public static void ResolveAuto(AppSettings s, HardwareInfo pc)
        {
            var best = PickBest(pc);
            if (s.UpscaleAuto) s.Upscale = best.Upscale;
            if (s.FrameGenAuto)
            {
                bool wasOff = s.FrameGenMode == 0;
                s.FrameGenMode = s.Upscale != 1 ? 0 : best.FrameGen;
                if (wasOff && s.FrameGenMode != 0) s.FrameGenTarget = best.Target;
            }
            if (s.Upscale != 1) s.FrameGenMode = 0;
            if (s.FrameGenMode != 0) s.FsrFrameGen = false;
        }

        public static (int Size, bool Ultrawide, int Upscale, int FrameGen, int Target, bool LowLatency) PickBest(HardwareInfo pc)
        {
            var best = (Size: 2, Ultrawide: false, Upscale: 0, FrameGen: 0, Target: 2, LowLatency: false);
            var aspect = pc.ScreenHeight > 0 ? (double)pc.ScreenWidth / pc.ScreenHeight : 16.0 / 9.0;
            if (aspect >= 3.2)
            {
                best.Ultrawide = true;
                best.Size = pc.ScreenWidth >= 5120 && pc.ScreenHeight >= 1440 ? 6 : pc.ScreenWidth >= 3840 && pc.ScreenHeight >= 1080 ? 7 : 4;
            }
            else if (aspect >= 2.1)
            {
                best.Ultrawide = true;
                best.Size = pc.ScreenWidth >= 5120 && pc.ScreenHeight >= 2160 ? 8 : pc.ScreenWidth >= 3440 && pc.ScreenHeight >= 1440 ? 5 : 4;
            }
            else
            {
                foreach (var i in new[] { 0, 1, 2, 3, 9 })
                {
                    var p = AppSettings.ResolutionPresets[i];
                    if (p.Width <= pc.ScreenWidth && p.Height <= pc.ScreenHeight) best.Size = i;
                }
            }
            int vramMb = pc.SelectedGpu?.VramMb ?? 0;
            if (vramMb > 0 && vramMb < 11 * 1024)
            {
                if (best.Size == 9) best.Size = 3;
                if (best.Size == 8) best.Size = 5;
            }
            if (pc.RtxSeries >= 20) { best.Upscale = 1; best.LowLatency = true; }
            else if (pc.GpuVendor == "Intel" && pc.SupportsXess) best.Upscale = 3;
            if (pc.RtxSeries >= 40)
            {
                best.FrameGen = 1;
                int goal = pc.RtxSeries >= 50 && pc.RefreshRate >= 120 ? 120 : pc.RtxSeries >= 50 && pc.RefreshRate >= 90 ? 90 : 60;
                best.Target = Array.IndexOf(new[] { 0, 50, 60, 90, 120, 144, 165 }, goal);
                if (best.Target < 0) best.Target = 2;
            }
            return best;
        }

        // pic0.png from the player's own dump (sce_sys), decoded once at a size that fits the window.
        public Image? KeyArt
        {
            get
            {
                if (_keyArtTried) return _keyArt;
                _keyArtTried = true;
                var roots = new[] { Settings.GameDumpPath, Path.Combine(RunHybrid, "app0") };
                foreach (var root in roots)
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    foreach (var name in new[] { "pic0.png", "pic1.png" })
                    {
                        try
                        {
                            var file = Path.Combine(root, "sce_sys", name);
                            if (!File.Exists(file)) continue;
                            using var full = Image.FromFile(file);
                            var w = 1280;
                            var h = (int)Math.Round(full.Height * (w / (double)full.Width));
                            var small = new Bitmap(w, h);
                            using (var g = Graphics.FromImage(small))
                            {
                                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                g.DrawImage(full, 0, 0, w, h);
                            }
                            return _keyArt = small;
                        }
                        catch (Exception ex) { Log.Debug($"key art {name}: {ex.Message}"); }
                    }
                }
                return null;
            }
        }

        public static string BuildLabel
        {
            get
            {
                var v = typeof(LauncherContext).Assembly.GetName().Version;
                var info = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                    typeof(LauncherContext).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                return "AstroHybrid build " + (info?.InformationalVersion ?? v?.ToString() ?? "dev");
            }
        }
    }
}
