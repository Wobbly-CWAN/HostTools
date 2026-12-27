// HostToolsNetTest: Host Tools between two PCs, on the testing kit's network mode, over direct IP (the game's Lite transport) or EOS.
// The host (desktop) runs Host Tools and this test; the client (laptop) runs this test only, no Host Tools, so it stays a
// vanilla client as far as Host Tools goes. Never released.
//
// The host drives Host Tools as a host would: its console commands (players, kick, ban, unban, config), its Server menu
// (KitProbe) where the console has no command, and its public API for reading back (audit log, ban state, events). The
// client does what a vanilla player does (split-screen guests, the phone box's own request, the game's travel request,
// joining by IP) and reads what its screen shows. Cases, in order (CasesCs):
//   1 cap and joins   2 roster   3 kick one guest, kick a PC with a message   4 phone box   5 travel rule   6 ban
//   7 and 8, only with Cheats Menu on both PCs: locks and the travel rule against it, its spawn during the phone-box wait
//   9 big lobby (7 players)   10 a 4-player job   11 phone box with guests   12 kicks and rejoins in a big lobby
//   (9-12 run between 5 and 6)
//   13 edition extras (both editions; run last): Host Tools' log, the EOS session, the live cap, the time and weather locks,
//   close joins
// On a Game Pass host: 3a expects Unavailable, 7-12 are skipped.
// then the kit's leave. Kick and ban leave and rejoin inside one client step: the kit fails a client that drops its
// connection between steps.
//
// Over EOS a stranger tripwire (Tripwire.cs) ends the run when anyone but the client is in the lobby.
//
// Data safety: bans.json and audit.log are copied aside before the run and put back after; every Host Tools setting the
// test changes (from its own code or through the console) is put back in Restore.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HawkNetworking;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;

namespace HostToolsNetTest
{
    [BepInPlugin(Guid, "Host Tools NetTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    // Soft: the client runs without Host Tools. On the host it only orders the load.
    [BepInDependency(ModGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [ModNetwork(NetworkSide.Everyone)]
    public partial class NetTest : SelfTestPlugin
    {
        public const string Guid = "cwan.hosttools.nettest";
        public const string ModGuid = "cwan.hosttools";
        private const int Cap = 8;
        private const string TestLobby = "Host Tools test lobby";

        protected override bool AutoPatch => false;
        protected override float SectionLimit => 600f;
        protected override float WorldLimit => 5400f;

        private readonly ConfigEntry<string> _only;

        // Console replies and the game's log (both machines), for the console checks.
        private static readonly List<string> Console = new List<string>();
        // Every banner (the game's top-left notification) this machine showed, with the time it appeared.
        private static readonly List<(float at, string text)> Banners = new List<(float, string)>();

        // host side
        private ConfigFile _cfg;
        private readonly Dictionary<ConfigEntryBase, object> _saved = new Dictionary<ConfigEntryBase, object>();
        private bool _filesBackedUp, _ready;
        private readonly List<(string file, string backup)> _backups = new List<(string, string)>();
        private readonly List<string> _events = new List<string>();
        private Action _unwatch;
        // The client's PC as Host Tools names it: `DirectIp:<address>` over direct IP (from the roster), `Epic:<id>` over EOS
        // (the client's own, from step my-id).
        private string _clientKey;

        private bool HasClient(string text) => _clientKey == null || (text ?? "").IndexOf(_clientKey, StringComparison.OrdinalIgnoreCase) >= 0;
        private bool SameKey(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public NetTest()
        {
            _only = BindConfig("NetTest", "Only", "", "Run only these cases (comma-separated numbers 1-13; empty: all). Later cases expect the earlier ones' state, so pick from the start.");
        }

        protected override IEnumerator WorldChecks() { yield break; }   // network mode only

        private bool Want(int n)
        {
            var w = _only.Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return w.Count == 0 || w.Contains(n.ToString());
        }

        // ================================================================== setup and restore

        protected override void BeforeWorld()
        {
            Edition.HookUnityLog(OnLog);
            StartCoroutine(WatchBanners());
            StartCoroutine(WatchFrames());
            var mod = PluginInstance(ModGuid) as BaseUnityPlugin;
            bool here = mod != null;
            if (!IsNetHost)
            {
                Check("client: Host Tools isn't installed here (a vanilla client as far as Host Tools goes)", !here);
                return;
            }
            // Before hosting, so it covers the whole session (Tripwire.cs).
            if (NetOverEos) StartCoroutine(WatchStrangers());
            Check("host: Host Tools is loaded", here, here ? mod.Info.Metadata.Version.ToString() : "");
            if (!here) return;
            _cfg = mod.Config;
            Check("host: Host Tools reports API version 1", HostSide.ApiVersion() == 1, HostSide.ApiVersion().ToString());
            foreach (var g in ModPatches.Of(mod)) Check($"host: patch group '{g.Name}' is on", g.Active, g.Error ?? "");
            try { BackUpHostToolsFiles(); }
            catch (Exception e) { Check("host: bans.json and the audit log are backed up", false, e.Message); return; }   // no case runs without the backup
            // Before hosting: the cap prefix and the session start read these.
            Set("Dev", "TreatEveryHostAsCustom", true);
            Set("Server", "MaxPlayers", Cap);
            Set("Server", "LobbyName", TestLobby);
            Set("Rules", "TravelStaffOnly", false);
            Set("Announce", "Repeat", false);   // no banner from a timer during the banner checks
            Set("World", "LockTime", false);
            Set("World", "LockWeather", false);
            _unwatch = HostSide.WatchEvents(_events);
            _ready = true;
        }

        protected override void Restore()
        {
            _watching = false;
            if (!IsNetHost || _cfg == null) return;
            if (_tripped && _ready) SkipRemainingCases();   // tripped before the cases started
            try { _unwatch?.Invoke(); } catch (Exception e) { Info("unwatching Host Tools' events failed: " + e.Message); }
            foreach (var kv in _saved)
            {
                try { kv.Key.BoxedValue = kv.Value; }
                catch (Exception e) { Info($"couldn't put back {kv.Key.Definition}: {e.Message}"); }
            }
            Info($"put back {_saved.Count} Host Tools settings: {string.Join(", ", _saved.Keys.Select(k => k.Definition.Section + "." + k.Definition.Key))}");
            if (_clientKey != null && ModPlatformId.TryParseKey(_clientKey, out var k)) { try { HostSide.Unban(k.Platform.ToString(), k.Id); } catch (Exception) { } }
            PutBackHostToolsFiles();
        }

        private void Set<T>(string section, string key, T value)
        {
            if (!_cfg.TryGetEntry<T>(section, key, out var e)) { Check($"host: Host Tools has the setting {section}.{key}", false); return; }
            if (!_saved.ContainsKey(e)) _saved[e] = e.Value;
            e.Value = value;
        }

        /// <summary>Notes a setting's value before the console changes it, so Restore puts it back.</summary>
        private void Remember(string section, string key)
        {
            ConfigEntryBase e = null;
            if (_cfg != null) foreach (var kv in _cfg) if (kv.Key.Section == section && kv.Key.Key == key) e = kv.Value;
            if (e == null) { Check($"host: Host Tools has the setting {section}.{key}", false); return; }
            if (!_saved.ContainsKey(e)) _saved[e] = e.BoxedValue;
        }

        private T Setting<T>(string section, string key) => _cfg != null && _cfg.TryGetEntry<T>(section, key, out var e) ? e.Value : default;

        private static string HostToolsFolder => Path.Combine(Paths.ConfigPath, "HostTools");
        private static string BansPath => Path.Combine(HostToolsFolder, "bans.json");

        // Host Tools' files are copied aside before the test touches them and put back after (the runner also restores
        // BepInEx/config, but a run by hand doesn't). bans.json.bak and audit.1.log too: a ban or unban rewrites the .bak,
        // and a full audit.log rotates into audit.1.log. A file that wasn't there before is deleted.
        private static readonly string[] HostToolsFiles = { "bans.json", "bans.json.bak", "bans.json.tmp", "audit.log", "audit.1.log" };

        private void BackUpHostToolsFiles()
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(HostToolsFolder);
            foreach (var name in HostToolsFiles)
            {
                string file = Path.Combine(HostToolsFolder, name);
                string to = null;
                if (File.Exists(file)) { to = file + ".nettest-" + stamp; File.Copy(file, to, true); }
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
            // The running mod reads the restored file again.
            try { HostSide.ReloadBans(); } catch (Exception e) { Info("reloading bans.json failed: " + e.Message); }
        }

        // ================================================================== helpers, both machines

        internal static object LoadedPlugin(string guid) => PluginInstance(guid);

        private static void OnLog(string msg, string trace, LogType type)
        {
            if (msg == null) return;
            lock (Console) Console.Add(msg);
            if (type != LogType.Exception) return;
            lock (Exceptions)
            {
                ExceptionCount++;
                Exceptions.Add(msg.Replace('\n', ' ') + " @ " + (trace ?? "").Split('\n')[0].Trim()
                               + (trace != null && trace.Contains("HostTools") ? " (HostTools in the stack)" : ""));
                if (Exceptions.Count > 20) Exceptions.RemoveAt(0);
            }
        }

        private static int ExceptionCount;
        private static readonly List<string> Exceptions = new List<string>();   // the last 20

        private static List<string> ExceptionTextsSince(int count)
        {
            lock (Exceptions) return Exceptions.Skip(Math.Max(0, Exceptions.Count - (ExceptionCount - count))).ToList();
        }

        private static string ExceptionsSince(int count) => string.Join(" | ", ExceptionTextsSince(count));

        /// <summary>
        /// Notes every 10 s under 20 fps in the log. There the game's clocks run slower than the wall clock (a frame counts for at most
        /// 0.05 s), so animations, prompts and the toolkit's 4 s before a kick all take longer.
        /// </summary>
        private static IEnumerator WatchFrames()
        {
            while (true)
            {
                float real = Now, game = GameNow, scaled = Time.time, last = real, worst = 0f;
                int frames = 0;
                while (Now - real < 10f)
                {
                    yield return null;
                    frames++;
                    worst = Mathf.Max(worst, Now - last);
                    last = Now;
                }
                float took = Now - real;
                if (frames < took * 20f)
                    Info($"slow: {frames / took:F1} fps over {took:F0} s, worst frame {worst * 1000f:F0} ms; clocks: unscaledTime {GameNow - game:F1} s, time {Time.time - scaled:F1} s");
            }
        }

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
                        lock (Banners) Banners.Add((Time.realtimeSinceStartup, now));
                        Info("banner: " + now.Replace('\n', '|'));
                    }
                    last = now;
                }
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        private static string CurrentBanner()
        {
            foreach (var p in UnityEngine.Object.FindObjectsOfType<UINotificationPrompt>())
            {
                if (!p || !p.isActiveAndEnabled) continue;
                var t = p.GetComponentInChildren<TMP_Text>(true);
                if (t) return t.GetParsedText();
            }
            return null;
        }

        /// <summary>When a banner matching <paramref name="match"/> first showed at or after <paramref name="since"/>; -1 if none.</summary>
        private static float BannerAt(Func<string, bool> match, float since)
        {
            lock (Banners)
                foreach (var b in Banners)
                    if (b.at >= since && match(b.text)) return b.at;
            return -1f;
        }

        private static float BannerAt(string text, float since) => BannerAt(t => t == text, since);

        private static string BannersSince(float since)
        {
            lock (Banners) return string.Join(" | ", Banners.Where(b => b.at >= since).Select(b => $"'{b.text.Replace('\n', ' ')}' at +{b.at - since:F1} s"));
        }

        private static List<string> ActiveTexts() =>
            UnityEngine.Object.FindObjectsOfType<TMP_Text>().Where(t => t && t.isActiveAndEnabled).Select(t => t.GetParsedText()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

        /// <summary>The game's "kicked" screen (a generic prompt; "You were kicked" on an English game) is up.</summary>
        private static string KickedText()
        {
            var hits = UnityEngine.Object.FindObjectsOfType<TMP_Text>().Where(t => t && t.isActiveAndEnabled && !t.GetComponentInParent<UINotificationPrompt>())
                .Select(t => t.GetParsedText()).Where(t => t != null && t.IndexOf("kick", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return hits.Count > 0 ? string.Join(" | ", hits) : null;
        }

        private static bool KickedShowing() => KickedText() != null;

        private static void HideGenericPrompt()
        {
            if (!UnitySingleton<UIPromptsCanvas>.InstanceExists) return;
            var c = UnitySingleton<UIPromptsCanvas>.Instance;
            if (c && c.IsShowingGeneric()) c.HideGenericPrompt();
        }

        private static string PromptText(PlayerController pc)
        {
            var prompt = BasicPrompt(pc);
            if (!prompt || !prompt.IsShowing()) return "(no prompt)";
            return string.Join(" | ", prompt.GetComponentsInChildren<TMP_Text>(false).Select(t => t.GetParsedText()).Where(x => x.Length > 0)).Replace('\n', ' ');
        }

        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { L.LogError("[selftest] command '" + line + "' threw " + e); }
        }

        /// <summary>Runs a console line and checks that what it printed contains every one of <paramref name="expect"/>.</summary>
        private IEnumerator Answers(string line, params string[] expect)
        {
            int from = Console.Count;
            Cmd(line);
            yield return Frames(3);
            string said = Said(from);
            var missing = expect.Where(x => said.IndexOf(x, StringComparison.OrdinalIgnoreCase) < 0).ToList();
            Check($"console '{line}' answers", said.Length > 0 && missing.Count == 0,
                (missing.Count > 0 ? "missing: " + string.Join(", ", missing) + "; " : "") + Cut(said, 400));
        }

        private static string Said(int from) { lock (Console) return string.Join("\n", Console.Skip(from)); }

        private static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s.Replace('\n', '|') : s.Substring(0, n).Replace('\n', '|') + "...";

        private static float Now => Time.realtimeSinceStartup;

        /// <summary>The clock the toolkit counts a leaving player's 4 s with.</summary>
        private static float GameNow => Time.unscaledTime;

        private static string Took(float real, float game) => $"{real:F1} s ({game:F1} s on the game's clock)";

        private static ModPlayer HostPlayer => Net.LocalPlayers.OrderBy(p => p.LocalIndex).FirstOrDefault();
    }
}
