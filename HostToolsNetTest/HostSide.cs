// Everything that touches Host Tools' own assembly, host only. The client runs without Host Tools, so these methods must
// never run (or be compiled by the JIT) there: each is its own non-inlined method and nothing outside this class names a
// Host Tools type.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;

namespace HostToolsNetTest
{
    /// <summary>One audit log entry, copied out of Host Tools' type.</summary>
    internal sealed class AuditLine
    {
        public DateTime Time;
        public string Actor, Action, Target, Reason;
        public override string ToString() => $"{Time:HH:mm:ss} {Actor}: {Action} [{Target}] ({Reason})";
    }

    internal static class HostSide
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ApiVersion() =>   // the loaded DLL's value, not the const compiled into this test
            Convert.ToInt32(typeof(HostTools.Api).GetField("ApiVersion", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() ?? -1);

        /// <summary>Audit entries written at or after <paramref name="mark"/> (UTC), newest first.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<AuditLine> AuditSince(DateTime mark) =>
            HostTools.Api.ReadAudit(100).Where(e => e.Time >= mark)
                .Select(e => new AuditLine { Time = e.Time, Actor = e.Actor, Action = e.Action, Target = e.Target, Reason = e.Reason }).ToList();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsBanned(string platform, string id) => HostTools.Api.IsBanned(platform, id);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Unban(string platform, string id) => HostTools.Api.Unban(platform, id, "nettest restore");

        /// <summary>Kicks only that split-screen guest through the public API; returns the result's name.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string KickGuest(ModdingToolkit.ModPlayer p, string reason) =>
            HostTools.Api.Kick(p, HostTools.Api.KickScope.Player, reason, by: "nettest").ToString();

        /// <summary>Logs PlayerKicked and PlayerBanned into <paramref name="log"/> ("kicked|platform:id|reason|by"); returns the unsubscribe.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Action WatchEvents(List<string> log)
        {
            Action<HostTools.Api.PlayerActionArgs> kicked = a => log.Add($"kicked|{a.Platform}:{a.Id}|{a.Reason}|{a.By}");
            Action<HostTools.Api.PlayerActionArgs> banned = a => log.Add($"banned|{a.Platform}:{a.Id}|{a.Reason}|{a.By}");
            HostTools.Api.PlayerKicked += kicked;
            HostTools.Api.PlayerBanned += banned;
            return () => { HostTools.Api.PlayerKicked -= kicked; HostTools.Api.PlayerBanned -= banned; };
        }

        /// <summary>Has Host Tools read bans.json again (its internal BanStore.Load), after the test put the file back.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReloadBans() =>
            typeof(HostTools.Api).Assembly.GetType("HostTools.BanStore")?.GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OpenJoins() =>   // the same reflection EosTest's SetJoinsClosed uses
            typeof(HostTools.Api).Assembly.GetType("HostTools.Joins")?.GetMethod("SetClosed", BindingFlags.NonPublic | BindingFlags.Static)
                ?.Invoke(null, new object[] { false, "nettest cleanup" });

        /// <summary>How often Host Tools' own catch block for <paramref name="what"/> has swallowed an exception.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int CaughtFailures(string what) =>
            ModdingToolkit.ModSafe.FailureCount((BaseUnityPlugin)NetTest.LoadedPlugin(NetTest.ModGuid), what);
    }
}
