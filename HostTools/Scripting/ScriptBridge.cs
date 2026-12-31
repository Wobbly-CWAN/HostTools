using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;
using WobblyScript;

namespace HostTools.Scripting
{
    /// <summary>
    /// The module Host Tools offers to script packs, and the only class that names WobblyScript's types (see
    /// <see cref="ScriptLink"/>). A script acts as staff that isn't the host, and only kicks or bans with the host's
    /// permission for its pack: never the host's PC or staff (D106), within a rate per pack, with an audit line each time.
    /// </summary>
    internal static class ScriptBridge
    {
        private const double KickGap = 10, KickWindow = 600, BanGap = 30, BanWindow = 600, RateLogEvery = 60;
        private const int KickMax = 6, BanMax = 3;

        /// <summary>False when WobblyScript refused the module; the log then says why.</summary>
        internal static bool Register(HostToolsPlugin plugin)
        {
            var surface = ScriptSurface.Module;
            var m = ScriptModules.Register(plugin, surface.Name, surface.Major, surface.Minor);
            if (!m.Registered)
            {
                HostToolsPlugin.L.LogWarning($"Script calls: {surface.Name} couldn't be added: {m.Problem}");
                return false;
            }

            foreach (var permission in surface.Permissions) m.Permission(permission.Name, permission.Label);
            Declare(surface.Functions, Functions(), (name, run) => m.Function(name, run));
            foreach (var permission in surface.Permissions)
                foreach (var name in permission.Functions) m.Function(name).Needs(permission.Name);
            Declare(surface.Facts, Facts(), (name, get) => m.Property(name, get));
            foreach (var name in surface.Events) m.Event(name);
            HostToolsPlugin.L.LogInfo($"Script calls: {surface.Name} {surface.Major}.{surface.Minor} added.");

            Api.PlayerKicked += a => m.Raise("kicked", ScriptValue.Of(Action(a)));
            Api.PlayerBanned += a => m.Raise("banned", ScriptValue.Of(Action(a)));
            Emotes.Init(plugin);
            Emotes.Played += (player, key) => m.Raise("emoted", ScriptValue.Of(player), ScriptValue.Of(key));
            return true;
        }

        // Registers by walking the names in ScriptSurface, so the code and docs/script-calls.md share one list.
        private static void Declare<T>(string[] names, Dictionary<string, T> handlers, Action<string, T> add)
        {
            foreach (var name in names)
                if (handlers.TryGetValue(name, out var handler)) add(name, handler);
                else HostToolsPlugin.L.LogError($"Script calls: {ScriptSurface.Module.Name}.{name} has no handler.");
            foreach (var name in handlers.Keys.Where(k => !names.Contains(k)))
                HostToolsPlugin.L.LogError($"Script calls: {ScriptSurface.Module.Name}.{name} isn't in ScriptSurface, so it isn't offered.");
        }

        private static Dictionary<string, Action<ScriptCall>> Functions() => new Dictionary<string, Action<ScriptCall>>
        {
            ["is_staff"] = c => About(c, e => c.Return(ScriptValue.Of(Staff.IsStaff(e.Player)))),
            ["is_guest"] = c => About(c, e => c.Return(ScriptValue.Of(e.IsGuest))),
            ["same_pc"] = c => About(c, e =>
            {
                var list = new ScriptTable();
                int i = 0;
                foreach (var other in Moderation.Leaving(e, Api.KickScope.Pc, out _)) list[++i] = ScriptValue.Of(other.Player);
                c.Return(ScriptValue.Of(list));
            }),
            ["pc"] = c => About(c, e =>
            {
                int n = ScriptLink.PcOf(e, out bool stable);
                c.Return(ScriptValue.Of((double)n), ScriptValue.Of(stable));
            }),
            ["platform"] = c => About(c, e => c.Return(ScriptValue.Of(e.Id.Known ? e.Id.Platform.ToString() : ""))),
            ["kick"] = Kick,
            ["can_kick"] = CanKick,
            ["ban"] = Ban,
            ["can_ban"] = CanBan,
        };

        private static Dictionary<string, Func<ScriptValue>> Facts() => new Dictionary<string, Func<ScriptValue>>
        {
            ["is_active"] = () => ScriptValue.Of(Active() == Why.Ok),
            ["max_players"] = () => Active() == Why.Ok ? ScriptValue.Of((double)Cap.CurrentCap()) : ScriptValue.Nil,
            ["thumbs_up"] = () => Thumb(ScriptRules.ThumbsUp),
            ["thumbs_down"] = () => Thumb(ScriptRules.ThumbsDown),
        };

        private static ScriptValue Thumb(string key)
        {
            var found = ScriptRules.Thumb(Emotes.Keys(), key);
            return found == null ? ScriptValue.Nil : ScriptValue.Of(found);
        }

        // No platform ID goes to a script; the name is text, since the player may be gone when the handler runs.
        private static ScriptTable Action(Api.PlayerActionArgs a)
        {
            var t = new ScriptTable();
            t["name"] = ScriptValue.Of(a.Name);
            t["by"] = ScriptValue.Of(a.By);
            t["reason"] = ScriptValue.Of(a.Reason);
            if (a.Scope.HasValue) t["scope"] = ScriptValue.Of(Word(a.Scope.Value));
            if (a.Pc.HasValue) t["pc"] = ScriptValue.Of((double)a.Pc.Value);
            return t;
        }

        // ---- kick ----

        private static void Kick(ScriptCall c)
        {
            var player = c.Args.Player(0);
            var opts = c.Args.OptTable(1, null);
            if (!TextOf(c, opts, "reason", out var reason) || !TextOf(c, opts, "message", out var message)) return;
            if (!ScopeOf(c, opts == null ? ScriptValue.Nil : opts["scope"], out var scope)) return;
            if (c.ForPlayer && !c.Require(Caps.Kick)) return;

            var e = Roster.Of(player);
            var why = Target(e, scope);
            if (why != Why.Ok) { Refuse(c, why); return; }
            double now = Time.realtimeSinceStartup;
            var rates = RatesOf(c).Kick;
            if (!rates.Free(now, KickGap, KickMax, KickWindow)) { RateRefused(c, "kick", e.Name, now); Refuse(c, Why.Rate); return; }

            var leaving = Moderation.Leaving(e, scope, out var applied);
            why = ScriptRules.Of(Moderation.Kick(e, scope, reason, message, Actor(c)).ToString());
            if (why != Why.Ok) { Refuse(c, why); return; }
            rates.Count(now);
            TellHost(c, false, applied == Api.KickScope.Pc ? Moderation.Names(leaving) : e.Name, reason);
            c.Return(ScriptValue.Of(true), ScriptValue.Of(Word(applied)));
        }

        // The same checks as a kick, nothing done or counted. No Require: a pack asks this from a player's command before a vote.
        private static void CanKick(ScriptCall c)
        {
            var player = c.Args.Player(0);
            var word = c.Args[1];
            if (!ScopeOf(c, word, out var scope)) return;
            var e = Roster.Of(player);
            var why = Target(e, scope);
            if (why == Why.Ok && !RatesOf(c).Kick.Free(Time.realtimeSinceStartup, KickGap, KickMax, KickWindow)) why = Why.Rate;
            if (why != Why.Ok) { Refuse(c, why); return; }
            Moderation.Leaving(e, scope, out var applied);
            c.Return(ScriptValue.Of(true), ScriptValue.Of(Word(applied)));
        }

        // ---- ban ----

        private static void CanBan(ScriptCall c)
        {
            var e = Roster.Of(c.Args.Player(0));
            var why = Bannable(e);
            if (why == Why.Ok && !RatesOf(c).Ban.Free(Time.realtimeSinceStartup, BanGap, BanMax, BanWindow)) why = Why.Rate;
            if (why != Why.Ok) Refuse(c, why);
            else c.Return(ScriptValue.Of(true));
        }

        private static void Ban(ScriptCall c)
        {
            var player = c.Args.Player(0);
            var opts = c.Args.OptTable(1, null);
            if (!TextOf(c, opts, "reason", out var reason) || !TextOf(c, opts, "message", out var message)) return;
            if (c.ForPlayer && !c.Require(Caps.Ban)) return;

            var e = Roster.Of(player);
            var why = Bannable(e);
            if (why != Why.Ok) { Refuse(c, why); return; }
            double now = Time.realtimeSinceStartup;
            var rates = RatesOf(c).Ban;
            if (!rates.Free(now, BanGap, BanMax, BanWindow)) { RateRefused(c, "ban", e.Name, now); Refuse(c, Why.Rate); return; }

            why = ScriptRules.Of(Moderation.Ban(e, reason, message, Actor(c)).ToString());
            if (why != Why.Ok) { Refuse(c, why); return; }
            rates.Count(now);
            TellHost(c, true, e.Name, reason);
            c.Return(ScriptValue.Of(true));
        }

        // Moderation.Ban still disconnects an ID that's banned already, without a line: a script never gets that far.
        private static Why Bannable(PlayerEntry e)
        {
            var why = Target(e, Api.KickScope.Pc);
            if (why != Why.Ok) return why;
            if (!e.Id.Known) return Why.NoPlatformId;
            return BanStore.IsBanned(e.Id) ? Why.AlreadyBanned : Why.Ok;
        }

        // ---- shared ----

        private static Why Active() => !Session.IsOnlineHost ? Why.NotHost : !CustomSession.Active ? Why.NotCustomGame : Why.Ok;

        // Staff counts for everyone who would leave, as in a person's kick.
        private static Why Target(PlayerEntry e, Api.KickScope scope) => ScriptRules.Check(Session.IsOnlineHost, CustomSession.Active,
            e != null && e.Connection != null, e != null && e.OnHostMachine,
            e != null && Moderation.Leaving(e, scope, out _).Any(x => Staff.IsStaff(x.Player)), Moderation.IsLeaving(e));

        // false, why: what an action answers.
        private static void Refuse(ScriptCall c, Why why) => c.Return(ScriptValue.Of(false), ScriptValue.Of(ScriptRules.Word(why)));

        // nil, why: what a read answers.
        private static void NoAnswer(ScriptCall c, Why why) => c.Return(ScriptValue.Nil, ScriptValue.Of(ScriptRules.Word(why)));

        // A read about the player in the first argument. The argument is checked first, in or out of a custom game.
        private static void About(ScriptCall c, Action<PlayerEntry> answer)
        {
            var player = c.Args.Player(0);
            var why = Active();
            if (why != Why.Ok) { NoAnswer(c, why); return; }
            var e = Roster.Of(player);
            if (e == null) NoAnswer(c, Why.NoPlayer);
            else answer(e);
        }

        private static bool TextOf(ScriptCall c, ScriptTable opts, string key, out string text)
        {
            text = "";
            var v = opts == null ? ScriptValue.Nil : opts[key];
            if (v.Type == ScriptValueType.Nil) return true;
            if (v.Type != ScriptValueType.Text) { c.Error(key + " must be a string"); return false; }
            text = ScriptRules.Clean(v.AsText, ScriptRules.MaxText, out bool tooLong);
            if (tooLong) c.Error($"{key} is too long (max {ScriptRules.MaxText})");
            return !tooLong;
        }

        private static bool ScopeOf(ScriptCall c, ScriptValue v, out Api.KickScope scope)
        {
            scope = Api.KickScope.Player;
            if (v.Type == ScriptValueType.Nil || v.AsText == "player") return true;
            if (v.AsText == "pc") { scope = Api.KickScope.Pc; return true; }
            c.Error("scope must be \"player\" or \"pc\"");
            return false;
        }

        private static string Word(Api.KickScope scope) => scope == Api.KickScope.Player ? "player" : "pc";

        private static string Actor(ScriptCall c) => ScriptRules.Actor(c.Script.PackId, c.ForPlayer ? c.Actor?.Name : null);

        private static ScriptRates RatesOf(ScriptCall c)
        {
            if (!ScriptLink.PackRates.TryGetValue(c.Script.PackId, out var rates)) ScriptLink.PackRates[c.Script.PackId] = rates = new ScriptRates();
            return rates;
        }

        // One line per pack a minute, so a pack that keeps trying doesn't fill the log.
        private static void RateRefused(ScriptCall c, string verb, string playerName, double now)
        {
            if (ScriptLink.RateLogged.TryGetValue(c.Script.PackId, out var last) && now - last < RateLogEvery) return;
            ScriptLink.RateLogged[c.Script.PackId] = now;
            AuditLog.Write(Actor(c), "refused", verb + " " + playerName, "rate limit");
        }

        // The audit line sits in a tab nobody has open: the host sees each script's kick or ban at once.
        private static void TellHost(ScriptCall c, bool ban, string playerName, string reason)
        {
            var host = Net.LocalPlayers.OrderBy(p => p.LocalPlayerId).FirstOrDefault();
            if (host != null) ModNotify.Banner(HostToolsPlugin.Instance, host, ScriptRules.Notice(c.Script.PackName, ban, playerName, reason));
        }
    }
}
