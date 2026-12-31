namespace HostTools.Scripting
{
    /// <summary>One module's names: what <c>ScriptBridge</c> registers, and what docs/script-calls.md has to list.</summary>
    internal sealed class SurfaceModule
    {
        internal string Name;
        internal int Major, Minor;
        internal string[] Functions, Facts, Events;
        internal SurfacePermission[] Permissions;
    }

    /// <summary>A permission the host is asked about, and the functions that need it.</summary>
    internal sealed class SurfacePermission
    {
        internal string Name, Label;
        internal string[] Functions;
    }

    /// <summary>
    /// The names of the script calls, in one place. HostToolsRulesTest checks docs/script-calls.md against it, so only System
    /// types here.
    /// </summary>
    internal static class ScriptSurface
    {
        internal static readonly SurfaceModule Module = new SurfaceModule
        {
            Name = "hosttools", Major = 1, Minor = 0,
            Functions = new[] { "is_staff", "is_guest", "same_pc", "pc", "platform", "kick", "can_kick", "ban", "can_ban" },
            Facts = new[] { "is_active", "max_players", "thumbs_up", "thumbs_down" },
            Events = new[] { "emoted", "kicked", "banned" },
            Permissions = new[]
            {
                new SurfacePermission
                {
                    Name = "hosttools.kick", Label = "Kick joined players (they can come back)",
                    Functions = new[] { "kick", "can_kick" },
                },
                new SurfacePermission
                {
                    Name = "hosttools.ban", Label = "Ban joined players (until you unban them)",
                    Functions = new[] { "ban", "can_ban" },
                },
            },
        };
    }
}
