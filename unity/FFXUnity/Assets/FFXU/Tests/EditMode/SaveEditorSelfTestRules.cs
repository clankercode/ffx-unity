// FFXU (lane B543, flakes-244): what every self-test that reads a save-editor section keeps to, so a run always ends with its verdict line.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B543: the rules for a self-test that reads a save-editor section (<c>SaveEditorState</c>, the ability
    /// curator's <c>AbilityCuratorState</c>). Release 244's live check threw inside its steps, Unity stopped the
    /// coroutine without a word, and the run waited out its limit with no FAIL line. A self-test on this list runs
    /// its steps through <see cref="FFXU.Runtime.SelfTestSteps"/>, which turns a throw, an end without a verdict and
    /// the run's time into a FAIL line; a new one is added here and keeps to the same rules.
    /// </summary>
    public sealed class SaveEditorSelfTestRules
    {
        private static readonly string Modding = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Modding"));

        // Review (lane B543): self-tests also live under Runtime/SelfTests; a new one there that reads a section must
        // be caught too, not only one under Modding. (None does today: 70 files censused, no reader among them.)
        private static readonly string SelfTestsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests"));

        private static readonly string[] SelfTests =
        {
            "AbilityCuratorSelfTest.cs", "RoomFlagsSelfTest.cs", "SaveEditorAttributesSelfTest.cs", "SaveEditorBlitzSelfTest.cs",
            "SaveEditorGearSelfTest.cs", "SaveEditorListsSelfTest.cs", "SaveEditorSelfTest.cs",
        };

        /// <summary>A file's lines without its comment lines (a rule is about code, not prose).</summary>
        private static string Code(string file) => string.Join("\n", File.ReadAllLines(file)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                && !line.TrimStart().StartsWith("*", StringComparison.Ordinal)));

        [Test]
        public void EverySelfTestThatReadsASectionIsOnTheList()
        {
            var readers = new[] { Modding, SelfTestsDir }.SelectMany(dir => new DirectoryInfo(dir).GetFiles("*SelfTest.cs"))
                .Where(file => Code(file.FullName).Contains("SaveEditorState(") || Code(file.FullName).Contains("AbilityCuratorState(")
                    || Code(file.FullName).Contains("SaveEditorRead."))
                .Select(file => file.Name).OrderBy(name => name).ToArray();
            Assert.That(readers, Is.EquivalentTo(SelfTests), "a self-test that reads a section goes through SelfTestSteps: add it here");
        }

        [Test, TestCaseSource(nameof(SelfTests))]
        public void ItsStepsRunThroughTheStepper(string file)
        {
            string code = Code(Path.Combine(Modding, file));
            Assert.That(code, Does.Contain("SelfTestSteps.Start(this, Run(host), "), "the steps, with the run's time");
            Assert.That(code, Does.Not.Contain("StartCoroutine("), "a coroutine of its own runs outside the stepper: a throw in it is still silent");
        }

        [Test, TestCaseSource(nameof(SelfTests))]
        public void EveryWayOutEndsInAFailLineThatSaysWhatTheLastReadAnswered(string file)
        {
            string code = Code(Path.Combine(Modding, file));
            Assert.That(code, Does.Contain("if (_done) return;"), "Finish keeps the first verdict");
            Assert.That(code, Does.Contain("SaveEditorRead.Why(_host)"), "a FAIL says what the last read that came back without an answer answered");
            Assert.That(code, Does.Contain("catch (Exception e) { Finish(false, \"the check did not start: \""),
                "a throw before the steps run is a FAIL line, not a run without a verdict");
        }

        [Test, TestCaseSource(nameof(SelfTests))]
        public void NoWalkIsOverAListOfASectionThatIsNotReadYet(string file)
        {
            // release 244: `foreach (var tab in ab0["tabs"])` over an object with no "tabs"
            string code = Code(Path.Combine(Modding, file));
            var unguarded = System.Text.RegularExpressions.Regex.Matches(code, @"foreach \([^;\n]*?\[""[^""]*""\]\)");
            Assert.That(unguarded, Is.Empty, Unguarded(unguarded, file));
        }

        private static string Unguarded(System.Text.RegularExpressions.MatchCollection matches, string file)
        {
            var lines = new List<string>();
            foreach (System.Text.RegularExpressions.Match match in matches) lines.Add(file + ": " + match.Value);
            return "a list of a section is walked with `?? SaveEditorRead.None`: " + string.Join("; ", lines);
        }
    }
}
