using System;
using System.Linq;
using HarmonyLib;
using HawkNetworking;

namespace HostToolsSelfTest
{
    /// <summary>
    /// Keeps the test's lobbies closed to strangers, whatever Host Tools does. Once armed: hosting is refused before anything is
    /// created unless the manager says FriendsOnly, Lobby.SetPublic is refused, and any sign of a public lobby trips it.
    /// </summary>
    internal static class LobbyGuard
    {
        internal static string Tripped { get; private set; }
        internal static int Hosted { get; private set; }
        private static bool _armed;

        /// <summary>Patches and arms. Null, or why the run must not host.</summary>
        internal static string Arm()
        {
            try
            {
                var h = new Harmony("cwan.hosttools.selftest.lobbyguard");
                var host = AccessTools.DeclaredMethod(AccessTools.TypeByName(Edition.HostingManager), "HostServer", new[] { typeof(int) });
                if (host == null) return Edition.HostingManager + ".HostServer not found";
                // Last: Host Tools' own prefix may sit on the same method (Game Pass).
                h.Patch(host, prefix: new HarmonyMethod(typeof(LobbyGuard), nameof(HostPrefix)) { priority = Priority.Last });
                if (Edition.HasSteamLobby)
                {
                    var pub = AccessTools.Method(AccessTools.TypeByName("Steamworks.Data.Lobby"), "SetPublic");
                    if (pub == null) return "Lobby.SetPublic not found";
                    h.Patch(pub, prefix: new HarmonyMethod(typeof(LobbyGuard), nameof(SetPublicPrefix)));
                }
                _armed = true;
                return null;
            }
            catch (Exception e) { return e.GetBaseException().Message; }
        }

        internal static void Trip(string why) { if (Tripped == null) Tripped = why; }

        /// <summary>Unity's log, from Start on.</summary>
        internal static void OnLog(string msg)
        {
            if (!_armed) return;
            if (msg.StartsWith("PublicType changed: ") && !msg.EndsWith("FriendsOnly")) Trip("log: " + msg);
            if (msg.Contains("FRIENDS_ONLY attribute to False")) Trip("log: FRIENDS_ONLY set to False");
        }

        /// <summary>Every frame while a hosted session runs.</summary>
        internal static void Poll(HawkNetworkManager hn)
        {
            if (!_armed || Hosted == 0 || hn == null || !hn.IsServer() || hn.IsOffline()) return;
            var t = Edition.PublicTypeOf(hn);
            if (t != HawkPublicType.FriendsOnly) Trip("the manager says " + (t.HasValue ? t.ToString() : "nothing readable"));
            if (Edition.Seq(hn.GetPlayers()).Any(c => c != null && !c.Me)) Trip("someone else is connected");   // no names in the log
        }

        private static bool HostPrefix(HawkNetworkManager __instance)
        {
            HawkPublicType? t = null;
            try { t = Edition.PublicTypeOf(__instance); } catch (Exception) { }
            if (t == HawkPublicType.FriendsOnly) { Hosted++; return true; }
            Trip("hosting refused, the manager says " + (t.HasValue ? t.ToString() : "nothing readable"));
            return false;
        }

        private static bool SetPublicPrefix(ref bool __result)
        {
            Trip("Lobby.SetPublic was called (refused)");
            __result = false;
            return false;
        }
    }
}
