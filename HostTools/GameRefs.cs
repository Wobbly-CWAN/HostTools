using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HawkNetworking;

namespace HostTools
{
    /// <summary>
    /// Game members reached by reflection: private ones, and the Crossplay exe's EOS types that the Steam reference assemblies lack.
    /// Resolved once at load; each missing one is logged once with the feature it turns off. Patch targets are looked up in their
    /// own patch groups instead (<see cref="ModdingToolkit.ModPatches"/>).
    /// </summary>
    internal static class GameRefs
    {
        internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>EOSSessionManager: only on the Crossplay exe (Wobbly Life_EOS.exe). Null on the Steam exe.</summary>
        internal static Type EosSessionManager;
        internal static bool IsCrossplayExe => EosSessionManager != null;

        internal static FieldInfo PreviousFilter;          // WobblyNetworkManager.previousFilter (the filter of the game being hosted)
        internal static FieldInfo JoinableHandles;         // HawkNetworkManager.joinableLockHandles
        internal static FieldInfo JoinableFlag;            // HawkNetworkManager.bJoinable
        internal static MethodInfo SetJoinableForced;      // HawkNetworkManager.SetJoinableForced(bool)
        internal static FieldInfo PromptRpc;               // NotificationManager.RPC_CLIENT_RECIEVE_PROMPT
        internal static MethodInfo GuestDropout;           // LocalPlayerManager.ServerRequestLocalPlayerDropout(ArraySegment<byte>, HawkConnection)
        internal static Type LocalPlayerMessage;           // internal struct LocalPlayerMessage
        internal static FieldInfo MsgLocalId, MsgControllerId, MsgName;
        internal static MethodInfo EosGetModification;     // EOSSessionManager.GetSesssionModification() (sic)
        internal static MethodInfo EosUpdateSession;       // EOSSessionManager.UpdateSession(SessionModification)
        internal static Type EosMaxPlayersOptions;         // Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions

        private static readonly HashSet<string> Logged = new HashSet<string>();

        internal static void Init()
        {
            EosSessionManager = AccessTools.TypeByName("EOSSessionManager");
            PreviousFilter = Need(AccessTools.Field(typeof(WobblyNetworkManager), "previousFilter"), "WobblyNetworkManager.previousFilter",
                "telling the island's games from the arcade's (both count as custom)");
            JoinableHandles = Need(AccessTools.Field(typeof(HawkNetworkManager), "joinableLockHandles"), "HawkNetworkManager.joinableLockHandles",
                "releasing the close-joins hold after a session that ended offline");
            JoinableFlag = Need(AccessTools.Field(typeof(HawkNetworkManager), "bJoinable"), "HawkNetworkManager.bJoinable", "the joinable read-out");
            SetJoinableForced = Need(AccessTools.Method(typeof(HawkNetworkManager), "SetJoinableForced", new[] { typeof(bool) }),
                "HawkNetworkManager.SetJoinableForced", "releasing the close-joins hold after a session that ended offline");
            PromptRpc = Need(AccessTools.Field(typeof(NotificationManager), "RPC_CLIENT_RECIEVE_PROMPT"), "NotificationManager.RPC_CLIENT_RECIEVE_PROMPT",
                "banners for one machine (kick and ban messages, declined trips)");
            LocalPlayerMessage = Need(AccessTools.TypeByName("LocalPlayerMessage"), "LocalPlayerMessage", "dropping a remote split-screen guest");
            if (LocalPlayerMessage != null)
            {
                MsgLocalId = Need(AccessTools.Field(LocalPlayerMessage, "localPlayerid"), "LocalPlayerMessage.localPlayerid", "dropping a remote split-screen guest");
                MsgControllerId = Need(AccessTools.Field(LocalPlayerMessage, "playerControllerid"), "LocalPlayerMessage.playerControllerid", "dropping a remote split-screen guest");
                MsgName = Need(AccessTools.Field(LocalPlayerMessage, "displayName"), "LocalPlayerMessage.displayName", "dropping a remote split-screen guest");
            }
            GuestDropout = Need(AccessTools.Method(typeof(LocalPlayerManager), "ServerRequestLocalPlayerDropout", new[] { typeof(ArraySegment<byte>), typeof(HawkConnection) }),
                "LocalPlayerManager.ServerRequestLocalPlayerDropout(data, connection)", "dropping a remote split-screen guest");

            if (EosSessionManager != null)
            {
                const string eos = "changing the player cap of a running Crossplay session";
                EosGetModification = Need(AccessTools.Method(EosSessionManager, "GetSesssionModification"), "EOSSessionManager.GetSesssionModification", eos);
                EosMaxPlayersOptions = Need(AccessTools.TypeByName("Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions"),
                    "Epic.OnlineServices.Sessions.SessionModificationSetMaxPlayersOptions", eos);
                var modType = AccessTools.TypeByName("Epic.OnlineServices.Sessions.SessionModification");
                EosUpdateSession = modType == null ? null : AccessTools.Method(EosSessionManager, "UpdateSession", new[] { modType });
                Need(EosUpdateSession, "EOSSessionManager.UpdateSession(SessionModification)", eos);
            }
        }

        /// <summary>Returns <paramref name="member"/>; when it's null, logs once that <paramref name="feature"/> is off.</summary>
        internal static T Need<T>(T member, string what, string feature) where T : class
        {
            if (member == null) Missing(what, feature);
            return member;
        }

        internal static void Missing(string what, string feature)
        {
            lock (Logged)
                if (!Logged.Add(what + "|" + feature)) return;
            HostToolsPlugin.L?.LogWarning($"This game version has no {what}: {feature} is off.");
        }

        /// <summary>The field <paramref name="name"/> declared on <paramref name="t"/> or its nearest base.</summary>
        internal static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Every field named <paramref name="name"/> along the type chain (the Crossplay exe's manager shadows maxPlayers).</summary>
        internal static List<FieldInfo> AllFields(Type t, string name)
        {
            var list = new List<FieldInfo>();
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) list.Add(f);
            }
            return list;
        }

        /// <summary>The filter of the game this PC hosts (Game for the island, Arcade). Game when it can't be read.</summary>
        internal static WobblyNetworkFilter HostedFilter()
        {
            try
            {
                var wnm = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
                if (wnm != null && PreviousFilter?.GetValue(wnm) is WobblyNetworkFilter f) return f;
            }
            catch (Exception) { }
            return WobblyNetworkFilter.Game;
        }
    }
}
