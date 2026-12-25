// The Steam (Mono) side of the calls whose shape differs between the editions. Il2Cpp/Edition.Il2Cpp.cs has the same names.
#pragma warning disable CWAN005, CWAN006
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostToolsNetTest
{
    internal static class Edition
    {
        internal static void SetActiveSlot(Action then, int slot) => SaveGameManager.Instance.SetActiveSlot(s => then(), slot);

        /// <summary>Hooks Unity's log (where the console's replies and the game's own lines go).</summary>
        internal static void HookUnityLog(Action<string, string, LogType> line) => Application.logMessageReceived += (msg, trace, type) => line(msg, trace, type);

        /// <summary>A game list as a sequence for LINQ (a plain List here, an Il2CppSystem one on Game Pass).</summary>
        internal static IEnumerable<T> Seq<T>(List<T> l) => l ?? Enumerable.Empty<T>();

        /// <summary>Whether Host Tools' close-joins handle is in the game's joinable set (a private field).</summary>
        internal static bool HoldsJoinLock(HawkNetworkManager hn)
        {
            object handle = AccessTools.Field(AccessTools.TypeByName("HostTools.Joins"), "Handle").GetValue(null);
            var set = (HashSet<object>)AccessTools.Field(typeof(HawkNetworkManager), "joinableLockHandles").GetValue(hn);
            return set.Any(h => ReferenceEquals(h, handle));
        }

        /// <summary>The index of the weather that's on now, or -1.</summary>
        internal static int WeatherIndex(WeatherSystem w) => Array.IndexOf(w.GetAllWeatherData(), w.GetCurrentWeatherData());

        internal static void SetWeather(WeatherSystem w, int index) => w.ServerSetWeatherByIndex(index, true);

        /// <summary>The network manager's CrossplayEnabled; true when it can't be read.</summary>
        internal static bool Crossplay(HawkNetworkManager hn) => !(AccessTools.Field(hn.GetType(), "CrossplayEnabled")?.GetValue(hn) is bool b) || b;

        /// <summary>Looks the session up by invite code (Crossplay exe only); <paramref name="done"/> gets its description and whether one was found.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void FindSession(string code, bool crossplay, Action<string, bool> done)
        {
            EOSSessionManager.FindSessionByInviteCode(code, crossplay, (sessions, success) =>
            {
                var s = sessions != null && sessions.Length > 0 ? sessions[0] : default;
                string text = sessions == null || sessions.Length == 0 ? $"invite code '{code}': no session"
                    : $"MaxPlayers {s.MaxPlayers}, CurrentPlayers {s.CurrentPlayers}, IsJoinable {s.IsJoinable}, IsFriendsOnly {s.IsFriendsOnly}, LobbyName '{s.LobbyName}'";
                done(text, success && sessions != null && sessions.Length > 0);
            });
        }

        /// <summary>Joins an EOS lobby by invite code (the Crossplay exe's private call), as the testing kit does.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void JoinByCode(string code)
        {
            var t = typeof(HawkNetworkManager).Assembly.GetType("HawkNetworking.EOSNetworkManager");
            var m = HawkNetworkManager.DefaultInstance;
            if (t == null || m == null || !t.IsInstanceOfType(m)) throw new InvalidOperationException("the transport isn't an EOSNetworkManager");
            var join = t.GetMethod("JoinLobbyByInviteCode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string) }, null)
                ?? throw new MissingMethodException("EOSNetworkManager", "JoinLobbyByInviteCode");
            join.Invoke(m, new object[] { code });
        }

        internal static PlayerController Pc(ModPlayer p) => ModInterop.As<PlayerController>(p?.GameController);

        internal static Transform VehicleSpawnTransform(TelephoneBox box) =>
            AccessTools.Field(typeof(TelephoneBox), "vehicleSpawnTransform")?.GetValue(box) as Transform;

        internal static VehiclesScriptableObject AvailableVehicles(TelephoneBox box) =>
            AccessTools.Field(typeof(TelephoneBox), "avaliableVehiclesData")?.GetValue(box) as VehiclesScriptableObject;

        internal static void SetPlayerSelect(int localId, int slot) =>
            ((Dictionary<int, int>)AccessTools.Field(typeof(LocalPlayerManager), "LocalPlayerPlayerSelect").GetValue(null))[localId] = slot;

        internal static JobDispensorBehaviour FirstDispenser(Type type) =>
            UnityEngine.Object.FindObjectsOfType(type, true).FirstOrDefault() as JobDispensorBehaviour;

        internal static void StartJob(JobDispensorBehaviour d, PlayerController pc, Action<JobMission> started) => d.StartJob(pc, j => started(j));
    }
}
