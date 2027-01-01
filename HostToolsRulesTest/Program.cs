using System;
using System.Linq;
using HostTools;
using HostTools.Scripting;

namespace HostToolsRulesTest
{
    internal static partial class Program
    {
        private static int _pass, _fail;

        private static void Check(string name, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok || string.IsNullOrEmpty(detail) ? "" : ": " + detail));
        }

        private static int Main()
        {
            R1CheckOrder();
            R2Of();
            WD1Words();
            R4KickGap();
            R5KickWindow();
            R6RefusalsDontCount();
            R7FreeOnlyAsks();
            R8BanRates();
            R9Clean();
            R10Actor();
            R11PcById();
            R12PcByConnection();
            R13PcHostAndClear();
            R14PlainKey();
            R15Notice();
            R16Thumbs();
            SF1Surface();
            RT1RatesApart();
            VP1Versions();
            LK1Locks();
            ScriptCallsFile();
            Console.WriteLine($"RESULT pass={_pass} fail={_fail}");
            return _fail == 0 ? 0 : 1;
        }

        // Each refusal wins over all the later ones: from "everything is wrong", put one thing right at a time.
        private static void R1CheckOrder()
        {
            Check("R1 not the host wins", ScriptRules.Check(false, false, false, true, true, true) == Why.NotHost);
            Check("R1 then not a custom game", ScriptRules.Check(true, false, false, true, true, true) == Why.NotCustomGame);
            Check("R1 then no player", ScriptRules.Check(true, true, false, true, true, true) == Why.NoPlayer);
            Check("R1 then the host's PC", ScriptRules.Check(true, true, true, true, true, true) == Why.Host);
            Check("R1 then staff", ScriptRules.Check(true, true, true, false, true, true) == Why.Staff);
            Check("R1 then leaving", ScriptRules.Check(true, true, true, false, false, true) == Why.Leaving);
            Check("R1 then allowed", ScriptRules.Check(true, true, true, false, false, false) == Why.Ok);
        }

        private static void R2Of()
        {
            var want = new[]
            {
                Why.Ok, Why.NotHost, Why.NotCustomGame, Why.NoPlayer, Why.Host, Why.NoPlatformId, Why.AlreadyBanned, Why.Failed,
                Why.Failed, Why.Failed, Why.Unavailable,
            };
            Check("R2 eleven results are listed", ApiResults.Names.Length == 11 && want.Length == 11, ApiResults.Names.Length.ToString());
            for (int i = 0; i < want.Length; i++)
            {
                var got = ScriptRules.Of(ApiResults.Names[i]);
                Check("R2 " + ApiResults.Names[i] + " is " + want[i], got == want[i], got.ToString());
            }
            Check("R2 an unknown result is failed", ScriptRules.Of("SomethingNew") == Why.Failed && ScriptRules.Of(null) == Why.Failed);
        }

        private static void WD1Words()
        {
            var want = "ok, not the host, not a custom game, player left, the host, a staff member, already leaving, no platform id, already banned, not available right now, too soon, the game didn't do it";
            var got = string.Join(", ", Enum.GetValues(typeof(Why)).Cast<Why>().Select(ScriptRules.Word));
            Check("WD1 the words", got == want && !got.Contains('_'), got);
        }

        private static void R4KickGap()
        {
            var r = new Rates();
            Check("R4 the first kick is free", r.Free(100, 10, 6, 600));
            r.Count(100);
            Check("R4 a second at 9.9 s is refused", !r.Free(109.9, 10, 6, 600));
            Check("R4 at 10.1 s it's free", r.Free(110.1, 10, 6, 600));
        }

        private static void R5KickWindow()
        {
            var r = new Rates();
            for (int i = 0; i < 6; i++)
            {
                double at = 1000 + i * 20;
                if (!r.Free(at, 10, 6, 600)) { Check("R5 six kicks in the window", false, "kick " + (i + 1)); return; }
                r.Count(at);
            }
            Check("R5 six kicks in the window", true);
            Check("R5 a seventh within 10 min is refused", !r.Free(1200, 10, 6, 600) && !r.Free(1599.9, 10, 6, 600));
            Check("R5 free once the first is 10 min old", r.Free(1600.1, 10, 6, 600));
            r.Count(1600.1);
            Check("R5 and full again", !r.Free(1611, 10, 6, 600));
        }

        private static void R6RefusalsDontCount()
        {
            var r = new Rates();
            r.Count(100);
            for (double t = 101; t < 110; t++) r.Free(t, 10, 6, 600);
            Check("R6 refused asks don't move the gap", r.Free(110.1, 10, 6, 600));
        }

        private static void R7FreeOnlyAsks()
        {
            var r = new Rates();
            bool a = r.Free(100, 10, 1, 600), b = r.Free(100, 10, 1, 600), c = r.Free(101, 10, 1, 600);
            Check("R7 Free twice without Count stays true", a && b && c, $"{a} {b} {c}");
        }

        private static void R8BanRates()
        {
            var r = new Rates();
            r.Count(0);
            Check("R8 a second ban at 29.9 s is refused", !r.Free(29.9, 30, 3, 600));
            Check("R8 at 30.1 s it's free", r.Free(30.1, 30, 3, 600));
            r.Count(31);
            r.Count(62);
            Check("R8 a fourth within 10 min is refused", !r.Free(400, 30, 3, 600));
            // The emote limit: four a second, no gap.
            var e = new Rates();
            int raised = 0;
            for (int i = 0; i < 20; i++)
                if (e.Free(5 + i * 0.01, 0, 4, 1.0)) { e.Count(5 + i * 0.01); raised++; }
            Check("R8 four emotes a second", raised == 4 && e.Free(6.05, 0, 4, 1.0), raised.ToString());
        }

        private static void R9Clean()
        {
            var s = ScriptRules.Clean("a\tb\rc\nd", 200, out bool tooLong);
            Check("R9 tabs and line breaks become spaces", s == "a b c d" && !tooLong, s);
            ScriptRules.Clean(new string('x', 200), 200, out tooLong);
            Check("R9 200 characters are fine", !tooLong);
            ScriptRules.Clean(new string('x', 201), 200, out tooLong);
            Check("R9 201 are too long", tooLong);
            Check("R9 nothing is empty", ScriptRules.Clean(null, 200, out tooLong) == "" && !tooLong);
        }

        private static void R10Actor()
        {
            Check("R10 a pack on its own", ScriptRules.Actor("votekick", null) == "script votekick");
            Check("R10 a pack for a player", ScriptRules.Actor("votekick", "Anna") == "script votekick for Anna");
        }

        private static void R11PcById()
        {
            var p = new PcNumbers();
            int a = p.Of("Steam:1", 5, false, out bool s1), b = p.Of("Steam:1", 9, false, out bool s2), c = p.Of("Steam:2", 5, false, out _);
            Check("R11 the same ID is the same number after a rejoin", a == b && a >= 1 && s1 && s2, $"{a} {b}");
            Check("R11 another ID is another number", c != a && c >= 1, $"{a} {c}");
        }

        private static void R12PcByConnection()
        {
            var p = new PcNumbers();
            int a = p.Of(null, 5, false, out bool s1), b = p.Of(null, 5, false, out _), c = p.Of("", 6, false, out bool s3);
            Check("R12 without an ID the connection tells PCs apart, and it isn't stable", a == b && a != c && a >= 1 && c >= 1 && !s1 && !s3, $"{a} {b} {c}");
        }

        private static void R13PcHostAndClear()
        {
            var p = new PcNumbers();
            int host = p.Of("Steam:9", 0, true, out bool stable), other = p.Of("Steam:1", 1, false, out _);
            Check("R13 the host's PC is 0", host == 0 && stable && other == 1, $"{host} {other}");
            p.Of("Steam:2", 2, false, out _);
            p.Clear();
            int after = p.Of("Steam:2", 2, false, out _);
            Check("R13 Clear starts again", after == 1, after.ToString());
        }

        private static void R16Thumbs()
        {
            var keys = new[] { "Wave", "Thumbs Up", "Thumbs Down" };
            Check("R16 the thumbs are the wheel's keys", ScriptRules.Thumb(keys, ScriptRules.ThumbsUp) == "Thumbs Up"
                && ScriptRules.Thumb(keys, ScriptRules.ThumbsDown) == "Thumbs Down");
            Check("R16 nil while the list is unread or lacks the key",
                ScriptRules.Thumb(null, ScriptRules.ThumbsUp) == null && ScriptRules.Thumb(new[] { "Wave" }, ScriptRules.ThumbsDown) == null);
        }

        private static void SF1Surface()
        {
            var m = ScriptSurface.Module;
            var names = m.Functions.Concat(m.Facts).Concat(m.Events).ToList();
            var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Check("SF1 each name once, over functions, facts and events", twice.Count == 0, string.Join(", ", twice));
            var missing = m.Permissions.SelectMany(p => p.Functions).Where(f => !m.Functions.Contains(f)).ToList();
            Check("SF1 each permission's functions exist", missing.Count == 0, string.Join(", ", missing));
            var need = string.Join("; ", m.Permissions.Select(p => p.Name + ": " + string.Join(" ", p.Functions)));
            Check("SF1 every kick and ban call needs its permission",
                need == "hosttools.kick: kick can_kick; hosttools.ban: ban can_ban", need);
        }

        private static void RT1RatesApart()
        {
            var r = new ScriptRates();
            for (int i = 0; i < 6; i++) r.Kick.Count(1000 + i * 20);
            Check("RT1 six kicks fill the kick rate", !r.Kick.Free(1200, 10, 6, 600));
            Check("RT1 and a ban is still free", r.Ban.Free(1200, 30, 3, 600));
        }

        private static void LK1Locks()
        {
            for (int n = 0; n < 8; n++)
            {
                bool custom = (n & 4) != 0, on = (n & 2) != 0, island = (n & 1) != 0;
                Check($"LK1 holds: custom {custom}, on {on}, island {island}", LockRules.Holds(custom, on, island) == (n == 7));
            }

            void Clock(bool locked, int held, int now, bool between, LockRules.Clock want)
            {
                var got = LockRules.ForClock(locked, held, now, between);
                Check($"LK1 clock: locked {locked}, held {held}, now {now}, between {between} is {want}", got == want, got.ToString());
            }
            Clock(true, 0, 5, false, LockRules.Clock.Hold);
            Clock(true, 5, 6, false, LockRules.Clock.Hold);
            Clock(false, 0, 5, false, LockRules.Clock.Leave);
            Clock(false, 5, 5, false, LockRules.Clock.Release);
            Clock(false, 5, 6, false, LockRules.Clock.Forget);
            Clock(false, 5, 5, true, LockRules.Clock.Leave);
            Clock(false, 5, 6, true, LockRules.Clock.Leave);

            void Weather(bool island, bool named, int listed, LockRules.Weather want)
            {
                var got = LockRules.ForWeather(island, named, listed);
                Check($"LK1 weather: island {island}, named {named}, listed {listed} is {want}", got == want, got.ToString());
            }
            Weather(true, false, 5, LockRules.Weather.Current);
            Weather(false, false, 5, LockRules.Weather.Stored);
            Weather(false, false, 1, LockRules.Weather.Stored);
            Weather(false, false, 0, LockRules.Weather.Stored);
            Weather(true, true, 5, LockRules.Weather.Match);
            Weather(false, true, 5, LockRules.Weather.Match);
            Weather(false, true, 1, LockRules.Weather.NoChoice);
            Weather(false, true, 0, LockRules.Weather.NoChoice);
            Weather(true, true, 1, LockRules.Weather.Match);

            string later = "Weather lock on. It holds on the island, with the weather there when you're back.";
            Check("LK1 away, no weather stored", LockRules.AwayWeather("") == later, LockRules.AwayWeather(""));
            Check("LK1 away, null weather", LockRules.AwayWeather(null) == later, LockRules.AwayWeather(null));
            Check("LK1 away, a stored weather", LockRules.AwayWeather("Clear") == "Weather lock on. It holds on the island: Clear.", LockRules.AwayWeather("Clear"));
            Check("LK1 away, the time", LockRules.AwayTime("21:00") == "Time lock on. It holds on the island, at 21:00.", LockRules.AwayTime("21:00"));
        }

        private static void VP1Versions()
        {
            string Problem(string installed) => ScriptRules.VersionProblem(new Version(installed), new Version(1, 2, 0));
            foreach (var old in new[] { "1.0.0.0", "1.1.1.0" })
                Check("VP1 " + old + " is too old, and the line says which",
                    Problem(old) == "Script calls need WobblyScript 1.2.0 or newer; " + old.Substring(0, 5) +
                        " is installed. Everything else in Host Tools works.", Problem(old));
            foreach (var fine in new[] { "1.2.0", "1.2.0.0", "1.3.0.0" })
                Check("VP1 " + fine + " is fine", Problem(fine) == null, Problem(fine));
            Check("VP1 2.0.0.0 is too new", Problem("2.0.0.0") ==
                "Script calls were written for WobblyScript 1; 2.0.0 is installed. Look for a newer Host Tools.", Problem("2.0.0.0"));
        }

        private static void R14PlainKey()
        {
            Check("R14 an ordinary key passes", ScriptRules.PlainKey("Thumbs Up_2-b") && ScriptRules.PlainKey(new string('a', 64)));
            Check("R14 markup is dropped", !ScriptRules.PlainKey("<b>x</b>"));
            Check("R14 65 and 300 characters are dropped", !ScriptRules.PlainKey(new string('a', 65)) && !ScriptRules.PlainKey(new string('a', 300)));
            Check("R14 empty, other letters and line breaks are dropped",
                !ScriptRules.PlainKey("") && !ScriptRules.PlainKey(null) && !ScriptRules.PlainKey("é") && !ScriptRules.PlainKey("a\nb"));
        }

        private static void R15Notice()
        {
            var s = ScriptRules.Notice("Vote Kick", false, "Anna", "voted out");
            Check("R15 a kick's banner", s == "Vote Kick kicked Anna: voted out", s);
            s = ScriptRules.Notice("Vote Kick", true, "Anna", "");
            Check("R15 a ban without a reason", s == "Vote Kick banned Anna", s);
            s = ScriptRules.Notice("P", false, "Anna", new string('x', 300));
            Check("R15 cut to 200", s.Length == 200, s.Length.ToString());
            string split = ScriptRules.Notice("P", false, "A", new string('x', 187) + "\uD83D\uDE00");
            Check("R15 never half a character", !char.IsHighSurrogate(split[split.Length - 1]), split.Length.ToString());
        }
    }
}
