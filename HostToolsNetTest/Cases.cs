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
using BepInEx.Bootstrap;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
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
            if (!_ready) yield break;
            var hn = HawkNetworkManager.DefaultInstance;
            Check($"host: the custom game's cap is {Cap} (Host Tools' HostServer prefix, from the config)", hn != null && hn.GetMaxPlayerCount() == Cap, $"{hn?.GetMaxPlayerCount()}");
            yield return Wait(2f);   // Host Tools' session watch sees the session start
            yield return Answers("players", $"1 of {Cap} players, joins open", "[host's PC]");
        }

        protected override IEnumerator HostCases()
        {
            if (!_ready) { Check("host: Host Tools is set up and its files backed up for the cases", false); yield break; }
            if (Want(1)) yield return Guard("1. cap and joins", CapAndJoins(), 400f);
            if (Want(2)) yield return Guard("2. roster", RosterCase(), 120f);
            if (Want(3))
            {
                yield return Guard("3a. kick one remote guest (player only, console)", DropGuestCase(), 300f);
                yield return Guard("3b. kick the whole PC with a message, then rejoin", KickCase(), 600f);
            }
            if (Want(4)) yield return Guard("4. phone box", PhoneBoxCase(), 400f);
            if (Want(5)) yield return Guard("5. travel rule", TravelCase(), 240f);
            if (Want(6)) yield return Guard("6. ban, refused rejoin, unban", BanCase(), 900f);
            if (Want(7)) yield return Guard("7. locks and the travel rule against Cheats Menu", CheatsMenuWorldCase(), 300f);
            if (Want(8)) yield return Guard("8. Cheats Menu spawning during the phone-box wait", CheatsMenuSpawnCase(), 240f);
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
            Check($"cap {Cap} with 5 in: joinable, no Host Tools hold", hn.GetMaxPlayerCount() == Cap && hn.IsJoinable() && OurHandles(hn) == 0,
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our holds {OurHandles(hn)}");
            yield return Answers("players", $"5 of {Cap} players, joins open");

            // Close joins is the Server menu's row: the console has no command for it.
            var me = HostPlayer;
            ModMenu.Open(me);
            yield return WaitFor(() => ModMenu.IsOpen(me), 8f);
            yield return Wait(1f);
            Check("the Tab menu's Server entry opens", KitProbe.OpenEntry(me, "Server"));
            yield return Frames(3);
            var mark = DateTime.UtcNow.AddSeconds(-1);
            Check("the Close joins row takes a move", KitProbe.Move(me, "Close joins", 1));
            yield return Wait(1.5f);
            Check("Close joins: the host isn't joinable, Host Tools' hold is in", !hn.IsJoinable() && OurHandles(hn) == 1,
                $"joinable {hn.IsJoinable()}, our holds {OurHandles(hn)}");
            yield return Answers("players", "joins closed");
            KitProbe.Move(me, "Close joins", -1);
            yield return Wait(1.5f);
            Check("open again: joinable, the hold is out", hn.IsJoinable() && OurHandles(hn) == 0, $"joinable {hn.IsJoinable()}, our holds {OurHandles(hn)}");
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
                hn.GetMaxPlayerCount() == 5 && !hn.IsJoinable() && OurHandles(hn) == 1,
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our holds {OurHandles(hn)}");
            yield return Answers("players", "5 of 5 players, joins closed");
            Cmd($"config {ModGuid} Server.MaxPlayers {Cap}");
            yield return Wait(2f);
            Check($"and back to {Cap}: joinable again", hn.GetMaxPlayerCount() == Cap && hn.IsJoinable() && OurHandles(hn) == 0,
                $"cap {hn.GetMaxPlayerCount()}, joinable {hn.IsJoinable()}, our holds {OurHandles(hn)}");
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
        //   "  PC 2: DirectIp:10.0.0.166, 4 players"  /  "  PC 1: no platform ID [host's PC], 1 player"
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
            rows.FirstOrDefault(r => !r.HostPc && r.Guest == 0 && (_clientIp == null || r.Id == "DirectIp:" + _clientIp));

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
            Check("the client's 4 players share one platform ID, a DirectIp one", remote.Count == 4 && ids.Count == 1 && ids[0].StartsWith("DirectIp:"), Lines(rows));
            string ip = ids.Count == 1 && ids[0].StartsWith("DirectIp:") ? ids[0].Substring("DirectIp:".Length) : null;
            if (ips.Count > 0) Check("that ID is the client's own IP address", ip != null && ips.Contains(ip), $"ID {ip ?? "none"}; the client has {string.Join(", ", ips)}");
            else Skip("that ID is the client's own IP address", "the client couldn't list its addresses");
            var marks = remote.Where(r => r.Guest > 0).Select(r => r.Guest).OrderBy(x => x).ToList();
            Check("the client's 3 split-screen guests are marked guest 2, 3 and 4; its first player isn't",
                marks.SequenceEqual(new[] { 2, 3, 4 }) && remote.Count(r => r.Guest == 0) == 1, Lines(rows));
            var gameGuests = Net.Players.Where(p => !p.IsLocal && p.LocalPlayerId > 0).Select(p => p.Name).OrderBy(n => n).ToList();
            var listed = remote.Where(r => r.Guest > 0).Select(r => r.Name).OrderBy(n => n).ToList();
            Check("the guest marks sit on the game's remote guests", listed.SequenceEqual(gameGuests), $"listed {string.Join(", ", listed)}; game {string.Join(", ", gameGuests)}");
            if (ip != null) _clientIp = ip;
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
                audit.Any(a => a.Action == "kick player" && a.Target.Contains(name) && a.Reason == reason && (_clientIp == null || a.Target.Contains(_clientIp))), string.Join(" | ", audit));
            Check("Api.PlayerKicked fires for the guest", _events.Skip(ev).Any(e => e.StartsWith("kicked|") && e.Contains("|" + reason + "|")), string.Join(" | ", _events.Skip(ev)));
            yield return Wait(2f);
            yield return Step("after-drop", new StepCall { Arg = (before - 1) + "|" + msg, Timeout = 150f, ClientLimit = 130f });
            yield return Wait(3f);
            Check("the guest joined again: 5 players", Net.Players.Count == 5, $"{Net.Players.Count}");
            yield return RefreshClientPlayers();
        }

        private static List<string> MenuLabels(ModPlayer p) => KitProbe.Rows(p).Where(r => r.Kind != "back").Select(r => r.Label).ToList();

        // ---------------------------------------------------------------- 3b. kick with a message

        private IEnumerator KickCase()
        {
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null) { Check("console 'players' lists the client's first player", false, Lines(rows)); yield break; }
            const string reason = "nettest kick reason", msg = "Host Tools test: please step out for a moment";
            int ev = _events.Count, from = Console.Count;
            var mark = DateTime.UtcNow.AddSeconds(-1);
            float sent = -1f, kickAt = -1f, goneAt = -1f;
            var call = new StepCall
            {
                Arg = msg, Timeout = 480f, ClientLimit = 450f,
                WhileWaiting = () =>
                {
                    if (sent < 0f) sent = Now;
                    if (kickAt < 0f && Now - sent >= 2f) { kickAt = Now; Cmd($"kickpc {first.Number} \"{reason}\" --say \"{msg}\""); }
                    if (kickAt >= 0f && goneAt < 0f && RemotePlayer == null) goneAt = Now;
                },
            };
            yield return Step("kicked", call);
            string said = Said(from);
            Check("console 'kickpc <client's player 1> reason --say message' names the whole PC and who leaves", said.Contains("whole PC") && said.Contains("after the message"), Cut(said, 300));
            Check("the client's PC leaves about 4 s after the kick, not at once (the message goes first)",
                kickAt > 0f && goneAt > 0f && goneAt - kickAt >= 3.5f && goneAt - kickAt <= 12f, goneAt > 0f ? $"{goneAt - kickAt:F1} s" : "never left");
            Check("the host doesn't show the message: it goes to that PC only", BannerAt(msg, 0f) < 0f, BannersSince(kickAt > 0f ? kickAt - 1f : 0f));
            var audit = HostSide.AuditSince(mark);
            var k = audit.FirstOrDefault(a => a.Action == "kick pc");
            Check("the audit log has the kick, its reason and the client's ID", k != null && k.Reason == reason && (_clientIp == null || k.Target.Contains(_clientIp)),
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
        private IEnumerator FirstBoxRequest(BoxRun run)
        {
            var find = new StepCall { Timeout = 30f, ClientLimit = 20f };
            yield return Step("phonebox-find", find);
            if (!uint.TryParse((find.Data ?? "").Split('|')[0], out uint boxId)) { Check("the client names its nearest phone box", false, find.Data ?? find.Detail); yield break; }
            var box = FindBox(boxId);
            Check("the host has that phone box too", box != null, $"network id {boxId}");
            if (!box) yield break;
            var spawn = SpawnPoint(box);
            var p1 = Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId == 0);
            if (p1 == null) { Check("the client's first player is here", false); yield break; }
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

            var first = new StepCall { Arg = boxId.ToString(), Timeout = 120f, ClientLimit = 100f };
            yield return Step("phonebox-first", first);
            uint.TryParse(first.Data ?? "", out uint vehId);
            var veh = vehId != 0 ? FindVehicle(vehId) : null;
            Check("host: the first request spawned a vehicle at the box (Host Tools put the request's read position back)",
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
            Check("the declined trip is in the audit log", audit.Any(a => a.Action == "trip declined" && (_clientIp == null || a.Target.Contains(_clientIp))), string.Join(" | ", audit));
            Check("host: still on the island", ModWorld.Kind == WorldKind.Island, $"{ModWorld.Kind}");
            Cmd($"config {ModGuid} Rules.TravelStaffOnly false");
            yield return Frames(3);
        }

        // ---------------------------------------------------------------- 6. ban, last

        private sealed class BanRun
        {
            public float Sent = -1f, BanAt = -1f, GoneAt = -1f, RefusedAt = -1f, UnbanAt = -1f, NextPoll;
            public DateTime Mark;
            public bool InWhileBanned, BannedAfterBan, BannedAfterUnban;
            public string JsonAfterBan = "", JsonAtRefusal = "", JsonAfterUnban = "";
            public int UnbanFrom;
        }

        private IEnumerator BanCase()
        {
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null || !first.Id.StartsWith("DirectIp:")) { Check("console 'players' lists the client's first player with its ID", false, Lines(rows)); yield break; }
            string ip = first.Id.Substring("DirectIp:".Length);
            _clientIp = ip;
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
                        Cmd($"ban {first.Number} \"{reason}\" --say \"{msg}\"");
                        s.JsonAfterBan = ReadBans();
                        s.BannedAfterBan = HostSide.IsBanned(ip);
                    }
                    if (s.BanAt >= 0f && s.GoneAt < 0f && RemotePlayer == null) s.GoneAt = Now;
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
                            Cmd("unban " + ip);
                            s.JsonAfterUnban = ReadBans();
                            s.BannedAfterUnban = HostSide.IsBanned(ip);
                        }
                    }
                },
            };
            yield return Step("banned", call);
            string said = Said(from);
            Check("console 'ban <client's player 1> reason --say message' takes it", said.Contains("Banned") && said.Contains("after the message"), Cut(said, 300));
            Check("bans.json holds the ban (the client's address and the reason)", s.BannedAfterBan && s.JsonAfterBan.Contains("\"" + ip + "\"") && s.JsonAfterBan.Contains(reason),
                $"IsBanned {s.BannedAfterBan}; {Cut(s.JsonAfterBan, 300)}");
            Check("the client's PC leaves about 4 s after the ban, not at once (the message goes first)",
                s.BanAt > 0f && s.GoneAt > 0f && s.GoneAt - s.BanAt >= 3.5f && s.GoneAt - s.BanAt <= 12f, s.GoneAt > 0f ? $"{s.GoneAt - s.BanAt:F1} s" : "never left");
            Check("the host doesn't show the ban message", BannerAt(msg, 0f) < 0f, BannersSince(s.BanAt > 0f ? s.BanAt - 1f : 0f));
            Check("its rejoin is refused at authentication (Host Tools' 'refused banned')", s.RefusedAt > 0f, s.RefusedAt > 0f ? $"{s.RefusedAt - s.GoneAt:F0} s after it left" : "no refusal seen");
            Check("no player of theirs got in while banned", !s.InWhileBanned);
            Check("bans.json still holds the ban at the refusal", s.JsonAtRefusal.Contains("\"" + ip + "\""), Cut(s.JsonAtRefusal, 200));
            string unbanSaid = s.UnbanAt > 0f ? Said(s.UnbanFrom) : "";
            Check("console 'unban <address>' lifts it: bans.json and IsBanned agree", s.UnbanAt > 0f && unbanSaid.Contains("Unbanned") && !s.BannedAfterUnban && !s.JsonAfterUnban.Contains("\"" + ip + "\""),
                $"{Cut(unbanSaid, 200)}; IsBanned {s.BannedAfterUnban}; {Cut(s.JsonAfterUnban, 200)}");
            var audit = HostSide.AuditSince(s.Mark);
            Check("the audit log has the ban with its reason, the refusal and the unban",
                audit.Any(a => a.Action == "ban" && a.Reason == reason && a.Target.Contains(ip)) && audit.Any(a => a.Action == "refused banned") && audit.Any(a => a.Action == "unban" && a.Target.Contains(ip)),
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
            bool here = Chainloader.PluginInfos.ContainsKey(CheatsMenuGuid);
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
            int start = Array.IndexOf(all, w.GetCurrentWeatherData());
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
                int weather = Array.IndexOf(all, w.GetCurrentWeatherData());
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

        // ================================================================== client

        protected override IEnumerator ClientStep(string name, string arg, Action<string> detail)
        {
            switch (name)
            {
                case "guests": yield return ClientGuests(int.Parse(arg), detail); break;
                case "whoami": ClientWhoAmI(detail); break;
                case "after-drop": yield return ClientAfterDrop(int.Parse(arg.Split('|')[0]), arg.Contains("|") ? arg.Substring(arg.IndexOf('|') + 1) : null, detail); break;
                case "kicked": yield return ClientKicked(arg, detail); break;
                case "phonebox-find": ClientFindBox(detail); break;
                case "phonebox-first": yield return ClientBoxFirst(uint.Parse(arg), detail); break;
                case "phonebox-again": { var a = arg.Split('|'); yield return ClientBoxAgain(uint.Parse(a[0]), uint.Parse(a[1]), detail); break; }
                case "travel": yield return ClientTravel(arg, detail); break;
                case "banned": yield return ClientBanned(arg, detail); break;
                case "cm-loaded": StepData(Chainloader.PluginInfos.ContainsKey(CheatsMenuGuid) ? "1" : "0"); break;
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
            yield return Until(() => !Net.IsOnlineClient || OnMainMenu, 30f, off);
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
            string ip = NetHostIp.Value;
            int port = NetPort.Value;
            SaveGameManager.Instance.SetActiveSlot(s =>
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
            FindObjectsOfType<TelephoneBox>().FirstOrDefault(b => b && b.networkObject != null && b.networkObject.GetNetworkID() == id);

        private static PlayerVehicle FindVehicle(uint id) =>
            FindObjectsOfType<PlayerVehicle>().FirstOrDefault(v => v && v.networkObject != null && v.networkObject.GetNetworkID() == id);

        private static int VehiclesNear(Vector3 at, float r) =>
            FindObjectsOfType<PlayerVehicle>().Count(v => v && v.networkObject != null && Vector3.Distance(v.transform.position, at) <= r);

        // TelephoneBox.vehicleSpawnTransform is private.
        private static Vector3? SpawnPoint(TelephoneBox box) =>
            AccessTools.Field(typeof(TelephoneBox), "vehicleSpawnTransform")?.GetValue(box) is Transform t && t ? t.position : (Vector3?)null;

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
            var display = FindObjectOfType<TelephoneBoxVehicleDisplay>();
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

        private static VehicleAssetReference AnyVehicle(TelephoneBox box)
        {
            var data = AccessTools.Field(typeof(TelephoneBox), "avaliableVehiclesData")?.GetValue(box) as VehiclesScriptableObject;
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
            var box = FindObjectsOfType<TelephoneBox>().Where(b => b && b.networkObject != null && b.GetActionEnterExitInteract())
                .OrderBy(b => Vector3.Distance(b.transform.position, at)).FirstOrDefault();
            Check("client: a phone box is loaded here", box != null);
            if (!box) return;
            uint id = box.networkObject.GetNetworkID();
            StepData(id.ToString());
            detail($"phone box {id}, {Vector3.Distance(box.transform.position, at):F0} m away");
        }

        private IEnumerator ClientBoxFirst(uint boxId, Action<string> detail)
        {
            var pc = LocalPc(0);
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
            string how = RequestVehicle(box, pc);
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

        private IEnumerator ClientBoxAgain(uint boxId, uint vehId, Action<string> detail)
        {
            var pc = LocalPc(0);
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
            string how = RequestVehicle(box, pc);
            Info($"client: second vehicle request: {how ?? "nothing to ask for"}");
            var b = new Outcome();
            yield return Until(() => BannerAt(x => x.StartsWith(WaitBanner, StringComparison.Ordinal), t) >= 0f, 10f, b);
            Check("client: the second request is refused with the wait banner", b.Ok, BannersSince(t));
            var e = new Outcome();
            yield return Until(() => act.GetDriverController() != pc && !Seated(pc), 10f, e);
            Check("client: and it's let out of the phone box, not left sitting in it", e.Ok, $"{e.Seconds:F1} s; seated {Seated(pc)}");
            yield return Wait(6f);   // a spawn takes a second or two
            Check("client: no new vehicle: the first is still there and this player isn't in one", FindVehicle(vehId) != null && VehicleOf(pc) == null,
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
                yield return Wait(0.6f);   // the game's prompt buttons ignore clicks for 0.3 s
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

        private static string ButtonText(Button b)
        {
            var t = b ? b.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            return t ? t.GetParsedText().Trim() : "";
        }

        // ---------------------------------------------------------------- travel, client side

        /// <summary>The start of the game's own decline text ("The following players had an error:" in English).</summary>
        private static string DeclinedPrefix()
        {
            try
            {
                var s = UnitySingleton<PersistentContentManager>.Instance.GetErrorData().sceneRequirement_TheirPrompt_Error.GetLocalizedString();   // the requester gets DisplayTheirs (run 1: MyPrompt reads "An error occurred")
                int i = s.IndexOf('{');
                s = (i >= 0 ? s.Substring(0, i) : s).Replace('\n', ' ').Trim();
                return s.Length > 0 ? s : "had an error";
            }
            catch (Exception e) { Info("client: the game's decline text can't be read (" + e.Message + "); looking for the English one"); return "had an error"; }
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
            string expect = DeclinedPrefix(), shown = null;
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
                $"after {dec.Seconds:F1} s: '{shown ?? PromptText(pc)}'; the game's decline starts '{expect}'");
            var b = new Outcome();
            yield return Until(() => BannerAt(refusedText, yes) >= 0f, 10f, b);
            Check("client: Host Tools' banner gives the reason", b.Ok, BannersSince(yes));
            yield return Shot("client-travel-refused");
            yield return Wait(8f);
            Check("client: still on the island", ModWorld.Kind == WorldKind.Island && IslandLoaded, $"{ModWorld.Kind}");
            if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) yield return ClickPrompt(pc, 0);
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
            if (BasicPrompt(pc) && BasicPrompt(pc).IsShowing()) yield return ClickPrompt(pc, 0);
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
    }
}
