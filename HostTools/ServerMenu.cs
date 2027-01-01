using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using HostTools.Scripting;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// The "Server" entry in the Tab menu (D85, D86) and the pages of the Server window (<see cref="ServerWindow"/>): quick
    /// settings, players, bans, announcements, world locks, rules and the log, for the host's first player in a custom game.
    /// The toolkit can't hide an entry from some players, so others get a page that says who can use it. The rows only call
    /// the services, as the console does.
    /// </summary>
    internal static class ServerMenu
    {
        private static HostToolsPlugin _plugin;

        internal static void Init(HostToolsPlugin plugin)
        {
            _plugin = plugin;
            ModMenu.Add(plugin, "Server", Build);
        }

        internal static bool CanUse(ModPlayer p) => p != null && p.CanChangeHostRules && CustomSession.Active;

        private static string Actor(MenuPage page) => page.Player?.Name ?? "host";

        private static void Say(MenuPage page, string text)
        {
            if (page.Player != null) ModNotify.Show(_plugin, page.Player, ModNotifyPlace.Feed, text);
        }

        private static void Build(MenuPage page)
        {
            if (!CanUse(page.Player))
            {
                page.Info(page.Player != null && page.Player.CanChangeHostRules
                    ? "Server settings are for custom games. This one was started with the game's own Host button, so Host Tools changes nothing here. To start a custom game: main menu, Play World, Custom Game."
                    : "Only the host's first player can change the server, in a custom online game.");
                return;
            }
            if (page.Window == null)
                page.AddButton("Open the Server window", () => ServerWindow.Open(page.Player)).Help =
                    $"Everything below in one window with tabs. {Settings.WindowKey.Value} opens it too.";
            AddQuickSettings(page);
            page.AddSubMenu("Players", BuildPlayers).Value = Session.PlayerCount().ToString();
            page.AddSubMenu("Bans", BuildBans).Value = BanStore.All.Count.ToString();
            page.AddSubMenu("Announce", BuildAnnounce);
            page.AddSubMenu("World", BuildWorld);
            page.AddSubMenu("Rules", BuildRules);
            page.AddSubMenu("Log", p => p.AddTextView(LogText(30), 14));
        }

        /// <summary>The window's tabs: the Tab menu's pages, the quick settings first.</summary>
        internal static IList<ModWindowTab> WindowTabs() => new List<ModWindowTab>
        {
            new ModWindowTab("Settings", BuildSettings),
            new ModWindowTab("Players", BuildPlayers),
            new ModWindowTab("Bans", BuildBans),
            new ModWindowTab("Announce", BuildAnnounce),
            new ModWindowTab("World", BuildWorld),
            new ModWindowTab("Rules", BuildRules),
            new ModWindowTab("Log", p => p.AddTextView(LogText(60), 18)),
        };

        private static void BuildSettings(MenuPage page)
        {
            if (!CanUse(page.Player)) { page.Info("Not hosting a custom game."); return; }
            AddQuickSettings(page);
        }

        private static void AddQuickSettings(MenuPage page)
        {
            int count = Session.PlayerCount(), cap = Cap.CurrentCap();
            page.Info($"{count} of {cap} players. Joins: {(Joins.GameSaysJoinable() ? "open" : "closed")}.");
            if (ScriptLink.Problem != null) page.Info(ScriptLink.Problem);

            var max = page.AddStepper("Max players", () => Settings.MaxPlayers.Value, v => Settings.MaxPlayers.Value = (int)v,
                1f, Settings.MinPlayers, Settings.MaxPlayersLimit, "0");
            max.Help = "Changes the lobby now. Lowering it below the player count closes joins and drops nobody. Split-screen players count.";
            page.AddInput("Lobby name", () => Settings.LobbyName.Value, v =>
            {
                Settings.LobbyName.Value = (v ?? "").Trim();
                AuditLog.Write(Actor(page), "lobby name", "", Settings.LobbyName.Value.Length == 0 ? "(the host's name)" : Settings.LobbyName.Value);
            }, HostSetup.NameOptions()).Help = "The name in the game's server browser. Empty: the host's name.";
            var friends = page.AddToggle("Friends only", () => FriendsOnly(), v => SetFriendsOnly(v, Actor(page)));
            friends.Help = "The game's own option: only the host's friends find and join the lobby.";
            var close = page.AddToggle("Close joins", () => Joins.Closed, v => Joins.SetClosed(v, Actor(page)));
            close.Help = "Nobody new can join; everyone here stays. Opens again when this game ends.";
        }

        // ---- players ----

        private static void BuildPlayers(MenuPage page)
        {
            if (!CanUse(page.Player)) { page.Info("Not hosting a custom game."); return; }
            var all = Roster.Read();
            page.Info($"{all.Count} players, grouped by PC. Ban acts on a whole PC; kick can take just a split-screen guest.");
            int pcNo = 0;
            foreach (var g in Roster.Groups(all))
            {
                page.Info($"PC {++pcNo}: {Roster.Header(g)}");
                foreach (var e in g)
                {
                    uint netId = e.Player.NetworkId;
                    var row = page.AddSubMenu(e.Name, p => BuildPlayer(p, netId));
                    row.Value = e.IsGuest ? "Guest " + (e.LocalId + 1) : "";
                    if (e.OnHostMachine) row.Badge = "Host";
                    else if (e.IsGuest) row.Badge = "Guest";
                }
            }
        }

        private static void BuildPlayer(MenuPage page, uint netId)
        {
            var e = Roster.Read().FirstOrDefault(x => x.Player.NetworkId == netId);
            if (e == null) { page.Info("This player has left."); return; }
            page.Info($"{e.Name}\n{(e.Id.Known ? e.Id.Platform + " ID " + e.Id.Id : "No platform ID")}"
                      + (e.IsGuest ? $"\nSplit-screen guest {e.LocalId + 1} on their PC." : "")
                      + (BanStore.IsBanned(e.Id) ? "\nBanned (still here until kicked)." : ""));
            if (e.OnHostMachine)
            {
                page.AddNote("A player on your PC. Split-screen guests here leave with the game's own drop-out.");
                return;
            }
            string name = e.Name;
            var pc = Moderation.Leaving(e, Api.KickScope.Pc, out _);
            string pcNames = Moderation.Names(pc);
            var draft = Draft(netId);
            var reason = page.AddInput("Reason", () => draft.Reason, v => draft.Reason = v,
                new MenuInputOptions { Placeholder = "for the log", MaxLength = 120 });
            reason.Help = "Goes in the audit log and to other mods. The player doesn't see it.";
            var say = page.AddInput("Message to them", () => draft.Message, v => draft.Message = v,
                new MenuInputOptions { Placeholder = "none: they just see \"kicked\"", MaxLength = 120 });
            say.Help = "Shown on their screen for about 3 s, then they leave. Only their PC sees it.";
            if (e.IsGuest)
            {
                var only = page.AddButton($"Kick (only {name})", () => Report(page, Moderation.Kick(Find(netId), Api.KickScope.Player, draft.Reason, draft.Message, Actor(page)), "Kicked " + name + "."));
                only.Confirm = $"Kick {name}? Only {name} leaves; the rest of that PC ({Moderation.Names(pc.Where(x => x.Player.NetworkId != netId))}) stays.";
                only.Help = "Only this split-screen guest leaves; their PC can bring them back in.";
            }
            var kick = page.AddButton($"Kick whole PC ({pcNames})", () => Report(page, Moderation.Kick(Find(netId), Api.KickScope.Pc, draft.Reason, draft.Message, Actor(page)), "Kicked " + pcNames + "."));
            kick.Confirm = $"Kick the whole PC? {pcNames} leave.";
            kick.Help = "They see the game's \"kicked\" and can join again." + (e.IsGuest ? "" : " A PC's first player can't leave alone.");
            var ban = page.AddButton("Ban", () => Report(page, Moderation.Ban(Find(netId), draft.Reason, draft.Message, Actor(page)), "Banned " + name + "."));
            ban.Confirm = $"Ban {name}? The whole PC ({pcNames}) leaves and can't come back.";
            ban.Help = e.Id.Known ? $"Bans the {e.Id.Platform} ID of their PC, on this game's version (Steam or Crossplay) only." : "No platform ID: can't ban, only kick.";
            ban.Enabled = e.Id.Known;
        }

        /// <summary>The reason and message typed on a player's page, kept while the page is rebuilt; dropped when the session ends.</summary>
        internal sealed class KickDraft { internal string Reason = "", Message = ""; }

        private static readonly Dictionary<uint, KickDraft> Drafts = new Dictionary<uint, KickDraft>();

        private static KickDraft Draft(uint netId)
        {
            if (!Drafts.TryGetValue(netId, out var d)) Drafts[netId] = d = new KickDraft();
            return d;
        }

        internal static void ForgetDrafts() => Drafts.Clear();

        private static PlayerEntry Find(uint netId) => Roster.Read().FirstOrDefault(x => x.Player.NetworkId == netId);

        private static void Report(MenuPage page, Api.Result r, string done)
        {
            Say(page, r == Api.Result.Done ? done : Texts.Of(r));
            ModMenu.Refresh(page.Player);
        }

        // ---- bans ----

        private static void BuildBans(MenuPage page)
        {
            var all = BanStore.All;
            page.Info(all.Count == 0 ? "No bans." : $"{all.Count} bans, newest first. A ban covers one PC on one game version (Steam or Crossplay).");
            foreach (var b in all)
            {
                var rec = b;
                string who = string.IsNullOrEmpty(b.name) ? b.id : b.name;
                var row = page.AddButton(who, () => Report(page, Moderation.UnbanRecord(rec, Actor(page)), "Unbanned " + who + "."));
                row.Value = b.platform;
                row.Help = $"{b.when.Replace('T', ' ').TrimEnd('Z')} UTC by {b.by}{(string.IsNullOrEmpty(b.reason) ? "" : ": " + b.reason)}. Select to unban.";
                row.Confirm = $"Unban {who}?";
            }
        }

        // ---- announce ----

        private static void BuildAnnounce(MenuPage page)
        {
            page.AddInput("Message", () => Settings.AnnounceMessage.Value, v => Settings.AnnounceMessage.Value = v,
                new MenuInputOptions { MaxLength = 200, Placeholder = "the announcement" }).Help = "Shown as a banner on every PC, by Send now and by Repeat.";
            page.AddButton("Send now", () =>
            {
                if (!Announcements.SendNow(Settings.AnnounceMessage.Value, Actor(page))) Say(page, "Nothing sent: no announcement text, or not in a custom game.");
            }).Help = "A banner on every PC, about 3 s.";
            page.AddToggle("Repeat", () => Settings.AnnounceRepeat.Value, v =>
            {
                Settings.AnnounceRepeat.Value = v;
                AuditLog.Write(Actor(page), v ? "repeat announcement on" : "repeat announcement off", "", "");
                Announcements.Restart();
            });
            page.AddStepper("Every", () => Settings.AnnounceMinutes.Value, v => { Settings.AnnounceMinutes.Value = (int)v; Announcements.Restart(); },
                5f, 5f, 120f, "0", " min");
        }

        // ---- world ----

        private static void BuildWorld(MenuPage page)
        {
            if (!CanUse(page.Player)) { page.Info("Not hosting a custom game."); return; }
            page.Info("Locks hold on the island while this PC hosts a custom game, sleeping included. Other worlds keep their own time and weather.");
            var lt = page.AddToggle("Lock time", () => Settings.LockTime.Value, v => Say(page, v ? WorldLocks.LockTimeAt(null, Actor(page)) : WorldLocks.UnlockTime(Actor(page))));
            lt.Help = "On the island: holds the time it is now. Elsewhere: holds the locked hour below.";
            page.AddStepper("Locked hour", () => Settings.LockedHour.Value, v => Settings.LockedHour.Value = v, 1f, 0f, 23f, "0", ":00").Help =
                "The hour the time lock holds (6 sunrise, 12 noon, 18 sunset).";
            var lw = page.AddToggle("Lock weather", () => Settings.LockWeather.Value, v =>
                Say(page, v ? WorldLocks.LockWeatherAt(null, Actor(page), out _) : WorldLocks.UnlockWeather(Actor(page))));
            lw.Help = "On the island: holds the weather there is now. Elsewhere: holds the locked weather below.";
            var names = WorldLocks.WeatherNames();
            if (names.Count >= 2)
                page.AddChoice("Locked weather", names, () => System.Math.Max(0, names.FindIndex(n => n == Settings.LockedWeather.Value)),
                    i => { if (i >= 0 && i < names.Count) Settings.LockedWeather.Value = names[i]; });
        }

        // ---- rules ----

        private static void BuildRules(MenuPage page)
        {
            page.Info("Rules apply to everyone but the players on your PC.");
            var travel = page.AddToggle("Trips for staff only", () => Settings.TravelStaffOnly.Value, v =>
            {
                Settings.TravelStaffOnly.Value = v;
                AuditLog.Write(Actor(page), v ? "trips for staff only" : "trips for everyone", "", "");
            });
            travel.Help = "Others who ask for a trip see: " + Settings.TravelRefusedText.Value;
            page.AddStepper("Phone box wait", () => Settings.PhoneBoxCooldown.Value, v => Settings.PhoneBoxCooldown.Value = (int)v,
                10f, 0f, 600f, "0", " s").Help = "Seconds each player waits between vehicles from a phone box. 0: no wait. Cheats Menu's props don't wait.";
            var cheats = page.AddToggle("Cheats allowed", () => Settings.CheatsAllowed.Value, v =>
            {
                Settings.CheatsAllowed.Value = v;
                AuditLog.Write(Actor(page), v ? "cheats allowed" : "cheats not allowed", "", "");
            });
            cheats.Help = "Off: only you can turn cheats on or use cheat commands. On: cheats still have to be on in the world.";
        }

        internal static string LogText(int count)
        {
            var lines = AuditLog.Newest(count).Select(AuditLog.Short).ToList();
            return lines.Count == 0 ? "Nothing logged yet." : string.Join("\n", lines);
        }

        // ---- friends only ----

        internal static bool FriendsOnly()
        {
            var opts = SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetOptionsData() : null;
            return opts != null && opts.bOnlyFriends;
        }

        /// <summary>As the game's own multiplayer menu does it (<c>UIMultiplayerMenuCanvas.cs:250-251</c>): the option, then the live lobby.</summary>
        internal static void SetFriendsOnly(bool on, string actor)
        {
            var opts = SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetOptionsData() : null;
            if (opts == null) return;
            bool changed = opts.bOnlyFriends != on;
            opts.bOnlyFriends = on;
            if (Net.InSession && !Session.IsOnlineHost) return;   // a guest or an offline world: hosting applies it later
            string problem = Privacy.Sync();   // on the main menu too: the Crossplay session is created from the manager's value
            if (problem != null) HostToolsPlugin.L.LogWarning("Friends only: " + problem);
            if (!changed || !Session.IsOnlineHost) return;
            AuditLog.Write(actor, on ? "friends only" : "public lobby", "", "");
        }
    }

    internal static class Texts
    {
        internal static string Of(Api.Result r)
        {
            switch (r)
            {
                case Api.Result.Done: return "Done.";
                case Api.Result.NotHost: return "This PC isn't hosting an online game.";
                case Api.Result.NotCustomSession: return "This game was started with the game's own Host button, so Host Tools changes nothing here. To start a custom game: main menu, Play World, Custom Game.";
                case Api.Result.NoPlayer: return "That player isn't here (any more).";
                case Api.Result.OwnMachine: return "That's a player on your PC. Split-screen guests here leave with the game's own drop-out.";
                case Api.Result.NoPlatformId: return "No platform ID for that PC: it can be kicked, not banned.";
                case Api.Result.AlreadyBanned: return "Already banned.";
                case Api.Result.NotBanned: return "Not banned.";
                case Api.Result.NotAGuest: return "Only split-screen guests can leave alone; a PC's first player leaves with the whole PC.";
                case Api.Result.Unavailable: return "Not on Game Pass yet: kick the whole PC.";
                default: return "That didn't work (see the log).";
            }
        }
    }
}
