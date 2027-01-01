# Changelog

## 0.4.1 (unreleased)

Needs ModdingToolkit 0.6.0. WobblyScript is optional.
- The weather lock now holds on the island only, like the time lock. Before, it also changed the weather in arcade games.
- Turning on a lock in Space, the arcade or another world no longer takes that world's time or weather to the island. It holds the hour and weather set on the World page. If no weather was ever locked, it takes the island's own when you're back.
- With the time lock on, a trip to an arcade game no longer sets the clock there running.
- Commands that need a custom game now say where to start one: main menu, Play World, Custom Game.
- Shorter help lines on the Rules page, so they fit in the Server window.

## 0.4.0 (2027-01-01)

Needs ModdingToolkit 0.6.0. WobblyScript is optional.
- The default announcement is now "Welcome to the game." If you already have a settings file, it keeps the message it has.
- Script calls are one module, `hosttools`, instead of four. They need WobblyScript 1.2.0 or newer. With an older one Host Tools works as before, without script calls, and its window says so. Packs written for 0.3.0 need an update (see below).
- Without the host's permission, a kick or ban by a script answers "not allowed". The pack itself runs.
- A pack's limits on kicks and bans now hold for the whole hosted game. Before, they started again in each world.

### Changed or removed script calls

- The reasons a call gives are now phrases that a script can show to a player: `not the host`, `not a custom game`, `player left`, `the host`, `a staff member`, `already leaving`, `no platform id`, `already banned`, `not available right now`, `too soon` and `the game didn't do it` (before: `not_host`, `not_custom_game`, `no_player`, `host`, `staff`, `leaving`, `no_platform_id`, `already_banned`, `unavailable`, `rate` and `failed`).
- `hosttools.info.version` is gone. A pack's manifest says which version it uses.
- `hosttools.info.active` is now `hosttools.is_active`, a value without brackets.
- `hosttools.info.max_players` is now `hosttools.max_players`, a value without brackets.
- `hosttools.info.is_staff` is now `hosttools.is_staff`.
- `hosttools.info.is_guest` is now `hosttools.is_guest`.
- `hosttools.info.same_pc` is now `hosttools.same_pc`.
- `hosttools.info.pc` is now `hosttools.pc`.
- `hosttools.info.platform` is now `hosttools.platform`.
- `hosttools.info.on_host_pc` is gone. Use `player.is_on_host_pc`.
- `hosttools.info.player_count` is gone. Use `#players.all()`.
- `hosttools.info.leaving` is gone. `hosttools.can_kick` answers it.
- `hosttools.info.is_banned`, `hosttools.info.ban_count` and `hosttools.info.cheats_allowed` are gone.
- `event hosttools.info.kicked` is now the event `hosttools.kicked`.
- `event hosttools.info.banned` is now the event `hosttools.banned`.
- `event hosttools.emotes.played` is now the event `hosttools.emoted`.
- `hosttools.emotes.thumbs_up` is now `hosttools.thumbs_up`, a value without brackets.
- `hosttools.emotes.thumbs_down` is now `hosttools.thumbs_down`, a value without brackets.
- `hosttools.emotes.keys` is gone.
- `hosttools.kick.kick` is now `hosttools.kick`.
- `hosttools.kick.can` is now `hosttools.can_kick`.
- `hosttools.ban.ban` is now `hosttools.ban`.
- `hosttools.ban.can` is now `hosttools.can_ban`.

## 0.3.0 (2026-12-30)

Needs ModdingToolkit 0.6.0. WobblyScript is optional.
- Script calls: with WobblyScript 1.0 or a later 1.x installed, script packs get four modules, `hosttools.info`, `hosttools.emotes`, `hosttools.kick` and `hosttools.ban`. They are listed in [docs/script-calls.md](docs/script-calls.md). Neither mod needs the other.
- Kick and ban by a script need the host's permission for that pack, never touch the host's PC or staff, are limited per pack, write an audit line and show the host a banner.
- A script can see which emote a player used, also a player without mods.
- `Api.PlayerKicked` now also fires for a kick another mod makes through `ModPlayer.Disconnect`.

## 0.2.0 (2026-12-27)

Needs ModdingToolkit 0.6.0. Game 1.2: the Steam exe, the Crossplay exe and PC Game Pass.
- PC Game Pass build (`HostTools-IL2CPP` zip), so a Game Pass player can host. Each PC is listed with its Epic ID. The README has what works there.
- On a Game Pass host, kicking only one split-screen guest isn't possible yet (`Api.Result.Unavailable`): kick the whole PC. The weather lock there puts the locked weather back within about half a second.
- The host's own PC shows its platform ID in the players list.
- bans.json from 0.1.0 is read as it is; an IPv6 ban's scope is dropped and saved so with the next change.
- Any listed ban can be unbanned, also one whose ID isn't valid.
- `Api.Ban`, `Unban` and `IsBanned` by ID check the ID's shape.
- The travel rule and the phone box run on the toolkit's RPC rules.
- Friends only holds from the moment the lobby is made; before, it could be listed as public briefly.
- Closing joins no longer carries over to the next lobby when you host again right after leaving.

Known problems:
- The game can crash if the host loses its connection to Epic while hosting online (Crossplay and PC Game Pass). It's a bug in the game and happens without mods too. Changing the join setting, player limit or lobby name while the connection is down makes it more likely.
- On Crossplay and PC Game Pass, Friends only hides the lobby from the server list. Someone who has the invite code can still join.

## 0.1.0 (2026-12-24)

Needs ModdingToolkit 0.4.10. Game 1.2, both exes (Steam and Crossplay).
- Custom games only: every rule and action applies in an online game started from the toolkit's "Custom Multiplayer Game" window (Custom Game on the World page), whose Host Tools section sets max players and friends only. The game's own Host button stays vanilla. `[Dev] TreatEveryHostAsCustom` is for tests.
- The Server window (F8, or from the Tab menu's Server page): settings, players, bans, announce, world, rules and log as tabs.
- Lobby name: the name in the game's server browser (the Steam lobby's lobbyname, the Crossplay session's SERVER_NAME), set in the Custom Game window or while hosting.
- Max players 2 to 16 (default 8), split-screen players included. It changes the running lobby too; lowering it below the player count closes joins and drops nobody. The arcade keeps the game's 4. The Custom Game window says that walls past 2000 m need every player to have Playable Area Expansion.
- Close joins, friends only, and the player count, on a "Server" entry in the Tab menu (the host's first player).
- Close joins and the live cap now apply to split-screen guests joining from PCs already in the game; a refused guest's PC gets a banner.
- Players list with each PC's platform ID (Steam ID, Epic ID on the Crossplay exe, IP address on direct IP). The list is grouped by PC (platform and ID, the host's PC marked, player count). Kick takes a scope, the host's choice: only a split-screen guest, or the whole PC (the first player of a PC always takes the PC). Ban acts on the whole PC.
- Kick and ban take a reason (audit log) and a message (a banner on that PC only, then the kick or guest drop 4 s later; the message shows as the game's banner, cut to 200 characters): two fields on the player's page, or the console's `--say`. Console `kickpc` kicks the whole PC. The audit log says the scope (`kick player`, `kick pc`) and who left. Bans live in `BepInEx/config/HostTools/bans.json` and are refused when the player tries to join again.
- Crossplay exe: a refused Game Pass join (a banned player) no longer blocks later Game Pass joins with "server no longer available": the player's Xbox ID reaches the session only after authentication.
- Announcements: send now, or repeat every N minutes.
- Rules: trips to Space and the Arcade for staff only (the host's own players for now), with a banner telling the refused player why; a phone box can't spawn a vehicle for another PC's player, and each player waits between vehicles (phone boxes only: Cheats Menu's spawns don't wait).
- A declined trip to Space or the Arcade now says "Only the server can access this" (the game's own text, in the player's language) instead of "The following players had an error: {0}".
- Time and weather locks that hold through sleeping.
- Audit log in `BepInEx/config/HostTools/audit.log`, rotated at 1 MB, and on the Log page, plus one line per console command in a custom game (who, from which PC, the line and how it ended); lines a client reports about its own cheats are marked as reported, and kicks other mods start (as `<mod> (mod)`).
- Console commands on the toolkit's command engine: `players`, `kick`, `kickpc`, `ban`, `unban`, `bans`, `announce`, `lock`. Quoted text stays whole, commas included, and there's no argument limit. `unlock` is gone (Cheats Menu has its own): use `lock time off` and `lock weather off`. Settings through `config cwan.hosttools`.
- `money <player> N|+N|-N` (cheats on) for another PC's player: a take applies at once; a gift waits for that player to accept on their screen, and a player without ModdingToolkit can't get one.
- Permissions in custom games, through the toolkit's: staff (for now the players on the host's PC) can use Host Tools' commands, but can't aim them at the host's players or other staff; the host's first player can aim at anyone. With `Rules.CheatsAllowed` off (Rules page), only the host's first player can turn cheats on or use cheat commands. In other games Host Tools has no say.
- `HostTools.Api` (version 1) for other mods: kick (whole PC; an overload with `Api.KickScope` is additive, so the version stays 1), ban, unban, ban checks, the audit log, and kick and ban events.
