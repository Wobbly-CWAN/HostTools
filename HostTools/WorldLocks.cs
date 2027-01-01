using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace HostTools
{
    /// <summary>
    /// Time and weather locks (host only in the game: <c>DayNightCycle.cs:343-351</c>, <c>WeatherSystem.cs:443-446</c>; clients
    /// follow the host's clock and weather). The time lock stops the host's clock (speed 0) at the chosen hour and skips every other
    /// <c>SetTimeOfDay</c>, including sleeping's <c>SetMorning</c>, whose <c>ApplyStartTimeOfDay</c> then re-applies the locked
    /// hour. The weather lock turns every <c>ServerSetWeatherByIndex</c> into the locked weather, so the automatic change, the
    /// sleep's <c>NextRndWeatherType</c> and the weather machine all keep it. Both are also checked twice a second, which covers a
    /// newly loaded world and a game version where a patch didn't go in. Both locks hold on the island only: every other world has
    /// its own time and weather.
    /// </summary>
    internal static class WorldLocks
    {
        internal static PatchGroup TimePatches, WeatherPatches;
        private static bool _bypass;
        private static int _heldClock;   // the clock the time lock stopped; 0: none

        internal static void Init(HostToolsPlugin plugin)
        {
            if (!GameAccess.CanSetStartTime || !GameAccess.CanNextDay)
                HostToolsPlugin.L.LogWarning("The time lock can't keep days moving or move the clock quietly on this game version (DayNightCycle changed).");
            TimePatches = ModPatches.Group(plugin, "Time lock", g =>
                g.Patch(g.Method(typeof(DayNightCycle), "SetTimeOfDay", typeof(float)), prefix: new HarmonyMethod(typeof(WorldLocks), nameof(TimePrefix))));
            if (!TimePatches.Active) HostToolsPlugin.L.LogWarning("The time lock can't stop sleeping from moving the clock: " + TimePatches.Error);
            if (!GameAccess.CanPatchWeather)
            {
                HostToolsPlugin.L.LogInfo("Weather lock: enforced twice a second on this edition (the game's weather call can't be patched here).");
                return;
            }
            WeatherPatches = ModPatches.Group(plugin, "Weather lock", g =>
                g.Patch(g.Method(typeof(WeatherSystem), "ServerSetWeatherByIndex"), prefix: new HarmonyMethod(typeof(WorldLocks), nameof(WeatherPrefix))));
            if (!WeatherPatches.Active) HostToolsPlugin.L.LogWarning("The weather lock can't stop sleeping from changing the weather: " + WeatherPatches.Error);
        }

        // Every other world has its own time and weather (the arcade's are settings of its games).
        private static bool OnIsland => ModWorld.Kind == WorldKind.Island;
        internal static bool TimeLocked => LockRules.Holds(CustomSession.Active, Settings.LockTime.Value, OnIsland);

        private static int _badWeatherIndex = -1;
        internal static bool WeatherLocked => LockRules.Holds(CustomSession.Active, Settings.LockWeather.Value, OnIsland);

        // 0 degrees = 6 am, 90 = noon, 180 = 6 pm, 270 = midnight (the game's DayNightCycle).
        internal static float HourToDegrees(float hour) => ((hour - 6f) % 24f + 24f) % 24f * 15f;
        internal static float DegreesToHour(float deg) => ((deg / 15f + 6f) % 24f + 24f) % 24f;

        // While locked the clock doesn't move, but a new day still starts when the game would start one (sleeping calls
        // SetMorning), so daily missions and the other next-day handlers keep running (review finding 7).
        private static bool TimePrefix(DayNightCycle __instance, float newTime)
        {
            if (_bypass || !TimeLocked) return true;
            try
            {
                float now = __instance.GetTimeOfDay();
                if (GameAccess.CanNextDay && now < 270f && (newTime >= 270f || newTime < now)) GameAccess.NextDay(__instance);
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "time lock next day", e); }
            return false;
        }

        // Moves the clock without the game's next-day check, which would fire when locking to an earlier hour.
        private static void SetClock(DayNightCycle d, float degrees)
        {
            if (!GameAccess.CanSetStartTime) { _bypass = true; try { d.SetTimeOfDay(degrees); } finally { _bypass = false; } return; }
            GameAccess.SetStartTime(d, degrees);
            d.ApplyStartTimeOfDay();
        }

        private static void WeatherPrefix(ref int weatherIndex)
        {
            try
            {
                if (_bypass || !WeatherLocked) return;
                int locked = LockedWeatherIndex();
                if (locked >= 0) weatherIndex = locked;
            }
            catch (Exception e) { ModSafe.Report(HostToolsPlugin.Instance, "weather lock", e); }
        }

        /// <summary>Holds both locks; puts the clock's speed back when the time lock goes off. Twice a second, custom games only.</summary>
        internal static void Enforce()
        {
            var d = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            if (d != null && d.networkObject != null && d.networkObject.IsServer())
            {
                int id = d.GetInstanceID();
                switch (LockRules.ForClock(TimeLocked, _heldClock, id, ModWorld.Kind == WorldKind.None))
                {
                    case LockRules.Clock.Hold:
                        float want = HourToDegrees(Settings.LockedHour.Value);
                        if (d.GetSpeed() != 0f || Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), want)) > 0.5f)
                        {
                            d.SetSpeed(0f);
                            SetClock(d, want);
                        }
                        _heldClock = id;
                        break;
                    case LockRules.Clock.Release:
                        _heldClock = 0;
                        if (d.GetSpeed() == 0f) d.SetSpeed(1f);
                        break;
                    case LockRules.Clock.Forget:
                        _heldClock = 0;
                        break;
                }
            }

            if (WeatherLocked)
            {
                var w = UnitySingleton<WeatherSystem>.InstanceExists ? UnitySingleton<WeatherSystem>.Instance : null;
                if (w != null && string.IsNullOrEmpty(Settings.LockedWeather.Value))
                {
                    // Turned on through the config with no weather named: hold the current one.
                    int cur = CurrentWeatherIndex();
                    var names = WeatherNames();
                    if (cur >= 0 && cur < names.Count) Settings.LockedWeather.Value = names[cur];
                }
                int locked = LockedWeatherIndex();
                if (w != null && locked >= 0 && locked != _badWeatherIndex && !GameAccess.Same(w.GetCurrentWeatherData(), w.GetWeatherDataByIndex(locked)))
                {
                    if (w.GetWeatherDataByIndex(locked) == null)
                    {
                        // The game would log an error and refuse it, twice a second (review finding 9).
                        _badWeatherIndex = locked;
                        HostToolsPlugin.L.LogWarning($"The weather lock's weather (index {locked}) has no data on this island; not enforcing it.");
                    }
                    else GameAccess.SetWeather(w, locked);
                }
            }
        }

        /// <summary>Locks the time at <paramref name="hour"/>, or at the current hour when null.</summary>
        internal static string LockTimeAt(float? hour, string actor)
        {
            float h = hour ?? (OnIsland ? CurrentHour() : null) ?? Settings.LockedHour.Value;
            h = Mathf.Clamp(h, 0f, 24f) % 24f;
            Settings.LockedHour.Value = h;
            Settings.LockTime.Value = true;
            string text = DayNightCycle.CalculateTimeString(HourToDegrees(h));
            AuditLog.Write(actor, "lock time", text, "");
            Enforce();
            return OnIsland ? "Time locked at " + text + "." : LockRules.AwayTime(text);
        }

        internal static string UnlockTime(string actor)
        {
            if (!Settings.LockTime.Value) return "The time isn't locked.";
            Settings.LockTime.Value = false;
            AuditLog.Write(actor, "unlock time", "", "");
            if (CustomSession.Active) Enforce();
            return "Time unlocked.";
        }

        /// <summary>Locks the weather at a name or number from <see cref="WeatherNames"/>, or the current weather when null.</summary>
        internal static string LockWeatherAt(string which, string actor, out bool ok)
        {
            ok = false;
            var names = WeatherNames();
            var from = LockRules.ForWeather(OnIsland, !string.IsNullOrWhiteSpace(which), names.Count);
            if (from == LockRules.Weather.NoChoice) return LockRules.NoChoiceText;
            if (from == LockRules.Weather.Stored)
            {
                Settings.LockWeather.Value = true;
                string stored = Settings.LockedWeather.Value;
                AuditLog.Write(actor, "lock weather", string.IsNullOrEmpty(stored) ? "(the island's)" : stored, "");
                ok = true;
                return LockRules.AwayWeather(stored);
            }
            if (names.Count == 0) return "No weather here.";
            int index = -1;
            if (from == LockRules.Weather.Current) index = CurrentWeatherIndex();
            else if (int.TryParse(which, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < names.Count) index = n;
            else
            {
                int exact = names.FindIndex(x => x.Equals(which.Trim(), StringComparison.OrdinalIgnoreCase));
                var part = names.FindAll(x => x.IndexOf(which.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
                index = exact >= 0 ? exact : part.Count == 1 ? names.IndexOf(part[0]) : -1;
            }
            if (index < 0) return $"No single weather matches '{which}'. Choose from: {List(names)}";
            Settings.LockedWeather.Value = names[index];
            Settings.LockWeather.Value = true;
            AuditLog.Write(actor, "lock weather", names[index], "");
            Enforce();
            ok = true;
            return OnIsland ? "Weather locked: " + names[index] + "." : LockRules.AwayWeather(names[index]);
        }

        internal static string UnlockWeather(string actor)
        {
            if (!Settings.LockWeather.Value) return "The weather isn't locked.";
            Settings.LockWeather.Value = false;
            AuditLog.Write(actor, "unlock weather", "", "");
            return "Weather unlocked.";
        }

        internal static float? CurrentHour()
        {
            var d = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            return d != null ? DegreesToHour(d.GetTimeOfDay()) : (float?)null;
        }

        /// <summary>This world's weather names, by index (the game's titles, else the asset names).</summary>
        internal static List<string> WeatherNames()
        {
            var list = new List<string>();
            if (!UnitySingleton<WeatherSystem>.InstanceExists) return list;
            var all = UnitySingleton<WeatherSystem>.Instance.GetAllWeatherData();
            if (all == null) return list;
            for (int i = 0; i < all.Length; i++)
            {
                var so = all[i]?.data;
                string n = so == null ? null : !string.IsNullOrEmpty(so.title) && so.title != "Unknown" ? so.title : so.name;
                list.Add(string.IsNullOrEmpty(n) ? "Weather " + i : n);
            }
            return list;
        }

        internal static string List(List<string> names)
        {
            var parts = new List<string>();
            for (int i = 0; i < names.Count; i++) parts.Add(i + " " + names[i]);
            return string.Join(", ", parts);
        }

        internal static int CurrentWeatherIndex() =>
            UnitySingleton<WeatherSystem>.InstanceExists ? GameAccess.CurrentWeatherIndex(UnitySingleton<WeatherSystem>.Instance) : -1;

        /// <summary>The locked weather's index in this world's list, or -1 when the island has no such weather.</summary>
        internal static int LockedWeatherIndex()
        {
            string name = Settings.LockedWeather.Value;
            if (string.IsNullOrEmpty(name)) return -1;
            int i = WeatherNames().FindIndex(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) HostToolsPlugin.L.LogOnce("weather not here " + name, $"The weather lock holds '{name}', which the island doesn't have, so nothing is held. Choose another one on the Server window's World page.");
            return i;
        }

        internal static string TimeText() => DayNightCycle.CalculateTimeString(HourToDegrees(Settings.LockedHour.Value));
    }
}
