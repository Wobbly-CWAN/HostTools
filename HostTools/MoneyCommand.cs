using System.Globalization;
using System.Text.RegularExpressions;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// <c>money &lt;player&gt; N|+N|-N</c> for a player on another PC, through the toolkit's hook for it (D109): a take applies at
    /// once, a gift waits for that player to accept on their screen. The toolkit keeps the waiting state and writes the refusals.
    /// </summary>
    internal static class MoneyCommand
    {
        private static HostToolsPlugin _plugin;
        private static readonly Regex Amount = new Regex("^([+-]?)([0-9][0-9,_]*)$");

        internal static void Init(HostToolsPlugin plugin)
        {
            _plugin = plugin;
            // No Cooldown: the receiver's PC already refuses a second gift and one soon after a refusal. Not wrapped by
            // CommandAudit: it writes no action line, and its audit note comes from the result.
            var cmd = new ModCommand("money", "money <player> N|+N|-N: sets, gives or takes another PC's player's money; a gift waits for their OK", Run)
                { NeedsCheats = true, Audience = ModAudience.HostOnly, Capability = Caps.Money, Cooldown = 0f };
            if (!ModConsole.AddOthers(plugin, cmd)) HostToolsPlugin.L.LogWarning("Console: \"money <player>\" couldn't be added (another mod has it).");
        }

        /// <summary><c>500</c> sets, <c>+500</c> gives, <c>-500</c> takes (a negative <paramref name="amount"/>).</summary>
        internal static bool Parse(string word, out bool set, out int amount, out string error)
        {
            set = false;
            amount = 0;
            error = null;
            var m = Amount.Match(word ?? "");
            if (!m.Success) { error = $"'{word}' isn't an amount: use a number, +number or -number."; return false; }
            if (!long.TryParse(m.Groups[2].Value.Replace(",", "").Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out long n)
                || n > int.MaxValue) { error = "At most 2,147,483,647."; return false; }
            string sign = m.Groups[1].Value;
            if (sign.Length > 0 && n == 0) { error = "Nothing to change."; return false; }
            set = sign.Length == 0;
            amount = sign == "-" ? -(int)n : (int)n;
            return true;
        }

        private static void Run(ConsoleCall c)
        {
            if (!Commands.Host(c)) return;
            var target = c.Targets.Count == 1 ? c.Targets[0] : null;
            if (target == null) { c.Error("Name one player."); return; }
            bool set = false;
            int amount = 0;
            string err = null;
            if (c.Words.Count == 0 || !Parse(c.Words[c.Words.Count - 1], out set, out amount, out err)) { c.Error(err ?? "money <player> N|+N|-N"); return; }
            string name = target.Name;
            bool answered = false;
            // Called here, not later: the toolkit takes the asker's name for the prompt from the running command.
            target.ExchangeMoney(_plugin, set, amount, r =>
            {
                answered = true;
                CommandAudit.NoteOutcome(c, OutcomeText(r));
                if (r.Outcome == ModMoneyOutcome.Applied || r.Outcome == ModMoneyOutcome.Accepted) c.Reply(DoneText(name, set, amount, r));
                else c.Error(r.Reason ?? "That didn't work (see the log).");
            });
            if (answered) return;
            if (set) c.Reply($"Waiting for {name}'s PC (if this raises their money, {name} is asked first; up to a minute).");
            else if (amount > 0) c.Reply($"Waiting for {name} to accept the gift (up to a minute).");
        }

        private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

        private static string Change(ModMoneyResult r) =>
            r.Before.HasValue && r.After.HasValue ? $"{N(r.Before.Value)} -> {N(r.After.Value)}" : null;

        private static string DoneText(string name, bool set, int amount, ModMoneyResult r)
        {
            string change = Change(r);
            string tail = change != null ? ": " + change : "";
            string text;
            if (r.Outcome == ModMoneyOutcome.Accepted) text = $"{name} accepted{tail}";
            else if (r.Status == ModMoneyStatus.Unchanged)
                text = $"{name}'s money didn't change" + (r.After.HasValue ? $" ({N(r.After.Value)})" : "");
            else if (set)
                text = !r.After.HasValue ? $"Set {name}'s money"
                    : $"Set {name}'s money to {N(r.After.Value)}" + (r.Before.HasValue ? $" (was {N(r.Before.Value)})" : "");
            else if (amount > 0) text = $"Gave {name} {N(amount)}{tail}";
            else text = $"Took {N(-(long)amount)} from {name}{tail}";
            if (r.Estimated) text += $" (estimated: {name} has no ModdingToolkit)";
            return text + ".";
        }

        /// <summary>The audit's outcome: what came of it, then the reason or the balances.</summary>
        private static string OutcomeText(ModMoneyResult r)
        {
            string text = r.Outcome.ToString();
            if (r.Reason != null) text += ": " + r.Reason;
            else if (Change(r) is string change) text += ": " + change;
            if (r.Estimated && r.Outcome == ModMoneyOutcome.Applied) text += " (estimated)";
            return text;
        }
    }
}
