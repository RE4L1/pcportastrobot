using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace AstroHybrid.App.Services
{
    // PS5 trophies for the launcher's Trophies tab: the definitions from the game's sce_sys/trophy2/trophy00.ucp
    // (the same container KytyPS5 reads) and the unlocks the runtime writes to Build\RunHybrid\_trophy.
    public static class Trophies
    {
        public sealed class Trophy
        {
            public int Id;
            public int GroupId = -1;
            public char Grade;          // P, G, S, B
            public bool Hidden;
            public string Name = "";
            public string Detail = "";
            public byte[]? IconPng;
            public DateTime? UnlockedAt; // local time; null = locked
            public bool Unlocked => UnlockedAt.HasValue;
            public double? PsnRate;      // official PSN earned rate, percent
            public double? PsnpRate;     // share of PSNProfiles users, percent
        }

        // Rarity snapshot (Build\trophy-rarity.json, written locally, not shipped): {"source", "retrieved",
        // "trophies": {"<PS5 trophy id>": {"psn": 13.3, "psnp": 66.8}}}.
        public const string RarityFile = "trophy-rarity.json";

        public sealed class Rarity
        {
            public string Source = "";
            public string Retrieved = "";
            public Dictionary<int, (double? Psn, double? Psnp)> Rates = new();
        }

        public static Rarity? LoadRarity(string path)
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var rarity = new Rarity
            {
                Source = root.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "",
                Retrieved = root.TryGetProperty("retrieved", out var r) ? r.GetString() ?? "" : "",
            };
            if (!root.TryGetProperty("trophies", out var trophies) || trophies.ValueKind != JsonValueKind.Object) return rarity;
            foreach (var t in trophies.EnumerateObject())
            {
                if (!int.TryParse(t.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                double? Rate(string key) => t.Value.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
                rarity.Rates[id] = (Rate("psn"), Rate("psnp"));
            }
            return rarity;
        }

        public static void ApplyRarity(Package package, Rarity? rarity)
        {
            foreach (var t in package.List)
            {
                if (rarity != null && rarity.Rates.TryGetValue(t.Id, out var rate)) { t.PsnRate = rate.Psn; t.PsnpRate = rate.Psnp; }
                else { t.PsnRate = null; t.PsnpRate = null; }
            }
        }

        // PlayStation's rarity tiers for an earned rate.
        public static string Tier(double rate) =>
            rate <= 5 ? "Ultra Rare" : rate <= 15 ? "Very Rare" : rate <= 50 ? "Rare" : "Common";

        public sealed class Package
        {
            public string Title = "";
            public Dictionary<int, string> Groups = new();
            public List<Trophy> List = new();
        }

        public const string PackagePath = @"sce_sys\trophy2\trophy00.ucp";
        // AnyPS5 names the file <user id>_<service label>; user 0x10000000 is the first local user.
        public const string UnlockFile = "268435456_0.txt";
        private const long UnixEpochMicros = 62135596800000000L;

        public static string? FindPackage(string? dumpPath, string runHybrid)
        {
            foreach (var root in new[] { dumpPath, Path.Combine(runHybrid, "app0") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                var file = Path.Combine(root, PackagePath);
                if (File.Exists(file)) return file;
            }
            return null;
        }

        public static string UnlocksPath(string runHybrid) => Path.Combine(runHybrid, "_trophy", UnlockFile);

        // Reads the container: header (magic b228c60a, version 1, size, count, table offset), then 0x40-byte
        // entries (name[0x20], offset u64, length u64), all big-endian.
        public static Dictionary<string, byte[]> ReadContainer(byte[] data)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (data.Length < 0x40 || BE(data, 0, 4) != 0xb228c60a || BE(data, 4, 4) != 1)
                throw new InvalidDataException("not a trophy package");
            var size = (long)BE(data, 8, 8);
            var count = (long)BE(data, 0x10, 4);
            var toc = (long)BE(data, 0x14, 4);
            if (size < 0x40 || size > data.Length || count > 4096 || toc > size || 0x20 + count * 0x40 > size - toc)
                throw new InvalidDataException("damaged trophy package");
            for (long i = 0; i < count; i++)
            {
                var entry = (int)(toc + 0x20 + i * 0x40);
                int len = 0;
                while (len < 0x20 && data[entry + len] != 0) len++;
                var name = Encoding.ASCII.GetString(data, entry, len);
                var offset = (long)BE(data, entry + 0x20, 8);
                var length = (long)BE(data, entry + 0x28, 8);
                if (offset > size || length > size - offset) throw new InvalidDataException("damaged trophy package");
                var bytes = new byte[length];
                Buffer.BlockCopy(data, (int)offset, bytes, 0, (int)length);
                files[name] = bytes;
            }
            return files;
        }

        private static ulong BE(byte[] d, int at, int n)
        {
            ulong v = 0;
            for (int i = 0; i < n; i++) v = (v << 8) | d[at + i];
            return v;
        }

        private static int Id(JsonElement e) =>
            e.ValueKind == JsonValueKind.Number ? e.GetInt32() :
            e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), out var v) ? v : -1;

        // locale: e.g. "en-US"; falls back to the package's default language.
        public static Package Load(string packagePath, string locale)
        {
            var files = ReadContainer(File.ReadAllBytes(packagePath));
            using var conf = JsonDocument.Parse(files["tropconf.json"]);
            var defaultLanguage = conf.RootElement.TryGetProperty("defaultLanguage", out var dl) ? dl.GetString() ?? "en-US" : "en-US";
            if (!files.TryGetValue($"tropmeta_{locale}.json", out var metaBytes) &&
                !files.TryGetValue($"tropmeta_{defaultLanguage}.json", out metaBytes))
                metaBytes = files.First(f => f.Key.StartsWith("tropmeta_", StringComparison.Ordinal)).Value;
            using var meta = JsonDocument.Parse(metaBytes);
            var texts = meta.RootElement.GetProperty("metadata");

            var package = new Package { Title = texts.GetProperty("titleMetadata").GetProperty("name").GetString() ?? "" };
            package.Groups[-1] = package.Title;
            foreach (var def in conf.RootElement.GetProperty("trophies").EnumerateArray())
            {
                var t = new Trophy
                {
                    Id = Id(def.GetProperty("id")),
                    Grade = (def.GetProperty("grade").GetString() ?? "B")[0],
                    GroupId = def.TryGetProperty("groupId", out var g) ? Id(g) : -1,
                    Hidden = def.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True,
                };
                if (files.TryGetValue($"trop{t.Id:D4}.png", out var icon)) t.IconPng = icon;
                if (!package.Groups.ContainsKey(t.GroupId)) package.Groups[t.GroupId] = $"Group {t.GroupId}";
                package.List.Add(t);
            }
            if (texts.TryGetProperty("groupMetadata", out var groups))
                foreach (var g in groups.EnumerateArray())
                    if (g.TryGetProperty("id", out var gid) && g.TryGetProperty("name", out var gname) && package.Groups.ContainsKey(Id(gid)))
                        package.Groups[Id(gid)] = gname.GetString() ?? "";
            var byId = package.List.ToDictionary(t => t.Id);
            foreach (var text in texts.GetProperty("trophyMetadata").EnumerateArray())
            {
                if (!text.TryGetProperty("id", out var tid) || !byId.TryGetValue(Id(tid), out var t)) continue;
                if (text.TryGetProperty("name", out var n)) t.Name = n.GetString() ?? "";
                if (text.TryGetProperty("detail", out var d)) t.Detail = d.GetString() ?? "";
            }
            return package;
        }

        // "<id> <microseconds since 0001-01-01 UTC>" per line.
        public static Dictionary<int, DateTime> LoadUnlocks(string path)
        {
            var result = new Dictionary<int, DateTime>();
            if (!File.Exists(path)) return result;
            string[] lines;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                lines = reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                var when = DateTime.MinValue;
                if (parts.Length > 1 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var micros) && micros > UnixEpochMicros)
                    when = DateTimeOffset.FromUnixTimeMilliseconds((micros - UnixEpochMicros) / 1000).LocalDateTime;
                result[id] = when;
            }
            return result;
        }

        public static void ApplyUnlocks(Package package, Dictionary<int, DateTime> unlocks)
        {
            foreach (var t in package.List)
                t.UnlockedAt = unlocks.TryGetValue(t.Id, out var when) ? when : null;
        }

        // Share of trophies earned, by count.
        public static int Percent(IEnumerable<Trophy> trophies)
        {
            var list = trophies.ToList();
            return list.Count == 0 ? 0 : 100 * list.Count(t => t.Unlocked) / list.Count;
        }

        public static string LocaleFor(int consoleLanguage) => consoleLanguage switch
        {
            0 => "ja-JP", 1 => "en-US", 2 => "fr-FR", 3 => "es-ES", 4 => "de-DE", 5 => "it-IT", 6 => "nl-NL", 7 => "pt-PT",
            8 => "ru-RU", 9 => "ko-KR", 10 => "zh-Hant", 11 => "zh-Hans", 12 => "fi-FI", 13 => "sv-SE", 14 => "da-DK",
            15 => "no-NO", 16 => "pl-PL", 17 => "pt-BR", 18 => "en-GB", 19 => "tr-TR", 20 => "es-419", 21 => "ar-AE",
            22 => "fr-CA", 23 => "cs-CZ", 24 => "hu-HU", 25 => "el-GR", 26 => "ro-RO", 27 => "th-TH", 28 => "vi-VN",
            29 => "id-ID", 30 => "uk-UA", _ => "en-US",
        };
    }
}
