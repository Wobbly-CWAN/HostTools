using System;
using System.Collections.Generic;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// Host Tools' services for other mods (CustomServers, D87). Main thread only; nothing here throws. Check
    /// <see cref="ApiVersion"/> before relying on a member added later. Kick, ban and drop work only on the host of a custom game;
    /// bans by ID, unbans, ban checks and the audit log work any time.
    /// <para>Platforms are "Steam" (the Steam exe's Steam ID), "Epic" (the Crossplay exe's EOS product user ID, for every joiner
    /// there) and "DirectIp" (the IP address).</para>
    /// </summary>
    public static class Api
    {
        /// <summary>1: Kick, Ban, Unban, IsBanned, Audit, ReadAudit, PlayerKicked, PlayerBanned.</summary>
        public const int ApiVersion = 1;

        /// <summary>What a call did. May gain values.</summary>
        public enum Result
        {
            Done = 0,
            /// <summary>This PC isn't hosting an online game.</summary>
            NotHost,
            /// <summary>The game wasn't started as a custom game; Host Tools leaves it vanilla.</summary>
            NotCustomSession,
            /// <summary>No such player, or they already left.</summary>
            NoPlayer,
            /// <summary>The player is on the host's own PC.</summary>
            OwnMachine,
            /// <summary>The transport gave no ID for that machine, or the platform name isn't known.</summary>
            NoPlatformId,
            AlreadyBanned,
            NotBanned,
            /// <summary>Only split-screen guests can be dropped one by one.</summary>
            NotAGuest,
            /// <summary>The game lacks what this needs on this version, or something failed (logged).</summary>
            Failed,
            /// <summary>This edition of the game can't do it yet (on Game Pass: kicking one split-screen guest; kick the whole PC).</summary>
            Unavailable,
        }

        /// <summary>Who leaves on a kick.</summary>
        public enum KickScope
        {
            /// <summary>Only that player, when they're a split-screen guest. A PC's first player can't leave alone: the whole PC goes.</summary>
            Player = 0,
            /// <summary>Everyone on that player's PC.</summary>
            Pc = 1,
        }

        /// <summary>One audit log line.</summary>
        public sealed class AuditEntry
        {
            public DateTime Time { get; }   // UTC
            public string Actor { get; }
            public string Action { get; }
            public string Target { get; }
            public string Reason { get; }

            internal AuditEntry(DateTime time, string actor, string action, string target, string reason)
            {
                Time = time; Actor = actor ?? ""; Action = action ?? ""; Target = target ?? ""; Reason = reason ?? "";
            }

            public override string ToString() => AuditLog.Format(this);
        }

        /// <summary>Who was kicked or banned, by whom and why.</summary>
        public sealed class PlayerActionArgs
        {
            /// <summary>The player, or null for a ban by ID of someone who isn't here.</summary>
            public ModPlayer Player { get; internal set; }
            public string Platform { get; internal set; }
            public string Id { get; internal set; }
            public string Name { get; internal set; }
            public string Reason { get; internal set; }
            public string By { get; internal set; }
            // For the script events: who left on a kick, and the PC's number in this session (null when it isn't here).
            internal KickScope? Scope { get; set; }
            internal int? Pc { get; set; }
        }

        /// <summary>
        /// After a kick: Host Tools' own, and one another mod makes through <c>ModPlayer.Disconnect</c> in a custom game.
        /// The kick that follows a ban raises only <see cref="PlayerBanned"/>.
        /// </summary>
        public static event Action<PlayerActionArgs> PlayerKicked;

        /// <summary>After a new ban, of a player here or of an ID.</summary>
        public static event Action<PlayerActionArgs> PlayerBanned;

        /// <summary>
        /// Kicks the machine <paramref name="player"/> is on (its split-screen guests too). <paramref name="message"/> shows on that
        /// machine only, and the kick follows 4 s later; null or empty kicks at once. <paramref name="reason"/> goes to the audit log.
        /// </summary>
        public static Result Kick(ModPlayer player, string reason, string message = null, string by = null) =>
            Guard(() => Moderation.Kick(Roster.Of(player), reason, message, Actor(by)));

        /// <summary>
        /// Kicks with an explicit scope. <see cref="KickScope.Player"/> on a split-screen guest takes only that guest (the message shows
        /// on their PC, the drop follows 4 s later, or at once without a message); on a PC's first player it kicks the whole PC.
        /// Added without a version bump: the API stays at 1.
        /// </summary>
        public static Result Kick(ModPlayer player, KickScope scope, string reason, string message = null, string by = null) =>
            Guard(() => Moderation.Kick(Roster.Of(player), scope, reason, message, Actor(by)));

        /// <summary>Bans the platform ID of the machine <paramref name="player"/> is on, then kicks it as <c>Kick</c> does.</summary>
        public static Result Ban(ModPlayer player, string reason, string message = null, string by = null) =>
            Guard(() => Moderation.Ban(Roster.Of(player), reason, message, Actor(by)));

        /// <summary>
        /// Bans an ID; a machine with that ID that's in the game now is kicked. <paramref name="id"/> must be a valid ID of that kind
        /// (a 17-digit Steam ID, a 32-hex Epic ID, a full IPv4 or IPv6 address); otherwise NoPlatformId.
        /// </summary>
        public static Result Ban(string platform, string id, string name, string reason, string by = null) =>
            Guard(() => ParseId(platform, id, out var pid) ? Moderation.BanId(pid, name, reason, Actor(by)) : Result.NoPlatformId);

        public static Result Unban(string platform, string id, string by = null) =>
            Guard(() => ParseId(platform, id, out var pid) ? Moderation.Unban(pid, Actor(by)) : Result.NoPlatformId);

        public static bool IsBanned(string platform, string id) =>
            ModSafe.Get(HostToolsPlugin.Instance, "Api.IsBanned", () => ParseId(platform, id, out var pid) && BanStore.IsBanned(pid));

        /// <summary>Whether the machine <paramref name="player"/> is on is banned (host only: other machines' IDs aren't known elsewhere).</summary>
        public static bool IsBanned(ModPlayer player) =>
            ModSafe.Get(HostToolsPlugin.Instance, "Api.IsBanned", () => { var e = Roster.Of(player); return e != null && BanStore.IsBanned(e.Id); });

        /// <summary>Adds a line to Host Tools' audit log.</summary>
        public static void Audit(string actor, string action, string target, string reason) =>
            ModSafe.Run(HostToolsPlugin.Instance, "Api.Audit", () => AuditLog.Write(actor, action, target, reason));

        /// <summary>The newest <paramref name="count"/> audit entries, newest first (at most the last 500).</summary>
        public static IReadOnlyList<AuditEntry> ReadAudit(int count) =>
            ModSafe.Get(HostToolsPlugin.Instance, "Api.ReadAudit", () => (IReadOnlyList<AuditEntry>)AuditLog.Newest(Math.Max(0, count)), new AuditEntry[0]);

        // ---- internal ----

        internal static void RaiseKicked(ModPlayer p, PlatformId id, string name, string reason, string by, KickScope scope, int pc) =>
            Raise(PlayerKicked, p, id, name, reason, by, scope, pc);
        internal static void RaiseBanned(ModPlayer p, PlatformId id, string name, string reason, string by, int? pc) =>
            Raise(PlayerBanned, p, id, name, reason, by, null, pc);

        private static void Raise(Action<PlayerActionArgs> e, ModPlayer p, PlatformId id, string name, string reason, string by, KickScope? scope, int? pc)
        {
            if (e == null) return;
            var args = new PlayerActionArgs
            {
                Player = p, Platform = id.Known ? id.Platform.ToString() : "", Id = id.Id ?? "", Name = name ?? "", Reason = reason ?? "", By = by ?? "",
                Scope = scope, Pc = pc,
            };
            foreach (Action<PlayerActionArgs> h in e.GetInvocationList())
                ModSafe.Run(HostToolsPlugin.Instance, "a Host Tools event handler", () => h(args));
        }

        private static bool ParseId(string platform, string id, out PlatformId pid) => PlatformIds.TryParse(platform, id, out pid);

        private static string Actor(string by) => string.IsNullOrWhiteSpace(by) ? "another mod" : by.Trim();

        private static Result Guard(Func<Result> f) => ModSafe.Get(HostToolsPlugin.Instance, "Host Tools API", f, Result.Failed);
    }
}
