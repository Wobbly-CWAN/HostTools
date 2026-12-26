using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// HostTools' section in the toolkit's "Custom Multiplayer Game" window (D86): the player cap and the lobby's privacy, set
    /// before hosting. The rows are bound to the same stores the Server window and the console change (the config and the
    /// game's own option), so there's nothing to copy at Start; BeforeHost only logs what the session starts with.
    /// </summary>
    internal static class HostSetup
    {
        internal const string Title = "Host Tools";

        internal static void Init(HostToolsPlugin plugin)
        {
            ModHostSetup.AddSection(plugin, Title, Build);
            ModHostSetup.BeforeHost += ctx => ModSafe.Run(plugin, "custom game start", () =>
            {
                string problem = Privacy.Problem();
                if (problem != null)
                {
                    HostToolsPlugin.L.LogError("Custom game not started, its privacy can't be set: " + problem);
                    ctx.Cancel("Host Tools couldn't set who can join: " + problem + ".");
                    return;
                }
                HostToolsPlugin.L.LogInfo($"Custom game from the window: save slot {ctx.Slot}, max players {Cap.Wanted}, friends only {ServerMenu.FriendsOnly()}.");
                AuditLog.Write("host", "custom game", "", $"slot {ctx.Slot}, max players {Cap.Wanted}, {(ServerMenu.FriendsOnly() ? "friends only" : "public")}");
            });
            if (!ModHostSetup.Available) HostToolsPlugin.L.LogWarning("The toolkit's Custom Multiplayer Game window is off on this game version, so custom games can't start.");
        }

        internal static MenuInputOptions NameOptions() => new MenuInputOptions
        {
            MaxLength = LobbyName.MaxLength,
            Placeholder = "your name",
            Validate = v => v != null && v.Trim().Length > LobbyName.MaxLength ? $"At most {LobbyName.MaxLength} characters." : null,
        };

        private static void Build(MenuPage page)
        {
            var max = page.AddSlider("Max players", () => Settings.MaxPlayers.Value, v => Settings.MaxPlayers.Value = (int)v,
                1f, Settings.MinPlayers, Settings.MaxPlayersLimit, "0");
            max.Help = "Split-screen players count. Players without mods can join. Walls past 2000 m need every player to have Playable Area Expansion. You can change it later in the Server window (F8).";
            page.AddInput("Lobby name", () => Settings.LobbyName.Value, v => Settings.LobbyName.Value = (v ?? "").Trim(), NameOptions()).Help =
                "The name in the game's server browser. Empty: your name, as the game does.";
            var friends = page.AddCheckbox("Friends only", ServerMenu.FriendsOnly, v => ServerMenu.SetFriendsOnly(v, "host"));
            friends.Help = "The game's own option: only your friends find and join the lobby.";
            page.AddNote("Host Tools' rules (bans, locks, travel) apply only to games started here. The game's own Host button stays vanilla.");
        }
    }
}
