using BepInEx;
using BepInEx.Logging;
using HostTools.Scripting;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Host Tools: bigger online lobbies and host admin, with unmodded players joining freely. Host side only. Every rule and
    /// action applies only in a session started as a custom game (<see cref="CustomSession"/>); the game's own Host button stays
    /// vanilla (D86).
    /// </summary>
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency(ModdingToolkitPlugin.PluginGuid, MyPluginInfo.TOOLKIT_MIN)]
    // Soft: loaded first when it's there, for the script calls; Host Tools runs without it.
    [BepInDependency(ScriptLink.WobblyScriptGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [ModNetwork(NetworkSide.Host)]
    [TestedGameVersions("1.2.0.0")]
    public sealed class HostToolsPlugin : ToolkitMod
    {
        internal static HostToolsPlugin Instance { get; private set; }
        internal static ManualLogSource L { get; private set; }

        // Each feature patches in its own group, so a game update that renames one target turns off only that feature.
        protected override bool AutoPatch => false;

        private float _nextSlowTick;
        private int _localPlayers = -1;
        private bool _rosterWarm;

        private void Awake()
        {
            Instance = this;
            L = Logger;
            Settings.Bind(Config);
            GameRefs.Init();
            GameAccess.Init();
            AuditLog.Init();
            BanStore.Init();

            Cap.Init(this);
            Privacy.Init(this);
            GuestJoins.Init(this);
            LobbyName.Init(this);
            Bans.Init(this);
            GameCoreXuidGuard.Init(this);
            TravelRule.Init(this);
            PhoneBoxRule.Init(this);
            WorldLocks.Init(this);

            ServerMenu.Init(this);
            ServerWindow.Init(this);
            HostSetup.Init(this);
            Commands.Init(this);
            MoneyCommand.Init(this);
            Policy.Init(this);
            CommandAudit.Init();
            Moderation.Init();
            Session.Init();
            Session.Started += OnSessionStarted;
            Session.Ended += OnSessionEnded;
            L.LogInfo($"Host Tools {MyPluginInfo.PLUGIN_VERSION} ready. Rules apply in games started from Custom Game only"
                      + (Settings.TreatEveryHostAsCustom.Value ? " ([Dev] TreatEveryHostAsCustom is on: every online host counts as one)." : "."));
            ScriptLink.Init(this);
        }

        private void Update()
        {
            ModSafe.Run(this, "session watch", Session.Tick);
            if (Settings.WindowKey.Value.IsDown() && Net.InSession) ModSafe.Run(this, "Server window key", ServerWindow.Toggle);
            if (Time.unscaledTime < _nextSlowTick) return;
            _nextSlowTick = Time.unscaledTime + 0.5f;
            if (!CustomSession.Active) return;
            if (!_rosterWarm && Net.LocalPlayers.Count > 0) { _rosterWarm = true; ModSafe.Run(this, "roster warm-up", () => { Roster.Read(); }); }
            // Staff changes when a split-screen player joins or leaves the host's PC.
            int lp = Net.LocalPlayers.Count;
            if (lp != _localPlayers) { _localPlayers = lp; ModPermissions.Refresh(); }
            ModSafe.Run(this, "joins", Joins.Recompute);
            ModSafe.Run(this, "world locks", WorldLocks.Enforce);
            ModSafe.Run(this, "lobby name", LobbyName.Tick);
            ModSafe.Run(this, "announcements", Announcements.Tick);
        }

        private void OnSessionStarted()
        {
            ModPermissions.Refresh();
            CommandAudit.SessionStarted();
            if (!CustomSession.Active) return;
            L.LogInfo($"Custom session started: max players {Cap.CurrentCap()}.");
            AuditLog.Write("host", "session start", "", $"max players {Cap.CurrentCap()}");
            Announcements.Restart();
        }

        private void OnSessionEnded()
        {
            ModPermissions.Refresh();
            CommandAudit.SessionEnded();
            ModSafe.Run(this, "release joins", Joins.Release);
            ServerWindow.Close();
            LobbyName.Reset();
            ServerMenu.ForgetDrafts();
            Moderation.ForgetPending();
            GameCoreXuidGuard.Reset();
            PhoneBoxRule.Reset();
            TravelRule.Reset();
            GuestJoins.Reset();
            ScriptLink.SessionEnded();
            _rosterWarm = false;
        }
    }
}
