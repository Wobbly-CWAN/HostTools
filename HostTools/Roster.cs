using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>One player in the host's list. A split-screen guest shares its machine's connection and platform ID.</summary>
    internal sealed class PlayerEntry
    {
        internal ModPlayer Player;
        internal HawkConnection Connection;
        internal PlatformId Id;
        internal string Name;
        /// <summary>The game's local player id on that machine: 0 is the machine's first player, above 0 a split-screen guest.</summary>
        internal int LocalId;
        /// <summary>On the host's own machine (never kicked, banned or dropped by HostTools).</summary>
        internal bool OnHostMachine;
        internal bool IsGuest => LocalId > 0;

        internal string Describe() =>
            $"{Name}{(OnHostMachine ? " (host's PC)" : "")}{(IsGuest ? " (split-screen guest)" : "")}, {Id}";
    }

    /// <summary>The host's list of players, read from the toolkit's players and the game's connections.</summary>
    internal static class Roster
    {
        /// <summary>Everyone in the game, the host's own players first, then by machine and local id. Empty unless this PC is the online host.</summary>
        internal static List<PlayerEntry> Read()
        {
            var list = new List<PlayerEntry>();
            if (!Session.IsOnlineHost) return list;
            foreach (var p in Net.Players)
            {
                var pc = ModInterop.As<PlayerController>(p.GameController);
                if (pc == null) continue;
                var conn = pc.networkObject?.GetOwner();
                list.Add(new PlayerEntry
                {
                    Player = p,
                    Connection = conn,
                    Id = p.IsLocal ? PlatformIds.OfPlayer(p) : PlatformIds.Of(conn),
                    Name = string.IsNullOrEmpty(p.Name) ? "Player " + p.Id : p.Name,
                    LocalId = p.LocalPlayerId,
                    OnHostMachine = p.IsLocal || conn == null || conn.Me,
                });
            }
            return list.OrderBy(e => e.OnHostMachine ? 0 : 1).ThenBy(e => e.Connection?.Id ?? 0).ThenBy(e => e.LocalId).ToList();
        }

        /// <summary>The players grouped by PC, in list order: the host's PC first. Split-screen guests share their PC's connection.</summary>
        internal static List<List<PlayerEntry>> Groups(List<PlayerEntry> all)
        {
            var groups = new List<List<PlayerEntry>>();
            foreach (var e in all)
            {
                var g = groups.FirstOrDefault(x => x[0].OnHostMachine == e.OnHostMachine && (e.OnHostMachine || x[0].Connection == e.Connection));
                if (g == null) groups.Add(g = new List<PlayerEntry>());
                g.Add(e);
            }
            return groups;
        }

        /// <summary>"DirectIp:192.0.2.5 [host's PC], 4 players": the PC's platform and ID, whose it is, how many.</summary>
        internal static string Header(List<PlayerEntry> group) =>
            $"{(group[0].Id.Known ? group[0].Id.ToString() : "no platform ID")}{(group[0].OnHostMachine ? " [host's PC]" : "")}, {group.Count} player{(group.Count == 1 ? "" : "s")}";

        internal static PlayerEntry Of(ModPlayer p) => p == null ? null : Read().FirstOrDefault(e => e.Player.Equals(p));

        /// <summary>
        /// A player by the number <c>players</c> prints (1 = first), the network ID, the exact name, or a unique start of a name.
        /// Null and a reason when nothing or several match.
        /// </summary>
        internal static PlayerEntry Find(string query, out string why)
        {
            why = null;
            var all = Read();
            if (all.Count == 0) { why = "No players: this PC isn't hosting an online game."; return null; }
            if (string.IsNullOrWhiteSpace(query)) { why = "Name a player: the number from \"players\", or a name."; return null; }
            query = query.Trim();
            if (int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            {
                if (n >= 1 && n <= all.Count) return all[n - 1];
                var byId = all.FirstOrDefault(e => e.Player.Id == query);
                if (byId != null) return byId;
            }
            var exact = all.Where(e => string.Equals(e.Name, query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            var start = all.Where(e => e.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase)).ToList();
            if (start.Count == 1) return start[0];
            why = start.Count > 1 || exact.Count > 1
                ? $"'{query}' matches {Math.Max(start.Count, exact.Count)} players; use the number from \"players\"."
                : $"No player '{query}'. \"players\" lists them.";
            return null;
        }
    }
}
