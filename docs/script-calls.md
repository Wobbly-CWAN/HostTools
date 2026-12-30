# Script calls: Host Tools 0.3.0

What Host Tools offers to [WobblyScript](https://github.com/Wobbly-CWAN/WobblyScript) packs. Neither mod needs the other: these modules are there when the host has both (WobblyScript 1.0.0 or a later 1.x). Only the host's PC runs packs.

A pack lists each module it uses under `uses` in its manifest and gets it with `use(name, 1)`. Call every function with `.`, not `:`. A call marked `host` changes nothing that anyone sees. An argument of the wrong type, a text over its limit, and a handle of a player who has left are script errors, as with WobblyScript's own calls: wrap the call in `pcall` when the player may have gone.

Where an entry says "read from code", no game run has shown that part yet. The same holds for the failure words other than `host` and `rate`, and for `info.platform` answering `Steam` or `Epic`: those are checked offline or read from code.

## hosttools.info 1

Reading who is here. No permission needed. `local info = use("hosttools.info", 1)`

### hosttools.info.version() -> number, number
- since: 0.3.0
- works for: host

Gives the module's major and minor version, 1 and 0.

Works in any game.

Players without mods: see nothing; can't call it.

### hosttools.info.active() -> boolean, string?
- since: 0.3.0
- works for: host

Says whether Host Tools' rules apply: true, or false and why.

True only while this PC hosts a custom game. Why is `not_host` or `not_custom_game`.

Players without mods: see nothing; can't call it.

### hosttools.info.is_staff(p: player) -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the player is staff, which today means a player on the host's PC.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.on_host_pc(p: player) -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the player plays on the host's PC.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.is_guest(p: player) -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the player is a split-screen guest, not their PC's first player.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.same_pc(p: player) -> table?, string?
- since: 0.3.0
- works for: host

Lists the players on that player's PC, the first player first, `p` included.

These are the players a kick of the whole PC would take. The list holds player handles.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.pc(p: player) -> number?, boolean | string
- since: 0.3.0
- works for: host

Gives a small number for the player's PC, the same for everyone on it, and whether it is stable.

The host's PC is 0. When stable is true the number comes from the PC's platform ID and is the same after a rejoin, until the host ends the game. When it is false there was no ID and the number comes from the connection. No platform ID ever reaches a script. Over a direct IP connection the ID is the PC's IP address, so two PCs that join from the same address (behind one router) get the same number. `same_pc` tells who really shares a PC.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`. In that case the second value is the word.

Players without mods: see nothing; can't call it.

### hosttools.info.platform(p: player) -> string?, string?
- since: 0.3.0
- works for: host

Names the platform of the player's ID: `Steam`, `Epic`, `DirectIp`, or an empty string.

On the Crossplay exe and on a PC Game Pass host every player who joins reads `Epic`, Steam players too.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.is_banned(p: player) -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the player's platform ID is on the host's ban list.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.leaving(p: player) -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the player is already being kicked.

True during the few seconds between a kick and the disconnect. The `true` answer is read from code.

Outside a custom game it answers nil and why: `not_host`, `not_custom_game`. A player Host Tools doesn't list gives nil, `no_player`.

Players without mods: see nothing; can't call it.

### hosttools.info.max_players() -> number?, string?
- since: 0.3.0
- works for: host

Gives the player cap of the running game.

Outside a custom game this answers nil and why: `not_host` or `not_custom_game`.

Players without mods: see nothing; can't call it.

### hosttools.info.player_count() -> number?, string?
- since: 0.3.0
- works for: host

Gives the number of players in the game, split-screen players included.

Outside a custom game this answers nil and why: `not_host` or `not_custom_game`.

Players without mods: see nothing; can't call it.

### hosttools.info.cheats_allowed() -> boolean?, string?
- since: 0.3.0
- works for: host

Says whether the host's Cheats allowed setting is on.

A script can read the setting, not change it.

Outside a custom game this answers nil and why: `not_host` or `not_custom_game`.

Players without mods: see nothing; can't call it.

### hosttools.info.ban_count() -> number
- since: 0.3.0
- works for: host

Gives the number of bans on the host's list.

Works outside a custom game too.

Players without mods: see nothing; can't call it.

### event hosttools.info.kicked(action: {name: string, by: string, reason: string, scope: string, pc: number})
- since: 0.3.0
- works for: host

A player or a whole PC was kicked.

It comes for Host Tools' own kicks (Server window, console, scripts, other mods through `Api.Kick`) and for a kick another mod makes directly. The disconnect that follows a ban raises only `hosttools.info.banned`. The event for another mod's kick is read from code.

`name` is the player who was named, also when their whole PC leaves. `by` is who did it, as the audit log writes it: `<player name> (console)` for a console command, the player's name or `host` for the Server window, `script <pack id>`, `script <pack id> for <player name>`, the name a mod gave (or `another mod`), or `<mod name> (mod)` for a kick a mod made directly. Treat it as text to show, not to compare. `reason` may be an empty string; for another mod's direct kick it is the message that mod showed. `scope` is `player` for a split-screen guest who left alone, `pc` for a whole PC. `pc` is the number `info.pc` gives.

`name` is text, not a player handle: the player may be gone when your handler runs.

Players without mods: see nothing from the event.

### event hosttools.info.banned(action: {name: string, by: string, reason: string, pc?: number})
- since: 0.3.0
- works for: host

A PC or a platform ID was banned.

`name`, `by` and `reason` are as for `hosttools.info.kicked`. `pc` is nil when the banned person isn't in the game. A ban of an ID that is already banned raises nothing.

Players without mods: see nothing from the event.

## hosttools.emotes 1

The emote wheel. No permission needed. `local emotes = use("hosttools.emotes", 1)`

### hosttools.emotes.keys() -> table?, string?
- since: 0.3.0
- works for: host

Lists the game's emote keys, or gives nil and `unknown`.

The keys on game 1.2: Angry, Bye, Clap, Crying, Dance, Double Wave, Follow Me, Grumpy, Happy, Heart, LOL, Need Help, Sorry, Thanks, Thumbs Down, Thumbs Up, Wave, Well Done.

Players without mods: see nothing; can't call it.

### hosttools.emotes.thumbs_up() -> string?, string?
- since: 0.3.0
- works for: host

Gives the key of the thumbs-up emote, or nil and `unknown`.

Compare it with the key `hosttools.emotes.played` hands you.

Players without mods: see nothing; can't call it.

### hosttools.emotes.thumbs_down() -> string?, string?
- since: 0.3.0
- works for: host

Gives the key of the thumbs-down emote, or nil and `unknown`.

Players without mods: see nothing; can't call it.

### event hosttools.emotes.played(player: player, key: string)
- since: 0.3.0
- works for: everyone

A player used the emote wheel.

Only in custom games, and only for keys the game knows. While Host Tools can't read the game's list, any short plain text a PC sends as its emote gets through. At most 4 a second for each player; the rest are dropped. An emote the host's game plays on a joined player's character doesn't count. If Host Tools can't watch emotes on a game version it logs a warning and the event never comes.

A joined player's emote has been seen arriving over a direct IP connection only. Over Steam, Crossplay or with a PC Game Pass host it is read from code.

Players without mods: see their own emote as always. **They can trigger this** with the emote wheel, so it is the way for them to answer a pack.

## hosttools.kick 1

Kicking. A pack lists `hosttools.kick` under `grants` as well as `uses`, and the host is asked "Allow <pack>: Kick joined players (they can come back)". `local kick = use("hosttools.kick", 1)`

### hosttools.kick.kick(p: player, opts?: {reason?: string, message?: string, scope?: string}) -> boolean, string
- since: 0.3.0
- works for: everyone
- needs: hosttools.kick

Kicks a player or their whole PC: true and what left, or false and why.

`scope` is `player` (the default) or `pc`. `player` takes a split-screen guest alone; a PC's first player can't leave alone, so for them it takes the whole PC. The second value of a success says which happened: `player` or `pc`.

`message` shows on that PC only, and the disconnect follows about 4 seconds later; on a host PC that is stalling badly it takes longer. Without a message, or with one of only spaces, the kick is at once. `reason` goes to the audit log and the events, not to the kicked player. Both take at most 200 characters; tabs and line breaks become spaces.

Why, when false: `not_host`, `not_custom_game`, `no_player`, `host` (the player, or someone who would leave with them, is on the host's PC), `staff` (today that is the host's PC, so `host` answers first), `leaving` (already on the way out), `rate`, `unavailable` (a PC Game Pass host can't drop one split-screen guest yet; read from code) or `failed`.

A script never kicks a player on the host's PC, or staff. When a player's command started the chain, that player needs the right to kick as well, or the call raises `not allowed` (the host's own command passes; read from code for a joined player's).

Each pack can do 1 kick in 10 seconds and 6 in 10 minutes, counting successes only. Every success writes an audit line `script <pack id>` and shows the host a banner "<pack name> kicked <names>: <reason>".

Players without mods: see the message as the game's banner if you gave one, then the game's "kicked" screen; they can join again. They can't call it.

### hosttools.kick.can(p: player, scope?: string) -> boolean, string
- since: 0.3.0
- works for: host
- needs: hosttools.kick

Says whether a kick would go through now, without doing it.

Gives true and `player` or `pc`, or false and the word `kick.kick` would give, `rate` included. It counts nothing. It doesn't ask whether the player who typed a command may kick, so a pack can check before it starts a vote. On a PC Game Pass host it says true for a lone split-screen guest, and `kick.kick` then answers `unavailable`.

Its refusals for the host's players have run in a game; the true answer is read from code.

Players without mods: see nothing; can't call it.

## hosttools.ban 1

Banning. A pack lists `hosttools.ban` under `grants` as well as `uses`, and the host is asked "Allow <pack>: Ban joined players (until you unban them)". `local ban = use("hosttools.ban", 1)`

### hosttools.ban.ban(p: player, opts?: {reason?: string, message?: string}) -> boolean, string?
- since: 0.3.0
- works for: everyone
- needs: hosttools.ban

Bans the player's PC and kicks it: true, or false and why.

The ban is on the PC's platform ID, takes everyone playing on that PC, and stays after the game ends until the host unbans it. It covers one ID on one exe. A script can't unban, ban someone who isn't here, or read who is banned.

`message` and `reason` work as in `kick.kick`. A ban with a message is read from code.

Why, when false: `not_host`, `not_custom_game`, `no_player`, `host` (the player, or someone who would leave with them, is on the host's PC), `staff` (today that is the host's PC, so `host` answers first), `leaving` (already on the way out), `no_platform_id`, `already_banned`, `rate` or `failed`.

A script never bans a player on the host's PC, or staff. When a player's command started the chain, that player needs the right to ban as well, or the call raises `not allowed` (read from code for a joined player's command).

Each pack can do 1 ban in 30 seconds and 3 in 10 minutes, counting successes only; the `rate` answer for bans is read from code. Every success writes an audit line `script <pack id>` and shows the host a banner "<pack name> banned <name>: <reason>".

Players without mods: are kicked as with `kick.kick`; when they try to join again the game says they were kicked, with no reason. They can't call it.

### hosttools.ban.can(p: player) -> boolean, string?
- since: 0.3.0
- works for: host
- needs: hosttools.ban

Says whether a ban would go through now, without doing it.

Gives true, or false and the word `ban.ban` would give. It counts nothing and doesn't ask whether the player who typed a command may ban.

Its refusals for the host's players have run in a game; the true answer is read from code.

Players without mods: see nothing; can't call it.
