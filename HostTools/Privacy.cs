using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>
    /// Friends only from the first moment. The game keeps the choice twice: its option (<c>bOnlyFriends</c>) and the manager's
    /// publicType. The Crossplay session is created from the manager's value and the option is applied only afterwards, so the
    /// manager has to have it before hosting. The Steam lobby is made public first whatever either says
    /// (<c>SteamP2PNetworkManager.OnLobbyCreated</c>), so that call is replaced when the manager isn't public.
    /// </summary>
    internal static class Privacy
    {
        internal static PatchGroup HostPatches, LobbyPatches;

        internal static void Init(HostToolsPlugin plugin)
        {
            HostPatches = ModPatches.Group(plugin, "Friends only from the start", g =>
            {
                var pre = new HarmonyMethod(typeof(Privacy), nameof(HostServerPrefix));
                foreach (var target in GameAccess.HostServerTargets(g)) g.Patch(target, prefix: pre);
            });
            LobbyPatches = ModPatches.Group(plugin, "Steam lobby not public first", g =>
            {
                var target = GameAccess.LobbyCreatedTarget(g);   // null on Game Pass: no Steam lobby there
#pragma warning disable CWAN002   // Steam (Mono) only
                if (target != null) g.Harmony.Patch(target, transpiler: new HarmonyMethod(typeof(Privacy), nameof(LobbyCreatedTranspiler)));
#pragma warning restore CWAN002
            });
        }

        /// <summary>Gives the manager the option's value. Null when they agree afterwards, else why not.</summary>
        internal static string Sync()
        {
            try
            {
                var opts = SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetOptionsData() : null;
                if (opts == null) return "the game's options can't be read";
                var hn = HawkNetworkManager.DefaultInstance;   // as the game's own checkbox on this menu; makes it if it isn't there yet
                if (hn == null) return "the game's network manager isn't there";
                var want = opts.bOnlyFriends ? HawkPublicType.FriendsOnly : HawkPublicType.Public;
                if (GameAccess.PublicTypeOf(hn) != want) hn.SetPublicType(want);
                var now = GameAccess.PublicTypeOf(hn);
                return now == want ? null : $"the game's network manager says {(now.HasValue ? now.ToString() : "nothing readable")}";
            }
            catch (Exception e) { return e.GetBaseException().Message; }
        }

        /// <summary>Why a friends-only game can't be promised, or null. Asked before a custom game starts.</summary>
        internal static string Problem()
        {
            string sync = Sync();
            if (sync != null) return sync;
            if (!ServerMenu.FriendsOnly()) return null;
            return LobbyPatches.Active ? null : "the lobby would be public for a moment (" + LobbyPatches.Error + ")";
        }

        // Again right before the lobby or session is made: the slot picker ran since BeforeHost. Also for [Dev] TreatEveryHostAsCustom.
        private static void HostServerPrefix()
        {
            ModSafe.Run(HostToolsPlugin.Instance, "ending the last session", Session.EndStale);   // any host, the game's own button too
            if (!CustomSession.HostingAsCustom) return;
            string problem = Sync();
            if (problem != null) HostToolsPlugin.L.LogError("Friends only isn't set before hosting: " + problem);
        }

        /// <summary>The manager's own value, so it follows the game's setting in every hosted game. A lobby made while joining stays the game's.</summary>
        internal static bool StartsClosed(HawkNetworkManager hn)
        {
            try { return !GameAccess.JoiningLobby(hn) && GameAccess.PublicTypeOf(hn) is HawkPublicType t && t != HawkPublicType.Public; }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "lobby type", e); return true; }   // the game applies the option right after
        }

        // lobby.SetPublic() -> StartsClosed(this) ? lobby.SetFriendsOnly() : lobby.SetPublic()
        private static IEnumerable<CodeInstruction> LobbyCreatedTranspiler(IEnumerable<CodeInstruction> code, ILGenerator il)
        {
            var list = new List<CodeInstruction>();
            int found = 0;
            foreach (var c in code)
            {
                if (!(c.operand is MethodInfo m) || m.Name != "SetPublic" || m.DeclaringType?.Name != "Lobby") { list.Add(c); continue; }
                found++;
                var closed = AccessTools.Method(m.DeclaringType, "SetFriendsOnly") ?? throw new MissingMethodException("Lobby.SetFriendsOnly");
                Label friends = il.DefineLabel(), end = il.DefineLabel();
                var first = new CodeInstruction(OpCodes.Ldarg_0);
                first.labels.AddRange(c.labels);
                c.labels.Clear();
                list.Add(first);
                list.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Privacy), nameof(StartsClosed))));
                list.Add(new CodeInstruction(OpCodes.Brtrue, friends));
                list.Add(c);
                list.Add(new CodeInstruction(OpCodes.Br, end));
                var call = new CodeInstruction(OpCodes.Call, closed);
                call.labels.Add(friends);
                list.Add(call);
                var nop = new CodeInstruction(OpCodes.Nop);
                nop.labels.Add(end);
                list.Add(nop);
            }
            if (found != 1) throw new InvalidOperationException($"OnLobbyCreated has {found} SetPublic calls, expected 1");
            return list;
        }
    }
}
