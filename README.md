# Host Tools

Bigger online games for Wobbly Life, and tools for the host to run them. Only the host needs the mod: everyone else joins with the plain game.

Needs [ModdingToolkit](https://github.com/Wobbly-CWAN/ModdingToolkit) 0.6.0 or later. Game 1.2: the Steam exe, the Crossplay exe and PC Game Pass.

<a href="screenshots/01-host-tools.jpg"><img src="screenshots/01-host-tools.jpg" width="100%" alt="Four players in a snowy street, with the Server window's Settings and Bans tabs, under the words Up to 16 players"></a>

*Up to 16 players, with the Server window to run the game.*

## Screenshots

<table>
<tr>
<td width="50%"><a href="screenshots/02-custom-game.jpg"><img src="screenshots/02-custom-game.jpg" alt="The Custom Multiplayer Game window with Host Tools' max players, lobby name and friends only"></a><br>Set up a custom game.</td>
<td width="50%"><a href="screenshots/03-bans.jpg"><img src="screenshots/03-bans.jpg" alt="The Bans tab of the Server window, listing three banned players"></a><br>The ban list. Pick a name to unban.</td>
</tr>
<tr>
<td width="50%"><a href="screenshots/04-world-locks.jpg"><img src="screenshots/04-world-locks.jpg" alt="The World tab of the Server window, with the time locked at 21:00 and the weather at Clear"></a><br>Lock the time and the weather.</td>
<td width="50%"><a href="screenshots/05-announcement.jpg"><img src="screenshots/05-announcement.jpg" alt="Four-way split-screen at night, with an announcement banner about hide and seek"></a><br>An announcement shows as a banner.</td>
</tr>
</table>

## Custom games only

Everything here applies only in a **custom game**: an online game started from the toolkit's "Custom Multiplayer Game" window. The game's own **Host** button stays vanilla, with its cap of 4 and none of these rules, so there's always a plain fallback and it's clear which kind of game is running.

## Starting a custom game

On the main menu, open **Play World** and press **Custom Game** (under Host Online's options). Host Tools' section has:
- **Max players:** 2 to 16, split-screen players included. Players without mods can join: tested with PCs on Crossplay and Game Pass. Consoles are not tested with a Crossplay host.
- **Lobby name:** the name in the game's server browser (empty: your name, as the game does).
- **Friends only:** the game's own option. On Crossplay and PC Game Pass, Friends only hides the lobby from the server list. Someone who has the invite code can still join.

Some mods do need everyone: walls past 2000 m need every player to have Playable Area Expansion (one player without it sets the edge back to 2000 m for all).

Press **Start**, pick a save slot and a character as with Host, and the game is hosted with these settings.

## In game

Press **F8** for the Server window (`Keys.ServerWindow` in the config), or press Tab (R3 on a pad), pick **Server**, then **Open the Server window**. The Tab menu's Server page has the same pages as the window's tabs. Only the host's first player can use them.

| Row | What it does |
|---|---|
| Player count | How many are in, the cap, and whether new players can join |
| Max players | 2 to 16, split-screen players included. Changes the running lobby, for new PCs and split-screen guests alike. Lowering it below the player count closes joins and drops nobody |
| Lobby name | The name in the server browser; changes the running lobby |
| Friends only | The game's own option, applied to the running lobby |
| Close joins | Nobody new can join, split-screen guests on PCs already here included; everyone here stays. Opens again when the game ends |
| Players | Grouped by PC (platform and ID, the host's PC marked, player count). One page per player: a reason (for the log), a message to them (a banner on their screen before they leave), kick, ban. A split-screen guest gets "Kick (only name)" and "Kick whole PC (names)"; a PC's first player gets "Kick whole PC (names)" |
| Bans | Newest first; pick one to unban |
| Announce | The message, send it now, or repeat it every few minutes |
| World | Lock the time, lock the weather |
| Rules | Trips for staff only, the phone-box wait |
| Log | The newest 30 actions |

Kick is the host's choice of scope. For a split-screen guest on another PC, **kick (only that guest)** takes only them (the rest of the PC stays and the guest can join again); **kick whole PC** takes everyone on it, which is the option for bad behaviour, since a guest shares the PC's connection and IP. A PC's first player can't leave alone, so for them both scopes take the whole PC. Ban always acts on the whole PC (guests share its ID). Kicked players see the game's "kicked" message and can join again; banned players are refused when they try. A ban covers one platform ID on one exe: on the Steam exe it's the Steam ID, on the Crossplay exe every player (Steam players too) has an Epic ID, and on direct IP it's the IP address. So a ban made on one exe doesn't carry over to the other.

**Staff** for now means the players on the host's PC. A staff list comes in 1.1.

## Rules

- **Trips for staff only** (off by default): requests from other players to go to Space or the Arcade, or back, are declined. The game's own prompt says "Only the server can access this", and their PC also gets a banner with `Rules.TravelRefusedText`.
- **Phone box:** a phone box won't spawn a vehicle for another PC's player (only a modded client could ask for that), and each player waits `Rules.PhoneBoxCooldown` seconds (30 by default) between vehicles. The host's own players don't wait. It covers phone boxes only: a player with Cheats Menu can spawn props without waiting, where the host allows spawning.
- **Time and weather locks:** hold the hour or the weather on the island, also when everyone sleeps. Space, the arcade and other worlds keep their own.
- **Cheats allowed** (on by default): off, and only the host's first player can turn cheats on or use cheat commands.

## Script calls

With [WobblyScript](https://github.com/Wobbly-CWAN/WobblyScript) 1.2.0 or newer installed too, its Lua script packs can use Host Tools: read who is here, see which emote a player used, and, if you allow it, kick and ban. Scripts need that version; nothing else in Host Tools needs WobblyScript. Without it there are no script calls and everything else works as before. With an older WobblyScript the Server window says, while you host a custom game, that script calls need 1.2.0. Every call is listed in [docs/script-calls.md](docs/script-calls.md), with what changed for packs written for Host Tools 0.3.0.

**Your permission.** A pack that wants to kick or ban is asked about when you host, separately for each:
- "Allow <pack>: Kick joined players (they can come back)"
- "Allow <pack>: Ban joined players (until you unban them)"

Without your yes the pack runs, and its kicks or bans answer "not allowed". The answer is remembered on your PC, an updated pack included, and you can take it back.

**What a script can and can't do.**
- It can never kick or ban anyone on your PC, or staff. It can't reach your files or run anything on your PC.
- Through Host Tools it can't unban, ban someone who isn't there, read platform IDs, or change the cap, cheats, money or your settings. WobblyScript's own calls have their own permissions.
- A joined player's command doesn't make a pack kick or ban unless that player has the right themselves. A pack written to get around this can, so the permission you give the pack is the real limit.
- Each pack is limited to 1 kick in 10 seconds and 6 in 10 minutes, and 1 ban in 30 seconds and 3 in 10 minutes. That slows a faulty pack but doesn't stop it: a game of a few joined PCs can still be emptied in under a minute. The banner tells you, and unticking the permission stops it.
- Each time, you see a banner, "<pack name> kicked <name>: <reason>", and the audit log has a line with `script <pack id>` as who (with `for <player name>` when a player's command started it). A refusal for going too fast writes a `refused` line, one a minute at most.

A kick with a message disconnects about 4 seconds after the message shows. On a host PC that is stalling badly it takes longer; kick without a message to remove someone at once.

A script that keeps a player handle after they left gets a script error when it uses it. `Ban` from the Server window or console on an ID that is already banned disconnects them again without an audit line; a script's ban answers `already banned` and does nothing.

### What was tested

**Host Tools 0.4.1:** the self-test passed on the Steam exe, with a trial build of ModdingToolkit 0.9.0, and on PC Game Pass, with ModdingToolkit 0.7.2. On Steam it also went to an empty world and back with both locks on: that world kept its own time and weather, and the island's were held again afterwards. That part did not run on Game Pass, because 0.7.2 has no empty world. Space, the arcade and a second PC were not part of these runs.

**Host Tools 0.4.0 with WobblyScript 1.2.0, on Steam:** every script call was there and answered, for the host's own players. Kicks and bans aimed at them were refused, and without the host's permission a pack got `not allowed`. Between two PCs, the second one without ModdingToolkit or any of our mods, the Vote Kick pack ran: a joined player was voted out and could join again, and a vote removed only that PC's split-screen guest. On PC Game Pass, Vote Kick was listed, could be allowed, and refused a vote against the host's own player.

**Host Tools 0.3.0 with WobblyScript 1.0:** the rest of this part comes from these earlier runs.

On the Steam exe and PC Game Pass the script calls loaded and the reads worked. With a second PC that had no ModdingToolkit, Host Tools or WobblyScript, over a direct IP connection: a script dropped its split-screen guest alone, kicked the PC with and without a message, banned it, and unban let it back in. The host's banner, the audit lines, the events, the kick rate, and emotes from the other PC (thumbs up and down, sent by the test plugin through the game's own emote call) all worked. A script's kick or ban of the host's own players was refused. Without WobblyScript, Host Tools loads as before (checked on the Steam and Crossplay exes).

Not tried in a game yet:
- A joined player's command being refused for lack of the right to kick or ban.
- A PC with no mod loader at all (the second PC had BepInEx and one test plugin).
- Crossplay and Steam lobby joins: banning or reading the platform of a Steam or Epic ID, emotes from another PC over those connections, and the PC number after a rejoin where the connection has no stable ID.
- A PC Game Pass host with a player on another PC: script kick, ban and emotes, and the refusal to drop one guest.
- A script ban with a message.
- The names in the host's banner when a PC is kicked while its guest is still in.
- The ban rate's refusal, and the most kicks or bans in 10 minutes.
- `hosttools.kicked` for a kick another mod made.
- More than one joined PC, and two packs acting at once.
- The 4 seconds between message and disconnect for a script's kick on a host running at normal speed (the test host's was slow and took 13 to 18 seconds).

## Console

Open the console with F6. Host Tools' commands run on the host, in a custom game. Quoted text stays whole, commas included. A word `p1` to `p4` or `confirm` at the very end of a line picks a local player or confirms, so quote a message that ends in one of those.

**Who can use them:** staff, which for now means the players on the host's PC. Staff can't aim a command at the host's players or at other staff; the host's first player can aim at anyone. Players on other PCs are told 'Only staff can do that on this server.'

| Command | What it does |
|---|---|
| `players` | Lists the players grouped by PC: a header per PC with its platform and ID, `[host's PC]` and the player count, then the numbered players with guests marked |
| `kick <player> [reason] [--say <message>]` | Kicks that player: a split-screen guest leaves alone, and a PC's first player takes their whole PC. |
| `kickpc <player> [reason] [--say <message>]` | Kicks the player's whole PC, everyone playing on it. The reply lists who leaves. With `--say` the message shows on their PC first and the kick follows 4 s later. `<player>` is the number from `players`, or a name |
| `ban <player> [reason] [--say <message>]` | Bans that PC's platform ID, then kicks it |
| `unban <id>` | Lifts a ban, by ID or by the number from `bans` |
| `bans` | Lists the bans |
| `announce <text>` | A banner on every PC now. No text: the configured announcement |
| `lock time [hour\|off]`, `lock weather [name or number\|off]` | Holds the time (0-24) or the weather on the island; `off` lets it move again. No value: what it is now (away from the island: what was locked last). `lock` alone lists the weather names |
| `money <player> N\|+N\|-N` | Sets, gives or takes money for a player on another PC (cheats on). Taking applies at once. A gift waits for that player to accept on their screen (accepting switches achievements off in their save); without ModdingToolkit they can't get gifts |

Examples: `kick 3 "griefing, cars" --say "Please stop, thanks"` and `kickpc 3 griefing`.

Every setting is also reachable with the toolkit's `config` command, for example `config cwan.hosttools Server.MaxPlayers 12` or `config cwan.hosttools Announce.Message "Server restarts at 9"`.

## Files

All under `BepInEx/config/`:
- `cwan.hosttools.cfg`: the settings (last used values, also changed from the menu and the console).
- `HostTools/bans.json`: the bans, for this PC's games in every world. The previous version is kept as `bans.json.bak`. A file that can't be read is copied aside and logged, never silently replaced.
- `HostTools/audit.log`: one line per action (UTC time, who, what, target, reason), tab-separated, and one per console command in a custom game: what `cmd <command>`, reason `<how it ended> | <the line>`; who says `(console)`, `(console, from <PC>)` or `(reported by <PC>)` for a line the player's own PC ran and only reported. At 1 MB it moves to `audit.1.log`.

## PC Game Pass

A Game Pass host installs Host Tools with CWAN. To unzip by hand, use the `HostTools-IL2CPP` zip from the releases page, with BepInEx 6 (IL2CPP) and ModdingToolkit's `ModdingToolkit-IL2CPP` zip. A Game Pass player who only joins needs nothing, as on any exe.

| Feature | On a Game Pass host |
|---|---|
| Custom Game window, cap up to 16, live cap while hosting | Works |
| Lobby name in the browser, friends only | Works |
| Close joins, and refusing split-screen guests on other PCs | Works |
| Players list with each PC's Epic ID | Works |
| Kick a whole PC with a message, and rejoin | Works |
| Kick only one split-screen guest | Not available yet: kick the whole PC |
| Ban, ban by ID, unban, audit log | Works |
| Staff-only trips | Works |
| Phone-box wait | Works |
| Time lock | Works; a game change that skips the lock's hook could get through |
| Weather lock | Works with a delay, see below |
| Announcements and console commands | Works |
| The host's own split-screen guests | Not possible: Game Pass needs an Xbox user per player |

The weather lock on Game Pass can't stop a weather change as it happens. It puts the locked weather back afterwards, so other weather can show for up to about half a second.

## Known problems

The game can crash if the host loses its connection to Epic while hosting online (Crossplay and PC Game Pass). It's a bug in the game and happens without mods too. Changing the join setting, player limit or lobby name while the connection is down makes it more likely.

## For other mods

Lua script packs use the [script calls](docs/script-calls.md). C# mods use `HostTools.Api` (`ApiVersion` 1): `Kick` (whole PC, or with a `KickScope`), `Ban` (a player, or a platform and ID), `Unban`, `IsBanned`, `Audit`, `ReadAudit`, and the events `PlayerKicked` (also for a kick another mod makes through `ModPlayer.Disconnect`) and `PlayerBanned`. Platforms are `"Steam"`, `"Epic"` and `"DirectIp"`. Main thread only; nothing throws. Depend on it with `[BepInDependency("cwan.hosttools")]` and check `ApiVersion`.

## Building

`dotnet build HostTools/HostTools.csproj -c Release` builds both editions with WobblyCWAN.Sdk: `net472` for Steam and `net6.0` for PC Game Pass. Game types come from the `WobblyLife.GameLibs` and `WobblyLife.Interop` packages; `-p:WobblyLifeDir="<game folder>"` builds the Steam edition against a local install. Edition-specific code lives in `HostTools/Mono/` and `HostTools/Il2Cpp/`.

The toolkit version is `ToolkitVersion` in the csproj (now `0.6.0`, from nuget.org). A dev toolkit: `-p:ToolkitPackageVersion=<version> -p:RestoreConfigFile=<repo>/NuGet.dev.Config`, with the feed linked first (`ln -s <folder with WobblyCWAN.ModdingToolkit.<version>.nupkg> local-feed`).

## Script call tests

`HostToolsRulesTest/` runs without the game (`dotnet run -c Release` in that folder, also in CI): the rules behind the script calls, and `docs/script-calls.md` against the registered names (`HostTools/Scripting/ScriptSurface.cs`). `HostToolsScriptTest/` runs them in the game with WobblyScript and test packs.

## Self-test

`HostToolsSelfTest/` is an in-game test that is never released. On one PC it hosts a real online game from the Custom Game window (Host Tools' section sets the cap and friends only, then the game's own slot and character pickers), and checks: the Server window (its tabs, the announcement field), the cap from the config reaches the lobby (the Steam lobby, or the EOS session on the Crossplay exe), the live change, close joins, the game's split-screen number follows and its release after leaving, the ban store and the audit log, an announcement banner, the time and weather locks through a forced `SetMorning` and weather rolls, the Server entry in the Tab menu, the console commands, the policy's rules (a table), the command audit lines, money amounts. With a toolkit that has the empty world, it also takes a trip there and back with the locks. The locks in the arcade and Space are covered by the offline rules test only.

Hosting online needs Steam running on the test PC. It runs on the Windows laptop through the toolkit's laptop runner: copy `local.env.example` to `local.env`, fill it in, then

```
HostToolsSelfTest/run.sh eos      # Wobbly Life_EOS.exe (Crossplay)
HostToolsSelfTest/run.sh steam    # Wobbly Life.exe
```

It builds both projects, deploys the toolkit, the test kit, Host Tools and the test to the laptop's test copy, runs the game until the `RESULT` line, and puts the copy back. Both tests build for both editions, like the mod, with `-p:KitDir=<ModdingToolkit/src/ModdingToolkit.Testing/bin/Release>`; their Steam edition also needs `-p:WobblyLifeDir=<a folder holding only Wobbly Life_EOS_Data, a link is enough>`. The toolkit and kit DLLs the run deploys default to `local-feed/` (the 0.6.0 release DLL and the test kit built from tag v0.6.0, as `ModdingToolkit-dbb8b3f-game.dll` and `ModdingToolkit.Testing-dbb8b3f.dll`; `TK=` and `KIT=` override them). `TOOLKIT_DEV=<version>` builds Host Tools against another toolkit version.

**Desktop.** The same test runs on a Linux PC under Proton with the toolkit's `tools/selftest/run.sh`, from the ModdingToolkit repo, with Steam logged on. Build Host Tools and the test first (`HostToolsSelfTest.csproj` with `-f net472` and `-p:KitDll` set to the kit DLL deployed here). Run it once for `"Wobbly Life_EOS.exe"` and once for `"Wobbly Life.exe"`:

```
flock -o /tmp/wobbly-life-selftest.lock env LOCK=/tmp/wobbly-life-selftest.hosttools-inner.lock \
  TK=<toolkit release dll> KIT=<test kit dll> PLUGINS="HostTools=<repo>/HostTools/bin/Release/net472/HostTools.dll" \
  tools/selftest/run.sh cwan.hosttools.selftest <repo>/HostToolsSelfTest/bin/Release/net472/HostToolsSelfTest.dll "Wobbly Life_EOS.exe"
```

The outer `flock` queues behind other game runs on the same PC; the runner gets its own inner lock.

### Two-PC test

`HostToolsNetTest/` is the same idea between two PCs, on the testing kit's network mode over direct IP (Steam exe) or EOS (the Crossplay exe and Game Pass): the host runs Host Tools and the test, the client runs the test only, so it stays a vanilla client as far as Host Tools goes. The host drives Host Tools through its console and Server menu; the client does what a player does and reads its own screen. In order:

1. Cap 8; the client joins with 3 split-screen guests (5 players). Close joins (Server menu; the console has no command for it), and the console's `config ... Server.MaxPlayers 5` closing the full lobby; both open again.
2. `players`: all 5 grouped in 2 PCs, guests marked, one DirectIp ID (the client's address) for the client's 4 players.
3. `kick <guest> reason --say message` takes one remote guest only: the client shows the message, the guest leaves about 4 s later, the rest stay, and the guest can join again. Then `kick <client's player 1> reason --pc --say message`: the client shows the message, leaves about 4 s later, sees "kicked", and rejoins; the host doesn't show the message; the reason is in the audit log.
4. Phone box: the client enters the nearest one and asks for a vehicle twice (the box's own request). The first spawns; the second, within `Rules.PhoneBoxCooldown`, gets the wait banner, lets the player out and spawns nothing.
5. `Rules.TravelStaffOnly`: the client's trip to Space gets the game's decline within 5 s and Host Tools' banner, and it stays on the island.
6. `ban ... --say message`: message, disconnect, the rejoin refused at authentication, `unban`, and the client joins again; bans.json holds the ban in between.

Cases 9 to 12 are a big lobby of 7 players (the host's 3, the client's 4):

9. The cap filled by split-screen and reopened; `players` and the Server window's Players tab list every guest.
10. A 4-player job (the Burger job) started with 7 in: 4 get it, a kick of a guest on it leaves 3 on the job.
11. Phone box: a client split-screen guest has its own wait, the host's own guest has none, and a request for another PC's player is refused.
12. The Server window kicks one guest, who rejoins at once, as does a guest after its own drop-out; split-screen guests are refused while joins are closed or the cap is lowered, and let in after a raise; `kick` on a PC's first player takes the whole PC; the audit log has no stray lines.

They run between 5 and 6 (6 stays the last of the Steam cases).

13. Edition extras, run last: Host Tools' log has no refused or switched-off line, the session as the browser sees it (EOS), the live cap, the time and weather locks, close joins.

On a Game Pass host, 3 expects `Unavailable` for the one-guest kick, and 7 to 12 are skipped.

Cases 7 and 8 test Host Tools against Cheats Menu (its locks and travel rule, and a Cheats Menu spawn during the phone-box wait). They run only with Cheats Menu on both PCs (`Only = 7,8`; without it they log SKIP).

It backs up and restores bans.json and audit.log and puts back every setting it changes. Build, then run from the ModdingToolkit repo with its `tools/selftest/twopc.sh` (the host copy needs Steam running; the laptop is the client):

```
dotnet build HostToolsNetTest/HostToolsNetTest.csproj -c Release -p:KitDir=<kit bin/Release> -p:WobblyLifeDir=<a folder with only Wobbly Life_EOS_Data>
T=<repo>/HostToolsNetTest/bin/Release/net472/HostToolsNetTest.dll
HOST_DLL=$T CLIENT_DLL=$T HOST_GUID=cwan.hosttools.nettest CLIENT_GUID=cwan.hosttools.nettest \
HOST_TK=<toolkit dll> CLIENT_TK=<toolkit dll> HOST_KIT=<kit dll> CLIENT_KIT=<kit dll> \
HOST_PLUGINS="HostTools=<repo>/HostTools/bin/Release/net472/HostTools.dll" \
HOST_GUEST_CFG='cwan.hosttools|[Dev]\nTreatEveryHostAsCustom = true' TIMEOUT=4200 \
  tools/selftest/twopc.sh hosttools-net
```

`HOST_CFG='[NetTest]\nOnly = 1,2\n'` runs some cases; later cases expect the earlier ones' state.

### Cross-platform test

`HostToolsEosTest/` is the host side of a test with a client on another platform (the Game Pass build), over the Crossplay exe's EOS transport. It hosts friends-only as a custom game, writes the session's invite code to `<game folder>/hosttools-invite.txt`, and waits up to 20 minutes for a remote player. The client is driven by its own plugin outside this repo: it joins with the code and rejoins by itself after each disconnect until `<game folder>/hosttools-done.txt` reaches it. The checks: the roster (an Epic ID that isn't the host's), a banner to the client's PC only, `kick --pc` with a message and the rejoin, `ban` with a message, the next join refused at authentication, `unban` and the rejoin. It also checks the audit log for one line per kick and ban, none credited to another mod, and no extra command lines. Any second remote connection is disconnected at once, and joins stay closed while no rejoin is expected. It backs up and restores the same files and settings as the other tests.

```
dotnet build HostToolsEosTest/HostToolsEosTest.csproj -c Release -p:WobblyLifeDir=<a game 1.2 copy with Wobbly Life_EOS_Data>
```

Run it with the toolkit's `tools/selftest/run.sh cwan.hosttools.eostest <dll> "Wobbly Life_EOS.exe"` (Host Tools in `PLUGINS`, a long `TIMEOUT`), with something that carries the two files to the client's PC.

## License

LGPL-3.0, see `LICENSE`.
