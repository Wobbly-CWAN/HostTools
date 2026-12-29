namespace HostToolsRulesTest
{
    /// <summary>
    /// The names of <c>HostTools.Api.Result</c>, typed out. HostToolsScriptTest links this file and checks in the game that
    /// the enum has no other, so a new value can't slip past <c>ScriptRules.Of</c>.
    /// </summary>
    internal static class ApiResults
    {
        internal static readonly string[] Names =
        {
            "Done", "NotHost", "NotCustomSession", "NoPlayer", "OwnMachine", "NoPlatformId", "AlreadyBanned", "NotBanned",
            "NotAGuest", "Failed", "Unavailable",
        };
    }
}
