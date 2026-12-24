using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// One audit line per console command in a custom game, from <see cref="ModConsole.Ran"/>: who, from which PC, the line and how
    /// it ended. A Host Tools command whose action wrote its own line adds none when it ran; a clean <c>players</c> or <c>bans</c>
    /// only reads and isn't logged.
    /// </summary>
    internal static class CommandAudit
    {
        /// <summary>What a handler left for the Ran that follows it.</summary>
        private sealed class Note
        {
            internal string Command;
            internal uint Actor;
            internal int Frame;
            internal bool ActionLogged;
            internal string Outcome;
        }

        private const int Longest = 300;
        private static bool _on;
        private static readonly HashSet<string> Quiet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "players", "bans" };
        private static Note _note;

        internal static void Init() => ModConsole.Ran += OnRan;

        internal static void SessionStarted() { _on = CustomSession.Active; _note = null; }

        internal static void SessionEnded() { _on = false; _note = null; }

        internal static Action<ConsoleCall> Wrap(Action<ConsoleCall> run) => c =>
        {
            int before = AuditLog.Writes;
            run(c);
            if (AuditLog.Writes != before && c.Player != null)
                _note = new Note { Command = c.Name, Actor = c.Player.NetworkId, Frame = Time.frameCount, ActionLogged = true };
        };

        internal static void NoteOutcome(ConsoleCall c, string outcome)
        {
            if (c.Player != null) _note = new Note { Command = c.Name, Actor = c.Player.NetworkId, Frame = Time.frameCount, Outcome = outcome };
        }

        internal static string ActorOf(ModPlayer p, bool forwarded) =>
            forwarded ? $"{Name(p)} (console, from {PcOf(p)})" : $"{Name(p)} (console)";

        private static string Name(ModPlayer p) => p?.Name ?? "host";

        private static string PcOf(ModPlayer p) => Roster.Of(p)?.Id.ToString() ?? "unknown PC";

        private static void OnRan(ModCommandRan ran) => ModSafe.Run(HostToolsPlugin.Instance, "command audit", () =>
        {
            var n = _note;
            _note = null;
            if (!_on || ran == null || ran.Player == null) return;
            bool match = n != null && n.Frame == Time.frameCount && n.Actor == ran.Player.NetworkId
                         && string.Equals(n.Command, ran.Command, StringComparison.OrdinalIgnoreCase);
            if (match && n.ActionLogged && ran.Result == ModCommandResult.Ran) return;   // the action wrote its own line
            if (ran.Result == ModCommandResult.Ran && ran.Reason == null && !ran.ReportedByClient && Quiet.Contains(ran.Command ?? "")) return;
            int kind = ran.ReportedByClient ? 2 : ran.Forwarded ? 1 : 0;
            string pc = kind == 0 ? "" : PcOf(ran.Player);
            var f = Format(ran.Player.Name, kind, pc, ran.Command, ran.Words, TargetsText(ran.Targets), ran.Result, ran.Reason, match ? n.Outcome : null);
            AuditLog.Write(f[0], f[1], f[2], f[3]);
        });

        private static string TargetsText(IReadOnlyList<ModPlayer> ts)
        {
            if (ts == null) return "";
            return string.Join("; ", ts.Select(t =>
            {
                var e = Roster.Of(t);
                return e != null ? Moderation.Target(e) : t.Name;   // null: already gone
            }));
        }

        /// <summary>
        /// The entry's actor, action, target and reason. <paramref name="kind"/>: 0 typed on the host, 1 forwarded by
        /// <paramref name="pc"/>, 2 only reported by it. The self-test calls it.
        /// </summary>
        internal static string[] Format(string name, int kind, string pc, string command, IReadOnlyList<string> words, string targets,
            ModCommandResult result, string reason, string outcome)
        {
            string actor = kind == 2 ? $"{name} (reported by {pc})" : kind == 1 ? $"{name} (console, from {pc})" : $"{name} (console)";
            return new[]
            {
                actor,
                "cmd " + (command ?? "").ToLowerInvariant(),
                targets ?? "",
                Cut(outcome ?? ResultText(kind, result, reason), Longest) + " | " + Cut(LineOf(command, words), Longest),
            };
        }

        private static string ResultText(int kind, ModCommandResult result, string reason)
        {
            string why = reason != null ? ": " + reason : "";
            if (kind == 2) return "Reported" + why;
            switch (result)
            {
                case ModCommandResult.Ran: return reason == null ? "Ran" : "Error" + why;
                case ModCommandResult.Refused: return "Refused" + why;
                case ModCommandResult.TooFast: return "Too fast";
                case ModCommandResult.Unknown: return "Unknown command";
                case ModCommandResult.Failed: return "Failed" + why;
                default: return result + why;
            }
        }

        private static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + "...";

        /// <summary>The line as it could be typed again: a word with spaces or quotes (or an empty one) is quoted.</summary>
        private static string LineOf(string command, IReadOnlyList<string> words)
        {
            var parts = new List<string> { command ?? "" };
            if (words != null)
                foreach (var w in words)
                    parts.Add(w.Length == 0 || w.Any(x => char.IsWhiteSpace(x) || x == '"')
                        ? "\"" + w.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
                        : w);
            return string.Join(" ", parts);
        }
    }
}
