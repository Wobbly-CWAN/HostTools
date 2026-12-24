using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace HostTools
{
    /// <summary>Who counts as staff. For now the host's own machine (its split-screen players included); the staff list is 1.1.</summary>
    internal static class Staff
    {
        internal static bool IsStaff(HawkConnection c) => c == null || c.Me || c.IsHost;

        /// <summary>For now the host's PC (its split-screen players included); the staff list is 1.1. Meaningful on the host only.</summary>
        internal static bool IsStaff(ModPlayer p) => p != null && p.IsLocal;
    }

    /// <summary>
    /// Refuses bans at authentication: a prefix on <c>ConnectAuthentication.ServerVerifyChallengeResponse</c> (both exes)
    /// disconnects a banned ID with reason 0 and skips <c>authUser</c>, so the game never accepts them and no character spawns.
    /// The client sees "kicked" (game run 2); a refused machine can't be told why, since it isn't in a world yet.
    /// </summary>
    internal static class Bans
    {
        internal static PatchGroup Patches;
        private static readonly Dictionary<string, float> LastRefusalLogged = new Dictionary<string, float>();

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Bans", g =>
                g.Harmony.Patch(g.Method("ConnectAuthentication", "ServerVerifyChallengeResponse"), prefix: new HarmonyMethod(typeof(Bans), nameof(AuthPrefix))));
            if (!Patches.Active) HostToolsPlugin.L.LogWarning("Bans aren't enforced on this game version: " + Patches.Error);
        }

        private static bool AuthPrefix(HawkNetworkManager networkManager, HawkConnection player)
        {
            try
            {
                if (!CustomSession.Active || player == null || player.Me) return true;
                var id = PlatformIds.Of(player);
                var ban = BanStore.Find(id);
                if (ban == null) return true;
                networkManager.DisconnectPlayer(player, 0);
                // One audit line per ID a minute, so a client retrying in a loop doesn't fill the log.
                if (!LastRefusalLogged.TryGetValue(id.Key, out var t) || Time.realtimeSinceStartup - t > 60f)
                {
                    LastRefusalLogged[id.Key] = Time.realtimeSinceStartup;
                    AuditLog.Write("host", "refused banned", $"{ban.name} {id}".Trim(), ban.reason);
                }
                return false;
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "ban check", e); return true; }
        }
    }

    /// <summary>
    /// The Game Pass client sends its Xbox XUID as soon as the P2P link is up, and the game writes it into the EOS session
    /// attribute <c>GAMECORE_XUID</c> without waiting for authentication. It clears it only when a player with a platform leaves,
    /// so a refused connection leaves its XUID there, and every later Game Pass join fails with ServerNoLongerAvailable.
    /// HostTools holds the message until the connection authenticates and drops it when the connection leaves first.
    /// Crossplay exe only: the Steam exe has no such attribute, so the group isn't made there.
    /// </summary>
    internal static class GameCoreXuidGuard
    {
        internal static PatchGroup Patches;
        private static readonly Dictionary<HawkConnection, byte[]> Held = new Dictionary<HawkConnection, byte[]>();

        internal static void Init(HostToolsPlugin plugin)
        {
            if (!GameRefs.IsCrossplayExe) return;
            Patches = ModPatches.Group(plugin, "GameCore XUID guard", g =>
            {
                var t = typeof(HawkNetworkManager);
                var receive = g.Method(t, "OnHandleMessage_SetGameCoreXUID");
                var authenticated = g.Method(t, "OnAuthenticationSucceeded");
                var left = g.Method(t, "OnPlayerDisconnected");
                g.Harmony.Patch(receive, prefix: new HarmonyMethod(typeof(GameCoreXuidGuard), nameof(ReceivePrefix)));
                g.Harmony.Patch(authenticated, postfix: new HarmonyMethod(typeof(GameCoreXuidGuard), nameof(AuthenticatedPostfix)));
                g.Harmony.Patch(left, postfix: new HarmonyMethod(typeof(GameCoreXuidGuard), nameof(DisconnectedPostfix)));
            });
            if (!Patches.Active) HostToolsPlugin.L.LogWarning("A refused Game Pass join can block later Game Pass joins on this game version: " + Patches.Error);
        }

        internal static void Reset() => Held.Clear();

        private static bool ReceivePrefix(HawkConnection sender, ArraySegment<byte> data)
        {
            try
            {
                if (!CustomSession.Active || sender == null || sender.Me || sender.Authenticated) return true;
                // A copy: the segment points into a receive buffer that's used again.
                var bytes = new byte[data.Count];
                Buffer.BlockCopy(data.Array, data.Offset, bytes, 0, data.Count);
                Held[sender] = bytes;
                HostToolsPlugin.L.LogInfo($"GameCore XUID guard: held a GameCore XUID until {sender.Id} authenticates");
                return false;
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "GameCore XUID guard", e); return true; }
        }

        private static void AuthenticatedPostfix(HawkNetworkManager __instance, HawkConnection connection)
        {
            try
            {
                if (connection == null || !Held.TryGetValue(connection, out var bytes)) return;
                Held.Remove(connection);
                __instance.SetGameCoreXUID(new ArraySegment<byte>(bytes));
                HostToolsPlugin.L.LogInfo($"GameCore XUID guard: applied the held GameCore XUID of {connection.Id}");
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "GameCore XUID guard", e); }
        }

        private static void DisconnectedPostfix(HawkConnection connection)
        {
            try
            {
                if (connection != null && Held.Remove(connection))
                    HostToolsPlugin.L.LogInfo("GameCore XUID guard: dropped the GameCore XUID of a connection that left before authenticating");
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "GameCore XUID guard", e); }
        }
    }

    /// <summary>
    /// Trips between worlds (Space, the Arcade, and back) for staff only, when <see cref="Settings.TravelStaffOnly"/> is on. Any
    /// player can ask, after the game's own Yes/No; the host's <c>WobblySceneTransition.ServerRequestTransition</c> then asks
    /// everyone. A refused request gets the same Declined reply as the game's busy branch (<c>WobblySceneTransition.cs:402-414</c>),
    /// which replaces the requester's waiting prompt (game run 2), plus a banner on their machine with
    /// <see cref="Settings.TravelRefusedText"/>. The reply carries the game's own "Only the server can access this" (Arcade table,
    /// <c>Arcade_ModMachine_NonServer_Interact</c>), since a vanilla client can only show game strings, and a game string can't carry
    /// the reason. The banner gives the reason.
    /// </summary>
    internal static class TravelRule
    {
        internal static PatchGroup Patches;
        private static System.Reflection.FieldInfo _replyRpc;
        private const string DeclineTable = "Arcade", DeclineKey = "Arcade_ModMachine_NonServer_Interact";
        private static LocalizedString _declineText;    // resolved once, on the first refusal
        private static bool _declineTried;
        private static readonly Dictionary<HawkConnection, float> LastBanner = new Dictionary<HawkConnection, float>();

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Travel rule", g =>
            {
                var t = typeof(WobblySceneTransition);
                _replyRpc = g.Field(t, "RPC_CLIENT_REQUEST_TRANSITION");
                g.Harmony.Patch(g.Method(t, "ServerRequestTransition"), prefix: new HarmonyMethod(typeof(TravelRule), nameof(Prefix)));
            });
            if (!Patches.Active) HostToolsPlugin.L.LogWarning("The travel rule is off on this game version: " + Patches.Error);
        }

        internal static void Reset() => LastBanner.Clear();

        /// <summary>The game's "Only the server can access this" (Arcade table), else its "An error occurred"; null if neither is there.</summary>
        internal static LocalizedString DeclineText()
        {
            if (_declineTried) return _declineText;
            string why = "not found";
            LocalizedString ls = null;
            try { ls = ResolveArcade(); }
            catch (Exception e) { why = e.GetType().Name + ": " + e.Message; }
            if (ls == null)
            {
                var pcm = UnitySingleton<PersistentContentManager>.Instance;   // Unity null check, not ?.
                var err = pcm ? pcm.GetErrorData() : null;
                if (err == null) return null;            // too early: try again on the next refusal, nothing cached, nothing logged
                ls = err.sceneRequirement_MyPrompt_Error;
                HostToolsPlugin.L.LogWarning("Travel rule: the game's 'Only the server can access this' isn't there (" + why + "); declined trips say 'An error occurred'");
            }
            _declineText = ls;
            _declineTried = true;
            return ls;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LocalizedString ResolveArcade()
        {
            var table = LocalizationSettings.StringDatabase.GetTable(DeclineTable);   // sync (WaitForCompletion), main thread
            var shared = table != null ? table.SharedData : null;
            var entry = shared != null ? shared.GetEntry(DeclineKey) : null;
            if (entry == null || shared.TableCollectionNameGuid == Guid.Empty) return null;
            var ls = new LocalizedString(shared.TableCollectionNameGuid, entry.Id);   // implicit Guid->TableReference, long->TableEntryReference
            string text = ls.GetLocalizedString();
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('{') >= 0) return null;
            return ls;
        }

        /// <summary>For the self-test: "arcade &lt;guid N&gt; &lt;key id&gt; &lt;text&gt;" or "fallback &lt;text&gt;" or "none".</summary>
        internal static string DescribeDeclineText()
        {
            var ls = DeclineText();
            return ls == null ? "none" : Describe(ls);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Describe(LocalizedString ls)
        {
            LocalizedString arcade = null;
            try { arcade = ResolveArcade(); }
            catch (Exception) { }
            var guid = ls.TableReference.TableCollectionNameGuid;
            long keyId = ls.TableEntryReference.KeyId;
            string text = ls.GetLocalizedString();
            if (arcade != null && guid == arcade.TableReference.TableCollectionNameGuid && keyId == arcade.TableEntryReference.KeyId)
                return "arcade " + guid.ToString("N") + " " + keyId + " " + text;
            return "fallback " + text;
        }

        private static bool Prefix(WobblySceneTransition __instance, HawkNetReader reader, HawkRPCInfo info)
        {
            bool refusing = false;
            try
            {
                if (!CustomSession.Active || !Settings.TravelStaffOnly.Value || Staff.IsStaff(info.sender)) return true;
                // Refused: from here the original never runs, so reading the request is ours.
                refusing = true;
                var pc = UnitySingleton<GameInstance>.Instance.GetPlayerControllerByNetworkID(reader.ReadUInt32());
                if (pc == null || pc.networkObject == null || pc.networkObject.GetOwner() != info.sender) return false;   // the game ignores these too
                // A local made through Activator, never a field or a `new`: 0.9.6.5 has no such type, and this class must still load there.
                var declined = (WobblySceneTransitionReason)Activator.CreateInstance(typeof(WobblySceneTransitionReason));
                declined.reasonType = WobblySceneTransitionReasonType.Error;
                declined.result = WobblySceneTransitionResultType.Declined;
                var text = DeclineText();
                declined.reason_MyPrompt.localizedString = text;
                declined.reason_TheirPrompt.localizedString = text;
                byte rpc = (byte)_replyRpc.GetValue(__instance);
                __instance.networkObject.SendRPC(rpc, info.sender, pc.networkObject.GetNetworkID(), declined.SerializeNonAlloc());
                if (!LastBanner.TryGetValue(info.sender, out var t) || Time.realtimeSinceStartup - t > 10f)
                {
                    LastBanner[info.sender] = Time.realtimeSinceStartup;
                    var who = Net.PlayerFor(pc);
                    if (who != null) ModNotify.Banner(HostToolsPlugin.Instance, who, Settings.TravelRefusedText.Value);
                    AuditLog.Write("host", "trip declined", $"{pc.GetPlayerName()} {PlatformIds.Of(info.sender)}", "travel is for staff");
                }
                return false;
            }
            catch (Exception e)
            {
                ModSafe.Report(HostToolsPlugin.Instance, "travel rule", e);
                return !refusing;   // a half-read request would be misread by the original
            }
        }
    }

    /// <summary>
    /// The phone box (<c>TelephoneBox.ServerSpawnVehicle</c>): the game checks the named player is the box's driver, but not that
    /// the sender owns that player, and it deletes vehicles within 5 m of the spawn point. HostTools adds the owner check (only a
    /// modded client could send someone else's player) and a per-player wait between vehicles, which is what stops vanilla spam.
    /// </summary>
    internal static class PhoneBoxRule
    {
        internal static PatchGroup Patches;
        private static System.Reflection.FieldInfo _readerBuffer;
        private static readonly Dictionary<uint, float> LastSpawn = new Dictionary<uint, float>();

        internal static void Init(HostToolsPlugin plugin)
        {
            Patches = ModPatches.Group(plugin, "Phone box rule", g =>
            {
                _readerBuffer = g.Field(typeof(HawkNetReader), "m_Buffer");
                _actionInteract = g.Field(typeof(TelephoneBox), "actionInteract");
                g.Need(AccessTools.Field(typeof(HawkNetBuffer), "bitPosition"), "HawkNetBuffer.bitPosition");
                g.Harmony.Patch(g.Method(typeof(TelephoneBox), "ServerSpawnVehicle"), prefix: new HarmonyMethod(typeof(PhoneBoxRule), nameof(Prefix)));
            });
            if (!Patches.Active) HostToolsPlugin.L.LogWarning("The phone box rule is off on this game version: " + Patches.Error);
        }

        internal static void Reset() => LastSpawn.Clear();

        private static System.Reflection.FieldInfo _actionInteract;   // TelephoneBox.actionInteract (protected)

        private static bool Prefix(TelephoneBox __instance, HawkNetReader reader, HawkRPCInfo info)
        {
            try
            {
                if (!CustomSession.Active) return true;
                // Peek at the player's network ID and put the read position back: the original reads the request itself.
                var buffer = (HawkNetBuffer)_readerBuffer.GetValue(reader);
                int pos = buffer.bitPosition;
                uint netId;
                try { netId = reader.ReadUInt32(); }
                finally { buffer.bitPosition = pos; }
                var pc = UnitySingleton<GameInstance>.Instance.GetPlayerControllerByNetworkID(netId);
                if (pc == null || pc.networkObject == null) return true;   // the original returns at once
                if (pc.networkObject.GetOwner() != info.sender)
                {
                    AuditLog.Write("host", "phone box refused", PlatformIds.Of(info.sender).ToString(), "asked for a vehicle for another machine's player " + pc.GetPlayerName());
                    return false;
                }
                int wait = Settings.PhoneBoxCooldown.Value;
                if (wait <= 0 || Staff.IsStaff(info.sender)) return true;
                // The game's own checks (TelephoneBox.cs:126-134): a request it would drop doesn't start the wait.
                var box = _actionInteract?.GetValue(__instance) as ActionEnterExitInteract;
                if (box == null || box.GetDriverController() != pc || !pc.GetPlayerControllerEmployment()) return true;
                float now = Time.realtimeSinceStartup;
                if (LastSpawn.TryGetValue(netId, out var last) && now - last < wait)
                {
                    var who = Net.PlayerFor(pc);
                    if (who != null) ModNotify.Banner(HostToolsPlugin.Instance, who, $"Phone box: wait {Mathf.CeilToInt(wait - (now - last))} s for the next vehicle.");
                    box.RequestExit(pc);   // as the game does before spawning, so the player isn't left sitting in the box
                    return false;
                }
                LastSpawn[netId] = now;
                return true;
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "phone box rule", e); return true; }
        }
    }
}
