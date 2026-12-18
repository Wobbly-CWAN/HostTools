using System;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// Kick (one split-screen guest, or the whole PC), ban and unban. Host only, custom games only. Two texts per kick or ban (D87):
    /// the reason goes to the audit log and the API; the message shows as a banner on that machine only, and the disconnect follows
    /// <see cref="MessageSeconds"/> later. No message: the disconnect is at once. The game's own kick (reason 0) makes a vanilla
    /// client show "kicked" and drops the whole machine, guests included. Never the host's own connection: that would end the
    /// host's session (<c>HawkNetworkManager.cs:2290-2298, 1168-1174</c>).
    /// </summary>
    internal static class Moderation
    {
        internal const float MessageSeconds = 4f;
        private static readonly HashSet<HawkConnection> Pending = new HashSet<HawkConnection>();
        private static readonly HashSet<uint> PendingGuests = new HashSet<uint>();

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
            if (effective == Api.KickScope.Player)
            {
                if (PendingGuests.Contains(e.Player.NetworkId)) return Api.Result.Done;
                if (!CanDropGuest()) return Api.Result.Failed;
                AuditLog.Write(actor, "kick player", $"{Target(e)} (only this guest leaves)", reason);
                DropGuestLater(e, message);
                Api.RaiseKicked(e.Player, e.Id, e.Name, reason, actor);
                return Api.Result.Done;
            }
            if (Pending.Contains(e.Connection)) return Api.Result.Done;   // already on its way out
            AuditLog.Write(actor, "kick pc", $"{Names(leaving)} {e.Id} (whole PC leaves)", reason);
            Disconnect(e.Connection, message);
            Api.RaiseKicked(e.Player, e.Id, e.Name, reason, actor);
            return Api.Result.Done;
        }

        internal static Api.Result Ban(PlayerEntry e, string reason, string message, string actor)
        {
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            if (!e.Id.Known) return Api.Result.NoPlatformId;
            bool added = BanStore.Add(e.Id, e.Name, actor, reason);
            if (added)
            {
                AuditLog.Write(actor, "ban", Target(e), reason);
                Api.RaiseBanned(e.Player, e.Id, e.Name, reason, actor);
            }
            if (!Pending.Contains(e.Connection)) Disconnect(e.Connection, message);
            return added ? Api.Result.Done : Api.Result.AlreadyBanned;
        }

        /// <summary>A ban by ID, for someone who isn't here. Works in and out of a session.</summary>
        internal static Api.Result BanId(PlatformId id, string name, string reason, string actor)
        {
            if (!id.Known) return Api.Result.NoPlatformId;
            if (!BanStore.Add(id, name, actor, reason)) return Api.Result.AlreadyBanned;
            AuditLog.Write(actor, "ban", $"{name} {id}".Trim(), reason);
            Api.RaiseBanned(null, id, name, reason, actor);
            // Someone with that ID may be playing right now. Only in a custom game: the plain Host button stays vanilla (D86).
            if (CustomSession.Active)
                foreach (var e in Roster.Read())
                    if (!e.OnHostMachine && e.Id.Known && e.Id.Key == id.Key && e.Connection != null && !Pending.Contains(e.Connection))
                        Disconnect(e.Connection, null);
            return Api.Result.Done;
        }

        internal static Api.Result Unban(PlatformId id, string actor)
        {
            var b = BanStore.Remove(id);
            if (b == null) return Api.Result.NotBanned;
            AuditLog.Write(actor, "unban", $"{b.name} {id}".Trim(), "");
            return Api.Result.Done;
        }

        /// <summary>
        /// Takes one split-screen guest of another machine out of the game, the rest of that machine stays: the private
        /// <c>LocalPlayerManager.ServerRequestLocalPlayerDropout(data, owner)</c> with a LocalPlayerMessage, which also keeps the
        /// server's joined-guest list and the EOS LOCAL_PLAYERS count right (game run 2: works, the guest's machine shows no text
        /// and its join prompt comes back). The host's own guests leave with the game's own drop-out.
        /// </summary>
        internal static Api.Result DropGuest(PlayerEntry e, string actor)
        {
            var r = DropGuestNow(e);
            if (r == Api.Result.Done) AuditLog.Write(actor, "drop guest", Target(e), "");
            return r;
        }

        private static bool CanDropGuest() =>
            GameRefs.GuestDropout != null && GameRefs.LocalPlayerMessage != null && GameRefs.MsgLocalId != null
            && GameRefs.MsgControllerId != null && GameRefs.MsgName != null;

        private static Api.Result DropGuestNow(PlayerEntry e)
        {
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            if (!e.IsGuest) return Api.Result.NotAGuest;
            if (!CanDropGuest()) return Api.Result.Failed;
            var pc = e.Player.GameController as PlayerController;
            if (pc == null || pc.networkObject == null) return Api.Result.NoPlayer;
            object msg = Activator.CreateInstance(GameRefs.LocalPlayerMessage);
            GameRefs.MsgLocalId.SetValue(msg, pc.GetLocalPlayerid());
            GameRefs.MsgControllerId.SetValue(msg, pc.networkObject.GetNetworkID());
            GameRefs.MsgName.SetValue(msg, pc.GetPlayerName() ?? "");
            var data = SerializerDeserializerExtensions.Serialize((IHawkMessage)msg);
            GameRefs.GuestDropout.Invoke(UnitySingleton<LocalPlayerManager>.Instance, new object[] { data, e.Connection });
            return Api.Result.Done;
        }

        /// <summary>The message to that PC (one banner for all its players), then the guest's drop-out after <see cref="MessageSeconds"/>; no message: at once.</summary>
        private static void DropGuestLater(PlayerEntry e, string message)
        {
            if (string.IsNullOrWhiteSpace(message) || !Notices.ToMachine(e.Connection, message.Trim()))
            {
                DropGuestNow(e);
                return;
            }
            uint id = e.Player.NetworkId;
            PendingGuests.Add(id);
            HostToolsPlugin.After(MessageSeconds, "delayed guest drop", () =>
            {
                bool was = PendingGuests.Remove(id);
                if (!was || !Session.IsOnlineHost) return;
                var now = Roster.Read().FirstOrDefault(x => x.Player.NetworkId == id);
                if (now != null) DropGuestNow(now);
            });
        }

        internal static void ForgetPending() { Pending.Clear(); PendingGuests.Clear(); }

        internal static bool IsLeaving(HawkConnection c) => c != null && Pending.Contains(c);

        internal static bool IsLeaving(PlayerEntry e) => e != null && (IsLeaving(e.Connection) || PendingGuests.Contains(e.Player.NetworkId));

        private static void Disconnect(HawkConnection c, string message)
        {
            if (c == null || c.Me || c.IsHost) return;   // never the host's own connection
            if (string.IsNullOrWhiteSpace(message) || !Notices.ToMachine(c, message.Trim()))
            {
                KickNow(c);
                return;
            }
            Pending.Add(c);
            HostToolsPlugin.After(MessageSeconds, "delayed kick", () =>
            {
                bool wasPending = Pending.Remove(c);
                var hn = Session.Manager;
                if (wasPending && Session.IsOnlineHost && hn != null && hn.GetPlayers().Contains(c)) KickNow(c);
            });
        }

        private static void KickNow(HawkConnection c)
        {
            var wnm = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
            if (wnm != null) wnm.KickPlayer(c);   // DisconnectPlayer(c, 0): the vanilla client shows "kicked"
        }

        internal static string Target(PlayerEntry e) => $"{e.Name} {e.Id}{(e.IsGuest ? " guest" : "")}";
    }
}
