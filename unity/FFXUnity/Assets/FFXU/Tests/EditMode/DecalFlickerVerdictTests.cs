using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    // lane B503 decal-flicker: the probe's verdict rule. A flicker clip that records fewer frames than it
    // asked for (deadline eaten, camera-mode wait cut) must FAIL the run, never PASS over 1-frame numbers.
    public class DecalFlickerVerdictTests
    {
        [Test]
        public void AOneFrameClipFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 1 },
                int.MaxValue, 0);
            Assert.That(reason, Does.Contain("third").And.Contain("1 of 360"));
        }

        [Test]
        public void AMissingClipFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["closeup7"] = 360, ["closeup15"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["closeup7"] = 360 },
                int.MaxValue, 0);
            Assert.That(reason, Does.Contain("closeup15").And.Contain("0 of 360"));
        }

        [Test]
        public void FullClipsPass()
        {
            Assert.IsNull(DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360, ["closeup27"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360, ["closeup27"] = 361 },
                int.MaxValue, 0));
        }

        [Test]
        public void AShortBoomSweepFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int>(),
                new System.Collections.Generic.Dictionary<string, int>(),
                720, 720);
            Assert.IsNull(reason);
            reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int>(),
                new System.Collections.Generic.Dictionary<string, int>(),
                1, 720);
            Assert.That(reason, Does.Contain("boom").And.Contain("1 of 720"));
        }

        // review 2026-12-17: the probe's static hook is every EditMode test's to leak. This pair is order-bound
        // (name order, and Order): one leaves EffectDrawView.TestHide set, the next must find it clear, which only
        // RealDataIsolation.ResetRuntime can bring about. A leaked TestHide holds back every effect draw of every
        // later test, so their effects vanish for no visible reason.
        [Test, Order(1)]
        public void AALeaveTestHideSetForTheNextTest() => EffectDrawView.TestHide = true;

        [Test, Order(2)]
        public void ZZTestHideIsClearWhenTheNextTestStarts()
            => Assert.That(EffectDrawView.TestHide, Is.False, "RealDataIsolation.ResetRuntime must clear EffectDrawView.TestHide");

        // ---- review 2026-12-17: the rules the review added. Each fails without the thing it guards (the mutation run
        // is recorded in the lane's REVIEW.md). ----

        // A third-person clip counts its frames even when the camera never moved, Third gave way, or another camera
        // drew: only the posed-orbit rule can tell those from a real sweep.
        [Test]
        public void AThirdFrameOffThePosedOrbitFails()
        {
            Assert.IsNull(DecalFlickerSelfTest.PinnedPoseVerdict(240, 0));
            Assert.IsNull(DecalFlickerSelfTest.PinnedPoseVerdict(0, 0)); // no third clip ran: the count rules speak
            var reason = DecalFlickerSelfTest.PinnedPoseVerdict(240, 1);
            Assert.That(reason, Does.Contain("1 of 240").And.Contain("posed orbit"));
        }

        // "PASS (0 clips)" was a real outcome: a clip that FAILs before it asks for a frame leaves nothing expected.
        [Test]
        public void ARunThatCountedNoClipFails()
        {
            Assert.IsNull(DecalFlickerSelfTest.NoClipVerdict(3));
            Assert.That(DecalFlickerSelfTest.NoClipVerdict(0), Does.Contain("no clip"));
        }

        // The PASS line must come after the FAIL check and every verdict. The rules above are worth nothing if Run()
        // does not consult them before it prints PASS.
        [Test]
        public void ThePassLineFollowsTheFailCheckAndEveryVerdict()
        {
            string run = Probe();
            int clips = run.IndexOf("else yield return ThirdClip();", StringComparison.Ordinal);
            int failed = run.IndexOf("if (_done) yield break;", StringComparison.Ordinal);
            int counts = run.IndexOf("ShortClipVerdict(_expected, counted", StringComparison.Ordinal);
            int posed = run.IndexOf("PinnedPoseVerdict(_posedFrames, _offPose)", StringComparison.Ordinal);
            int none = run.IndexOf("NoClipVerdict(_acc.Count)", StringComparison.Ordinal);
            int pass = run.IndexOf("Log($\"PASS (", StringComparison.Ordinal);
            Assert.That(clips, Is.GreaterThanOrEqualTo(0), "the clip dispatch is in the source");
            Assert.That(failed, Is.GreaterThan(clips), "a FAIL inside a clip is checked right after the clip returns");
            Assert.That(counts, Is.GreaterThan(failed));
            Assert.That(posed, Is.GreaterThan(counts));
            Assert.That(none, Is.GreaterThan(posed));
            Assert.That(pass, Is.GreaterThan(none), "the PASS line comes after every verdict");
        }

        // TestHide is a static the whole effect loop reads. Every place that sets it sits in a try/finally that
        // clears it, and nothing renders between the set and the try.
        [Test]
        public void EveryTestHideIsClearedInAFinally()
        {
            string[] lines = Probe().Split('\n');
            int set = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("EffectDrawView.TestHide = true;")) continue;
                set++;
                int next = i + 1;
                while (next < lines.Length && string.IsNullOrWhiteSpace(lines[next])) next++;
                Assert.That(next < lines.Length && lines[next].Trim() == "try", Is.True,
                    $"TestHide set at line {i + 1} is not straight followed by a try");
                int clear = next;
                while (clear < lines.Length && !lines[clear].Contains("EffectDrawView.TestHide = false;")) clear++;
                Assert.That(clear < lines.Length, Is.True, $"no clear after the set at line {i + 1}");
                bool inFinally = lines[clear].Contains("finally") || lines[clear - 1].Trim() == "finally";
                Assert.That(inFinally, Is.True, $"the clear at line {clear + 1} is not in a finally");
            }
            Assert.That(set, Is.EqualTo(2), "the two contrast probes set it");
        }

        // The hidden frame must be read after it rendered. Before the review the third-mode probe read it in the
        // next frame's coroutine phase (yield return null), before that frame's LateUpdate and render.
        [Test]
        public void TheHiddenFrameIsReadAfterItRendered()
        {
            string third = Between(Probe(), "Color32[]? offPx = null;", "finally { EffectDrawView.TestHide = false; }");
            Assert.That(third, Does.Contain("yield return new WaitForEndOfFrame();"), "the hidden frame is read after it rendered");
            Assert.That(third, Does.Not.Contain("yield return null;"), "a grab in the next frame's coroutine phase reads before that frame renders");
        }

        // The orbit pin is production state (CameraModes.Third reads it every frame): the probe sets it in one place,
        // inside the wrapper whose finally clears it, and the EditMode isolation resets it too.
        [Test]
        public void TheOrbitPinIsSetOnlyInsideTheClearingWrapper()
        {
            string probe = Probe().Replace("\r\n", "\n");
            Assert.That(probe, Does.Contain(
                "modes.PinOrbitForTest = true;\n            try { yield return ThirdClipPinned(modes); }\n            finally\n"));
            Assert.That(Count(probe, "PinOrbitForTest = true;"), Is.EqualTo(1), "set in the wrapper only");
            Assert.That(Count(probe, "PinOrbitForTest = false;"), Is.EqualTo(2), "cleared in the finally and in OnDestroy");
            string isolation = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Tests/EditMode/RealDataIsolation.cs"));
            Assert.That(isolation, Does.Contain("cameraModes.PinOrbitForTest = false;").And.Contain("EffectDrawView.TestHide = false;"));
        }

        private static string Probe() =>
            File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/SelfTests/DecalFlickerSelfTest.cs"));

        private static string Between(string text, string from, string to)
        {
            int a = text.IndexOf(from, StringComparison.Ordinal);
            Assert.That(a, Is.GreaterThanOrEqualTo(0), from + " is in the source");
            int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
            Assert.That(b, Is.GreaterThan(a), to + " follows " + from);
            return text.Substring(a, b - a);
        }

        private static int Count(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
