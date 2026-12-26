using System;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Watches for this PC starting and ending an online game as host. It ends in the first Update after the connection is gone
    /// (the toolkit's session event; travel between worlds keeps the connection), and at the latest before the next game is
    /// hosted, so nothing of it (Close joins, custom rules) reaches the next lobby. Without the event, 3 s out of the game end it.
    /// </summary>
    internal static class Session
    {
        private const float EndGrace = 3f;
        private static bool _hosting;
        private static float _lostAt = -1f;
        private static bool _disconnected;

        internal static event Action Started;
        internal static event Action Ended;

        /// <summary>This PC is the server of an online game (not offline play, not a client).</summary>
        internal static bool IsOnlineHost => Net.IsAuthority && !Net.IsOffline && Net.InSession;

        /// <summary>
        /// The game's network manager (it outlives sessions), or null before the game made it: the getter would create one, so it's
        /// read only once the game's WobblyNetworkManager exists.
        /// </summary>
        internal static HawkNetworkManager Manager =>
            WobblyNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;

        /// <summary>Players in the game, split-screen players included (what the cap counts).</summary>
        internal static int PlayerCount()
        {
            var gi = UnitySingleton<GameInstance>.InstanceExists ? UnitySingleton<GameInstance>.Instance : null;
            return gi != null ? gi.GetPlayerControllers().Count : 0;
        }

        internal static void Init() => Net.SessionChanged += () => { if (_hosting && !IsOnlineHost) _disconnected = true; };

        /// <summary>Ends a session that's over but not ended yet. Called before a game is hosted.</summary>
        internal static void EndStale()
        {
            if (_hosting && !IsOnlineHost) End("hosting again");
        }

        internal static void Tick()
        {
            if (_hosting && _disconnected) End("disconnected");
            bool now = IsOnlineHost;
            if (now)
            {
                _lostAt = -1f;
                if (_hosting) return;
                _hosting = true;
                CustomSession.OnHostStarted(GameAccess.HostedFilter() == WobblyNetworkFilter.Game);
                Raise(Started, "session start");
                return;
            }
            if (!_hosting) return;
            if (_lostAt < 0f) { _lostAt = Time.realtimeSinceStartup; return; }
            if (Time.realtimeSinceStartup - _lostAt < EndGrace) return;
            End($"out of it for {EndGrace:F0} s");
        }

        private static void End(string why)
        {
            _hosting = false;
            _disconnected = false;
            _lostAt = -1f;
            bool held = Joins.Held;
            Raise(Ended, "session end");
            CustomSession.OnEnded();
            HostToolsPlugin.L.LogInfo($"Hosted session ended ({why}); joins hold {(held ? "released" : "wasn't set")}. Clocks: {Time.realtimeSinceStartup:F1} s real, {Time.unscaledTime:F1} s game.");
        }

        private static void Raise(Action e, string what)
        {
            if (e == null) return;
            foreach (Action h in e.GetInvocationList()) ModSafe.Run(HostToolsPlugin.Instance, what, h);
        }
    }
}
