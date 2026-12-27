// HostToolsNetTest's cases. The host drives (HostCases): it does its part the way a host would and calls the kit's Step,
// which has the client run ClientStep and answer with its own checks. Kick and ban happen while the client's step is
// running (StepCall.WhileWaiting), so the client is inside a step when it's thrown out, rejoins there, and answers from
// its new connection.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace HostToolsNetTest
{
    public partial class NetTest
    {
        private const int Cooldown = 120;   // the phone-box wait for case 4: far longer than the case takes
        private const string WaitBanner = "Phone box: wait";   // PhoneBoxRule's banner starts so

        // ================================================================== host

        /// <summary>Before the client is let in: the custom game is up with the cap from the config.</summary>
        protected override IEnumerator HostBeforeJoin()
        {
            if (!_ready || _tripped) yield break;
            _runMark = DateTime.UtcNow;
            var hn = HawkNetworkManager.DefaultInstance;
            Check($"host: the custom game's cap is {Cap} (Host Tools' HostServer prefix, from the config)", hn != null && hn.GetMaxPlayerCount() == Cap, $"{hn?.GetMaxPlayerCount()}");
            yield return Wait(2f);   // Host Tools' session watch sees the session start
            yield return Answers("players", $"1 of {Cap} players, joins open", "[host's PC]");
        }

        protected override IEnumerator HostCases()
        {
            if (!_ready) { Check("host: Host Tools is set up and its files backed up for the cases", false); yield break; }
            foreach (var c in CasePlan())
            {
                if (_tripped) break;
                if (c.Run == null) Skip(c.Name, c.Skipped);
                else yield return UntilTripped(Guard(c.Name, c.Run(), c.Limit));
                if (_tripped) break;   // this case didn't finish: it's reported as skipped with the rest
                _casesDone++;
                // Right after case 0 the client's ID is known (when it answered): rule B starts.
                if (c.Name == ClientIdName) { _onlyKey = _clientKey; Judge(); }
            }

            if (!_tripped) yield return DropJoinedPlayers();   // the host's split-screen guests
            _watching = false;
            if (_tripped)
            {
                SkipRemainingCases();
                var menu = new Outcome();
                yield return Until(() => OnMainMenu, 120f, menu);
                Check("stranger tripwire: the host is back on the main menu", menu.Ok, $"{menu.Seconds:F0} s");
            }
            // Restore puts audit.log back, so the run's lines go to the test log here.
            Info("audit since the run started:");
            foreach (var line in HostSide.AuditSince(_runMark)) Info("audit: " + line);
        }

        private const string ClientIdName = "0. the client's own platform ID";
        private int _casesDone;   // entries of CasePlan finished, in order

        private sealed class PlannedCase
        {
            internal string Name, Skipped;
            internal Func<IEnumerator> Run;   // null: left out, for the reason in Skipped
            internal float Limit;
        }

        private List<PlannedCase> CasePlan()
        {
            var plan = new List<PlannedCase>();
            void Add(string name, Func<IEnumerator> run, float limit) => plan.Add(new PlannedCase { Name = name, Run = run, Limit = limit });
            void LeftOut(int n, string why) { if (Want(n)) plan.Add(new PlannedCase { Name = $"case {n}", Skipped = why }); }

            if (NetOverEos) Add(ClientIdName, ClientIdCase, 90f);
            if (Want(1)) Add("1. cap and joins", CapAndJoins, 400f);
            if (Want(2)) Add("2. roster", RosterCase, 120f);
            bool gamePass = GameInfo.Flavour == BuildFlavour.GamePass;
            if (Want(3))
            {
                if (gamePass) Add("3a. kicking one remote guest is Unavailable on Game Pass", GuestKickUnavailableCase, 120f);
                else Add("3a. kick one remote guest (player only, console)", DropGuestCase, 300f);
                Add("3b. kick the whole PC with a message, then rejoin", () => KickCase(false), 600f);
            }
            if (Want(4)) Add("4. phone box", PhoneBoxCase, 400f);
            if (Want(5)) Add("5. travel rule", TravelCase, 240f);
            if (!gamePass)
            {
                if (Want(9)) Add("9. big lobby: 7 players, the cap filled by split-screen, the roster", BigLobbyCase, 600f);
                if (Want(10)) Add("10. a 4-player job with 7 in the lobby", JobCase, 480f);
                if (Want(11)) Add("11. phone box with split-screen guests", GuestPhoneBoxCase, 480f);
                if (Want(12)) Add("12. kicks and rejoins in a big lobby", BigKickCase, 1200f);
            }
            else
                for (int n = 9; n <= 12; n++) LeftOut(n, "no split-screen guests on a Game Pass host");
            if (Want(6)) Add("6. ban, refused rejoin, unban", BanCase, 900f);
            if (!gamePass)
            {
                if (Want(7)) Add("7. locks and the travel rule against Cheats Menu", CheatsMenuWorldCase, 300f);
                if (Want(8)) Add("8. Cheats Menu spawning during the phone-box wait", CheatsMenuSpawnCase, 240f);
            }
            else
                for (int n = 7; n <= 8; n++) LeftOut(n, "skipped on Game Pass");
            if (Want(13)) Add("13. edition extras", EditionExtrasCase, 400f);
            return plan;
        }

        /// <summary>After a trip: a SKIP line for the dropped case and every case after it, once.</summary>
        private void SkipRemainingCases()
        {
            foreach (var c in CasePlan().Skip(_casesDone)) { Skip(c.Name, c.Skipped ?? "stranger tripwire"); _casesDone++; }
        }

        private IEnumerator ClientIdCase()
        {
            var call = new StepCall { Timeout = 40f, ClientLimit = 30f };
            yield return Step("my-id", call);
            string key = call.Data ?? "";
            bool ok = ModPlatformId.TryParseKey(key, out var k) && k.Platform == ModPlatform.Epic;
            Check("the client reports its own Epic ID (ModPlayer.Platform/PlatformId)", ok, ok ? "Epic ID" : $"'{key}'");
            if (ok) _clientKey = k.Key;
        }

        // ================================================================== cases 9-12: a big lobby (7 players, host 3 + client 4)

        private const string ClosedBanner = "Joins are closed on this server.";   // GuestJoins.ClosedText
        private const string FullBanner = "This server is full";                  // GuestJoins.FullText starts so

        private DateTime _runMark;

        private IEnumerator Ensure(int locals) =>
            Step("guests-upto", new StepCall { Arg = locals.ToString(), Timeout = 300f, ClientLimit = 280f });

        private static ModPlayer HostLocal(int i) => Net.LocalPlayers.OrderBy(p => p.LocalIndex).ElementAt(i);

        private static bool UniqueName(ModPlayer p) => Net.Players.Count(x => x.Name == p.Name) == 1;

        private static PlayerController Pc(ModPlayer p) => Edition.Pc(p);

        private static uint NetId(PlayerController pc) => pc && pc.networkObject != null ? pc.networkObject.GetNetworkID() : 0u;

        private static void Observe(string what) => Info("OBSERVATION " + what);

        /// <summary>
        /// The Tab menu's Server page. IsOpen is true from the first frame, but the end of the 0.2 s open animation puts the menu on
        /// its root page, and that runs on game time (at most 0.05 s a frame): wait for the root's entries, not for seconds.
        /// </summary>
        private static IEnumerator OpenServerPage(ModPlayer me)
        {
            ModMenu.Open(me);
            var o = new Outcome();
            yield return Until(() => ModMenu.IsOpen(me) && KitProbe.Labels(me).Contains("Server"), 20f, o);
            yield return Frames(2);
            bool opened = KitProbe.OpenEntry(me, "Server");
            yield return Frames(3);
            Check("the Tab menu's Server entry opens", o.Ok && opened && KitProbe.Labels(me).Contains("Close joins"),
                $"entries after {o.Seconds:F2} s, opened {opened}; {MenuState(me)}");
        }

        private static string MenuState(ModPlayer me) =>
            $"menu open {ModMenu.IsOpen(me)}, on top {KitProbe.OnTop(me)}, window {KitProbe.Window(me) != null}, page '{KitProbe.Page(me)}', rows {string.Join(", ", KitProbe.Labels(me))}";

        /// <summary>Close joins on (1) or off (-1) on the open Server page.</summary>
        private static IEnumerator MoveCloseJoins(ModPlayer me, int dir)
        {
            string before = MenuState(me);
            Check($"the Close joins row takes a move ({(dir > 0 ? "close" : "open")})", KitProbe.Move(me, "Close joins", dir), before);
            yield return Wait(1.5f);
        }

        private IEnumerator OpenServerWindowPlayers(ModPlayer me, Outcome result)
        {
            result.Ok = false;
            yield return OpenServerPage(me);
            bool press = KitProbe.Press(me, "Open the Server window");
            yield return WaitFor(() => KitProbe.Window(me) != null, 5f);
            bool tab = KitProbe.Window(me) != null && KitProbe.ClickTab(me, 1);
            yield return Frames(3);
            result.Ok = tab;
            if (!tab) Check("the Server window opens on its Players tab", false, $"button {press}; {MenuState(me)}");
        }

        private IEnumerator CloseServerWindow(ModPlayer me)
        {
            if (KitProbe.Window(me) != null) KitProbe.ClickClose(me);
            yield return Frames(3);
            if (ModMenu.IsOpen(me)) ModMenu.Close(me);
            yield return WaitFor(() => !ModMenu.IsOpen(me), 4f);
        }

        // ---------------------------------------------------------------- 9. big lobby

        private IEnumerator BigLobbyCase()
        {
            var hn = HawkNetworkManager.DefaultInstance;
            yield return Ensure(4);
            for (int i = 0; i < 2; i++)
            {
                var j = new Outcome();
                yield return JoinLocalPlayer(j);
                yield return Wait(2f);
            }
            Check("host: 3 local players (2 split-screen guests)", Net.LocalPlayers.Count == 3, $"{Net.LocalPlayers.Count}");
            yield return RefreshClientPlayers();
            yield return Wait(3f);
            int all = Net.Players.Count, remote = RemoteCount(), guests = Net.Players.Count(p => !p.IsLocal && p.LocalPlayerId > 0);
            Check("7 players: host's PC 3, the client's 4 (3 remote guests)", all == 7 && remote == 4 && guests == 3 && Net.LocalPlayers.Count == 3,
                $"{all} players, {remote} remote, {guests} remote guests, {Net.LocalPlayers.Count} local");
            Check("cap 8 with 7 in: joinable, no Host Tools hold", hn.GetMaxPlayerCount() == Cap && hn.IsJoinable() && !Edition.HoldsJoinLock(hn),
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", $"7 of {Cap} players, joins open");

            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            Check("console 'players' lists all 7 once, numbered 1-7",
                rows.Count == 7 && rows.Select(r => r.Number).OrderBy(x => x).SequenceEqual(Enumerable.Range(1, 7)), Lines(rows));
            Check("grouped in 2 PCs: the host's with 3, the client's DirectIp one with 4, counts match",
                _lastGroups == 2 && !_lastHeaders.Any(x => x.StartsWith("count mismatch"))
                && _lastHeaders.Count(x => x.Contains("[host's PC]") && x.EndsWith(", 3 players")) == 1
                && _lastHeaders.Count(x => x.EndsWith($"{_clientKey ?? "DirectIp:"}, 4 players")) == 1, string.Join(" | ", _lastHeaders));
            Check("the host's 2 guests are marked guest 2 and 3",
                rows.Where(r => r.HostPc && r.Guest > 0).Select(r => r.Guest).OrderBy(x => x).SequenceEqual(new[] { 2, 3 }), Lines(rows));
            Check("the client's 3 guests are marked guest 2, 3 and 4; its first player isn't",
                rows.Where(r => !r.HostPc && r.Guest > 0).Select(r => r.Guest).OrderBy(x => x).SequenceEqual(new[] { 2, 3, 4 })
                && rows.Count(r => !r.HostPc && r.Guest == 0) == 1, Lines(rows));

            var me = HostPlayer;
            var open = new Outcome();
            yield return OpenServerWindowPlayers(me, open);
            if (open.Ok)
            {
                var w = KitProbe.Rows(me);
                string dump = string.Join(" | ", w.Select(r => $"{r.Kind}:{r.Label}={r.Value} [{r.Badge}]"));
                var info = w.Where(r => r.Kind == "info").Select(r => r.Label).ToList();
                Check("Server window Players tab: the count line", info.Any(x => x.StartsWith("7 players, grouped by PC")), Cut(dump, 600));
                Check("Server window Players tab: one PC line per PC with its count",
                    info.Any(x => x.Contains("[host's PC], 3 players")) && info.Any(x => x.Contains($"{_clientKey ?? "DirectIp:"}, 4 players")), string.Join(" | ", info));
                var players = w.Where(r => r.Kind == "submenu").ToList();
                Check("Server window Players tab: one row per player (7)", players.Count == 7, Cut(dump, 600));
                Check("Server window Players tab: badges and guest values",
                    players.Count(r => r.Badge == "Host") == 3 && players.Count(r => r.Badge == "Guest") == 3
                    && players.Count(r => (r.Value ?? "").StartsWith("Guest ")) == 5, Cut(dump, 600));
                yield return Shot("host-server-window-players-7");
            }
            yield return CloseServerWindow(me);

            // The cap filled by split-screen.
            var fourth = new Outcome();
            yield return JoinLocalPlayer(fourth);
            yield return Wait(2f);
            Check($"8 players: the lobby is at its cap of {Cap}", Net.Players.Count == 8, $"{Net.Players.Count}");
            Check("the game closes the lobby at the cap (GameInstance.Assign: count < max)", !hn.IsJoinable(), $"joinable {hn.IsJoinable()}");
            Observe($"9.6: Host Tools' joinable handle at the cap: {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", $"8 of {Cap} players, joins closed");
            yield return Step("count", new StepCall { Arg = "8", Timeout = 30f, ClientLimit = 20f });
            var o = new Outcome();
            yield return DropLocalPlayer(o);
            yield return Wait(2f);
            Check("the host's 4th player drops out", o.Ok, $"{Net.LocalPlayers.Count} local");
            Check("7 in: joins open again with no Host Tools hold left", hn.IsJoinable() && !Edition.HoldsJoinLock(hn),
                $"joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", $"7 of {Cap} players, joins open");
        }

        // ---------------------------------------------------------------- 10. a 4-player job with 7 in the lobby

        private static PlayerControllerEmployment Employment(ModPlayer p) { var pc = Pc(p); return pc ? pc.GetPlayerControllerEmployment() : null; }

        private IEnumerator JobCase()
        {
            var hostP1 = HostPlayer;
            var types = new[] { typeof(BurgerJobDispensor), typeof(NewsRoundJobDispensor), typeof(QuizMasterJobDispensor) };
            var why = new List<string>();
            JobDispensorBehaviour disp = null;
            bool locked = false, found = false;
            foreach (var type in types)
            {
                var d = Edition.FirstDispenser(type);
                if (!d) { why.Add(type.Name + ": not in the scenes"); continue; }
                found = true;
                Info($"job dispenser: {type.Name} '{d.name}' at {d.transform.position}");

                // Gather: everyone out of their seats, the host's player 1 in front, the other six on a ring around that point.
                foreach (var lp in Net.LocalPlayers.ToList()) yield return LeaveSeat(Pc(lp));
                yield return Step("dismiss", new StepCall { Timeout = 60f, ClientLimit = 50f });
                Vector3 at = d.transform.position + d.transform.forward * 3f + Vector3.up * 0.5f;
                var others = Net.Players.Where(p => !p.Equals(hostP1)).ToList();
                var mo = new Outcome();
                yield return MoveRemotePlayer(hostP1, at, Quaternion.LookRotation(-d.transform.forward), mo, 3f, 45f);
                for (int i = 0; i < others.Count; i++)
                {
                    float a = i * Mathf.PI * 2f / Math.Max(1, others.Count);
                    yield return MoveRemotePlayer(others[i], at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 2.5f, Quaternion.identity, mo, 3f, 45f);
                }
                yield return Wait(5f);

                bool allowed = d.IsServerAllowedDispenseJob();
                if (!allowed)
                {
                    Remember("World", "LockTime");
                    Remember("World", "LockedHour");
                    Cmd("lock time 12");
                    locked = true;
                    yield return Wait(3f);
                    allowed = d.IsServerAllowedDispenseJob();
                }
                if (!allowed) { why.Add(type.Name + ": the dispenser doesn't allow a job, at noon either"); continue; }
                disp = d;
                break;
            }
            if (!found) { Check("a 4-player job dispenser is in the island's scenes", false, string.Join("; ", why)); yield break; }
            if (!disp)
            {
                Skip("10. 4-player job", string.Join("; ", why));
                if (locked) Cmd("lock time off");
                yield break;
            }
            Observe($"10.3: dispenser {disp.GetType().Name}; the time lock was {(locked ? "needed" : "not needed")}");

            var from = Pc(hostP1).GetPlayerTransform().position;
            var dist = Net.Players.Select(p => new { p, d = Pc(p) && Pc(p).GetPlayerTransform() ? Vector3.Distance(Pc(p).GetPlayerTransform().position, from) : -1f }).ToList();
            Check("all 7 within 50 m of the host's player 1 (the game's gather radius)", dist.Count == 7 && dist.All(x => x.d >= 0f && x.d <= 50f),
                string.Join(", ", dist.Select(x => $"{x.p.Name} {x.d:F1} m")));
            var cannot = Net.Players.Where(p => Employment(p) == null || !Employment(p).CanWork()).Select(p => p.Name).ToList();
            if (cannot.Count > 0) Observe("10.3: can't work: " + string.Join(", ", cannot));
            int gathered = dist.Count(x => x.d >= 0f && x.d <= 50f && Employment(x.p) != null && Employment(x.p).CanWork());

            int ex0 = ExceptionCount;
            JobMission job = null;
            bool ended = false;
            try
            {
                Edition.StartJob(disp, Pc(hostP1), j => job = j);
                var started = new Outcome();
                yield return Until(() => job != null && job.IsJobStarted(), 20f, started);
                Check($"the job starts with 7 in the lobby ({disp.GetType().Name})", started.Ok, $"{started.Seconds:F1} s; job {(job ? job.name : "none")}");
                if (!started.Ok) yield break;
                yield return Wait(3f);
                var on = Edition.Seq(job.GetControllersOnJob()).ToList();
                Check("the game puts 4 on it, its limit (JobMission.StartJob trims the list)", job.GetMaxPlayers() == 4 && on.Count == Math.Min(4, gathered),
                    $"max {job.GetMaxPlayers()}, on it {on.Count}, gathered {gathered}");
                var onIds = new HashSet<uint>(on.Select(NetId));
                var left = Net.Players.Where(p => !onIds.Contains(p.NetworkId)).ToList();
                Check("the players left out aren't on a job", left.All(p => Employment(p) != null && !Employment(p).IsAlreadyOnAJob()),
                    string.Join(", ", left.Select(p => $"{p.Name} {Employment(p)?.IsAlreadyOnAJob()}")));
                Check("each player on it has it as their active job", on.All(pc => pc && pc.GetPlayerControllerEmployment().GetActiveJob() == job),
                    string.Join(", ", on.Select(pc => pc ? pc.GetPlayerName() : "?")));
                Observe("10.4: on the job: " + string.Join(", ", Net.Players.Where(p => onIds.Contains(p.NetworkId)).Select(p => $"{p.Name} ({(p.IsLocal ? "host" : "client")} PC)"))
                        + "; not on it: " + string.Join(", ", left.Select(p => $"{p.Name} ({(p.IsLocal ? "host" : "client")} PC)")));
                Check("no exception while the job started", ExceptionCount == ex0, ExceptionsSince(ex0));
                yield return Answers("players", $"7 of {Cap} players");
                var state = new StepCall { Timeout = 30f, ClientLimit = 20f };
                yield return Step("job-state", state);
                var mine = Net.Players.Where(p => !p.IsLocal).Select(p => $"{p.NetworkId}:{(onIds.Contains(p.NetworkId) ? 1 : 0)}").OrderBy(x => x).ToList();
                var theirs = (state.Data ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':'))
                    .Where(x => x.Length == 3).Select(x => $"{x[0]}:{x[2]}").OrderBy(x => x).ToList();
                Check("the client sees the same of its players on the job as the host", mine.SequenceEqual(theirs), $"host {string.Join(", ", mine)}; client {state.Data}");
                yield return Shot("host-job-7");

                // 10.5: kick a client guest who is on the job.
                var g = Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId > 0 && onIds.Contains(p.NetworkId));
                if (g == null) Skip("10.5 kick a guest on the job", "no client guest got the job: " + string.Join(", ", on.Select(pc => pc ? pc.GetPlayerName() : "?")));
                else
                {
                    var rows = new List<Row>();
                    yield return ReadPlayers(rows);
                    var row = rows.FirstOrDefault(r => !r.HostPc && r.Guest == g.LocalPlayerId + 1 && r.Name == g.Name);
                    if (row == null) Check($"console 'players' lists the guest {g.Name}", false, Lines(rows));
                    else
                    {
                        uint gid = g.NetworkId;
                        int ex1 = ExceptionCount;
                        Cmd($"kick {row.Number} \"nettest job kick\"");
                        var gone = new Outcome();
                        yield return Until(() => Net.PlayerById(gid) == null, 15f, gone);
                        yield return Wait(3f);
                        Check("the kicked guest leaves; the job carries on with 3",
                            gone.Ok && job && job.IsJobStarted() && !job.HasJobFinished() && job.GetControllersOnJob().Count == 3,
                            $"gone {gone.Ok}; started {(job ? job.IsJobStarted() : false)}, finished {(job ? job.HasJobFinished() : false)}, on it {(job ? job.GetControllersOnJob().Count : -1)}");
                        var texts = ExceptionTextsSince(ex1);
                        Check("no exception with a Host Tools frame", !texts.Any(x => x.Contains("HostTools")), string.Join(" | ", texts.Where(x => x.Contains("HostTools"))));
                        var rest = texts.Where(x => !x.Contains("HostTools")).ToList();
                        if (rest.Count > 0) Observe("10.5: other new exceptions: " + string.Join(" | ", rest));
                        yield return Ensure(4);
                    }
                }

                // 10.6: end.
                if (job) { ended = true; job.ServerJobFailed("nettest: done"); }
                var free = new Outcome();
                yield return Until(() => Net.Players.All(p => Employment(p) != null && !Employment(p).IsAlreadyOnAJob()), 20f, free);
                Check("the job ends and everyone is free", free.Ok,
                    string.Join(", ", Net.Players.Where(p => Employment(p) == null || Employment(p).IsAlreadyOnAJob()).Select(p => p.Name)));
                yield return Wait(2f);
                foreach (var lp in Net.LocalPlayers.ToList())
                {
                    var pc = Pc(lp);
                    if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) { yield return PromptReady(pc); yield return ClickPrompt(pc, 0); }
                }
                yield return Step("dismiss", new StepCall { Timeout = 60f, ClientLimit = 50f });
            }
            finally
            {
                if (!ended && job && job.IsJobStarted() && !job.HasJobFinished())
                {
                    try { job.ServerJobFailed("nettest: stopped early"); }
                    catch (Exception e) { Info("10 cleanup: ending the job failed: " + e.GetBaseException().Message); }
                }
                if (locked) Cmd("lock time off");
            }
        }

        // ---------------------------------------------------------------- 11. phone box with guests

        private IEnumerator GuestPhoneBoxCase()
        {
            Remember("Rules", "PhoneBoxCooldown");
            Cmd($"config {ModGuid} Rules.PhoneBoxCooldown {Cooldown}");
            yield return Frames(3);

            // 11.1: a client split-screen guest's own request.
            var who = new StepCall { Arg = "1", Timeout = 30f, ClientLimit = 20f };
            yield return Step("who-local", who);
            uint.TryParse(who.Data ?? "", out uint gid);
            if (Net.PlayerById(gid) == null) { Check("the client names its split-screen guest", false, who.Data ?? who.Detail); yield break; }
            var run = new BoxRun();
            yield return FirstBoxRequest(run, gid, 1);
            if (!run.Ok) yield break;
            yield return Step("phonebox-again", new StepCall { Arg = $"{run.BoxId}|{run.VehId}|1", Timeout = 120f, ClientLimit = 100f });

            // 11.2: the host's own guest doesn't wait.
            var box = FindBox(run.BoxId);
            if (!box || Net.LocalPlayers.Count < 2) { Check("the phone box and the host's guest", false, $"{Net.LocalPlayers.Count} local players"); yield break; }
            var hg = HostLocal(1);
            var hgPc = Pc(hg);
            var act = box.GetActionEnterExitInteract();
            yield return LeaveSeat(hgPc);
            Vector3 bp = box.transform.position;
            Vector3 away = run.Spawn.HasValue ? bp - run.Spawn.Value : box.transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
            away.Normalize();
            var moved = new Outcome();
            yield return MoveRemotePlayer(hg, bp + away * 2.5f + Vector3.up * 0.5f, Quaternion.LookRotation(-away), moved, 3f, 20f);
            yield return Wait(2f);
            float t = Now;
            var ids = new uint[2];
            for (int i = 0; i < 2; i++)
            {
                yield return LeaveSeat(hgPc);
                act.RequestEnter(hgPc);
                var seated = new Outcome();
                yield return Until(() => act.GetDriverController() == hgPc, 10f, seated);
                if (!seated.Ok) { Check("the host's guest enters the phone box", false, $"request {i + 1}"); yield break; }
                yield return Wait(1.5f);
                var unlocked = box.GetUnlockedVehicles(hgPc);
                var v = unlocked != null && unlocked.Count > 0 ? unlocked[0] : AnyVehicle(box);
                if (v == null) { Check("there's a vehicle to ask for", false); yield break; }
                box.ClientSpawnVehicle(v, hgPc);
                PlayerVehicle got = null;
                yield return Until(() => (got = VehicleOf(hgPc)) != null, 20f);
                ids[i] = got && got.networkObject != null ? got.networkObject.GetNetworkID() : 0u;
            }
            Check("the host's own players don't wait (staff): two vehicles in a row", ids[0] != 0 && ids[1] != 0 && ids[0] != ids[1], $"{ids[0]}, {ids[1]}");
            yield return Wait(2f);
            Check("and no wait banner on the host", BannerAt(x => x.StartsWith(WaitBanner, StringComparison.Ordinal), t) < 0f, BannersSince(t));

            // 11.3: a request for another PC's player.
            yield return LeaveSeat(hgPc);
            yield return MoveRemotePlayer(hg, bp + away * 2.5f + Vector3.up * 0.5f, Quaternion.LookRotation(-away), moved, 3f, 20f);
            act.RequestEnter(hgPc);
            var again = new Outcome();
            yield return Until(() => act.GetDriverController() == hgPc, 10f, again);
            if (!again.Ok) { Check("the host's guest is back in the phone box", false); yield break; }
            yield return Wait(1.5f);
            var mark = DateTime.UtcNow.AddSeconds(-1);
            yield return Step("box-foreign", new StepCall { Arg = $"{run.BoxId}|{NetId(hgPc)}", Timeout = 30f, ClientLimit = 20f });
            yield return Wait(6f);
            Check("Host Tools refuses a vehicle asked for another PC's player: no vehicle, the player still seated",
                VehicleOf(hgPc) == null && act.GetDriverController() == hgPc, $"in a vehicle {VehicleOf(hgPc) != null}, driver {act.GetDriverController() == hgPc}");
            var audit = HostSide.AuditSince(mark);
            Check("the audit log has 'phone box refused' with the client's ID",
                audit.Any(a => a.Action == "phone box refused" && _clientKey != null && HasClient(a.Target)), string.Join(" | ", audit));
            yield return LeaveSeat(hgPc);
        }

        // ---------------------------------------------------------------- 12. kicks and rejoins in a big lobby

        private readonly HashSet<string> _refusedKickLines = new HashSet<string>();

        private IEnumerator BigKickCase()
        {
            var mark12 = DateTime.UtcNow.AddSeconds(-1);
            yield return WindowKickGuest(mark12);
            yield return SelfDrop();
            yield return ClosedAndLoweredGuests();

            // 12.4: kicking a player on the host's own PC is refused.
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var own = rows.FirstOrDefault(r => r.HostPc && r.Guest > 0);
            if (own == null) Check("console 'players' lists a guest on the host's PC", false, Lines(rows));
            else
            {
                var mark = DateTime.UtcNow.AddSeconds(-1);
                yield return Answers($"kick {own.Number} \"x\"", "That's a player on your PC");
                var audit = HostSide.AuditSince(mark);
                var refused = audit.Where(a => a.Action == "cmd kick" && a.Reason.StartsWith("Refused")).ToList();
                foreach (var a in refused) _refusedKickLines.Add(a.ToString());
                Check("the refused kick is audited as a command", refused.Count > 0, string.Join(" | ", audit));
                Check("and the host's guest is still here", Net.LocalPlayers.Count == 3, $"{Net.LocalPlayers.Count}");
            }

            // 12.5: kick on the client's player 1 takes the whole PC (D88).
            yield return KickCase(true);

            // 12.6: audit hygiene over the whole run so far.
            var run = HostSide.AuditSince(_runMark);
            Check("Host Tools' own kicks aren't logged again as another mod's", !run.Any(a => a.Actor.EndsWith(" (mod)")),
                string.Join(" | ", run.Where(a => a.Actor.EndsWith(" (mod)"))));
            var cmd = run.Where(a => a.Action.StartsWith("cmd kick")).ToList();
            // 12.1's duplicate kick hits a guest already leaving: no action line, so the command audit writes its one "cmd kick ... Ran" line.
            var stray = cmd.Where(a => !_refusedKickLines.Contains(a.ToString())).ToList();
            Check("successful kicks write only their action line (besides 12.4's refusal and 12.1's one duplicate)",
                stray.Count <= 1 && stray.All(a => a.Action == "cmd kick" && a.Reason.StartsWith("Ran") && a.Reason.Contains("duplicate")),
                string.Join(" | ", cmd));
            yield return DropJoinedPlayers();
            yield return Wait(2f);
            Check("host: back to 1 local player before the ban case", Net.LocalPlayers.Count == 1, $"{Net.LocalPlayers.Count}");
        }

        // 12.1: the Server window kicks one client guest with a message, and the guest comes straight back.
        private IEnumerator WindowKickGuest(DateTime mark12)
        {
            var t = Net.Players.Where(p => !p.IsLocal && p.LocalPlayerId > 0 && UniqueName(p)).OrderByDescending(p => p.LocalPlayerId).FirstOrDefault();
            if (t == null) { Skip("12.1 the window kick", "no remote guest with a unique name: " + string.Join(", ", Net.Players.Select(p => p.Name))); yield break; }
            string name = t.Name;
            uint tId = t.NetworkId;
            int guestNo = t.LocalPlayerId + 1;
            string pcNames = string.Join(", ", Net.Players.Where(p => !p.IsLocal && p.ConnectionId == t.ConnectionId).OrderBy(p => p.LocalPlayerId).Select(p => p.Name));
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var row = rows.FirstOrDefault(r => !r.HostPc && r.Name == name);
            if (row == null) { Check($"console 'players' lists the guest {name}", false, Lines(rows)); yield break; }

            const string msg = "Host Tools test: window kick";
            var me = HostPlayer;
            var open = new Outcome();
            yield return OpenServerWindowPlayers(me, open);
            if (!open.Ok) { yield return CloseServerWindow(me); yield break; }
            KitProbe.Press(me, name);
            yield return Frames(3);
            var labels = KitProbe.Rows(me).Select(r => r.Label).ToList();
            Check("the guest's page offers both scopes (D88)", labels.Contains($"Kick (only {name})") && labels.Contains($"Kick whole PC ({pcNames})"), string.Join(" | ", labels));
            string typedReason = KitProbe.Type(me, "Reason", "nettest window kick");
            string typedMsg = KitProbe.Type(me, "Message to them", msg);
            Info($"typed the reason ({typedReason ?? "ok"}) and the message ({typedMsg ?? "ok"})");
            yield return Frames(3);

            int ev = _events.Count, from = -1, phase = 0, countAtGone = -1;
            float sent = -1f, pressedAt = -1f, askedAt = -1f, kickAt = -1f, goneAt = -1f, kickGame = 0f, goneGame = 0f;
            bool pressed = false;
            string rowsAtPress = null;
            var call = new StepCall
            {
                Arg = $"{tId}|{msg}", Timeout = 240f, ClientLimit = 220f,
                WhileWaiting = () =>
                {
                    if (sent < 0f) sent = Now;
                    if (phase == 0 && Now - sent >= 2f)
                    {
                        phase = 1;
                        pressed = KitProbe.Press(me, $"Kick (only {name})");
                        pressedAt = Now;
                        rowsAtPress = string.Join(" | ", KitProbe.Rows(me).Select(r => r.Label));
                    }
                    else if (phase == 1)
                    {
                        // In a player's window the Confirm is the game's own prompt in that player's view (ModNotify.Prompt), not the
                        // window's Yes / Cancel; its buttons are off for 0.3 s of game time, and a click before that closes it unanswered.
                        var p = BasicPrompt(Pc(me));
                        if (p && p.IsShowing())
                        {
                            if (askedAt < 0f) askedAt = Now;
                            else
                            {
                                var buttons = p.GetComponentsInChildren<Button>(false);
                                if (buttons.Length > 0 && buttons[0].interactable && Now - askedAt >= 0.4f) { buttons[0].onClick.Invoke(); kickAt = Now; kickGame = GameNow; phase = 2; }
                                else if (Now - askedAt > 20f) phase = 4;   // never became pressable
                            }
                        }
                        else if (Now - pressedAt > 10f) phase = 4;   // no question came up
                    }
                    else if (phase == 2) { phase = 3; from = Console.Count; Cmd("players"); }
                    else if (phase == 3) { phase = 4; if (kickAt >= 0f) Cmd($"kick {row.Number} \"duplicate\""); }
                    if (kickAt >= 0f && goneAt < 0f && Net.PlayerById(tId) == null) { goneAt = Now; goneGame = GameNow; countAtGone = Net.Players.Count; }
                },
            };
            yield return Step("guest-kicked", call);
            yield return CloseServerWindow(me);
            float took = goneAt >= 0f ? goneAt - kickAt : -1f, tookGame = goneGame - kickGame;
            Check("the window's Kick (only X) works", pressed && kickAt > 0f && goneAt > 0f && tookGame <= 15f,
                $"pressed {pressed}, asked {askedAt >= 0f}, answered {kickAt >= 0f}, gone after {took:F1} s; rows {Cut(rowsAtPress, 500)}");
            Check("only the guest leaves, 3.5-8 s after the kick; the other 6 stay", took >= 3.5f && tookGame <= 8f && countAtGone == 6,
                $"{Took(took, tookGame)}, {countAtGone} players when it left");
            string said = from >= 0 ? Said(from) : "";
            Check("console 'players' marks the guest [being kicked] during the wait", said.Contains($"{name}  [guest {guestNo}]  [being kicked]"), Cut(said, 500));
            var audit = HostSide.AuditSince(mark12);
            var kicks = audit.Where(a => a.Action == "kick player" && a.Target.Contains(name)).ToList();
            Check("a second kick during the wait adds no second line or event", kicks.Count == 1 && _events.Skip(ev).Count(e => e.StartsWith("kicked|")) == 1,
                $"{string.Join(" | ", audit)}; events {string.Join(" | ", _events.Skip(ev))}");
            Check("the audit line names the host's player, not the console", kicks.Count > 0 && kicks[0].Actor == me.Name, kicks.Count > 0 ? kicks[0].Actor : "no line");
            Check("the host doesn't show the message", BannerAt(msg, 0f) < 0f, BannersSince(kickAt - 1f));
            yield return Wait(3f);
            yield return RefreshClientPlayers();
            int f2 = Console.Count;
            yield return ReadPlayers(rows);
            Check("7 again; 'players' lists the rejoined guest with a guest mark and no [being kicked]",
                Net.Players.Count == 7 && rows.Count(r => !r.HostPc && r.Guest > 0) == 3 && !Said(f2).Contains("[being kicked]"), Lines(rows));
        }

        // 12.2: the guest's own drop-out, and an immediate rejoin.
        private IEnumerator SelfDrop()
        {
            var mark = DateTime.UtcNow.AddSeconds(-1);
            var call = new StepCall { Timeout = 180f, ClientLimit = 170f };
            yield return Step("self-drop", call);
            Observe("12.2: the guest's own drop-out and rejoin: " + (call.Data ?? call.Detail));
            yield return Wait(3f);
            Check("7 players after the guest's own drop-out and rejoin", Net.Players.Count == 7, $"{Net.Players.Count}");
            var audit = HostSide.AuditSince(mark);
            Check("a drop-out isn't a kick: no kick line", !audit.Any(a => a.Action.StartsWith("kick")), string.Join(" | ", audit));
        }

        private static int ServerNumber(HawkNetworkManager hn) => hn.GetServerInformation().maxPlayers;

        private IEnumerator ClientNumber(string what, int want)
        {
            var call = new StepCall { Timeout = 30f, ClientLimit = 20f };
            yield return Step("info", call);
            Check(what, call.Data == want.ToString(), $"the client's number {call.Data ?? call.Detail}, expected {want}");
        }

        // 12.3: a split-screen guest from a PC already in, while joins are closed or over a lowered cap, is refused; a raised cap lets it in.
        private IEnumerator ClosedAndLoweredGuests()
        {
            var hn = HawkNetworkManager.DefaultInstance;
            var mark123 = DateTime.UtcNow.AddSeconds(-1);
            var me = HostPlayer;
            Remember("Server", "MaxPlayers");

            bool done = false;
            try
            {
                yield return Step("drop-one", new StepCall { Timeout = 90f, ClientLimit = 80f });
                yield return Wait(3f);
                yield return OpenServerPage(me);
                yield return MoveCloseJoins(me, 1);
                Check("closed: not joinable", !hn.IsJoinable(), $"joinable {hn.IsJoinable()}");
                Check("closed: the game's split-screen number is the player count on the host", ServerNumber(hn) == 6, $"{ServerNumber(hn)}");
                yield return ClientNumber("closed: and on the client", 6);

                // 12.3a
                var a = new StepCall { Arg = "20", Timeout = 90f, ClientLimit = 80f };
                yield return Step("try-guest", a);
                string da = a.Data ?? "";
                Check("a guest from a PC already in is refused while joins are closed", da.StartsWith("refused"), da);
                Check("the refused PC gets the closed banner", da.Contains("banner +"), da);
                yield return Wait(3f);
                Check("still 6 players", Net.Players.Count == 6, $"{Net.Players.Count}");
                var refusedA = HostSide.AuditSince(mark123).Where(x => x.Action == "guest refused").ToList();
                Check("the refusal is audited once", refusedA.Count == 1 && refusedA[0].Reason == "joins closed", string.Join(" | ", refusedA));
                if (da.StartsWith("joined")) yield return Step("drop-one", new StepCall { Timeout = 90f, ClientLimit = 80f });

                yield return MoveCloseJoins(me, -1);
                Check("open: the number is back to the cap", ServerNumber(hn) == Cap, $"{ServerNumber(hn)}");
                yield return ClientNumber("open: and on the client", Cap);
                if (Edition.HoldsJoinLock(hn)) { Info("12.3: joins are still closed; opening them directly so the next checks stand on their own"); HostSide.OpenJoins(); }
                ModMenu.Close(me);
                yield return WaitFor(() => !ModMenu.IsOpen(me), 4f);

                // 12.3b
                Cmd($"config {ModGuid} Server.MaxPlayers 6");
                yield return Wait(2f);
                Check("the lobby closes at the lowered cap", !hn.IsJoinable(), $"joinable {hn.IsJoinable()}");
                Check("the number is 6 on the host", ServerNumber(hn) == 6, $"{ServerNumber(hn)}");
                yield return ClientNumber("lowered: 6 on the client", 6);
                var b = new StepCall { Arg = "20", Timeout = 90f, ClientLimit = 80f };
                yield return Step("try-guest", b);
                string db = b.Data ?? "";
                Check("a guest over a lowered cap is refused", db.StartsWith("refused"), db);
                Check("the refused PC gets the full banner", db.Contains("banner +"), db);
                yield return Wait(3f);
                var refusedB = HostSide.AuditSince(mark123).Where(x => x.Action == "guest refused").ToList();
                Check("6 players, one more 'guest refused' line", Net.Players.Count == 6 && refusedB.Count == 2 && refusedB.Count(x => x.Reason == "full (6 of 6)") == 1,
                    $"{Net.Players.Count} players; {string.Join(" | ", refusedB)}");
                if (db.StartsWith("joined")) yield return Step("drop-one", new StepCall { Timeout = 90f, ClientLimit = 80f });

                // 12.3c: the raise.
                Cmd($"config {ModGuid} Server.MaxPlayers 7");
                yield return Wait(2f);
                Check("raised to 7: the number is 7 on the host", ServerNumber(hn) == 7, $"{ServerNumber(hn)}");
                var c = new StepCall { Arg = "20", Timeout = 90f, ClientLimit = 80f };
                yield return Step("try-guest", c);
                yield return Wait(3f);
                Check("a raised cap lets a guest in", (c.Data ?? "").StartsWith("joined") && Net.Players.Count == 7, $"{c.Data}; {Net.Players.Count} players");
                Cmd($"config {ModGuid} Server.MaxPlayers 10");
                yield return Wait(2f);
                Check("a raise above the start cap reaches the host", ServerNumber(hn) == 10 && hn.GetMaxPlayerCount() == 10,
                    $"number {ServerNumber(hn)}, cap {hn.GetMaxPlayerCount()}");
                yield return ClientNumber("a raise above the start cap reaches the client", 10);
                Cmd($"config {ModGuid} Server.MaxPlayers {Cap}");
                yield return Wait(2f);
                Check("joinable again", hn.IsJoinable(), $"joinable {hn.IsJoinable()}");
                Check($"the number is {Cap} again", ServerNumber(hn) == Cap, $"{ServerNumber(hn)}");
                int ruleFails = HostSide.CaughtFailures("split-screen join rule"), numberFails = HostSide.CaughtFailures("split-screen number");
                Check("Host Tools' split-screen join code ran without a caught failure", ruleFails == 0 && numberFails == 0,
                    $"split-screen join rule {ruleFails}, split-screen number {numberFails}");

                yield return Ensure(4);
                yield return Wait(3f);
                Check("7 players", Net.Players.Count == 7, $"{Net.Players.Count}");
                done = true;
            }
            finally
            {
                if (!done)   // stopped early: don't hand case 6 a closed or lowered lobby
                {
                    try { HostSide.OpenJoins(); } catch (Exception e) { Info("12.3 cleanup: opening joins failed: " + e.GetBaseException().Message); }
                    Cmd($"config {ModGuid} Server.MaxPlayers {Cap}");
                    if (ModMenu.IsOpen(me)) ModMenu.Close(me);
                }
            }
        }

        private static int RemoteCount() => Net.Players.Count(p => !p.IsLocal);

        // ---------------------------------------------------------------- 1. cap and joins

        private IEnumerator CapAndJoins()
        {
            var hn = HawkNetworkManager.DefaultInstance;
            yield return Step("guests", new StepCall { Arg = "3", Timeout = 240f, ClientLimit = 220f });
            yield return Wait(3f);
            yield return RefreshClientPlayers();
            int all = Net.Players.Count, remote = RemoteCount(), guests = Net.Players.Count(p => !p.IsLocal && p.LocalPlayerId > 0);
            Check("5 players over 2 PCs: the host's, and the client's first player with 3 split-screen guests", all == 5 && remote == 4 && guests == 3,
                $"{all} players, {remote} remote, {guests} remote guests");
            Check($"cap {Cap} with 5 in: joinable, no Host Tools hold", hn.GetMaxPlayerCount() == Cap && hn.IsJoinable() && !Edition.HoldsJoinLock(hn),
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", $"5 of {Cap} players, joins open");

            // Close joins is the Server menu's row: the console has no command for it.
            var me = HostPlayer;
            yield return OpenServerPage(me);
            var mark = DateTime.UtcNow.AddSeconds(-1);
            yield return MoveCloseJoins(me, 1);
            Check("Close joins: the host isn't joinable, Host Tools' hold is in", !hn.IsJoinable() && Edition.HoldsJoinLock(hn),
                $"joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", "joins closed");
            yield return MoveCloseJoins(me, -1);
            Check("open again: joinable, the hold is out", hn.IsJoinable() && !Edition.HoldsJoinLock(hn), $"joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            var audit = HostSide.AuditSince(mark);
            Check("closing and opening are in the audit log", audit.Any(a => a.Action == "close joins") && audit.Any(a => a.Action == "open joins"),
                string.Join(" | ", audit));
            ModMenu.Close(me);
            yield return WaitFor(() => !ModMenu.IsOpen(me), 4f);

            // The console's way to close the lobby: max players down to the player count. Back up opens it.
            Remember("Server", "MaxPlayers");
            Cmd($"config {ModGuid} Server.MaxPlayers 5");
            yield return Wait(2f);
            Check("console 'config ... Server.MaxPlayers 5' with 5 in: the cap follows and the lobby closes (Host Tools' hold)",
                hn.GetMaxPlayerCount() == 5 && !hn.IsJoinable() && Edition.HoldsJoinLock(hn),
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
            yield return Answers("players", "5 of 5 players, joins closed");
            Cmd($"config {ModGuid} Server.MaxPlayers {Cap}");
            yield return Wait(2f);
            Check($"and back to {Cap}: joinable again", hn.GetMaxPlayerCount() == Cap && hn.IsJoinable() && !Edition.HoldsJoinLock(hn),
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our hold {Edition.HoldsJoinLock(hn)}");
        }

        // ---------------------------------------------------------------- 2. roster

        private sealed class Row
        {
            public int Number, Guest;
            public string Name, Id;
            public bool HostPc;
            public override string ToString() => $"{Number}. {Name} {Id}{(HostPc ? " [host's PC]" : "")}{(Guest > 0 ? $" [guest {Guest}]" : "")}";
        }

        // Commands.Players groups by PC:
        //   "  PC 2: DirectIp:10.0.0.5, 4 players"  /  "  PC 1: no platform ID [host's PC], 1 player"
        //   "    3. Developer_1  [guest 2]"
        private static readonly Regex PcLine = new Regex(@"^\s*PC\s+\d+:\s(.*?)(\s\[host's PC\])?,\s(\d+)\splayers?\s*$");
        private static readonly Regex RowLine = new Regex(@"^\s+(\d+)\.\s(.*?)((?:\s\s\[[^\]]*\])*)\s*$");

        private int _lastGroups;
        private readonly List<string> _lastHeaders = new List<string>();

        private IEnumerator ReadPlayers(List<Row> rows)
        {
            rows.Clear();
            _lastHeaders.Clear();
            int from = Console.Count;
            Cmd("players");
            yield return Frames(3);
            string id = null; bool hostPc = false; int declared = 0, seen = 0;
            foreach (var line in Said(from).Split('\n'))
            {
                var h = PcLine.Match(line);
                if (h.Success)
                {
                    if (id != null && seen != declared) _lastHeaders.Add($"count mismatch: {declared} declared, {seen} listed");
                    id = h.Groups[1].Value; hostPc = h.Groups[2].Success; declared = int.Parse(h.Groups[3].Value); seen = 0;
                    _lastHeaders.Add(line.Trim());
                    continue;
                }
                var m = RowLine.Match(line);
                if (!m.Success || id == null) continue;
                var g = Regex.Match(m.Groups[3].Value, @"\[guest (\d+)\]");
                seen++;
                rows.Add(new Row
                {
                    Number = int.Parse(m.Groups[1].Value), Name = m.Groups[2].Value, Id = id, HostPc = hostPc, Guest = g.Success ? int.Parse(g.Groups[1].Value) : 0,
                });
            }
            if (id != null && seen != declared) _lastHeaders.Add($"count mismatch: {declared} declared, {seen} listed");
            _lastGroups = _lastHeaders.Count(x => x.StartsWith("PC "));
        }

        private static string Lines(List<Row> rows) => string.Join(" | ", rows);

        private Row ClientFirst(List<Row> rows) =>
            rows.FirstOrDefault(r => !r.HostPc && r.Guest == 0 && (_clientKey == null || SameKey(r.Id, _clientKey)));

        private IEnumerator RosterCase()
        {
            var who = new StepCall { Timeout = 30f, ClientLimit = 20f };
            yield return Step("whoami", who);
            var ips = (who.Data ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var remote = rows.Where(r => !r.HostPc).ToList();
            Check("console 'players' lists all 5, one of them the host's PC", rows.Count == 5 && rows.Count(r => r.HostPc) == 1, Lines(rows));
            Check("console 'players' groups them in 2 PCs, each header with its player count (host's PC 1, the client's 4)",
                _lastGroups == 2 && !_lastHeaders.Any(x => x.StartsWith("count mismatch")) && _lastHeaders.Count(x => x.EndsWith(", 1 player")) == 1 && _lastHeaders.Count(x => x.EndsWith(", 4 players")) == 1,
                string.Join(" | ", _lastHeaders));
            var ids = remote.Select(r => r.Id).Distinct().ToList();
            if (NetOverEos)
                Check("the client's 4 players share one platform ID, the client's own (its Epic ID as it reads it itself)",
                    remote.Count == 4 && ids.Count == 1 && _clientKey != null && SameKey(ids[0], _clientKey), $"{Lines(rows)}; own {(_clientKey == null ? "unknown" : "known")}");
            else
                Check("the client's 4 players share one platform ID, a DirectIp one", remote.Count == 4 && ids.Count == 1 && ids[0].StartsWith("DirectIp:"), Lines(rows));
            string ip = !NetOverEos && ids.Count == 1 && ids[0].StartsWith("DirectIp:") ? ids[0].Substring("DirectIp:".Length) : null;
            if (!NetOverEos)
            {
                if (ips.Count > 0) Check("that ID is the client's own IP address", ip != null && ips.Contains(ip), $"ID {ip ?? "none"}; the client has {string.Join(", ", ips)}");
                else Skip("that ID is the client's own IP address", "the client couldn't list its addresses");
            }
            var marks = remote.Where(r => r.Guest > 0).Select(r => r.Guest).OrderBy(x => x).ToList();
            Check("the client's 3 split-screen guests are marked guest 2, 3 and 4; its first player isn't",
                marks.SequenceEqual(new[] { 2, 3, 4 }) && remote.Count(r => r.Guest == 0) == 1, Lines(rows));
            var gameGuests = Net.Players.Where(p => !p.IsLocal && p.LocalPlayerId > 0).Select(p => p.Name).OrderBy(n => n).ToList();
            var listed = remote.Where(r => r.Guest > 0).Select(r => r.Name).OrderBy(n => n).ToList();
            Check("the guest marks sit on the game's remote guests", listed.SequenceEqual(gameGuests), $"listed {string.Join(", ", listed)}; game {string.Join(", ", gameGuests)}");
            if (ip != null) _clientKey = ids[0];
            var mine = HostPlayer;
            string hostKey = mine == null ? "" : ModPlatformId.From(mine.Platform, mine.PlatformId).Key;
            Check("the host's PC header shows the host's own ID", hostKey.Length > 0 && _lastHeaders.Any(h => h.StartsWith($"PC 1: {hostKey} [host's PC]", StringComparison.OrdinalIgnoreCase)),
                string.Join(" | ", _lastHeaders.Select(h => h.Contains("[host's PC]") ? h : "(other PC)")));
        }

        // ---------------------------------------------------------------- 3a. kick one remote guest (player only)

        // `kick <guest> reason --say message` takes only that guest: the message shows on the guest's PC, the drop follows 4 s
        // later, the PC's other players stay and the guest can join again.
        private IEnumerator DropGuestCase()
        {
            var guest = Net.Players.Where(p => !p.IsLocal && p.LocalPlayerId > 0).OrderByDescending(p => p.LocalPlayerId).FirstOrDefault();
            if (guest == null) { Check("a remote split-screen guest to kick", false); yield break; }
            string name = guest.Name;
            uint gid = guest.NetworkId;
            int before = RemoteCount();
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var row = rows.FirstOrDefault(r => r.Guest > 0 && r.Name == name);
            if (row == null) { Check($"console 'players' lists the guest {name}", false, Lines(rows)); yield break; }
            const string reason = "nettest guest reason", msg = "Host Tools test: guest please step out";
            int ev = _events.Count, from = Console.Count;
            var mark = DateTime.UtcNow.AddSeconds(-1);
            float kickAt = Now;
            Cmd($"kick {row.Number} \"{reason}\" --say \"{msg}\"");
            yield return Frames(3);
            string said = Said(from);
            Check("console 'kick <guest> reason --say message' names the guest and who leaves", said.Contains("only") && said.Contains(name) && said.Contains("after the message"), Cut(said, 300));
            var gone = new Outcome();
            yield return Until(() => Net.PlayerById(gid) == null, 20f, gone);
            Check($"only {name} leaves, about 4 s later; the client's other 3 players stay",
                gone.Ok && RemoteCount() == before - 1 && Now - kickAt >= 3.5f, $"remote {before} -> {RemoteCount()} after {Now - kickAt:F1} s");
            Check("the host doesn't show the message: it goes to that PC only", BannerAt(msg, 0f) < 0f, BannersSince(kickAt - 1f));
            var audit = HostSide.AuditSince(mark);
            Check("the audit log has 'kick player' with the guest, the reason and the client's ID",
                audit.Any(a => a.Action == "kick player" && a.Target.Contains(name) && a.Reason == reason && HasClient(a.Target)), string.Join(" | ", audit));
            Check("Api.PlayerKicked fires for the guest", _events.Skip(ev).Any(e => e.StartsWith("kicked|") && e.Contains("|" + reason + "|")), string.Join(" | ", _events.Skip(ev)));
            yield return Wait(2f);
            yield return Step("after-drop", new StepCall { Arg = (before - 1) + "|" + msg, Timeout = 150f, ClientLimit = 130f });
            yield return Wait(3f);
            Check("the guest joined again: 5 players", Net.Players.Count == 5, $"{Net.Players.Count}");
            yield return RefreshClientPlayers();
        }

        // Game Pass can't drop one split-screen guest yet (toolkit T1): the kick says so and the guest stays. With T1 this goes back to
        // DropGuestCase.
        private IEnumerator GuestKickUnavailableCase()
        {
            var guest = Net.Players.Where(p => !p.IsLocal && p.LocalPlayerId > 0).OrderByDescending(p => p.LocalPlayerId).FirstOrDefault();
            if (guest == null) { Check("a remote split-screen guest to kick", false); yield break; }
            uint gid = guest.NetworkId;
            int before = RemoteCount();
            string r = HostSide.KickGuest(guest, "nettest guest reason");
            Check("kicking only that guest answers Unavailable", r == "Unavailable", r);
            yield return Wait(8f);
            Check("and the guest is still in the roster", Net.PlayerById(gid) != null && RemoteCount() == before, $"remote {before} -> {RemoteCount()}");
        }

        private static List<string> MenuLabels(ModPlayer p) => KitProbe.Rows(p).Where(r => r.Kind != "back").Select(r => r.Label).ToList();

        // ---------------------------------------------------------------- 3b. kick with a message

        // 3b: kickpc. 12.5 (viaKick): kick on the client's player 1, which takes the whole PC just the same (D88).
        private IEnumerator KickCase(bool viaKick)
        {
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null) { Check("console 'players' lists the client's first player", false, Lines(rows)); yield break; }
            var clientNames = rows.Where(r => !r.HostPc).Select(r => r.Name).ToList();
            const string reason = "nettest kick reason", msg = "Host Tools test: please step out for a moment";
            int ev = _events.Count, from = Console.Count;
            var mark = DateTime.UtcNow.AddSeconds(-1);
            float sent = -1f, kickAt = -1f, goneAt = -1f, kickGame = 0f, goneGame = 0f;
            var call = new StepCall
            {
                Arg = msg, Timeout = 480f, ClientLimit = 450f,
                WhileWaiting = () =>
                {
                    if (sent < 0f) sent = Now;
                    if (kickAt < 0f && Now - sent >= 2f) { kickAt = Now; kickGame = GameNow; Cmd($"{(viaKick ? "kick" : "kickpc")} {first.Number} \"{reason}\" --say \"{msg}\""); }
                    if (kickAt >= 0f && goneAt < 0f && RemotePlayer == null) { goneAt = Now; goneGame = GameNow; }
                },
            };
            yield return Step("kicked", call);
            string said = Said(from);
            if (viaKick)
                Check("console 'kick <client's player 1> reason --say message' takes the whole PC and names all 4",
                    said.Contains("Kicked the whole PC") && said.Contains("after the message") && said.Contains("can't leave alone, so the whole PC goes")
                    && clientNames.Count == 4 && clientNames.All(said.Contains), $"{string.Join(", ", clientNames)}; {Cut(said, 400)}");
            else Check("console 'kickpc <client's player 1> reason --say message' names the whole PC and who leaves", said.Contains("whole PC") && said.Contains("after the message"), Cut(said, 300));
            Check("the client's PC leaves about 4 s after the kick, not at once (the message goes first)",
                kickAt > 0f && goneAt > 0f && goneAt - kickAt >= 3.5f && goneGame - kickGame <= 12f, goneAt > 0f ? Took(goneAt - kickAt, goneGame - kickGame) : "never left");
            Check("the host doesn't show the message: it goes to that PC only", BannerAt(msg, 0f) < 0f, BannersSince(kickAt > 0f ? kickAt - 1f : 0f));
            var audit = HostSide.AuditSince(mark);
            var k = audit.FirstOrDefault(a => a.Action == "kick pc");
            Check("the audit log has the kick, its reason and the client's ID", k != null && k.Reason == reason && HasClient(k.Target) && (!viaKick || k.Target.Contains("(whole PC leaves)")),
                string.Join(" | ", audit));
            Check("Api.PlayerKicked fires with the reason", _events.Skip(ev).Any(e => e.StartsWith("kicked|") && e.Contains("|" + reason + "|")), string.Join(" | ", _events.Skip(ev)));
            var back = new Outcome();
            yield return Until(() => RemotePlayer?.Peer != null, 60f, back);
            Check("the client is back in after the kick", back.Ok && call.Answered, call.Error ?? "");
            yield return RefreshClientPlayers();
        }

        // ---------------------------------------------------------------- 4. phone box

        private IEnumerator PhoneBoxCase()
        {
            Remember("Rules", "PhoneBoxCooldown");
            Cmd($"config {ModGuid} Rules.PhoneBoxCooldown {Cooldown}");
            yield return Frames(3);
            Check($"console sets the phone-box wait to {Cooldown} s", Setting<int>("Rules", "PhoneBoxCooldown") == Cooldown, $"{Setting<int>("Rules", "PhoneBoxCooldown")}");
            var run = new BoxRun();
            yield return FirstBoxRequest(run);
            if (!run.Ok) yield break;
            uint boxId = run.BoxId, vehId = run.VehId;
            var spawn = run.Spawn;

            var again = new StepCall { Arg = $"{boxId}|{vehId}", Timeout = 120f, ClientLimit = 100f };
            yield return Step("phonebox-again", again);
            var still = vehId != 0 ? FindVehicle(vehId) : null;
            Check("host: no second vehicle: the first is still there (a spawn deletes vehicles at the spawn point)", still != null,
                $"vehicle {vehId}; {(spawn.HasValue ? VehiclesNear(spawn.Value, 5f) + " vehicles within 5 m of the spawn point" : "")}");
        }

        private sealed class BoxRun
        {
            public bool Ok;
            public uint BoxId, VehId;
            public Vector3? Spawn;
        }

        /// <summary>The client walks to its nearest phone box and takes a vehicle there: its wait starts. Cases 4 and 8.</summary>
        /// <param name="movePlayerNetId">The client player to walk to the box; 0: its first player.</param>
        /// <param name="clientIndex">That player's local index on the client.</param>
        private IEnumerator FirstBoxRequest(BoxRun run, uint movePlayerNetId = 0, int clientIndex = 0)
        {
            var find = new StepCall { Timeout = 30f, ClientLimit = 20f };
            yield return Step("phonebox-find", find);
            if (!uint.TryParse((find.Data ?? "").Split('|')[0], out uint boxId)) { Check("the client names its nearest phone box", false, find.Data ?? find.Detail); yield break; }
            var box = FindBox(boxId);
            Check("the host has that phone box too", box != null, $"network id {boxId}");
            if (!box) yield break;
            var spawn = SpawnPoint(box);
            var p1 = movePlayerNetId != 0 ? Net.PlayerById(movePlayerNetId) : Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId == 0);
            if (p1 == null) { Check(clientIndex == 0 ? "the client's first player is here" : "the client's guest is here", false); yield break; }
            // Walk them up to it: stand on the far side from where vehicles appear.
            Vector3 bp = box.transform.position;
            Vector3 away = spawn.HasValue ? bp - spawn.Value : box.transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
            away.Normalize();
            var moved = new Outcome();
            yield return MoveRemotePlayer(p1, bp + away * 2.5f + Vector3.up * 0.5f, Quaternion.LookRotation(-away), moved, 3f, 20f);
            Info($"the client's player at the phone box: {(moved.Ok ? "there" : "not quite there")} ({moved.Detail})");
            yield return Wait(2f);

            var first = new StepCall { Arg = clientIndex == 0 ? boxId.ToString() : $"{boxId}|{clientIndex}", Timeout = 120f, ClientLimit = 100f };
            yield return Step("phonebox-first", first);
            uint.TryParse(first.Data ?? "", out uint vehId);
            var veh = vehId != 0 ? FindVehicle(vehId) : null;
            Check(clientIndex == 0 ? "host: the first request spawned a vehicle at the box (Host Tools put the request's read position back)"
                    : "host: the guest's first request spawned a vehicle at the box",
                veh != null && (!spawn.HasValue || Vector3.Distance(veh.transform.position, spawn.Value) < 10f),
                veh != null ? $"vehicle {vehId} {(spawn.HasValue ? Vector3.Distance(veh.transform.position, spawn.Value).ToString("F1") + " m from the spawn point" : "")}" : $"no vehicle {vehId}");
            run.BoxId = boxId;
            run.VehId = vehId;
            run.Spawn = spawn;
            run.Ok = true;
        }

        // ---------------------------------------------------------------- 5. travel rule

        private IEnumerator TravelCase()
        {
            Remember("Rules", "TravelStaffOnly");
            Cmd($"config {ModGuid} Rules.TravelStaffOnly true");
            yield return Frames(3);
            Check("console turns Rules.TravelStaffOnly on", Setting<bool>("Rules", "TravelStaffOnly"));
            string text = Setting<string>("Rules", "TravelRefusedText");
            var mark = DateTime.UtcNow.AddSeconds(-1);
            bool hostAsked = false;
            var call = new StepCall
            {
                Arg = text, Timeout = 120f, ClientLimit = 100f,
                // The game asks every player to vote once the host takes a request; Host Tools stops it before that.
                WhileWaiting = () => { var p = BasicPrompt(LocalPc(0)); if (p && p.IsShowing()) hostAsked = true; },
            };
            yield return Step("travel", call);
            Check("host: its own player was never asked to vote (the request stopped at Host Tools)", !hostAsked);
            var audit = HostSide.AuditSince(mark);
            Check("the declined trip is in the audit log", audit.Any(a => a.Action == "trip declined" && HasClient(a.Target)), string.Join(" | ", audit));
            Check("host: still on the island", ModWorld.Kind == WorldKind.Island, $"{ModWorld.Kind}");
            Cmd($"config {ModGuid} Rules.TravelStaffOnly false");
            yield return Frames(3);
        }

        // ---------------------------------------------------------------- 6. ban, last

        private sealed class BanRun
        {
            public float Sent = -1f, BanAt = -1f, GoneAt = -1f, RefusedAt = -1f, UnbanAt = -1f, NextPoll, BanGame, GoneGame;
            public DateTime Mark;
            public bool InWhileBanned, BannedAfterBan, BannedAfterUnban;
            public string JsonAfterBan = "", JsonAtRefusal = "", JsonAfterUnban = "";
            public int UnbanFrom;
        }

        private static bool HasJsonId(string json, string id) => json.IndexOf("\"" + id + "\"", StringComparison.OrdinalIgnoreCase) >= 0;

        private IEnumerator BanCase()
        {
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null || !ModPlatformId.TryParseKey(first.Id, out var pid)) { Check("console 'players' lists the client's first player with its ID", false, Lines(rows)); yield break; }
            var want = NetOverEos ? ModPlatform.Epic : ModPlatform.DirectIp;
            if (pid.Platform != want || (NetOverEos && !SameKey(pid.Key, _clientKey))) { Check($"the client's first player has its {want} ID", false, Lines(rows)); yield break; }
            string plat = pid.Platform.ToString(), id = pid.Id;
            _clientKey = pid.Key;
            const string reason = "nettest ban reason", msg = "Host Tools test: you are banned for a moment";
            int ev = _events.Count, from = Console.Count;
            var s = new BanRun { Mark = DateTime.UtcNow.AddSeconds(-1) };
            var call = new StepCall
            {
                Arg = msg, Timeout = 720f, ClientLimit = 690f,
                WhileWaiting = () =>
                {
                    if (s.Sent < 0f) s.Sent = Now;
                    if (s.BanAt < 0f && Now - s.Sent >= 2f)
                    {
                        s.BanAt = Now;
                        s.BanGame = GameNow;
                        Cmd($"ban {first.Number} \"{reason}\" --say \"{msg}\"");
                        s.JsonAfterBan = ReadBans();
                        s.BannedAfterBan = HostSide.IsBanned(plat, id);
                    }
                    if (s.BanAt >= 0f && s.GoneAt < 0f && RemotePlayer == null) { s.GoneAt = Now; s.GoneGame = GameNow; }
                    if (s.GoneAt >= 0f && s.UnbanAt < 0f && RemotePlayer != null) s.InWhileBanned = true;
                    // Unban once Host Tools has refused a join at authentication (its own audit line for that).
                    if (s.GoneAt >= 0f && s.RefusedAt < 0f && Now >= s.NextPoll)
                    {
                        s.NextPoll = Now + 0.5f;
                        if (HostSide.AuditSince(s.Mark).Any(a => a.Action == "refused banned"))
                        {
                            s.RefusedAt = Now;
                            s.JsonAtRefusal = ReadBans();
                            s.UnbanFrom = Console.Count;
                            s.UnbanAt = Now;
                            Cmd("unban " + id);
                            s.JsonAfterUnban = ReadBans();
                            s.BannedAfterUnban = HostSide.IsBanned(plat, id);
                        }
                    }
                },
            };
            yield return Step("banned", call);
            string said = Said(from);
            Check("console 'ban <client's player 1> reason --say message' takes it", said.Contains("Banned") && said.Contains("after the message"), Cut(said, 300));
            Check("bans.json holds the ban (the client's ID and the reason)", s.BannedAfterBan && HasJsonId(s.JsonAfterBan, id) && s.JsonAfterBan.Contains(reason),
                $"IsBanned {s.BannedAfterBan}; {Cut(s.JsonAfterBan, 300)}");
            Check("the client's PC leaves about 4 s after the ban, not at once (the message goes first)",
                s.BanAt > 0f && s.GoneAt > 0f && s.GoneAt - s.BanAt >= 3.5f && s.GoneGame - s.BanGame <= 12f, s.GoneAt > 0f ? Took(s.GoneAt - s.BanAt, s.GoneGame - s.BanGame) : "never left");
            Check("the host doesn't show the ban message", BannerAt(msg, 0f) < 0f, BannersSince(s.BanAt > 0f ? s.BanAt - 1f : 0f));
            Check("its rejoin is refused at authentication (Host Tools' 'refused banned')", s.RefusedAt > 0f, s.RefusedAt > 0f ? $"{s.RefusedAt - s.GoneAt:F0} s after it left" : "no refusal seen");
            Check("no player of theirs got in while banned", !s.InWhileBanned);
            Check("bans.json still holds the ban at the refusal", HasJsonId(s.JsonAtRefusal, id), Cut(s.JsonAtRefusal, 200));
            string unbanSaid = s.UnbanAt > 0f ? Said(s.UnbanFrom) : "";
            Check("console 'unban <ID>' lifts it: bans.json and IsBanned agree", s.UnbanAt > 0f && unbanSaid.Contains("Unbanned") && !s.BannedAfterUnban && !HasJsonId(s.JsonAfterUnban, id),
                $"{Cut(unbanSaid, 200)}; IsBanned {s.BannedAfterUnban}; {Cut(s.JsonAfterUnban, 200)}");
            var audit = HostSide.AuditSince(s.Mark);
            Check("the audit log has the ban with its reason, the refusal and the unban",
                audit.Any(a => a.Action == "ban" && a.Reason == reason && a.Target.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) && audit.Any(a => a.Action == "refused banned") && audit.Any(a => a.Action == "unban" && a.Target.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0),
                string.Join(" | ", audit));
            Check("Api.PlayerBanned fires with the reason", _events.Skip(ev).Any(e => e.StartsWith("banned|") && e.Contains("|" + reason + "|")), string.Join(" | ", _events.Skip(ev)));
            var back = new Outcome();
            yield return Until(() => RemotePlayer?.Peer != null, 60f, back);
            Check("after the unban the client is in again", back.Ok && call.Answered, call.Error ?? "");
        }

        // ---------------------------------------------------------------- 7 and 8. against Cheats Menu

        private const string CheatsMenuGuid = "cwan.cheatsmenu";

        /// <summary>Ok when both PCs have Cheats Menu and cheats are on in this world (turned on when they weren't).</summary>
        private IEnumerator CheatsMenuReady(Outcome ready)
        {
            ready.Ok = false;
            bool here = PluginInstance(CheatsMenuGuid) != null;
            var ask = new StepCall { Timeout = 30f, ClientLimit = 20f };
            yield return Step("cm-loaded", ask);
            if (!here || ask.Data != "1") { Skip("Cheats Menu cases 7 and 8", $"Cheats Menu not loaded: host {here}, client {ask.Data == "1"}"); yield break; }
            if (!ModCheats.On)
            {
                Cmd("cheats on");   // marks the test copy's world; the runner restores the copy's saves
                yield return Frames(3);
                Cmd("cheats confirm");
                yield return Until(() => ModCheats.On, 5f);
            }
            Check("host: cheats are on in this world", ModCheats.On);
            ready.Ok = ModCheats.On;
        }

        private IEnumerator CheatsMenuWorldCase()
        {
            var ready = new Outcome();
            yield return CheatsMenuReady(ready);
            if (!ready.Ok) yield break;
            var d = DayNightCycle.Instance;
            var w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("host: the island has a clock and weather", false); yield break; }
            var all = w.GetAllWeatherData();
            int start = Edition.WeatherIndex(w);
            int pick = all.Length > 1 ? (start + 1) % all.Length : 0;
            Remember("World", "LockTime");
            Remember("World", "LockedHour");
            Remember("World", "LockWeather");
            Remember("World", "LockedWeather");
            try
            {
                Cmd("lock time 12");
                Cmd("lock weather " + pick);
                Set("Rules", "TravelStaffOnly", true);
                yield return Wait(2f);
                string refused = Setting<string>("Rules", "TravelRefusedText");
                var call = new StepCall { Arg = (pick == 0 ? 1 : 0).ToString(), Timeout = 120f, ClientLimit = 100f };
                int from = Console.Count;
                yield return Step("cm-world", call);
                Info("host: its console during the client's Cheats Menu lines: " + Cut(Said(from), 1500));
                // The client's answer: whether it is still on the island, then its banners, one a line.
                var answer = (call.Data ?? "").Split('\n');
                Check("Cheats Menu's time on a guest doesn't move a locked clock", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f, $"time {d.GetTimeOfDay():F1}");
                int weather = Edition.WeatherIndex(w);
                Check("nor does its weather change a locked one", weather == pick, $"weather {weather}, locked {pick}");
                Check("the trip never started: the host and the client are still on the island",
                    ModWorld.Kind == WorldKind.Island && IslandLoaded && answer[0] == "island", $"host {ModWorld.Kind}, client '{answer[0]}'");
                Check("the client sees the travel rule's banner", answer.Skip(1).Any(x => x == refused), string.Join(" | ", answer.Skip(1)));
            }
            finally
            {
                Cmd("lock time off");
                Cmd("lock weather off");
                Set("Rules", "TravelStaffOnly", false);
            }
        }

        private IEnumerator CheatsMenuSpawnCase()
        {
            var ready = new Outcome();
            yield return CheatsMenuReady(ready);
            if (!ready.Ok) yield break;
            int before = Setting<int>("Rules", "PhoneBoxCooldown");
            Set("Rules", "PhoneBoxCooldown", Cooldown);
            try
            {
                var run = new BoxRun();
                yield return FirstBoxRequest(run);
                if (!run.Ok) yield break;
                var call = new StepCall { Timeout = 60f, ClientLimit = 50f };
                yield return Step("cm-spawn", call);
                // An observation: there's no read of spawned props here, so Cheats Menu's reply is all there is.
                Info($"a Cheats Menu spawn during the phone-box wait: {call.Data ?? call.Detail} (expected to go through; the wait covers phone boxes only)");
            }
            finally { Set("Rules", "PhoneBoxCooldown", before); }
        }

        private static string ReadBans()
        {
            try { return File.Exists(BansPath) ? File.ReadAllText(BansPath) : ""; }
            catch (Exception e) { return "(unreadable: " + e.Message + ")"; }
        }

        // ---------------------------------------------------------------- 13. edition extras (both editions)

        private IEnumerator EditionExtrasCase()
        {
            var hn = HawkNetworkManager.DefaultInstance;

            // 13.1: no patch refused, nothing missing. Audit lines record players being refused, so they're left out.
            var bad = HostToolsLogLines().Where(l => !l.Contains("[audit]")
                && (l.Contains("refused") || l.Contains("Missing") || l.Contains("This game version has no") || l.Contains("is off on this game version") || l.Contains("platform ID couldn't be read"))).ToList();
            Check("the log since launch has no refused, missing or switched-off line from Host Tools", bad.Count == 0, string.Join(" | ", bad));

            // 13.2: the session as the browser sees it.
            if (NetOverEos)
            {
                var look = new StepCall { Timeout = 60f, ClientLimit = 50f };
                yield return Step("eos-lookup", look);
                string seen = look.Data ?? look.Detail ?? "no answer";
                Check($"EOS: the client sees LobbyName '{TestLobby}'", seen.Contains($"LobbyName '{TestLobby}'"), seen);
                Check($"EOS: the client sees MaxPlayers {Cap}", seen.Contains($"MaxPlayers {Cap},"), seen);
            }
            else Skip("13.2 the session in the browser", "EOS transport only");

            // 13.3: the live cap.
            Remember("Server", "MaxPlayers");
            int logMark = HostToolsLogLines().Count;
            Cmd($"config {ModGuid} Server.MaxPlayers {Cap - 1}");
            yield return Wait(4f);
            Check($"config lowers the cap live to {Cap - 1}", hn.GetMaxPlayerCount() == Cap - 1, $"{hn.GetMaxPlayerCount()}");
            if (NetOverEos)
            {
                var said = HostToolsLogLines().Skip(logMark).ToList();
                Check("Host Tools' log has EOS SetMaxPlayers Success", said.Any(l => l.Contains("EOS SetMaxPlayers Success")), string.Join(" | ", said));
                var look = new StepCall { Timeout = 60f, ClientLimit = 50f };
                yield return Step("eos-lookup", look);
                string seen = look.Data ?? look.Detail ?? "no answer";
                Check($"EOS: the client sees MaxPlayers {Cap - 1}", seen.Contains($"MaxPlayers {Cap - 1},"), seen);
            }
            Cmd($"config {ModGuid} Server.MaxPlayers {Cap}");
            yield return Wait(4f);
            Check($"and back to {Cap}", hn.GetMaxPlayerCount() == Cap, $"{hn.GetMaxPlayerCount()}");

            // 13.4: the time and weather locks.
            yield return LockChecks();

            // 13.5: close joins.
            var me = HostPlayer;
            yield return OpenServerPage(me);
            yield return MoveCloseJoins(me, 1);
            Check("closed: Host Tools' hold is in the game's joinable set", Edition.HoldsJoinLock(hn));
            yield return MoveCloseJoins(me, -1);
            Check("open again: the hold is out", !Edition.HoldsJoinLock(hn));
            ModMenu.Close(me);
            yield return WaitFor(() => !ModMenu.IsOpen(me), 4f);
        }

        /// <summary>This launch's BepInEx log lines from Host Tools: its own source, and the toolkit's lines that name it.</summary>
        private static List<string> HostToolsLogLines()
        {
            var lines = new List<string>();
            try
            {
                using (var f = new FileStream(Path.Combine(BepInEx.Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(f))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                        if (line.Contains(":Host Tools]") || line.Contains("[Host Tools]")) lines.Add(line);
                }
            }
            catch (Exception e) { Check("the BepInEx log can be read", false, e.Message); }
            return lines;
        }

        private IEnumerator ClientEosLookup(Action<string> detail)
        {
            string text = null;
            bool done = false, found = false;
            try
            {
                Edition.FindSession(NetInviteCode.Value.Trim().ToUpperInvariant(), Edition.Crossplay(HawkNetworkManager.DefaultInstance),
                    (t, ok) => { text = t; found = ok; done = true; });
            }
            catch (Exception e) { Check("client: the invite-code lookup starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => done, 30f, o);
            Check("client: the invite-code lookup finds the session", o.Ok && found, text ?? "no answer");
            StepData(text ?? "");
            detail(text ?? "no answer");
        }

        // ================================================================== client

        protected override IEnumerator ClientStep(string name, string arg, Action<string> detail)
        {
            switch (name)
            {
                case "guests": yield return ClientGuests(int.Parse(arg), detail); break;
                case "whoami": ClientWhoAmI(detail); break;
                case "my-id": yield return ClientMyId(detail); break;
                case "after-drop": yield return ClientAfterDrop(int.Parse(arg.Split('|')[0]), arg.Contains("|") ? arg.Substring(arg.IndexOf('|') + 1) : null, detail); break;
                case "kicked": yield return ClientKicked(arg, detail); break;
                case "guests-upto": yield return GuestsUpTo(int.Parse(arg), detail); break;
                case "count": yield return ClientCount(int.Parse(arg), detail); break;
                case "who-local": ClientWhoLocal(int.Parse(arg), detail); break;
                case "job-state": yield return ClientJobState(detail); break;
                case "dismiss": yield return ClientDismiss(detail); break;
                case "box-foreign": { var a = arg.Split('|'); yield return ClientBoxForeign(uint.Parse(a[0]), uint.Parse(a[1]), detail); break; }
                case "guest-kicked": yield return ClientGuestKicked(uint.Parse(arg.Split('|')[0]), arg.Substring(arg.IndexOf('|') + 1), detail); break;
                case "self-drop": yield return ClientSelfDrop(detail); break;
                case "drop-one": yield return ClientDropOne(detail); break;
                case "try-guest": yield return ClientTryGuest(float.Parse(arg), detail); break;
                case "info": ClientInfo(detail); break;
                case "eos-lookup": yield return ClientEosLookup(detail); break;
                case "phonebox-find": ClientFindBox(detail); break;
                case "phonebox-first": { var a = arg.Split('|'); yield return ClientBoxFirst(uint.Parse(a[0]), a.Length > 1 ? int.Parse(a[1]) : 0, detail); break; }
                case "phonebox-again": { var a = arg.Split('|'); yield return ClientBoxAgain(uint.Parse(a[0]), uint.Parse(a[1]), a.Length > 2 ? int.Parse(a[2]) : 0, detail); break; }
                case "travel": yield return ClientTravel(arg, detail); break;
                case "banned": yield return ClientBanned(arg, detail); break;
                case "cm-loaded": StepData(PluginInstance(CheatsMenuGuid) != null ? "1" : "0"); break;
                case "cm-world": yield return ClientCheatsMenuWorld(arg, detail); break;
                case "cm-spawn": yield return ClientCheatsMenuSpawn(detail); break;
                case LeaveStep: break;
                default: Check($"client: knows the case '{name}'", false); break;
            }
        }

        private IEnumerator ClientGuests(int want, Action<string> detail)
        {
            for (int i = 0; i < want; i++)
            {
                var r = new Outcome();
                yield return JoinLocalPlayer(r);
                if (!r.Ok) { Check($"client: split-screen guest {i + 1} joins", false); yield break; }
                yield return Wait(2f);
            }
            Check($"client: {want + 1} local players", LocalPcs().Count == want + 1, $"{LocalPcs().Count}");
            detail($"{LocalPcs().Count} local players, {Net.Players.Count} in all");
            yield return Shot("client-guests");
        }

        private static void ClientWhoAmI(Action<string> detail)
        {
            var ips = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) ips.Add(ua.Address.ToString());
            }
            catch (Exception e) { Info("client: listing the network interfaces failed: " + e.Message); }
            try
            {
                foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (a.AddressFamily == AddressFamily.InterNetwork) ips.Add(a.ToString());
            }
            catch (Exception e) { Info("client: the host name lookup failed: " + e.Message); }
            ips = ips.Where(x => x != "127.0.0.1").Distinct().ToList();
            StepData(string.Join(",", ips));
            detail("addresses " + string.Join(", ", ips));
        }

        private IEnumerator ClientMyId(Action<string> detail)
        {
            ModPlatformId Mine() { var me = HostPlayer; return me == null ? default : ModPlatformId.From(me.Platform, me.PlatformId); }
            yield return Until(() => Mine().Known, 10f);   // the toolkit retries its own-account read once a second
            var id = Mine();
            Check("client: this PC knows its own platform ID", id.Known, id.ToString());
            StepData(id.Key);
            detail(id.ToString());   // "Epic ID": the ID itself stays out of this line
        }

        private IEnumerator ClientAfterDrop(int expect, string message, Action<string> detail)
        {
            yield return Wait(2f);
            int locals = LocalPcs().Count;
            Check("client: one split-screen guest fewer after the host's drop; this PC stays in", locals == expect && Net.IsOnlineClient, $"{locals} local players, online {Net.IsOnlineClient}");
            string seen = BannersSince(Now - 30f);
            Info("client: what this PC showed around the drop: banners " + (seen.Length > 0 ? seen : "none"));
            if (message != null) Check("client: this PC showed the guest's message", BannerAt(message, Now - 60f) >= 0f, seen);
            Check("client: no 'kicked' screen here", !KickedShowing(), KickedText() ?? "");
            yield return Shot("client-after-drop");
            var r = new Outcome();
            yield return JoinLocalPlayer(r);
            Check("client: the dropped guest can join again at once", r.Ok && LocalPcs().Count == locals + 1, $"{LocalPcs().Count} local players");
            detail($"{locals} after the drop, {LocalPcs().Count} after the guest came back; banners: {(seen.Length > 0 ? seen : "none")}");
        }

        // ---------------------------------------------------------------- kick and ban, client side

        private sealed class Thrown { public float BannerAt = -1f, GoneAt = -1f; public string Kicked; }

        /// <summary>The message banner, the disconnect after it, the game's "kicked" screen, then the main menu.</summary>
        private IEnumerator ThrownOut(string message, float t0, string what, Thrown seen)
        {
            var o = new Outcome();
            yield return Until(() => BannerAt(message, t0) >= 0f, 20f, o);
            seen.BannerAt = BannerAt(message, t0);
            var off = new Outcome();
            yield return Until(() => !Net.IsOnlineClient || OnMainMenu, 90f, off);   // the host counts its 4 s in game time
            seen.GoneAt = Now;
            Check($"client: the {what} message shows on this PC", seen.BannerAt >= 0f, BannersSince(t0));
            Check($"client: the disconnect follows the message, not at once", off.Ok && seen.BannerAt >= 0f && seen.GoneAt - seen.BannerAt >= 2f,
                off.Ok ? (seen.BannerAt >= 0f ? $"{seen.GoneAt - seen.BannerAt:F1} s after the banner" : "no banner") : "still connected");
            if (!off.Ok) yield break;   // never thrown out: stay in the world, the host's checks say why
            var k = new Outcome();
            yield return Until(KickedShowing, 30f, k);
            seen.Kicked = KickedText();
            if (k.Ok) yield return Shot($"client-{what}");
            Check("client: the game's 'kicked' screen shows", k.Ok, seen.Kicked ?? "");
            var menu = new Outcome();
            yield return Until(() => OnMainMenu, 90f, menu);
            if (!menu.Ok)
            {
                Info("client: not on the main menu yet; loading it");
                try { UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); } catch (Exception e) { Info("loading the main menu failed: " + e.Message); }
                yield return Until(() => OnMainMenu, 90f, menu);
            }
            Check("client: back on the main menu", menu.Ok, $"{menu.Seconds:F0} s");
        }

        private IEnumerator ClientKicked(string message, Action<string> detail)
        {
            float t0 = Now;
            var seen = new Thrown();
            yield return ThrownOut(message, t0, "kick", seen);
            if (!OnMainMenu) { Info("client: still in the host's world, so no rejoin"); yield break; }
            yield return Wait(3f);
            HideGenericPrompt();
            yield return Until(SaveListKnown, 60f);
            JoinHost();
            var o = new Outcome();
            yield return Until(InWorld, 300f, o);
            Check("client: joins again after the kick (a kick isn't a ban)", o.Ok, $"{o.Seconds:F0} s");
            if (o.Ok) yield return Settle();
            detail($"banner {(seen.BannerAt >= 0f ? $"+{seen.BannerAt - t0:F1} s" : "none")}, left +{seen.GoneAt - t0:F1} s, screen '{seen.Kicked}', back in {o.Ok}");
        }

        private IEnumerator ClientBanned(string message, Action<string> detail)
        {
            float t0 = Now;
            var seen = new Thrown();
            yield return ThrownOut(message, t0, "ban", seen);
            if (!OnMainMenu) { Info("client: still in the host's world, so no rejoin"); yield break; }
            int refused = 0;
            bool firstRefused = false, inWorld = false;
            string firstScreen = "";
            for (int i = 1; i <= 6 && !inWorld; i++)
            {
                yield return Wait(i == 1 ? 3f : 20f);   // the host unbans once it has seen a refusal
                HideGenericPrompt();
                yield return Frames(3);
                yield return Until(SaveListKnown, 60f);
                bool cleared = !KickedShowing();
                float ja = Now;
                Info($"client: join try {i}{(cleared ? "" : " (an old 'kicked' screen is still up)")}");
                JoinHost();
                var o = new Outcome();
                yield return Until(() => InWorld() || cleared && Now - ja > 1f && KickedShowing(), cleared ? 120f : 60f, o);
                if (InWorld()) { inWorld = true; break; }
                refused++;
                if (i == 1)
                {
                    firstRefused = cleared && !IslandLoaded && KickedShowing();   // a "kicked" screen that came up after this try
                    firstScreen = KickedText() ?? "(no text)";
                    yield return Shot("client-refused");
                }
                Info($"client: try {i} refused ({KickedText() ?? "no 'kicked' text"})");
            }
            Check("client: the first try while banned is refused: the game's 'kicked', never in the world", firstRefused, firstScreen);
            Check("client: joins again after the unban", inWorld, $"{refused} refused tries");
            if (inWorld) yield return Settle();
            detail($"banner {(seen.BannerAt >= 0f ? $"+{seen.BannerAt - t0:F1} s" : "none")}, left +{seen.GoneAt - t0:F1} s, refused {refused}x ('{firstScreen}'), back in {inWorld}");
        }

        private bool InWorld()
        {
            var pc = LocalPc(0);
            return IslandLoaded && pc && pc.GetPlayerCharacter() && Net.IsOnlineClient;
        }

        private static bool SaveListKnown() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null;

        private void JoinHost()
        {
            if (NetOverEos)
            {
                string code = (EosInviteCode ?? NetInviteCode.Value).Trim().ToUpperInvariant();
                Edition.SetActiveSlot(() => Edition.JoinByCode(code), SaveSlot.Value);
                return;
            }
            string ip = NetHostIp.Value;
            int port = NetPort.Value;
            Edition.SetActiveSlot(() =>
            {
                var wnm = WobblyNetworkManager.Instance;
                wnm.SetIpAddress(ip);
                wnm.SetPort((ushort)port);
                wnm.JoinServer();
            }, SaveSlot.Value);
        }

        /// <summary>After a join inside a step: settle, and wait until the host's toolkit knows this PC again, so the answer reaches it.</summary>
        private IEnumerator Settle()
        {
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(5f);
            yield return SkipDialogs();
            var o = new Outcome();
            yield return Until(() => Net.HostToolkit == PeerState.Present && Net.HostHasMod(Guid), 60f, o);
            Check("client: the host's toolkit and this test are known again", o.Ok, $"{Net.HostToolkit}");
            yield return Wait(3f);
        }

        // ---------------------------------------------------------------- phone box, client side

        private static TelephoneBox FindBox(uint id) =>
            UnityEngine.Object.FindObjectsOfType<TelephoneBox>().FirstOrDefault(b => b && b.networkObject != null && b.networkObject.GetNetworkID() == id);

        private static PlayerVehicle FindVehicle(uint id) =>
            UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().FirstOrDefault(v => v && v.networkObject != null && v.networkObject.GetNetworkID() == id);

        private static int VehiclesNear(Vector3 at, float r) =>
            UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().Count(v => v && v.networkObject != null && Vector3.Distance(v.transform.position, at) <= r);

        // TelephoneBox.vehicleSpawnTransform is private.
        private static Vector3? SpawnPoint(TelephoneBox box) =>
            Edition.VehicleSpawnTransform(box) is Transform t && t ? t.position : (Vector3?)null;

        private static IActionEnterExitInteract Entered(PlayerController pc)
        {
            var inter = pc ? pc.GetPlayerControllerInteractor() : null;
            return inter ? inter.GetEnteredAction() : null;
        }

        private static bool Seated(PlayerController pc) => Entered(pc) != null;

        private static PlayerVehicle VehicleOf(PlayerController pc)
        {
            var go = Entered(pc)?.GetGameObject();
            return go ? go.GetComponentInParent<PlayerVehicle>() : null;
        }

        private static IEnumerator LeaveSeat(PlayerController pc)
        {
            if (!Seated(pc)) yield break;
            var inter = pc.GetPlayerControllerInteractor();
            if (inter) inter.ForceRequestExit();
            yield return Until(() => !Seated(pc), 10f);
            yield return Wait(1f);
        }

        /// <summary>
        /// The phone box's own request, as its vehicle display sends it (TelephoneBoxVehicleDisplay.Apply, the confirm button);
        /// without unlocked vehicles in this save, the same RPC with one of the box's vehicles. Null when there is nothing to ask for.
        /// </summary>
        private static string RequestVehicle(TelephoneBox box, PlayerController pc)
        {
            var unlocked = box.GetUnlockedVehicles(pc);
            var display = UnityEngine.Object.FindObjectOfType<TelephoneBoxVehicleDisplay>();
            if (unlocked != null && unlocked.Count > 0 && display)
            {
                display.Apply();
                return $"the box's display, Apply ({unlocked.Count} unlocked)";
            }
            var v = unlocked != null && unlocked.Count > 0 ? unlocked[0] : AnyVehicle(box);
            if (v == null) return null;
            box.ClientSpawnVehicle(v, pc);
            return unlocked != null && unlocked.Count > 0 ? "ClientSpawnVehicle (no display)" : "ClientSpawnVehicle with one of the box's vehicles (none unlocked in this save)";
        }

        private static string RequestDirect(TelephoneBox box, PlayerController pc)
        {
            var unlocked = box.GetUnlockedVehicles(pc);
            var v = unlocked != null && unlocked.Count > 0 ? unlocked[0] : AnyVehicle(box);
            if (v == null) return null;
            box.ClientSpawnVehicle(v, pc);
            return unlocked != null && unlocked.Count > 0 ? "ClientSpawnVehicle" : "ClientSpawnVehicle with one of the box's vehicles (none unlocked in this save)";
        }

        private static VehicleAssetReference AnyVehicle(TelephoneBox box)
        {
            var data = Edition.AvailableVehicles(box);
            var prefabs = data ? data.GetVehiclePrefabs() : null;
            if (prefabs == null || !UnitySingleton<VehicleManager>.InstanceExists) return null;
            foreach (var p in prefabs)
            {
                var r = UnitySingleton<VehicleManager>.Instance.GetVehicleReference(p);
                if (r != null) return r;
            }
            return null;
        }

        private static void ClientFindBox(Action<string> detail)
        {
            var at = CharacterPosition(LocalPc(0));
            var box = UnityEngine.Object.FindObjectsOfType<TelephoneBox>().Where(b => b && b.networkObject != null && b.GetActionEnterExitInteract())
                .OrderBy(b => Vector3.Distance(b.transform.position, at)).FirstOrDefault();
            Check("client: a phone box is loaded here", box != null);
            if (!box) return;
            uint id = box.networkObject.GetNetworkID();
            StepData(id.ToString());
            detail($"phone box {id}, {Vector3.Distance(box.transform.position, at):F0} m away");
        }

        private IEnumerator ClientBoxFirst(uint boxId, int index, Action<string> detail)
        {
            var pc = LocalPc(index);
            var box = FindBox(boxId);
            if (!box || !pc) { Check("client: the phone box and this player", false, $"box {boxId}"); yield break; }
            var act = box.GetActionEnterExitInteract();
            yield return LeaveSeat(pc);
            act.RequestEnter(pc);
            var o = new Outcome();
            yield return Until(() => act.GetDriverController() == pc, 10f, o);
            Check("client: the game's enter request seats this player in the phone box", o.Ok, $"{o.Seconds:F1} s");
            if (!o.Ok) yield break;
            yield return Wait(1.5f);   // the box opens its vehicle display
            // A guest never uses the display (it may be another player's); the server doesn't check unlocks.
            string how = index == 0 ? RequestVehicle(box, pc) : RequestDirect(box, pc);
            Info($"client: first vehicle request: {how ?? "nothing to ask for"}");
            if (how == null) { Check("client: there's a vehicle to ask for", false); yield break; }
            PlayerVehicle got = null;
            var v = new Outcome();
            yield return Until(() => (got = VehicleOf(pc)) != null, 20f, v);
            Check("client: the first request spawns a vehicle and seats this player in it", v.Ok, $"{v.Seconds:F1} s; {how}");
            yield return Shot("client-phonebox-first");
            if (got) StepData(got.networkObject.GetNetworkID().ToString());
            detail($"{how}; vehicle {(got ? got.networkObject.GetNetworkID().ToString() : "none")}");
        }

        private IEnumerator ClientBoxAgain(uint boxId, uint vehId, int index, Action<string> detail)
        {
            var pc = LocalPc(index);
            string who = index == 0 ? "" : "guest's ";
            var box = FindBox(boxId);
            if (!box || !pc) { Check("client: the phone box and this player", false, $"box {boxId}"); yield break; }
            var act = box.GetActionEnterExitInteract();
            yield return LeaveSeat(pc);
            Check("client: out of the vehicle", !Seated(pc));
            act.RequestEnter(pc);
            var o = new Outcome();
            yield return Until(() => act.GetDriverController() == pc, 10f, o);
            Check("client: back in the phone box, within the wait", o.Ok, $"{o.Seconds:F1} s");
            if (!o.Ok) yield break;
            yield return Wait(1.5f);
            float t = Now;
            string how = index == 0 ? RequestVehicle(box, pc) : RequestDirect(box, pc);
            Info($"client: second vehicle request: {how ?? "nothing to ask for"}");
            var b = new Outcome();
            yield return Until(() => BannerAt(x => x.StartsWith(WaitBanner, StringComparison.Ordinal), t) >= 0f, 10f, b);
            Check(index == 0 ? "client: the second request is refused with the wait banner" : "client: the guest's second request within its wait gets the wait banner", b.Ok, BannersSince(t));
            var e = new Outcome();
            yield return Until(() => act.GetDriverController() != pc && !Seated(pc), 10f, e);
            Check(index == 0 ? "client: and it's let out of the phone box, not left sitting in it" : $"client: the {who}player is let out of the phone box", e.Ok, $"{e.Seconds:F1} s; seated {Seated(pc)}");
            yield return Wait(6f);   // a spawn takes a second or two
            Check(index == 0 ? "client: no new vehicle: the first is still there and this player isn't in one" : "client: the guest gets no new vehicle", FindVehicle(vehId) != null && VehicleOf(pc) == null,
                $"vehicle {vehId} {(FindVehicle(vehId) != null ? "there" : "gone")}; in a vehicle {VehicleOf(pc) != null}");
            yield return Shot("client-phonebox-again");
            detail(BannersSince(t));
        }

        /// <summary>
        /// Waits for a player's basic prompt (the game's questions and ModNotify's), then clicks its "Yes" button (by its text;
        /// the first button when none reads Yes). Ok when it clicked; Detail names the buttons.
        /// </summary>
        private static IEnumerator ClickYes(PlayerController pc, Outcome result, float timeout = 10f)
        {
            float t0 = Now;
            UIPlayerBasedPromptBasicPrompt p = null;
            yield return Until(() => (p = BasicPrompt(pc)) && p.IsShowing(), timeout);
            result.Ok = false;
            if (p && p.IsShowing())
            {
                yield return PromptReady(pc);
                var bs = p.GetComponentsInChildren<Button>(false);
                var names = bs.Select(ButtonText).ToList();
                int i = names.FindIndex(n => string.Equals(n, "Yes", StringComparison.OrdinalIgnoreCase));
                if (i < 0 && bs.Length > 0) i = 0;
                if (i >= 0) { bs[i].onClick.Invoke(); result.Ok = true; }
                result.Detail = $"buttons {string.Join(", ", names)}; clicked {(i >= 0 ? names[i] : "none")}";
                Info("prompt: " + result.Detail);
            }
            else result.Detail = "no prompt showed";
            result.Seconds = Now - t0;
        }

        /// <summary>
        /// Waits until a showing prompt's buttons can be pressed: they're off for 0.3 s of game time, longer in real time at a low
        /// frame rate, and a click before that closes the prompt without its answer.
        /// </summary>
        private static IEnumerator PromptReady(PlayerController pc)
        {
            yield return Until(() =>
            {
                var p = BasicPrompt(pc);
                if (!p || !p.IsShowing()) return true;
                var bs = p.GetComponentsInChildren<Button>(false);
                return bs.Length > 0 && bs.All(b => b.interactable);
            }, 20f);
            yield return Wait(0.2f);
        }

        private static string ButtonText(Button b)
        {
            var t = b ? b.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            return t ? t.GetParsedText().Trim() : "";
        }

        // ---------------------------------------------------------------- travel, client side

        /// <summary>The decline text HostTools sends: the game's "Only the server can access this", in this PC's language.</summary>
        private static string DeclineExpected()
        {
            try
            {
                var s = LocalizationSettings.StringDatabase.GetLocalizedString("Arcade", "Arcade_ModMachine_NonServer_Interact");
                s = (s ?? "").Replace('\n', ' ').Trim();
                if (s.Length > 0) return s;
                Info("client: the game's decline text is empty; looking for the English one");
            }
            catch (Exception e) { Info("client: the game's decline text can't be read (" + e.Message + "); looking for the English one"); }
            return "Only the server can access this";
        }

        /// <summary>The start of the old broken decline ("The following players had an error:" in English), to catch a regression.</summary>
        private static string OldDeclinePrefix()
        {
            try
            {
                var s = UnitySingleton<PersistentContentManager>.Instance.GetErrorData().sceneRequirement_TheirPrompt_Error.GetLocalizedString();   // the requester gets DisplayTheirs (run 1: MyPrompt reads "An error occurred")
                int i = s.IndexOf('{');
                s = (i >= 0 ? s.Substring(0, i) : s).Replace('\n', ' ').Trim();
                return s.Length > 0 ? s : "had an error";
            }
            catch (Exception e) { Info("client: the game's old decline text can't be read (" + e.Message + "); looking for the English one"); return "had an error"; }
        }

        private IEnumerator ClientTravel(string refusedText, Action<string> detail)
        {
            var pc = LocalPc(0);
            var me = Net.LocalPlayers.FirstOrDefault(p => p.IsPrimary) ?? Net.LocalPlayers.FirstOrDefault();
            yield return LeaveSeat(pc);
            var r = ModWorld.Travel(me, WorldKind.Space);
            Check("client: the game's own trip request starts", r.ToString() == "Started", r.ToString());
            var asked = new Outcome();
            yield return Until(() => BasicPrompt(pc) && BasicPrompt(pc).IsShowing(), 10f, asked);
            string ask = PromptText(pc);
            Check("client: the game asks first (Yes/No)", asked.Ok, ask);
            if (!asked.Ok) yield break;
            var clicked = new Outcome();
            yield return ClickYes(pc, clicked);
            if (!clicked.Ok) { Check("client: Yes on the question", false, clicked.Detail ?? ""); yield break; }
            float yes = Now;
            string expect = DeclineExpected(), old = OldDeclinePrefix(), shown = null;
            var dec = new Outcome();
            yield return Until(() =>
            {
                string x = PromptText(pc);
                if (x == ask || x == "(no prompt)" || expect.Length > 0 && x.IndexOf(expect, StringComparison.Ordinal) < 0) return false;
                shown = x;
                return true;
            }, 5f, dec);
            // Without the rule the game would show its waiting prompt and ask everyone; it cancels only after 20 s.
            Check("client: within 5 s of Yes the game's own decline replaces the question", dec.Ok,
                $"after {dec.Seconds:F1} s: '{shown ?? PromptText(pc)}'; the expected decline is '{expect}'");
            string got = shown ?? PromptText(pc);
            Check("client: the decline reads the game's 'Only the server can access this'", got.IndexOf(expect, StringComparison.Ordinal) >= 0, got);
            Check("client: the decline has no unfilled placeholder", got.IndexOf('{') < 0, got);
            Check("client: the decline isn't the old 'had an error' text", got.IndexOf(old, StringComparison.Ordinal) < 0, got);
            var b = new Outcome();
            yield return Until(() => BannerAt(refusedText, yes) >= 0f, 10f, b);
            Check("client: Host Tools' banner gives the reason", b.Ok, BannersSince(yes));
            yield return Shot("client-travel-refused");
            yield return Wait(8f);
            Check("client: still on the island", ModWorld.Kind == WorldKind.Island && IslandLoaded, $"{ModWorld.Kind}");
            if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) { yield return PromptReady(pc); yield return ClickPrompt(pc, 0); }
            detail($"asked '{ask}'; then '{shown}'; banners {BannersSince(yes)}");
        }

        // ---------------------------------------------------------------- Cheats Menu, client side

        private IEnumerator ClientCheatsMenuWorld(string weather, Action<string> detail)
        {
            var pc = LocalPc(0);
            yield return LeaveSeat(pc);
            int from = Console.Count;
            float t = Now;
            Cmd("time 18");
            yield return Wait(1f);
            Cmd("weather " + weather);
            yield return Wait(1f);
            Cmd("travel");
            // The game asks Yes/No first; only a Yes sends the request the host's rule answers.
            var asked = new Outcome();
            yield return Until(() => BasicPrompt(pc) && BasicPrompt(pc).IsShowing(), 10f, asked);
            if (asked.Ok)
            {
                var clicked = new Outcome();
                yield return ClickYes(pc, clicked);
            }
            yield return Wait(15f);
            string said = Said(from);
            Info("client: its console: " + Cut(said, 1500));
            List<string> banners;
            lock (Banners) banners = Banners.Where(b => b.at >= t).Select(b => b.text.Replace('\n', ' ')).ToList();
            bool island = ModWorld.Kind == WorldKind.Island && IslandLoaded;
            StepData((island ? "island" : "away") + "\n" + string.Join("\n", banners));
            detail($"asked {asked.Ok}; island {island}; banners: {BannersSince(t)}");
            if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) { yield return PromptReady(pc); yield return ClickPrompt(pc, 0); }
        }

        private IEnumerator ClientCheatsMenuSpawn(Action<string> detail)
        {
            yield return LeaveSeat(LocalPc(0));
            int from = Console.Count;
            Cmd("spawn list");
            yield return Wait(1f);
            // Cheats Menu prints "<group>: name, name, ...".
            var first = Regex.Match(Said(from), @"^(?![\[>])[^:\n]{1,40}: ([^,\n]+)", RegexOptions.Multiline);
            Check("client: 'spawn list' prints a name", first.Success, Cut(Said(from), 300));
            if (!first.Success) yield break;
            string name = first.Groups[1].Value.Trim();
            from = Console.Count;
            Cmd("spawn " + name);
            yield return Wait(3f);
            string reply = Said(from);
            Info($"client: 'spawn {name}' replied: {Cut(reply, 600)}");
            StepData(Cut(reply, 400));
            detail($"spawn {name}");
        }

        // ================================================================== client, cases 9-12

        private IEnumerator GuestsUpTo(int n, Action<string> detail)
        {
            while (LocalPcs().Count < n)
            {
                var r = new Outcome();
                yield return JoinLocalPlayer(r);
                if (!r.Ok) break;
                yield return Wait(2f);
            }
            Check($"client: {n} local players", LocalPcs().Count == n, $"{LocalPcs().Count}");
            detail($"{LocalPcs().Count} local players, {Net.Players.Count} in all");
        }

        private IEnumerator ClientCount(int want, Action<string> detail)
        {
            var o = new Outcome();
            yield return Until(() => Net.Players.Count == want, 10f, o);
            Check($"client: {want} players in the session, its own 4 still here", o.Ok && LocalPcs().Count == 4, $"{Net.Players.Count} in all, {LocalPcs().Count} local");
            detail($"{Net.Players.Count} in all");
        }

        private static void ClientWhoLocal(int index, Action<string> detail)
        {
            var pc = LocalPc(index);
            Check($"client: a local player {index}", pc);
            if (!pc) return;
            StepData(NetId(pc).ToString());
            detail($"{pc.GetPlayerName()} {NetId(pc)}");
        }

        private IEnumerator ClientJobState(Action<string> detail)
        {
            yield return Wait(1f);
            var list = LocalPcs().Select(pc => $"{NetId(pc)}:{pc.GetPlayerName()}:{(pc.GetPlayerControllerEmployment()?.GetActiveJob() != null ? 1 : 0)}").ToList();
            StepData(string.Join(",", list));
            yield return Shot("client-job-7");
            detail(string.Join(", ", list));
        }

        private IEnumerator ClientDismiss(Action<string> detail)
        {
            int clicked = 0;
            foreach (var pc in LocalPcs())
            {
                yield return LeaveSeat(pc);
                if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) { yield return PromptReady(pc); yield return ClickPrompt(pc, 0); clicked++; }
            }
            detail($"{clicked} prompts closed");
        }

        private IEnumerator ClientBoxForeign(uint boxId, uint netId, Action<string> detail)
        {
            var box = FindBox(boxId);
            var pc = UnitySingleton<GameInstance>.Instance.GetPlayerControllerByNetworkID(netId);
            if (!box || !pc) { Check("client: the phone box and the other PC's player", false, $"box {boxId}, player {netId}"); yield break; }
            var v = AnyVehicle(box);
            if (v == null) v = Edition.Seq(box.GetUnlockedVehicles(LocalPc(0))).FirstOrDefault();
            if (v == null) { Check("client: there's a vehicle to ask for", false); yield break; }
            box.ClientSpawnVehicle(v, pc);
            yield return Wait(1f);
            StepData("sent");
            detail($"asked for {pc.GetPlayerName()}");
        }

        private IEnumerator ClientGuestKicked(uint netId, string message, Action<string> detail)
        {
            float t0 = Now;
            Check("client: the guest to be kicked is here", LocalPcs().Any(p => NetId(p) == netId), $"{netId}");
            // Gone: its controller and its camera (the kit's join counts both).
            var gone = new Outcome();
            yield return Until(() => !LocalPcs().Any(p => NetId(p) == netId) && LocalCameras().Count == LocalPcs().Count, 60f, gone);
            float goneAt = Now;
            float bannerAt = BannerAt(message, t0);
            var r = new Outcome();
            if (gone.Ok) yield return JoinLocalPlayer(r);
            float back = Now - goneAt;
            Check("client: the window kick's message shows on this PC before the guest leaves", bannerAt >= 0f && goneAt - bannerAt >= 2f,
                BannersSince(t0));
            Check("client: no 'kicked' screen (only a guest left)", !KickedShowing(), KickedText() ?? "");
            Check("client: the guest rejoins at once", gone.Ok && r.Ok && LocalPcs().Count == 4, $"{LocalPcs().Count} local players");
            string s = $"banner {(bannerAt >= 0f ? $"+{bannerAt - t0:F1} s" : "none")}, gone +{goneAt - t0:F1} s, back after {back:F1} s";
            Observe("12.1: the time to rejoin: " + s);
            StepData(s);
            detail(s);
        }

        private IEnumerator ClientSelfDrop(Action<string> detail)
        {
            var pc = LocalPcs().OrderByDescending(p => p.GetLocalPlayerid()).FirstOrDefault();
            float t0 = Now;
            var o = new Outcome();
            yield return DropLocalPlayer(o, pc);
            Check("client: the drop-out goes", o.Ok, $"{LocalPcs().Count} local players");
            float gone = Now - t0;
            var r = new Outcome();
            yield return JoinLocalPlayer(r);
            Check("client: the guest rejoins at once", r.Ok && LocalPcs().Count == 4, $"{LocalPcs().Count} local players");
            string s = $"drop-out {gone:F1} s, back after {r.Seconds:F1} s";
            Observe("12.2: " + s);
            StepData(s);
            detail(s);
        }

        private IEnumerator ClientDropOne(Action<string> detail)
        {
            var pc = LocalPcs().OrderByDescending(p => p.GetLocalPlayerid()).FirstOrDefault();
            var o = new Outcome();
            yield return DropLocalPlayer(o, pc);
            Check("client: a split-screen guest drops out", o.Ok, $"{LocalPcs().Count} local players");
            detail($"{LocalPcs().Count} local players");
        }

        private static int ClientServerNumber() => HawkNetworkManager.DefaultInstance.GetServerInformation().maxPlayers;

        private void ClientInfo(Action<string> detail)
        {
            StepData(ClientServerNumber().ToString());
            detail($"the game's split-screen number {ClientServerNumber()}");
        }

        // The kit's SplitScreen.RequestJoin without any check: a refusal is an expected answer here.
        private IEnumerator TryJoinGuest(Outcome o, float wait)
        {
            o.Ok = false;
            var lpm = UnitySingleton<LocalPlayerManager>.Instance;
            int id = (int)AccessTools.Method(typeof(LocalPlayerManager), "GetAvaliableLocalId").Invoke(lpm, null);
            var rp = id > 0 ? Rewired.ReInput.players.GetPlayer(id) : null;
            if (rp == null) { o.Detail = $"no free local id ({id})"; Check("client: a free local id and its Rewired player", false, o.Detail); yield break; }
            PlatformInstance.Instance.SetRewiredPlayerByLocalID(id, rp);
            int last = SaveGameManager.Instance.GetLastSelectedPlayerSlot();
            Edition.SetPlayerSelect(id, last == 0 ? 1 : 0);
            bool joinable = HawkNetworkManager.DefaultInstance.IsJoinable();
            int before = LocalPcs().Count;
            AccessTools.Method(typeof(LocalPlayerManager), "ClientRequestLocalPlayerJoin").Invoke(lpm, new object[] { rp });
            var got = new Outcome();
            yield return Until(() => LocalPcs().Count > before, wait, got);
            o.Ok = got.Ok;
            o.Detail = $"info {ClientServerNumber()}, id {id}, joinable(client) {joinable}";
        }

        private IEnumerator ClientTryGuest(float wait, Action<string> detail)
        {
            float t0 = Now;
            bool joinable = HawkNetworkManager.DefaultInstance.IsJoinable();
            var o = new Outcome();
            yield return TryJoinGuest(o, wait);
            if (o.Ok) yield return Wait(3f);
            float at = BannerAt(x => x == ClosedBanner || x.StartsWith(FullBanner, StringComparison.Ordinal), t0);
            string s = $"{(o.Ok ? "joined" : "refused")}, info {ClientServerNumber()}, client joinable {joinable}, banner {(at >= 0f ? $"+{at - t0:F1} s" : "none")}";
            Info($"client: try a guest: {s} ({o.Detail}); banners {BannersSince(t0)}");
            StepData(s);
            detail(s);
        }
    }
}
