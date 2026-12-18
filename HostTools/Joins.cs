using System.Collections.Generic;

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
            bool hold = Closed || Session.PlayerCount() >= hn.GetMaxPlayerCount();
            if (hold == _held) return;
            hn.SetJoinable(Handle, !hold);
            _held = hold;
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
}
