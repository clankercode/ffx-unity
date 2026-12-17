"""tools/check-test-filter.py on a scratch git repo with synthetic C# (lane B492), never on the game's own files.

The repo is a base commit on ffxu-dev and a lane branch that changes tests four ways: an existing test class gains a
test (B461's miss: MessagePagesTests already existed), a new file is untracked, a new file is staged, a test file is
deleted. Strings and comments that look like test code must not count.
"""
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "check-test-filter.py"

TESTS = "Assets/FFXU/Tests/EditMode"
OLD_BASE = '''namespace N
{
    public class OldTests
    {
        // class Fake { [Test] void No() { } }
        private const string Code = "class Fake { [Test] void No() { }";

        [Test]
        public void OldTest() { }
    }
}
'''
OLD_BRANCH = '''namespace N
{
    public class OldTests
    {
        // class Fake { [Test] void No() { } }
        private const string Code = "class Fake { [Test] void No() { }";

        [Test]
        public void OldTest() { }

        // a new comment alone would not count
        [Test]
        public void AddedTest() { }
    }
}
'''
NEW = r'''namespace N.Sub
{
    /// <summary>A class whose strings and comments look like tests.</summary>
    public class NewTests
    {
        [Test] public void First() { }

        [TestCase(1), TestCase(2)]
        public void Second(int x)
        {
            var s = $"a {(x == 1 ? "\"{" : "}")} class Z {{ [Test] void Q() }}";
            var v = @"[Test] public void NotATest() { } "" class W {";
            // [Test] public void Commented() { }
            var c = '"';
            Assert.That(s + v + c, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator Third() { yield return null; }

        public class Nested
        {
            [Test]
            public void Deep() { }
        }
    }

    public class LooksLikeTests
    {
        private const string Code = "[Test] public void NotATest() { }";
        // class Ghost { [Test] void No() {} }
        internal static int Helper() => 1;
    }
}
'''
STAGED = '''namespace N
{
    [TestFixture]
    public class StagedTests
    {
        [Test]
        public void Goes() { }
    }
}
'''
GONE = '''namespace N
{
    public class GoneTests
    {
        [Test]
        public void Away() { }
    }
}
'''
HELPER_BASE = '''namespace N
{
    public static class Helper
    {
        public static int Once(int x) => x;
    }
}
'''
HELPER_BRANCH = '''namespace N
{
    public static class Helper
    {
        public static int Once(int x) => x;
        public static int Twice(int x) => x * 2;
    }
}
'''
BARE = '''public class BareTests
{
    [Test] public void A() { }

    public class Inner
    {
        [Test] public void B() { }
    }
}
'''
ALL = "N.OldTests|N.Sub.NewTests|N.StagedTests"


def git(repo: Path, *args: str) -> None:
    subprocess.run(["git", "-C", str(repo), "-c", "user.name=t", "-c", "user.email=t@t", *args],
                   check=True, capture_output=True, text=True)


def run(repo: Path, *args: str) -> subprocess.CompletedProcess:
    return subprocess.run([sys.executable, "-I", str(SCRIPT), "--repo", str(repo), *args],
                          capture_output=True, text=True)


class CheckTestFilterTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.repo = Path(directory.name)
        folder = self.repo / TESTS
        folder.mkdir(parents=True)
        git(self.repo, "init", "-q")
        for name, text in (("OldTests.cs", OLD_BASE), ("GoneTests.cs", GONE), ("Helper.cs", HELPER_BASE),
                           ("notes.txt", "not code\n")):
            (folder / name).write_text(text)
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "base")
        git(self.repo, "branch", "ffxu-dev")
        git(self.repo, "checkout", "-q", "-b", "lane/x")
        (folder / "OldTests.cs").write_text(OLD_BRANCH)      # an existing class gains a test, unstaged
        (folder / "Helper.cs").write_text(HELPER_BRANCH)     # no test class in it
        (folder / "NewTests.cs").write_text(NEW)             # never added to the index
        (folder / "StagedTests.cs").write_text(STAGED)       # staged, not committed
        (folder / "GoneTests.cs").unlink()                   # deleted, unstaged
        (folder / "notes.txt").write_text("changed\n")
        git(self.repo, "add", str(folder / "StagedTests.cs"))

    def test_lists_every_class_that_gained_lines_and_nothing_else(self):
        result = run(self.repo)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("(base ffxu-dev, 4):", result.stdout)
        for name in ("N.OldTests", "N.Sub.NewTests", "N.Sub.NewTests.Nested", "N.StagedTests"):
            self.assertIn(name, result.stdout)
        for name in ("LooksLikeTests", "Helper", "GoneTests"):
            self.assertNotIn(name, result.stdout)
        self.assertNotIn("selected", result.stdout)  # no filter given: it only lists
        self.assertIn("N.OldTests (OldTests.cs, +4 lines, 2 tests)", result.stdout)
        self.assertIn("N.Sub.NewTests (NewTests.cs, a new file, 3 tests)", result.stdout)
        self.assertIn("N.StagedTests (StagedTests.cs, a new file, 1 test)", result.stdout)

    def test_passes_when_the_filter_selects_every_changed_class(self):
        result = run(self.repo, ALL)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("check-test-filter: ok", result.stdout)
        self.assertNotIn("MISSED", result.stdout)

    def test_fails_when_the_filter_leaves_out_one_changed_class(self):
        # B461: the lane's filter named its other new classes but not MessagePagesTests
        result = run(self.repo, "N.Sub.NewTests|N.StagedTests")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("MISSED    N.OldTests", result.stdout)
        self.assertIn("leaves out 1 of 4: N.OldTests", result.stdout)

    def test_fails_when_the_filter_selects_none_of_them(self):
        result = run(self.repo, "NothingHere")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(result.stdout.count("MISSED    "), 4)
        self.assertNotIn("selected ", result.stdout)

    def test_a_name_with_dots_is_a_regex_that_runs_a_class_and_what_is_nested_in_it(self):
        result = run(self.repo, "^N.Sub.NewTests$")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("selected  N.Sub.NewTests ", result.stdout)
        self.assertIn("selected  N.Sub.NewTests.Nested ", result.stdout)
        self.assertIn("leaves out 2 of 4: N.OldTests, N.StagedTests", result.stdout)

    def test_a_filter_naming_one_test_does_not_run_the_whole_class(self):
        result = run(self.repo, "^N.Sub.NewTests.First$")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("MISSED    N.Sub.NewTests ", result.stdout)
        self.assertIn("its tests it leaves out: Second, Third", result.stdout)

    def test_an_exact_name_of_a_class_also_runs_the_class_nested_in_it(self):
        (self.repo / TESTS / "BareTests.cs").write_text(BARE)
        result = run(self.repo, "^BareTests$")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("selected  BareTests ", result.stdout)
        self.assertIn("selected  BareTests.Inner ", result.stdout)

    def test_a_filter_naming_a_nested_class_leaves_the_outer_one_out(self):
        (self.repo / TESTS / "BareTests.cs").write_text(BARE)
        result = run(self.repo, "^BareTests.Inner$")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("MISSED    BareTests ", result.stdout)
        self.assertIn("its tests it leaves out: A", result.stdout)
        self.assertIn("selected  BareTests.Inner ", result.stdout)

    def test_only_an_exclusion_runs_everything_else(self):
        result = run(self.repo, "!Goes")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(result.stdout.count("MISSED    "), 1)
        self.assertIn("MISSED    N.StagedTests", result.stdout)
        self.assertIn("selected  N.Sub.NewTests.Nested ", result.stdout)

    def test_an_inclusion_naming_a_class_runs_it_all_and_an_exclusion_drops_one_test(self):
        # checked in Unity's editor (lane B492): `^FFXU.Tests.MessagePagesTests$;!TheMarkFadesInAndOut` ran 9 of
        # its 10 tests
        result = run(self.repo, "^N.Sub.NewTests$;!Second")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("selected  N.Sub.NewTests.Nested ", result.stdout)
        self.assertIn("MISSED    N.Sub.NewTests ", result.stdout)
        self.assertIn("its tests it leaves out: Second", result.stdout)

    def test_an_exclusion_naming_a_class_drops_none_of_its_tests(self):
        # checked in Unity's editor (lane B492): `MessagePages|!^FFXU.Tests.MessagePagesTests$` ran all 10 tests
        result = run(self.repo, ALL + ";!^N.Sub.NewTests$")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("selected  N.Sub.NewTests ", result.stdout)
        self.assertIn("check-test-filter: ok", result.stdout)

    def test_a_namespace_regex_selects_all_under_it(self):
        result = run(self.repo, r"^N\.Sub\.|N.OldTests|N.StagedTests")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("check-test-filter: ok", result.stdout)

    def test_an_exclusion_after_a_semicolon_unselects(self):
        result = run(self.repo, ALL + ";!OldTests")
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("MISSED    N.OldTests", result.stdout)

    def test_a_filter_that_is_not_a_regex_is_a_usage_error(self):
        result = run(self.repo, "[")
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("check-test-filter:", result.stderr)
        self.assertNotIn("Traceback", result.stderr)

    def test_a_branch_that_changed_no_test_passes(self):
        git(self.repo, "add", "-A")  # committed: the list is the same as before the commit
        git(self.repo, "commit", "-q", "-m", "lane")
        result = run(self.repo, ALL)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("selects all 4", result.stdout)
        result = run(self.repo, "--base", "HEAD", "Anything")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("no test class gained lines", result.stdout)

    def test_the_users_diff_settings_do_not_hide_a_changed_class(self):
        # review (lane B492): `diff.noprefix`, `diff.mnemonicPrefix`, `color.diff=always` or a non-ASCII path
        # (`core.quotePath`) changed the `+++ b/` line the parser keys on, so every file was skipped and a filter that
        # missed them all passed
        for key, value in (("diff.noprefix", "true"), ("diff.mnemonicPrefix", "true"), ("color.diff", "always"),
                           ("color.ui", "always"), ("diff.renames", "copies"), ("core.quotePath", "true")):
            git(self.repo, "config", key, value)
        (self.repo / TESTS / "Ünï Tests.cs").write_text(
            "namespace N { public class UniTests { [Test] public void U() { } } }\n")
        result = run(self.repo, ALL)
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("leaves out 1 of 5: N.UniTests", result.stdout)
        result = run(self.repo, ALL + "|UniTests")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_play_mode_classes_are_not_counted_against_an_edit_mode_filter(self):
        # review (lane B492): `tools/unity.sh test EditMode` never runs Tests/PlayMode; a lane's new PlayMode class
        # must not fail its EditMode filter (nor pass for one)
        folder = self.repo / "Assets/FFXU/Tests/PlayMode"
        folder.mkdir(parents=True)
        (folder / "N.Play.asmdef").write_text('{"name": "N.Play", "includePlatforms": []}\n')
        (folder / "PlayTests.cs").write_text(
            "namespace N { public class PlayTests { [UnityTest] public IEnumerator P() { yield break; } } }\n")
        result = run(self.repo, ALL)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertNotIn("PlayTests", result.stdout)

    def test_an_unknown_base_is_a_usage_error(self):
        result = run(self.repo, "--base", "no-such-ref", ALL)
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("check-test-filter:", result.stderr)
        self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
