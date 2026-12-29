// PC Game Pass twin of Mono/GameAccess.Mono.cs: the interop's members are public, so they're used typed.
global using GameSegment = Il2CppSystem.ArraySegment<byte>;

using System;
using System.Collections.Generic;
using System.Reflection;
using Epic.OnlineServices.Sessions;
using HawkNetworking;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.Localization;

namespace HostTools
{
    /// <summary>The game members that differ between the editions, on PC Game Pass.</summary>
    internal static class GameAccess
    {
        private static readonly MethodInfo SetWeatherMethod = ModInterop.Method(typeof(WeatherSystem), "ServerSetWeatherByIndex", typeof(int), typeof(bool));
        private static bool _sendFailureLogged;

        internal static void Init() { }

        /// <summary>The filter of the game this PC hosts (Game for the island, Arcade). Game when it can't be read.</summary>
        internal static WobblyNetworkFilter HostedFilter()
        {
            try
            {
                var wnm = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
                if (wnm != null) return wnm.previousFilter;
            }
            catch (Exception) { }
            return WobblyNetworkFilter.Game;
        }

        /// <summary>The methods that take the cap when a game is hosted.</summary>
        internal static IEnumerable<MethodBase> HostServerTargets(PatchGroup g) =>
            new MethodBase[] { g.Method(typeof(GameCoreNetworkManager), "HostServer", typeof(int)) };

        internal static HawkPublicType? PublicTypeOf(HawkNetworkManager hn) => hn.publicType;

        internal static bool JoiningLobby(HawkNetworkManager hn) => false;

        internal static MethodBase LobbyCreatedTarget(PatchGroup g) => null;   // no Steam lobby on Game Pass

        internal static List<string> SetMaxPlayersFields(HawkNetworkManager hn, int cap)
        {
            var done = new List<string>();
            var eos = ModInterop.As<EOSNetworkManager>(hn);
            if (eos != null)
            {
                eos.maxPlayers = (uint)cap;
                done.Add("EOSNetworkManager.maxPlayers");
            }
            return done;
        }

        internal static string SteamLobby(HawkNetworkManager hn, int cap, int players) => "no Steam lobby (Game Pass)";

        internal static string EosSetMaxPlayers(int cap)
        {
            try
            {
                var mod = EOSSessionManager.GetSesssionModification();
                if (mod == null) return "EOS: no session to change";
                var o = new SessionModificationSetMaxPlayersOptions { _MaxPlayers_k__BackingField = (uint)cap };
                var result = mod.SetMaxPlayers(ref o);
                EOSSessionManager.UpdateSession(mod);
                return $"EOS SetMaxPlayers {result}, update sent";
            }
            catch (Exception e) { return "EOS failed: " + e.GetBaseException().Message; }
        }

        /// <summary>
        /// Writes the number into serverInformation and sends it again. False (and nothing done) when it's already there.
        /// </summary>
        internal static bool SetServerInfoMax(HawkNetworkManager hn, int e, out int old)
        {
            var info = hn.GetServerInformation();
            old = info.maxPlayers;
            if (old == e) return false;
            info.maxPlayers = e;
            hn.serverInformation = info;
            try
            {
                var msg = ModInterop.As<IHawkMessage>(info.BoxIl2CppObject());
                // 16 = ServerInfo, the game's own send at connect.
                hn.HawkSendMessage(HawkDeliveryMethod.Reliable, 16, SerializerDeserializerExtensions.SerializeNonAlloc(msg), hn.connections);
            }
            catch (Exception x)
            {
                // The cap still holds; clients see the new number at their next join.
                if (!_sendFailureLogged)
                {
                    _sendFailureLogged = true;
                    HostToolsPlugin.L.LogWarning("Sending the new player number to the players failed: " + x.GetBaseException().Message);
                }
            }
            return true;
        }

        internal static object NewJoinHandle() => new Il2CppSystem.Object();

        internal static void SetJoinable(HawkNetworkManager hn, object handle, bool open) => hn.SetJoinable((Il2CppSystem.Object)handle, open);

        /// <summary>Takes the handle out of the set of an offline manager, reopening it if it was the last one.</summary>
        internal static void RemoveJoinHandle(HawkNetworkManager hn, object handle)
        {
            if (hn.joinableLockHandles.Remove((Il2CppSystem.Object)handle) && hn.joinableLockHandles.Count == 0) hn.SetJoinableForced(true);
        }

        internal static bool CanSetStartTime => true;
        internal static void SetStartTime(DayNightCycle d, float degrees) => d.startTimeOfDay = degrees;

        internal static bool CanNextDay => true;
        internal static void NextDay(DayNightCycle d) => d.ServerTriggerNextDay();

        // The trailing Nullable<float> takes its default.
        internal static void SetWeather(WeatherSystem w, int index) => ModInterop.Call(SetWeatherMethod, w, index, true);

        // ServerSetWeatherByIndex has a Nullable<float> parameter, which can't be patched on Game Pass.
        internal static bool CanPatchWeather => false;

        internal static int CurrentWeatherIndex(WeatherSystem w)
        {
            var all = w.GetAllWeatherData();
            var cur = w.GetCurrentWeatherData();
            if (all == null || cur == null) return -1;
            for (int i = 0; i < all.Length; i++)
                if (Same(all[i], cur)) return i;
            return -1;
        }

        /// <summary>Whether two references are the same game object.</summary>
        internal static bool Same(object a, object b) =>
            a is Il2CppObjectBase x && b is Il2CppObjectBase y ? x.Pointer == y.Pointer : a == null && b == null;

        /// <summary>The game's Declined reply to a trip request, serialized.</summary>
        internal static object DeclinedPayload(LocalizedString text)
        {
            var d = new WobblySceneTransitionReason();
            d.reasonType = WobblySceneTransitionReasonType.Error;
            d.result = WobblySceneTransitionResultType.Declined;
            var my = d.reason_MyPrompt;
            my.localizedString = text;
            d.reason_MyPrompt = my;
            var their = d.reason_TheirPrompt;
            their.localizedString = text;
            d.reason_TheirPrompt = their;
            return SerializerDeserializerExtensions.SerializeNonAlloc(ModInterop.As<IHawkMessage>(d));
        }

        /// <summary>The keys of the game's emotes, or null while the game has no emote data loaded.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static List<string> EmoteKeys()
        {
            var all = Resources.FindObjectsOfTypeAll<EmoteDataScriptableObject>();
            if (all.Length == 0) return null;
            var datas = all[0].emoteDatas;
            if (datas == null) return null;
            var keys = new List<string>();
            for (int i = 0; i < datas.Length; i++)
            {
                var d = datas[i];
                if (d != null && !string.IsNullOrEmpty(d.key)) keys.Add(d.key);
            }
            return keys.Count > 0 ? keys : null;
        }

        internal static byte[] CopyBytes(GameSegment data)
        {
            var src = data.Array;
            var bytes = new byte[data.Count];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = src[data.Offset + i];
            return bytes;
        }

        internal static GameSegment ToSegment(byte[] bytes) => new Il2CppSystem.ArraySegment<byte>((Il2CppStructArray<byte>)bytes);
    }
}
