using System;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Watches for this PC starting and ending an online game as host. A session ends once the host has been out of it for 3 s,
    /// so a loading screen between worlds doesn't end it.
    /// </summary>
    internal static class Session
    {
        private const float EndGrace = 3f;
        private static bool _hosting;
        private static float _lostAt = -1f;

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

        internal static void Tick()
        {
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
            if (_lostAt < 0f) { _lostAt = Time.unscaledTime; return; }
            if (Time.unscaledTime - _lostAt < EndGrace) return;
            _hosting = false;
            _lostAt = -1f;
            Raise(Ended, "session end");
            CustomSession.OnEnded();
        }

        private static void Raise(Action e, string what)
        {
            if (e == null) return;
            foreach (Action h in e.GetInvocationList()) ModSafe.Run(HostToolsPlugin.Instance, what, h);
        }
    }
}
