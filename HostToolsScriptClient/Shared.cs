// What the two PCs of the two-PC script-call test agree on without talking: the other PC has no toolkit, so it only sees
// what a player sees. Compiled into HostToolsScriptClient and linked into HostToolsScriptTest.
namespace HostToolsScriptTwoPc
{
    internal static class Shared
    {
        /// <summary>The messages the script kicks show on the kicked PC. Without "kick" in them: the client finds the game's
        /// "kicked" screen by that word.</summary>
        internal const string GuestMessage = "HT test: your guest has to leave";
        internal const string PcMessage = "HT test: you have to leave";
        internal const string MessageStart = "HT test:";
    }
}
