using HawkNetworking;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// The game's banner (top left, about 3 s, queued one after another), which vanilla clients show. To everyone through
    /// <c>NotificationManager.ServerQueuePrompt</c>; to one machine by sending the same prompt RPC to that connection only
    /// (game run 2: only that machine shows it). A machine shows one banner for all its split-screen players.
    /// </summary>
    internal static class Notices
    {
        private static NotificationManager _cached;

        private static NotificationManager Manager()
        {
            if (_cached == null) _cached = Object.FindObjectOfType<NotificationManager>();
            return _cached;
        }

        /// <summary>A banner on every machine. False when there's no NotificationManager here (main menu, loading).</summary>
        internal static bool ToAll(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var nm = Manager();
            if (nm == null || nm.networkObject == null) return false;
            nm.ServerQueuePrompt(text);
            return true;
        }

        /// <summary>A banner on the machine of <paramref name="connection"/> only (the host's own machine shows it locally).</summary>
        internal static bool ToMachine(HawkConnection connection, string text)
        {
            if (connection == null || string.IsNullOrEmpty(text)) return false;
            var nm = Manager();
            if (nm == null || nm.networkObject == null) return false;
            if (connection.Me) { nm.QueuePrompt(text); return true; }
            if (GameRefs.PromptRpc == null) return false;
            byte rpc = (byte)GameRefs.PromptRpc.GetValue(nm);
            nm.networkObject.SendRPC(rpc, connection, text);
            return true;
        }
    }
}
