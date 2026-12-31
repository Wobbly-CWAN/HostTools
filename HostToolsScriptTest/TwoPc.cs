// The two-PC run (T2): this PC hosts over direct IP with Host Tools, WobblyScript and the test packs; the other PC joins
// without any of them (HostToolsScriptClient) and acts on what it sees. Every host-side check is made here, the other PC
// checks its own screen. A FAIL marked [test placement] means the other PC or the test didn't do its part; [bridge] means
// Host Tools or a pack did the wrong thing with what it was given. Steam only.
#if !NET6_0_OR_GREATER
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HostTools;
using HostToolsScriptTwoPc;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using WobblyScriptSelfTest;

namespace HostToolsScriptTest
{
    public partial class ScriptTest
    {
        // More than the rate's 10 s between two kicks of one pack.
        private const float AfterKick = 11f;

        private readonly List<(float at, string text)> _banners = new List<(float, string)>();
        // Emote RPCs from the other PC as they reach the host, before Host Tools looks at them: "<player id>|<key>".
        private readonly List<string> _rawEmotes = new List<string>();
        private bool _abort;

        /// <summary>launch-t2.sh writes this file when the other PC's runner has ended.</summary>
        private static string StopFile => Path.Combine(Paths.GameRootPath, "CWAN", "ht-twopc-stop");

        // ---------------------------------------------------------------- helpers

        private bool Placed(string what, bool ok, string detail = "")
        {
            Check("[test placement] " + what, ok, detail);
            if (!ok) _abort = true;
            return ok;
        }

        private static bool Bridge(string what, bool ok, string detail = "")
        {
            Check("[bridge] " + what, ok, detail);
            return ok;
        }

        // Waits for it, or for the other PC's run to be over. Ok says whether it happened.
        private IEnumerator Await(Func<bool> happened, float limit, Outcome o)
        {
            yield return Until(() => happened() || File.Exists(StopFile), limit, o);
            o.Ok = happened();
        }

        private static List<ModPlayer> Remotes() => Net.Players.Where(p => !p.IsLocal && p.IsValid).ToList();

        private static bool HasBody(ModPlayer p)
        {
            var pc = ModInterop.As<PlayerController>(p.GameController);
            return pc != null && pc.GetPlayerCharacter() != null;
        }

        private static ModPlayer First() => Remotes().FirstOrDefault(p => p.LocalPlayerId == 0 && HasBody(p));

        private static ModPlayer Guest() => Remotes().FirstOrDefault(p => p.LocalPlayerId > 0 && HasBody(p));

        private static bool Here(uint connection) => Remotes().Any(p => p.ConnectionId == connection);

        private static List<Api.AuditEntry> Audit(DateTime since) => Api.ReadAudit(100).Where(a => a.Time >= since).ToList();

        private static string Lines(IEnumerable<Api.AuditEntry> list) => string.Join(" | ", list.Select(a => $"{a.Actor}: {a.Action} {a.Target} ({a.Reason})"));

        private static DateTime Mark() => DateTime.UtcNow.AddSeconds(-1);

        private static int BanCount() =>
            (int)typeof(Api).Assembly.GetType("HostTools.BanStore").GetProperty("Count", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        private IEnumerator ShotLater(string name)
        {
            yield return Wait(3f);   // the banner slides in; after 1 s it was still half off the screen
            yield return Shot(name);
        }

        // False when the pack found nobody to act on, so nothing was done.
        private static bool Acted(string pack)
        {
            var nobody = Report.Value(pack, "placement");
            if (nobody != null) Check($"[test placement] the player {pack} was to act on is there", false, nobody);
            return nobody == null;
        }

        // The other PC plays an emote once it is in and has its picture: nothing else tells this PC it is ready.
        private IEnumerator Ready(TwoPcState t)
        {
            var o = new Outcome();
            int seen = _rawEmotes.Count;
            yield return Await(() => _rawEmotes.Skip(seen).Contains(t.FirstId + "|Thumbs Up"), 60f, o);
            Check("[test placement] the other PC says it is in and has its picture (an emote)", o.Ok, $"{o.Seconds:F0} s");
            yield return Wait(3f);
        }

        private IEnumerator Banner(string what, string want, float since)
        {
            var o = new Outcome();
            yield return Until(() => _banners.Any(b => b.at >= since && b.text == want), 15f, o);
            Bridge($"the host's banner for {what}: '{want}'", o.Ok, string.Join(" | ", _banners.Where(b => b.at >= since).Select(b => b.text)));
        }

        private IEnumerator Heard(string what, string key, string want)
        {
            var o = new Outcome();
            yield return Until(() => Report.Value(Read, key) == want, 10f, o);
            Bridge($"the pack hears {what}", o.Ok, $"got {Report.Value(Read, key) ?? "(nothing)"}, want {want}");
        }

        // Every banner on screen, not only the first: a notice of the game's own can be up beside ours.
        private IEnumerator WatchBanners()
        {
            var up = new HashSet<string>();
            while (!_done)
            {
                var now = new HashSet<string>();
                foreach (var p in FindObjectsOfType<UINotificationPrompt>())
                {
                    if (!p || !p.isActiveAndEnabled) continue;
                    var t = p.GetComponentInChildren<TMP_Text>(true);
                    if (t) now.Add(t.GetParsedText());
                }
                foreach (var text in now.Where(x => !up.Contains(x)))
                {
                    _banners.Add((Time.realtimeSinceStartup, text));
                    Info("banner: " + text.Replace('\n', '|'));
                    if (text.StartsWith("HT ", StringComparison.Ordinal)) StartCoroutine(Shot("host-banner-" + _banners.Count));
                }
                up = now;
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        private bool SeeEmote(PlayerCharacter b, ModRpcCall call)
        {
            if (!call.FromThisMachine && !_done)
            {
                var pc = b.GetPlayerController();
                var player = pc != null ? Net.PlayerFor(pc) : null;
                if (player != null) _rawEmotes.Add(Id(player) + "|" + call.Payload.ReadString());
            }
            return true;
        }

        // ---------------------------------------------------------------- the run

        private IEnumerator TwoPc()
        {
            foreach (var message in new[] { Shared.GuestMessage, Shared.PcMessage })
                if (!Placed("the kick pack and the other PC's plugin agree on the message", KickPackHas(message), message)) yield break;
            if (!Placed("the raw emote watch is added", ModRpc.Guard<PlayerCharacter>("ServerEmote", SeeEmote))) yield break;
            StartCoroutine(WatchBanners());
            StartCoroutine(WatchFrames());

            Info(ReadyLine + ": hosting on UDP " + SafeHost.Port + "; waiting up to " + NetWaitSeconds.Value + " s for the client");
            var t = new TwoPcState();
            yield return Guard("T2 step 1: the other PC joins", Joins(t), NetWaitSeconds.Value + 120f);
            if (!_abort) yield return Guard("T2 step 2: its emotes", RemoteEmotes(t), 200f);
            if (!_abort) yield return Guard("T2 step 6: a guest kick, then the rate", GuestAndRate(t), 300f);
            if (!_abort) yield return Guard("T2 step 4: it joins again", JoinsAgain(t, "after the kick with a message"), 360f);
            if (!_abort) yield return Guard("T2 step 7: a kick without a message", SilentKick(t), 120f);
            if (!_abort) yield return Guard("T2 step 4: it joins again", JoinsAgain(t, "after the kick without a message"), 360f);
            if (!_abort) yield return Guard("T2 step 8: a ban", BanStep(t), 600f);
            Skip("T2 step 3 Vote Kick", "the pack isn't written yet");
            Skip("T2 step 5 a joined player's command refused", "a PC without the toolkit has no console to type it in");
            // Long enough for the other PC to take its last picture.
            if (!_abort) yield return Wait(15f);
        }

        private sealed class TwoPcState
        {
            internal uint Connection;
            internal string FirstId, FirstName, Ip, Pc;
            internal float LastKick = -100f;
        }

        private bool KickPackHas(string text)
        {
            using (var s = typeof(ScriptTest).Assembly.GetManifestResourceStream("packs/ht-kick/server/main.lua"))
            using (var r = new StreamReader(s)) return r.ReadToEnd().Contains("\"" + text + "\"");
        }

        private void Note(TwoPcState t, ModPlayer first)
        {
            t.Connection = first.ConnectionId;
            t.FirstId = Id(first);
            t.FirstName = first.Name;
        }

        private IEnumerator Joins(TwoPcState t)
        {
            var o = new Outcome();
            yield return Await(() => First() != null, NetWaitSeconds.Value, o);
            if (!Placed("the other PC's player joins and has a body", o.Ok, $"{o.Seconds:F0} s after the ready line")) yield break;
            Note(t, First());
            t.Ip = First().PlatformId;   // never written to a line of the test's own
            Placed("the joined player's direct-IP ID is known and isn't banned", !string.IsNullOrEmpty(t.Ip) && !Api.IsBanned("DirectIp", t.Ip));
            yield return Wait(6f);
            yield return Ask(Read, "read");
            var pc = Report.Value(Read, "pc " + t.FirstId) ?? "";
            var parts = pc.Split('|');
            Bridge("hosttools.pc of the joined player is 1 or more and stable", parts.Length == 2 && int.TryParse(parts[0], out int n) && n >= 1 && parts[1] == "true", pc);
            t.Pc = parts[0];
            Expect("[bridge] hosttools.platform of the joined player", Read, "platform " + t.FirstId, "DirectIp|nil");
            Expect("[bridge] the joined player isn't staff", Read, "is_staff " + t.FirstId, "false|nil");
        }

        private IEnumerator RemoteEmotes(TwoPcState t)
        {
            var o = new Outcome();
            string up = t.FirstId + "|Thumbs Up", down = t.FirstId + "|Thumbs Down";
            yield return Await(() => _rawEmotes.Contains(up) && _rawEmotes.Contains(down), 120f, o);
            // Not Placed: the kicks don't need the emotes, so the run goes on.
            Check("[test placement] the other PC's two emote RPCs reach the host", o.Ok, string.Join(", ", _rawEmotes));
            yield return Until(() => Played().Contains(up) && Played().Contains(down), 5f);
            Bridge("hosttools.emoted arrives with the joined player: Thumbs Up", Played().Contains(up), string.Join(", ", Played()));
            Bridge("and Thumbs Down", Played().Contains(down), string.Join(", ", Played()));
            yield return Ask(Read, "thumbs");
            Expect("[bridge] thumbs_up", Read, "thumbs_up", "Thumbs Up|nil");
            Expect("[bridge] thumbs_down", Read, "thumbs_down", "Thumbs Down|nil");
        }

        private IEnumerator GuestAndRate(TwoPcState t)
        {
            var o = new Outcome();
            yield return Await(() => Guest() != null, 120f, o);
            // No guest is not the end of the run: the kicks of the whole PC don't need one.
            Check("[test placement] the other PC's split-screen guest joins", o.Ok, $"{Remotes().Count} remote players");
            if (!Placed("the other PC's first player is still in", First() != null)) yield break;
            DateTime mark;
            float since;
            List<Api.AuditEntry> lines;
            if (Guest() != null)
            {
                yield return Wait(5f);
                var guest = Guest();
                string guestId = Id(guest), guestName = guest.Name;

                mark = Mark();
                since = Time.realtimeSinceStartup;
                yield return Ask(Kick, "rate " + guestId + " " + t.FirstId);
                StartCoroutine(ShotLater("host-after-rate"));
                if (Acted(Kick))
                {
                    Expect("[bridge] a script drops the joined PC's guest alone", Kick, "guest", "true|player|nil");
                    Expect("[bridge] the next kick at once is refused for the rate", Kick, "rate", "false|too soon|nil");
                    Expect("[bridge] before the first kick the guest could be kicked", Kick, "free", "true|player|nil");
                    Expect("[bridge] a ban right after the kicks is still free", Kick, "apart", "true|nil|nil");
                    t.LastKick = Time.realtimeSinceStartup;
                    lines = Audit(mark);
                    Bridge("the audit line names the pack: kick player by script " + Kick,
                        lines.Count(a => a.Action == "kick player" && a.Actor == "script " + Kick && a.Target.Contains("(only this guest leaves)")) == 1, Lines(lines));
                    Bridge("one 'refused' audit line, rate limit", lines.Count(a => a.Action == "refused" && a.Actor == "script " + Kick && a.Reason == "rate limit") == 1, Lines(lines));
                    yield return Banner("the guest kick", "HT kick kicked " + guestName + ": t2 guest kick", since);
                    yield return Heard("hosttools.kicked for the guest", "kicked", $"{guestName}|script {Kick}|t2 guest kick|player|{t.Pc}");
                    Cmd("ws reload");
                    yield return Wait(1f);
                    yield return Ask(Kick, "can " + t.FirstId);
                    const string kept = "the pack's kick still counts after 'ws reload'";
                    if (Time.realtimeSinceStartup - t.LastKick < 9f) Expect("[bridge] " + kept, Kick, "can_first", "false|too soon|nil");
                    else Skip("T2 step 6 " + kept, "the host was too slow");
                    yield return Await(() => Guest() == null, 30f, o);
                    if (!Bridge("the guest leaves and the first player stays", o.Ok && Here(t.Connection), $"{Remotes().Count} remote players")) { _abort = true; yield break; }
                }
            }
            else Skip("T2 step 6 the guest kick and the rate", "no guest joined");

            yield return Until(() => Time.realtimeSinceStartup - t.LastKick >= AfterKick, AfterKick + 5f);
            mark = Mark();
            since = Time.realtimeSinceStartup;
            float sinceGame = Time.unscaledTime;
            yield return Ask(Kick, "message " + t.FirstId);
            StartCoroutine(ShotLater("host-after-message"));
            if (!Acted(Kick)) { _abort = true; yield break; }
            Expect("[bridge] 11 s later the same call passes and takes the whole PC", Kick, "message", "true|pc|nil");
            t.LastKick = Time.realtimeSinceStartup;
            // The PC leaving is watched first: it joins again soon, maybe under the same connection number.
            yield return Await(() => !Here(t.Connection), 40f, o);
            float after = Time.realtimeSinceStartup - since;
            Bridge("the joined PC is gone, after the message and not at once", o.Ok && after >= 3f, $"{after:F1} s after the call ({Time.unscaledTime - sinceGame:F1} s on the game's clock)");
            if (!o.Ok) _abort = true;
            lines = Audit(mark);
            Bridge("the audit line: kick pc by script " + Kick,
                lines.Any(a => a.Action == "kick pc" && a.Actor == "script " + Kick && a.Target.Contains("(whole PC leaves)") && a.Target.Contains(t.FirstName)), Lines(lines));
            yield return Banner("the kick with a message", "HT kick kicked " + t.FirstName + ": t2 pc kick", since);
            yield return Heard("hosttools.kicked for the PC", "kicked", $"{t.FirstName}|script {Kick}|t2 pc kick|pc|{t.Pc}");
        }

        // Each step before this one has seen the PC leave.
        private IEnumerator JoinsAgain(TwoPcState t, string when)
        {
            var o = new Outcome();
            yield return Await(() => First() != null, 240f, o);
            if (!Placed("the other PC joins again " + when, o.Ok, $"{o.Seconds:F0} s; see the other PC's log: 'join refused' = the game refused it")) yield break;
            Note(t, First());
            yield return Ready(t);
            yield return Ask(Read, "read");
            Expect("[bridge] hosttools.pc is the same number as before", Read, "pc " + t.FirstId, t.Pc + "|true");
        }

        private IEnumerator SilentKick(TwoPcState t)
        {
            yield return Until(() => Time.realtimeSinceStartup - t.LastKick >= AfterKick, AfterKick + 5f);
            var mark = Mark();
            float since = Time.realtimeSinceStartup;
            float sinceGame = Time.unscaledTime;
            yield return Ask(Kick, "silent " + t.FirstId);
            StartCoroutine(ShotLater("host-after-silent"));
            if (!Acted(Kick)) { _abort = true; yield break; }
            Expect("[bridge] a script kick without a message", Kick, "silent", "true|pc|nil");
            t.LastKick = Time.realtimeSinceStartup;
            var o = new Outcome();
            yield return Await(() => !Here(t.Connection), 30f, o);
            float after = Time.realtimeSinceStartup - since;
            Bridge("the joined PC is gone at once", o.Ok && after < 4f, $"{after:F1} s after the call ({Time.unscaledTime - sinceGame:F1} s on the game's clock)");
            if (!o.Ok) _abort = true;
            var lines = Audit(mark);
            Bridge("the audit line: kick pc by script " + Kick, lines.Any(a => a.Action == "kick pc" && a.Actor == "script " + Kick && a.Reason == "t2 silent kick"), Lines(lines));
            yield return Banner("the kick without a message", "HT kick kicked " + t.FirstName + ": t2 silent kick", since);
            yield return Heard("hosttools.kicked", "kicked", $"{t.FirstName}|script {Kick}|t2 silent kick|pc|{t.Pc}");
        }

        private IEnumerator BanStep(TwoPcState t)
        {
            var o = new Outcome();
            int bans = BanCount();
            var mark = Mark();
            float since = Time.realtimeSinceStartup;
            yield return Ask(Ban, "ban");
            StartCoroutine(ShotLater("host-after-ban"));
            Expect("[bridge] a script bans the joined player", Ban, "ban", "true|true|nil");
            Bridge("the ban is stored for its direct-IP ID", Api.IsBanned("DirectIp", t.Ip) && BanCount() == bans + 1, $"{bans} -> {BanCount()}");
            yield return Await(() => !Here(t.Connection), 30f, o);
            if (!Bridge("the banned PC is gone", o.Ok, $"{o.Seconds:F0} s")) _abort = true;
            var lines = Audit(mark);
            Bridge("the audit line: ban by script " + Ban, lines.Any(a => a.Action == "ban" && a.Actor == "script " + Ban && a.Reason == "t2 ban"), Lines(lines));
            yield return Banner("the ban", "HT ban banned " + t.FirstName + ": t2 ban", since);
            yield return Heard("hosttools.banned", "banned", $"{t.FirstName}|script {Ban}|t2 ban|nil|{t.Pc}");
            if (_abort) yield break;

            yield return Await(() => Remotes().Count > 0 || Audit(mark).Any(a => a.Action == "refused banned"), 200f, o);
            bool refused = Audit(mark).Any(a => a.Action == "refused banned");
            Bridge("nobody gets in while banned", Remotes().Count == 0, $"{Remotes().Count} remote players");
            // No line and nobody in: the other PC's log says whether it tried (a try there: bridge; none: test placement).
            Check("its try to join again is refused ('refused banned'); if not, see the other PC's log for a try", refused, $"{o.Seconds:F0} s");

            var r = Api.Unban("DirectIp", t.Ip, "scripttest");
            Bridge("the host unbans", r == Api.Result.Done && !Api.IsBanned("DirectIp", t.Ip) && BanCount() == bans, $"{r}; {bans} bans before, {BanCount()} now");
            yield return Await(() => First() != null, 240f, o);
            if (!Placed("after the unban the other PC is in again (it is left able to join)", o.Ok, $"{o.Seconds:F0} s")) yield break;
            Note(t, First());
            yield return Ready(t);
            Info("T2: the other PC is back; ending after its last picture");
        }
    }
}
#endif
