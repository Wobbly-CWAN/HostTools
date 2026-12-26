// HostToolsEosTest: Host Tools with a client from another platform, over the Crossplay exe's EOS transport. Never released.
// The host (this test, Wobbly Life_EOS.exe with Host Tools) hosts a real online game, friends-only, as a custom game, and
// publishes the session's invite code as <game folder>/hosttools-invite.txt. An orchestration script copies it to the other PC,
// where a plain client (the Game Pass build on the laptop, driven by its own plugin) joins with the code: friends-only only
// filters the browser list, the session itself is always PublicAdvertised. The client rejoins by itself after each disconnect
// until <game folder>/hosttools-done.txt reaches it.
//
// In order: the roster (the client's PC has an Epic ID, a ProductUserId that isn't the host's), a private banner to the
// client's PC that the host never shows, kickpc with a message and the rejoin, ban with a message, the next join refused at
// authentication, unban and the rejoin. Then the done file, 20 s, leave.
//
// GameCore XUID guard (the client is the Game Pass build): each join must log applied, the refused join dropped, and
// every EOSSessionManager.UpdateSession_GameCoreXUID value the host writes is logged.
//
// Stranger guard: the first remote connection is "the client" (its Epic ID); every other remote connection is disconnected at
// once (never the host's own), and joins are closed with Host Tools while no rejoin is expected.
//
// Data safety: bans.json, audit.log and their .bak/.tmp/.1 files are copied aside before the run and put back after; every
// Host Tools setting the test changes is put back in Restore.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HawkNetworking;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;

namespace HostToolsEosTest
{
    [BepInPlugin(Guid, "Host Tools EosTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [BepInDependency(ModGuid)]
    public class EosTest : SelfTestPlugin
    {
        public const string Guid = "cwan.hosttools.eostest";
        public const string ModGuid = "cwan.hosttools";
        private const string InviteFileName = "hosttools-invite.txt", DoneFileName = "hosttools-done.txt";

        protected override bool AutoPatch => false;
        protected override float WorldLimit => 3600f;

        private readonly ConfigEntry<float> _clientWait, _rejoinWait;
        private readonly ConfigEntry<bool> _closeJoins;

        private static readonly List<string> Console = new List<string>();
        private static readonly List<(float at, string text)> Banners = new List<(float, string)>();
        private static readonly List<string> Errors = new List<string>();
        private static readonly HashSet<string> LoggedOnce = new HashSet<string>();
        private static readonly GuardLog Guarded = new GuardLog();
        private Harmony _xuidLogger;

        private ConfigFile _cfg;
        private readonly Dictionary<ConfigEntryBase, object> _saved = new Dictionary<ConfigEntryBase, object>();
        private readonly List<(string file, string backup)> _backups = new List<(string, string)>();
        private bool _filesBackedUp;
        private SaveOptionsData _opts;
        private bool _wasFriendsOnly, _optsChanged;
        private readonly List<string> _events = new List<string>();
        private Action<HostTools.Api.PlayerActionArgs> _onKicked, _onBanned;

        private HawkNetworkManager _hn;
        private string _clientId, _myId;
        private bool _guarding, _doneWritten;
        private readonly List<string> _strangers = new List<string>();

        public EosTest()
        {
            _clientWait = BindConfig("EosTest", "ClientWait", 1200f, "Seconds to wait for the client's first join after the invite code is published.");
            _rejoinWait = BindConfig("EosTest", "RejoinWait", 180f, "Seconds to wait for each rejoin (after the kick, the refusal, the unban).");
            _closeJoins = BindConfig("EosTest", "CloseJoinsBetween", true, "Close joins with Host Tools while no rejoin is expected (an extra guard against strangers).");
        }

        protected override IEnumerator WorldChecks() { yield break; }   // Run does everything: hosting is part of the test

        private static float Now => Time.realtimeSinceStartup;
        private static string InvitePath => Path.Combine(Paths.GameRootPath, InviteFileName);
        private static string DonePath => Path.Combine(Paths.GameRootPath, DoneFileName);
        private static string HostToolsFolder => Path.Combine(Paths.ConfigPath, "HostTools");
        private static string BansPath => Path.Combine(HostToolsFolder, "bans.json");

        // ================================================================== run

        protected override IEnumerator Run()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(WatchBanners());
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            DeleteOwnFiles();
            var o = new Outcome();
            yield return Until(() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); Finish(); yield break; }
            if (!Setup()) { Finish(); yield break; }

            yield return Guard("host online, friends-only, custom, and publish the invite code", HostOnline(), 420f);
            if (_hn != null)
            {
                _guarding = true;
                StartCoroutine(StrangerGuard());
                yield return Guard("the client joins by the invite code", WaitForClient(), _clientWait.Value + 200f);
                if (ClientPc() != null)
                {
                    yield return Guard("roster", RosterChecks(), 120f);
                    yield return Guard("a private banner to the client's PC", PrivateBanner(), 60f);
                    yield return Guard("kickpc with a message, then the rejoin", KickCase(), _rejoinWait.Value + 200f);
                    if (ClientPc() != null) yield return Guard("ban with a message, the refused join, unban, the rejoin", BanCase(), 3f * _rejoinWait.Value + 200f);
                    else Check("the client is in for the ban case", false, "it didn't come back after the kick");
                    yield return Guard("audit hygiene", AuditHygiene(), 30f);
                }
            }
            WriteDone();
            if (_hn != null)
            {
                Info("waiting 20 s before leaving, so the client sees the done file");
                yield return Wait(20f);
                yield return Guard("leave", Leave(), 200f);
            }
            if (_strangers.Count > 0) Info("stranger guard turned away: " + string.Join(", ", _strangers));
            lock (Errors) foreach (var l in Errors) Info("error during run: " + l);
            Application.logMessageReceived -= OnLog;
            Finish();
        }

        private DateTime _runMark;

        private bool Setup()
        {
            _runMark = DateTime.UtcNow.AddSeconds(-1);
            if (!Chainloader.PluginInfos.TryGetValue(ModGuid, out var pi) || pi.Instance == null) { Check("Host Tools is loaded", false); return false; }
            Check("Host Tools is loaded", true, pi.Metadata.Version.ToString());
            _cfg = pi.Instance.Config;
            Check("Host Tools reports API version 1", HostTools.Api.ApiVersion == 1, HostTools.Api.ApiVersion.ToString());
            bool crossplayExe = AccessTools.TypeByName("EOSSessionManager") != null;
            Check("this is the Crossplay exe (EOSSessionManager is there)", crossplayExe);
            if (!crossplayExe) return false;
            foreach (var g in ModPatches.Of(pi.Instance)) Check($"patch group '{g.Name}' is on", g.Active, g.Error ?? "");
            Check("Host Tools has the patch group 'GameCore XUID guard'", ModPatches.Of(pi.Instance).Any(g => g.Name == "GameCore XUID guard"));
            Guarded.Source = pi.Metadata.Name;
            BepInEx.Logging.Logger.Listeners.Add(Guarded);
            LogXuidWrites();
            try { BackUpHostToolsFiles(); }
            catch (Exception e) { Check("bans.json and the audit log are backed up", false, e.Message); return false; }   // nothing runs without the backup
            Set("Dev", "TreatEveryHostAsCustom", true);
            Set("Announce", "Repeat", false);   // no timed banner during the banner checks
            _onKicked = a => _events.Add($"kicked|{a.Platform}:{a.Id}|{a.Reason}|{a.By}");
            _onBanned = a => _events.Add($"banned|{a.Platform}:{a.Id}|{a.Reason}|{a.By}");
            HostTools.Api.PlayerKicked += _onKicked;
            HostTools.Api.PlayerBanned += _onBanned;
            return true;
        }

        /// <summary>Logs every value the host writes into the session's GAMECORE_XUID.</summary>
        private void LogXuidWrites()
        {
            try
            {
                var m = AccessTools.Method(AccessTools.TypeByName("EOSSessionManager"), "UpdateSession_GameCoreXUID");
                _xuidLogger = new Harmony(Guid + ".xuid");
                _xuidLogger.Patch(m, postfix: new HarmonyMethod(typeof(EosTest), nameof(XuidWritten)));
                Check("the host's GAMECORE_XUID writes are logged", true);
            }
            catch (Exception e) { Check("the host's GAMECORE_XUID writes are logged", false, e.GetBaseException().Message); }
        }

        private static void XuidWritten(string gameCoreXUID)
        {
            if (!string.IsNullOrEmpty(gameCoreXUID)) _xuidNonEmptyWrites++;
            Info($"UpdateSession_GameCoreXUID('{gameCoreXUID}') at {Time.realtimeSinceStartup:F1} s");
        }

        private static int _xuidNonEmptyWrites;

        private void Set<T>(string section, string key, T value)
        {
            if (!_cfg.TryGetEntry<T>(section, key, out var e)) { Check($"Host Tools has the setting {section}.{key}", false); return; }
            if (!_saved.ContainsKey(e)) _saved[e] = e.Value;
            e.Value = value;
        }

        protected override void Restore()
        {
            _guarding = false;
            try { BepInEx.Logging.Logger.Listeners.Remove(Guarded); _xuidLogger?.UnpatchSelf(); }
            catch (Exception e) { Info("removing the XUID logging failed: " + e.Message); }
            try { WriteDone(); } catch (Exception e) { Info("writing the done file failed: " + e.Message); }
            try { if (_onKicked != null) HostTools.Api.PlayerKicked -= _onKicked; if (_onBanned != null) HostTools.Api.PlayerBanned -= _onBanned; }
            catch (Exception e) { Info("unwatching Host Tools' events failed: " + e.Message); }
            foreach (var kv in _saved)
            {
                try { kv.Key.BoxedValue = kv.Value; }
                catch (Exception e) { Info($"couldn't put back {kv.Key.Definition}: {e.Message}"); }
            }
            if (_saved.Count > 0) Info($"put back {_saved.Count} Host Tools settings: {string.Join(", ", _saved.Keys.Select(k => k.Definition.Section + "." + k.Definition.Key))}");
            if (_opts != null && _optsChanged) { _opts.bOnlyFriends = _wasFriendsOnly; Info($"put back the game's friends-only option ({_wasFriendsOnly})"); }
            if (_clientId != null)
            {
                try { if (HostTools.Api.IsBanned("Epic", _clientId)) HostTools.Api.Unban("Epic", _clientId, "eostest restore"); }
                catch (Exception) { }
            }
            PutBackHostToolsFiles();
        }

        // ---------------------------------------------------------------- Host Tools' files

        // A ban or unban rewrites bans.json.bak (and may leave bans.json.tmp); a full audit.log rotates into audit.1.log. Each is
        // copied aside before the run and put back after; a file that wasn't there before is deleted.
        private static readonly string[] HostToolsFiles = { "bans.json", "bans.json.bak", "bans.json.tmp", "audit.log", "audit.1.log" };

        private void BackUpHostToolsFiles()
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(HostToolsFolder);
            foreach (var name in HostToolsFiles)
            {
                string file = Path.Combine(HostToolsFolder, name);
                string to = null;
                if (File.Exists(file)) { to = file + ".eostest-" + stamp; File.Copy(file, to, true); }
                _backups.Add((file, to));
            }
            _filesBackedUp = true;
            Info("backed up: " + string.Join(", ", _backups.Select(b => $"{Path.GetFileName(b.file)} {(b.backup != null ? "-> " + Path.GetFileName(b.backup) : "(none)")}")));
        }

        private void PutBackHostToolsFiles()
        {
            if (!_filesBackedUp) return;
            foreach (var (file, backup) in _backups)
            {
                try
                {
                    if (backup != null) { File.Copy(backup, file, true); File.Delete(backup); }
                    else if (File.Exists(file)) File.Delete(file);   // the test made it
                }
                catch (Exception e) { Info($"couldn't put back {file}: {e.Message} (the backup is {backup})"); }
            }
            _filesBackedUp = false;
            // The running mod reads the restored file again (its internal BanStore.Load).
            try { typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null); }
            catch (Exception e) { Info("reloading bans.json failed: " + e.Message); }
        }

        // ---------------------------------------------------------------- the files the orchestration reads

        private static void DeleteOwnFiles()
        {
            foreach (var f in new[] { InvitePath, DonePath })
                try { if (File.Exists(f)) { File.Delete(f); Info("deleted an old " + Path.GetFileName(f)); } }
                catch (Exception e) { Info($"couldn't delete the old {f}: {e.Message}"); }
        }

        private static void WriteAtomically(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private void WriteDone()
        {
            if (_doneWritten) return;
            _doneWritten = true;
            WriteAtomically(DonePath, DateTime.UtcNow.ToString("o") + "\n");
            Info("wrote " + DonePath + ": the client stops rejoining and quits");
        }

        // ================================================================== hosting

        private IEnumerator HostOnline()
        {
            _opts = SaveGameManager.Instance.GetOptionsData();
            _wasFriendsOnly = _opts.bOnlyFriends;
            Info($"options: bUseCrossPlay {_opts.bUseCrossPlay}, bOnlyFriends {_opts.bOnlyFriends}");
            Check("crossplay is on in the game's options (bUseCrossPlay)", _opts.bUseCrossPlay);
            _opts.bOnlyFriends = true;
            _optsChanged = true;
            HawkNetworkManager.DefaultInstance.SetPublicType(HawkPublicType.FriendsOnly);   // the session is created from the manager's value
            int slot = SaveSlot.Value;
            Info($"hosting save slot {slot} online, friends-only, as a custom game");
            try { SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot); }
            catch (Exception e) { Check("hosting starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => IslandLoaded && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, 240f, o);
            var hn = HawkNetworkManager.DefaultInstance;
            Check("hosts online and the island loads", o.Ok && hn != null && hn.IsServer() && !hn.IsOffline(),
                $"{o.Seconds:F0} s; manager {hn?.GetType().Name}; server {hn?.IsServer()}; offline {hn?.IsOffline()}");
            if (!o.Ok || hn == null || hn.IsOffline()) yield break;
            try { hn.SetPublicType(HawkPublicType.FriendsOnly); } catch (Exception e) { Info("SetPublicType failed: " + e.Message); }
            var cross = AccessTools.Field(hn.GetType(), "CrossplayEnabled")?.GetValue(hn);
            Check("the EOS manager has crossplay on (CrossplayEnabled)", cross is bool cb && cb, $"{cross ?? "no field"}");
            Info($"host: GetLocalCrossPlayPlatform {SafeText(() => GameInstance.GetLocalCrossPlayPlatform().ToString())}; max players {hn.GetMaxPlayerCount()}");

            string code = null;
            var c = new Outcome();
            yield return Until(() => !string.IsNullOrEmpty(code = InviteCode()), 90f, c);
            Check("the EOS session has an invite code (EOSSessionManager.InviteCode)", c.Ok, c.Ok ? code : "none after 90 s");
            if (!c.Ok) yield break;
            _myId = OwnProductUserId();
            Info($"host: own ProductUserId {_myId ?? "unknown"}");
            try { WriteAtomically(InvitePath, code + "\n"); }
            catch (Exception e) { Check("the invite code is written for the orchestration", false, e.Message); yield break; }
            Check("the invite code is written for the orchestration", File.Exists(InvitePath), InvitePath);
            _hn = hn;   // from here on the stranger guard runs; the code is read only now: browsing lobbies would overwrite it
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(3f);
            yield return SkipDialogs();
            yield return Answers("players", "[host's PC]", "joins open");
        }

        // ================================================================== the client

        private IEnumerator WaitForClient()
        {
            Info($"waiting up to {_clientWait.Value / 60f:F0} min for a remote player");
            var o = new Outcome();
            yield return Until(() => ClientPc() != null, _clientWait.Value, o);
            Check($"a remote player joins with the invite code within {_clientWait.Value / 60f:F0} min", o.Ok,
                $"{o.Seconds:F0} s; client {_clientId ?? "none"}; strangers turned away {_strangers.Count}");
            if (!o.Ok) yield break;
            yield return Settle("the first join");
            CheckXuidApplied("the first join", 0);
            yield return Shot("client-in");
            SetJoinsClosed(true, "the client is in; no join expected until the kick");
        }

        /// <summary>After a join: the client's character spawns, then a pause while it finishes loading, so its banners land.</summary>
        private IEnumerator Settle(string what)
        {
            var o = new Outcome();
            yield return Until(() => { var pc = ClientPc(); return pc != null && pc.GetPlayerCharacter() != null; }, 120f, o);
            Info($"{what}: the client's character {(o.Ok ? "is there" : "didn't spawn in 120 s")} ({o.Seconds:F0} s); settling 15 s");
            yield return Wait(15f);
        }

        // ---------------------------------------------------------------- roster

        private IEnumerator RosterChecks()
        {
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var remote = rows.Where(r => !r.HostPc).ToList();
            Check("console 'players' marks the host's PC", rows.Any(r => r.HostPc) && _lastHeaders.Count(h => h.Contains("[host's PC]")) == 1, string.Join(" | ", _lastHeaders));
            var ids = remote.Select(r => r.Id).Distinct().ToList();
            Check("the client's PC is listed once, with an Epic platform ID", remote.Count >= 1 && ids.Count == 1 && ids[0].StartsWith("Epic:"), Lines(rows));
            string id = ids.Count == 1 && ids[0].StartsWith("Epic:") ? ids[0].Substring("Epic:".Length) : null;
            Check("the ID looks like an EOS ProductUserId (32 hex digits)", id != null && Regex.IsMatch(id, "^[0-9a-fA-F]{32}$"), id ?? "none");
            Check("it is the client connection's ID", id != null && id == _clientId, $"listed {id ?? "none"}; connection {_clientId}");
            Check("it differs from the host's own ProductUserId", id != null && _myId != null && !string.Equals(id, _myId, StringComparison.OrdinalIgnoreCase),
                $"client {id ?? "none"}; host {_myId ?? "unknown"}");
            var pc = ClientPc();
            if (pc != null)
                Info($"client: name '{SafeText(pc.GetPlayerName)}', ReportedPlatform {SafeText(() => pc.GetCrossPlayPlatform().ToString())}, " +
                     $"PlatformUserId '{SafeText(() => pc.PlatformUserId)}', players on its PC {remote.Count}");
            Check("the API agrees the client isn't banned", !HostTools.Api.IsBanned("Epic", _clientId ?? ""));
        }

        // ---------------------------------------------------------------- private banner

        private IEnumerator PrivateBanner()
        {
            string text = "Host Tools cross-platform test: private banner " + UnityEngine.Random.Range(100, 1000);
            float t = Now;
            var client = Net.Players.FirstOrDefault(p => !p.IsLocal);
            var r = client == null ? ModSendResult.Failed : ModNotify.Banner(this, client, text);
            bool sent = r == ModSendResult.Queued;
            Check("the toolkit's banner (as Host Tools sends it) goes to the client's PC", sent, r.ToString());
            Info($"private banner sent: '{text}' (the client's log should show it)");
            yield return Wait(8f);
            Check("the host never shows the private banner", BannerAt(text, t - 1f) < 0f, BannersSince(t - 1f));
        }

        // ---------------------------------------------------------------- kick

        private IEnumerator KickCase()
        {
            SetJoinsClosed(false, "the client rejoins after the kick");
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null) { Check("console 'players' lists the client's first player", false, Lines(rows)); yield break; }
            const string reason = "eostest kick reason", msg = "Host Tools test: please step out for a moment";
            int ev = _events.Count, from = ConsoleCount;
            var mark = DateTime.UtcNow.AddSeconds(-1);
            int xuidFrom = Guarded.Count;
            Cmd($"kickpc {first.Number} \"{reason}\" --say \"{msg}\"");
            float kickAt = Now;
            var gone = new Outcome();
            yield return Until(ClientGone, 30f, gone);
            string said = Said(from);
            Check("console 'kickpc <client> reason --say message' names the whole PC and the delay", said.Contains("whole PC") && said.Contains("after the message"), Cut(said, 300));
            Check("the client leaves 3.5 to 12 s after the kick (the message goes first)", gone.Ok && gone.Seconds >= 3.5f && gone.Seconds <= 12f,
                gone.Ok ? $"{gone.Seconds:F1} s" : "still connected after 30 s");
            Check("the host doesn't show the kick message", BannerAt(msg, kickAt - 1f) < 0f, BannersSince(kickAt - 1f));
            var audit = AuditSince(mark);
            Check("the audit log has 'kick pc' with the client's Epic ID and the reason",
                audit.Any(a => a.Action == "kick pc" && a.Target.Contains("Epic:" + _clientId) && a.Reason == reason), string.Join(" | ", audit.Select(a => a.ToString())));
            Check("Api.PlayerKicked fires with Epic, the ID and the reason", _events.Skip(ev).Any(e => e.StartsWith($"kicked|Epic:{_clientId}|{reason}|")),
                string.Join(" | ", _events.Skip(ev)));
            yield return Rejoin("after the kick", xuidFrom);
        }

        private static void CheckXuidApplied(string when, int from)
        {
            string lines = Guarded.Since(from);
            Check($"Host Tools applies the client's held GameCore XUID on {when}",
                lines.Contains("applied the held GameCore XUID"), Cut(lines, 300));
        }

        private IEnumerator Rejoin(string when, int xuidFrom)
        {
            int strangers = _strangers.Count;
            var back = new Outcome();
            yield return Until(() => ClientPc() != null, _rejoinWait.Value, back);
            Check($"the client rejoins {when} within {_rejoinWait.Value:F0} s, with the same Epic ID", back.Ok,
                $"{back.Seconds:F0} s; other IDs turned away meanwhile: {(_strangers.Count > strangers ? string.Join(", ", _strangers.Skip(strangers)) : "none")}");
            if (!back.Ok) yield break;
            yield return Settle("the rejoin " + when);
            CheckXuidApplied("the rejoin " + when, xuidFrom);
            SetJoinsClosed(true, "the client is back; no join expected for now");
        }

        // ---------------------------------------------------------------- ban

        private IEnumerator BanCase()
        {
            SetJoinsClosed(false, "the banned client's next try must reach authentication");
            var rows = new List<Row>();
            yield return ReadPlayers(rows);
            var first = ClientFirst(rows);
            if (first == null) { Check("console 'players' lists the client's first player", false, Lines(rows)); yield break; }
            const string reason = "eostest ban reason", msg = "Host Tools test: you are banned for a moment";
            int ev = _events.Count, from = ConsoleCount;
            var mark = DateTime.UtcNow.AddSeconds(-1);
            int xuidBanFrom = Guarded.Count;
            Cmd($"ban {first.Number} \"{reason}\" --say \"{msg}\"");
            float banAt = Now;
            string jsonAfterBan = ReadBans();
            bool bannedAfterBan = HostTools.Api.IsBanned("Epic", _clientId);
            var gone = new Outcome();
            yield return Until(ClientGone, 30f, gone);
            string said = Said(from);
            Check("console 'ban <client> reason --say message' takes it", said.Contains("Banned") && said.Contains("after the message"), Cut(said, 300));
            Check("bans.json holds the client's Epic ID and the reason", bannedAfterBan && jsonAfterBan.Contains("\"" + _clientId + "\"") && jsonAfterBan.Contains(reason),
                $"IsBanned {bannedAfterBan}; {Cut(jsonAfterBan, 300)}");
            Check("the client leaves 3.5 to 12 s after the ban (the message goes first)", gone.Ok && gone.Seconds >= 3.5f && gone.Seconds <= 12f,
                gone.Ok ? $"{gone.Seconds:F1} s" : "still connected after 30 s");
            Check("the host doesn't show the ban message", BannerAt(msg, banAt - 1f) < 0f, BannersSince(banAt - 1f));
            Check("Api.PlayerBanned fires with Epic, the ID and the reason", _events.Skip(ev).Any(e => e.StartsWith($"banned|Epic:{_clientId}|{reason}|")),
                string.Join(" | ", _events.Skip(ev)));

            // The client tries again by itself; Host Tools refuses it at authentication.
            bool inWhileBanned = false;
            AuditLine refusal = null;
            float t0 = Now, nextRead = 0f;
            while (Now - t0 < _rejoinWait.Value && refusal == null)
            {
                if (ClientPc() != null) inWhileBanned = true;
                if (Now >= nextRead)
                {
                    nextRead = Now + 0.5f;
                    refusal = AuditSince(mark).FirstOrDefault(a => a.Action == "refused banned");
                }
                yield return null;
            }
            Check("the next join is refused at authentication: Host Tools' 'refused banned' with Epic and the ID",
                refusal != null && refusal.Target.Contains("Epic:" + _clientId), refusal != null ? $"{refusal} ({Now - t0:F0} s after it left)" : $"no refusal in {_rejoinWait.Value:F0} s");
            string jsonAtRefusal = ReadBans();
            int writesAtRefusal = _xuidNonEmptyWrites;
            float t1 = Now;
            while (Now - t1 < 6f) { if (ClientPc() != null) inWhileBanned = true; yield return null; }
            Check("no character of theirs spawns while banned", !inWhileBanned);
            Check("bans.json still holds the ban at the refusal", jsonAtRefusal.Contains("\"" + _clientId + "\""), Cut(jsonAtRefusal, 200));
            string xuidLines = Guarded.Since(xuidBanFrom);
            Check("Host Tools drops the refused client's GameCore XUID", xuidLines.Contains("dropped the GameCore XUID"), Cut(xuidLines, 300));

            int writes = _xuidNonEmptyWrites - writesAtRefusal;
            Check("no GameCore XUID is written to the session between the refusal and the unban", writes == 0, $"{writes} non-empty writes");

            from = ConsoleCount;
            int xuidUnbanFrom = Guarded.Count;
            Cmd("unban " + _clientId);
            yield return Frames(3);
            string unbanSaid = Said(from), jsonAfterUnban = ReadBans();
            bool bannedAfterUnban = HostTools.Api.IsBanned("Epic", _clientId);
            Check("console 'unban <id>' lifts it: the reply, IsBanned and bans.json agree",
                unbanSaid.Contains("Unbanned") && !bannedAfterUnban && !jsonAfterUnban.Contains("\"" + _clientId + "\""),
                $"{Cut(unbanSaid, 200)}; IsBanned {bannedAfterUnban}; {Cut(jsonAfterUnban, 200)}");
            var audit = AuditSince(mark);
            Check("the audit log has the ban with its reason, the refusal and the unban, each with the Epic ID",
                audit.Any(a => a.Action == "ban" && a.Reason == reason && a.Target.Contains("Epic:" + _clientId))
                && audit.Any(a => a.Action == "refused banned" && a.Target.Contains("Epic:" + _clientId))
                && audit.Any(a => a.Action == "unban" && a.Target.Contains("Epic:" + _clientId)),
                string.Join(" | ", audit.Select(a => a.ToString())));
            yield return Rejoin("after the unban", xuidUnbanFrom);
        }

        // ---------------------------------------------------------------- audit hygiene

        private IEnumerator AuditHygiene()
        {
            var audit = AuditSince(_runMark);
            string lines = string.Join(" | ", audit.Select(a => a.ToString()));
            var kicks = audit.Where(a => a.Action == "kick pc").ToList();
            var bans = audit.Where(a => a.Action == "ban").ToList();
            Check("one 'kick pc' line (the kick) and one 'ban' line, each with the Epic ID",
                kicks.Count == 1 && bans.Count == 1 && kicks[0].Target.Contains("Epic:" + _clientId) && bans[0].Target.Contains("Epic:" + _clientId), lines);
            Check("Host Tools' own kick and ban aren't logged again as another mod's", !audit.Any(a => a.Actor.EndsWith(" (mod)")), lines);
            Check("successful commands write only their action line",
                !audit.Any(a => a.Action == "cmd kickpc" || a.Action == "cmd ban" || a.Action == "cmd unban"), lines);
            yield break;
        }

        // ---------------------------------------------------------------- leave

        private IEnumerator Leave()
        {
            Info("leaving to the main menu");
            try { WobblyNetworkManager.Instance?.Disconnect(); UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); }
            catch (Exception e) { Info("leave failed: " + e.Message); }
            yield return Until(() => !IslandLoaded, 60f);
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            Check("back on the main menu", o.Ok, $"{o.Seconds:F0} s");
            _guarding = false;
        }

        // ================================================================== who is who

        private static readonly Dictionary<Type, FieldInfo> RemoteIdFields = new Dictionary<Type, FieldInfo>();

        /// <summary>The Epic ProductUserId of a connection: EOSConnection's private remoteUserId (as Host Tools reads it). Null when none.</summary>
        private static string EpicId(HawkConnection c)
        {
            if (c == null) return null;
            if (!RemoteIdFields.TryGetValue(c.GetType(), out var f)) RemoteIdFields[c.GetType()] = f = FindField(c.GetType(), "remoteUserId");
            string s = f?.GetValue(c)?.ToString();
            return string.IsNullOrEmpty(s) ? null : s;
        }

        private HawkConnection ClientConnection()
        {
            var hn = _hn;
            if (hn == null || _clientId == null) return null;
            return hn.GetPlayers().FirstOrDefault(c => c != null && !c.Me && !c.IsHost && EpicId(c) == _clientId);
        }

        /// <summary>The client's first player, once its character controller exists on the host.</summary>
        private PlayerController ClientPc()
        {
            if (_clientId == null) return null;
            foreach (var p in Net.Players)
            {
                if (p.IsLocal || p.LocalPlayerId != 0) continue;
                var pc = p.GameController as PlayerController;
                var owner = pc != null && pc.networkObject != null ? pc.networkObject.GetOwner() : null;
                if (owner != null && !owner.Me && EpicId(owner) == _clientId) return pc;
            }
            return null;
        }

        private bool ClientGone() => ClientConnection() == null && ClientPc() == null;

        /// <summary>
        /// The first remote connection becomes the client. Any other remote connection is disconnected at once, through the game's
        /// kick, never the host's own connection.
        /// </summary>
        private IEnumerator StrangerGuard()
        {
            var lastKick = new Dictionary<HawkConnection, float>();
            while (_guarding)
            {
                try
                {
                    var hn = _hn;
                    if (hn != null && hn.IsServer() && !hn.IsOffline())
                        foreach (var c in hn.GetPlayers().ToList())
                        {
                            if (c == null || c.Me || c.IsHost) continue;
                            string id = EpicId(c);
                            if (_clientId == null)
                            {
                                if (id == null) continue;
                                _clientId = id;
                                Info($"the first remote connection is the client: '{c.Name}', Epic ID {id}");
                                continue;
                            }
                            if (id == _clientId) continue;
                            if (lastKick.TryGetValue(c, out var t) && Now - t < 2f) continue;
                            if (!lastKick.ContainsKey(c))
                            {
                                _strangers.Add($"'{c.Name}' {id ?? "no Epic ID"}");
                                Info($"stranger guard: another remote connection '{c.Name}' ({id ?? "no Epic ID"}); disconnecting it");
                            }
                            lastKick[c] = Now;
                            if (WobblyNetworkManager.InstanceExists) WobblyNetworkManager.Instance.KickPlayer(c);
                        }
                }
                catch (Exception e) { LogOnce("stranger guard: " + e.GetBaseException().Message); }
                yield return null;
            }
        }

        private void SetJoinsClosed(bool closed, string why)
        {
            if (!_closeJoins.Value) return;
            try
            {
                var m = typeof(HostTools.Api).Assembly.GetType("HostTools.Joins")?.GetMethod("SetClosed", BindingFlags.NonPublic | BindingFlags.Static);
                if (m == null) { LogOnce("Host Tools has no Joins.SetClosed: the close-joins guard is off"); return; }
                m.Invoke(null, new object[] { closed, "eostest" });
                Info($"joins {(closed ? "closed" : "open")} ({why})");
            }
            catch (Exception e) { LogOnce("closing joins failed: " + e.GetBaseException().Message); }
        }

        private static string InviteCode()
        {
            var p = AccessTools.TypeByName("EOSSessionManager")?.GetProperty("InviteCode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            return p?.GetValue(null, null) as string;
        }

        private static string OwnProductUserId()
        {
            try
            {
                var ui = AccessTools.TypeByName("EOSUserInterface");
                object user = ui?.GetProperty("LocalUser", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null, null);
                if (user == null) return null;
                object id = user.GetType().GetProperty("ProductId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(user, null)
                            ?? FindField(user.GetType(), "productId")?.GetValue(user);
                return id?.ToString();
            }
            catch (Exception e) { LogOnce("reading the host's ProductUserId failed: " + e.GetBaseException().Message); return null; }
        }

        // ================================================================== console and roster

        private sealed class Row
        {
            public int Number, Guest;
            public string Name, Id;
            public bool HostPc;
            public override string ToString() => $"{Number}. {Name} {Id}{(HostPc ? " [host's PC]" : "")}{(Guest > 0 ? $" [guest {Guest}]" : "")}";
        }

        // Commands.Players groups by PC:
        //   "  PC 2: Epic:0002..., 1 player"  /  "  PC 1: no platform ID [host's PC], 1 player"
        //   "    3. Developer_1  [guest 2]"
        private static readonly Regex PcLine = new Regex(@"^\s*PC\s+\d+:\s(.*?)(\s\[host's PC\])?,\s(\d+)\splayers?\s*$");
        private static readonly Regex RowLine = new Regex(@"^\s+(\d+)\.\s(.*?)((?:\s\s\[[^\]]*\])*)\s*$");
        private readonly List<string> _lastHeaders = new List<string>();

        private IEnumerator ReadPlayers(List<Row> rows)
        {
            rows.Clear();
            _lastHeaders.Clear();
            int from = ConsoleCount;
            Cmd("players");
            yield return Frames(3);
            string id = null; bool hostPc = false;
            foreach (var line in Said(from).Split('\n'))
            {
                var h = PcLine.Match(line);
                if (h.Success) { id = h.Groups[1].Value; hostPc = h.Groups[2].Success; _lastHeaders.Add(line.Trim()); continue; }
                var m = RowLine.Match(line);
                if (!m.Success || id == null) continue;
                var g = Regex.Match(m.Groups[3].Value, @"\[guest (\d+)\]");
                rows.Add(new Row { Number = int.Parse(m.Groups[1].Value), Name = m.Groups[2].Value, Id = id, HostPc = hostPc, Guest = g.Success ? int.Parse(g.Groups[1].Value) : 0 });
            }
            Info("players: " + Lines(rows));
        }

        private Row ClientFirst(List<Row> rows) => rows.FirstOrDefault(r => !r.HostPc && r.Guest == 0 && r.Id == "Epic:" + _clientId);

        private static string Lines(List<Row> rows) => string.Join(" | ", rows);

        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { L.LogError("[selftest] command '" + line + "' threw " + e); }
        }

        private IEnumerator Answers(string line, params string[] expect)
        {
            int from = ConsoleCount;
            Cmd(line);
            yield return Frames(3);
            string said = Said(from);
            var missing = expect.Where(x => said.IndexOf(x, StringComparison.OrdinalIgnoreCase) < 0).ToList();
            Check($"console '{line}' answers", said.Length > 0 && missing.Count == 0,
                (missing.Count > 0 ? "missing: " + string.Join(", ", missing) + "; " : "") + Cut(said, 400));
        }

        private static int ConsoleCount { get { lock (Console) return Console.Count; } }

        private static string Said(int from) { lock (Console) return string.Join("\n", Console.Skip(from)); }

        private static void OnLog(string msg, string trace, LogType type)
        {
            if (msg == null) return;
            lock (Console) Console.Add(msg);
            if (type == LogType.Error || type == LogType.Exception) lock (Errors) if (Errors.Count < 40) Errors.Add($"[{type}] {msg}");
        }

        // ================================================================== audit, bans

        /// <summary>One audit entry, copied out so the checks don't hold Host Tools' objects.</summary>
        private sealed class AuditLine
        {
            public DateTime Time;
            public string Actor, Action, Target, Reason;
            public override string ToString() => $"{Time:HH:mm:ss} {Actor}: {Action} [{Target}] ({Reason})";
        }

        private static List<AuditLine> AuditSince(DateTime mark) =>
            HostTools.Api.ReadAudit(100).Where(e => e.Time >= mark)
                .Select(e => new AuditLine { Time = e.Time, Actor = e.Actor, Action = e.Action, Target = e.Target, Reason = e.Reason }).ToList();

        private static string ReadBans()
        {
            try { return File.Exists(BansPath) ? File.ReadAllText(BansPath) : ""; }
            catch (Exception e) { return "(unreadable: " + e.Message + ")"; }
        }

        // ================================================================== GameCore XUID guard

        /// <summary>Host Tools' own log lines about GameCore XUIDs (BepInEx log, which Unity's log callback doesn't see).</summary>
        private sealed class GuardLog : ILogListener
        {
            private readonly List<string> _lines = new List<string>();
            public string Source;

            public void LogEvent(object sender, LogEventArgs e)
            {
                string text = e.Data?.ToString();
                if (text == null || e.Source.SourceName != Source || !text.Contains("GameCore XUID")) return;
                lock (_lines) _lines.Add(text);
            }

            public int Count { get { lock (_lines) return _lines.Count; } }
            public string Since(int from) { lock (_lines) return string.Join(" | ", _lines.Skip(from)); }
            public void Dispose() { }
        }

        // ================================================================== banners

        private static IEnumerator WatchBanners()
        {
            string last = null;
            while (true)
            {
                string now = null;
                try { now = CurrentBanner(); } catch (Exception) { }
                if (now != last)
                {
                    if (!string.IsNullOrEmpty(now))
                    {
                        lock (Banners) Banners.Add((Now, now));
                        Info("banner: " + now.Replace('\n', '|'));
                    }
                    last = now;
                }
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        private static string CurrentBanner()
        {
            foreach (var p in FindObjectsOfType<UINotificationPrompt>())
            {
                if (!p || !p.isActiveAndEnabled) continue;
                var t = p.GetComponentInChildren<TMP_Text>(true);
                if (t) return t.GetParsedText();
            }
            return null;
        }

        private static float BannerAt(string text, float since)
        {
            lock (Banners)
                foreach (var b in Banners)
                    if (b.at >= since && b.text == text) return b.at;
            return -1f;
        }

        private static string BannersSince(float since)
        {
            lock (Banners) return string.Join(" | ", Banners.Where(b => b.at >= since).Select(b => $"'{b.text.Replace('\n', ' ')}' at +{b.at - since:F1} s"));
        }

        // ================================================================== small helpers

        private static void LogOnce(string msg)
        {
            lock (LoggedOnce) if (!LoggedOnce.Add(msg)) return;
            Info(msg);
        }

        private static string SafeText(Func<string> f)
        {
            try { return f() ?? "null"; } catch (Exception e) { return "(" + e.GetBaseException().GetType().Name + ")"; }
        }

        private static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        private static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s.Replace('\n', '|') : s.Substring(0, n).Replace('\n', '|') + "...";
    }
}
