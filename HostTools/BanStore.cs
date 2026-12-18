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
            if (!File.Exists(FilePath)) return;
            try
            {
                var f = JsonUtility.FromJson<BanFile>(File.ReadAllText(FilePath, Encoding.UTF8));
                if (f?.bans == null) throw new InvalidDataException("no \"bans\" list");
                _file = f;
                foreach (var b in f.bans.Where(b => b != null && !string.IsNullOrEmpty(b.id))) ByKey[b.Key] = b;
                _file.bans = ByKey.Values.ToList();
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

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(AuditLog.Folder);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(_file, true), Encoding.UTF8);
                if (File.Exists(FilePath))
                {
                    string bak = FilePath + ".bak";
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(FilePath, bak);
                }
                File.Move(tmp, FilePath);
            }
            catch (Exception e) { HostToolsPlugin.L.LogError("Saving bans.json failed: " + e.Message); }
        }
    }
}
