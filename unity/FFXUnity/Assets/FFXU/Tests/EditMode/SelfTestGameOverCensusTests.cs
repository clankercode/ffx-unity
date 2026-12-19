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
        private const int Floor = 20;

        [Test]
        public void EveryBattleSelfTestIsCoveredByTheSharedWatch()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            Assert.That(Directory.Exists(runtimeRoot), Is.True, runtimeRoot);

            var entering = new List<string>();
            var optedOut = new List<string>();
            string? shared = null;
            int scanned = 0;
            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                string raw = File.ReadAllText(file);
                if (raw.Contains(OptOut)) optedOut.Add(rel);
                if (raw.Contains(SharedMarker))
                {
                    Assert.That(shared, Is.Null, "two shared watches: " + shared + " and " + rel);
                    shared = rel;
                }
                if (!IsSelfTestFile(rel)) continue;
                string code = StripCommentsAndStrings(raw);
                if (code.Contains(".RequestBattle(")) entering.Add(rel);
            }

            Assert.That(scanned, Is.GreaterThan(200), "the Runtime scan did not see the tree");
            Assert.That(optedOut, Is.Empty, "a silent opt-out is not a cover: " + string.Join(", ", optedOut));
            Assert.That(shared, Is.Not.Null, "the shared watch (selftest-gameover: shared) is missing");
            string watch = File.ReadAllText(Path.Combine(runtimeRoot, shared!.Replace('/', Path.DirectorySeparatorChar)));
            Assert.That(watch, Does.Contain("SelfTestInput.SelfTestRun"),
                "the watch must install for every self-test run, not one flag");
            Assert.That(watch, Does.Contain("SelfTestGameOver.Watch"));
            Assert.That(watch, Does.Contain(".Note("));
            Assert.That(watch, Does.Contain(".Line("));
            Assert.That(watch, Does.Contain("SelfTestExit.Quit"));
            Assert.That(entering.Count, Is.GreaterThanOrEqualTo(Floor),
                "too few battle-entering self-tests (" + entering.Count + "); the scan missed the tree");
        }

        private static bool IsSelfTestFile(string rel)
        {
            string name = Path.GetFileName(rel);
            return name.EndsWith("SelfTest.cs") || name.EndsWith("Test.cs");
        }

        // Comments and strings are not calls. Good enough for `.RequestBattle(`; a raw string that hides a real
        // call would under-count, and the floor then fails the scan.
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
