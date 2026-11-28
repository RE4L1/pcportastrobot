using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using AstroHybrid.App.Services;

namespace AstroHybrid.App.Launcher
{
    // First launch: builds the Vulkan pipeline cache before play, with "Play now" to skip.
    public sealed class ShaderPrepDialog : Form
    {
        private readonly CancellationTokenSource _stop = new();
        private bool _done;
        private bool _skipped;

        private ShaderPrepDialog(LauncherService launcher, Dictionary<string, string> vars)
        {
            Text = "Astro Bot - Preparing Shaders";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(460, 170);

            var title = new Label { Text = "Preparing shaders for the first launch. Levels then load without compile stutter.", Location = new Point(14, 14), Size = new Size(432, 34) };
            var bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Location = new Point(14, 54), Size = new Size(432, 16) };
            var status = new Label { Text = "Starting...", Location = new Point(14, 78), Size = new Size(432, 20) };
            var elapsed = new Label { Location = new Point(14, 100), Size = new Size(300, 20), ForeColor = SystemColors.GrayText };
            var playNow = new Button { Text = "Play now", Location = new Point(346, 132), Size = new Size(100, 26) };
            playNow.Click += (s, e) => { _skipped = true; _stop.Cancel(); };
            Controls.AddRange(new Control[] { title, bar, status, elapsed, playNow });

            var clock = Stopwatch.StartNew();
            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += (s, e) => elapsed.Text = $"Elapsed: {(int)clock.Elapsed.TotalSeconds}s";
            timer.Start();

            Shown += async (s, e) =>
            {
                var progress = new Progress<string>(t => status.Text = t);
                try { await launcher.PrepareShadersAsync(vars, progress, _stop.Token); }
                catch (Exception ex) { Log.Exception(ex); }
                timer.Stop();
                _done = true;
                Close();
            };
            FormClosing += (s, e) => { if (!_done) _stop.Cancel(); };
        }

        // True: start the game (prepared or skipped). False: the window was closed, do not start.
        public static bool Run(IWin32Window? owner, LauncherService launcher, Dictionary<string, string> vars)
        {
            using var dialog = new ShaderPrepDialog(launcher, vars);
            dialog.ShowDialog(owner);
            return dialog._skipped || (dialog._done && !dialog._stop.IsCancellationRequested);
        }
    }
}
