// FFXU (lane B565): every self-test that enters a battle is covered by the one shared game-over watch.
#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class SelfTestGameOverCensusTests
    {
        private const string SharedMarker = "selftest-gameover: shared";
        private const string OptOut = "selftest-gameover: off";

        // Battle-entering self-test files per Runtime folder, as counted at lane B565's review: 89 (SelfTests 43,
        // UI 17, Modding 14, Look 10, Debug 3, Effects 2). A floor per folder: a scan that loses a folder fails
        // on that folder's line, the two-file one too. (The lane's single floor of 20 passed with three of
        // these folders lost.) The four big floors sit a few under their counts, so a retired self-test is no
        // red; the two small ones are pinned at their counts.
        private static readonly Dictionary<string, int> FloorPerFolder = new()
        {
            ["SelfTests"] = 40,
            ["UI"] = 15,
            ["Modding"] = 12,
            ["Look"] = 8,
            ["Debug"] = 3,
            ["Effects"] = 2,
        };

        // Runtime files that ask for a battle and are no self-test run: none of their arguments starts with
        // `--selftest`, so the shared watch (installed by `SelfTestInput.SelfTestRun`) is not there. Each line
        // is a decision that the file is no check, or a hole: a new entry needs its reason here.
        private static readonly HashSet<string> NotSelfTestRuns = new()
        {
            // `--bench=besaid|battle|field|summon|...` measures frames for a fixed time and ends by itself; a party
            // that falls there is not a failed check (a bench that goes on measuring the title is a known gap).
            "SelfTests/BenchTest.cs",
        };

        private struct Census
        {
            public int Scanned;
            public List<string> Entering;
            public Dictionary<string, int> PerFolder;
            public List<string> OptedOut;
            public string? Shared;
        }

        private static Census Scan()
        {
            var c = new Census { Entering = new List<string>(), PerFolder = new Dictionary<string, int>(), OptedOut = new List<string>() };
            foreach (string file in RuntimeFiles())
            {
                c.Scanned++;
                string rel = Rel(file);
                string raw = File.ReadAllText(file);
                if (raw.Contains(OptOut)) c.OptedOut.Add(rel);
                if (raw.Contains(SharedMarker))
                {
                    Assert.That(c.Shared, Is.Null, "two shared watches: " + c.Shared + " and " + rel);
                    c.Shared = rel;
                }
                if (!IsSelfTestFile(rel) || !StripCommentsAndStrings(raw).Contains(".RequestBattle(")) continue;
                c.Entering.Add(rel);
                string folder = rel.Contains('/') ? rel.Substring(0, rel.IndexOf('/')) : rel;
                c.PerFolder[folder] = Count(c.PerFolder, folder) + 1;
            }
            return c;
        }

        [Test]
        public void EveryBattleSelfTestIsCoveredByTheSharedWatch()
        {
            Census c = Scan();
            Assert.That(c.Scanned, Is.GreaterThan(200), "the Runtime scan did not see the tree");
            foreach (KeyValuePair<string, int> floor in FloorPerFolder)
                Assert.That(Count(c.PerFolder, floor.Key), Is.GreaterThanOrEqualTo(floor.Value),
                    floor.Key + ": only " + Count(c.PerFolder, floor.Key) + " battle-entering self-tests found; the scan missed part of the tree");
            Assert.That(c.Shared, Is.Not.Null, "the shared watch (selftest-gameover: shared) is missing");
            string watch = File.ReadAllText(Path.Combine(RuntimeRoot(), c.Shared!.Replace('/', Path.DirectorySeparatorChar)));
            Assert.That(watch, Does.Contain("SelfTestInput.SelfTestRun"),
                "the watch must install for every self-test run, not one flag");
            Assert.That(watch, Does.Contain("SelfTestGameOver.Watch"));
            Assert.That(watch, Does.Contain(".Note("));
            Assert.That(watch, Does.Contain(".Line("));
            Assert.That(watch, Does.Contain("SelfTestExit.Quit"));
        }

        [Test]
        public void NoBattleSelfTestOptsOutOfTheSharedWatch()
        {
            // A file that says the watch may skip it is a hole with a name on it, not a cover.
            List<string> optedOut = Scan().OptedOut;
            Assert.That(optedOut, Is.Empty, "a silent opt-out is not a cover: " + string.Join(", ", optedOut));
        }

        [Test]
        public void EveryBattleSelfTestRunsAsASelfTestRun()
        {
            // The watch is installed by the run's `--selftest` argument, so a battle file is covered only when its
            // own text names one (its flag, or the constant the flag is read through).
            var uncovered = new List<string>();
            foreach (string file in RuntimeFiles())
            {
                string rel = Rel(file);
                if (!IsSelfTestFile(rel) || NotSelfTestRuns.Contains(rel)) continue;
                string raw = File.ReadAllText(file);
                if (StripCommentsAndStrings(raw).Contains(".RequestBattle(") && !raw.Contains("\"selftest"))
                    uncovered.Add(rel);
            }
            Assert.That(uncovered, Is.Empty,
                "these ask for a battle but name no --selftest* argument, so the shared watch is not installed"
                + " for their run (rename the flag, or list the file in NotSelfTestRuns with its reason): "
                + string.Join(", ", uncovered));
        }

        [Test]
        public void OnlyTheSharedWatchEndsARunOnGameOver()
        {
            // A second watch on the same loss logs a second FAIL line in the same frame (B565 review: Smart
            // Autobattle kept B544's own watch beside the shared one). One watch, one line.
            var users = new List<string>();
            foreach (string file in RuntimeFiles())
                if (StripCommentsAndStrings(File.ReadAllText(file)).Contains("SelfTestGameOver.Watch"))
                    users.Add(Rel(file));
            Assert.That(users, Is.EqualTo(new[] { "SelfTests/SelfTestGameOverWatch.cs" }));
        }

        private static int Count(Dictionary<string, int> perFolder, string folder) =>
            perFolder.TryGetValue(folder, out int n) ? n : 0;

        private static string RuntimeRoot()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            Assert.That(Directory.Exists(runtimeRoot), Is.True, runtimeRoot);
            return runtimeRoot;
        }

        private static IEnumerable<string> RuntimeFiles() => Directory.GetFiles(RuntimeRoot(), "*.cs", SearchOption.AllDirectories);

        private static string Rel(string file) =>
            Path.GetRelativePath(RuntimeRoot(), file).Replace('\\', '/');

        private static bool IsSelfTestFile(string rel)
        {
            string name = Path.GetFileName(rel);
            return name.EndsWith("SelfTest.cs") || name.EndsWith("Test.cs");
        }

        // Comments and strings are not calls. Good enough for `.RequestBattle(`; a raw string that hides a real
        // call would under-count, and the floors then fail the scan.
        private static string StripCommentsAndStrings(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            int i = 0;
            while (i < raw.Length)
            {
                char c = raw[i];
                if (c == '/' && i + 1 < raw.Length && raw[i + 1] == '/')
                {
                    i += 2;
                    while (i < raw.Length && raw[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < raw.Length && raw[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < raw.Length && !(raw[i] == '*' && raw[i + 1] == '/')) i++;
                    i = System.Math.Min(raw.Length, i + 2);
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    while (i < raw.Length && raw[i] != '"')
                    {
                        if (raw[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < raw.Length && raw[i] != '\'')
                    {
                        if (raw[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }
}
