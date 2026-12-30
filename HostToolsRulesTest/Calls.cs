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

        private static void ScriptCallsFile()
        {
            var problems = new List<string>();
            var doc = CallsDoc.Parse(Embedded("docs/script-calls.md"), problems);

            var sections = ScriptSurface.All.Select(m => m.Name + " " + m.Major).ToList();
            var written = doc.Sections.Select(s => s.Module + " " + s.Major).ToList();
            Check("SC1 the file has one section for each module, and no other", sections.SequenceEqual(written), string.Join(", ", written));
            foreach (var m in ScriptSurface.All)
            {
                var wrong = CallsCheck.Module(doc, m.Name, m.Major, m.Grant, m.Functions, m.Events);
                Check("SC1 " + m.Name + ": the file and the registered names agree", wrong.Count == 0, string.Join(" | ", wrong));
            }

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
