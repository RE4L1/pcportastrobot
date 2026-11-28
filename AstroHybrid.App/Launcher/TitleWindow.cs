using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AstroHybrid.App.Launcher
{
    // Borderless title window: the game's key art with Play / Options / Quit on the right, the way the classic
    // PC ports open. Mouse or keyboard (Up / Down / Enter, Esc quits). Drag anywhere to move it.
    public sealed class TitleWindow : Form
    {
        private static readonly string[] Items = { "Play", "Trophies", "Options", "Quit" };
        private readonly LauncherContext _ctx;
        private readonly Rectangle[] _hit = new Rectangle[Items.Length];
        private int _hover = -1;
        private int _selected;
        private bool _running;
        private string _status = "";
        private Point _dragFrom;
        // SST (the PlayStation typeface) when the player has it in launcher-fonts; Segoe UI otherwise.
        private readonly Font _menuFont = LauncherFonts.Get(21f, FontStyle.Regular, "SST", "SST Medium");
        private readonly Font _smallFont = LauncherFonts.Get(13f, FontStyle.Regular, "SST Light", "SST");
        private readonly Font _titleFont = LauncherFonts.Get(72f, FontStyle.Italic, "SST Heavy", "SST");

        public TitleWindow(LauncherContext ctx)
        {
            _ctx = ctx;
            Text = "Astro Bot";
            // A plain window with the game's name in the title bar, as the Nixxes / PlayStation PC launchers.
            // Borderless, like the Nixxes launchers of the Tomb Raider games: the art is the whole window, dragging it
            // anywhere but on the menu moves it (WndProc), with a thin edge and the system drop shadow.
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(796, 446);
            BackColor = Color.Black;
            DoubleBuffered = true;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            _status = ctx.IsInstalled ? "" : "Setup required: choose Options > Game Files";
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // Detect hardware after the window is up (it reads WMI and the registry).
            Task.Run(() => _ = _ctx.Hardware);
            if (!_ctx.IsInstalled) OpenOptions(SetupDialog.GameFilesTab);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            var art = _ctx.KeyArt;
            if (art != null)
            {
                // Cover: scale to fill, crop the overflow.
                float scale = Math.Max(ClientSize.Width / (float)art.Width, ClientSize.Height / (float)art.Height);
                float w = art.Width * scale, h = art.Height * scale;
                g.DrawImage(art, (int)Math.Round((ClientSize.Width - w) / 2), (int)Math.Round((ClientSize.Height - h) / 2),
                            (int)Math.Ceiling(w), (int)Math.Ceiling(h));
            }
            else
            {
                using var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(6, 14, 40), Color.FromArgb(30, 90, 190), 35f);
                g.FillRectangle(bg, ClientRectangle);
                var big = _titleFont;
                g.DrawString("ASTRO BOT", big, Brushes.White, 48, 48);
            }

            // Soft shade bottom-left so the menu reads on any art.
            // A radial falloff from the bottom-left corner: no hard edges. The brush is drawn larger than the
            // window so its rim (where GDI+ gradients leave a 1 px seam) falls outside.
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(-420, ClientSize.Height - 300, 840, 600);
                using var shade = new PathGradientBrush(path)
                {
                    CenterPoint = new PointF(0, ClientSize.Height),
                    CenterColor = Color.FromArgb(170, 0, 0, 0),
                    SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) },
                };
                g.FillRectangle(shade, ClientRectangle);
            }

            // Text through GDI (TextRenderer): whole-pixel glyphs with ClearType, as a native Win32 launcher draws
            // them. GDI+ DrawString with anti-aliasing at fractional positions came out soft at 100% scaling.
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

            // Menu bottom-left; the selected item in the accent color (Astro Bot blue), the rest white.
            var font = _menuFont;
            int y = ClientSize.Height - 40 - Items.Length * 34;
            for (int i = 0; i < Items.Length; i++)
            {
                var size = TextRenderer.MeasureText(g, Items[i], font, Size.Empty, flags);
                const int x = 34;
                _hit[i] = new Rectangle(x - 6, y - 3, size.Width + 12, size.Height + 6);
                bool hot = i == _hover || (_hover < 0 && i == _selected);
                bool enabled = !_running && (i != 0 || _ctx.IsInstalled);
                var color = !enabled ? Color.FromArgb(150, 150, 150) : hot ? Color.FromArgb(90, 180, 255) : Color.White;
                TextRenderer.DrawText(g, Items[i], font, new Point(x + 1, y + 1), Color.Black, flags);
                TextRenderer.DrawText(g, Items[i], font, new Point(x, y), color, flags);
                y += 34;
            }

            var small = _smallFont;
            var build = LauncherContext.BuildLabel;
            var bs = TextRenderer.MeasureText(g, build, small, Size.Empty, flags);
            int by = ClientSize.Height - bs.Height - 10;
            TextRenderer.DrawText(g, build, small, new Point(ClientSize.Width - bs.Width - 11, by + 1), Color.Black, flags);
            TextRenderer.DrawText(g, build, small, new Point(ClientSize.Width - bs.Width - 12, by), Color.White, flags);
            if (_status.Length > 0)
            {
                TextRenderer.DrawText(g, _status, small, new Point(13, by + 1), Color.Black, flags);
                TextRenderer.DrawText(g, _status, small, new Point(12, by), Color.White, flags);
            }

            // Thin edge so the borderless window stands apart from what is behind it.
            g.SmoothingMode = SmoothingMode.None;
            using var edge = new Pen(Color.FromArgb(90, 0, 0, 0));
            g.DrawRectangle(edge, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int CsDropShadow = 0x00020000;
                const int WsMinimizeBox = 0x00020000;
                var cp = base.CreateParams;
                cp.ClassStyle |= CsDropShadow;
                cp.Style |= WsMinimizeBox; // minimise from the taskbar button
                return cp;
            }
        }

        // Anywhere but a menu item acts as the title bar: drag to move, double-click does nothing (no maximise).
        protected override void WndProc(ref Message m)
        {
            const int WmNcHitTest = 0x84, WmNcLButtonDblClk = 0xA3, HtClient = 1, HtCaption = 2;
            if (m.Msg == WmNcLButtonDblClk) return;
            base.WndProc(ref m);
            if (m.Msg == WmNcHitTest && (int)m.Result == HtClient)
            {
                long lp = m.LParam.ToInt64();
                var screen = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                if (HitTest(PointToClient(screen)) < 0) m.Result = (IntPtr)HtCaption;
            }
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < _hit.Length; i++) if (_hit[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _dragFrom = e.Location;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover >= 0) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int h = HitTest(e.Location);
            if (e.Button == MouseButtons.Left && h >= 0) Activate(h);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Up: _selected = (_selected + Items.Length - 1) % Items.Length; _hover = -1; Invalidate(); break;
                case Keys.Down: _selected = (_selected + 1) % Items.Length; _hover = -1; Invalidate(); break;
                case Keys.Enter: case Keys.Space: Activate(_selected); break;
                case Keys.Escape: Close(); break;
            }
        }

        private void Activate(int item)
        {
            if (_running) return;
            switch (item)
            {
                case 0: _ = PlayAsync(); break;
                case 1: OpenOptions(SetupDialog.TrophiesTab); break;
                case 2: OpenOptions(null); break;
                case 3: Close(); break;
            }
        }

        private void OpenOptions(string? tab)
        {
            using var dialog = new SetupDialog(_ctx, tab);
            dialog.ShowDialog(this);
            _ctx.Reload();
            _status = _ctx.IsInstalled ? "" : "Setup required: choose Options > Game Files";
            Invalidate();
        }

        private async Task PlayAsync()
        {
            if (!_ctx.IsInstalled) { OpenOptions(SetupDialog.GameFilesTab); return; }

            var problem = Services.GameSetup.DescribeBrokenGameLink(_ctx.RunHybrid);
            if (problem != null)
            {
                MessageBox.Show(this, $"Astro Bot can't start: {problem}.\n\nReconnect the drive with your dump, or pick its new location and press Repair on the Game Files tab.",
                    "Astro Bot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                OpenOptions(SetupDialog.GameFilesTab);
                return;
            }

            _running = true;
            _status = "Starting Astro Bot...";
            Invalidate();
            try
            {
                var hw = _ctx.Hardware;
                var settings = _ctx.Settings;
                _ctx.Sanitize(settings);
                int exitCode = await _ctx.Launcher.LaunchGameAsync(settings, hw,
                    vars => ShaderPrepDialog.Run(this, _ctx.Launcher, vars),
                    onStarted: () => BeginInvoke(new Action(Hide)));
                Show();
                Activate();
                _status = exitCode == 0 ? "" : $"Game exited with code {exitCode}";
                if (exitCode != 0)
                {
                    var detail = Services.CrashReport.Describe(_ctx.Root, exitCode, settings.GameVersion);
                    if (detail.Length > 0)
                        MessageBox.Show(this, detail, "Astro Bot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                Show();
                Log.Exception(ex);
                _status = "Launch failed";
                MessageBox.Show(this, $"Failed to launch the game:\n{ex.Message}", "Astro Bot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _running = false;
                Invalidate();
            }
        }
    }
}
