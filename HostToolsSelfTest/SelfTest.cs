// HostToolsSelfTest: in-game self-test for Host Tools (cwan.hosttools), one PC, either exe or Game Pass. Never released.
// It hosts a real online game from the toolkit's Custom Game window (its Host Tools section sets the cap and friends-only, Start,
// then the game's own slot picker), friends-only from creation (LobbyGuard ends the run otherwise), and checks the host side: the Server window, the cap from the config, the live change,
// close joins and its release after leaving, the ban store and the audit log, an announcement, the time and weather locks across a
// forced SetMorning and weather roll, the Tab menu entry, and the console commands. Host Tools is driven as a user would: its
// config, its console commands, its menu rows (KitProbe) and its public API; assertions read the game's own state.
// Auto mode: from the main menu it hosts save slot SaveSlot, runs everything, logs PASS/FAIL and RESULT, puts the settings back, quits.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using HawkNetworking;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;

namespace HostToolsSelfTest
{
    [BepInPlugin(Guid, "Host Tools SelfTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [BepInDependency(ModGuid)]
    public class SelfTest : SelfTestPlugin
    {
        public const string Guid = "cwan.hosttools.selftest";
        public const string ModGuid = "cwan.hosttools";
        private const int TestCap = 12, LiveCap = 6, Settings0Cap = 8;
        private const string TestLobby = "Host Tools test lobby";   // the window's slider moves the cap from 8 to TestCap

        protected override bool AutoPatch => false;
        protected override float WorldLimit => 900f;

        private static readonly List<string> Console = new List<string>();
        private static readonly List<string> NetLog = new List<string>();
        private static readonly List<string> Errors = new List<string>();

        private ConfigFile _cfg;
        private readonly Dictionary<ConfigEntryBase, object> _saved = new Dictionary<ConfigEntryBase, object>();
        private SaveOptionsData _opts;
        private bool _wasFriendsOnly;
        private readonly string _testId = "203.0.113." + UnityEngine.Random.Range(1, 254);   // TEST-NET-3: never a real player

        protected override IEnumerator WorldChecks() { yield break; }   // Run does everything: hosting is part of the test

        private static bool IsCrossplay => AccessTools.TypeByName("EOSSessionManager") != null;

        // ---------------------------------------------------------------- run

        protected override IEnumerator Run()
        {
            Edition.HookUnityLog(OnLog);
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            var signIn = new Outcome();
            yield return WaitForSignIn(signIn);   // Game Pass: the runner clicks the title screen on the kit's "sign-in:" lines
            if (!signIn.Ok) { Finish(); yield break; }
            var o = new Outcome();
            yield return Until(() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); Finish(); yield break; }
            if (!Setup()) { Finish(); yield break; }
            BackUpHostToolsFiles();

            yield return Guard("ban store and audit log", StoreChecks());
            yield return Guard("a 0.1.0 bans.json", LegacyBanFileChecks());
            yield return Guard("console on the main menu", Answers("bans", "bans"));

            // Host online from the Custom Game window: its rows set the cap and friends-only (the game's default lobby is public).
            _opts = SaveGameManager.Instance.GetOptionsData();
            _wasFriendsOnly = _opts.bOnlyFriends;
            string guard = LobbyGuard.Arm();
            Check("the lobby guard is on", guard == null, guard);
            if (guard != null) { Finish(); yield break; }   // never host without it
            StartCoroutine(WatchLobby());
            _opts.bOnlyFriends = false;   // the window's checkbox turns it on, in the manager too
            int slot = SaveSlot.Value;
            Info($"hosting save slot {slot} online from the Custom Game window (cap {TestCap}, friends only); exe {(IsCrossplay ? "Crossplay" : "Steam")}");
            var started = new Outcome();
            yield return Guard("the Custom Game window", CustomGameWindow(slot, started));
            if (!started.Ok) { _opts.bOnlyFriends = true; Finish(); yield break; }
            yield return Until(() => IslandLoaded && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, 240f, o);
            var hn = HawkNetworkManager.DefaultInstance;
            Check("hosts online and the island loads", o.Ok && hn != null && hn.IsServer() && !hn.IsOffline(),
                $"{o.Seconds:F0} s; manager {hn?.GetType().Name}; server {hn?.IsServer()}; offline {hn?.IsOffline()}");
            if (!o.Ok || hn == null || hn.IsOffline()) { Finish(); yield break; }
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(8f);
            yield return SkipDialogs();
            Check("the session is a custom one (ModHostSetup.IsCustomSession) with the picked slot",
                ModHostSetup.IsCustomSession && ModHostSetup.Current != null && ModHostSetup.Current.Slot == slot, $"current slot {ModHostSetup.Current?.Slot}");
            Check("the [Dev] switch is off: the window alone made it custom", !HostToolsSetting<bool>("Dev", "TreatEveryHostAsCustom"));

            yield return Guard("cap from the config", CapChecks(hn));
            yield return Guard("lobby name", LobbyNameChecks(hn));
            yield return Guard("live cap change", LiveCapChecks(hn));
            yield return Guard("console commands", ConsoleChecks());
            yield return Guard("Tab menu and close joins", MenuChecks(hn));
            yield return Guard("the Server window", WindowChecks());
            yield return Guard("announcement", AnnounceCheck());
            yield return Guard("time and weather locks", LockChecks());
            yield return Guard("locks in the empty world", EmptyWorldLocks());
            yield return Guard("leaving releases the joins hold", LeaveChecks(hn));
            yield return Guard("the plain Host button stays vanilla", VanillaChecks(slot));

            Check("friends only from creation to the end, both games", LobbyGuard.Tripped == null && LobbyGuard.Hosted >= 2, $"{LobbyGuard.Tripped}; hosted {LobbyGuard.Hosted}");
            foreach (var l in Errors) Info("error during run: " + l);
            _done = true;
            Finish();
        }

        private bool Setup()
        {
            var mod = PluginInstance(ModGuid) as BaseUnityPlugin;
            if (mod == null) { Check("Host Tools is loaded", false); return false; }
            Check("Host Tools is loaded", true, mod.Info.Metadata.Version.ToString());
            _cfg = mod.Config;
            Check("Host Tools reports API version 1", HostTools.Api.ApiVersion == 1, HostTools.Api.ApiVersion.ToString());
            Set("Dev", "TreatEveryHostAsCustom", false);
            Set("Server", "MaxPlayers", Settings0Cap);
            Set("Server", "LobbyName", "");
            Set("World", "LockTime", false);
            Set("World", "LockWeather", false);
            Set("Announce", "Repeat", false);
            Set("Rules", "TravelStaffOnly", false);
            foreach (var g in ModPatches.Of(mod)) Check($"patch group '{g.Name}' is on", g.Active, g.Error ?? "");
            NoScriptCalls();
            return true;
        }

        // This run has no WobblyScript: Host Tools must say so and load as ever. The line was logged before this plugin
        // existed, so it's read from BepInEx's log file.
        // On Game Pass HarmonyX logs TypeLoadExceptions of its own for game and interop assemblies: only ours count.
        private void NoScriptCalls()
        {
            if (PluginLoaded("cwan.wobblyscript")) { Skip("no script calls without WobblyScript", "WobblyScript is installed"); return; }
            string log;
            try
            {
                using (var file = new FileStream(Path.Combine(Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file)) log = reader.ReadToEnd();
            }
            catch (Exception e) { Check("BepInEx's log can be read", false, e.Message); return; }
            Check("without WobblyScript: 'no script calls' is logged, and nothing failed to load",
                log.Contains("WobblyScript isn't loaded: no script calls")
                && !log.Split('\n').Any(l => l.Contains("TypeLoadException") && (l.Contains("HostTools") || l.Contains("WobblyScript")))
                && !log.Contains("Could not load file or assembly 'WobblyScript"));
        }

        private void Set<T>(string section, string key, T value)
        {
            var e = _cfg[section, key] as ConfigEntry<T>;
            if (e == null) { Check($"Host Tools has the setting {section}.{key}", false); return; }
            if (!_saved.ContainsKey(e)) _saved[e] = e.Value;
            e.Value = value;
        }

        private float? _savedHour;
        private string _savedWeather;
        private string _bansBackup, _auditBackup;

        private T HostToolsSetting<T>(string section, string key) => _cfg[section, key] is ConfigEntry<T> e ? e.Value : default;

        // bans.json and audit.log are copied aside before the test touches them and put back after (data safety; the
        // laptop and desktop runners also restore BepInEx/config, but a run by hand doesn't).
        private void BackUpHostToolsFiles()
        {
            string folder = Path.Combine(Paths.ConfigPath, "HostTools");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            _bansBackup = Copy(Path.Combine(folder, "bans.json"), stamp);
            _auditBackup = Copy(Path.Combine(folder, "audit.log"), stamp);
            Info($"backed up: bans.json {(_bansBackup ?? "(none)")}, audit.log {(_auditBackup ?? "(none)")}");
        }

        private static string Copy(string file, string stamp)
        {
            if (!File.Exists(file)) return null;
            string to = file + ".selftest-" + stamp;
            File.Copy(file, to, true);
            return to;
        }

        private void PutBackHostToolsFiles()
        {
            string folder = Path.Combine(Paths.ConfigPath, "HostTools");
            foreach (var (file, backup) in new[] { (Path.Combine(folder, "bans.json"), _bansBackup), (Path.Combine(folder, "audit.log"), _auditBackup) })
            {
                try
                {
                    if (backup != null) { File.Copy(backup, file, true); File.Delete(backup); }
                    else if (File.Exists(file)) File.Delete(file);   // the test made it
                }
                catch (Exception e) { Info($"couldn't put back {file}: {e.Message} (the backup is {backup})"); }
            }
            try { if (File.Exists(Path.Combine(folder, "bans.json.bak")) && _bansBackup == null) File.Delete(Path.Combine(folder, "bans.json.bak")); } catch (Exception) { }
            // Reload so the running mod matches the restored file.
            typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.Invoke(null, null);
        }

        protected override void Restore()
        {
            if (_savedHour.HasValue && _cfg["World", "LockedHour"] is ConfigEntry<float> h) h.Value = _savedHour.Value;
            if (_savedWeather != null && _cfg["World", "LockedWeather"] is ConfigEntry<string> wt) wt.Value = _savedWeather;
            foreach (var kv in _saved) kv.Key.BoxedValue = kv.Value;
            if (_opts != null) _opts.bOnlyFriends = _wasFriendsOnly;
            try { HostTools.Api.Unban("DirectIp", _testId, "selftest"); } catch (Exception) { }
            PutBackHostToolsFiles();
        }

        // ---------------------------------------------------------------- store

        private IEnumerator StoreChecks()
        {
            string folder = Path.Combine(Paths.ConfigPath, "HostTools");
            string bans = Path.Combine(folder, "bans.json"), audit = Path.Combine(folder, "audit.log");
            var banned = new List<string>();
            Action<HostTools.Api.PlayerActionArgs> onBan = a => banned.Add(a.Platform + ":" + a.Id);
            HostTools.Api.PlayerBanned += onBan;
            var r = HostTools.Api.Ban("DirectIp", _testId, "Self-test player", "self-test ban", "selftest");
            HostTools.Api.PlayerBanned -= onBan;
            Check("a ban by ID is taken", r == HostTools.Api.Result.Done, r.ToString());
            Check("PlayerBanned fires", banned.Contains("DirectIp:" + _testId), string.Join(", ", banned));
            Check("IsBanned says so", HostTools.Api.IsBanned("DirectIp", _testId));
            Check("the 'ip' alias finds the same ban", HostTools.Api.IsBanned("ip", _testId));
            string json = File.Exists(bans) ? File.ReadAllText(bans) : "";
            Check("bans.json holds the ban", json.Contains(_testId) && json.Contains("self-test ban") && json.Contains("Self-test player"), $"{json.Length} chars");
            // Read the file back the way a restart would: the ban must survive it.
            var reload = typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (reload != null) reload.Invoke(null, null);
            Check("the ban survives reloading bans.json", reload != null && HostTools.Api.IsBanned("DirectIp", _testId), reload == null ? "BanStore.Load not found" : "");
            Check("a second ban of the same ID is refused", HostTools.Api.Ban("DirectIp", _testId, "x", "again", "selftest") == HostTools.Api.Result.AlreadyBanned);
            Check("an unknown platform is refused", HostTools.Api.Ban("Floppy", "1", "x", "x") == HostTools.Api.Result.NoPlatformId);
            Check("a malformed ID is refused (an IP must be a full address, a Steam ID 17 digits)",
                HostTools.Api.Ban("DirectIp", "10.1", "x", "x") == HostTools.Api.Result.NoPlatformId && HostTools.Api.Ban("Steam", "12345", "x", "x") == HostTools.Api.Result.NoPlatformId);
            yield return Answers("bans", _testId);
            Cmd("unban " + _testId);
            yield return Frames(3);
            Check("unban by ID lifts it", !HostTools.Api.IsBanned("DirectIp", _testId));
            json = File.Exists(bans) ? File.ReadAllText(bans) : "";
            Check("bans.json no longer holds it, and still has its list", !json.Contains(_testId) && json.Contains("\"bans\""), $"{json.Length} chars");
            Check("unbanning again says not banned", HostTools.Api.Unban("DirectIp", _testId) == HostTools.Api.Result.NotBanned);

            HostTools.Api.Audit("selftest", "self-test entry", _testId, "audit check");
            var newest = HostTools.Api.ReadAudit(5);
            Check("ReadAudit returns the newest entry first", newest.Count > 0 && newest[0].Action == "self-test entry" && newest[0].Target == _testId,
                string.Join(" | ", newest.Select(x => x.ToString())));
            Check("the ban and the unban are in the audit log", HostTools.Api.ReadAudit(10).Any(x => x.Action == "ban" && x.Target.Contains(_testId))
                && HostTools.Api.ReadAudit(10).Any(x => x.Action == "unban" && x.Target.Contains(_testId)));
            string tail = File.Exists(audit) ? string.Join("\n", File.ReadAllLines(audit).AsEnumerable().Reverse().Take(6)) : "";
            Check("audit.log has the lines, tab-separated", tail.Contains("self-test entry\t" + _testId + "\taudit check"), tail.Replace('\t', '|'));
        }

        // ---------------------------------------------------------------- a 0.1.0 bans.json

        private const string LegacyFixture = @"{
  ""version"": 1,
  ""bans"": [
    {""platform"": ""Steam"", ""id"": ""76561197960265729"", ""name"": ""Old Steam ban"", ""when"": ""2026-12-20T10:00:00Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""},
    {""platform"": ""Epic"", ""id"": ""0002ABCDEF0123456789ABCDEF012345"", ""name"": ""Old Epic ban"", ""when"": ""2026-12-20T10:00:01Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""},
    {""platform"": ""DirectIp"", ""id"": ""198.51.100.7"", ""name"": ""Old IPv4 ban"", ""when"": ""2026-12-20T10:00:02Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""},
    {""platform"": ""DirectIp"", ""id"": ""fe80::1%3"", ""name"": ""Old IPv6 ban"", ""when"": ""2026-12-20T10:00:03Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""},
    {""platform"": ""Steam"", ""id"": ""not-an-id"", ""name"": ""Odd Steam ban"", ""when"": ""2026-12-20T10:00:04Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""},
    {""platform"": ""Floppy"", ""id"": ""x"", ""name"": ""Odd platform ban"", ""when"": ""2026-12-20T10:00:05Z"", ""by"": ""selftest"", ""reason"": ""0.1.0 file""}
  ]
}
";

        private IEnumerator LegacyBanFileChecks()
        {
            string bans = Path.Combine(Paths.ConfigPath, "HostTools", "bans.json"), bak = bans + ".bak";
            string before = File.Exists(bans) ? File.ReadAllText(bans) : null, beforeBak = File.Exists(bak) ? File.ReadAllText(bak) : null;
            var reload = typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (reload == null) { Check("BanStore.Load is there", false); yield break; }
            // Guard stops a throwing section, so the put-back is in a finally.
            try
            {
                File.WriteAllText(bans, LegacyFixture, new System.Text.UTF8Encoding(false));
                reload.Invoke(null, null);
                yield return Answers("bans", "Old Steam ban", "Old Epic ban", "Old IPv4 ban", "Old IPv6 ban", "Odd Steam ban", "Odd platform ban");
                Check("its Steam, Epic (in any case) and IPv4 bans still match", HostTools.Api.IsBanned("Steam", "76561197960265729")
                    && HostTools.Api.IsBanned("Epic", "0002abcdef0123456789abcdef012345") && HostTools.Api.IsBanned("DirectIp", "198.51.100.7"));
                Check("a link-local IPv6 ban with a scope matches the address without it", HostTools.Api.IsBanned("DirectIp", "fe80::1"));
                Check("loading doesn't rewrite bans.json", File.ReadAllText(bans) == LegacyFixture);
                yield return Answers("unban not-an-id", "Unbanned");
                yield return Answers("unban Floppy:x", "Unbanned");
                string json = File.ReadAllText(bans);
                Check("the save after it keeps the valid bans and writes the IPv6 one without its scope",
                    json.Contains("\"fe80::1\"") && json.Contains("76561197960265729") && json.Contains("0002ABCDEF0123456789ABCDEF012345") && json.Contains("198.51.100.7")
                    && !json.Contains("%3") && !json.Contains("not-an-id") && !json.Contains("Floppy"), Cut(json, 600));
                var audit = HostTools.Api.ReadAudit(5);
                Check("an unban of a ban whose ID isn't valid is audited", audit.Any(x => x.Action == "unban" && x.Target.Contains("Odd Steam ban")),
                    string.Join(" | ", audit.Select(x => x.ToString())));
            }
            finally
            {
                if (before != null) File.WriteAllText(bans, before, new System.Text.UTF8Encoding(false)); else File.Delete(bans);
                if (beforeBak != null) File.WriteAllText(bak, beforeBak, new System.Text.UTF8Encoding(false)); else File.Delete(bak);
                reload.Invoke(null, null);
            }
            Check("the run's own bans.json is back", !HostTools.Api.IsBanned("Steam", "76561197960265729") && (before == null ? !File.Exists(bans) : File.ReadAllText(bans) == before));
        }

        // ---------------------------------------------------------------- cap

        private IEnumerator CapChecks(HawkNetworkManager hn)
        {
            Check($"the cap from the config reaches GetMaxPlayerCount ({TestCap})", hn.GetMaxPlayerCount() == TestCap, $"{hn.GetMaxPlayerCount()}");
            if (IsCrossplay) yield return EosSessionCheck("after hosting", TestCap);
            else
            {
                Edition.SteamLobby(hn, out object max, out string pmc);
                Check($"the Steam lobby holds {TestCap + 1} members", max is int m && m == TestCap + 1, $"MaxMembers {max}");
                Check($"the Steam lobby says playermaxcount {TestCap}", pmc == TestCap.ToString(), $"'{pmc}'");
            }
        }

        private IEnumerator LiveCapChecks(HawkNetworkManager hn)
        {
            int log = NetLog.Count;
            Cmd($"config {ModGuid} Server.MaxPlayers {LiveCap}");
            yield return Wait(4f);
            Check($"config lowers the cap live to {LiveCap}", hn.GetMaxPlayerCount() == LiveCap, $"{hn.GetMaxPlayerCount()}");
            if (IsCrossplay)
            {
                var upd = NetLog.Skip(log).Where(l => l.Contains("updated session") || l.Contains("Failed updating")).ToList();
                Check("EOS accepted the session update", upd.Any(l => l.Contains("Succesfully updated")) && !upd.Any(l => l.Contains("Failed")), string.Join(" | ", upd));
                yield return EosSessionCheck("after the live change", LiveCap);
            }
            else
            {
                Edition.SteamLobby(hn, out object max, out string pmc);
                Check($"the Steam lobby follows: {LiveCap + 1} members, playermaxcount {LiveCap}", max is int m && m == LiveCap + 1 && pmc == LiveCap.ToString(), $"MaxMembers {max}, '{pmc}'");
            }
            Check("the change is in the audit log", HostTools.Api.ReadAudit(5).Any(x => x.Action == "max players" && x.Reason.EndsWith("-> " + LiveCap)));
            Check($"the game's split-screen number follows: {LiveCap}", hn.GetServerInformation().maxPlayers == LiveCap, $"{hn.GetServerInformation().maxPlayers}");
            Cmd($"config {ModGuid} Server.MaxPlayers 14");
            yield return Wait(4f);
            Check("a raise above the start cap reaches GetMaxPlayerCount (14)", hn.GetMaxPlayerCount() == 14, $"{hn.GetMaxPlayerCount()}");
            Check("a raise above the start cap reaches the game's split-screen number", hn.GetServerInformation().maxPlayers == 14, $"{hn.GetServerInformation().maxPlayers}");
            Cmd($"config {ModGuid} Server.MaxPlayers {TestCap}");
            yield return Wait(4f);
            Check($"and raises it back to {TestCap}", hn.GetMaxPlayerCount() == TestCap, $"{hn.GetMaxPlayerCount()}");
            Check($"the game's split-screen number follows: {TestCap}", hn.GetServerInformation().maxPlayers == TestCap, $"{hn.GetServerInformation().maxPlayers}");
            Check("the lobby is joinable at 1 of " + TestCap, hn.IsJoinable(), $"bJoinable {Joinable(hn)}");
        }

        private IEnumerator EosSessionCheck(string when, int cap)
        {
            var box = new object[1]; bool done = false, ok = false;
            try { StartEosLookup(box, r => { ok = r; done = true; }); }
            catch (Exception e) { Check($"EOS ({when}): the invite-code lookup starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => done, 30f, o);
            Check($"EOS ({when}): the session advertises MaxPlayers {cap}", o.Ok && ok && box[0] is string s && s.Contains($"MaxPlayers {cap},"), box[0] as string ?? "no answer");
        }

        // EOSSessionManager is in the Crossplay exe's and Game Pass's game only: the edition's lookup is the only code that names it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StartEosLookup(object[] box, Action<bool> done) =>
            Edition.FindSession(Edition.InviteCode(), Edition.Crossplay(HawkNetworkManager.DefaultInstance), (text, ok) => { box[0] = text; done(ok); });

        /// <summary>The name typed in the Custom Game window reaches the browser: the Steam lobby data, or the EOS session's SERVER_NAME.</summary>
        private IEnumerator LobbyNameChecks(HawkNetworkManager hn)
        {
            if (IsCrossplay)
            {
                string seen = null;
                for (int i = 0; i < 4 && (seen == null || !seen.Contains($"LobbyName '{TestLobby}'")); i++)
                {
                    if (i > 0) yield return Wait(5f);
                    var box = new object[1]; bool done = false;
                    try { StartEosLookup(box, r => done = true); } catch (Exception e) { seen = e.Message; break; }
                    yield return Until(() => done, 30f);
                    seen = box[0] as string;
                }
                Check($"EOS: the session's name in the browser is '{TestLobby}' (SERVER_NAME)", seen != null && seen.Contains($"LobbyName '{TestLobby}'"), seen ?? "no answer");
            }
            else
            {
                string name = Edition.SteamLobbyName(hn);
                Check($"the Steam lobby's lobbyname is '{TestLobby}'", name == TestLobby, $"'{name}'");
            }
        }

        // ---------------------------------------------------------------- audit marks

        private static HostTools.Api.AuditEntry Mark() => HostTools.Api.ReadAudit(1).FirstOrDefault();

        /// <summary>The entries written after <paramref name="mark"/>, newest first.</summary>
        private static List<HostTools.Api.AuditEntry> Since(HostTools.Api.AuditEntry mark) =>
            HostTools.Api.ReadAudit(100).TakeWhile(x => !ReferenceEquals(x, mark)).ToList();

        // ---------------------------------------------------------------- console

        private IEnumerator ConsoleChecks()
        {
            var me = LocalPc(0);
            string name = me ? me.GetPlayerName() : "?";
            var mark = Mark();
            var own = Net.LocalPlayers.OrderBy(p => p.LocalIndex).FirstOrDefault();
            string ownKey = own == null ? "" : ModPlatformId.From(own.Platform, own.PlatformId).Key;
            Check("this PC knows its own platform ID (the host's PC header shows it)", ownKey.Length > 0);
            var expect = new List<string> { $"1 of {TestCap} players", name, "PC 1:", "[host's PC], 1 player" };
            if (ownKey.Length > 0) expect.Add($"PC 1: {ownKey} [host's PC], 1 player");
            yield return Answers("players", expect.ToArray());
            Check("a clean players isn't audited", !Since(mark).Any(x => x.Action == "cmd players"), string.Join(" | ", Since(mark)));
            yield return Answers("bans", "bans");
            yield return Answers($"config {ModGuid}", "Server.MaxPlayers", "Dev.TreatEveryHostAsCustom", "Rules.TravelStaffOnly", "Rules.CheatsAllowed", "World.LockTime", "Announce.Message");
            var kicks = Mark();
            yield return Answers("kick 1", "your PC");          // the host's own player is refused
            yield return Answers("kickpc 1", "your PC");
            yield return Answers("kick nobody-here", "No player");
            yield return Answers("kick nobody-here \"a, b\"", "No player 'nobody-here'");   // a quoted comma doesn't split the name
            var audited = Since(kicks).Where(x => x.Action.StartsWith("cmd kick")).ToList();
            Check("each console kick is audited once", audited.Count == 4, string.Join(" | ", audited));
            Check("the audit line says how the last kick ended and what was typed",
                audited.Count > 0 && audited[0].Reason.StartsWith("Error: No player 'nobody-here'") && audited[0].Reason.EndsWith("| kick nobody-here \"a, b\""),
                audited.Count > 0 ? audited[0].Reason : "no entry");
            Check("a kick of your own PC is audited as refused", audited.Count == 4 && audited[3].Reason.StartsWith("Refused: "), audited.Count == 4 ? audited[3].Reason : "count " + audited.Count);
            yield return Answers("lock", "lock time");          // usage and the weather list
            var mod = Net.LocalPlayers.FirstOrDefault();
            Check("the API refuses to kick the host's own player", mod != null && HostTools.Api.Kick(mod, "test") == HostTools.Api.Result.OwnMachine);
            Check("Host Tools has money <player>", !ModConsole.AddOthers(this, new ModCommand("money", "x", _ => { })));
            if (mod == null) Check("a local player for the permission checks", false);
            else
            {
                var kick = ModPermissions.Can(mod, "hosttools.kick");
                Check("the host's player 1 may kick", kick.State == ModPermissionState.Yes, $"{kick.State} {kick.Reason}");
                var money = ModPermissions.Can(mod, "hosttools.money");
                Info($"hosttools.money for the host's player 1: {money.State} {money.Reason}");
                Check("the host's player 1 may use money <player>, or only the cheats being off stops it",
                    money.State == ModPermissionState.Yes || money.State == ModPermissionState.No && (money.Reason ?? "").Contains("Cheats are off"),
                    $"{money.State} {money.Reason}");
            }
            PolicyTable();
            AuditFormatTable();
            AmountTable();
            TravelDeclineTextCheck();
        }

        private static MethodInfo Internal(string type, string method) =>
            typeof(HostTools.Api).Assembly.GetType(type)?.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);

        /// <summary>The policy's rules alone (Policy.Decide), one check a row: 0 no opinion, 1 allow, 2 deny.</summary>
        private void PolicyTable()
        {
            const string notStaff = "Only staff can do that on this server.", cheatsOff = "Cheats aren't allowed on this server.";
            const string aimHost = "Staff can't aim at the host's players.", aimStaff = "Staff can't aim at other staff.";
            const string kick = "hosttools.kick", money = "moddingtoolkit.money", cheats = "moddingtoolkit.cheats";
            var yes = new[] { true };
            var no = new[] { false };
            var none = new bool[0];
            var decide = Internal("HostTools.Policy", "Decide");
            void Row(int n, bool custom, bool host, bool staff, bool needs, string cap, bool allowed, bool[] onHostPc, bool[] isStaff, int kind, string why = null)
            {
                string row = $"policy: {n}. custom {custom}, host {host}, staff {staff}, needs cheats {needs}, {cap}, cheats allowed {allowed}, "
                             + $"targets on the host's PC [{string.Join(",", onHostPc)}], staff targets [{string.Join(",", isStaff)}]";
                if (decide == null) { Check(row, false, "Policy.Decide not found"); return; }
                var args = new object[] { custom, host, staff, needs, cap, allowed, onHostPc, isStaff, null };
                int got = (int)decide.Invoke(null, args);
                Check(row, got == kind && (string)args[8] == why, $"got {got} '{args[8]}', expected {kind} '{why}'");
            }
            Row(1, false, false, false, false, kick, true, none, none, 0);
            Row(2, true, false, false, false, kick, true, no, no, 2, notStaff);
            Row(3, true, false, true, false, kick, true, yes, yes, 2, aimHost);
            Row(4, true, false, true, false, kick, true, no, yes, 2, aimStaff);
            Row(5, true, true, true, false, kick, true, yes, yes, 1);
            Row(6, true, false, true, true, money, false, none, none, 2, cheatsOff);
            Row(7, true, true, true, true, money, false, none, none, 0);
            Row(8, true, false, true, false, cheats, false, none, none, 2, cheatsOff);
            Row(9, true, false, true, false, cheats, true, none, none, 1);
            Row(10, true, false, false, false, cheats, true, none, none, 0);
            Row(11, true, false, false, true, money, true, none, none, 0);
            Row(12, true, false, false, true, "hosttools.money", false, yes, yes, 2, notStaff);
        }

        private void AuditFormatTable()
        {
            var format = Internal("HostTools.CommandAudit", "Format");
            string[] Line(string name, int kind, string pc, string command, string[] words, string targets, ModCommandResult result, string reason, string outcome) =>
                format?.Invoke(null, new object[] { name, kind, pc, command, words, targets, result, reason, outcome }) as string[];
            string Shown(string[] f) => f == null ? "CommandAudit.Format not found" : string.Join(" / ", f);

            var typed = Line("Mira", 0, "", "kick", new[] { "2", "tpc reason", "--say", "tpc bye" }, "Anna DirectIp:1.2.3.4", ModCommandResult.Ran, null, null);
            Check("audit format: a typed kick", typed != null && typed.SequenceEqual(new[] { "Mira (console)", "cmd kick", "Anna DirectIp:1.2.3.4", "Ran | kick 2 \"tpc reason\" --say \"tpc bye\"" }), Shown(typed));
            var refused = Line("Anna", 1, "DirectIp:1.2.3.4", "players", new string[0], "", ModCommandResult.Refused, "Only staff can do that on this server.", null);
            Check("audit format: a forwarded line refused", refused != null && refused[0] == "Anna (console, from DirectIp:1.2.3.4)"
                && refused[3] == "Refused: Only staff can do that on this server. | players", Shown(refused));
            var reported = Line("Anna", 2, "DirectIp:1.2.3.4", "money", new[] { "-1" }, "", ModCommandResult.Ran, "Anna: 1,200 -> 1,199", null);
            Check("audit format: a line a client reports", reported != null && reported[0] == "Anna (reported by DirectIp:1.2.3.4)"
                && reported[3] == "Reported: Anna: 1,200 -> 1,199 | money -1", Shown(reported));
            var gift = Line("Mira", 0, "", "money", new[] { "Anna", "+500" }, "Anna DirectIp:1.2.3.4", ModCommandResult.Ran, null, "Accepted: 1,200 -> 1,700");
            Check("audit format: a money outcome", gift != null && gift[3] == "Accepted: 1,200 -> 1,700 | money Anna +500", Shown(gift));
        }

        private void TravelDeclineTextCheck()
        {
            var d = Internal("HostTools.TravelRule", "DescribeDeclineText")?.Invoke(null, null) as string ?? "missing";
            Check("travel decline text: the game's Arcade 'only the server' entry", d.StartsWith("arcade "), d);
            Check("travel decline text: no unfilled placeholder", d != "missing" && d != "none" && d.IndexOf('{') < 0, d);
            Info("travel decline text: " + d);
        }

        private void AmountTable()
        {
            var parse = Internal("HostTools.MoneyCommand", "Parse");
            void Row(string word, bool ok, bool set, int amount, string error = null)
            {
                if (parse == null) { Check($"money amount '{word}'", false, "MoneyCommand.Parse not found"); return; }
                var args = new object[] { word, false, 0, null };
                bool got = (bool)parse.Invoke(null, args);
                bool match = got == ok && (ok ? (bool)args[1] == set && (int)args[2] == amount : error == null || (string)args[3] == error);
                Check($"money amount '{word}'", match, $"ok {got}, set {args[1]}, amount {args[2]}, error '{args[3]}'");
            }
            Row("+500", true, false, 500);
            Row("-1,000", true, false, -1000);
            Row("500", true, true, 500);
            Row("0", true, true, 0);
            Row("+0", false, false, 0, "Nothing to change.");
            Row("abc", false, false, 0);
            Row("3000000000", false, false, 0, "At most 2,147,483,647.");
        }

        /// <summary>Runs a console line and checks that what it printed contains every one of <paramref name="expect"/>.</summary>
        private IEnumerator Answers(string line, params string[] expect)
        {
            int from = Console.Count;
            Cmd(line);
            yield return Frames(3);
            string said = string.Join("\n", Console.Skip(from));
            var missing = expect.Where(x => said.IndexOf(x, StringComparison.OrdinalIgnoreCase) < 0).ToList();
            Check($"console '{line}' answers", said.Length > 0 && missing.Count == 0,
                (missing.Count > 0 ? "missing: " + string.Join(", ", missing) + "; " : "") + Cut(said, 400));
        }

        // ---------------------------------------------------------------- Tab menu, close joins

        private IEnumerator MenuChecks(HawkNetworkManager hn)
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null) { Check("a local player", false); yield break; }
            ModMenu.Open(p);
            yield return WaitFor(() => ModMenu.IsOpen(p), 8f);
            yield return new WaitForSecondsRealtime(1f);
            var root = KitProbe.Labels(p);
            Check("the Tab menu lists the Server entry", root.Contains("Server"), string.Join(", ", root));
            Check("the Server entry opens", KitProbe.OpenEntry(p, "Server"));
            yield return Frames(3);
            var rows = Rows(p);
            var want = new[] { "Open the Server window", "Max players", "Friends only", "Close joins", "Players", "Bans", "Announce", "World", "Rules", "Log" };
            Check("the Server page has its rows", want.All(rows.Contains), string.Join(", ", rows));

            Check("joinable before closing", hn.IsJoinable(), $"bJoinable {Joinable(hn)}");
            KitProbe.Move(p, "Close joins", 1);
            yield return Wait(1.5f);
            Check("Close joins closes the lobby", !hn.IsJoinable() && Edition.HoldsJoinLock(hn), $"bJoinable {Joinable(hn)}, our hold {Edition.HoldsJoinLock(hn)}");
            Check("closing is audited", HostTools.Api.ReadAudit(3).Any(x => x.Action == "close joins"));
            Check("closed: the split-screen number is the player count", hn.GetServerInformation().maxPlayers == 1, $"{hn.GetServerInformation().maxPlayers}");
            KitProbe.Move(p, "Close joins", -1);
            yield return Wait(1.5f);
            Check("and opens it again", hn.IsJoinable() && !Edition.HoldsJoinLock(hn), $"bJoinable {Joinable(hn)}, our hold {Edition.HoldsJoinLock(hn)}");
            Check("open: the split-screen number is the cap again", hn.GetServerInformation().maxPlayers == TestCap, $"{hn.GetServerInformation().maxPlayers}");

            Check("the Players row opens its page", KitProbe.Press(p, "Players"));
            yield return Frames(3);
            var players = Rows(p);
            string name = LocalPc(0) ? LocalPc(0).GetPlayerName() : "?";
            Check("the Players page lists the host", players.Contains(name), string.Join(", ", players));
            KitProbe.Back(p);
            yield return Frames(3);
            Check("the Log row opens its page", KitProbe.Press(p, "Log"));
            yield return Frames(3);
            string log = KitProbe.Rows(p).Where(r => r.Kind != "back").Select(r => r.Label).FirstOrDefault() ?? "";
            Check("the Log page shows the newest entries", log.Contains("close joins") || log.Contains("open joins"), Cut(log, 300));
            yield return Shot("server-menu-log");
            ModMenu.Close(p);
            yield return WaitFor(() => !ModMenu.IsOpen(p), 4f);
        }

        // ---------------------------------------------------------------- the Custom Game window and the Server window

        /// <summary>
        /// On the main menu: the World page's Custom Game button, Host Tools' section, its rows, Start, then the game's own slot
        /// picker driven as a player would (the slot's button, then the character). <paramref name="started"/> is Ok once the
        /// picker's last step ran (hosting is on its way).
        /// </summary>
        private IEnumerator CustomGameWindow(int slot, Outcome started)
        {
            Check("the toolkit's Custom Game window is available on this game", ModHostSetup.Available);
            var wc = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(c => c);
            if (!wc || !ModHostSetup.Available) { Check("the World page is there", wc); yield break; }
            wc.Show();
            yield return Frames(3);
            Check("the World page shows Custom Game (Host Tools added a section)", KitProbe.HostSetupButtonShown);
            Check("the button opens the window", KitProbe.PressHostSetupButton());
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            var rows = KitProbe.Rows(null);
            string all = string.Join(" | ", rows.Select(r => $"{r.Kind}:{r.Label}"));
            Check("the window has Host Tools' section: header, Max players slider, Friends only checkbox, and Start in the footer",
                rows.Any(r => r.Kind == "header" && r.Label == "Host Tools") && rows.Any(r => r.Kind == "slider" && r.Label == "Max players")
                && rows.Any(r => r.Kind == "checkbox" && r.Label == "Friends only") && rows.Any(r => r.Kind == "footer" && r.Label == "Start" && r.Enabled), all);
            KitProbe.Slide(null, "Max players", TestCap);
            yield return Frames(6);
            Check($"the Max players slider sets the config ({Settings0Cap} -> {TestCap})", HostToolsSetting<int>("Server", "MaxPlayers") == TestCap,
                $"{HostToolsSetting<int>("Server", "MaxPlayers")}");
            string typed = KitProbe.Type(null, "Lobby name", TestLobby);
            Check("the Lobby name field sets the config", typed == null && HostToolsSetting<string>("Server", "LobbyName") == TestLobby,
                $"err {typed}, '{HostToolsSetting<string>("Server", "LobbyName")}'");
            KitProbe.Press(null, "Friends only");
            yield return Frames(3);
            Check("the Friends only checkbox sets the game's own option", _opts.bOnlyFriends);
            var type = Edition.PublicTypeOf(HawkNetworkManager.DefaultInstance);
            Check("and the network manager's, before hosting", type == HawkPublicType.FriendsOnly, $"{type}");
            if (!_opts.bOnlyFriends || type != HawkPublicType.FriendsOnly) yield break;   // never host a public test lobby
            yield return Shot("custom-game-window");
            Check("custom: no custom session before Start", !ModHostSetup.IsCustomSession);

            KitProbe.Press(null, "Start");
            var picker = UnitySingleton<UISaveSystemCanvas>.Instance;
            var load = picker ? picker.saveSystemLoad : null;
            var o = new Outcome();
            yield return Until(() => load && load.IsShowing() && load.buttons.Count > 0 && load.loadingCount <= 0, 20f, o);
            Check("Start opens the game's save slot picker", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            var button = Edition.Seq(load.buttons).FirstOrDefault(b => b && b.saveSlot == slot && b.slotInfo != null);
            Check($"the picker lists save slot {slot}", button != null, string.Join(", ", Edition.Seq(load.buttons).Where(b => b).Select(b => $"{b.saveSlot}{(b.slotInfo != null ? "" : " empty")}")));
            if (button == null) yield break;
            int character = button.slotInfo.lastSelectedPlayerSlot;
            button.onPressed?.Invoke(slot, button.slotInfo);
            var chooser = picker.playerSelector;
            yield return Until(() => chooser && chooser.IsShowing(), 20f, o);
            Check("picking the slot shows the character picker", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            yield return Frames(3);
            chooser.OnPressed(Math.Max(0, character));
            started.Ok = true;
        }

        /// <summary>
        /// The Tab menu's Server page, opened as a player can: IsOpen is true from the first frame, but the entries only show when
        /// the 0.2 s open animation ends, and that puts the menu on its root page. An entry opened before then is lost.
        /// </summary>
        private IEnumerator OpenServerPage(ModPlayer p)
        {
            ModMenu.Open(p);
            var o = new Outcome();
            yield return Until(() => ModMenu.IsOpen(p) && KitProbe.Labels(p).Contains("Server"), 8f, o);
            yield return Frames(2);
            bool opened = KitProbe.OpenEntry(p, "Server");
            yield return Frames(3);
            Check("the Tab menu shows its entries, and Server opens its page", o.Ok && opened && Rows(p).Contains("Close joins"),
                $"entries after {o.Seconds:F2} s, opened {opened}, title '{KitProbe.Title(p)}', rows {string.Join(", ", Rows(p))}");
        }

        private IEnumerator WindowChecks()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null) { Check("a local player", false); yield break; }
            yield return OpenServerPage(p);
            Check("the Server page's button opens the Server window", KitProbe.Press(p, "Open the Server window"));
            yield return WaitFor(() => KitProbe.Window(p) != null, 5f);
            yield return Frames(3);
            var w = KitProbe.Window(p);
            Check("a window titled Server is open in player 1's view", w != null && w.Active && w.Title == "Server" && w.Player == p, $"{w?.Title}");
            if (w == null) { if (ModMenu.IsOpen(p)) ModMenu.Close(p); yield break; }
            var rows = Rows(p);
            Check("its first tab is Settings, with the quick settings", rows.Contains("Max players") && rows.Contains("Close joins") && !rows.Contains("Open the Server window"),
                string.Join(", ", rows));
            yield return Shot("server-window-settings");
            KitProbe.ClickTab(p, 1);
            yield return Frames(3);
            string name = LocalPc(0) ? LocalPc(0).GetPlayerName() : "?";
            Check("the Players tab lists the host", KitProbe.Tab(p) == 1 && Rows(p).Contains(name), $"tab {KitProbe.Tab(p)}: {string.Join(", ", Rows(p))}");
            KitProbe.ClickTab(p, 3);
            yield return Frames(3);
            var ann = KitProbe.Rows(p).FirstOrDefault(r => r.Label == "Message");
            Check("the Announce tab has a Message field", ann != null && ann.Kind == "input", ann == null ? string.Join(", ", Rows(p)) : ann.Kind);
            string before = HostToolsSetting<string>("Announce", "Message");
            string err = KitProbe.Type(p, "Message", "Host Tools test, with a comma");
            Check("typing there sets the announcement, commas kept", err == null && HostToolsSetting<string>("Announce", "Message") == "Host Tools test, with a comma",
                $"err {err}, '{HostToolsSetting<string>("Announce", "Message")}'");
            Set("Announce", "Message", before);
            yield return Shot("server-window-announce");
            KitProbe.ClickClose(p);
            yield return Frames(3);
            Check("closing it ends the window", !w.Active && KitProbe.Window(p) == null, $"{w.How}");
            if (ModMenu.IsOpen(p)) { ModMenu.Close(p); yield return WaitFor(() => !ModMenu.IsOpen(p), 4f); }
        }

        private static List<string> Rows(ModPlayer p) => KitProbe.Rows(p).Where(r => r.Kind != "back").Select(r => r.Label).ToList();

        // ---------------------------------------------------------------- announcement

        private IEnumerator AnnounceCheck()
        {
            yield return Until(() => !UnitySingleton<UINotificationCanvas>.Instance.IsPromptShowing(), 15f);
            const string text = "Host Tools self-test, with a comma";
            var mark = Mark();
            Cmd("announce \"" + text + "\"");
            var o = new Outcome();
            yield return Until(() => UnitySingleton<UINotificationCanvas>.Instance.IsPromptShowing(), 10f, o);
            yield return Wait(0.5f);
            string shown = PromptText();
            if (o.Ok) yield return Shot("announcement");
            Check("the announcement shows as the game's banner", o.Ok && shown == text, $"'{shown}'");
            Check("and is audited", HostTools.Api.ReadAudit(3).Any(x => x.Action == "announce" && x.Reason == text));
            Check("an announce that ran is audited once, by its action", !Since(mark).Any(x => x.Action == "cmd announce"), string.Join(" | ", Since(mark)));
            yield return Until(() => !UnitySingleton<UINotificationCanvas>.Instance.IsPromptShowing(), 15f);
        }

        // ---------------------------------------------------------------- locks

        private const float LockPollBound = 0.75f;   // Plugin.Update's 0.5 s slow tick plus a few frames

        private IEnumerator LockChecks()
        {
            var d = DayNightCycle.Instance;
            var w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("the island has a clock and weather", false); yield break; }
            var all = w.GetAllWeatherData();
            int start = Edition.WeatherIndex(w);
            int pick = all.Length > 1 ? (start + 1) % all.Length : 0;
            Info($"weather {start} -> lock {pick} of {all.Length}; time {d.GetTimeOfDay():F1}");

            _savedHour = HostToolsSetting<float>("World", "LockedHour");
            _savedWeather = HostToolsSetting<string>("World", "LockedWeather");
            int dayBefore = d.GetDayNum();
            Cmd("lock time 12");
            Cmd("lock weather " + pick);
            yield return Wait(2f);
            Check("locking the clock doesn't start a new day", d.GetDayNum() == dayBefore, $"day {dayBefore} -> {d.GetDayNum()}");
            Check("lock time 12 holds noon (90 degrees) and stops the clock", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f && d.GetSpeed() == 0f,
                $"time {d.GetTimeOfDay():F1}, speed {d.GetSpeed()}");
            Check($"lock weather {pick} sets it", Edition.WeatherIndex(w) == pick, $"{Edition.WeatherIndex(w)}");

            // What sleeping does (WorldManagerSleep): SetMorning, then a weather roll. Also the automatic change.
            int dayAtNoon = d.GetDayNum();
            d.SetMorning();
            for (int i = 0; i < 5; i++) w.NextRndWeatherType();
            Edition.SetWeather(w, start == pick ? (pick + 1) % all.Length : start);
            // Read in the same frame: the twice-a-second enforcer can't have run, so only the patches can explain a pass.
            float timeNow = d.GetTimeOfDay();
            int weatherNow = Edition.WeatherIndex(w);
            Check("the time stays locked through SetMorning (same frame)", Mathf.Abs(Mathf.DeltaAngle(timeNow, 90f)) < 1f, $"time {timeNow:F1}");
            if (GameInfo.Flavour == BuildFlavour.GamePass)
            {
                var back = new Outcome();
                yield return Until(() => Edition.WeatherIndex(w) == pick, LockPollBound, back);
                Check($"the weather is back to the locked one within {LockPollBound} s of the rolls (Game Pass: the game's weather call can't be patched, the twice-a-second enforce puts it back)",
                    back.Ok, $"{Edition.WeatherIndex(w)} after {back.Seconds:F2} s; right after the rolls {weatherNow}");
            }
            else Check("the weather stays locked through the rolls (same frame)", weatherNow == pick, $"{weatherNow}");
            Check("sleeping still starts a new day while the clock is locked", d.GetDayNum() == dayAtNoon + 1, $"day {dayAtNoon} -> {d.GetDayNum()}");
            yield return Frames(2);
            yield return Wait(3f);
            Check("and still after 3 s", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f && Edition.WeatherIndex(w) == pick,
                $"time {d.GetTimeOfDay():F1}, weather {Edition.WeatherIndex(w)}");

            Cmd("unlock time");
            yield return Frames(3);
            Check("unlock isn't Host Tools' command any more; lock time off is", HostToolsSetting<bool>("World", "LockTime"));
            Cmd("lock time off");
            Cmd("lock weather off");
            yield return Wait(1.5f);
            Check("unlocking lets the clock run again", d.GetSpeed() > 0f, $"speed {d.GetSpeed()}");
            var before = Edition.WeatherIndex(w);
            Edition.SetWeather(w, start);
            Check("and the weather change again", Edition.WeatherIndex(w) == start, $"{before} -> {Edition.WeatherIndex(w)}");
            Check("lock and unlock are audited", HostTools.Api.ReadAudit(6).Count(x => x.Action.StartsWith("lock ") || x.Action.StartsWith("unlock ")) >= 4);
        }

        // ---------------------------------------------------------------- locks away from the island

        private const WorldKind EmptyKind = (WorldKind)7;   // WorldKind.Empty by number: the test builds on older toolkits

        private IEnumerator EmptyWorldLocks()
        {
            // By name, so the test still builds on toolkits without the empty world.
            var empty = typeof(ModWorld).Assembly.GetType("ModdingToolkit.ModEmptyWorld");
            if (empty == null) { Skip("locks in the empty world", "this toolkit has no empty world"); yield break; }
            var d = DayNightCycle.Instance;
            var w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("the island has a clock and weather", false); yield break; }
            var method = typeof(HostTools.Api).Assembly.GetType("HostTools.WorldLocks")?.GetMethod("WeatherNames", BindingFlags.NonPublic | BindingFlags.Static);
            var names = method?.Invoke(null, null) as List<string>;
            const int pick = 2;   // Light Rain
            if (names == null || names.Count <= pick) { Check("the island's weather names", false, names == null ? "none" : string.Join(", ", names)); yield break; }
            var weatherEntry = _cfg["World", "LockedWeather"] as ConfigEntry<string>;
            if (weatherEntry == null) { Check("Host Tools has the setting World.LockedWeather", false); yield break; }

            _savedHour ??= HostToolsSetting<float>("World", "LockedHour");
            _savedWeather ??= HostToolsSetting<string>("World", "LockedWeather");
            Cmd("lock time 21");
            Cmd("lock weather " + pick);
            yield return Wait(2f);
            Check($"on the island: weather {pick} ({names[pick]}) and 21:00 are held",
                Edition.WeatherIndex(w) == pick && Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 225f)) < 1f && d.GetSpeed() == 0f,
                $"weather {Edition.WeatherIndex(w)}, time {d.GetTimeOfDay():F1}, speed {d.GetSpeed()}");

            var o = new Outcome();
            if (!Trip(empty, "Go")) yield break;
            yield return Until(() => ModWorld.Kind == EmptyKind, 90f, o);
            if (!o.Ok) { Check("the empty world loads", false, $"90 s; world {ModWorld.Kind}"); yield break; }
            yield return Wait(3f);
            d = DayNightCycle.Instance;
            w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("the empty world has a clock and weather", false); yield break; }
            Check("E1 the island's weather lock doesn't act in the empty world", Edition.WeatherIndex(w) == 0, $"weather {Edition.WeatherIndex(w)}");
            Check("E2 the empty world's clock stays stopped at noon", d.GetSpeed() == 0f && Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f,
                $"time {d.GetTimeOfDay():F1}, speed {d.GetSpeed()}");

            Cmd("lock time off");
            Cmd("lock weather off");
            weatherEntry.Value = "";   // not through Set: Restore puts _savedWeather back
            yield return Answers("lock time", "on the island");
            yield return Answers("lock weather", "on the island");
            Check("E3 the time lock keeps the locked hour, not the empty world's", Mathf.Abs(HostToolsSetting<float>("World", "LockedHour") - 21f) < 0.01f,
                $"{HostToolsSetting<float>("World", "LockedHour")}");
            yield return Wait(1.5f);
            Check("E4 the weather lock takes no weather from the empty world", string.IsNullOrEmpty(weatherEntry.Value), $"'{weatherEntry.Value}'");
            yield return Answers("players", "1 of");
            yield return Answers("announce empty world", "Announced");

            if (!Trip(empty, "Leave")) yield break;
            yield return Until(() => ModWorld.Kind == WorldKind.Island && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, 120f, o);
            if (!o.Ok) { Check("back on the island from the empty world", false, $"120 s; world {ModWorld.Kind}"); yield break; }
            yield return Wait(3f);
            d = DayNightCycle.Instance;
            w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("the island has a clock and weather again", false); yield break; }
            Check("E5 back on the island, the lock takes the island's own weather", weatherEntry.Value == names[pick] && Edition.WeatherIndex(w) == pick,
                $"'{weatherEntry.Value}', weather {Edition.WeatherIndex(w)}");
            Check("E6 and holds the locked hour", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 225f)) < 1f && d.GetSpeed() == 0f,
                $"time {d.GetTimeOfDay():F1}, speed {d.GetSpeed()}");
            Cmd("lock time off");
            Cmd("lock weather off");
            yield return Wait(1.5f);
            Check("E7 unlocking lets the island's clock run again", d.GetSpeed() > 0f, $"speed {d.GetSpeed()}");
        }

        // ModEmptyWorld.Go or Leave; a trip that doesn't start is one FAIL with the toolkit's reason.
        private bool Trip(Type empty, string name)
        {
            var trip = empty.GetMethod(name).Invoke(null, new object[] { this });
            if (trip.GetType().GetProperty("Started").GetValue(trip) is true) return true;
            Check($"the trip starts ({name})", false, trip.GetType().GetProperty("Reason")?.GetValue(trip) as string);
            return false;
        }

        // ---------------------------------------------------------------- leaving

        private IEnumerator LeaveChecks(HawkNetworkManager hn)
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            yield return OpenServerPage(p);
            KitProbe.Move(p, "Close joins", 1);
            yield return Wait(1.5f);
            ModMenu.Close(p);
            Check("closed before leaving", Edition.HoldsJoinLock(hn) && !hn.IsJoinable(), $"our hold {Edition.HoldsJoinLock(hn)}");
            Info("leaving to the main menu");
            try { WobblyNetworkManager.Instance?.Disconnect(); UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); }
            catch (Exception e) { Info("leave failed: " + e.Message); }
            float real = Time.realtimeSinceStartup, game = Time.unscaledTime;
            yield return Frames(3);
            Check("the joins hold goes with the connection, not seconds later", !Edition.HoldsJoinLock(hn),
                $"our hold {Edition.HoldsJoinLock(hn)} after 3 frames, {Time.realtimeSinceStartup - real:F2} s");
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            Check("back on the main menu", o.Ok, $"{o.Seconds:F0} s");
            yield return Wait(5f);
            Info($"since leaving: {Time.realtimeSinceStartup - real:F2} s real, {Time.unscaledTime - game:F2} s game (unscaled)");
            var mgr = HawkNetworkManager.DefaultInstance;
            Check("Host Tools' joins hold is gone after leaving", !Edition.HoldsJoinLock(mgr), $"our hold {Edition.HoldsJoinLock(mgr)}");
            Check("so the next lobby won't start closed", Joinable(mgr), $"bJoinable {Joinable(mgr)}");
        }

        // ---------------------------------------------------------------- vanilla (D86)

        // Hosting with the custom-game flag off must be the game's own: cap 4, no joins hold, every action refused.
        private IEnumerator VanillaChecks(int slot)
        {
            Set("Dev", "TreatEveryHostAsCustom", false);
            Set("World", "LockTime", true);   // a lock left on must not act in a vanilla game either
            _opts.bOnlyFriends = true;   // the game's own menu sets both too
            HawkNetworkManager.DefaultInstance.SetPublicType(HawkPublicType.FriendsOnly);
            Info("hosting again with the custom-game flag off");
            try { Edition.SetActiveSlot(() => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot); }
            catch (Exception e) { Check("hosting a vanilla game starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => IslandLoaded && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, 240f, o);
            var hn = HawkNetworkManager.DefaultInstance;
            Check("hosts a vanilla game online", o.Ok && hn != null && hn.IsServer() && !hn.IsOffline(), $"{o.Seconds:F0} s");
            if (!o.Ok || hn == null || hn.IsOffline()) yield break;
            yield return Wait(5f);
            Check("vanilla: the cap is the game's 4", hn.GetMaxPlayerCount() == 4, $"{hn.GetMaxPlayerCount()}");
            Check("the plain Host keeps the game's split-screen number", hn.GetServerInformation().maxPlayers == hn.GetMaxPlayerCount(),
                $"{hn.GetServerInformation().maxPlayers} vs {hn.GetMaxPlayerCount()}");
            Check("vanilla: no Host Tools joins hold", !Edition.HoldsJoinLock(hn), $"our hold {Edition.HoldsJoinLock(hn)}");
            var d = DayNightCycle.Instance;
            Check("vanilla: a time lock left on doesn't stop the clock", d && d.GetSpeed() > 0f, d ? $"speed {d.GetSpeed()}" : "no clock");
            var mark = Mark();
            yield return Answers("kick 1 test", "Host Button");
            yield return Answers("announce hello", "Host Button");
            Check("a vanilla game writes no command audit lines (D86)", !Since(mark).Any(x => x.Action.StartsWith("cmd ")), string.Join(" | ", Since(mark)));
            Info("leaving the vanilla game");
            try { WobblyNetworkManager.Instance?.Disconnect(); UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); }
            catch (Exception e) { Info("leave failed: " + e.Message); }
            yield return Until(() => !IslandLoaded, 60f);   // OnMainMenu can still read true from before the island unloads
            yield return Until(() => OnMainMenu, 120f, o);
            Check("back on the main menu after the vanilla game", o.Ok, $"{o.Seconds:F0} s");
        }

        // ---------------------------------------------------------------- helpers

        private static bool _done;   // the run is over: stop collecting

        private static void OnLog(string msg, string trace, LogType type)
        {
            if (msg == null || _done) return;
            lock (Console) Console.Add(msg);
            LobbyGuard.OnLog(msg);
            if (msg.Contains("EOSSessionManager") || msg.Contains("SteamP2P")) NetLog.Add($"[{type}] {msg}");
            if ((type == LogType.Error || type == LogType.Exception) && Errors.Count < 40) Errors.Add($"[{type}] {msg}");
        }

        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { L.LogError("[selftest] command '" + line + "' threw " + e); }
        }

        /// <summary>Ends the session and the run as soon as the guard trips.</summary>
        private IEnumerator WatchLobby()
        {
            while (!_done)
            {
                try { LobbyGuard.Poll(WobblyNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null); }
                catch (Exception e) { LobbyGuard.Trip("the watch failed: " + e.GetBaseException().Message); }
                if (LobbyGuard.Tripped != null)
                {
                    try { WobblyNetworkManager.Instance?.Disconnect(); } catch (Exception e) { Info("disconnect failed: " + e.Message); }
                    Check("the lobby was never public", false, LobbyGuard.Tripped);
                    _done = true;
                    Finish();
                    yield break;
                }
                yield return null;
            }
        }

        private static string PromptText()
        {
            var p = UnityEngine.Object.FindObjectsOfType<UINotificationPrompt>().FirstOrDefault(x => x.isActiveAndEnabled);
            var t = p ? p.GetComponentInChildren<TMP_Text>(true) : null;
            return t ? t.GetParsedText() : "?";
        }

        private static bool Joinable(HawkNetworkManager hn) => Edition.BJoinable(hn);

        private static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s.Replace('\n', '|') : s.Substring(0, n).Replace('\n', '|') + "...";
    }
}
