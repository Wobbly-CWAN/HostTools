using BepInEx.Configuration;

namespace HostTools
{
    /// <summary>
    /// The host's settings (BepInEx/config/cwan.hosttools.cfg), last used values, changed live by the Server menu and the
    /// console's <c>config cwan.hosttools &lt;Section.Key&gt; &lt;value&gt;</c> (D45).
    /// </summary>
    internal static class Settings
    {
        internal const int MinPlayers = 2, MaxPlayersLimit = 16, DefaultPlayers = 8;

        internal static ConfigEntry<int> MaxPlayers;
        internal static ConfigEntry<string> LobbyName;
        internal static ConfigEntry<string> AnnounceMessage;
        internal static ConfigEntry<bool> AnnounceRepeat;
        internal static ConfigEntry<int> AnnounceMinutes;
        internal static ConfigEntry<bool> TravelStaffOnly;
        internal static ConfigEntry<string> TravelRefusedText;
        internal static ConfigEntry<int> PhoneBoxCooldown;
        internal static ConfigEntry<bool> CheatsAllowed;
        internal static ConfigEntry<bool> LockTime;
        internal static ConfigEntry<float> LockedHour;
        internal static ConfigEntry<bool> LockWeather;
        internal static ConfigEntry<string> LockedWeather;
        /// <summary>Read by <see cref="CustomSession"/> only.</summary>
        internal static ConfigEntry<bool> TreatEveryHostAsCustom;
        internal static ConfigEntry<KeyboardShortcut> WindowKey;

        internal static void Bind(ConfigFile c)
        {
            MaxPlayers = c.Bind("Server", "MaxPlayers", DefaultPlayers, new ConfigDescription(
                "Players in a custom online game, split-screen players included. Changes the lobby live while hosting; lowering it below the "
                + "player count closes joins and drops nobody. The arcade stays at the game's 4.",
                new AcceptableValueRange<int>(MinPlayers, MaxPlayersLimit)));

            LobbyName = c.Bind("Server", "LobbyName", "",
                "The lobby's name in the game's server browser, for custom games. Empty: the game's default, the host's name.");

            AnnounceMessage = c.Bind("Announce", "Message", "Welcome to the game.",
                "The announcement: shown as a banner on every machine by \"send now\" and by the repeat.");
            AnnounceRepeat = c.Bind("Announce", "Repeat", false, "Send the announcement every RepeatMinutes while hosting a custom game.");
            AnnounceMinutes = c.Bind("Announce", "RepeatMinutes", 15, new ConfigDescription("Minutes between repeated announcements.",
                new AcceptableValueRange<int>(1, 240)));

            TravelStaffOnly = c.Bind("Rules", "TravelStaffOnly", false,
                "Only staff (for now the host's own players) can start a trip to Space or the Arcade, or back. Other players' requests are declined.");
            TravelRefusedText = c.Bind("Rules", "TravelRefusedText", "Space and the Arcade are for staff on this server.",
                "Banner shown on the machine of a player whose trip was declined, next to the game's own \"Only the server can access this\".");
            PhoneBoxCooldown = c.Bind("Rules", "PhoneBoxCooldown", 30, new ConfigDescription(
                "Seconds a player waits between vehicles from a phone box (0: no wait). The host's own players don't wait. It covers phone boxes only: props spawned with Cheats Menu don't wait.",
                new AcceptableValueRange<int>(0, 600)));
            CheatsAllowed = c.Bind("Rules", "CheatsAllowed", true,
                "Cheats on this server (custom games). Off: only the host's first player can turn cheats on or use cheat commands; staff and everyone else are refused.");

            LockTime = c.Bind("World", "LockTime", false, "Hold the time of day on the island at LockedHour (custom games, host only). Sleeping doesn't move it.");
            LockedHour = c.Bind("World", "LockedHour", 12f, new ConfigDescription("Hour the time lock holds (0-24; 6 is sunrise, 12 noon).",
                new AcceptableValueRange<float>(0f, 24f)));
            LockWeather = c.Bind("World", "LockWeather", false, "Hold the weather on the island at LockedWeather (custom games, host only). Sleeping doesn't change it.");
            LockedWeather = c.Bind("World", "LockedWeather", "", "Name of the weather the lock holds, as the console's lock weather lists it. Empty: the island's weather when the lock starts to hold.");

            WindowKey = c.Bind("Keys", "ServerWindow", new KeyboardShortcut(UnityEngine.KeyCode.F8),
                "Opens and closes the Server window (the host's first player, in a custom online game).");

            TreatEveryHostAsCustom = c.Bind("Dev", "TreatEveryHostAsCustom", false,
                "Tests and development only: treat every online game this PC hosts as a custom game, as if it was started from the Custom Multiplayer Game window.");
        }
    }
}
