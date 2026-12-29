using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostTools.Scripting
{
    /// <summary>
    /// The emote wheel as the host sees it: a guard on <c>PlayerCharacter.ServerEmote</c>, the RPC the wheel sends, so it
    /// sees players without mods. It never drops the game's call. Added only when the script calls are
    /// (<c>ScriptBridge</c>); no WobblyScript type here.
    /// </summary>
    internal static class Emotes
    {
        /// <summary>A player played an emote the game knows, in a custom game.</summary>
        internal static event Action<ModPlayer, string> Played;

        private static HashSet<string> _known;
        private static List<string> _keys;
        private static readonly Dictionary<uint, Rates> PerPlayer = new Dictionary<uint, Rates>();

        internal static void Init(HostToolsPlugin plugin)
        {
            bool on = false;
            try { on = Register(); }
            catch (Exception) { }
            if (!on) HostToolsPlugin.L.LogWarning("Script calls: emotes aren't watched on this game version.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Register() => ModRpc.Guard<PlayerCharacter>("ServerEmote", Seen);

        internal static void Reset()
        {
            PerPlayer.Clear();
            _known = null;
            _keys = null;
        }

        /// <summary>The game's emote keys, read once after a world has loaded; null while they're unknown.</summary>
        internal static List<string> Keys()
        {
            if (_keys != null) return _keys;
            try
            {
                var keys = GameAccess.EmoteKeys();
                if (keys == null) return null;
                _known = new HashSet<string>(keys, StringComparer.Ordinal);
                _keys = keys;
            }
            catch (Exception e) { HostToolsPlugin.L.LogOnce("emote keys", "Script calls: the game's emote keys can't be read: " + e.Message); }
            return _keys;
        }

        private static bool Seen(PlayerCharacter b, ModRpcCall call)
        {
            try
            {
                if (!CustomSession.Active || Played == null) return true;
                // The game's own test (PlayerCharacter.ServerEmote): the sender owns that character, or is the host.
                if (!call.FromHost && !GameAccess.Same(b.networkObject?.GetOwner(), ModInterop.As<HawkConnection>(call.GameSender))) return true;
                // Free text from a client: only a key the game knows goes on.
                string key = call.Payload.ReadString();
                if (Keys() != null ? key == null || !_known.Contains(key) : !ScriptRules.PlainKey(key)) return true;
                var pc = b.GetPlayerController();
                var player = pc != null ? Net.PlayerFor(pc) : null;
                if (player == null) return true;
                // The host's game may play an emote on anyone's character; that must not count as theirs.
                if (call.FromThisMachine && !player.IsLocal) return true;
                if (!PerPlayer.TryGetValue(player.NetworkId, out var rate)) PerPlayer[player.NetworkId] = rate = new Rates();
                double now = Time.realtimeSinceStartup;
                if (!rate.Free(now, 0, 4, 1.0)) return true;
                rate.Count(now);
                Played(player, key);
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "emote watch", e); }
            return true;
        }
    }
}
