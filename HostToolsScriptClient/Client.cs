// The other PC of the two-PC script-call test: a player without mods. It can't be told anything, so it acts on what it sees:
//   join 1: plays "Thumbs Up" and "Thumbs Down", then adds a split-screen guest. The host's script drops the guest, then
//           kicks this PC, each with a message.
//   join 2: the script kicks this PC without a message.
//   join 3: the script bans it. The next try has to be refused; the host unbans once it has seen that.
//   join 4: stays until the host ends the session.
// After each time it is thrown out it joins again. It photographs each banner (1 s after it shows), the game's "kicked"
// screen and each join, into <game>/HostToolsClient-shots/.
// Test only, never released. No host address is written to the log.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HawkNetworking;
using HostToolsScriptTwoPc;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HostToolsScriptClient
{
    [BepInPlugin(Guid, "Host Tools ScriptClient", "0.0.1")]
    public class Client : BaseUnityPlugin
    {
        public const string Guid = "cwan.hosttools.scriptclient";
        private const string P = "[selftest] ";
        private const int Joins = 4, MostFailures = 6;

        private ConfigEntry<bool> _auto, _quit;
        private ConfigEntry<int> _slot, _port, _idle;
        private ConfigEntry<string> _role, _ip;
        private bool _on, _started, _island, _menu;
        private string _liteWhy;
        private int _pass, _fail, _shots;
        private readonly List<(float at, string text)> _banners = new List<(float, string)>();
        private static ManualLogSource _log;
        private static string _saveRoot;

        public Client()
        {
            _log = Logger;
            _auto = Config.Bind("SelfTest", "Auto", false, "Join by itself (NetRole = client), then quit. Loads a save slot: use a copy.");
            _quit = Config.Bind("SelfTest", "QuitWhenDone", true, "Quit the game after the RESULT line.");
            _slot = Config.Bind("SelfTest", "SaveSlot", 5, "Save slot to join with.");
            _role = Config.Bind("SelfTest", "NetRole", "", "client; anything else does nothing.");
            _ip = Config.Bind("SelfTest", "NetHostIp", "127.0.0.1", "The host's address.");
            _port = Config.Bind("SelfTest", "NetPort", 27015, "UDP port the host listens on.");
            _idle = Config.Bind("SelfTest", "NetIdleSeconds", 1500, "The longest the whole run may take (seconds).");
            _on = _auto.Value && _role.Value.Trim().Equals("client", StringComparison.OrdinalIgnoreCase);
            if (_on) SwitchToLite();   // as early as possible: both network singletons read their type field when first touched
        }

        private void Awake()
        {
            if (!_on) { Logger.LogInfo(P + "script client: off (needs [SelfTest] Auto = true and NetRole = client)"); return; }
            gameObject.hideFlags |= HideFlags.HideAndDontSave;
            if (!RedirectSaves()) { Logger.LogError(P + "script client: the saves aren't redirected, so it won't touch the network or the saves"); return; }
            SceneManager.sceneLoaded += OnScene;
            StartCoroutine(StartWhenMenu());
        }

        private IEnumerator StartWhenMenu()
        {
            while (!_started)
            {
                if (SceneManager.GetActiveScene().name == "MainMenu") { _started = true; _menu = true; StartCoroutine(Run()); yield break; }
                yield return null;
            }
        }

        private void OnScene(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "WobblyIsland") _island = true;
            if (scene.name == "MainMenu") { _menu = true; _island = false; }
            else if (mode == LoadSceneMode.Single) _menu = false;
            if (scene.name == "MainMenu" && !_started) { _started = true; StartCoroutine(Run()); }
        }

        // ================================================================== the run

        private IEnumerator Run()
        {
            yield return Wait(3f);
            CloseEarlyAccess();
            var mods = new[] { "cwan.moddingtoolkit", "cwan.hosttools", "cwan.wobblyscript" }.Where(Chainloader.PluginInfos.ContainsKey).ToList();
            Check("client [test placement]: this PC has no toolkit, Host Tools or WobblyScript", mods.Count == 0, string.Join(", ", mods));
            Check("client [test placement]: the direct-IP switch applied before the network started",
                _liteWhy == null && HawkNetworkManager.DefaultInstance is LiteNetworkManager, _liteWhy ?? "");
            if (mods.Count > 0 || !(HawkNetworkManager.DefaultInstance is LiteNetworkManager)) { Finish(); yield break; }
            float t0 = Now;
            while (SaveGameManager.Instance == null || SaveGameManager.Instance.GetSaveInfoData() == null)
            {
                if (Now - t0 > 60f) { Check("client: the save list loads", false, "60 s"); Finish(); yield break; }
                yield return null;
            }
            StartCoroutine(WatchBanners());
            StartCoroutine(WatchFrames());

            int joins = 0, refused = 0, failures = 0;
            float began = Now;
            while (joins < Joins && failures < MostFailures && Now - began < _idle.Value)
            {
                HideGenericPrompt();
                yield return Wait(1f);
                bool cleared = KickedText() == null;
                _island = false;
                Say($"joining the host (join {joins + 1})");
                Join();
                float at = Now;
                while (!InWorld() && !(cleared && Now - at > 2f && KickedText() != null) && Now - at < 120f) yield return null;
                if (InWorld())
                {
                    joins++;
                    failures = 0;
                    yield return Joined(joins);
                }
                else
                {
                    // An old screen that never went away says nothing about this try.
                    var screen = cleared ? KickedText() : null;
                    if (screen != null) { refused++; Say($"join refused: the game's screen says '{screen}'"); yield return Shot("refused-" + refused); }
                    else { failures++; Say($"no answer from the host within 120 s (try {failures})"); }
                    yield return BackToMenu();
                    yield return Wait(20f);
                    continue;
                }
                yield return BackToMenu();
                yield return Wait(8f);
            }
            Check("client: banned, a try to join is refused (the game's 'kicked'), and it is in again after the unban",
                refused >= 1 && joins == Joins, $"{refused} refused, {joins} joins");
            Check($"client [test placement]: all {Joins} joins happened", joins == Joins, $"{joins}");
            Finish();
        }

        // One stay in the host's world, to the disconnect.
        private IEnumerator Joined(int n)
        {
            float t0 = Now;
            Say($"in the host's world (join {n})");
            yield return Wait(5f);
            StartCoroutine(ShotWorldUp("join-" + n));   // beside the run, so a slow load doesn't hold the emotes back
            bool guestIn = false, guestOut = false;
            // The emotes go round every 10 s: the game may drop one, and after a rejoin they tell the host this PC is in.
            float nextUp = t0 + 15f, downAt = float.MaxValue, askedAt = -1f, nextPicture = 0f;
            bool askedAgain = false;
            if (n > 1) { Emote("Thumbs Up"); nextUp = Now + 10f; }
            while (Connected() && !_menu && Now - t0 < _idle.Value)
            {
                if ((n > 1 || !guestOut) && Now >= nextUp)
                {
                    nextUp = Now + 10f;
                    Emote("Thumbs Up");
                    if (n == 1) downAt = Now + 2f;
                }
                if (!guestOut && Now >= downAt) { downAt = float.MaxValue; Emote("Thumbs Down"); }
                if (n == 1 && askedAt < 0f && Now - t0 >= 40f) { askedAt = Now; AddGuest(); }
                if (askedAt >= 0f && !askedAgain && !guestIn && Now - askedAt >= 20f && LocalPcs().Count < 2) { askedAgain = true; AddGuest(); }
                int locals = LocalPcs().Count;
                if (locals >= 2) { if (!guestIn) Say("a split-screen guest is in"); guestIn = true; }
                if (guestIn && !guestOut && locals == 1 && Connected() && LocalPcs()[0]) { guestOut = true; Say("the split-screen guest was dropped; the first player is still in"); }
                // The kick of this PC comes a little later: pictures until then, whatever the banners' text reads as.
                if (guestOut && Now >= nextPicture) { nextPicture = Now + 1f; StartCoroutine(Shot("waiting-" + n)); }
                yield return null;
            }
            float gone = Now;
            bool ended = !Connected() || _menu;
            Say($"out of the host's world after {gone - t0:F0} s (join {n})");
            yield return Wait(1f);
            yield return Shot("out-" + n);
            var banners = _banners.Where(b => b.at >= t0).ToList();
            var ours = banners.Where(b => b.text.StartsWith(Shared.MessageStart, StringComparison.Ordinal)).ToList();
            if (n == Joins) { Check("client: the host ends the last session", ended, ""); yield break; }
            Check($"client: thrown out of join {n}", ended, $"after {gone - t0:F0} s");

            float w = Now;
            while (KickedText() == null && Now - w < 15f) yield return null;
            var screen = KickedText();
            // The dialog is up during the load back; the picture waits for the menu.
            w = Now;
            while (screen != null && (!_menu || Loading()) && Now - w < 30f) yield return null;
            if (screen != null) yield return Shot("kicked-" + n);
            Check($"client: join {n} ends on the game's 'kicked' screen", screen != null, screen ?? "no such screen in 15 s");
            if (n == 1)
            {
                Check("client [test placement]: the split-screen guest joined", guestIn, "");
                Check("client: the guest's message showed, then only the guest was dropped",
                    guestOut && ours.Any(b => b.text == Shared.GuestMessage), Banners(ours, t0));
                var pcBanner = ours.Where(b => b.text == Shared.PcMessage).Select(b => b.at).DefaultIfEmpty(-1f).First();
                Check("client: the kick's message showed, and the disconnect came at least 2 s after it",
                    pcBanner >= 0f && gone - pcBanner >= 2f, pcBanner >= 0f ? $"{gone - pcBanner:F1} s after the banner" : Banners(ours, t0));
            }
            if (n == 2) Check("client: a kick without a message shows no banner", ours.Count == 0, Banners(ours, t0));
        }

        private IEnumerator BackToMenu()
        {
            float t0 = Now;
            while (!_menu && Now - t0 < 30f) yield return null;
            if (_menu) yield break;
            Say("not on the main menu yet; loading it");
            try { UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); }
            catch (Exception e) { Say("loading the main menu failed: " + e.Message); }
            t0 = Now;
            while (!_menu && Now - t0 < 90f) yield return null;
            Check("client: back on the main menu", _menu, "");
        }

        private void Join()
        {
            try
            {
                SaveGameManager.Instance.SetActiveSlot(s =>
                {
                    var wnm = WobblyNetworkManager.Instance;
                    wnm.SetIpAddress(_ip.Value);
                    wnm.SetPort((ushort)_port.Value);
                    wnm.JoinServer();
                }, _slot.Value);
            }
            catch (Exception e) { Check("client: the join starts", false, e.GetType().Name + ": " + e.Message); }
        }

        private void Emote(string key)
        {
            try
            {
                LocalPcs()[0].GetPlayerCharacter().PlayEmote(key);
                Say($"played the emote '{key}'");
            }
            catch (Exception e) { Check($"client [test placement]: playing the emote '{key}'", false, e.GetType().Name + ": " + e.Message); }
        }

        // As the testing kit's JoinLocalPlayer: a local player without a pad.
        private void AddGuest()
        {
            try
            {
                var manager = UnitySingleton<LocalPlayerManager>.Instance;
                int id = manager.GetAvaliableLocalId();
                var player = id > 0 ? Rewired.ReInput.players.GetPlayer(id) : null;
                if (player == null) { Check("client [test placement]: a free local player", false, "id " + id); return; }
                PlatformInstance.Instance.SetRewiredPlayerByLocalID(id, player);
                int last = SaveGameManager.Instance.GetLastSelectedPlayerSlot();
                LocalPlayerManager.LocalPlayerPlayerSelect[id] = last == 0 ? 1 : 0;   // another profile than player 1's
                manager.ClientRequestLocalPlayerJoin(player);
                Say("asked for a split-screen guest");
            }
            catch (Exception e) { Check("client [test placement]: asking for a split-screen guest", false, e.GetType().Name + ": " + e.Message); }
        }

        // ================================================================== what this PC shows

        // Every banner on screen, not only the first: a notice of the game's own can be up beside ours.
        private IEnumerator WatchBanners()
        {
            var up = new HashSet<string>();
            while (true)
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
                    _banners.Add((Now, text));
                    Say("banner: " + text.Replace('\n', '|'));
                    StartCoroutine(ShotAfter(1f, "banner-" + _banners.Count));
                }
                up = now;
                yield return new WaitForSecondsRealtime(0.05f);
            }
        }

        private static bool Loading() { var c = UnitySingleton<UILoadingCanvas>.GetRawInstance(); return c && c.IsShowingLoading(); }

        // The picture of the world, once the loading screen is gone.
        private IEnumerator ShotWorldUp(string name)
        {
            float t0 = Now;
            while (Loading() && Now - t0 < 60f) yield return null;
            yield return Wait(1f);
            yield return Shot(name);
        }

        /// <summary>Notes every 10 s under 20 fps (as HostToolsNetTest): there the game's clock runs slower than the wall clock.</summary>
        private IEnumerator WatchFrames()
        {
            while (true)
            {
                float real = Now, game = Time.unscaledTime, scaled = Time.time, last = real, worst = 0f;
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
                    Say($"slow: {frames / took:F1} fps over {took:F0} s, worst frame {worst * 1000f:F0} ms; clocks: unscaledTime {Time.unscaledTime - game:F1} s, time {Time.time - scaled:F1} s");
            }
        }

        private static string Banners(List<(float at, string text)> list, float since) => list.Count == 0 ? "no such banner"
            : string.Join(" | ", list.Select(b => $"'{b.text.Replace('\n', ' ')}' at +{b.at - since:F0} s"));

        /// <summary>The text of the game's "kicked" screen (an English game), or null.</summary>
        private static string KickedText()
        {
            var hits = FindObjectsOfType<TMP_Text>().Where(t => t && t.isActiveAndEnabled && !t.GetComponentInParent<UINotificationPrompt>())
                .Select(t => t.GetParsedText()).Where(t => t != null && t.IndexOf("kick", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return hits.Count > 0 ? string.Join(" | ", hits) : null;
        }

        private static void HideGenericPrompt()
        {
            if (!UnitySingleton<UIPromptsCanvas>.InstanceExists) return;
            var c = UnitySingleton<UIPromptsCanvas>.Instance;
            if (c && c.IsShowingGeneric()) c.HideGenericPrompt();
        }

        private IEnumerator ShotAfter(float seconds, string name)
        {
            yield return Wait(seconds);
            yield return Shot(name);
        }

        // Half size, JPEG, as WobblyScript's WobblyScriptShots. The number keeps them in order.
        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            try
            {
                var folder = Path.Combine(Paths.GameRootPath, "HostToolsClient-shots");
                Directory.CreateDirectory(folder);
                var full = ScreenCapture.CaptureScreenshotAsTexture();
                var small = RenderTexture.GetTemporary(full.width / 2, full.height / 2, 0);
                var before = RenderTexture.active;
                Graphics.Blit(full, small);
                RenderTexture.active = small;
                var half = new Texture2D(small.width, small.height, TextureFormat.RGB24, false);
                half.ReadPixels(new Rect(0, 0, small.width, small.height), 0, 0);
                half.Apply();
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(small);
                string file = (++_shots).ToString("00", CultureInfo.InvariantCulture) + "-" + name + ".jpg";
                File.WriteAllBytes(Path.Combine(folder, file), ImageConversion.EncodeToJPG(half, 80));
                Destroy(half);
                Destroy(full);
                Say("picture " + file);
            }
            catch (Exception e) { Say("no picture: " + e.GetType().Name + ": " + e.Message); }
        }

        private void Finish()
        {
            Logger.LogInfo($"{P}RESULT {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed, 0 skipped");
            if (_quit.Value) StartCoroutine(QuitSoon());
        }

        private static IEnumerator QuitSoon() { yield return Wait(3f); Application.Quit(); }

        // ================================================================== the game

        private static List<PlayerController> LocalPcs()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return new List<PlayerController>();
            var l = UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers();
            return l == null ? new List<PlayerController>() : l.Where(p => p).ToList();
        }

        private bool InWorld()
        {
            var l = LocalPcs();
            return _island && Connected() && l.Count > 0 && l[0].GetPlayerCharacter() != null;
        }

        private static bool Connected() => WobblyNetworkManager.InstanceExists && WobblyNetworkManager.Instance.IsConnected();

        private void SwitchToLite()
        {
            try
            {
                if (HawkNetworkManager.InstanceExists || WobblyNetworkManager.InstanceExists) { _liteWhy = "too late: the network singletons already exist"; return; }
                HawkNetworkManager.HawkNetworkManagerType = typeof(LiteNetworkManager);
                WobblyNetworkManager.HawkNetworkManagerType = typeof(WobblyNetworkManager);
                // Both exes: RichPresenceManager casts the transport to SteamP2PNetworkManager on every connect.
                var rp = AccessTools.Method(typeof(RichPresenceManager), "OnConnectToServer");
                if (rp != null) new Harmony(Guid + ".lite").Patch(rp, prefix: new HarmonyMethod(typeof(Client), nameof(SkipUnlessSteam)));
                _liteWhy = null;
            }
            catch (Exception e) { _liteWhy = e.ToString(); }
        }

        private static bool SkipUnlessSteam() => !(HawkNetworkManager.DefaultInstance is LiteNetworkManager);

        private void CloseEarlyAccess()
        {
            try
            {
                var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
                var showing = typeof(UIPromptsCanvas).GetMethod("IsShowingEarlyAccessPrompt", Type.EmptyTypes);
                var hide = typeof(UIPromptsCanvas).GetMethod("HideEarlyAccessPrompt", new[] { typeof(bool) });
                if (prompts && showing != null && hide != null && (bool)showing.Invoke(prompts, null)) hide.Invoke(prompts, new object[] { true });
            }
            catch (Exception e) { Say("closing the Early Access notice failed: " + e.Message); }
        }

        // The toolkit's SaveIsolation, for a run without it: persistentDataPath/CWAN/<id>/Save/.
        private bool RedirectSaves()
        {
            try
            {
                string file = Path.Combine(Path.Combine(Paths.GameRootPath, "CWAN"), "instance.json");
                if (!File.Exists(file)) { Logger.LogError(P + "script client: not a CWAN copy (no CWAN/instance.json)"); return false; }
                var m = Regex.Match(File.ReadAllText(file), "\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"");
                if (!m.Success) { Logger.LogError(P + "script client: CWAN/instance.json has no valid id"); return false; }
                string id = m.Groups["id"].Value.ToLowerInvariant();
                string root = Application.persistentDataPath + "/CWAN/" + id + "/Save/";
                Directory.CreateDirectory(root);
                var target = AccessTools.Method("SaveGameManager:GetPersistentSavePath");
                if (target == null) { Logger.LogError(P + "script client: SaveGameManager.GetPersistentSavePath not found"); return false; }
                _saveRoot = root;
                new Harmony(Guid + ".saves").Patch(target, postfix: new HarmonyMethod(typeof(Client), nameof(SavePathPostfix)));
                var info = Harmony.GetPatchInfo(target);
                if (info == null || info.Postfixes.Count == 0) { _saveRoot = null; Logger.LogError(P + "script client: the save redirect patch did not register"); return false; }
                Logger.LogInfo("CWAN copy " + id + ": saves go to " + root + " (redirected by the script client; no toolkit)");
                return true;
            }
            catch (Exception e) { _saveRoot = null; Logger.LogError(P + "script client: could not redirect saves: " + e); return false; }
        }

        private static void SavePathPostfix(ref string __result) { if (_saveRoot != null) __result = _saveRoot; }

        // ================================================================== log lines

        private void Check(string what, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            Logger.Log(ok ? LogLevel.Info : LogLevel.Error, $"{P}{(ok ? "PASS" : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        private static void Say(string msg) => _log.LogInfo(P + msg);

        private static float Now => Time.realtimeSinceStartup;

        private static IEnumerator Wait(float seconds)
        {
            float t0 = Now;
            while (Now - t0 < seconds) yield return null;
        }
    }
}
