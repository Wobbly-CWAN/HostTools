// The Game Pass (IL2CPP) side of the calls whose shape differs between the editions. Mono/Edition.Mono.cs has the same names.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using HawkNetworking;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ModdingToolkit;
using UnityEngine;

namespace HostToolsNetTest
{
    internal static class Edition
    {
        internal static void SetActiveSlot(Action then, int slot) =>
            SaveGameManager.Instance.SetActiveSlot(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<SaveSlotInfoData>>(new Action<SaveSlotInfoData>(s => then())), slot);

        /// <summary>Hooks Unity's log (where the console's replies and the game's own lines go).</summary>
        internal static void HookUnityLog(Action<string, string, LogType> line) =>
            Application.add_logMessageReceived(DelegateSupport.ConvertDelegate<Application.LogCallback>(line));

        /// <summary>A game list as a sequence for LINQ (an Il2CppSystem list here, a plain List on Steam).</summary>
        internal static IEnumerable<T> Seq<T>(Il2CppSystem.Collections.Generic.List<T> l)
        {
            if (l == null) yield break;
            foreach (var x in l) yield return x;
        }

        /// <summary>Whether Host Tools' close-joins handle is in the game's joinable set.</summary>
        internal static bool HoldsJoinLock(HawkNetworkManager hn)
        {
            object handle = AccessTools.Field(AccessTools.TypeByName("HostTools.Joins"), "Handle").GetValue(null);
            return hn.joinableLockHandles.Contains((Il2CppSystem.Object)handle);
        }

        /// <summary>The index of the weather that's on now, or -1 (compared by pointer: each read makes a new wrapper).</summary>
        internal static int WeatherIndex(WeatherSystem w)
        {
            var all = w.GetAllWeatherData();
            var cur = w.GetCurrentWeatherData();
            if (all == null || cur == null) return -1;
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].Pointer == cur.Pointer) return i;
            return -1;
        }

        // Through reflection, as Host Tools' own call: the direct one goes through the Nullable<float> parameter.
        private static readonly System.Reflection.MethodInfo SetWeatherMethod = ModInterop.Method(typeof(WeatherSystem), "ServerSetWeatherByIndex", typeof(int), typeof(bool));

        internal static void SetWeather(WeatherSystem w, int index) => ModInterop.Call(SetWeatherMethod, w, index, true);

        /// <summary>The network manager's CrossplayEnabled; true when it can't be read.</summary>
        internal static bool Crossplay(HawkNetworkManager hn) => ModInterop.As<EOSNetworkManager>(hn)?.CrossplayEnabled ?? true;

        /// <summary>Looks the session up by invite code; <paramref name="done"/> gets its description and whether one was found.</summary>
        internal static void FindSession(string code, bool crossplay, Action<string, bool> done)
        {
            var found = new Action<Il2CppReferenceArray<EOSSessionManager.SessionInfo>, bool>((sessions, success) =>
            {
                bool any = sessions != null && sessions.Length > 0;
                string text = $"invite code '{code}': no session";
                if (any)
                {
                    var s = sessions[0];
                    text = $"MaxPlayers {s.MaxPlayers}, CurrentPlayers {s.CurrentPlayers}, IsJoinable {s.IsJoinable}, IsFriendsOnly {s.IsFriendsOnly}, LobbyName '{s.LobbyName}'";
                }
                done(text, success && any);
            });
            EOSSessionManager.FindSessionByInviteCode(code, crossplay,
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Il2CppReferenceArray<EOSSessionManager.SessionInfo>, bool>>(found));
        }

        /// <summary>Joins an EOS lobby by invite code, as the testing kit does.</summary>
        internal static void JoinByCode(string code) =>
            (ModInterop.As<EOSNetworkManager>(HawkNetworkManager.DefaultInstance) ?? throw new InvalidOperationException("the transport isn't an EOSNetworkManager"))
                .JoinLobbyByInviteCode(code);

        internal static PlayerController Pc(ModPlayer p) => ModInterop.As<PlayerController>(p?.GameController);

        internal static Transform VehicleSpawnTransform(TelephoneBox box) => box.vehicleSpawnTransform;

        internal static VehiclesScriptableObject AvailableVehicles(TelephoneBox box) => box.avaliableVehiclesData;

        internal static void SetPlayerSelect(int localId, int slot) => LocalPlayerManager.LocalPlayerPlayerSelect[localId] = slot;

        internal static JobDispensorBehaviour FirstDispenser(Type type) =>
            UnityEngine.Object.FindObjectsOfType(Il2CppType.From(type), true).FirstOrDefault()?.TryCast<JobDispensorBehaviour>();

        internal static void StartJob(JobDispensorBehaviour d, PlayerController pc, Action<JobMission> started) =>
            d.StartJob(pc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<JobMission>>(started));
    }
}
