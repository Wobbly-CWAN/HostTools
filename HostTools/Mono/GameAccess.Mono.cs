// Steam-only file: real private fields, read by reflection as in 0.1.0. Il2Cpp/GameAccess.Il2Cpp.cs has the same members for
// PC Game Pass.
#pragma warning disable CWAN005, CWAN006
global using GameSegment = System.ArraySegment<byte>;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.Localization;

namespace HostTools
{
    /// <summary>The handle HostTools holds in the game's joinable set. Its type name lets a test find it.</summary>
    internal sealed class JoinHandle
    {
        public override string ToString() => "Host Tools close-joins hold";
    }

    /// <summary>
    /// The game members that differ between the editions. Private ones are reached by reflection, resolved once in
    /// <see cref="Init"/> (after <see cref="GameRefs.Init"/>); each missing one is logged once with the feature it turns off.
    /// </summary>
    internal static class GameAccess
    {
        private static FieldInfo _previousFilter;          // WobblyNetworkManager.previousFilter (the filter of the game being hosted)
        private static FieldInfo _publicType;              // HawkNetworkManager.publicType
        private static FieldInfo _joinableHandles;         // HawkNetworkManager.joinableLockHandles
        private static FieldInfo _joinableFlag;            // HawkNetworkManager.bJoinable
        private static MethodInfo _setJoinableForced;      // HawkNetworkManager.SetJoinableForced(bool)
        private static FieldInfo _serverInformation;       // HawkNetworkManager.serverInformation
        private static FieldInfo _connections;             // HawkNetworkManager.connections
        private static Type _eosMaxPlayersOptions;         // Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions
        private static FieldInfo _startTime;               // DayNightCycle.startTimeOfDay (private)
        private static MethodInfo _nextDay;                // DayNightCycle.ServerTriggerNextDay() (private)

        internal static void Init()
        {
            _previousFilter = GameRefs.Need(AccessTools.Field(typeof(WobblyNetworkManager), "previousFilter"), "WobblyNetworkManager.previousFilter",
                "telling the island's games from the arcade's (both count as custom)");
            _publicType = GameRefs.Need(AccessTools.Field(typeof(HawkNetworkManager), "publicType"), "HawkNetworkManager.publicType", "starting custom games (who can join can't be checked)");
            _joinableHandles = GameRefs.Need(AccessTools.Field(typeof(HawkNetworkManager), "joinableLockHandles"), "HawkNetworkManager.joinableLockHandles",
                "releasing the close-joins hold after a session that ended offline");
            _joinableFlag = GameRefs.Need(AccessTools.Field(typeof(HawkNetworkManager), "bJoinable"), "HawkNetworkManager.bJoinable", "the joinable read-out");
            _setJoinableForced = GameRefs.Need(AccessTools.Method(typeof(HawkNetworkManager), "SetJoinableForced", new[] { typeof(bool) }),
                "HawkNetworkManager.SetJoinableForced", "releasing the close-joins hold after a session that ended offline");
            const string si = "the live cap and Close joins on split-screen join prompts";
            _serverInformation = GameRefs.Need(AccessTools.Field(typeof(HawkNetworkManager), "serverInformation"), "HawkNetworkManager.serverInformation", si);
            _connections = GameRefs.Need(AccessTools.Field(typeof(HawkNetworkManager), "connections"), "HawkNetworkManager.connections", si);
            if (GameRefs.EosSessionManager != null)
                _eosMaxPlayersOptions = GameRefs.Need(AccessTools.TypeByName("Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions"),
                    "Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions", "changing the player cap of a running Crossplay session");
            _startTime = AccessTools.Field(typeof(DayNightCycle), "startTimeOfDay");
            _nextDay = AccessTools.Method(typeof(DayNightCycle), "ServerTriggerNextDay");
        }

        /// <summary>The filter of the game this PC hosts (Game for the island, Arcade). Game when it can't be read.</summary>
        internal static WobblyNetworkFilter HostedFilter()
        {
            try
            {
                var wnm = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
                if (wnm != null && _previousFilter?.GetValue(wnm) is WobblyNetworkFilter f) return f;
            }
            catch (Exception) { }
            return WobblyNetworkFilter.Game;
        }

        /// <summary>The methods that take the cap when a game is hosted.</summary>
        internal static IEnumerable<MethodBase> HostServerTargets(PatchGroup g)
        {
            var list = new List<MethodBase> { g.Need(AccessTools.DeclaredMethod(typeof(WobblyNetworkManager), "HostServer"), "WobblyNetworkManager.HostServer") };
            // The Steam exe calls its own override, which doesn't call the base.
            var steam = AccessTools.TypeByName("WobblyNetworkManagerSteam");
            // The Crossplay exe has the type too, but without its own HostServer (the self-test's first run); only patch an override.
            var steamHost = steam != null ? AccessTools.DeclaredMethod(steam, "HostServer") : null;
            if (steamHost != null) list.Add(steamHost);
            return list;
        }

        /// <summary>Who can join, as the manager has it; null when it can't be read.</summary>
        internal static HawkPublicType? PublicTypeOf(HawkNetworkManager hn) => _publicType?.GetValue(hn) is HawkPublicType t ? t : (HawkPublicType?)null;

        /// <summary>The Crossplay exe also makes a Steam lobby when it joins a session without one, for that session's other Steam players.</summary>
        internal static bool JoiningLobby(HawkNetworkManager hn) => AccessTools.Field(hn.GetType(), "isJoiningLobby")?.GetValue(hn) is bool b && b;

        /// <summary>The Steam lobby's create callback (both exes; the Crossplay exe's lobby carries its Steam players).</summary>
        internal static MethodBase LobbyCreatedTarget(PatchGroup g) =>
            g.Need(AccessTools.DeclaredMethod(AccessTools.TypeByName("SteamP2PNetworkManager"), "OnLobbyCreated"), "SteamP2PNetworkManager.OnLobbyCreated");

        /// <summary>Every maxPlayers field of the manager (the Crossplay exe's has an int shadowing a uint). Returns the names set.</summary>
        internal static List<string> SetMaxPlayersFields(HawkNetworkManager hn, int cap)
        {
            var done = new List<string>();
            foreach (var f in AllFields(hn.GetType(), "maxPlayers"))
            {
                f.SetValue(hn, Convert.ChangeType(cap, f.FieldType));
                done.Add(f.DeclaringType?.Name + ".maxPlayers");
            }
            return done;
        }

        /// <summary>Every field named <paramref name="name"/> along the type chain.</summary>
        private static List<FieldInfo> AllFields(Type t, string name)
        {
            var list = new List<FieldInfo>();
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) list.Add(f);
            }
            return list;
        }

        internal static string SteamLobby(HawkNetworkManager hn, int cap, int players)
        {
            var field = GameRefs.FindField(hn.GetType(), "lobby");
            if (field == null) return "no Steam lobby";   // direct IP
            try
            {
                object lobby = field.GetValue(hn);
                var t = lobby.GetType();
                var idProp = t.GetProperty("Id")?.GetValue(lobby);
                if (idProp == null || !(idProp.GetType().GetProperty("IsValid")?.GetValue(idProp) is bool valid) || !valid) return "no Steam lobby yet";
                int max;
                if (GameRefs.IsCrossplayExe)
                {
                    // The carrier lobby there holds the Steam players plus the free places (SetSteamSessionMaxPlayers).
                    int members = t.GetProperty("MemberCount")?.GetValue(lobby) is int m ? m : 1;
                    max = Math.Max(1, members + cap - players);
                }
                else max = cap + 1;   // the Steam exe makes its lobby with cap + 1
                var prop = t.GetProperty("MaxMembers", BindingFlags.Instance | BindingFlags.Public);
                if (prop == null) { GameRefs.Missing("Steamworks Lobby.MaxMembers", "resizing the Steam lobby while hosting"); return "no MaxMembers"; }
                prop.SetValue(lobby, max);   // a Steam API call by lobby id, so setting it on the boxed copy is enough
                return "Steam lobby MaxMembers " + max;
            }
            catch (Exception e) { return "Steam lobby failed: " + e.GetBaseException().Message; }
        }

        internal static string EosSetMaxPlayers(int cap)
        {
            if (GameRefs.EosGetModification == null || GameRefs.EosUpdateSession == null || _eosMaxPlayersOptions == null)
                return "EOS session unchanged (members missing)";
            try
            {
                object mod = GameRefs.EosGetModification.Invoke(null, null);
                if (mod == null) return "EOS: no session to change";
                object options = Activator.CreateInstance(_eosMaxPlayersOptions);
                var p = _eosMaxPlayersOptions.GetProperty("MaxPlayers");
                if (p != null) p.SetValue(options, (uint)cap);
                else _eosMaxPlayersOptions.GetField("MaxPlayers")?.SetValue(options, (uint)cap);
                var setMax = mod.GetType().GetMethod("SetMaxPlayers");
                if (setMax == null) { GameRefs.Missing("SessionModification.SetMaxPlayers", "changing the cap of a running Crossplay session"); return "EOS: no SetMaxPlayers"; }
                object result = setMax.Invoke(mod, new[] { options });
                GameRefs.EosUpdateSession.Invoke(null, new[] { mod });
                return $"EOS SetMaxPlayers {result}, update sent";
            }
            catch (Exception e) { return "EOS failed: " + e.GetBaseException().Message; }
        }

        /// <summary>
        /// Writes the number into serverInformation and sends it again. False (and nothing done) when it's already there.
        /// </summary>
        internal static bool SetServerInfoMax(HawkNetworkManager hn, int e, out int old)
        {
            old = 0;
            if (_serverInformation == null) return false;
            var info = hn.GetServerInformation();
            old = info.maxPlayers;
            if (old == e) return false;
            info.maxPlayers = (byte)e;
            _serverInformation.SetValue(hn, info);
            // The game's own send at connect (HawkNetworkManager.cs:496); 16 = ServerInfo.
            if (_connections?.GetValue(hn) is List<HawkConnection> conns)
                hn.HawkSendMessage(HawkDeliveryMethod.Reliable, 16, info.SerializeNonAlloc(), conns);
            return true;
        }

        internal static object NewJoinHandle() => new JoinHandle();

        internal static void SetJoinable(HawkNetworkManager hn, object handle, bool open) => hn.SetJoinable(handle, open);

        /// <summary>Takes the handle out of the set of an offline manager, reopening it if it was the last one.</summary>
        internal static void RemoveJoinHandle(HawkNetworkManager hn, object handle)
        {
            if (_joinableHandles?.GetValue(hn) is HashSet<object> set && set.Remove(handle) && set.Count == 0)
                _setJoinableForced?.Invoke(hn, new object[] { true });
        }

        internal static bool CanSetStartTime => _startTime != null;
        internal static void SetStartTime(DayNightCycle d, float degrees) => _startTime.SetValue(d, degrees);

        internal static bool CanNextDay => _nextDay != null;
        internal static void NextDay(DayNightCycle d) => _nextDay.Invoke(d, null);

        internal static void SetWeather(WeatherSystem w, int index) => w.ServerSetWeatherByIndex(index, true);

        internal static bool CanPatchWeather => true;

        internal static int CurrentWeatherIndex(WeatherSystem w)
        {
            var all = w.GetAllWeatherData();
            var cur = w.GetCurrentWeatherData();
            return all == null || cur == null ? -1 : Array.IndexOf(all, cur);
        }

        /// <summary>Whether two references are the same game object.</summary>
        internal static bool Same(object a, object b) => ReferenceEquals(a, b);

        /// <summary>The game's Declined reply to a trip request, serialized.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object DeclinedPayload(LocalizedString text)
        {
            // A local made through Activator, never a field or a `new`: 0.9.6.5 has no such type, and this class must still load there.
            var declined = (WobblySceneTransitionReason)Activator.CreateInstance(typeof(WobblySceneTransitionReason));
            declined.reasonType = WobblySceneTransitionReasonType.Error;
            declined.result = WobblySceneTransitionResultType.Declined;
            var my = declined.reason_MyPrompt;
            my.localizedString = text;
            declined.reason_MyPrompt = my;
            var their = declined.reason_TheirPrompt;
            their.localizedString = text;
            declined.reason_TheirPrompt = their;
            return declined.SerializeNonAlloc();
        }

        /// <summary>The keys of the game's emotes, or null while the game has no emote data loaded.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<string> EmoteKeys()
        {
            var all = Resources.FindObjectsOfTypeAll<EmoteDataScriptableObject>();
            if (all.Length == 0) return null;
            if (!(AccessTools.Field(typeof(EmoteDataScriptableObject), "emoteDatas")?.GetValue(all[0]) is Array datas)) return null;
            var keys = new List<string>();
            foreach (EmoteData d in datas)
                if (d != null && !string.IsNullOrEmpty(d.key)) keys.Add(d.key);
            return keys.Count > 0 ? keys : null;
        }

        internal static byte[] CopyBytes(GameSegment data)
        {
            var bytes = new byte[data.Count];
            Buffer.BlockCopy(data.Array, data.Offset, bytes, 0, data.Count);
            return bytes;
        }

        internal static GameSegment ToSegment(byte[] bytes) => new ArraySegment<byte>(bytes);
    }
}
