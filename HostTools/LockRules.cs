namespace HostTools
{
    /// <summary>The time and weather locks' decisions, without game types: HostToolsRulesTest compiles this file.</summary>
    internal static class LockRules
    {
        internal enum Clock { Leave, Hold, Release, Forget }
        internal enum Weather { Current, Stored, Match, NoChoice }

        /// <summary>Both locks hold on the island only: every other world has its own time and weather.</summary>
        internal static bool Holds(bool custom, bool on, bool island) => custom && on && island;

        /// <summary>
        /// What to do with the clock that's there now. heldId is the clock the lock stopped (0: none). Only that one is started
        /// again: the arcade's and the empty world's clocks stand still on purpose. Between two worlds nothing is touched.
        /// </summary>
        internal static Clock ForClock(bool locked, int heldId, int clockId, bool betweenWorlds)
        {
            if (locked) return Clock.Hold;
            if (heldId == 0 || betweenWorlds) return Clock.Leave;
            return heldId == clockId ? Clock.Release : Clock.Forget;
        }

        /// <summary>Where a weather lock that's being turned on gets its weather from.</summary>
        internal static Weather ForWeather(bool island, bool named, int listed)
        {
            if (named) return !island && listed < 2 ? Weather.NoChoice : Weather.Match;
            return island ? Weather.Current : Weather.Stored;
        }

        internal static string AwayTime(string time) => "Time lock on. It holds on the island, at " + time + ".";
        internal static string AwayWeather(string name) => string.IsNullOrEmpty(name)
            ? "Weather lock on. It holds on the island, with the weather there when you're back."
            : "Weather lock on. It holds on the island: " + name + ".";
        internal const string NoChoiceText = "There's no weather to choose here. Choose it on the island.";
    }
}
