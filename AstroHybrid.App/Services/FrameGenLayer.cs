using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace AstroHybrid.App.Services
{
    // Third-party layers that enable NVIDIA DLSS Frame Generation on RTX 20/30 install as a proxy DLL next to the
    // game's executable (Build\RunHybrid) with an .ini beside it: dlssg_for_sm86 and its forks
    // (dlssg_sm86.ini), OpenDLSSG (opendlssg.ini). The launcher never installs one; it only reports what is there.
    public static class FrameGenLayer
    {
        private static readonly string[] ProxyNames = { "version.dll", "winmm.dll", "dinput8.dll", "dbghelp.dll", "dxgi.dll" };
        private static readonly string[] IniNames = { "dlssg_sm86.ini", "opendlssg.ini" };

        // A description of the installed layer, or null when none is found.
        public static string? Find(string gameFolder)
        {
            if (!Directory.Exists(gameFolder)) return null;
            var proxy = ProxyNames.Select(n => Path.Combine(gameFolder, n)).FirstOrDefault(File.Exists);
            var ini = IniNames.Select(n => Path.Combine(gameFolder, n)).FirstOrDefault(File.Exists);
            if (proxy == null || ini == null) return null;
            string version = "";
            try
            {
                var info = FileVersionInfo.GetVersionInfo(proxy);
                var product = (info.ProductName ?? "").Trim();
                version = product.Length > 0 ? $" ({product} {info.ProductVersion})" : info.FileVersion != null ? $" ({info.FileVersion})" : "";
            }
            catch { }
            return $"Layer found: {Path.GetFileName(proxy)} + {Path.GetFileName(ini)}{version}";
        }
    }
}
