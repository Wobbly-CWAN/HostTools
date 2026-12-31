using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HostTools.Scripting;
using ScriptCalls;

namespace HostToolsRulesTest
{
    // SC1 to SC3: docs/script-calls.md against the registered names (ScriptSurface), the version and the last release.
    internal static partial class Program
    {
        /// <summary>The first release with script calls: what "since" says while there's no baseline to compare with.</summary>
        private const string FirstWithCalls = "0.3.0";

        /// <summary>D151: Host Tools' calls are frozen from 1.0.0.</summary>
        private const int FreezeMajor = 1;

        // As bytes, so that a byte order mark reaches the parser. Null when it isn't embedded.
        private static string Embedded(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) return null;
                var copy = new MemoryStream();
                stream.CopyTo(copy);
                return Encoding.UTF8.GetString(copy.ToArray());
            }
        }

        // CallsCheck.Module takes one grant for a whole module and no values, so this module is compared here.
        private static List<string> Differences(CallsDoc doc, SurfaceModule module)
        {
            var registered = new Dictionary<string, (CallKind kind, string needs)>();
            foreach (var name in module.Functions)
                registered[module.Name + "." + name] =
                    (CallKind.Call, module.Permissions.FirstOrDefault(p => p.Functions.Contains(name))?.Name);
            foreach (var name in module.Facts) registered[module.Name + "." + name] = (CallKind.Field, null);
            foreach (var name in module.Events) registered["event " + module.Name + "." + name] = (CallKind.Event, null);

            var written = doc.Sections.Where(s => s.Module == module.Name && s.Major == module.Major).SelectMany(s => s.Entries).ToList();
            var wrong = registered.Keys.Except(written.Select(e => e.Key)).Select(k => "not in the file: " + k).ToList();
            foreach (var entry in written)
            {
                if (!registered.TryGetValue(entry.Key, out var code)) wrong.Add("not in the code: " + entry.Key);
                else if (entry.Kind != code.kind) wrong.Add(entry.Key + ": the file has a " + entry.Kind + ", the code a " + code.kind);
                else if (entry.Needs != code.needs)
                    wrong.Add(entry.Key + ": needs is " + (entry.Needs ?? "absent") + ", the code's is " + (code.needs ?? "none"));
            }
            return wrong;
        }

        private static void ScriptCallsFile()
        {
            var problems = new List<string>();
            var doc = CallsDoc.Parse(Embedded("docs/script-calls.md"), problems);

            var module = ScriptSurface.Module;
            var written = doc.Sections.Select(s => s.Module + " " + s.Major).ToList();
            Check("SC1 the file has one section for the module, and no other",
                written.SequenceEqual(new[] { module.Name + " " + module.Major }), string.Join(", ", written));
            var wrong = Differences(doc, module);
            Check("SC1 " + module.Name + ": the file and the registered names and permissions agree", wrong.Count == 0, string.Join(" | ", wrong));

            Check("SC2 the file parses cleanly", problems.Count == 0, string.Join(" | ", problems));
            var product = Regex.Match(Embedded("HostTools.csproj"), "<Version>([^<]+)</Version>").Groups[1].Value;
            Check("SC2 the title names Host Tools at the project's version",
                doc.ModName == "Host Tools" && doc.Version != null && doc.Version.ToString() == product, $"{doc.ModName} {doc.Version}, project {product}");
            var noLine = doc.Sections.SelectMany(s => s.Entries).Where(e => !e.Text.Contains("Players without mods")).Select(e => e.Key).ToList();
            Check("SC2 every entry says what players without mods see", noLine.Count == 0, string.Join(", ", noLine));

            var before = Embedded("baseline/script-calls.md");
            var baseline = before == null ? null : CallsDoc.Parse(before, problems);
            var verdict = CallsCompare.Judge(baseline, doc, FreezeMajor, Embedded("CHANGELOG.md"));
            if (baseline == null)
                foreach (var e in doc.Sections.SelectMany(s => s.Entries).Where(e => e.Since != FirstWithCalls))
                    verdict.Failures.Add(e.Key + ": first release with script calls, so since is " + FirstWithCalls);
            Check("SC3 " + (baseline == null ? "first release with script calls" : verdict.Report + " against " + baseline.Version),
                verdict.Failures.Count == 0, string.Join(" | ", verdict.Failures));
        }
    }
}
