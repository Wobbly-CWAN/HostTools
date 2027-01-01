# Script calls: Host Tools 0.4.1

Format: 2

What Host Tools offers to [WobblyScript](https://github.com/Wobbly-CWAN/WobblyScript) packs: one module, `hosttools`. It is there when the host has Host Tools and WobblyScript 1.2.0 or a later 1.x. Only the host's PC runs packs. Neither mod needs the other for anything else.

A pack that uses the module says so in its `wobblyscript.json`, and lists under `permissions` what it wants to do to players:

```json
{ "id": "my-pack", "name": "My pack", "version": "1.0.0", "wobblyscript": "1.2",
  "uses": { "hosttools": 1 }, "permissions": [ "hosttools.kick" ] }
```

```lua
local hosttools = use("hosttools")

if hosttools.is_active then print("Up to " .. hosttools.max_players .. " players") end

hosttools.emoted:connect(function(player, emote)
  if emote == hosttools.thumbs_down then print(player.name .. " says no") end
end)

commands.register{ id = "remove", help = "Kicks a player by name", run = function(by, args)
  local player = players.find(args[1] or "")
  if not player then return false, "No such player" end
  local ok, why = hosttools.kick(player, { reason = "removed by command" })
  if not ok then return false, why end
end }
```

The permissions are `hosttools.kick`, "Kick joined players (they can come back)", and `hosttools.ban`, "Ban joined players (until you unban them)". The host is asked "Allow <pack>: <that text>" for each one the pack lists. Reading needs no permission. A pack runs without the host's yes: the calls that need it answer `false, "not allowed"`.

Read a value such as `hosttools.max_players` without brackets, and call a function with `.`, not `:`. A call marked `host` changes nothing that anyone sees. An argument of the wrong type, a text over its limit, and a handle of a player who has left are script errors, as with WobblyScript's own calls: check `player.is_valid` when the player may have gone.

Most game runs behind this page were made with Host Tools 0.3.0 and WobblyScript 1.0, where these calls had other names. With Host Tools 0.4.0 and WobblyScript 1.2.0, every call was tried in the game on Steam for the host's own players, and the Vote Kick pack used these calls with a joined player on a second PC. Where an entry says "read from code", no run has shown that part. The same holds for the reasons other than `the host`, `too soon` and `not allowed`, and for `hosttools.platform` answering `Epic`.

## hosttools 1

### hosttools.is_active -> boolean
- since: 0.4.0
- works for: host

Says whether Host Tools' rules apply, which is only while this PC hosts a custom game.

Needs no permission. The other calls about players, and `max_players`, answer only while it is true.

Players without mods: see nothing. Players with mods: the same.

### hosttools.max_players -> number?
- since: 0.4.0
- works for: host

Gives the player cap of the running game.

Needs no permission. It is nil outside a custom game.

Players without mods: see nothing. Players with mods: the same.

### hosttools.thumbs_up -> string?
- since: 0.4.0
- works for: host

Gives the key of the thumbs-up emote.

Needs no permission. Compare it with the key the event `hosttools.emoted` hands you. It is nil when this game version doesn't give the key.

Players without mods: see nothing. Players with mods: the same.

### hosttools.thumbs_down -> string?
- since: 0.4.0
- works for: host

Gives the key of the thumbs-down emote.

Needs no permission. It is nil when this game version doesn't give the key.

Players without mods: see nothing. Players with mods: the same.

### hosttools.is_staff(player: player) -> boolean?, string?
- since: 0.4.0
- works for: host

Says whether the player is staff, which today means a player on the host's PC.

Needs no permission. Outside a custom game it answers nil and why: `not the host`, `not a custom game`. A player Host Tools doesn't list gives nil, `player left`.

Players without mods: see nothing. Players with mods: the same.

### hosttools.is_guest(player: player) -> boolean?, string?
- since: 0.4.0
- works for: host

Says whether the player is a split-screen guest, not their PC's first player.

Needs no permission. It answers nil and why as `hosttools.is_staff` does.

Players without mods: see nothing. Players with mods: the same.

### hosttools.same_pc(player: player) -> player[]?, string?
- since: 0.4.0
- works for: host

Lists the players on that player's PC, the first player first, the player included.

Needs no permission. These are the players a kick of the whole PC would take. It answers nil and why as `hosttools.is_staff` does.

Players without mods: see nothing. Players with mods: the same.

### hosttools.pc(player: player) -> number?, boolean | string
- since: 0.4.0
- works for: host

Gives a small number for the player's PC, the same for everyone on it, and whether it is stable.

Needs no permission. The host's PC is 0. When stable is true the number comes from the PC's platform ID and is the same after a rejoin, until the host ends the game. When it is false there was no ID and the number comes from the connection. No platform ID ever reaches a script. Over a direct IP connection the ID is the PC's IP address, so two PCs that join from the same address (behind one router) get the same number. `hosttools.same_pc` tells who really shares a PC.

It answers nil and why as `hosttools.is_staff` does. In that case the second value is the reason.

Players without mods: see nothing. Players with mods: the same.

### hosttools.platform(player: player) -> string?, string?
- since: 0.4.0
- works for: host

Names the platform of the player's ID: `Steam`, `Epic`, `DirectIp`, or an empty string.

Needs no permission. On the Crossplay exe and on a PC Game Pass host every player who joins reads `Epic`, Steam players too. It answers nil and why as `hosttools.is_staff` does.

Players without mods: see nothing. Players with mods: the same.

### hosttools.kick(player: player, options?: {reason?: string, message?: string, scope?: string}) -> boolean, string
- since: 0.4.0
- works for: everyone
- needs: hosttools.kick

Kicks a player or their whole PC: true and what left, or false and why.

`scope` is `player` (the default) or `pc`. `player` takes a split-screen guest alone; a PC's first player can't leave alone, so for them it takes the whole PC. The second value of a success says which happened: `player` or `pc`.

`message` shows on that PC only, and the disconnect follows about 4 seconds later; on a host PC that is stalling badly it takes longer. Without a message, or with one of only spaces, the kick is at once. `reason` goes to the audit log and the events, not to the kicked player. Both take at most 200 characters; tabs and line breaks become spaces.

Why, when false: `not allowed` (no permission from the host), `not the host`, `not a custom game`, `player left`, `the host` (the player, or someone who would leave with them, is on the host's PC), `a staff member` (today that is the host's PC, so `the host` answers first), `already leaving`, `too soon`, `not available right now` (a PC Game Pass host can't drop one split-screen guest yet; read from code) or `the game didn't do it`.

A script never kicks a player on the host's PC, or staff. When a player's command started the chain, that player needs the right to kick as well, or the call raises `not allowed` (the host's own command passes; read from code for a joined player's).

Each pack can do 1 kick in 10 seconds and 6 in 10 minutes, counting successes only. Every success writes an audit line `script <pack id>` and shows the host a banner "<pack name> kicked <names>: <reason>".

Players without mods: see the message as the game's banner if you gave one, then the game's "kicked" screen; they can join again. Players with mods: the same.

### hosttools.can_kick(player: player, scope?: string) -> boolean, string
- since: 0.4.0
- works for: host
- needs: hosttools.kick

Says whether a kick would go through now, without doing it.

Gives true and `player` or `pc`, or false and the reason `hosttools.kick` would give, `too soon` included. It counts nothing. It doesn't ask whether the player who typed a command may kick, so a pack can check before it starts a vote. On a PC Game Pass host it says true for a lone split-screen guest, and `hosttools.kick` then answers `not available right now`.

Its refusals for the host's players have run in a game; the true answer is read from code.

Players without mods: see nothing. Players with mods: the same.

### hosttools.ban(player: player, options?: {reason?: string, message?: string}) -> boolean, string?
- since: 0.4.0
- works for: everyone
- needs: hosttools.ban

Bans the player's PC and kicks it: true, or false and why.

The ban is on the PC's platform ID, takes everyone playing on that PC, and stays after the game ends until the host unbans it. It covers one ID on one exe. A script can't unban, ban someone who isn't here, or read who is banned.

`message` and `reason` work as in `hosttools.kick`. A ban with a message is read from code.

Why, when false: `not allowed` (no permission from the host), `not the host`, `not a custom game`, `player left`, `the host` (the player, or someone who would leave with them, is on the host's PC), `a staff member` (today that is the host's PC, so `the host` answers first), `already leaving`, `no platform id`, `already banned`, `too soon` or `the game didn't do it`.

A script never bans a player on the host's PC, or staff. When a player's command started the chain, that player needs the right to ban as well, or the call raises `not allowed` (read from code for a joined player's command).

Each pack can do 1 ban in 30 seconds and 3 in 10 minutes, counting successes only and apart from its kicks; the `too soon` answer for bans is read from code. Every success writes an audit line `script <pack id>` and shows the host a banner "<pack name> banned <name>: <reason>".

Players without mods: are kicked as with `hosttools.kick`; when they try to join again the game says they were kicked, with no reason. Players with mods: the same.

### hosttools.can_ban(player: player) -> boolean, string?
- since: 0.4.0
- works for: host
- needs: hosttools.ban

Says whether a ban would go through now, without doing it.

Gives true, or false and the reason `hosttools.ban` would give. It counts nothing and doesn't ask whether the player who typed a command may ban.

Its refusals for the host's players have run in a game; the true answer is read from code.

Players without mods: see nothing. Players with mods: the same.

### event hosttools.emoted(player: player, emote: string)
- since: 0.4.0
- works for: everyone

A player used the emote wheel.

Needs no permission. Only in custom games, and only for keys the game knows: on game 1.2 they are Angry, Bye, Clap, Crying, Dance, Double Wave, Follow Me, Grumpy, Happy, Heart, LOL, Need Help, Sorry, Thanks, Thumbs Down, Thumbs Up, Wave and Well Done. While Host Tools can't read the game's list, any short plain text a PC sends as its emote gets through. At most 4 a second for each player; the rest are dropped. An emote the host's game plays on a joined player's character doesn't count. If Host Tools can't watch emotes on a game version it logs a warning and the event never comes.

A joined player's emote has been seen arriving over a direct IP connection only. Over Steam, Crossplay or with a PC Game Pass host it is read from code.

Players without mods: see their own emote as always, and **can trigger this** with the emote wheel, so it is the way for them to answer a pack. Players with mods: the same.

### event hosttools.kicked(action: {name: string, by: string, reason: string, scope: string, pc: number})
- since: 0.4.0
- works for: host

A player or a whole PC was kicked.

Needs no permission. It comes for Host Tools' own kicks (Server window, console, scripts, other mods through `Api.Kick`) and for a kick another mod makes directly. The disconnect that follows a ban raises only `hosttools.banned`. The event for another mod's kick is read from code.

`name` is the player who was named, also when their whole PC leaves. `by` is who did it, as the audit log writes it: `<player name> (console)` for a console command, the player's name or `host` for the Server window, `script <pack id>`, `script <pack id> for <player name>`, the name a mod gave (or `another mod`), or `<mod name> (mod)` for a kick a mod made directly. Treat it as text to show, not to compare. `reason` may be an empty string; for another mod's direct kick it is the message that mod showed. `scope` is `player` for a split-screen guest who left alone, `pc` for a whole PC. `pc` is the number `hosttools.pc` gives.

`name` is text, not a player handle: the player may be gone when your handler runs.

Players without mods: see nothing from the event. Players with mods: the same.

### event hosttools.banned(action: {name: string, by: string, reason: string, pc?: number})
- since: 0.4.0
- works for: host

A PC or a platform ID was banned.

Needs no permission. `name`, `by` and `reason` are as for `hosttools.kicked`. `pc` is nil when the banned person isn't in the game. A ban of an ID that is already banned raises nothing.

Players without mods: see nothing from the event. Players with mods: the same.

#### From 0.3.0 to 0.4.0

A pack written for 0.3.0 needs these changes, besides `"wobblyscript": "1.2"`, `"uses": { "hosttools": 1 }` and `permissions` instead of `grants` in its manifest.

| 0.3.0 | 0.4.0 |
|---|---|
| `info.active()` | `hosttools.is_active` |
| `info.max_players()` | `hosttools.max_players` |
| `info.is_staff(p)`, `info.is_guest(p)`, `info.same_pc(p)`, `info.pc(p)`, `info.platform(p)` | `hosttools.is_staff(p)`, `hosttools.is_guest(p)`, `hosttools.same_pc(p)`, `hosttools.pc(p)`, `hosttools.platform(p)` |
| `emotes.thumbs_up()`, `emotes.thumbs_down()` | `hosttools.thumbs_up`, `hosttools.thumbs_down` |
| event `hosttools.emotes.played` | event `hosttools.emoted` |
| `kick.kick(p, options)` | `hosttools.kick(p, options)` |
| `kick.can(p, scope)` | `hosttools.can_kick(p, scope)` |
| `ban.ban(p, options)` | `hosttools.ban(p, options)` |
| `ban.can(p)` | `hosttools.can_ban(p)` |
| events `hosttools.info.kicked`, `hosttools.info.banned` | events `hosttools.kicked`, `hosttools.banned` |
| `info.version()` | gone: the manifest's `uses` names the version |
| `info.on_host_pc(p)` | gone: `p.is_on_host_pc` |
| `info.player_count()` | gone: `#players.all()` |
| `info.leaving(p)` | gone: `hosttools.can_kick(p)` answers it |
| `info.is_banned(p)`, `info.ban_count()`, `info.cheats_allowed()`, `emotes.keys()` | gone |

The reasons are now phrases that a script can show to a player: `not the host`, `not a custom game`, `player left`, `the host`, `a staff member`, `already leaving`, `no platform id`, `already banned`, `not available right now`, `too soon`, `the game didn't do it`.
