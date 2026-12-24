using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>The handle HostTools holds in the game's joinable set. Its type name lets a test find it.</summary>
    internal sealed class JoinHandle
    {
        public override string ToString() => "Host Tools close-joins hold";
    }

    /// <summary>
    /// Closes the lobby to new players with HostTools' own handle in <c>HawkNetworkManager.SetJoinable</c>, so the game's handles
    /// (GameInstance's count check, travel, the tutorial) stay untouched: the lobby is joinable only when no handle holds it.
    /// Held while "Close joins" is on or the player count has reached the cap. The handle set outlives the session
    /// (<c>HawkNetworkManager.cs:173-175, 3159-3192</c>, re-applied when the next server starts), so it's released when the
    /// session ends; otherwise the next lobby would start closed.
    /// </summary>
    internal static class Joins
    {
        internal static readonly JoinHandle Handle = new JoinHandle();
        private static bool _held;

        /// <summary>The host's "Close joins" switch. Resets when the session ends.</summary>
        internal static bool Closed { get; private set; }

        internal static bool Held => _held;

        internal static void SetClosed(bool closed, string actor)
        {
            if (Closed == closed) return;
            Closed = closed;
            AuditLog.Write(actor, closed ? "close joins" : "open joins", "", "");
            Recompute();
        }

        /// <summary>Holds or releases the handle from the switch and the count against the cap. Cheap when nothing changed.</summary>
        internal static void Recompute()
        {
            if (!CustomSession.Active) return;
            var hn = Session.Manager;
            if (hn == null) return;
            int count = Session.PlayerCount();
            try { SyncServerInformation(hn, count); }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "split-screen number", e); }
            bool hold = Closed || count >= hn.GetMaxPlayerCount();
            if (hold == _held) return;
            hn.SetJoinable(Handle, !hold);
            _held = hold;
        }

        /// <summary>
        /// The number the game's own split-screen check and player list should use: the live cap while there's room, the player
        /// count (so the check refuses, and every player keeps a row) when full or closed.
        /// </summary>
        internal static int GuestNumber(int count, int cap) => Math.Min(255, Closed ? Math.Max(count, 1) : Math.Max(cap, count));

        // serverInformation.maxPlayers is set once, at server start; the live cap has to be written there and sent again.
        private static void SyncServerInformation(HawkNetworkManager hn, int count)
        {
            if (count <= 0 || GameRefs.ServerInformation == null) return;   // loading between worlds: keep the last number
            int e = GuestNumber(count, hn.GetMaxPlayerCount());
            var info = hn.GetServerInformation();
            int old = info.maxPlayers;
            if (old == e) return;
            info.maxPlayers = (byte)e;
            GameRefs.ServerInformation.SetValue(hn, info);
            // The game's own send at connect (HawkNetworkManager.cs:496); 16 = ServerInfo.
            if (GameRefs.Connections?.GetValue(hn) is List<HawkConnection> conns)
                hn.HawkSendMessage(HawkDeliveryMethod.Reliable, 16, info.SerializeNonAlloc(), conns);
            HostToolsPlugin.L.LogInfo($"Split-screen joins: the game's number {old} -> {e}.");
        }

        /// <summary>Takes the handle out of the game's set. Called when the session ends.</summary>
        internal static void Release()
        {
            Closed = false;
            if (!_held) return;
            _held = false;
            var hn = Session.Manager;
            if (hn == null) return;
            if (!hn.IsOffline()) { hn.SetJoinable(Handle, true); return; }
            // SetJoinable does nothing offline; take the handle out directly and reopen if it was the last one.
            if (GameRefs.JoinableHandles?.GetValue(hn) is HashSet<object> set && set.Remove(Handle) && set.Count == 0)
                GameRefs.SetJoinableForced?.Invoke(hn, new object[] { true });
        }

        /// <summary>The game's own joinable flag (false while any handle holds the lobby closed).</summary>
        internal static bool GameSaysJoinable()
        {
            var hn = Session.Manager;
            return hn != null && hn.IsJoinable();
        }
    }

    /// <summary>
    /// A split-screen guest from a PC already in the game doesn't go through the joinable flag: the host admits it in
    /// <c>LocalPlayerManager.ServerRequestLocalPlayerJoin</c>. In custom games this refuses it on the exact count while joins
    /// are closed or the lobby is full, and tells that PC.
    /// </summary>
    internal static class GuestJoins
    {
        internal static PatchGroup Patches;
        private static readonly Dictionary<HawkConnection, float> LastBanner = new Dictionary<HawkConnection, float>();

        internal const string ClosedText = "Joins are closed on this server.";
        internal static string FullText(int cap) => $"This server is full ({cap} players).";

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Split-screen joins", g => g.Harmony.Patch(
                g.Method(typeof(LocalPlayerManager), "ServerRequestLocalPlayerJoin", typeof(ArraySegment<byte>), typeof(HawkConnection)),
                prefix: new HarmonyMethod(typeof(GuestJoins), nameof(Prefix))));
            if (!Patches.Active)
                HostToolsPlugin.L.LogWarning("Close joins and a full lobby don't refuse split-screen guests from PCs already in on this game version: " + Patches.Error);
        }

        internal static void Reset() => LastBanner.Clear();

        private static bool Prefix(HawkConnection player)
        {
            try
            {
                if (!CustomSession.Active || player == null) return true;
                var hn = Session.Manager;
                if (hn == null) return true;
                int cap = hn.GetMaxPlayerCount();
                int count = Math.Max(hn.GetCurrentPlayerCount(), Session.PlayerCount());   // the game's own count, LocalPlayerManager.cs:215
                bool closed = Joins.Closed;
                if (!closed && count < cap) return true;   // the game's check decides, on the synced number
                if (!player.Me) Tell(player, closed, cap, count);
                return false;
            }
            catch (Exception e)
            {
                ModSafe.Report(HostToolsPlugin.Instance, "split-screen join rule", e);
                return true;
            }
        }

        private static void Tell(HawkConnection c, bool closed, int cap, int count)
        {
            if (LastBanner.TryGetValue(c, out var t) && Time.realtimeSinceStartup - t <= 10f) return;
            LastBanner[c] = Time.realtimeSinceStartup;
            uint id = unchecked((uint)c.Id);
            var who = Net.Players.Where(p => !p.IsLocal && p.ConnectionId == id).OrderBy(p => p.LocalPlayerId).FirstOrDefault();
            if (who != null) ModNotify.Banner(HostToolsPlugin.Instance, who, closed ? ClosedText : FullText(cap));
            AuditLog.Write("host", "guest refused", $"{who?.Name ?? "?"} {PlatformIds.Of(c)}", closed ? "joins closed" : $"full ({count} of {cap})");
        }
    }
}
