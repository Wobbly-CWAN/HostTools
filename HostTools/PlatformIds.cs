using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using HawkNetworking;
using ModdingToolkit;

namespace HostTools
{
    /// <summary>Where a platform ID comes from. Names match toolkit 0.5.0's ModPlatform.</summary>
    internal enum Platform { Unknown = 0, Steam, Epic, DirectIp }

    /// <summary>A machine's identity as its transport carries it. Split-screen guests share their machine's.</summary>
    internal struct PlatformId
    {
        internal Platform Platform;
        internal string Id;
        internal bool Known => Platform != Platform.Unknown && !string.IsNullOrEmpty(Id);
        internal string Key => Platform + ":" + Id;
        public override string ToString() => Known ? Key : "unknown";
    }

    /// <summary>
    /// Reads the platform ID from a connection: the Steam exe's <c>SteamConnection.steamId</c>, the Crossplay exe's private
    /// <c>EOSConnection.remoteUserId</c> (a ProductUserId; every joiner there has one, Steam players included), and the IP address
    /// on direct IP (<c>LiteConnection.Peer.EndPoint</c>). Never the client-sent Platform string, which the EOS build fakes.
    /// TODO(ModdingToolkit 0.5.0): ModPlayer.PlatformId and ModPlayer.Platform replace this class.
    /// </summary>
    internal static class PlatformIds
    {
        private static readonly Dictionary<Type, Func<HawkConnection, PlatformId>> Readers = new Dictionary<Type, Func<HawkConnection, PlatformId>>();

        internal static PlatformId Of(HawkConnection c)
        {
            if (c == null) return default;
            Func<HawkConnection, PlatformId> read;
            lock (Readers)
                if (!Readers.TryGetValue(c.GetType(), out read)) Readers[c.GetType()] = read = ReaderFor(c.GetType());
            try { return read(c); }
            catch (Exception e)
            {
                HostToolsPlugin.L?.LogOnce("platform id " + c.GetType().Name, $"Reading the platform ID of a {c.GetType().Name} failed: {e.GetBaseException().Message}");
                return default;
            }
        }

        internal static string PlatformName(Platform p) => p.ToString();

        internal static bool TryParsePlatform(string s, out Platform p)
        {
            p = Platform.Unknown;
            if (string.IsNullOrEmpty(s)) return false;
            switch (s.Trim().ToLowerInvariant())
            {
                case "steam": p = Platform.Steam; return true;
                case "epic": case "eos": p = Platform.Epic; return true;
                case "directip": case "ip": p = Platform.DirectIp; return true;
                default: return false;
            }
        }

        private static Func<HawkConnection, PlatformId> ReaderFor(Type t)
        {
            var steam = GameRefs.FindField(t, "steamId");
            if (steam != null)
            {
                var value = steam.FieldType.GetField("Value", BindingFlags.Instance | BindingFlags.Public);
                return c =>
                {
                    object id = steam.GetValue(c);
                    string s = value != null ? Convert.ToString(value.GetValue(id), System.Globalization.CultureInfo.InvariantCulture) : id?.ToString();
                    return s == null || s == "0" ? default : new PlatformId { Platform = Platform.Steam, Id = s };
                };
            }
            var eos = GameRefs.FindField(t, "remoteUserId");
            if (eos != null)
                return c =>
                {
                    string s = eos.GetValue(c)?.ToString();   // ProductUserId.ToString() is the ID text
                    return string.IsNullOrEmpty(s) ? default : new PlatformId { Platform = Platform.Epic, Id = s };
                };
            var peer = GameRefs.FindField(t, "Peer");
            if (peer != null)
                return c =>
                {
                    object p = peer.GetValue(c);
                    var ep = p?.GetType().GetProperty("EndPoint", BindingFlags.Instance | BindingFlags.Public)?.GetValue(p) as IPEndPoint;
                    return ep == null ? default : new PlatformId { Platform = Platform.DirectIp, Id = ep.Address.ToString() };
                };
            if (t != typeof(HawkConnection))   // the host's own fake connection is a plain HawkConnection: nothing to read, expected
                GameRefs.Missing($"platform ID on {t.Name} (no steamId, remoteUserId or Peer field)", "kicks still work; bans of these players");
            return c => default;
        }
    }
}
