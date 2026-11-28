using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace AstroHybrid.App.Launcher
{
    // Optional typefaces for the main menu, read from a "launcher-fonts" folder next to the launcher (the player's
    // own font files, for example Sony's SST; none are shipped). Each file is registered for this process only:
    // with GDI (AddFontResourceEx, FR_PRIVATE), which draws the menu text, and in a GDI+ collection, which makes
    // the Font objects that name the family. Nothing is installed into Windows. Missing fonts fall back to Segoe UI.
    public static class LauncherFonts
    {
        private const uint FrPrivate = 0x10;

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern int AddFontResourceEx(string name, uint flags, IntPtr reserved);

        private static readonly PrivateFontCollection Collection = new();
        private static HashSet<string>? _families;

        public const string FolderName = "launcher-fonts";

        private static HashSet<string> Families
        {
            get
            {
                if (_families != null) return _families;
                _families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in new[] { Path.Combine(Program.RootDirectory, FolderName), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FolderName) }.Distinct())
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (var file in Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)))
                    {
                        try
                        {
                            if (AddFontResourceEx(file, FrPrivate, IntPtr.Zero) == 0) continue;
                            Collection.AddFontFile(file);
                        }
                        catch (Exception ex) { Log.Debug($"launcher font {Path.GetFileName(file)}: {ex.Message}"); }
                    }
                }
                foreach (var family in Collection.Families) _families.Add(family.Name);
                if (_families.Count > 0) Log.Debug("launcher fonts: " + string.Join(", ", _families));
                return _families;
            }
        }

        // The first of the named families that is available, at a pixel size; Segoe UI when none is.
        public static Font Get(float pixels, FontStyle style, params string[] families)
        {
            foreach (var name in families)
            {
                if (!Families.Contains(name)) continue;
                var family = Collection.Families.First(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                var usable = family.IsStyleAvailable(style) ? style : FontStyle.Regular;
                return new Font(family, pixels, usable, GraphicsUnit.Pixel);
            }
            return new Font("Segoe UI", pixels, style, GraphicsUnit.Pixel);
        }
    }
}
