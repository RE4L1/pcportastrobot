using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using AstroHybrid.App.Models;
using AstroHybrid.App.Services;

namespace AstroHybrid.App.Launcher
{
    // The "Setup" dialog of a classic PC port: key-art banner, one tab per area, a label column and a control
    // column, and Set To Default / Ok / Cancel. Edits go to a copy of the settings; Ok saves it.
    public sealed class SetupDialog : Form
    {
        public const string GameFilesTab = "Game Files";

        private readonly LauncherContext _ctx;
        private AppSettings _s;
        private readonly List<Action> _refreshers = new();
        private readonly TabControl _tabs = new();
        private bool _refreshing;

        // Game Files tab
        private TextBox _dumpBox = null!;
        private Label _fileStatus = null!;
        private ProgressBar _fileProgress = null!;
        private Button _install = null!;
        private readonly List<Control> _busyDisabled = new();
        private GameInfo? _checked;
        private bool _busy;

        private static readonly string[] Languages =
        {
            "Japanese", "English (United States)", "French (France)", "Spanish (Spain)", "German", "Italian", "Dutch",
            "Portuguese (Portugal)", "Russian", "Korean", "Chinese (Traditional)", "Chinese (Simplified)", "Finnish",
            "Swedish", "Danish", "Norwegian", "Polish", "Portuguese (Brazil)", "English (United Kingdom)", "Turkish",
            "Spanish (Latin America)", "Arabic", "French (Canada)", "Czech", "Hungarian", "Greek", "Romanian", "Thai",
            "Vietnamese", "Indonesian", "Ukrainian",
        };

        public SetupDialog(LauncherContext ctx, string? startTab = null)
        {
            _ctx = ctx;
            _s = Clone(ctx.Settings);
            _ = ctx.Hardware; // detect once, before the controls are filled

            Text = "Astro Bot - Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(774, 506);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var banner = new BannerPanel(ctx.KeyArt) { Location = new Point(0, 0), Size = new Size(774, 86) };
            Controls.Add(banner);

            _tabs.Location = new Point(8, 94);
            _tabs.Size = new Size(758, 362);
            Controls.Add(_tabs);

            BuildDisplayTab();
            BuildGraphicsTab();
            BuildControllerTab();
            BuildGameplayTab();
            BuildCpuTab();
            BuildTrophiesTab();
            BuildGameFilesTab();

            var setDefault = new Button { Text = "Set To Default", Location = new Point(8, 468), Size = new Size(130, 26) };
            setDefault.Click += (s, e) => { _s = _ctx.Defaults(); RefreshAll(); };
            var ok = new Button { Text = "Ok", Location = new Point(560, 468), Size = new Size(100, 26), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Location = new Point(666, 468), Size = new Size(100, 26), DialogResult = DialogResult.Cancel };
            ok.Click += (s, e) => _ctx.Save(_s);
            Controls.AddRange(new Control[] { setDefault, ok, cancel });
            _busyDisabled.AddRange(new Control[] { setDefault, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;

            if (startTab != null)
                foreach (TabPage page in _tabs.TabPages)
                    if (page.Text == startTab) _tabs.SelectedTab = page;

            FormClosing += (s, e) => { if (_busy) e.Cancel = true; };
            RefreshAll();
        }

        private static AppSettings Clone(AppSettings s) =>
            System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(s))!;

        private void RefreshAll()
        {
            _refreshing = true;
            try { foreach (var r in _refreshers) r(); }
            finally { _refreshing = false; }
        }

        // ---- layout helpers ---------------------------------------------------------------------------------

        private TableLayoutPanel NewTab(string title)
        {
            var page = new TabPage(title) { UseVisualStyleBackColor = true, Padding = new Padding(10) };
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoScroll = true,
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
            page.Controls.Add(grid);
            _tabs.TabPages.Add(page);
            return grid;
        }

        private static void Row(TableLayoutPanel grid, Control? label, Control control)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            if (label != null) grid.Controls.Add(label, 0, row);
            grid.Controls.Add(control, 1, row);
        }

        private static Label RowLabel(string text) =>
            new() { Text = text, AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

        private ComboBox Combo(TableLayoutPanel grid, string label, string[] items, Func<int> get, Action<int> set,
                               Func<bool>? enabled = null, string? tip = null)
        {
            var lbl = RowLabel(label);
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290, Anchor = AnchorStyles.Left };
            box.Items.AddRange(items);
            box.SelectedIndexChanged += (s, e) =>
            {
                if (_refreshing || box.SelectedIndex < 0) return;
                set(box.SelectedIndex);
                RefreshAll();
            };
            _refreshers.Add(() =>
            {
                int i = get();
                box.SelectedIndex = i >= 0 && i < box.Items.Count ? i : -1;
                bool on = enabled?.Invoke() ?? true;
                box.Enabled = on;
                lbl.Enabled = on;
            });
            if (tip != null) { var t = new ToolTip(); t.SetToolTip(box, tip); t.SetToolTip(lbl, tip); }
            Row(grid, lbl, box);
            return box;
        }

        private CheckBox Check(TableLayoutPanel grid, string label, Func<bool> get, Action<bool> set,
                               Func<bool>? enabled = null, string? tip = null)
        {
            var box = new CheckBox { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            box.CheckedChanged += (s, e) =>
            {
                if (_refreshing) return;
                set(box.Checked);
                RefreshAll();
            };
            _refreshers.Add(() =>
            {
                box.Checked = get();
                box.Enabled = enabled?.Invoke() ?? true;
            });
            if (tip != null) new ToolTip().SetToolTip(box, tip);
            Row(grid, null, box);
            return box;
        }

        private void Info(TableLayoutPanel grid, string label, Func<string> text)
        {
            var value = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText };
            _refreshers.Add(() => value.Text = text());
            Row(grid, RowLabel(label), value);
        }

        // Picks the value list index closest to a stored value.
        private static int Nearest(int[] values, int value)
        {
            int best = 0;
            for (int i = 1; i < values.Length; i++)
                if (Math.Abs(values[i] - value) < Math.Abs(values[best] - value)) best = i;
            return best;
        }

        // ---- tabs -------------------------------------------------------------------------------------------

        private static readonly int[] Aspects = { 16, 21, 32 };

        private int[] SizesForAspect(int aspect) =>
            Enumerable.Range(0, AppSettings.ResolutionPresets.Length)
                      .Where(i => AppSettings.ResolutionPresets[i].AspectRatio == aspect)
                      .OrderBy(i => AppSettings.ResolutionPresets[i].Width * AppSettings.ResolutionPresets[i].Height)
                      .ToArray();

        private void BuildDisplayTab()
        {
            var g = NewTab("Display");
            var hw = _ctx.Hardware;

            Check(g, "Fullscreen", () => _s.Fullscreen, v => _s.Fullscreen = v);
            Check(g, "Keep aspect ratio when the window is resized", () => _s.KeepAspect, v => _s.KeepAspect = v,
                tip: "Black bars instead of stretching the picture to the window's shape.");

            var gpuItems = new[] { "Automatic" + (hw.SelectedGpu != null && _s.Gpu < 0 ? $" ({hw.SelectedGpu.Name})" : "") }
                .Concat(hw.Gpus.Select((gpu, i) => $"{i + 1} ({gpu.Name})")).ToArray();
            Combo(g, "Graphics Adapter", gpuItems, () => _s.Gpu + 1, i =>
            {
                _s.Gpu = i - 1;
                hw.SelectGpu(_s.Gpu);
                LauncherContext.ResolveAuto(_s, hw);
                _ctx.Sanitize(_s);
            });

            Combo(g, "Aspect Ratio", new[] { "16:9", "21:9", "32:9" },
                () => Array.IndexOf(Aspects, AppSettings.GetAspectRatio(_s.Size)),
                i =>
                {
                    var sizes = SizesForAspect(Aspects[i]);
                    // Keep the height when that aspect offers it, else the smallest of that aspect.
                    int h = AppSettings.ResolutionPresets[_s.Size].Height;
                    var same = sizes.Where(x => AppSettings.ResolutionPresets[x].Height == h).ToArray();
                    _s.Size = same.Length > 0 ? same[0] : sizes[0];
                    _s.Ultrawide = Aspects[i] != 16;
                });

            var resBox = Combo(g, "Display Resolution", Array.Empty<string>(), () => -1, _ => { });
            int[] shown = Array.Empty<int>();
            // The list depends on the aspect ratio: rebuilt on each refresh.
            _refreshers.Add(() =>
            {
                shown = SizesForAspect(AppSettings.GetAspectRatio(_s.Size));
                resBox.Items.Clear();
                foreach (var i in shown) resBox.Items.Add(AppSettings.ResolutionPresets[i].Label);
                resBox.SelectedIndex = Array.IndexOf(shown, _s.Size);
            });
            resBox.SelectedIndexChanged += (s, e) =>
            {
                if (_refreshing || resBox.SelectedIndex < 0) return;
                _s.Size = shown[resBox.SelectedIndex];
                _s.Ultrawide = _s.IsUltrawideSize;
                RefreshAll();
            };

            Combo(g, "VSync", new[] { "Off", "On" }, () => _s.VSync ? 1 : 0, i => _s.VSync = i == 1);
            Combo(g, "FPS Cap", new[] { "30 FPS", "35 FPS", "45 FPS", "50 FPS", "55 FPS", "60 FPS", "Unlimited" },
                () => _s.Fps, i => _s.Fps = i, () => _s.FrameGenMode == 0,
                "With NVIDIA Frame Generation on, the cap follows the frame generation target instead.");
            Combo(g, "Performance Overlay", new[] { "Off", "FPS", "Compact", "Full" }, () => _s.Overlay, i => _s.Overlay = i);
            Combo(g, "Language", new[] { "Automatic (Windows language)" }.Concat(Languages).ToArray(),
                () => _s.Language + 1, i => _s.Language = i - 1);
            Info(g, "Display", () => $"{hw.ScreenWidth} x {hw.ScreenHeight} @ {hw.RefreshRate} Hz");
        }

        private void BuildGraphicsTab()
        {
            var g = NewTab("Graphics");
            var hw = _ctx.Hardware;

            Combo(g, "Lighting", new[] { "Fast (no ray tracing)", "Ray Traced (original)" }, () => _s.Lighting, i => _s.Lighting = i,
                tip: "Fast lighting uses the game's non ray-traced path: much less GPU and CPU work.");

            // 0 Auto, then the Upscale values 0..3.
            Combo(g, "Upscaler", new[] { "Automatic", "Off (game's own)", "NVIDIA DLSS", "AMD FSR", "Intel XeSS" },
                () => _s.UpscaleAuto ? 0 : _s.Upscale + 1,
                i =>
                {
                    _s.UpscaleAuto = i == 0;
                    if (i > 0) _s.Upscale = i - 1;
                    LauncherContext.ResolveAuto(_s, hw);
                    _ctx.Sanitize(_s);
                });
            Combo(g, "Upscaler Quality", new[] { "Quality", "Balanced", "Performance", "DLAA (native)" },
                () => _s.DlssQuality, i => _s.DlssQuality = i, () => _s.Upscale == 1, "DLSS quality mode.");

            // RTX 20/30: NVIDIA's runtime reserves frame generation for RTX 40/50. A third-party layer the player
            // installs (a version.dll proxy such as dlssg_for_sm86's Vulkan-capable forks or OpenDLSSG) lifts that
            // check; this only lets the launcher offer frame generation up to 4x and pass it to the game.
            bool olderRtx = hw.RtxSeries == 20 || hw.RtxSeries == 30;
            if (olderRtx && !hw.SupportsFrameGeneration)
            {
                Check(g, "DLSS Frame Generation on RTX 20/30 (third-party layer)", () => _s.AllowRtx30FgOverride,
                    v => { _s.AllowRtx30FgOverride = v; if (v && _s.Upscale != 1) { _s.UpscaleAuto = false; _s.Upscale = 1; } _ctx.Sanitize(_s); },
                    tip: "Needs a layer you install yourself in the game folder (version.dll and its .ini). As of November 2026 no layer " +
                         "enables this for Vulkan games: dlssg_for_sm86 0.4.1 loads, but NVIDIA's NGX still answers 'adapter unsupported' " +
                         "on the Vulkan path and Streamline turns frame generation off. AMD FSR Frame Generation below works on any GPU.");
                var layerStatus = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
                var openFolder = new Button { Text = "Open Game Folder", Width = 130, Anchor = AnchorStyles.Left };
                openFolder.Click += (s, e) =>
                {
                    Directory.CreateDirectory(_ctx.RunHybrid);
                    Process.Start("explorer.exe", "\"" + _ctx.RunHybrid + "\"");
                };
                _refreshers.Add(() =>
                {
                    var layer = FrameGenLayer.Find(_ctx.RunHybrid);
                    layerStatus.Text = layer ?? "No layer found in the game folder";
                    layerStatus.ForeColor = layer != null ? SystemColors.ControlText : (_s.AllowRtx30FgOverride ? Color.Firebrick : SystemColors.GrayText);
                    layerStatus.Enabled = openFolder.Enabled = _s.AllowRtx30FgOverride;
                });
                Row(g, openFolder, layerStatus);
            }
            Func<bool> fgCapable = () => hw.SupportsFrameGeneration || (olderRtx && _s.AllowRtx30FgOverride);
            Combo(g, "Frame Generation", new[] { "Automatic", "Off", "Adaptive", "2x", "3x", "4x" },
                () => _s.FrameGenAuto ? 0 : _s.FrameGenMode switch { 0 => 1, 1 => 2, 2 => 3, 3 => 4, _ => 5 },
                i =>
                {
                    _s.FrameGenAuto = i == 0;
                    if (i > 0) _s.FrameGenMode = i switch { 1 => 0, 2 => 1, 3 => 2, 4 => 3, _ => 4 };
                    LauncherContext.ResolveAuto(_s, hw);
                    _ctx.Sanitize(_s);
                },
                () => fgCapable() && _s.Upscale == 1,
                "NVIDIA DLSS Frame Generation (RTX 40 and newer; 3x/4x need RTX 50, or the RTX 20/30 layer option above). Needs DLSS as the upscaler.");
            Combo(g, "Frame Generation Target", new[] { "No limit", "50 FPS", "60 FPS", "90 FPS", "120 FPS", "144 FPS", "165 FPS" },
                () => _s.FrameGenTarget, i => _s.FrameGenTarget = i, () => _s.FrameGenMode != 0);
            Check(g, "AMD FSR Frame Generation (any GPU)", () => _s.FsrFrameGen, v => { _s.FsrFrameGen = v; _ctx.Sanitize(_s); },
                () => _s.FrameGenMode == 0 && LauncherService.FsrFrameGenRuntimeAvailable(_ctx.Root),
                "Doubles the frames on screen; the game itself still runs at its own FPS. Works with any upscaler.");
            Combo(g, "NVIDIA Reflex", new[] { "Off", "On" }, () => _s.LowLatency ? 1 : 0, i => _s.LowLatency = i == 1,
                () => hw.SupportsReflex);
            Check(g, "Lock internal resolution to 1080p (saves VRAM)", () => _s.Fixed1080p, v => _s.Fixed1080p = v,
                tip: "Keeps the game's dynamic resolution at 1920x1080; recommended for 8-12 GB cards.");
            Info(g, "Graphics Card", () => hw.SelectedGpu == null ? "Unknown" :
                $"{hw.SelectedGpu.Name}{(hw.SelectedGpu.VramMb > 0 ? $", {hw.SelectedGpu.VramMb / 1024.0:0.#} GB" : "")}");
        }

        private void BuildControllerTab()
        {
            var g = NewTab("Controller");
            var rumble = new[] { 0, 25, 50, 70, 100, 150, 200 };
            var percents = new[] { 0, 25, 50, 75, 100 };
            var tilt = new[] { 25, 50, 75, 100, 125, 150, 200 };

            Combo(g, "Preferred Controller", new[] { "Automatic (the pad you press)", "PlayStation (DualSense / DualShock 4)", "Xbox", "Nintendo Switch", "Generic" },
                () => _s.Controller, i => _s.Controller = i);
            Combo(g, "Vibration Strength", rumble.Select(v => v == 0 ? "Off" : $"{v}%").ToArray(),
                () => Nearest(rumble, _s.EffectiveRumblePercent),
                i => { _s.RumblePercent = rumble[i]; _s.Rumble = RumbleSetting.ToLegacyIndex(rumble[i]); });
            Check(g, "Switch controller rumble boost", () => _s.SwitchBoost, v => _s.SwitchBoost = v);
            Check(g, "Motion controls (gyro)", () => _s.MotionControls, v => _s.MotionControls = v);
            Check(g, "DualSense adaptive triggers", () => _s.TriggerState, v => _s.TriggerState = v);
            Combo(g, "Adaptive Trigger Strength", percents.Select(v => v == 0 ? "Off" : $"{v}%").ToArray(),
                () => Nearest(percents, _s.TriggerStrength), i => _s.TriggerStrength = percents[i], () => _s.TriggerState);
            Check(g, "DualSense speaker", () => _s.DualSenseSpeaker, v => _s.DualSenseSpeaker = v);
            Combo(g, "Right-Stick Tilt (Xbox / generic)", new[] { "Hold View / Back", "Toggle with View / Back" },
                () => _s.TiltToggle ? 1 : 0, i => _s.TiltToggle = i == 1);
            Combo(g, "Tilt Strength", tilt.Select(v => $"{v}%").ToArray(),
                () => Nearest(tilt, _s.TiltStrength), i => _s.TiltStrength = tilt[i]);

            var found = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText, Text = "Detecting controllers..." };
            Row(g, RowLabel("Connected"), found);
            Task.Run(() =>
            {
                try { return new ControllerDetector().DetectControllers().Select(c => c.Name).ToList(); }
                catch { return new List<string>(); }
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                found.Text = t.Result.Count == 0 ? "No controller found" : string.Join(", ", t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void BuildGameplayTab()
        {
            var g = NewTab("Gameplay");
            Check(g, "Real-time game speed at any frame rate", () => _s.RealSpeed, v => _s.RealSpeed = v,
                tip: "Below 60 FPS the game keeps its real speed instead of slowing down.");
            Combo(g, "Game Speed", new[] { "100%", "95%", "90%", "85%", "80%", "75%" }, () => _s.Speed, i => _s.Speed = i);
            Check(g, "Skip intro videos", () => _s.SkipIntro, v => _s.SkipIntro = v);
        }

        private void BuildCpuTab()
        {
            var g = NewTab("CPU");
            var hw = _ctx.Hardware;
            Info(g, "Processor", () => $"{hw.CpuName.Trim()} ({CpuProfile.LogicalProcessors} threads, {CpuProfile.PhysicalCores} cores)");
            Combo(g, "CPU Optimization", new[] { $"Experimental ({CpuProfile.Describe()})", "Off (runtime defaults)" },
                () => _s.CpuTuning, i => _s.CpuTuning = i,
                tip: "Fewer draw-preparation workers and shorter spin-waits. Measured: no gain beyond noise on an 8-thread CPU.");
            Info(g, "Biggest CPU cost", () => HypervisorNote());
            Combo(g, "Game Process Priority", new[] { "Normal", "Above Normal", "High" },
                () => _s.Priority == "normal" ? 0 : _s.Priority == "high" ? 2 : 1,
                i => _s.Priority = i == 0 ? "normal" : i == 2 ? "high" : "abovenormal");
            Combo(g, "Command Processor Priority", new[] { "Normal", "Above Normal", "Highest" },
                () => _s.CpPriority, i => _s.CpPriority = i);
            Check(g, "Draw preparation tuning", () => _s.DrawPrepTuning, v => _s.DrawPrepTuning = v);
            Check(g, "Persistent shader cache", () => _s.ShaderCache, v => _s.ShaderCache = v);
            Check(g, "Hang watchdog (diagnostics, costs CPU)", () => _s.HangWatchdog, v => _s.HangWatchdog = v);
        }

        public const string TrophiesTab = "Trophies";

        // Trophy list with progress: definitions from the dump's trophy00.ucp, unlocks from the runtime's
        // _trophy file (read again whenever the tab is opened, so it is current after a play session).
        private void BuildTrophiesTab()
        {
            var page = new TabPage(TrophiesTab) { UseVisualStyleBackColor = true, Padding = new Padding(8) };
            _tabs.TabPages.Add(page);

            var summary = new Label { Location = new Point(8, 8), Size = new Size(560, 20), Font = new Font(Font, FontStyle.Bold) };
            var counts = new Label { Location = new Point(8, 28), Size = new Size(420, 18), ForeColor = SystemColors.GrayText };
            var rarityButton = new Button { Location = new Point(432, 26), Size = new Size(138, 24), Text = "Update Rarity" };
            var rarityTip = new ToolTip();
            var rarityPath = Path.Combine(_ctx.Root, "Build", Trophies.RarityFile);
            var bar = new ProgressBar { Location = new Point(576, 12), Size = new Size(160, 16) };
            var groupBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(576, 32), Width = 160 };
            var images = new ImageList { ImageSize = new Size(40, 40), ColorDepth = ColorDepth.Depth32Bit };
            var list = new ListView
            {
                View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                Location = new Point(8, 56), Size = new Size(730, 268), SmallImageList = images, MultiSelect = false,
            };
            list.Columns.Add("Trophy", 180);
            list.Columns.Add("Description", 212);
            list.Columns.Add("Grade", 62);
            list.Columns.Add("Rarity (PSN / PSNP)", 135);
            list.Columns.Add("Unlocked", 98);
            Trophies.Rarity? rarity = null;
            page.Controls.AddRange(new Control[] { summary, counts, rarityButton, bar, groupBox, list });

            void UpdateRarityButton()
            {
                if (rarity == null || !DateTime.TryParse(rarity.Retrieved, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                {
                    rarityButton.Text = "Get Rarity";
                    rarityTip.SetToolTip(rarityButton, "Read each trophy's PSN and PSNProfiles rarity from psnprofiles.com.");
                    return;
                }
                int days = (int)(DateTime.Now.Date - when.Date).TotalDays;
                rarityButton.Text = days > 14 ? $"Rarity {days}d old: Update" : "Update Rarity";
                rarityButton.Font = new Font(Font, days > 14 ? FontStyle.Bold : FontStyle.Regular);
                rarityTip.SetToolTip(rarityButton, $"Rarity from PSNProfiles, {rarity.Retrieved}. Click to read the current numbers.");
            }

            Trophies.Package? package = null;
            string? error = null;
            var groupIds = new List<int?>();

            void Fill()
            {
                list.BeginUpdate();
                list.Items.Clear();
                try
                {
                    if (package == null)
                    {
                        summary.Text = error ?? "Trophies appear here once the game is installed.";
                        counts.Text = "";
                        bar.Value = 0;
                        return;
                    }
                    var unlocks = Trophies.LoadUnlocks(Trophies.UnlocksPath(_ctx.RunHybrid));
                    Trophies.ApplyUnlocks(package, unlocks);
                    int sel = Math.Max(0, groupBox.SelectedIndex);
                    var shown = package.List.Where(t => groupIds.Count == 0 || groupIds[sel] == null || t.GroupId == groupIds[sel]).ToList();
                    int pct = Trophies.Percent(shown);
                    bar.Value = pct;
                    summary.Text = $"{package.Title}: {shown.Count(t => t.Unlocked)} of {shown.Count} trophies ({pct}%)";
                    string Count(char g) => $"{shown.Count(t => t.Grade == g && t.Unlocked)}/{shown.Count(t => t.Grade == g)}";
                    counts.Text = $"Platinum {Count('P')}    Gold {Count('G')}    Silver {Count('S')}    Bronze {Count('B')}";
                    UpdateRarityButton();
                    foreach (var t in shown.OrderByDescending(t => t.Unlocked).ThenBy(t => t.Id))
                    {
                        bool secret = t.Hidden && !t.Unlocked;
                        var key = t.Unlocked ? $"{t.Id}" : $"{t.Id}-locked";
                        var item = new ListViewItem(secret ? "Hidden trophy" : t.Name, key);
                        item.SubItems.Add(secret ? "Keep playing to reveal this trophy." : t.Detail);
                        item.SubItems.Add(t.Grade switch { 'P' => "Platinum", 'G' => "Gold", 'S' => "Silver", _ => "Bronze" });
                        item.SubItems.Add(t.PsnRate is double psn
                            ? $"{psn:0.0}% {Trophies.Tier(psn)}" + (t.PsnpRate is double psnp ? $" / {psnp:0.00}%" : "")
                            : t.PsnpRate is double only ? $"- / {only:0.00}%" : "");
                        item.SubItems.Add(t.UnlockedAt is DateTime when ? (when == DateTime.MinValue ? "Yes" : when.ToString("g")) : "");
                        if (!t.Unlocked) item.ForeColor = SystemColors.GrayText;
                        list.Items.Add(item);
                    }
                }
                catch (Exception ex) { summary.Text = $"Could not read trophies: {ex.Message}"; }
                finally { list.EndUpdate(); }
            }

            void Load()
            {
                if (package != null) return;
                try
                {
                    var path = Trophies.FindPackage(_ctx.Settings.GameDumpPath, _ctx.RunHybrid);
                    if (path == null) { error = "No trophy data found (sce_sys\\trophy2\\trophy00.ucp in the game dump)."; return; }
                    int lang = _s.Language >= 0 ? _s.Language : LauncherService.WindowsLanguage();
                    package = Trophies.Load(path, Trophies.LocaleFor(lang));
                    try { rarity = Trophies.LoadRarity(rarityPath); }
                    catch (Exception ex) { Log.Debug($"trophy rarity: {ex.Message}"); }
                    Trophies.ApplyRarity(package, rarity);
                    foreach (var t in package.List)
                    {
                        if (t.IconPng == null) continue;
                        using var ms = new MemoryStream(t.IconPng);
                        using var src = Image.FromStream(ms);
                        images.Images.Add($"{t.Id}", new Bitmap(src, images.ImageSize));
                        // Locked: the icon in grey, as on the console.
                        var grey = new Bitmap(images.ImageSize.Width, images.ImageSize.Height);
                        using (var g = Graphics.FromImage(grey))
                        {
                            var m = new System.Drawing.Imaging.ColorMatrix(new[]
                            {
                                new[] { .3f, .3f, .3f, 0, 0 }, new[] { .59f, .59f, .59f, 0, 0 }, new[] { .11f, .11f, .11f, 0, 0 },
                                new[] { 0f, 0, 0, .55f, 0 }, new[] { 0f, 0, 0, 0, 1 },
                            });
                            using var attrs = new System.Drawing.Imaging.ImageAttributes();
                            attrs.SetColorMatrix(m);
                            g.DrawImage(src, new Rectangle(Point.Empty, grey.Size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
                        }
                        images.Images.Add($"{t.Id}-locked", grey);
                    }
                    groupBox.Items.Add("All trophies");
                    groupIds.Add(null);
                    foreach (var g in package.Groups.OrderBy(g => g.Key))
                    {
                        groupBox.Items.Add(g.Key < 0 ? "Base game" : g.Value);
                        groupIds.Add(g.Key);
                    }
                    groupBox.SelectedIndex = 0;
                }
                catch (Exception ex) { error = $"Could not read trophies: {ex.Message}"; Log.Exception(ex); }
            }

            void Open()
            {
                if (_tabs.SelectedTab != page) return;
                UseWaitCursor = true;
                Load();
                Fill();
                UseWaitCursor = false;
            }
            rarityButton.Click += (s, e) =>
            {
                using var update = new RarityUpdateDialog(rarityPath);
                if (update.ShowDialog(this) != DialogResult.OK) return;
                try { rarity = Trophies.LoadRarity(rarityPath); }
                catch (Exception ex) { Log.Debug($"trophy rarity: {ex.Message}"); }
                if (package != null) Trophies.ApplyRarity(package, rarity);
                Fill();
            };
            groupBox.SelectedIndexChanged += (s, e) => Fill();
            _tabs.SelectedIndexChanged += (s, e) => Open();
            // Opened straight on this tab (Trophies on the title screen): the tab was selected before the
            // window existed, so no change event came.
            Shown += (s, e) => Open();
        }

        // With Windows' hypervisor running (VBS, even with Memory Integrity off), every memory-protection change
        // and write fault the renderer uses to track the game's memory goes through Hyper-V and costs many
        // times more: on an i7-9700F ~29 ms of a ~48 ms frame in Sky Garden.
        private static string? _hypervisorNote;
        private static string HypervisorNote()
        {
            if (_hypervisorNote != null) return _hypervisorNote;
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard",
                    "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard");
                foreach (var o in searcher.Get())
                    if (Convert.ToInt32(o["VirtualizationBasedSecurityStatus"]) == 2)
                        return _hypervisorNote = "Windows hypervisor (VBS) is running: it slows the game's memory tracking a lot";
                return _hypervisorNote = "Windows hypervisor (VBS) is off: memory tracking runs at full speed";
            }
            catch { return _hypervisorNote = "Unknown (could not read the VBS status)"; }
        }

        private void BuildGameFilesTab()
        {
            var page = new TabPage(GameFilesTab) { UseVisualStyleBackColor = true, Padding = new Padding(12) };
            _tabs.TabPages.Add(page);

            var intro = new Label
            {
                Text = "Astro Bot is converted from your own PS5 dump (PPSA21567). Pick the dump folder (with eboot.bin) or a .zar archive; your files are never modified.",
                Location = new Point(12, 12), Size = new Size(720, 34),
            };
            var dumpLabel = new Label { Text = "Game Dump", Location = new Point(12, 56), AutoSize = true };
            _dumpBox = new TextBox { Location = new Point(110, 52), Width = 420, Text = _ctx.Settings.GameDumpPath ?? "" };
            _dumpBox.TextChanged += (s, e) => { _checked = null; UpdateFileButtons(); };
            var browse = new Button { Text = "Folder...", Location = new Point(538, 51), Size = new Size(90, 25) };
            var browseZar = new Button { Text = ".zar...", Location = new Point(632, 51), Size = new Size(90, 25) };
            browse.Click += (s, e) =>
            {
                using var d = new FolderBrowserDialog { Description = "Select your Astro Bot dump folder (containing eboot.bin)", ShowNewFolderButton = false };
                if (d.ShowDialog(this) == DialogResult.OK) { _dumpBox.Text = d.SelectedPath; _ = CheckSourceAsync(); }
            };
            browseZar.Click += (s, e) =>
            {
                using var d = new OpenFileDialog { Title = "Select your Astro Bot ZArchive", Filter = "ZArchive files (*.zar)|*.zar|All files (*.*)|*.*" };
                if (d.ShowDialog(this) == DialogResult.OK) { _dumpBox.Text = d.FileName; _ = CheckSourceAsync(); }
            };

            _fileProgress = new ProgressBar { Location = new Point(12, 92), Width = 710, Height = 16 };
            _fileStatus = new Label { Location = new Point(12, 114), Size = new Size(710, 40) };

            var check = new Button { Text = "Check Source", Location = new Point(12, 160), Size = new Size(110, 26) };
            _install = new Button { Text = "Install", Location = new Point(128, 160), Size = new Size(110, 26) };
            var repair = new Button { Text = "Repair", Location = new Point(244, 160), Size = new Size(110, 26) };
            var uninstall = new Button { Text = "Uninstall", Location = new Point(360, 160), Size = new Size(110, 26) };
            check.Click += async (s, e) => await CheckSourceAsync();
            _install.Click += async (s, e) => await InstallAsync(repair: false);
            repair.Click += async (s, e) => await InstallAsync(repair: true);
            uninstall.Click += async (s, e) => await UninstallAsync();

            var logs = new Button { Text = "Open Logs Folder", Location = new Point(12, 210), Size = new Size(160, 26) };
            var export = new Button { Text = "Export Support Logs", Location = new Point(178, 210), Size = new Size(160, 26) };
            var folder = new Button { Text = "Open Install Folder", Location = new Point(344, 210), Size = new Size(160, 26) };
            logs.Click += (s, e) => _ctx.Installation.OpenLogFolder();
            folder.Click += (s, e) => _ctx.Installation.OpenInstallFolder();
            export.Click += (s, e) =>
            {
                try
                {
                    var zip = CrashReport.ExportSupportLogs(_ctx.Root);
                    MessageBox.Show(this, $"Support logs bundle created (no game files included):\n{zip}", "Export Support Logs");
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export Support Logs", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };

            var installed = new Label { Location = new Point(12, 256), Size = new Size(710, 40), ForeColor = SystemColors.GrayText };
            _refreshers.Add(() => installed.Text = _ctx.IsInstalled
                ? $"Installed: game {(_ctx.Settings.GameVersion ?? "version unknown")} in {_ctx.RunHybrid}"
                : "Not installed yet.");

            page.Controls.AddRange(new Control[] { intro, dumpLabel, _dumpBox, browse, browseZar, _fileProgress, _fileStatus, check, _install, repair, uninstall, logs, export, folder, installed });
            _busyDisabled.AddRange(new Control[] { _dumpBox, browse, browseZar, check, _install, repair, uninstall });
            _fileStatus.Text = _ctx.IsInstalled ? "Ready to play." : "Select your game dump, then press Check Source and Install.";
            UpdateFileButtons();
        }

        private void UpdateFileButtons() => _install.Enabled = !_busy && _checked?.IsValid == true;

        private void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (var c in _busyDisabled) c.Enabled = !busy;
            _tabs.Enabled = true;
            UseWaitCursor = busy;
            UpdateFileButtons();
        }

        private async Task CheckSourceAsync()
        {
            var path = _dumpBox.Text.Trim().Trim('"');
            if (path.Length == 0) return;
            SetBusy(true);
            _fileStatus.Text = "Checking game source...";
            _fileProgress.Value = 0;
            try
            {
                var progress = new Progress<ArchiveProgress>(p =>
                {
                    _fileProgress.Value = Math.Max(0, Math.Min(100, p.Percent));
                    _fileStatus.Text = p.Message;
                });
                var info = await new GameValidator().ValidateGameDumpAsync(path, progress);
                _checked = info;
                if (info.IsValid)
                {
                    _fileProgress.Value = 100;
                    _fileStatus.Text = $"Valid Astro Bot dump: {info.TitleId} version {info.Version}. Press Install.";
                    if (!string.IsNullOrEmpty(info.Warning))
                        MessageBox.Show(this, info.Warning, "Game version", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    _fileProgress.Value = 0;
                    _fileStatus.Text = info.ValidationError ?? "That is not an Astro Bot dump.";
                }
            }
            catch (Exception ex)
            {
                _fileStatus.Text = $"Check failed: {ex.Message}";
            }
            finally { SetBusy(false); }
        }

        private async Task InstallAsync(bool repair)
        {
            var path = _dumpBox.Text.Trim().Trim('"');
            if (repair && !GameSource.Exists(path))
            {
                MessageBox.Show(this, "Select the game dump first.", "Repair", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!repair && _checked?.IsValid != true) return;
            SetBusy(true);
            _fileProgress.Value = 0;
            try
            {
                var progress = new Progress<(int Percent, string Message)>(p =>
                {
                    _fileProgress.Value = Math.Max(0, Math.Min(100, p.Percent));
                    _fileStatus.Text = p.Message;
                });
                var features = await new GameSetup(_ctx.Root).RunAsync(path, progress);
                var saved = _ctx.SettingsManager.Load();
                saved.GameDumpPath = path;
                saved.GameVersion = features.Version;
                saved.GameTitleId = features.TitleId;
                if (!saved.FirstRunComplete) saved.ApplyBestOnStart = true;
                saved.FirstRunComplete = true;
                _ctx.SettingsManager.Save(saved);
                _ctx.Reload();
                _s.GameDumpPath = path;
                _s.GameVersion = features.Version;
                _s.GameTitleId = features.TitleId;
                _s.FirstRunComplete = true;
                _fileProgress.Value = 100;
                _fileStatus.Text = repair ? "Repair complete." : "Installation complete. Press Ok, then Play.";
            }
            catch (Exception ex)
            {
                Log.Exception(ex);
                _fileStatus.Text = $"Setup failed: {ex.Message} (see Logs\\setup.log)";
            }
            finally { SetBusy(false); RefreshAll(); }
        }

        private async Task UninstallAsync()
        {
            if (MessageBox.Show(this, "Remove the converted game from this folder? Your dump and save data stay where they are.",
                    "Uninstall", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy(true);
            try
            {
                await _ctx.Installation.UninstallAsync(true);
                _fileStatus.Text = "Removed.";
            }
            catch (Exception ex) { _fileStatus.Text = $"Uninstall failed: {ex.Message}"; }
            finally { SetBusy(false); RefreshAll(); }
        }

        // Key art banner across the top of the dialog (the dump's pic0.png), with the title on it.
        private sealed class BannerPanel : Panel
        {
            private readonly Image? _art;
            public BannerPanel(Image? art) { _art = art; DoubleBuffered = true; }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (_art != null)
                {
                    // Cover the banner with a horizontal slice from the upper part of the art.
                    float scale = Width / (float)_art.Width;
                    float srcH = Height / scale;
                    float srcY = Math.Max(0, _art.Height * 0.18f - srcH / 2);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(_art, new RectangleF(0, 0, Width, Height), new RectangleF(0, srcY, _art.Width, srcH), GraphicsUnit.Pixel);
                }
                else
                {
                    using var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(10, 22, 60), Color.FromArgb(40, 110, 210), 0f);
                    g.FillRectangle(bg, ClientRectangle);
                }
                using var shade = new LinearGradientBrush(ClientRectangle, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(150, 0, 0, 0), 0f);
                g.FillRectangle(shade, ClientRectangle);
                using var font = new Font("Segoe UI", 22f, FontStyle.Bold | FontStyle.Italic);
                var text = "ASTRO BOT";
                var size = g.MeasureString(text, font);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text, font, Brushes.Black, Width - size.Width - 14, (Height - size.Height) / 2 + 2);
                g.DrawString(text, font, Brushes.White, Width - size.Width - 16, (Height - size.Height) / 2);
            }
        }
    }
}
