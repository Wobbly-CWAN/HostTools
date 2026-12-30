// HostToolsScriptTest: in-game test of Host Tools' script calls, with WobblyScript and test packs. Never released.
// It writes its packs into CWAN/scripts/, approves their permissions in WobblyScript's config, hosts from the Custom Game
// window and has the packs call the four modules. Everything it changes is put back. Three runs:
//   one PC, Steam (T1): direct IP on this PC only (SafeHost: no lobby), a split-screen player. Only the host's own players
//     are ever in the game, so no kick or ban can succeed.
//   two PCs, Steam (T2, NetRole = host): direct IP on one LAN address, another PC without mods joins (TwoPc.cs).
//   one PC, Game Pass (T3): the same checks as T1 in a friends-only Epic session (WobblyScript's FriendsOnlyHost: Game Pass
//     has no direct IP).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HawkNetworking;
using HostTools.Scripting;
using HostToolsRulesTest;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.UI;
using WobblyScriptSelfTest;

namespace HostToolsScriptTest
{
    [BepInPlugin(Guid, "Host Tools ScriptTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [BepInDependency(HostToolsGuid)]
    [BepInDependency(WobblyScriptGuid)]
    public partial class ScriptTest : SelfTestPlugin
    {
        public const string Guid = "cwan.hosttools.scripttest";
        private const string HostToolsGuid = "cwan.hosttools", WobblyScriptGuid = "cwan.wobblyscript";
        private const string Read = "ht-read", Kick = "ht-kick", NoGrant = "ht-nogrant", CmdPack = "ht-cmd", Ban = "ht-ban";
        private const string Hosted = Read + "," + Kick + "," + NoGrant + "," + CmdPack + "," + Ban;
        private const string KickLabel = "Kick joined players (they can come back)";
        private const string BanLabel = "Ban joined players (until you unban them)";
        private static readonly string[] Packs = { Read, Kick, NoGrant, CmdPack, Ban };

        protected override bool AutoPatch => false;
        protected override float WorldLimit => 900f;

        private static readonly List<string> ConsoleLines = new List<string>();
        private static bool _done;

        private ConfigFile _hostTools, _scripts;
        private readonly List<Action> _undo = new List<Action>();
        private readonly string _testId = "203.0.113." + UnityEngine.Random.Range(1, 254);   // TEST-NET-3: never a real player
        private string _registerProblem;
        private string _installError;

        protected override IEnumerator WorldChecks() { yield break; }   // Run does everything: hosting is part of the test

        private void Awake()
        {
            // From now on this process can't host anything open: on Steam no lobby and no socket to the network, on Game
            // Pass no session that isn't friends only.
            try
            {
#if NET6_0_OR_GREATER
                FriendsOnlyHost.Install();
#else
                SafeHost.Install();
#endif
            }
            catch (Exception e) { _installError = e.GetType().Name + ": " + e.Message; }
            _registerProblem = Report.Register(this, Info);
        }

        // ---------------------------------------------------------------- run

        protected override IEnumerator Run()
        {
            Edition.HookUnityLog((msg, type) =>
            {
                if (msg != null && !_done) lock (ConsoleLines) ConsoleLines.Add(msg);
            });
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            var o = new Outcome();
            var signIn = new Outcome();
            yield return WaitForSignIn(signIn);
            if (!signIn.Ok) { Finish(); yield break; }
            yield return Until(() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); Finish(); yield break; }
            Check("httest.report registered", _registerProblem == null, _registerProblem ?? "");
            Check("hosting can be kept closed to others", _installError == null, _installError ?? "");
            bool two = IsNetHost;
#if NET6_0_OR_GREATER
            if (two) { Check("[test placement] the two-PC run hosts on the Steam exe", false); Finish(); yield break; }
#else
            if (two)
            {
                // The address itself stays out of the log.
                bool address = IPAddress.TryParse(NetHostIp.Value.Trim(), out var lan) && !IPAddress.IsLoopback(lan) && !lan.Equals(IPAddress.Any);
                Check("[test placement] [SelfTest] NetHostIp is one address of this PC", address);
                if (!address) { Finish(); yield break; }
                SafeHost.Lan = lan;
                SafeHost.Guests = 1;
                if (File.Exists(StopFile)) File.Delete(StopFile);
            }
#endif
            if (_registerProblem != null || _installError != null || !Setup()) { Finish(); yield break; }

#if !NET6_0_OR_GREATER
            // Prepare refuses while the game is still loading behind the menu.
            yield return Until(() => KitProbe.DirectIp("settled") == "", 180f, o);
#endif
            var why = PrepareGuard();
            Check("hosting is closed to others before it starts", why == null, why ?? "");
            if (why != null) { Finish(); yield break; }
            StartCoroutine(Tripwire());
            int slot = SaveSlot.Value;
            var started = new Outcome();
            yield return Guard("the Custom Game window", CustomGameWindow(slot, started));
            if (!started.Ok) { Finish(); yield break; }
            yield return Until(() => IslandLoaded && LocalPc(0) != null && LocalPc(0).GetPlayerCharacter() != null, 240f, o);
            var hn = HawkNetworkManager.DefaultInstance;
            why = GuardProblem();
            Check("hosts and the island loads", o.Ok && why == null && hn != null && hn.IsServer() && !hn.IsOffline(),
                $"{o.Seconds:F0} s; {why}; server {hn?.IsServer()}; offline {hn?.IsOffline()}");
            if (!o.Ok || why != null || hn == null || hn.IsOffline()) { Leave(); yield break; }
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(8f);
            yield return SkipDialogs();
            yield return Until(CustomActive, 10f, o);
            Check("Host Tools treats it as a custom game, from the window alone", o.Ok && ModHostSetup.IsCustomSession,
                $"CustomSession.Active {CustomActive()}; IsCustomSession {ModHostSetup.IsCustomSession}");
            if (!o.Ok) { Leave(); yield break; }

#if !NET6_0_OR_GREATER
            if (two)
            {
                yield return TwoPc();
                why = GuardProblem();
                Check("nobody but the other PC could be in the game, to the end", why == null, why ?? "");
                Leave();
                yield break;
            }
#endif
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            Check("a second local player joins", joined.Ok && Net.LocalPlayers.Count == 2, Net.LocalPlayers.Count.ToString());
            if (!joined.Ok) { Leave(); yield break; }
            yield return Wait(3f);

            yield return Guard("S0 modules", Modules());
            yield return Guard("S0 names", Names());
            yield return Guard("S1 reads", Reads());
            yield return Guard("S2 refusals", Refusals());
            yield return Guard("S3 permissions", Permissions());
            yield return Guard("S4 a command", Command());
            yield return Guard("S5 emotes", EmoteRpc());
            yield return Guard("S5 the wheel's buttons", WheelButtons());
            Skip("S6 the rate limit", "needs a joined player: HostToolsRulesTest offline, and the two-PC run");
            Skip("S7 Vote Kick", "the pack isn't written yet");

            why = GuardProblem();
            Check("nobody else could be in the game, to the end", why == null, why ?? "");
            Leave();
        }

        private void Leave()
        {
            _done = true;
#if !NET6_0_OR_GREATER
            _abort = true;   // no step of the two-PC run goes on without the game
#endif
            LeaveGame();
            Finish();
        }

        private static string PrepareGuard()
        {
#if NET6_0_OR_GREATER
            return FriendsOnlyHost.Prepare();
#else
            return SafeHost.Prepare();
#endif
        }

        private static string GuardProblem()
        {
#if NET6_0_OR_GREATER
            return FriendsOnlyHost.Problem();
#else
            return SafeHost.Problem();
#endif
        }

        private static void LeaveGame()
        {
#if NET6_0_OR_GREATER
            FriendsOnlyHost.Leave();
#else
            SafeHost.Leave();
#endif
        }

        // The first sign that somebody else could get in ends the run. In the two-PC run a connection too many has to last 5 s:
        // the other PC joins again and can be counted twice for a moment. Outside it there is no grace.
        private IEnumerator Tripwire()
        {
            float since = -1f;
            while (!_done)
            {
                var why = GuardProblem();
                if (why == null || !why.Contains("other connection")) since = -1f;
                else if (since < 0f) since = Time.realtimeSinceStartup;
                if (why != null && (!IsNetHost || since < 0f || Time.realtimeSinceStartup - since > 5f))
                {
                    Check("SAFE nobody else can be in the game", false, why);
                    Leave();
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }

        private static bool CustomActive() =>
            typeof(HostTools.Api).Assembly.GetType("HostTools.CustomSession")
                ?.GetProperty("Active", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is bool b && b;

        private IEnumerator CustomGameWindow(int slot, Outcome started)
        {
            Check("the toolkit's Custom Game window is available", ModHostSetup.Available);
            var wc = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(c => c);
            if (!wc || !ModHostSetup.Available) { Check("the World page is there", wc); yield break; }
            wc.Show();
            yield return Frames(3);
            Check("the button opens the window", KitProbe.PressHostSetupButton());
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            var rows = KitProbe.Rows(null);
            string all = string.Join(" | ", rows.Select(r => $"{r.Kind}:{r.Label}"));
            Check("the window asks to allow each pack its permission, in the new words", all.Contains("Allow HT kick: " + KickLabel), all);
            Check("the window asks to allow the ban pack its permission", all.Contains("Allow HT ban: " + BanLabel), all);
            yield return Shot("custom-game-window");
#if NET6_0_OR_GREATER
            var why = FriendsOnlyHost.Close() ?? GuardProblem();
#else
            var why = GuardProblem();
#endif
            Check("still closed to others before Start", why == null, why ?? "");
            if (why != null) yield break;

            KitProbe.Press(null, "Start");
            var picker = UnitySingleton<UISaveSystemCanvas>.Instance;
            var load = picker ? picker.saveSystemLoad : null;
            var o = new Outcome();
            yield return Until(() => load && load.IsShowing() && load.buttons.Count > 0 && load.loadingCount <= 0, 20f, o);
            Check("Start opens the game's save slot picker", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            var button = Edition.Seq(load.buttons).FirstOrDefault(b => b && b.saveSlot == slot && b.slotInfo != null);
            Check($"the picker lists save slot {slot}", button != null);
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

        // ---------------------------------------------------------------- setup

        private bool Setup()
        {
            var mod = PluginInstance(HostToolsGuid) as BaseUnityPlugin;
            var ws = PluginInstance(WobblyScriptGuid) as BaseUnityPlugin;
            Check("Host Tools and WobblyScript are loaded", mod != null && ws != null,
                $"{PluginVersion(HostToolsGuid)}, {PluginVersion(WobblyScriptGuid)}");
            if (mod == null || ws == null) return false;
            _hostTools = mod.Config;
            _scripts = ws.Config;

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string folder = Path.Combine(Paths.ConfigPath, "HostTools");
            KeepFile(Path.Combine(folder, "bans.json"), stamp);
            KeepFile(Path.Combine(folder, "audit.log"), stamp);

            Set(_hostTools, "Dev", "TreatEveryHostAsCustom", false);
            Set(_hostTools, "Rules", "CheatsAllowed", true);

            if (!WritePacks()) return false;
            // WobblyScript's config, through BepInEx's own API: the packs to host, and the host's yes to two of them.
            Set(_scripts, "Host", "Packs", Hosted);
            Approve(Kick, "hosttools.kick", true);
            Approve(CmdPack, "hosttools.kick", true);
            Approve(NoGrant, "hosttools.kick", false);
            Approve(Ban, "hosttools.ban", true);
            return true;
        }

        private void Set<T>(ConfigFile cfg, string section, string key, T value)
        {
            var e = cfg[section, key] as ConfigEntry<T>;
            if (e == null) { Check($"the setting {section}.{key} is there", false); return; }
            var was = e.Value;
            _undo.Add(() => e.Value = was);
            e.Value = value;
        }

        private ConfigEntry<bool> Approval(string pack, string grant) => _scripts.Bind("Approved", pack + "/" + grant, false, "");

        private void Approve(string pack, string grant, bool value)
        {
            var e = Approval(pack, grant);
            var was = e.Value;
            _undo.Add(() => e.Value = was);
            e.Value = value;
        }

        // Copied aside before the test touches it and put back after.
        private void KeepFile(string file, string stamp)
        {
            string copy = null;
            if (File.Exists(file)) File.Copy(file, copy = file + ".scripttest-" + stamp, true);
            _undo.Add(() =>
            {
                if (copy != null) { File.Copy(copy, file, true); File.Delete(copy); }
                else if (File.Exists(file)) File.Delete(file);   // the test made it
            });
        }

        private static void ReloadBans() =>
            typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);

        private bool WritePacks()
        {
            string root = Path.Combine(Paths.GameRootPath, "CWAN", "scripts");
            var taken = Packs.Where(p => Directory.Exists(Path.Combine(root, p))).ToList();
            Check("no folder of the test's packs is there already", taken.Count == 0, string.Join(", ", taken));
            if (taken.Count > 0) return false;
            var made = new[] { root, Path.GetDirectoryName(root) }.Where(d => !Directory.Exists(d)).ToList();
            _undo.Add(() =>
            {
                foreach (var p in Packs)
                    if (Directory.Exists(Path.Combine(root, p))) Directory.Delete(Path.Combine(root, p), true);
                foreach (var d in made)
                    if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            });
            var assembly = typeof(ScriptTest).Assembly;
            int files = 0;
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("packs/", StringComparison.Ordinal)))
            {
                var path = Path.Combine(root, name.Substring("packs/".Length).Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var from = assembly.GetManifestResourceStream(name))
                using (var to = File.Create(path)) from.CopyTo(to);
                files++;
            }
            Check("the test packs are written", files == Packs.Length * 2, files + " files");
            return files == Packs.Length * 2;
        }

        protected override void Restore()
        {
            _done = true;
            try { HostTools.Api.Unban("DirectIp", _testId, "scripttest"); } catch (Exception) { }
            // Each on its own: one that fails doesn't keep the others from being put back.
            foreach (var undo in Enumerable.Reverse(_undo))
            {
                try { undo(); }
                catch (Exception e) { Info("couldn't put something back: " + e.Message); }
            }
            try { if (_undo.Count > 0) ReloadBans(); } catch (Exception) { }
#if NET6_0_OR_GREATER
            try { FriendsOnlyHost.Restore(); }
            catch (Exception e) { Info("couldn't put the friends-only option back: " + e.Message); }
#endif
        }

        // ---------------------------------------------------------------- helpers

        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { L.LogError("[selftest] command '" + line + "' threw " + e); }
        }

        private static IEnumerator Console(string line, StringBuilder said)
        {
            int from;
            lock (ConsoleLines) from = ConsoleLines.Count;
            Cmd(line);
            yield return Wait(0.5f);
            lock (ConsoleLines) said.Append(string.Join("\n", ConsoleLines.Skip(from)));
        }

        // Has a pack run one of its tasks, and waits for its "done".
        private IEnumerator Ask(string pack, string task)
        {
            Report.Lines(pack).RemoveAll(l => l == "done=" + task || l.StartsWith("placement=", StringComparison.Ordinal));
            Report.Ask(pack, task);
            var o = new Outcome();
            yield return Until(() => Report.Lines(pack).Contains("done=" + task), 10f, o);
            Check($"{pack} ran '{task}'", o.Ok);
            var error = Report.Value(pack, "error");
            if (error != null) Check($"{pack} '{task}' without a script error", false, error);
            Report.Lines(pack).RemoveAll(l => l.StartsWith("error=", StringComparison.Ordinal));
        }

        private static void Expect(string what, string pack, string key, string want)
        {
            var got = Report.Value(pack, key);
            Check(what, got == want, $"{key}: got {got ?? "(nothing)"}, want {want}");
        }

        private static string Newest() => HostTools.Api.ReadAudit(1).Select(e => e.ToString()).FirstOrDefault() ?? "";

        private static ModPlayer Local(int i) => Net.LocalPlayers.OrderBy(p => p.LocalPlayerId).ElementAt(i);

        private static string Id(ModPlayer p) => p.NetworkId.ToString(CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------- S0

        private IEnumerator Modules()
        {
            var said = new StringBuilder();
            yield return Console("ws modules", said);
            foreach (var line in new[]
            {
                "hosttools.info 1.0, Host Tools", "hosttools.emotes 1.0, Host Tools",
                "hosttools.kick 1.0, Host Tools, grant hosttools.kick", "hosttools.ban 1.0, Host Tools, grant hosttools.ban",
            })
                Check("S0 'ws modules' lists " + line, said.ToString().Contains(line), said.ToString());
            var unknown = Enum.GetNames(typeof(HostTools.Api.Result)).Except(ApiResults.Names).ToList();
            Check("S0 every Api.Result is one the offline rules test lists", unknown.Count == 0, string.Join(", ", unknown));
            said = new StringBuilder();
            yield return Console("ws list", said);
            var list = said.ToString();
            foreach (var pack in new[] { Read, Kick, CmdPack, Ban })
                Check("S0 " + pack + " is running", list.Contains(pack + " Running"), list);
        }

        // Each module's table as a pack sees it, and its events, against the one list the code registers from.
        private IEnumerator Names()
        {
            yield return Ask(Read, "names");
            yield return Ask(Kick, "names");
            yield return Ask(Ban, "names");
            foreach (var (pack, surface) in new[]
            {
                (Read, ScriptSurface.Info), (Read, ScriptSurface.Emotes), (Kick, ScriptSurface.Kick), (Ban, ScriptSurface.Ban),
            })
            {
                string prefix = "fn " + surface.Name + ".";
                var got = Report.Lines(pack).Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l.Substring(prefix.Length))
                    .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
                var want = surface.Functions.OrderBy(n => n, StringComparer.Ordinal).ToList();
                Check("S0 the functions of " + surface.Name + " are ScriptSurface's", got.SequenceEqual(want), string.Join(", ", got));
                foreach (var e in surface.Events)
                    Expect("S0 a pack can listen to " + surface.Name + "." + e, Read, "event " + surface.Name + "." + e, "true|nil");
            }
            Expect("S0 an event that isn't there is refused", Read, "event nosuch", "false|nil");
        }

        // Notes every 10 s under 20 fps (as HostToolsNetTest): there the game's clock runs slower than the wall clock, so prompts
        // and the toolkit's 4 s before a kick take longer.
        private IEnumerator WatchFrames()
        {
            while (!_done)
            {
                float real = Time.realtimeSinceStartup, game = Time.unscaledTime, scaled = Time.time, last = real, worst = 0f;
                int frames = 0;
                while (Time.realtimeSinceStartup - real < 10f)
                {
                    yield return null;
                    frames++;
                    worst = Mathf.Max(worst, Time.realtimeSinceStartup - last);
                    last = Time.realtimeSinceStartup;
                }
                float took = Time.realtimeSinceStartup - real;
                if (frames < took * 20f)
                    Info($"slow: {frames / took:F1} fps over {took:F0} s, worst frame {worst * 1000f:F0} ms; clocks: unscaledTime {Time.unscaledTime - game:F1} s, time {Time.time - scaled:F1} s");
            }
        }

        // ---------------------------------------------------------------- S1

        private IEnumerator Reads()
        {
            yield return ReadAll("first", true, 0);

            var cheats = _hostTools["Rules", "CheatsAllowed"] as ConfigEntry<bool>;
            cheats.Value = false;
            yield return ReadAll("cheats off", false, 0);
            cheats.Value = true;

            var r = HostTools.Api.Ban("DirectIp", _testId, "HT test", "t1 ban by ID", "scripttest");
            Check("S1 a test ban by ID is taken", r == HostTools.Api.Result.Done, r.ToString());
            yield return Wait(1f);
            Expect("S1 the pack hears hosttools.info.banned (no PC for someone who isn't here)", Read, "banned",
                "HT test|scripttest|t1 ban by ID|nil|nil");
            yield return ReadAll("with a ban", true, 0);
            HostTools.Api.Unban("DirectIp", _testId, "scripttest");
        }

        private IEnumerator ReadAll(string when, bool cheats, int leaving)
        {
            yield return Ask(Read, "read");
            string at = "S1 (" + when + ") ";
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var assembly = typeof(HostTools.Api).Assembly;
            var cap = assembly.GetType("HostTools.Cap").GetMethod("CurrentCap", flags).Invoke(null, null);
            var bans = assembly.GetType("HostTools.BanStore").GetProperty("Count", flags).GetValue(null);
            Expect(at + "version", Read, "version", "1|0");
            Expect(at + "active", Read, "active", "true|nil");
            Expect(at + "max_players", Read, "max_players", cap + "|nil");
            Expect(at + "player_count", Read, "player_count", UnitySingleton<GameInstance>.Instance.GetPlayerControllers().Count + "|nil");
            Expect(at + "ban_count", Read, "ban_count", bans + "|nil");
            Expect(at + "cheats_allowed", Read, "cheats_allowed", (cheats ? "true" : "false") + "|nil");
            var samePc = "2|" + Id(Local(0)) + ":true;" + Id(Local(1)) + ":true";
            for (int i = 0; i < 2; i++)
            {
                var p = Local(i);
                string id = Id(p), who = at + "player " + (i + 1) + " ";
                var platform = ModPlatformId.From(p.Platform, p.PlatformId);
                Expect(who + "is staff", Read, "is_staff " + id, "true|nil");
                Expect(who + "is on the host's PC", Read, "on_host_pc " + id, "true|nil");
                Expect(who + "guest", Read, "is_guest " + id, (i > 0 ? "true" : "false") + "|nil");
                Expect(who + "PC is 0", Read, "pc " + id, "0|true");
                Expect(who + "platform", Read, "platform " + id,
                    (platform.Known ? new[] { "", "Steam", "Epic", "DirectIp" }[(int)platform.Platform] : "") + "|nil");
                Expect(who + "isn't banned", Read, "is_banned " + id, "false|nil");
                Expect(who + "isn't leaving", Read, "leaving " + id, "false|nil");
                Expect(who + "same_pc: both local players, as player handles, first player first", Read, "same_pc " + id, samePc);
            }
        }

        // ---------------------------------------------------------------- S2

        private IEnumerator Refusals()
        {
            var before = Newest();
            var store = typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore").GetProperty("Count", BindingFlags.NonPublic | BindingFlags.Static);
            var bans = store.GetValue(null);
            yield return Ask(Kick, "refuse");
            for (int i = 0; i < 2; i++)
            {
                string id = Id(Local(i));
                Expect($"S2 kick.can refuses the host's player {i + 1}", Kick, "can " + id, "false|host|nil");
                Expect($"S2 kick.kick refuses the host's player {i + 1}", Kick, "kick " + id, "false|host|nil");
            }
            yield return Ask(Ban, "refuse");
            for (int i = 0; i < 2; i++)
            {
                string id = Id(Local(i));
                Expect($"S2 ban.can refuses the host's player {i + 1}", Ban, "can " + id, "false|host|nil");
                Expect($"S2 ban.ban refuses the host's player {i + 1}", Ban, "ban " + id, "false|host|nil");
                Check($"S2 the host's player {i + 1} isn't banned", !HostTools.Api.IsBanned(Local(i)));
            }
            Check("S2 the refused bans store nothing", Equals(store.GetValue(null), bans), $"{bans} -> {store.GetValue(null)}");
            foreach (var (key, text) in new[]
            {
                ("long_reason", "reason is too long (max 200)"), ("long_message", "message is too long (max 200)"),
                ("bad_scope", "scope must be \"player\" or \"pc\""), ("bad_text", "reason must be a string"),
                ("colon", "call it with '.', not ':'"),
            })
            {
                var got = Report.Value(Kick, key);
                Check("S2 a script error: " + text, got != null && got.StartsWith("false|", StringComparison.Ordinal) && got.Contains(text), got ?? "(nothing)");
            }
            Check("S2 refusals write no audit line", Newest() == before, Newest());
        }

        // ---------------------------------------------------------------- S3

        private IEnumerator Permissions()
        {
            var said = new StringBuilder();
            yield return Console("ws list", said);
            var list = said.ToString();
            Check("S3 the unapproved pack isn't running and says why",
                !list.Contains(NoGrant + " Running") && list.Contains("needs your OK: " + KickLabel) && Report.Lines(NoGrant).Count == 0, list);
            var approval = Approval(Kick, "hosttools.kick");
            approval.Value = false;
            yield return Wait(0.5f);
            yield return Ask(Kick, "probe");
            var got = Report.Value(Kick, "probe");
            Check("S3 the permission taken back mid-game: the next call errors",
                got != null && got.StartsWith("false|", StringComparison.Ordinal) && got.Contains("the host took back the permission"), got ?? "(nothing)");
            approval.Value = true;
            yield return Wait(0.5f);
            yield return Ask(Kick, "probe");
            Expect("S3 given again: the call works", Kick, "probe", "true|false|host");
        }

        // ---------------------------------------------------------------- S4

        private IEnumerator Command()
        {
            var name = Local(1).Name;
            Report.Lines(CmdPack).Clear();
            yield return Console("cmd htkick \"" + name + "\"", new StringBuilder());
            var o = new Outcome();
            yield return Until(() => Report.Value(CmdPack, "cmd") != null, 10f, o);
            Expect("S4 the host's own command passes the permission check and is refused for the host's PC", CmdPack, "cmd", "true|false|host");
        }

        // ---------------------------------------------------------------- S5

        private static List<string> Played() =>
            Report.Lines(Read).Where(l => l.StartsWith("played=", StringComparison.Ordinal)).Select(l => l.Substring("played=".Length)).ToList();

        private List<string> _keys = new List<string>();

        private IEnumerator EmoteRpc()
        {
            yield return Ask(Read, "keys");
            var said = Report.Value(Read, "keys") ?? "";
            int bar = said.IndexOf('|');
            _keys = bar > 0 && said.Substring(0, bar) != "nil" ? said.Substring(bar + 1).Split('\t').ToList() : new List<string>();
            Check("S5 emotes.keys() lists the game's emotes", _keys.Count > 0, said);
            Info("S5 keys: " + string.Join(" | ", _keys));
            Expect("S5 thumbs_up() is the wheel's thumbs up", Read, "thumbs_up", "Thumbs Up|nil");
            Expect("S5 thumbs_down() is the wheel's thumbs down", Read, "thumbs_down", "Thumbs Down|nil");
            if (_keys.Count == 0) yield break;

            var second = Local(1);
            var character = LocalPc(1)?.GetPlayerCharacter();
            Check("S5 the second player has a character", character);
            if (!character) yield break;
            foreach (var key in _keys)
            {
                int before = Played().Count;
                character.PlayEmote(key);
                yield return Wait(0.6f);
                var got = Played().Skip(before).ToList();
                Check($"S5 (P1a) the host's own emote '{key}' arrives for that player", got.Count == 1 && got[0] == Id(second) + "|" + key,
                    string.Join(", ", got));
            }

            // Free text in place of a key: dropped. The known key after them shows that this way of sending arrives at all.
            int rpc = ModRpc.NumberOf(character, "ServerEmote");
            Check("S5 ServerEmote has an RPC number", rpc >= 0, rpc.ToString());
            if (rpc < 0) yield break;
            int from = Played().Count;
            foreach (var text in new[] { "<b>x</b>", new string('a', 300), _keys[0] })
            {
                Check($"S5 sends an emote of {text.Length} characters", ModRpc.Send(character, (byte)rpc, ModRpcTarget.Server, text));
                yield return Wait(0.6f);
            }
            var after = Played().Skip(from).ToList();
            Check("S5 (M1) markup and a 300-character key raise nothing; a known key sent the same way does",
                after.Count == 1 && after[0] == Id(second) + "|" + _keys[0], string.Join(", ", after));
        }

        // Every button of player 1's wheel, pressed: what a player without mods can actually send.
        private IEnumerator WheelButtons()
        {
            var first = Local(0);
            var mine = LocalPc(0);
            UIGameplayEmoteWheel wheel = null;
            foreach (var w in Resources.FindObjectsOfTypeAll<UIGameplayEmoteWheel>())
                if (w && Edition.WheelOwner(w) == mine) wheel = w;
            Check("S5 (F2) player 1 has an emote wheel", wheel);
            if (!wheel) yield break;

            var sent = new HashSet<string>();
            foreach (var button in wheel.GetComponentsInChildren<Button>(true))
            {
                if (!button) continue;
                int before = Played().Count;
                var where = (button.transform.parent ? button.transform.parent.name : "?") + " / " + button.name;
                var sprites = string.Join(", ", button.GetComponentsInChildren<Image>(true).Where(i => i && i.sprite).Select(i => i.sprite.name));
                try { button.onClick.Invoke(); }
                catch (Exception e) { Info($"S5 wheel {where}: pressing threw {e.GetType().Name}: {e.Message}"); }
                yield return Wait(0.6f);
                var got = Played().Skip(before).Where(x => x.StartsWith(Id(first) + "|", StringComparison.Ordinal))
                    .Select(x => x.Substring(x.IndexOf('|') + 1)).ToList();
                foreach (var key in got) sent.Add(key);
                Info($"S5 wheel {where} [{sprites}] -> {(got.Count == 0 ? "(no emote)" : string.Join(", ", got))}");
            }
            Check("S5 (F2) the wheel's buttons send emotes that arrive", sent.Count > 0, sent.Count + " keys");
            Info("S5 keys the wheel sends: " + string.Join(" | ", sent.OrderBy(k => k, StringComparer.Ordinal)));

            // A picture of each of the wheel's menus, to tell where the thumbs are. LateUpdate would close the wheel at once
            // with no button held, so the component is off while they're taken.
            var menus = Edition.WheelMenus(wheel);
            wheel.Show();
            wheel.enabled = false;
            foreach (var menu in menus)
            {
                foreach (var other in menus) other.SetActive(other == menu);
                menu.transform.localScale = Vector3.one;
                yield return Wait(0.5f);
                yield return Shot("wheel-" + menu.name.Replace(' ', '-'));
            }
            foreach (var menu in menus) menu.SetActive(false);
            wheel.enabled = true;
            wheel.Hide();
        }
    }
}
