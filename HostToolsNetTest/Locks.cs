// Case 13.4: HostToolsSelfTest's time and weather lock checks, run on the network host.
using System;
using System.Collections;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace HostToolsNetTest
{
    public partial class NetTest
    {
        private const float LockPollBound = 0.75f;   // Plugin.Update's 0.5 s slow tick plus a few frames

        private IEnumerator LockChecks()
        {
            var d = DayNightCycle.Instance;
            var w = UnitySingleton<WeatherSystem>.Instance;
            if (!d || !w) { Check("the island has a clock and weather", false); yield break; }
            bool gamePass = GameInfo.Flavour == BuildFlavour.GamePass;
            var all = w.GetAllWeatherData();
            int start = Edition.WeatherIndex(w);
            int pick = all.Length > 1 ? (start + 1) % all.Length : 0;
            Info($"weather {start} -> lock {pick} of {all.Length}; time {d.GetTimeOfDay():F1}");

            Remember("World", "LockTime");
            Remember("World", "LockedHour");
            Remember("World", "LockWeather");
            Remember("World", "LockedWeather");
            var mark = DateTime.UtcNow.AddSeconds(-1);
            int dayBefore = d.GetDayNum();
            Cmd("lock time 12");
            Cmd("lock weather " + pick);
            yield return Wait(2f);
            Check("locking the clock doesn't start a new day", d.GetDayNum() == dayBefore, $"day {dayBefore} -> {d.GetDayNum()}");
            Check("lock time 12 holds noon (90 degrees) and stops the clock", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f && d.GetSpeed() == 0f,
                $"time {d.GetTimeOfDay():F1}, speed {d.GetSpeed()}");
            Check($"lock weather {pick} sets it", Edition.WeatherIndex(w) == pick, $"{Edition.WeatherIndex(w)}");

            // What sleeping does (WorldManagerSleep): SetMorning, then a weather roll. Also the automatic change.
            int dayAtNoon = d.GetDayNum();
            d.SetMorning();
            for (int i = 0; i < 5; i++) w.NextRndWeatherType();
            Edition.SetWeather(w, start == pick ? (pick + 1) % all.Length : start);
            // Read in the same frame: the twice-a-second enforcer can't have run, so only the patches can explain a pass.
            float timeNow = d.GetTimeOfDay();
            Check("the time stays locked through SetMorning (same frame)", Mathf.Abs(Mathf.DeltaAngle(timeNow, 90f)) < 1f, $"time {timeNow:F1}");
            if (gamePass)
            {
                // The weather call can't be patched there: the enforcer puts it back.
                var back = new Outcome();
                int weatherNow = Edition.WeatherIndex(w);
                yield return Until(() => Edition.WeatherIndex(w) == pick, LockPollBound, back);
                Check($"the weather is back to the locked one within {LockPollBound} s of the rolls (Game Pass: the game's weather call can't be patched, the twice-a-second enforce puts it back)",
                    back.Ok, $"{Edition.WeatherIndex(w)} after {back.Seconds:F2} s; right after the rolls {weatherNow}");
            }
            else Check("the weather stays locked through the rolls (same frame)", Edition.WeatherIndex(w) == pick, $"{Edition.WeatherIndex(w)}");
            Check("sleeping still starts a new day while the clock is locked", d.GetDayNum() == dayAtNoon + 1, $"day {dayAtNoon} -> {d.GetDayNum()}");
            yield return Frames(2);
            yield return Wait(3f);
            Check("and still after 3 s", Mathf.Abs(Mathf.DeltaAngle(d.GetTimeOfDay(), 90f)) < 1f && Edition.WeatherIndex(w) == pick,
                $"time {d.GetTimeOfDay():F1}, weather {Edition.WeatherIndex(w)}");

            Cmd("unlock time");
            yield return Frames(3);
            Check("unlock isn't Host Tools' command any more; lock time off is", Setting<bool>("World", "LockTime"));
            Cmd("lock time off");
            Cmd("lock weather off");
            yield return Wait(1.5f);
            Check("unlocking lets the clock run again", d.GetSpeed() > 0f, $"speed {d.GetSpeed()}");
            int before = Edition.WeatherIndex(w);
            Edition.SetWeather(w, start);
            Check("and the weather change again", Edition.WeatherIndex(w) == start, $"{before} -> {Edition.WeatherIndex(w)}");
            Check("lock and unlock are audited", HostSide.AuditSince(mark).Count(x => x.Action.StartsWith("lock ") || x.Action.StartsWith("unlock ")) >= 4);
        }
    }
}
