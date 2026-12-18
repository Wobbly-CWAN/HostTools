using System;
using System.Collections.Generic;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// Kick, ban, unban and dropping one remote split-screen guest. Host only, custom games only. Two texts per kick or ban (D87):
    /// the reason goes to the audit log and the API; the message shows as a banner on that machine only, and the disconnect follows
    /// <see cref="MessageSeconds"/> later. No message: the disconnect is at once. The game's own kick (reason 0) makes a vanilla
    /// client show "kicked" and drops the whole machine, guests included. Never the host's own connection: that would end the
    /// host's session (<c>HawkNetworkManager.cs:2290-2298, 1168-1174</c>).
    /// </summary>
    internal static class Moderation
    {
        internal const float MessageSeconds = 4f;
        private static readonly HashSet<HawkConnection> Pending = new HashSet<HawkConnection>();

        internal static Api.Result Check(PlayerEntry e)
        {
            if (!Session.IsOnlineHost) return Api.Result.NotHost;
            if (!CustomSession.Active) return Api.Result.NotCustomSession;
            if (e == null || e.Connection == null) return Api.Result.NoPlayer;
            if (e.OnHostMachine) return Api.Result.OwnMachine;
            return Api.Result.Done;
        }

        internal static Api.Result Kick(PlayerEntry e, string reason, string message, string actor)
        {
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            if (Pending.Contains(e.Connection)) return Api.Result.Done;   // already on its way out
            AuditLog.Write(actor, "kick", Target(e), reason);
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
            var r = Check(e);
            if (r != Api.Result.Done) return r;
            if (!e.IsGuest) return Api.Result.NotAGuest;
            if (GameRefs.GuestDropout == null || GameRefs.LocalPlayerMessage == null || GameRefs.MsgLocalId == null
                || GameRefs.MsgControllerId == null || GameRefs.MsgName == null) return Api.Result.Failed;
            var pc = e.Player.GameController as PlayerController;
            if (pc == null || pc.networkObject == null) return Api.Result.NoPlayer;
            object msg = Activator.CreateInstance(GameRefs.LocalPlayerMessage);
            GameRefs.MsgLocalId.SetValue(msg, pc.GetLocalPlayerid());
            GameRefs.MsgControllerId.SetValue(msg, pc.networkObject.GetNetworkID());
            GameRefs.MsgName.SetValue(msg, pc.GetPlayerName() ?? "");
            var data = SerializerDeserializerExtensions.Serialize((IHawkMessage)msg);
            GameRefs.GuestDropout.Invoke(UnitySingleton<LocalPlayerManager>.Instance, new object[] { data, e.Connection });
            AuditLog.Write(actor, "drop guest", Target(e), "");
            return Api.Result.Done;
        }

        internal static void ForgetPending() => Pending.Clear();

        internal static bool IsLeaving(HawkConnection c) => c != null && Pending.Contains(c);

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
