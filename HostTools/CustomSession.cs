namespace HostTools
{
    /// <summary>
    /// The one place that decides whether HostTools' rules apply (D86): only in an online game this PC hosts that was started as a
    /// custom game. The game's own Host button stays vanilla.
    /// </summary>
    internal static class CustomSession
    {
        private static bool _started;

        /// <summary>
        /// Whether the game being hosted right now is a custom one. Asked by the HostServer prefix (before the session exists) and
        /// when <see cref="Session"/> sees a session start.
        /// TODO(ModdingToolkit 0.4.7): return ModHostSetup.IsCustomSession and drop the [Dev] switch.
        /// </summary>
        internal static bool HostingAsCustom => Settings.TreatEveryHostAsCustom.Value;

        /// <summary>True while this PC hosts an online custom game (the island's game filter; the arcade isn't one).</summary>
        internal static bool Active => _started && Session.IsOnlineHost;

        internal static void OnHostStarted(bool gameFilter) => _started = gameFilter && HostingAsCustom;

        internal static void OnEnded() => _started = false;
    }
}
