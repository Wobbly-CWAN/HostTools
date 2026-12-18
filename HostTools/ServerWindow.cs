using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// The Server window (D86): the Server menu's pages as tabs, in the host's first player's view. Opened from the Tab menu's
    /// Server page or with F8 (<see cref="Settings.WindowKey"/>); one at a time.
    /// </summary>
    internal static class ServerWindow
    {
        private static HostToolsPlugin _plugin;
        private static ModWindow _open;

        internal static void Init(HostToolsPlugin plugin) => _plugin = plugin;

        internal static bool IsOpen => _open != null && _open.Active;

        /// <summary>F8: opens the window, or closes it when it's open.</summary>
        internal static void Toggle()
        {
            if (IsOpen) { _open.Close(); return; }
            var players = Net.LocalPlayers;
            Open(players.Count > 0 ? players[0] : null);
        }

        internal static void Open(ModPlayer player)
        {
            if (player == null) return;
            if (!ServerMenu.CanUse(player))
            {
                ModNotify.Show(_plugin, player, ModNotifyPlace.Feed, player.CanChangeHostRules
                    ? "The Server window is for custom online games (Custom Game on the World page)."
                    : "Only the host's first player can open the Server window.");
                return;
            }
            if (IsOpen) _open.Close();
            _open = ModUI.OpenWindow(_plugin, player, "Server", ServerMenu.WindowTabs(), w => { if (_open == w) _open = null; },
                new ModWindowOptions { RefreshSeconds = 2f });
            if (!_open.Active) HostToolsPlugin.L.LogWarning("The Server window didn't open: " + _open.Error);
        }

        internal static void Close()
        {
            if (IsOpen) _open.Close();
            _open = null;
        }
    }
}
