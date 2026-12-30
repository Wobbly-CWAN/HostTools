// httest.report: how the test packs take their tasks and report back, without reading their log lines.
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BepInEx;
using WobblyScript;

namespace HostToolsScriptTest
{
    internal static class Report
    {
        private static readonly Dictionary<string, List<string>> Said = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, Queue<string>> Tasks = new Dictionary<string, Queue<string>>();

        /// <summary>Null when the module registered, else why not.</summary>
        internal static string Register(BaseUnityPlugin plugin, System.Action<string> log)
        {
            var m = ScriptModules.Register(plugin, "httest.report", 1);
            if (!m.Registered) return m.Problem;
            m.Function("say", c =>
            {
                var text = c.Args.Text(0);
                Lines(c.Script.PackId).Add(text);
                log("pack " + c.Script.PackId + " says " + text.Replace("\t", " | "));
            });
            m.Function("num", c => log("NUM " + c.Args.Text(0) + "=" + c.Args.Number(1).ToString(CultureInfo.InvariantCulture)));
            m.Function("ms", c => c.Return(ScriptValue.Of(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency)));
            m.Function("task", c =>
            {
                if (Tasks.TryGetValue(c.Script.PackId, out var q) && q.Count > 0) c.Return(ScriptValue.Of(q.Dequeue()));
            });
            return null;
        }

        internal static List<string> Lines(string pack)
        {
            if (!Said.TryGetValue(pack, out var list)) Said[pack] = list = new List<string>();
            return list;
        }

        internal static void Ask(string pack, string task)
        {
            if (!Tasks.TryGetValue(pack, out var q)) Tasks[pack] = q = new Queue<string>();
            q.Enqueue(task);
        }

        /// <summary>What follows "key=" in the pack's last such line, or null.</summary>
        internal static string Value(string pack, string key)
        {
            var list = Lines(pack);
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].StartsWith(key + "=", System.StringComparison.Ordinal)) return list[i].Substring(key.Length + 1);
            return null;
        }
    }
}
