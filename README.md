# Host Tools

Bigger online games for Wobbly Life, and tools for the host to run them. Only the host needs the mod: everyone else joins with the plain game.

Needs [ModdingToolkit](https://github.com/Wobbly-CWAN/ModdingToolkit) 0.4.6 or later. Game 1.2, the Steam exe and the Crossplay exe.

## Custom games only

Everything here applies only in a **custom game**: an online game started from the toolkit's "Custom Multiplayer Game" window. The game's own **Host** button stays vanilla, with its cap of 4 and none of these rules, so there's always a plain fallback and it's clear which kind of game is running.

That window comes with ModdingToolkit 0.4.7. Until then, set `TreatEveryHostAsCustom = true` under `[Dev]` in `BepInEx/config/cwan.hosttools.cfg` to make every online game you host count as a custom one.

## In game

Press Tab (R3 on a pad) and pick **Server**. Only the host's first player can use it.

| Row | What it does |
|---|---|
| Player count | How many are in, the cap, and whether new players can join |
| Max players | 2 to 16, split-screen players included. Changes the running lobby. Lowering it below the player count closes joins and drops nobody |
| Friends only | The game's own option, applied to the running lobby |
| Close joins | Nobody new can join; everyone here stays. Opens again when the game ends |
| Players | One page per player: kick, ban, and for a split-screen guest on another PC, drop that guest alone |
| Bans | Newest first; pick one to unban |
| Announce | Send the announcement now, or repeat it every few minutes |
| World | Lock the time, lock the weather |
| Rules | Trips for staff only, the phone-box wait |
| Log | The newest 30 actions |

Kick and ban act on a **whole PC**: split-screen guests share their PC's connection and ID. Kicked players see the game's "kicked" message and can join again; banned players are refused when they try. A ban covers one platform ID on one exe: on the Steam exe it's the Steam ID, on the Crossplay exe every player (Steam players too) has an Epic ID, and on direct IP it's the IP address. So a ban made on one exe doesn't carry over to the other.

**Staff** for now means the players on the host's PC. A staff list comes in 1.1.

## Rules

- **Trips for staff only** (off by default): requests from other players to go to Space or the Arcade, or back, are declined. The game's own prompt can only say "had an error", so their PC also gets a banner with `Rules.TravelRefusedText`.
- **Phone box:** a phone box won't spawn a vehicle for another PC's player (only a modded client could ask for that), and each player waits `Rules.PhoneBoxCooldown` seconds (30 by default) between vehicles. The host's own players don't wait.
- **Time and weather locks:** hold the hour or the weather, also when everyone sleeps.

## Console

Open the console with F6. Commands work for the host's first player in a custom game. The console splits arguments on spaces and commas, so put text with spaces in quotes; it takes at most four quoted pieces.

| Command | What it does |
|---|---|
| `players` | Lists the players with a number, the platform ID, and host or guest marks |
| `kick <player> [reason] [--say <message>]` | Kicks that player's PC. With `--say` the message shows on their screen first and the kick follows 4 s later. `<player>` is the number from `players`, or a name |
| `ban <player> [reason] [--say <message>]` | Bans that PC's platform ID, then kicks it |
| `unban <id>` | Lifts a ban, by ID or by the number from `bans` |
| `bans` | Lists the bans |
| `announce <text>` | A banner on every PC now. No text: the configured announcement |
| `lock time [hour]`, `lock weather [name or number]` | Holds the time (0-24) or the weather. No value: what it is now. `lock` alone lists the weather names |
| `unlock time`, `unlock weather` | Lets it move again. Same as `lock time off`. If another mod already has `unlock` (Cheats Menu does), use `lock ... off` |

Example: `kick 3 "griefing cars" --say "Please stop crashing into people"`.

Every setting is also reachable with the toolkit's `config` command, for example `config cwan.hosttools Server.MaxPlayers 12` or `config cwan.hosttools Announce.Message "Server restarts at 9"`.

## Files

All under `BepInEx/config/`:
- `cwan.hosttools.cfg`: the settings (last used values, also changed from the menu and the console).
- `HostTools/bans.json`: the bans, for this PC's games in every world. The previous version is kept as `bans.json.bak`. A file that can't be read is copied aside and logged, never silently replaced.
- `HostTools/audit.log`: one line per action (UTC time, who, what, target, reason), tab-separated. At 1 MB it moves to `audit.1.log`.

## For other mods

`HostTools.Api` (`ApiVersion` 1): `Kick`, `Ban` (a player, or a platform and ID), `Unban`, `IsBanned`, `Audit`, `ReadAudit`, and the events `PlayerKicked` and `PlayerBanned`. Platforms are `"Steam"`, `"Epic"` and `"DirectIp"`. Main thread only; nothing throws. Depend on it with `[BepInDependency("cwan.hosttools")]` and check `ApiVersion`.

## Build

Needs the .NET SDK (8 or newer).

```
dotnet build HostTools/HostTools.csproj -c Release
```

The game's types come from the `WobblyLife.GameLibs` package (the Steam exe's). Anything private, and everything only the Crossplay exe has, is reached by reflection, so one DLL runs on both exes.

**Toolkit dev builds.** Until ModdingToolkit 0.4.6 is on nuget.org, build against a dev package from a local folder. Link the folder as `local-feed` in the repo root (gitignored), then pass its version and `NuGet.dev.Config`, which adds that folder for the toolkit package only:

```
ln -s <folder with WobblyCWAN.ModdingToolkit.0.4.6-dev.*.nupkg> local-feed
dotnet build HostTools/HostTools.csproj -c Release -p:ToolkitVersion=0.4.6-dev.20261218105402 -p:RestoreConfigFile=$PWD/NuGet.dev.Config
```

`-p:RestoreAdditionalProjectSources` alone doesn't work here: the package source mapping in `NuGet.Config` sends every package to nuget.org (NU1102).

To build against a local install instead of the package: `-p:WobblyLifeDir="<game folder>"`, and `-p:DeployToGame=true` to also copy the DLL into its `BepInEx/plugins/HostTools/`.

## Self-test

`HostToolsSelfTest/` is an in-game test that is never released. On one PC it hosts a real online game, friends-only, with `[Dev] TreatEveryHostAsCustom` on, and checks: the cap from the config reaches the lobby (the Steam lobby, or the EOS session on the Crossplay exe), the live change, close joins and its release after leaving, the ban store and the audit log, an announcement banner, the time and weather locks through a forced `SetMorning` and weather rolls, the Server entry in the Tab menu, and the console commands.

Hosting online needs Steam running on the test PC. It runs on the Windows laptop through the toolkit's laptop runner: copy `local.env.example` to `local.env`, fill it in, then

```
HostToolsSelfTest/run.sh eos      # Wobbly Life_EOS.exe (Crossplay)
HostToolsSelfTest/run.sh steam    # Wobbly Life.exe
```

It builds both projects, deploys the toolkit, the test kit, Host Tools and the test to the laptop's test copy, runs the game until the `RESULT` line, and puts the copy back. The test's own build needs `-p:WobblyLifeDir=<a game copy with Wobbly Life_EOS_Data>`; the toolkit and kit DLLs default to `local-feed/`.

## License

LGPL-3.0, see `LICENSE`.
