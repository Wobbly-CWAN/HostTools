using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HawkNetworking;

namespace HostTools
{
    /// <summary>
    /// What both editions share when reaching game members: the missing-member log, and the EOS session manager (only the Crossplay
    /// exe and Game Pass have it) with the methods the lobby name uses. The members that differ between the editions are in
    /// <c>GameAccess</c> (Mono/ and Il2Cpp/). Each missing one is logged once with the feature it turns off. Patch targets are
    /// looked up in their own patch groups instead (<see cref="ModdingToolkit.ModPatches"/>).
    /// </summary>
    internal static class GameRefs
    {
        internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>EOSSessionManager: only on the Crossplay exe (Wobbly Life_EOS.exe). Null on the Steam exe.</summary>
        internal static Type EosSessionManager;
        internal static bool IsCrossplayExe => EosSessionManager != null;

        internal static MethodInfo EosGetModification;     // EOSSessionManager.GetSesssionModification() (sic)
        internal static MethodInfo EosUpdateSession;       // EOSSessionManager.UpdateSession(SessionModification)

        private static readonly HashSet<string> Logged = new HashSet<string>();

        internal static void Init()
        {
            EosSessionManager = AccessTools.TypeByName("EOSSessionManager");
            if (EosSessionManager != null)
            {
                const string eos = "changing the player cap of a running Crossplay session";
                EosGetModification = Need(AccessTools.Method(EosSessionManager, "GetSesssionModification"), "EOSSessionManager.GetSesssionModification", eos);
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
    }
}
