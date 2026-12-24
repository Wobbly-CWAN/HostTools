using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// Host Tools' answers to the toolkit's permission questions, in custom games only (D86): its own commands are for staff,
    /// staff can't aim at the host's players or at other staff, and the host can switch cheats off for everyone else (D106).
    /// </summary>
    internal static class Policy
    {
        internal const string NotStaff = "Only staff can do that on this server.";
        internal const string CheatsOff = "Cheats aren't allowed on this server.";
        internal const string AimHost = "Staff can't aim at the host's players.";
        internal const string AimStaff = "Staff can't aim at other staff.";
        private const string CheatsCap = "moddingtoolkit.cheats";

        internal static void Init(HostToolsPlugin plugin)
        {
            ModPermissions.AddPolicy(plugin, Ask);
            Settings.CheatsAllowed.SettingChanged += (_, __) => ModPermissions.Refresh();
        }

        // Runs for every player and capability every 2 s, so it stays cheap: no Roster.Read.
        private static ModVerdict Ask(ModPermissionAsk a)
        {
            try
            {
                if (a == null || a.Player == null) return ModVerdict.Abstain;
                // A target that is the asker is left out: their own things.
                var targets = (a.Targets ?? Enumerable.Empty<ModPlayer>()).Where(t => !Equals(t, a.Player)).ToList();
                var onHostPc = new bool[targets.Count];
                var staff = new bool[targets.Count];
                for (int i = 0; i < targets.Count; i++)
                {
                    onHostPc[i] = targets[i].IsLocal;
                    staff[i] = Staff.IsStaff(targets[i]);
                }
                int kind = Decide(CustomSession.Active, a.Player.CanChangeHostRules, Staff.IsStaff(a.Player), a.NeedsCheats,
                    a.Capability ?? "", Settings.CheatsAllowed.Value, onHostPc, staff, out var reason);
                return kind == 1 ? ModVerdict.Allow : kind == 2 ? ModVerdict.Deny(reason) : ModVerdict.Abstain;
            }
            catch (Exception e)
            {
                HostToolsPlugin.L.LogOnce("policy", "Host Tools' policy failed: " + e.Message);
                return ModVerdict.Abstain;
            }
        }

        /// <summary>The rules alone: 0 no opinion, 1 allow, 2 deny with <paramref name="reason"/>. The self-test calls it.</summary>
        internal static int Decide(bool custom, bool askerIsHost, bool askerIsStaff, bool needsCheats, string capability,
            bool cheatsAllowed, bool[] targetOnHostPc, bool[] targetIsStaff, out string reason)
        {
            reason = null;
            if (!custom) return 0;   // the plain Host button stays vanilla (D86)
            bool own = capability.StartsWith("hosttools.", StringComparison.Ordinal);
            if (own && !askerIsStaff) { reason = NotStaff; return 2; }
            if (!cheatsAllowed && !askerIsHost && (needsCheats || capability == CheatsCap)) { reason = CheatsOff; return 2; }
            if (!askerIsHost)
            {
                if (targetOnHostPc.Any(x => x)) { reason = AimHost; return 2; }
                if (targetIsStaff.Any(x => x)) { reason = AimStaff; return 2; }
            }
            return askerIsStaff && (own || capability == CheatsCap) ? 1 : 0;
        }
    }
}
