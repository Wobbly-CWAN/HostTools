using ModdingToolkit;

namespace HostTools
{
    /// <summary>Where a platform ID comes from. The same numbers as ModPlatform.</summary>
    internal enum Platform { Unknown = 0, Steam = 1, Epic = 2, DirectIp = 3 }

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
    /// Reads through toolkit 0.6.0 <c>Net.PlatformIdOf</c>; never the client-sent Platform string, which the EOS build fakes.
    /// </summary>
    internal static class PlatformIds
    {
        internal static PlatformId Of(object connection) => From(Net.PlatformIdOf(connection));

        internal static PlatformId OfPlayer(ModPlayer p) => p == null ? default : From(ModPlatformId.From(p.Platform, p.PlatformId));

        internal static PlatformId From(ModPlatformId m) =>
            m.Known ? new PlatformId { Platform = (Platform)(int)m.Platform, Id = m.Id } : default;

        internal static bool TryParse(string platform, string id, out PlatformId pid)
        {
            pid = default;
            if (!TryParsePlatform(platform, out var p) || p == Platform.Unknown) return false;
            var m = ModPlatformId.From((ModPlatform)(int)p, id);
            if (!m.Known) return false;
            pid = From(m);
            return true;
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
    }
}
