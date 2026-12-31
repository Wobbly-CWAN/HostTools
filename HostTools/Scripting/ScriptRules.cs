using System;
using System.Collections.Generic;

namespace HostTools.Scripting
{
    /// <summary>Why a script call was refused.</summary>
    internal enum Why { Ok, NotHost, NotCustomGame, NoPlayer, Host, Staff, Leaving, NoPlatformId, AlreadyBanned, Unavailable, Rate, Failed }

    /// <summary>
    /// The decisions behind the script calls, free of the game, the toolkit and WobblyScript, so HostToolsRulesTest can run
    /// them offline. Only System types here.
    /// </summary>
    internal static class ScriptRules
    {
        /// <summary>The longest reason or message a script may pass.</summary>
        internal const int MaxText = 200;

        /// <summary>The longest emote key accepted while the game's own list of keys is unknown.</summary>
        internal const int MaxKey = 64;

        /// <summary>Why the installed WobblyScript can't take the script calls, or null when it can.</summary>
        internal static string VersionProblem(Version installed, Version oldest)
        {
            if (installed < oldest)
                return $"Script calls need WobblyScript {oldest.ToString(3)} or newer; {installed.ToString(3)} is installed. " +
                    "Everything else in Host Tools works.";
            if (installed.Major > oldest.Major)
                return $"Script calls were written for WobblyScript {oldest.Major}; {installed.ToString(3)} is installed. " +
                    "Look for a newer Host Tools.";
            return null;
        }

        /// <summary>The phrase a script gets after <c>false</c> or <c>nil</c>.</summary>
        internal static string Word(Why why)
        {
            switch (why)
            {
                case Why.NotHost: return "not the host";
                case Why.NotCustomGame: return "not a custom game";
                case Why.NoPlayer: return "player left";
                case Why.Host: return "the host";
                case Why.Staff: return "a staff member";
                case Why.Leaving: return "already leaving";
                case Why.NoPlatformId: return "no platform id";
                case Why.AlreadyBanned: return "already banned";
                case Why.Unavailable: return "not available right now";
                case Why.Rate: return "too soon";
                case Why.Failed: return "the game didn't do it";
                default: return "ok";
            }
        }

        /// <summary>Whether a script may act on a player at all. The earlier reason wins.</summary>
        internal static Why Check(bool onlineHost, bool custom, bool hasEntry, bool onHostPc, bool isStaff, bool leaving)
        {
            if (!onlineHost) return Why.NotHost;
            if (!custom) return Why.NotCustomGame;
            if (!hasEntry) return Why.NoPlayer;
            if (onHostPc) return Why.Host;
            if (isStaff) return Why.Staff;
            if (leaving) return Why.Leaving;
            return Why.Ok;
        }

        /// <summary>From the name of an <c>Api.Result</c>.</summary>
        internal static Why Of(string apiResult)
        {
            switch (apiResult)
            {
                case "Done": return Why.Ok;
                case "NotHost": return Why.NotHost;
                case "NotCustomSession": return Why.NotCustomGame;
                case "NoPlayer": return Why.NoPlayer;
                case "OwnMachine": return Why.Host;
                case "NoPlatformId": return Why.NoPlatformId;
                case "AlreadyBanned": return Why.AlreadyBanned;
                case "Unavailable": return Why.Unavailable;
                default: return Why.Failed;
            }
        }

        /// <summary>Tabs and line breaks become spaces. <paramref name="tooLong"/> when over <paramref name="max"/> characters.</summary>
        internal static string Clean(string s, int max, out bool tooLong)
        {
            tooLong = false;
            if (s == null) return "";
            tooLong = s.Length > max;
            return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        /// <summary>The audit log's actor for a pack, acting for <paramref name="forPlayer"/> or for itself (null).</summary>
        internal static string Actor(string packId, string forPlayer) =>
            forPlayer == null ? "script " + packId : "script " + packId + " for " + forPlayer;

        /// <summary>The banner that tells the host what a script just did, at most <see cref="MaxText"/> characters.</summary>
        internal static string Notice(string packName, bool ban, string playerName, string reason)
        {
            string s = packName + (ban ? " banned " : " kicked ") + playerName;
            if (!string.IsNullOrWhiteSpace(reason)) s += ": " + reason;
            if (s.Length <= MaxText) return s;
            int cut = char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText;   // never half a character
            return s.Substring(0, cut);
        }

        /// <summary>The wheel's two thumbs, as the game names them.</summary>
        internal const string ThumbsUp = "Thumbs Up", ThumbsDown = "Thumbs Down";

        /// <summary>The thumb's key when the game's list has it, else null (the list unread, or a game without that key).</summary>
        internal static string Thumb(ICollection<string> keys, string key) => keys != null && keys.Contains(key) ? key : null;

        /// <summary>
        /// Whether a text could be an emote key: what's let through while the game's own list is unknown. A client can send any
        /// text as its emote.
        /// </summary>
        internal static bool PlainKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxKey) return false;
            foreach (char c in key)
                if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-' || c == ' ')) return false;
            return true;
        }
    }

    /// <summary>
    /// How often something was allowed: at most one in <c>shortGap</c> seconds and <c>longMax</c> in <c>longWindow</c>
    /// seconds. <see cref="Free"/> only asks; <see cref="Count"/> records. Times are real seconds and never go back.
    /// </summary>
    internal sealed class Rates
    {
        private readonly List<double> _times = new List<double>();
        private double _keep;

        internal bool Free(double now, double shortGap, int longMax, double longWindow)
        {
            _keep = Math.Max(_keep, Math.Max(shortGap, longWindow));
            int recent = 0;
            foreach (double t in _times)
            {
                if (now - t < shortGap) return false;
                if (now - t < longWindow) recent++;
            }
            return recent < longMax;
        }

        internal void Count(double now)
        {
            if (_keep > 0) _times.RemoveAll(t => now - t >= _keep);
            _times.Add(now);
        }
    }

    /// <summary>A pack's kicks and bans, counted apart.</summary>
    internal sealed class ScriptRates
    {
        internal readonly Rates Kick = new Rates(), Ban = new Rates();
    }

    /// <summary>
    /// A small number for each PC, so a script can tell PCs apart without seeing an ID. With a platform ID the number comes
    /// from it and survives a rejoin (stable); without one it comes from the connection. The host's PC is 0.
    /// </summary>
    internal sealed class PcNumbers
    {
        private readonly Dictionary<string, int> _numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private int _last;

        internal int Of(string idKeyOrNull, uint connectionId, bool onHostPc, out bool stable)
        {
            if (onHostPc) { stable = true; return 0; }
            stable = !string.IsNullOrEmpty(idKeyOrNull);
            string key = stable ? "id " + idKeyOrNull : "connection " + connectionId;
            if (!_numbers.TryGetValue(key, out int n)) _numbers[key] = n = ++_last;
            return n;
        }

        internal void Clear()
        {
            _numbers.Clear();
            _last = 0;
        }
    }
}
