namespace HostTools.Scripting
{
    /// <summary>One module's names: what <c>ScriptBridge</c> registers, and what docs/script-calls.md has to list.</summary>
    internal sealed class SurfaceModule
    {
        internal string Name;
        internal int Major, Minor;
        /// <summary>The permission a pack needs for any call of the module, or null.</summary>
        internal string Grant;
        internal string GrantLabel;
        internal string[] Functions = new string[0], Events = new string[0];
    }

    /// <summary>
    /// The names of the script calls, in one place. HostToolsRulesTest checks docs/script-calls.md against it, so only System
    /// types here.
    /// </summary>
    internal static class ScriptSurface
    {
        internal static readonly SurfaceModule Info = new SurfaceModule
        {
            Name = "hosttools.info", Major = 1, Minor = 0,
            Functions = new[]
            {
                "version", "active", "is_staff", "on_host_pc", "is_guest", "same_pc", "pc", "platform", "is_banned", "leaving",
                "max_players", "player_count", "cheats_allowed", "ban_count",
            },
            Events = new[] { "kicked", "banned" },
        };

        internal static readonly SurfaceModule Emotes = new SurfaceModule
        {
            Name = "hosttools.emotes", Major = 1, Minor = 0,
            Functions = new[] { "keys", "thumbs_up", "thumbs_down" },
            Events = new[] { "played" },
        };

        internal static readonly SurfaceModule Kick = new SurfaceModule
        {
            Name = "hosttools.kick", Major = 1, Minor = 0,
            Grant = "hosttools.kick", GrantLabel = "Kick joined players (they can come back)",
            Functions = new[] { "kick", "can" },
        };

        internal static readonly SurfaceModule Ban = new SurfaceModule
        {
            Name = "hosttools.ban", Major = 1, Minor = 0,
            Grant = "hosttools.ban", GrantLabel = "Ban joined players (until you unban them)",
            Functions = new[] { "ban", "can" },
        };

        internal static readonly SurfaceModule[] All = { Info, Emotes, Kick, Ban };
    }
}
