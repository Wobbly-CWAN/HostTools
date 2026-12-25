using System;
using System.Collections.Generic;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// The player cap of custom games (2 to 16, default 8; D87). A prefix on the game's HostServer
    /// (<c>WobblyNetworkManager</c> and the Steam exe's override; <c>GameCoreNetworkManager</c> on Game Pass) sets the cap the game passes on, for the island's filter only
    /// (the arcade keeps 4). That reaches every layer: the manager, the Steam lobby (cap + 1 members, playermaxcount) and the EOS
    /// session (game run 1, both exes). While hosting, a new value is applied live to each layer (<see cref="ApplyLive"/>).
    /// </summary>
    internal static class Cap
    {
        internal static PatchGroup Patches;

        internal static int Wanted => Math.Max(Settings.MinPlayers, Math.Min(Settings.MaxPlayersLimit, Settings.MaxPlayers.Value));

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Player cap", g =>
            {
                var pre = new HarmonyMethod(typeof(Cap), nameof(HostServerPrefix));
                foreach (var target in GameAccess.HostServerTargets(g)) g.Patch(target, prefix: pre);
            });
            if (!Patches.Active) HostToolsPlugin.L.LogWarning("Custom games keep the game's cap of 4: " + Patches.Error);
            Settings.MaxPlayers.SettingChanged += (s, e) => ModSafe.Run(plugin, "live cap", OnSettingChanged);
        }

        /// <summary>The running game's cap, or the configured one when no game is hosted.</summary>
        internal static int CurrentCap()
        {
            var hn = Session.IsOnlineHost ? Session.Manager : null;
            return hn != null ? hn.GetMaxPlayerCount() : Wanted;
        }

        private static void HostServerPrefix(ref int maxPlayers)
        {
            try
            {
                if (!CustomSession.HostingAsCustom || maxPlayers <= 0) return;
                if (GameAccess.HostedFilter() != WobblyNetworkFilter.Game) return;
                int before = maxPlayers;
                maxPlayers = Wanted;
                HostToolsPlugin.L.LogInfo($"Hosting a custom game: max players {before} -> {maxPlayers}.");
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "HostServer prefix", e); }
        }


        private static void OnSettingChanged()
        {
            if (!CustomSession.Active) return;
            int cap = Wanted;
            int before = CurrentCap();
            if (cap == before) return;
            string how = ApplyLive(cap);
            AuditLog.Write("host", "max players", "", $"{before} -> {cap}");
            HostToolsPlugin.L.LogInfo($"Max players {before} -> {cap}: {how}");
        }

        /// <summary>
        /// Changes the cap of the running game on every layer (game run 1, live-cap runs, both exes): every maxPlayers field of the
        /// manager (the Crossplay exe's has an int shadowing a uint), the lobby data playermaxcount, the Steam lobby's MaxMembers,
        /// the EOS session (Crossplay exe), the game's own joinable check, then HostTools' hold. Lowering below the player count
        /// drops nobody; the lobby just closes. Returns what it did, for the log.
        /// </summary>
        internal static string ApplyLive(int cap)
        {
            var hn = Session.Manager;
            if (hn == null || !CustomSession.Active) return "not hosting a custom game";
            var done = new List<string>();
            done.AddRange(GameAccess.SetMaxPlayersFields(hn, cap));
            if (done.Count == 0) GameRefs.Missing($"{hn.GetType().Name}.maxPlayers", "changing the cap while hosting (it applies from the next game)");
            int players = Session.PlayerCount();
            try { hn.SetServerData("playermaxcount", cap.ToString()); done.Add("playermaxcount"); }
            catch (Exception e) { done.Add("playermaxcount failed: " + e.GetBaseException().Message); }
            done.Add(GameAccess.SteamLobby(hn, cap, players));
            if (GameRefs.IsCrossplayExe) done.Add(GameAccess.EosSetMaxPlayers(cap));
            // The game's own handle only rechecks the count when a player comes or goes; bring it up to date with its own rule
            // (GameInstance.Assign: count < max), or a raised cap would stay closed until then.
            var gi = UnitySingleton<GameInstance>.Instance;
            if (gi != null) hn.SetJoinable(gi, players < cap);
            Joins.Recompute();
            return string.Join("; ", done);
        }
    }
}
