using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace HostTools.Scripting
{
    /// <summary>
    /// The way to the script calls. Host Tools loads and works without WobblyScript, so no type of WobblyScript may appear
    /// here or in anything else that loads then: they all live in <c>ScriptBridge</c>, reached through one method that isn't
    /// inlined.
    /// </summary>
    internal static class ScriptLink
    {
        internal const string WobblyScriptGuid = "cwan.wobblyscript";
        private static readonly Version Oldest = new Version(1, 2, 0);

        /// <summary>Why there are no script calls although WobblyScript is installed, or null.</summary>
        internal static string Problem { get; private set; }

        private const string NotAdded = "Script calls couldn't be added; the log says why.";

        /// <summary>The PCs' numbers in this session.</summary>
        internal static readonly PcNumbers Pcs = new PcNumbers();

        /// <summary>When each pack's last rate refusal went into the audit log.</summary>
        internal static readonly Dictionary<string, double> RateLogged = new Dictionary<string, double>();

        /// <summary>Each pack's kicks and bans in this session. Kept here because a pack starts anew in every world.</summary>
        internal static readonly Dictionary<string, ScriptRates> PackRates = new Dictionary<string, ScriptRates>();

        internal static void Init(HostToolsPlugin plugin)
        {
            try
            {
                // Loaded assemblies rather than a chainloader: the same on BepInEx 5 and 6.
                var ws = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "WobblyScript");
                if (ws == null)
                {
                    HostToolsPlugin.L.LogInfo("WobblyScript isn't installed: no script calls");
                    return;
                }
                Problem = ScriptRules.VersionProblem(ws.GetName().Version, Oldest);
                if (Problem != null) HostToolsPlugin.L.LogWarning(Problem);
                else if (!Register(plugin)) Problem = NotAdded;
            }
            catch (Exception e)
            {
                Problem = NotAdded;
                HostToolsPlugin.L.LogWarning($"WobblyScript is installed but Host Tools' script calls couldn't be added: {e.GetType().Name}: {e.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Register(HostToolsPlugin plugin) => ScriptBridge.Register(plugin);

        /// <summary>The number of that player's PC; take it before a disconnect.</summary>
        internal static int PcOf(PlayerEntry e) => PcOf(e, out _);

        internal static int PcOf(PlayerEntry e, out bool stable) =>
            Pcs.Of(e.Id.Known ? e.Id.Key : null, e.Player.ConnectionId, e.OnHostMachine, out stable);

        internal static void SessionEnded()
        {
            Emotes.Reset();
            Pcs.Clear();
            RateLogged.Clear();
            PackRates.Clear();
        }
    }
}
