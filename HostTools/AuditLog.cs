using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// BepInEx/config/HostTools/audit.log: one tab-separated line per action (UTC time, actor, action, target, reason). Actions
    /// write their own lines (<c>kick pc</c>, <c>ban</c>, ...); console commands add <c>cmd &lt;command&gt;</c> lines whose reason is
    /// <c>&lt;outcome&gt; | &lt;line&gt;</c> (<see cref="CommandAudit"/>). At about
    /// 1 MB it moves to audit.1.log (replacing the previous one) and a new file starts. The newest entries are kept in memory for
    /// the menu and the API.
    /// </summary>
    internal static class AuditLog
    {
        internal const long RotateAt = 1024 * 1024;
        private const int Keep = 500;
        /// <summary>Entries written since the game started; tells whether a command's action logged itself.</summary>
        internal static int Writes;
        private static readonly List<Api.AuditEntry> Recent = new List<Api.AuditEntry>();
        private static readonly object Lock = new object();
        internal static string Folder => Path.Combine(Paths.ConfigPath, "HostTools");
        internal static string FilePath => Path.Combine(Folder, "audit.log");
        internal static string OldPath => Path.Combine(Folder, "audit.1.log");

        internal static void Init()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var lines = new List<string>();
                if (File.Exists(OldPath)) lines.AddRange(File.ReadAllLines(OldPath, Encoding.UTF8));
                if (File.Exists(FilePath)) lines.AddRange(File.ReadAllLines(FilePath, Encoding.UTF8));
                lock (Lock)
                    for (int i = Math.Max(0, lines.Count - Keep); i < lines.Count; i++)
                    {
                        var e = Parse(lines[i]);
                        if (e != null) Recent.Add(e);
                    }
            }
            catch (Exception e) { HostToolsPlugin.L.LogError("Reading the audit log failed: " + e.Message); }
        }

        /// <summary>Appends one entry. Never throws.</summary>
        internal static void Write(string actor, string action, string target, string reason)
        {
            var entry = new Api.AuditEntry(DateTime.UtcNow, Clean(actor), Clean(action), Clean(target), Clean(reason));
            lock (Lock)
            {
                Writes++;
                Recent.Add(entry);
                if (Recent.Count > Keep) Recent.RemoveRange(0, Recent.Count - Keep);
            }
            HostToolsPlugin.L?.LogInfo($"[audit] {entry.Actor}: {entry.Action} {entry.Target} {(entry.Reason.Length > 0 ? "(" + entry.Reason + ")" : "")}");
            try
            {
                Directory.CreateDirectory(Folder);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length >= RotateAt)
                {
                    if (File.Exists(OldPath)) File.Delete(OldPath);
                    File.Move(FilePath, OldPath);
                }
                File.AppendAllText(FilePath, Format(entry) + "\n", Encoding.UTF8);
            }
            catch (Exception e) { HostToolsPlugin.L?.LogOnce("audit write", "Writing the audit log failed: " + e.Message); }
        }

        /// <summary>The newest <paramref name="count"/> entries, newest first.</summary>
        internal static List<Api.AuditEntry> Newest(int count)
        {
            var list = new List<Api.AuditEntry>();
            lock (Lock)
                for (int i = Recent.Count - 1; i >= 0 && list.Count < count; i--) list.Add(Recent[i]);
            return list;
        }

        internal static string Format(Api.AuditEntry e) =>
            string.Join("\t", e.Time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), e.Actor, e.Action, e.Target, e.Reason);

        /// <summary>One line for the menu: local time, actor, action, target, reason.</summary>
        internal static string Short(Api.AuditEntry e) =>
            $"{e.Time.ToLocalTime():MM-dd HH:mm} {e.Actor}: {e.Action}{(e.Target.Length > 0 ? " " + e.Target : "")}{(e.Reason.Length > 0 ? " (" + e.Reason + ")" : "")}";

        private static Api.AuditEntry Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            var p = line.Split('\t');
            if (p.Length < 5) return null;
            if (!DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) return null;
            return new Api.AuditEntry(t, p[1], p[2], p[3], p[4]);
        }

        private static string Clean(string s) =>
            string.IsNullOrEmpty(s) ? "" : s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
