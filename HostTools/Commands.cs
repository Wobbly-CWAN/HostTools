using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>The capability of each command, answered by Host Tools' policy.</summary>
    internal static class Caps
    {
        internal const string Players = "hosttools.players";
        internal const string Kick = "hosttools.kick";
        internal const string KickPc = "hosttools.kickpc";
        internal const string Ban = "hosttools.ban";
        internal const string Announce = "hosttools.announce";
        internal const string Lock = "hosttools.lock";
        internal const string Money = "hosttools.money";
    }

    /// <summary>
    /// Console commands (F6), through the same services as the Server menu (D42, D86). Settings come with the toolkit's
    /// <c>config cwan.hosttools</c> (D45). The toolkit's parser keeps quoted text whole, commas included, with no argument limit.
    /// Commands run on the host. Each command has a <c>hosttools.*</c> capability that Host Tools' policy answers.
    /// </summary>
    internal static class Commands
    {
        private static HostToolsPlugin _plugin;

        internal static void Init(HostToolsPlugin plugin)
        {
            _plugin = plugin;
            AddCmd("players", Caps.Players, "players: everyone here, grouped by PC, with each PC's platform ID; guests and players being kicked are marked", Players);
            AddCmd("kick", Caps.Kick, "kick <player> [\"reason\"] [--say \"message\"]: a split-screen guest leaves alone, a PC's first player takes the whole PC", c => KickOrBan(c, false, false));
            AddCmd("kickpc", Caps.KickPc, "kickpc <player> [\"reason\"] [--say \"message\"]: kicks everyone on that player's PC; --say shows them the message first", c => KickOrBan(c, false, true));
            AddCmd("ban", Caps.Ban, "ban <player> [\"reason\"] [--say \"message\"]: bans that PC's platform ID and kicks it; quote texts with spaces", c => KickOrBan(c, true, true));
            Add("unban", "unban <id or number from bans>: lifts a ban", Unban);
            Add("bans", "bans: lists the bans, newest first", BansList);
            AddCmd("announce", Caps.Announce, "announce [\"text\"]: a banner on every PC now (no text: the configured announcement)", Announce);
            AddCmd("lock", Caps.Lock, "lock time [0-24|off] | lock weather [name|number|off]: holds the time or the weather (no value: what it is now)", Lock);
        }

        private static void Add(string name, string help, Action<ConsoleCall> run)
        {
            if (!ModConsole.Add(_plugin, name, help, CommandAudit.Wrap(run))) HostToolsPlugin.L.LogWarning($"Console: the command \"{name}\" couldn't be added (another mod has it).");
        }

        private static void AddCmd(string name, string cap, string help, Action<ConsoleCall> run)
        {
            var cmd = new ModCommand(name, help, CommandAudit.Wrap(run)) { Audience = ModAudience.HostOnly, Runs = ModCommandRuns.OnHost, Capability = cap };
            if (!ModConsole.Add(_plugin, cmd)) HostToolsPlugin.L.LogWarning($"Console: the command \"{name}\" couldn't be added (another mod has it).");
        }

        internal static bool Host(ConsoleCall c)
        {
            if (!Session.IsOnlineHost) { c.Refuse("Only the host of an online game can do that."); return false; }
            if (!CustomSession.Active) { c.Refuse(Texts.Of(Api.Result.NotCustomSession)); return false; }
            return true;
        }

        // Rules (not the host, not a custom game, the host's own PC) refuse; anything else is an error.
        private static void Fail(ConsoleCall c, Api.Result r)
        {
            if (r == Api.Result.NotHost || r == Api.Result.NotCustomSession || r == Api.Result.OwnMachine) c.Refuse(Texts.Of(r));
            else c.Error(Texts.Of(r));
        }

        private static string Actor(ConsoleCall c) => CommandAudit.ActorOf(c.Player, c.From != null);

        private static void Players(ConsoleCall c)
        {
            if (!Host(c)) return;
            var all = Roster.Read();
            var sb = new StringBuilder($"{all.Count} of {Cap.CurrentCap()} players, joins {(Joins.GameSaysJoinable() ? "open" : "closed")}:");
            int n = 0, pcNo = 0;
            foreach (var g in Roster.Groups(all))
            {
                sb.Append($"\n  PC {++pcNo}: {Roster.Header(g)}");
                foreach (var e in g)
                {
                    sb.Append($"\n    {++n}. {e.Name}");
                    if (e.IsGuest) sb.Append($"  [guest {e.LocalId + 1}]");
                    if (BanStore.IsBanned(e.Id)) sb.Append("  [banned]");
                    if (Moderation.IsLeaving(e)) sb.Append("  [being kicked]");
                }
            }
            c.Reply(sb.ToString());
        }

        /// <summary>Splits "player reason words --say message words [--pc]" into its parts.</summary>
        internal static void SplitKickArgs(IReadOnlyList<string> args, out string player, out string reason, out string message, out bool wholePc)
        {
            wholePc = false;
            player = args.Count > 0 ? args[0] : null;
            var r = new List<string>();
            var m = new List<string>();
            bool say = false;
            for (int i = 1; i < args.Count; i++)
            {
                if (args[i] == "--pc" || args[i] == "-pc") { wholePc = true; continue; }
                if (!say && (args[i] == "--say" || args[i] == "-say")) { say = true; continue; }
                (say ? m : r).Add(args[i]);
            }
            reason = string.Join(" ", r);
            message = say ? string.Join(" ", m) : null;
        }

        private static void KickOrBan(ConsoleCall c, bool ban, bool pcCommand)
        {
            if (!Host(c)) return;
            SplitKickArgs(c.Words, out var who, out var reason, out var message, out var wholePc);
            wholePc |= pcCommand;
            var e = Roster.Find(who, out var why);
            if (e == null) { c.Error(why); return; }
            var scope = ban || wholePc ? Api.KickScope.Pc : Api.KickScope.Player;
            var leaving = Moderation.Leaving(e, scope, out var effective);
            // Everyone who would leave is a target, so the policy checks each one and the audit reports them.
            if (!c.Require(ban ? Caps.Ban : pcCommand ? Caps.KickPc : Caps.Kick, leaving.Select(x => x.Player).ToList())) return;
            string when = string.IsNullOrWhiteSpace(message) ? "now" : $"in {Moderation.MessageSeconds:0} s, after the message";
            if (ban)
            {
                var rb = Moderation.Ban(e, reason, message, Actor(c));
                if (rb != Api.Result.Done) { Fail(c, rb); return; }
                c.Reply($"Banned {e.Name} ({e.Id}); their PC leaves {when}: {Moderation.Names(leaving)}.");
                return;
            }
            var r = Moderation.Kick(e, scope, reason, message, Actor(c));
            if (r != Api.Result.Done) { Fail(c, r); return; }
            string note = scope == Api.KickScope.Player && effective == Api.KickScope.Pc
                ? $" {e.Name} is their PC's first player and can't leave alone, so the whole PC goes." : "";
            c.Reply(effective == Api.KickScope.Player
                ? $"Kicked {e.Name} ({e.Id}) only; the rest of their PC stays. Leaves {when}: {Moderation.Names(leaving)}."
                : $"Kicked the whole PC {e.Id}; leaves {when}: {Moderation.Names(leaving)}.{note}");
        }

        private static void BansList(ConsoleCall c)
        {
            var all = BanStore.All;
            if (all.Count == 0) { c.Reply("No bans."); return; }
            var sb = new StringBuilder($"{all.Count} bans, newest first:");
            for (int i = 0; i < all.Count; i++)
            {
                var b = all[i];
                sb.Append($"\n  {i + 1}. {(string.IsNullOrEmpty(b.name) ? "?" : b.name)}  {b.platform}:{b.id}  {b.when} by {b.by}");
                if (!string.IsNullOrEmpty(b.reason)) sb.Append("  (" + b.reason + ")");
            }
            c.Reply(sb.ToString());
        }

        private static void Unban(ConsoleCall c)
        {
            if (Net.IsOnlineClient) { c.Error("Bans are the host's: this PC is a client."); return; }
            string q = c.Args.Count > 0 ? string.Join(" ", c.Args).Trim() : "";
            if (q.Length == 0) { c.Error("unban <id or number from bans>"); return; }
            var all = BanStore.All;
            BanRecord b = null;
            if (int.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= all.Count && q.Length <= 3) b = all[n - 1];
            if (b == null)
            {
                string bare = q.Contains(":") ? q.Substring(q.IndexOf(':') + 1) : q;
                var hits = all.Where(x => string.Equals(x.id, bare, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Key, q, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count > 1) { c.Error($"'{q}' is banned on more than one platform; use platform:id, e.g. {hits[0].Key}."); return; }
                b = hits.FirstOrDefault();
            }
            if (b == null) { c.Error($"No ban for '{q}'. \"bans\" lists them."); return; }
            PlatformIds.TryParsePlatform(b.platform, out var p);
            var r = Moderation.Unban(new PlatformId { Platform = p, Id = b.id }, Actor(c));
            if (r == Api.Result.Done) c.Reply($"Unbanned {b.name} ({b.Key})."); else c.Error(Texts.Of(r));
        }

        private static void Announce(ConsoleCall c)
        {
            if (!Host(c)) return;
            string text = c.Words.Count > 0 ? string.Join(" ", c.Words) : Settings.AnnounceMessage.Value;
            if (Announcements.SendNow(text, Actor(c))) c.Reply("Announced: " + text.Trim());
            else c.Error("Nothing sent (no text, or no banner here yet).");
        }

        private static void Lock(ConsoleCall c)
        {
            if (!Host(c)) return;
            string what = c.Words.Count > 0 ? c.Words[0].ToLowerInvariant() : "";
            string value = c.Words.Count > 1 ? string.Join(" ", c.Words.Skip(1)).Trim() : null;
            if (value != null && value.Equals("off", StringComparison.OrdinalIgnoreCase)) { LockOff(c, what); return; }
            if (what == "time")
            {
                float? hour = null;
                if (value != null)
                {
                    if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float h) || h < 0f || h > 24f) { c.Error("lock time <hour 0-24>, for example lock time 12."); return; }
                    hour = h;
                }
                c.Reply(WorldLocks.LockTimeAt(hour, Actor(c)));
            }
            else if (what == "weather")
            {
                string reply = WorldLocks.LockWeatherAt(value, Actor(c), out bool ok);
                if (ok) c.Reply(reply); else c.Error(reply);
            }
            else
            {
                c.Error("lock time [hour] | lock weather [name or number]");
                var names = WorldLocks.WeatherNames();
                if (names.Count > 0) c.Reply("Weather here: " + WorldLocks.List(names));
                c.Reply($"Time lock {(Settings.LockTime.Value ? "on at " + WorldLocks.TimeText() : "off")}; weather lock {(Settings.LockWeather.Value ? "on: " + Settings.LockedWeather.Value : "off")}.");
            }
        }

        private static void LockOff(ConsoleCall c, string what)
        {
            if (!Host(c)) return;
            if (what == "time") c.Reply(WorldLocks.UnlockTime(Actor(c)));
            else if (what == "weather") c.Reply(WorldLocks.UnlockWeather(Actor(c)));
            else c.Error("lock time off | lock weather off");
        }
    }
}
