using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// The player cap of custom games (2 to 16, default 8; D87). A prefix on <c>WobblyNetworkManager.HostServer</c> and on the
    /// Steam exe's override <c>WobblyNetworkManagerSteam.HostServer</c> sets the cap the game passes on, for the island's filter only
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
                g.Harmony.Patch(g.Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "HostServer"), "WobblyNetworkManager.HostServer"), prefix: pre);
                // The Steam exe calls its own override, which doesn't call the base.
                var steam = AccessTools.TypeByName("WobblyNetworkManagerSteam");
                // The Crossplay exe has the type too, but without its own HostServer (the self-test's first run); only patch an override.
                var steamHost = steam != null ? AccessTools.DeclaredMethod(steam, "HostServer") : null;
                if (steamHost != null) g.Harmony.Patch(steamHost, prefix: pre);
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

        private static void HostServerPrefix(WobblyNetworkManager __instance, ref int maxPlayers)
        {
            try
            {
                if (!CustomSession.HostingAsCustom || maxPlayers <= 0) return;
                if (GameRefs.HostedFilter() != WobblyNetworkFilter.Game) return;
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
            foreach (var f in GameRefs.AllFields(hn.GetType(), "maxPlayers"))
            {
                f.SetValue(hn, Convert.ChangeType(cap, f.FieldType));
                done.Add(f.DeclaringType?.Name + ".maxPlayers");
            }
            if (done.Count == 0) GameRefs.Missing($"{hn.GetType().Name}.maxPlayers", "changing the cap while hosting (it applies from the next game)");
            int players = Session.PlayerCount();
            try { hn.SetServerData("playermaxcount", cap.ToString()); done.Add("playermaxcount"); }
            catch (Exception e) { done.Add("playermaxcount failed: " + e.GetBaseException().Message); }
            done.Add(SteamLobby(hn, cap, players));
            if (GameRefs.IsCrossplayExe) done.Add(EosSession(cap));
            // The game's own handle only rechecks the count when a player comes or goes; bring it up to date with its own rule
            // (GameInstance.Assign: count < max), or a raised cap would stay closed until then.
            var gi = UnitySingleton<GameInstance>.Instance;
            if (gi != null) hn.SetJoinable(gi, players < cap);
            Joins.Recompute();
            return string.Join("; ", done);
        }

        private static string SteamLobby(HawkNetworkManager hn, int cap, int players)
        {
            var field = GameRefs.FindField(hn.GetType(), "lobby");
            if (field == null) return "no Steam lobby";   // direct IP
            try
            {
                object lobby = field.GetValue(hn);
                var t = lobby.GetType();
                var idProp = t.GetProperty("Id")?.GetValue(lobby);
                if (idProp == null || !(idProp.GetType().GetProperty("IsValid")?.GetValue(idProp) is bool valid) || !valid) return "no Steam lobby yet";
                int max;
                if (GameRefs.IsCrossplayExe)
                {
                    // The carrier lobby there holds the Steam players plus the free places (SetSteamSessionMaxPlayers).
                    int members = t.GetProperty("MemberCount")?.GetValue(lobby) is int m ? m : 1;
                    max = Math.Max(1, members + cap - players);
                }
                else max = cap + 1;   // the Steam exe makes its lobby with cap + 1
                var prop = t.GetProperty("MaxMembers", BindingFlags.Instance | BindingFlags.Public);
                if (prop == null) { GameRefs.Missing("Steamworks Lobby.MaxMembers", "resizing the Steam lobby while hosting"); return "no MaxMembers"; }
                prop.SetValue(lobby, max);   // a Steam API call by lobby id, so setting it on the boxed copy is enough
                return "Steam lobby MaxMembers " + max;
            }
            catch (Exception e) { return "Steam lobby failed: " + e.GetBaseException().Message; }
        }

        private static string EosSession(int cap)
        {
            if (GameRefs.EosGetModification == null || GameRefs.EosUpdateSession == null || GameRefs.EosMaxPlayersOptions == null)
                return "EOS session unchanged (members missing)";
            try
            {
                object mod = GameRefs.EosGetModification.Invoke(null, null);
                if (mod == null) return "EOS: no session to change";
                object options = Activator.CreateInstance(GameRefs.EosMaxPlayersOptions);
                var p = GameRefs.EosMaxPlayersOptions.GetProperty("MaxPlayers");
                if (p != null) p.SetValue(options, (uint)cap);
                else GameRefs.EosMaxPlayersOptions.GetField("MaxPlayers")?.SetValue(options, (uint)cap);
                var setMax = mod.GetType().GetMethod("SetMaxPlayers");
                if (setMax == null) { GameRefs.Missing("SessionModification.SetMaxPlayers", "changing the cap of a running Crossplay session"); return "EOS: no SetMaxPlayers"; }
                object result = setMax.Invoke(mod, new[] { options });
                GameRefs.EosUpdateSession.Invoke(null, new[] { mod });
                return $"EOS SetMaxPlayers {result}, update sent";
            }
            catch (Exception e) { return "EOS failed: " + e.GetBaseException().Message; }
        }
    }
}
