using System;
using System.IO;
using System.IO.Compression;

namespace AstroHybrid.App.Services
{
    // Turns the game's logs into advice after a failed run, and bundles logs for a report.
    public static class CrashReport
    {
        public static string Describe(string rootDirectory, int exitCode, string? gameVersion)
        {
            string logSnippet = "";
            foreach (var logName in new[] { "hybrid-run.err.log", "hybrid-run.out.log" })
            {
                try
                {
                    var path = Path.Combine(rootDirectory, "Logs", logName);
                    if (!File.Exists(path)) continue;
                    var hint = HintFromLog(ReadCrashLogSample(path), gameVersion, out bool wholeMessage);
                    if (hint == null) continue;
                    if (wholeMessage) return hint;
                    logSnippet = hint;
                    break;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            if (exitCode == 321 && string.IsNullOrEmpty(logSnippet))
                logSnippet = "Renderer initialization or runtime failure (code 321). Make sure your GPU supports Vulkan VK_EXT_mesh_shader and drivers are up to date.";
            else if (exitCode == -1073741819 && string.IsNullOrEmpty(logSnippet))
                logSnippet = "Access violation (0xC0000005). Try 'Repair' on the Game Files tab.";
            else if (exitCode == -1073740791 && string.IsNullOrEmpty(logSnippet))
                logSnippet = "The game stopped itself after a fatal error (0xC0000409). The last lines of Logs\\hybrid-run.err.log say which one; please attach both logs when you report it.";

            if (string.IsNullOrEmpty(logSnippet)) return "";
            return $"Astro Bot exited with code {exitCode}.\n\n{logSnippet}\n\nLogs are in Logs\\hybrid-run.out.log and Logs\\hybrid-run.err.log (or use 'Export Support Logs' on the Game Files tab).";
        }

        // Preserve startup failures and final crash messages without loading multi-GB session logs into RAM.
        public static string ReadCrashLogSample(string path)
        {
            const int sampleBytes = 128 * 1024;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            var head = new byte[(int)Math.Min(length, length <= sampleBytes * 2L ? length : sampleBytes)];
            int ReadSample(byte[] buffer)
            {
                int read = 0;
                while (read < buffer.Length)
                {
                    int count = stream.Read(buffer, read, buffer.Length - read);
                    if (count == 0) break;
                    read += count;
                }
                return read;
            }
            if (length <= sampleBytes * 2L)
            {
                var count = ReadSample(head);
                using var reader = new StreamReader(new MemoryStream(head, 0, count), true);
                return reader.ReadToEnd();
            }

            int headCount = ReadSample(head);
            using var headReader = new StreamReader(new MemoryStream(head, 0, headCount), true);
            var first = headReader.ReadToEnd();
            var encoding = headReader.CurrentEncoding;
            long tailOffset = length - sampleBytes;
            int alignment = encoding.CodePage == 12000 || encoding.CodePage == 12001 ? 4 :
                            encoding.CodePage == 1200 || encoding.CodePage == 1201 ? 2 : 1;
            tailOffset -= tailOffset % alignment;
            stream.Position = tailOffset;
            var tail = new byte[(int)(length - tailOffset)];
            int tailCount = ReadSample(tail);
            return first + "\n--- middle of log omitted ---\n" + encoding.GetString(tail, 0, tailCount);
        }

        // Advice for the player from a game log, or null. wholeMessage: the hint replaces the whole dialog text.
        public static string? HintFromLog(string text, string? gameVersion, out bool wholeMessage)
        {
            wholeMessage = false;
            bool Has(string s) => text.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("VK_EXT_mesh_shader") || Has("meshShader"))
            {
                wholeMessage = true;
                return "Your GPU or Vulkan driver does not support VK_EXT_mesh_shader (required by Astro Bot's NGG mesh shaders).\n\nIf you have an RTX 20+, RX 6000+, or Intel Arc GPU, update your GPU drivers or select your discrete GPU on the Display tab.\n(Older GPUs such as GTX 10/16 or RX 5000/RDNA1 lack hardware mesh shader support.)";
            }
            if (Has("VK_ERROR_DEVICE_LOST") || Has("ErrorDeviceLost"))
                return "The graphics driver reset the GPU (Vulkan device lost). Update the GPU driver, close GPU overlays and recording tools, and try a lower resolution or Frame Generation off. If it keeps happening at the same spot, please report it with the logs.";
            if (Has("ErrorOutOfDeviceMemory") || Has("failed to create image") || Has("allocate sparse image memory failed"))
                return "The GPU ran out of video memory. Lower the resolution, use the faster (non ray-traced) lighting, turn Frame Generation off, and close other programs that use the GPU (browsers, recording, overlays). Cards with 8 GB or less are the most affected.";
            var notImplemented = System.Text.RegularExpressions.Regex.Match(text, @"what\(\):\s+(\S[^\r\n]*?) not implemented");
            if (notImplemented.Success)
                return $"The game called a PS5 system function that AstroHybrid does not support yet ({notImplemented.Groups[1].Value}). Please report this with the logs; it usually happens at the same place every time.";
            if (Has("param.json or param.sfo not found"))
                return "The game's files could not be found (param.json). The dump was probably moved, renamed or is on a drive that is not connected. Reconnect it, or use 'Repair' on the Game Files tab and pick the dump's current folder.";
            if (Has("ObjectDefinitionContext") || Has("Duplicated definition name") ||
                (Has("Xml.cpp:") && Has("is broken and failed to load")))
            {
                return "The game stopped in its asset loader (\"Duplicated definition name\" / \"Xml file is broken\"). " +
                       ((gameVersion ?? "").StartsWith(GameValidator.KnownBadVersion)
                           ? "Your dump is game version 01.007.000, which is known to crash this way. Please update the dump to 01.019.000 and run 'Repair'."
                           : "This is known from game version 01.007.000; 01.019.000 is recommended. If your dump is already 01.019.000, please report it with the logs.");
            }
            return null;
        }

        public static string ExportSupportLogs(string rootDirectory)
        {
            var logsDir = Path.Combine(rootDirectory, "Logs");
            Directory.CreateDirectory(logsDir);
            var zipPath = Path.Combine(logsDir, $"astrohybrid-support-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach (var file in new[]
            {
                Path.Combine(logsDir, "setup.log"),
                Path.Combine(logsDir, "setup-relinker.log"),
                Path.Combine(logsDir, "hybrid-run.out.log"),
                Path.Combine(logsDir, "hybrid-run.err.log"),
                Path.Combine(rootDirectory, "Build", "astrohybrid-settings.json"),
                Path.Combine(rootDirectory, "Build", "RunHybrid", "astrohybrid-game.json")
            })
            {
                if (File.Exists(file)) archive.CreateEntryFromFile(file, Path.GetFileName(file));
            }
            return zipPath;
        }
    }
}
