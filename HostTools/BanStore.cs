using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HostTools
{
    /// <summary>One ban, as stored in bans.json.</summary>
    [Serializable]
    internal sealed class BanRecord
    {
        public string platform = "";
        public string id = "";
        public string name = "";
        public string when = "";   // UTC, ISO 8601
        public string by = "";
        public string reason = "";

        internal string Key => platform + ":" + id;
    }

    [Serializable]
    internal sealed class BanFile
    {
        public int version = 1;
        public List<BanRecord> bans = new List<BanRecord>();
    }

    /// <summary>
    /// BepInEx/config/HostTools/bans.json: the host's bans, across worlds. A ban covers one platform ID, so a whole machine with
    /// its split-screen guests, on one exe (a Steam player is an Epic ID on the Crossplay exe). Written to a temporary file first,
    /// the previous file kept as bans.json.bak. A file that can't be read is set aside, never overwritten.
    /// </summary>
    internal static class BanStore
    {
        private static BanFile _file = new BanFile();
        private static readonly Dictionary<string, BanRecord> ByKey = new Dictionary<string, BanRecord>(StringComparer.OrdinalIgnoreCase);
        internal static string FilePath => Path.Combine(AuditLog.Folder, "bans.json");

        internal static void Init() => Load();

        internal static void Load()
        {
            _file = new BanFile();
            ByKey.Clear();
            if (!File.Exists(FilePath))
            {
                // A save that crashed between its steps leaves the previous list as .bak (or the new one as .tmp).
                foreach (var spare in new[] { FilePath + ".bak", FilePath + ".tmp" })
                {
                    if (!File.Exists(spare)) continue;
                    try
                    {
                        File.Copy(spare, FilePath);
                        HostToolsPlugin.L.LogWarning($"bans.json was missing; restored it from {Path.GetFileName(spare)}.");
                        break;
                    }
                    catch (Exception e) { HostToolsPlugin.L.LogError($"bans.json is missing and {Path.GetFileName(spare)} couldn't be copied back: {e.Message}"); return; }
                }
                if (!File.Exists(FilePath)) return;
            }
            try
            {
                var f = FromJson(File.ReadAllText(FilePath, Encoding.UTF8));
                _file = f;
                int changed = 0;
                var odd = new List<BanRecord>();
                foreach (var b in f.bans.Where(b => b != null && !string.IsNullOrEmpty(b.id)))
                {
                    if (PlatformIds.TryParse(b.platform, b.id, out var pid))
                    {
                        string p = pid.Platform.ToString();
                        if (b.platform != p || b.id != pid.Id) { changed++; b.platform = p; b.id = pid.Id; }   // in memory only
                    }
                    else odd.Add(b);
                    ByKey[b.Key] = b;   // case-insensitive, as before: a later duplicate wins, as in 0.1.0
                }
                _file.bans = ByKey.Values.ToList();
                if (changed > 0)
                    HostToolsPlugin.L.LogInfo($"bans.json: {changed} ban ID(s) in an older form now read in today's (written so with the next ban or unban).");
                foreach (var b in odd)
                    HostToolsPlugin.L.LogWarning($"bans.json: the ban of '{b.name}' ({b.platform}) has an ID that isn't a valid {b.platform} ID; it matches nobody, and \"unban\" removes it.");
            }
            catch (Exception e)
            {
                string aside = FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                try { File.Copy(FilePath, aside, true); } catch (Exception) { aside = "(copy failed)"; }
                HostToolsPlugin.L.LogError($"bans.json can't be read ({e.Message}). Starting with no bans; the file is kept as {aside}.");
            }
        }

        internal static IReadOnlyList<BanRecord> All => _file.bans.OrderByDescending(b => b.when, StringComparer.Ordinal).ToList();

        internal static bool IsBanned(PlatformId id) => id.Known && ByKey.ContainsKey(id.Key);

        internal static BanRecord Find(PlatformId id) => id.Known && ByKey.TryGetValue(id.Key, out var b) ? b : null;

        /// <summary>Adds a ban; false if that ID is already banned.</summary>
        internal static bool Add(PlatformId id, string name, string by, string reason)
        {
            if (!id.Known || ByKey.ContainsKey(id.Key)) return false;
            var b = new BanRecord
            {
                platform = id.Platform.ToString(), id = id.Id, name = name ?? "", by = by ?? "",
                reason = reason ?? "", when = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            };
            ByKey[b.Key] = b;
            _file.bans.Add(b);
            Save();
            return true;
        }

        internal static BanRecord Remove(PlatformId id)
        {
            if (!id.Known || !ByKey.TryGetValue(id.Key, out var b)) return null;
            ByKey.Remove(id.Key);
            _file.bans.Remove(b);
            Save();
            return b;
        }

        internal static int Count => ByKey.Count;

        /// <summary>Removes this listed record, whatever its ID (also one that isn't valid); false if it isn't listed.</summary>
        internal static bool RemoveRecord(BanRecord b)
        {
            if (b == null || !_file.bans.Remove(b)) return false;
            if (ByKey.TryGetValue(b.Key, out var x) && ReferenceEquals(x, b)) ByKey.Remove(b.Key);
            Save();
            return true;
        }

        // Hand-written (MiniJson): JsonUtility drops the list in a plugin loaded at run time.
        internal static string ToJson(BanFile f)
        {
            var b = new StringBuilder();
            b.Append("{\n  \"version\": ").Append(f.version.ToString(CultureInfo.InvariantCulture)).Append(",\n  \"bans\": [");
            for (int i = 0; i < f.bans.Count; i++)
            {
                var r = f.bans[i];
                b.Append(i == 0 ? "\n" : ",\n").Append("    {")
                 .Append("\"platform\": ").Append(MiniJson.Quote(r.platform))
                 .Append(", \"id\": ").Append(MiniJson.Quote(r.id))
                 .Append(", \"name\": ").Append(MiniJson.Quote(r.name))
                 .Append(", \"when\": ").Append(MiniJson.Quote(r.when))
                 .Append(", \"by\": ").Append(MiniJson.Quote(r.by))
                 .Append(", \"reason\": ").Append(MiniJson.Quote(r.reason))
                 .Append('}');
            }
            b.Append(f.bans.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
            return b.ToString();
        }

        internal static BanFile FromJson(string text)
        {
            if (!(MiniJson.Parse(text) is Dictionary<string, object> root)) throw new InvalidDataException("not a JSON object");
            if (!root.TryGetValue("bans", out var list) || !(list is List<object> items)) throw new InvalidDataException("no \"bans\" list");
            var f = new BanFile();
            if (root.TryGetValue("version", out var v) && v is double d) f.version = (int)d;
            foreach (var o in items)
            {
                if (!(o is Dictionary<string, object> e)) throw new InvalidDataException("a ban that isn't an object");
                string S(string k) => e.TryGetValue(k, out var x) && x is string str ? str : "";
                f.bans.Add(new BanRecord { platform = S("platform"), id = S("id"), name = S("name"), when = S("when"), by = S("by"), reason = S("reason") });
            }
            return f;
        }

        // Written to .tmp and flushed to disk, then swapped in with File.Replace (the old file becomes .bak), so a crash leaves
        // either the old or the new file, never none. Load falls back to .bak, then .tmp, when bans.json is missing.
        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(AuditLog.Folder);
                string tmp = FilePath + ".tmp", bak = FilePath + ".bak";
                var bytes = new UTF8Encoding(false).GetBytes(ToJson(_file));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, bak);
                else File.Move(tmp, FilePath);
            }
            catch (Exception e) { HostToolsPlugin.L.LogError("Saving bans.json failed; the change holds until the game closes, then is lost: " + e.Message); }
        }
    }
}
