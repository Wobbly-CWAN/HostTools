using System;
using System.Collections.Generic;
using System.Linq;
using HostTools.Scripting;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Kick (one split-screen guest, or the whole PC), ban and unban. Host only, custom games only. Two texts per kick or ban (D87):
    /// the reason goes to the audit log and the API; the message shows as a banner on that machine only. The banner and the
    /// disconnect are the toolkit's (<see cref="ModPlayer.Disconnect"/>: banner on that PC, then the disconnect
    /// <see cref="MessageSeconds"/> later, at once without a message; the guest drop works on Mono hosts). The scope, the two
    /// texts, the audit and the events are Host Tools'. Never the host's own connection. Other mods' disconnects are audited
    /// from <see cref="Net.Disconnecting"/>.
    /// </summary>
    internal static class Moderation
    {
        internal const float MessageSeconds = 4f;
        // Who is on the way out, for "[being kicked]": PCs by connection, split-screen guests by network ID, until the time given.
        private static readonly Dictionary<uint, float> LeavingPc = new Dictionary<uint, float>(), LeavingGuest = new Dictionary<uint, float>();

        internal static void Init() => Net.Disconnecting += OnDisconnecting;

        // A kick another mod started through ModPlayer.Disconnect. Host Tools' own (Kick, Ban, BanId, and Api.Kick from other mods,
        // which goes through them) wrote their line already, so they're skipped by mod.
        private static void OnDisconnecting(ModDisconnecting d) => ModSafe.Run(HostToolsPlugin.Instance, "kick audit", () =>
        {
            if (d == null || d.Player == null || ReferenceEquals(d.Mod, HostToolsPlugin.Instance) || !CustomSession.Active) return;
            string by = (d.Mod?.Info?.Metadata?.Name ?? d.Mod?.Info?.Metadata?.GUID ?? "a mod") + " (mod)";
            var e = Roster.Of(d.Player);   // null when the player left at once (no message)
            string target = d.OnlyThisPlayer
                ? (e != null ? Target(e) : d.Player.Name) + " (only this guest leaves)"
                : (e != null ? $"{Names(Leaving(e, Api.KickScope.Pc, out _))} {e.Id}" : d.Player.Name) + " (whole PC leaves)";
            if (d.OnlyThisPlayer) Mark(LeavingGuest, d.Player.NetworkId, d.Message);
            else Mark(LeavingPc, d.Player.ConnectionId, d.Message);
            AuditLog.Write(by, d.OnlyThisPlayer ? "kick player" : "kick pc", target, d.Message ?? "");
            int pc = e != null ? ScriptLink.PcOf(e) : ScriptLink.Pcs.Of(null, d.Player.ConnectionId, d.Player.IsLocal, out _);
            Api.RaiseKicked(d.Player, e?.Id ?? default, e?.Name ?? d.Player.Name, d.Message, by,
                d.OnlyThisPlayer ? Api.KickScope.Player : Api.KickScope.Pc, pc);
        });

        internal static Api.Result Check(PlayerEntry e)
        {
            if (!Session.IsOnlineHost) return Api.Result.NotHost;
            if (!CustomSession.Active) return Api.Result.NotCustomSession;
            if (e == null || e.Connection == null) return Api.Result.NoPlayer;
            if (e.OnHostMachine) return Api.Result.OwnMachine;
            return Api.Result.Done;
        }

        /// <summary>Whole-PC kick (the API's original meaning).</summary>
        internal static Api.Result Kick(PlayerEntry e, string reason, string message, string actor) =>
            Kick(e, Api.KickScope.Pc, reason, message, actor);

        /// <summary>
        /// Who leaves when <paramref name="e"/> is kicked with <paramref name="scope"/>. A split-screen guest can leave alone; a PC's
        /// first player can't (the game ends that PC's connection with them), so both scopes take the whole PC. <paramref name="effective"/>
        /// is the scope that applies.
        /// </summary>
        internal static List<PlayerEntry> Leaving(PlayerEntry e, Api.KickScope scope, out Api.KickScope effective)
        {
            if (scope == Api.KickScope.Player && e.IsGuest) { effective = Api.KickScope.Player; return new List<PlayerEntry> { e }; }
            effective = Api.KickScope.Pc;
            var all = Roster.Read().Where(x => x.Connection != null && x.Connection == e.Connection).ToList();
            if (all.Count == 0) all.Add(e);
            return all;
        }

        internal static string Names(IEnumerable<PlayerEntry> list) => string.Join(", ", list.Select(x => x.Name));

        internal static Api.Result Kick(PlayerEntry e, Api.KickScope scope, string reason, string message, string actor)
        {
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            var leaving = Leaving(e, scope, out var effective);
            bool guest = effective == Api.KickScope.Player;
            string msg = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
            int pc = ScriptLink.PcOf(e);
            var d = e.Player.Disconnect(HostToolsPlugin.Instance, msg, onlyThisPlayer: guest);
            if (d == ModDisconnectResult.AlreadyLeaving) return Api.Result.Done;   // already on its way out: no second line or event
            if (d != ModDisconnectResult.Done) return Of(d);
            if (guest) Mark(LeavingGuest, e.Player.NetworkId, msg);
            else Mark(LeavingPc, e.Player.ConnectionId, msg);
            AuditLog.Write(actor, guest ? "kick player" : "kick pc",
                guest ? $"{Target(e)} (only this guest leaves)" : $"{Names(leaving)} {e.Id} (whole PC leaves)", reason);
            Api.RaiseKicked(e.Player, e.Id, e.Name, reason, actor, effective, pc);
            return Api.Result.Done;
        }

        private static Api.Result Of(ModDisconnectResult d)
        {
            switch (d)
            {
                case ModDisconnectResult.Done:
                case ModDisconnectResult.AlreadyLeaving: return Api.Result.Done;
                case ModDisconnectResult.NotAuthority: return Api.Result.NotHost;
                case ModDisconnectResult.ThisMachine: return Api.Result.OwnMachine;
                case ModDisconnectResult.NoPlayer: return Api.Result.NoPlayer;
                case ModDisconnectResult.Unavailable: return Api.Result.Unavailable;
                default: return Api.Result.Failed;
            }
        }

        private static void Mark(Dictionary<uint, float> marks, uint key, string message) =>
            marks[key] = Time.realtimeSinceStartup + (message != null ? MessageSeconds : 0f) + 2f;

        private static bool Marked(Dictionary<uint, float> marks, uint key) =>
            marks.TryGetValue(key, out var until) && Time.realtimeSinceStartup < until;

        internal static Api.Result Ban(PlayerEntry e, string reason, string message, string actor)
        {
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            if (!e.Id.Known) return Api.Result.NoPlatformId;
            bool added = BanStore.Add(e.Id, e.Name, actor, reason);
            if (added)
            {
                AuditLog.Write(actor, "ban", Target(e), reason);
                Api.RaiseBanned(e.Player, e.Id, e.Name, reason, actor, ScriptLink.PcOf(e));
            }
            if (!IsLeavingPc(e))
            {
                string msg = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
                var d = e.Player.Disconnect(HostToolsPlugin.Instance, msg);
                if (d == ModDisconnectResult.Done) Mark(LeavingPc, e.Player.ConnectionId, msg);
                else if (d != ModDisconnectResult.AlreadyLeaving)
                    HostToolsPlugin.L.LogWarning($"The ban of {e.Name} is saved, but their PC couldn't be disconnected ({d}).");
            }
            return added ? Api.Result.Done : Api.Result.AlreadyBanned;
        }

        /// <summary>A ban by ID, for someone who isn't here. Works in and out of a session.</summary>
        internal static Api.Result BanId(PlatformId id, string name, string reason, string actor)
        {
            if (!id.Known) return Api.Result.NoPlatformId;
            if (!BanStore.Add(id, name, actor, reason)) return Api.Result.AlreadyBanned;
            AuditLog.Write(actor, "ban", $"{name} {id}".Trim(), reason);
            var here = Roster.Read().FirstOrDefault(x => !x.OnHostMachine && x.Id.Known && string.Equals(x.Id.Key, id.Key, StringComparison.OrdinalIgnoreCase));
            Api.RaiseBanned(null, id, name, reason, actor, here != null ? ScriptLink.PcOf(here) : (int?)null);
            // Someone with that ID may be playing right now. Only in a custom game: the plain Host button stays vanilla (D86).
            if (CustomSession.Active)
            {
                var done = new HashSet<uint>();   // once per PC, guests included
                foreach (var e in Roster.Read())
                    if (!e.OnHostMachine && e.Id.Known && string.Equals(e.Id.Key, id.Key, StringComparison.OrdinalIgnoreCase) && e.Connection != null && !IsLeavingPc(e))
                        if (done.Add(e.Player.ConnectionId)) e.Player.Disconnect(HostToolsPlugin.Instance, null);
            }
            return Api.Result.Done;
        }

        internal static Api.Result Unban(PlatformId id, string actor)
        {
            var b = BanStore.Remove(id);
            if (b == null) return Api.Result.NotBanned;
            AuditLog.Write(actor, "unban", $"{b.name} {id}".Trim(), "");
            return Api.Result.Done;
        }

        internal static Api.Result UnbanRecord(BanRecord b, string actor)
        {
            if (!BanStore.RemoveRecord(b)) return Api.Result.NotBanned;
            AuditLog.Write(actor, "unban", $"{b.name} {b.Key}".Trim(), "");
            return Api.Result.Done;
        }

        internal static void ForgetPending() { LeavingPc.Clear(); LeavingGuest.Clear(); }

        private static bool IsLeavingPc(PlayerEntry e) => e != null && Marked(LeavingPc, e.Player.ConnectionId);

        internal static bool IsLeaving(PlayerEntry e) => e != null && (IsLeavingPc(e) || Marked(LeavingGuest, e.Player.NetworkId));

        internal static string Target(PlayerEntry e) => $"{e.Name} {e.Id}{(e.IsGuest ? " guest" : "")}";
    }
}
