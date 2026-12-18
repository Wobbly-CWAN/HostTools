using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// The lobby's name in the game's browser (design section 2). Empty: the game's default, the host's name.
    /// Steam exe: the lobby data <c>lobbyname</c>, which the game writes in <c>WobblyNetworkManager.OnServerCreated</c>
    /// (<c>SetServerName(GetMyPlayerName())</c>); a postfix there writes ours after it. Crossplay exe: the browser reads the EOS
    /// session's <c>SERVER_NAME</c> attribute, set once at creation from the EOS display name, so HostTools adds the attribute
    /// again through the game's own private calls (<c>GetSesssionModification</c>, <c>AddAttribute</c>, <c>UpdateSession</c>),
    /// as its <c>UpdateSession_FriendsOnly</c> does. Applied at session start, after OnServerCreated and on a change while hosting.
    /// </summary>
    internal static class LobbyName
    {
        internal const int MaxLength = 32;
        internal static PatchGroup Patches;

        private static MethodInfo _addAttribute, _sessionName, _toValue;
        private static float _eosRetryUntil = -1f;

        internal static string Wanted => (Settings.LobbyName.Value ?? "").Trim();

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Lobby name", g =>
            {
                g.Harmony.Patch(g.Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "OnServerCreated"), "WobblyNetworkManager.OnServerCreated"),
                    postfix: new HarmonyMethod(typeof(LobbyName), nameof(OnServerCreatedPostfix)));
            });
            if (GameRefs.IsCrossplayExe)
            {
                const string eos = "the lobby name in the Crossplay browser";
                _addAttribute = GameRefs.Need(AccessTools.Method(GameRefs.EosSessionManager, "AddAttribute"), "EOSSessionManager.AddAttribute", eos);
                _sessionName = GameRefs.Need(AccessTools.Method(GameRefs.EosSessionManager, "GetSessionName"), "EOSSessionManager.GetSessionName", eos);
                var valueType = _addAttribute?.GetParameters().ElementAtOrDefault(2)?.ParameterType;
                _toValue = valueType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "op_Implicit" && m.ReturnType == valueType && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
                GameRefs.Need(_toValue, "AttributeDataValue(string)", eos);
            }
            Settings.LobbyName.SettingChanged += (s, e) => ModSafe.Run(plugin, "lobby name", () => { if (CustomSession.Active) Apply("changed"); });
            Session.Started += () => { if (CustomSession.Active) Apply("session start"); };
        }

        private static void OnServerCreatedPostfix(bool success)
        {
            try { if (success && CustomSession.HostingAsCustom) Apply("server created"); }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "lobby name", e); }
        }

        /// <summary>Writes the name to the running lobby. The game's name (the host's) when the setting is empty.</summary>
        internal static void Apply(string why)
        {
            var hn = HawkNetworkManager.DefaultInstance;
            if (hn == null) return;
            string name = Wanted;
            if (name.Length == 0) name = hn.GetMyPlayerName();
            if (string.IsNullOrEmpty(name)) return;
            hn.SetServerName(name);
            string eos = GameRefs.IsCrossplayExe ? Eos(name) : "";
            HostToolsPlugin.L.LogInfo($"Lobby name '{name}' ({why}){eos}.");
            if (eos == ": EOS session not up yet") _eosRetryUntil = UnityEngine.Time.unscaledTime + 30f;
        }

        /// <summary>Called twice a second while hosting a custom game: the EOS session can come up after the server does.</summary>
        internal static void Tick()
        {
            if (_eosRetryUntil < 0f) return;
            if (UnityEngine.Time.unscaledTime > _eosRetryUntil) { _eosRetryUntil = -1f; HostToolsPlugin.L.LogWarning("Lobby name: the EOS session didn't come up within 30 s."); return; }
            if (EosSessionUp()) { _eosRetryUntil = -1f; Apply("EOS session up"); }
        }

        internal static void Reset() => _eosRetryUntil = -1f;

        private static bool EosSessionUp() => _sessionName != null && !string.IsNullOrEmpty(_sessionName.Invoke(null, null) as string);

        private static string Eos(string name)
        {
            if (_addAttribute == null || _toValue == null || GameRefs.EosGetModification == null || GameRefs.EosUpdateSession == null) return ": EOS name unchanged (members missing)";
            if (!EosSessionUp()) return ": EOS session not up yet";
            try
            {
                object mod = GameRefs.EosGetModification.Invoke(null, null);
                if (mod == null) return ": EOS: no session to change";
                _addAttribute.Invoke(null, new[] { mod, "SERVER_NAME", _toValue.Invoke(null, new object[] { name }) });
                GameRefs.EosUpdateSession.Invoke(null, new[] { mod });
                return ", EOS SERVER_NAME sent";
            }
            catch (Exception e) { return ": EOS failed: " + e.GetBaseException().Message; }
        }
    }
}
