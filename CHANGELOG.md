# Changelog

## 0.1.0 (unreleased)

Needs ModdingToolkit 0.4.7. Game 1.2, both exes (Steam and Crossplay).
- Custom games only: every rule and action applies in an online game started from the toolkit's "Custom Multiplayer Game" window (Custom Game on the World page), whose Host Tools section sets max players and friends only. The game's own Host button stays vanilla. `[Dev] TreatEveryHostAsCustom` is for tests.
- The Server window (F8, or from the Tab menu's Server page): settings, players, bans, announce, world, rules and log as tabs.
- Lobby name: the name in the game's server browser (the Steam lobby's lobbyname, the Crossplay session's SERVER_NAME), set in the Custom Game window or while hosting.
- Max players 2 to 16 (default 8), split-screen players included. It changes the running lobby too; lowering it below the player count closes joins and drops nobody. The arcade keeps the game's 4.
- Close joins, friends only, and the player count, on a "Server" entry in the Tab menu (the host's first player).
- Players list with each PC's platform ID (Steam ID, Epic ID on the Crossplay exe, IP address on direct IP). The list is grouped by PC (platform and ID, the host's PC marked, player count). Kick takes a scope, the host's choice: only a split-screen guest, or the whole PC (the first player of a PC always takes the PC). Ban acts on the whole PC.
- Kick and ban take a reason (audit log) and a message (a banner on that PC only, then the kick or guest drop 4 s later): two fields on the player's page, or the console's `--say`. Console `kickpc` kicks the whole PC. The audit log says the scope (`kick player`, `kick pc`) and who left. Bans live in `BepInEx/config/HostTools/bans.json` and are refused when the player tries to join again.
- Crossplay exe: a refused Game Pass join (a banned player) no longer blocks later Game Pass joins with "server no longer available": the player's Xbox ID reaches the session only after authentication.
- Announcements: send now, or repeat every N minutes.
- Rules: trips to Space and the Arcade for staff only (the host's own players for now), with a banner telling the refused player why; a phone box can't spawn a vehicle for another PC's player, and each player waits between vehicles.
- Time and weather locks that hold through sleeping.
- Audit log in `BepInEx/config/HostTools/audit.log`, rotated at 1 MB, and on the Log page.
- Console commands: `players`, `kick`, `ban`, `unban`, `bans`, `announce`, `lock`, `unlock`. Settings through `config cwan.hosttools`.
- `HostTools.Api` (version 1) for other mods: kick (whole PC; an overload with `Api.KickScope` is additive, so the version stays 1), ban, unban, ban checks, the audit log, and kick and ban events.
