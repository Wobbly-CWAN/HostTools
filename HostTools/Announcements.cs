using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Announcements as the game's banner on every machine (<c>ModNotify.BannerToAll</c>; vanilla clients show it, plain or rich text,
    /// queued banners play in order, about 3.5 s each). "Send now", and a repeat every N minutes while a custom game runs.
    /// The game keeps no banner history, so a missed one is gone.
    /// </summary>
    internal static class Announcements
    {
        private static float _next = -1f;

        internal static bool SendNow(string text, string actor)
        {
            if (!CustomSession.Active || string.IsNullOrWhiteSpace(text)) return false;
            var r = ModNotify.BannerToAll(HostToolsPlugin.Instance, text.Trim());
            if (r != ModSendResult.Queued && r != ModSendResult.RanHere) return false;
            AuditLog.Write(actor, "announce", "", text.Trim());
            return true;
        }

        internal static void Restart() => _next = Time.realtimeSinceStartup + Settings.AnnounceMinutes.Value * 60f;

        internal static void Tick()
        {
            if (!Settings.AnnounceRepeat.Value) { _next = -1f; return; }
            if (_next < 0f) { Restart(); return; }
            if (Time.realtimeSinceStartup < _next) return;
            Restart();
            string text = Settings.AnnounceMessage.Value;
            if (!string.IsNullOrWhiteSpace(text)) ModNotify.BannerToAll(HostToolsPlugin.Instance, text.Trim());   // repeats aren't audited, only the switch is
        }
    }
}
