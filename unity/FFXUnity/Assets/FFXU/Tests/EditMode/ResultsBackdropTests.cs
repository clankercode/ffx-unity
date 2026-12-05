using FFXU.Api;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B50: battle results backdrop capture selection and closing-state rules.</summary>
    public sealed class ResultsBackdropTests
    {
        private static Snapshot Field(string level = "/map/bsil/bsil00/", ushort map = 0x46)
        {
            var s = new Snapshot { Save = new Save { Valid = true } };
            s.World.Level = level;
            s.World.Map = map;
            s.World.PlayerControl = true;
            return s;
        }

        private static Snapshot Battle(string level = "/btlmap/bsil/bsil07_a/", int filterMode = 0)
        {
            var s = new Snapshot { Save = new Save { Valid = true } };
            s.World.Battle = true;
            s.World.Level = level;
            s.World.Map = 0x46;
            if (filterMode != 0)
                s.Effects.Filters.Add(new ScreenFilter { Slot = 0, Active = true, Mode = (byte)filterMode, Frames = 9, Level = 10 });
            return s;
        }

        [Test]
        public void CapturesOverworldWhenBattleStartsFromCleanField()
        {
            using var cap = new ResultsBackdropCapture();
            const string fieldLevel = "/map/bsil/bsil00/";
            Assert.That(cap.Observe(Field(fieldLevel), fieldLevel, overlayBlocking: false, screenFadeVisible: false, now: 10.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

            // Battle starts while StateView3D still holds the overworld map and camera.
            var start = Battle("/btlmap/bsil/bsil07_a/");
            Assert.That(cap.Observe(start, fieldLevel, overlayBlocking: false, screenFadeVisible: false, now: 10.2),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
            Assert.That(cap.CapturedLevel, Is.EqualTo(fieldLevel));

            // Battle-end fade does not overwrite the overworld capture.
            var fade = Battle("/btlmap/bsil/bsil07_a/", filterMode: 3);
            Assert.That(cap.Observe(fade, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 25.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
        }

        [Test]
        public void FallsBackToBattleEndFrameWhenBattleDidNotStartFromField()
        {
            using var cap = new ResultsBackdropCapture();
            // Cutscene or save straight into battle: no clean field seen beforehand.
            var mid = Battle("/btlmap/bsil/bsil07_a/");
            Assert.That(cap.Observe(mid, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 5.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

            // First frame of Sg_FadeOut (mode 3) captures the unfaded battle frame once.
            var fade = Battle("/btlmap/bsil/bsil07_a/", filterMode: 3);
            Assert.That(cap.Observe(fade, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 20.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.Battle));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Battle));

            // Subsequent fade frames do not recapture.
            Assert.That(cap.Observe(fade, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 20.05),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
        }

        [Test]
        public void LongCutsceneAfterFieldFallsBackToBattleFrame()
        {
            using var cap = new ResultsBackdropCapture();
            const string fieldLevel = "/map/bsil/bsil00/";
            cap.Observe(Field(fieldLevel), fieldLevel, false, false, 10.0);

            // More than OverworldGraceSeconds later (a story cutscene played), battle starts: do not claim overworld.
            var start = Battle("/btlmap/bsil/bsil07_a/");
            Assert.That(cap.Observe(start, fieldLevel, false, false, 10.0 + ResultsBackdropCapture.OverworldGraceSeconds + 1.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

            // Battle-end fade captures fallback (a).
            var fade = Battle("/btlmap/bsil/bsil07_a/", filterMode: 5);
            Assert.That(cap.Observe(fade, "/btlmap/bsil/bsil07_a/", false, false, 30.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.Battle));
        }

        [Test]
        public void ChangingFieldRoomClearsPreviousCapture()
        {
            using var cap = new ResultsBackdropCapture();
            cap.Observe(Field("/map/bsil/bsil00/"), "/map/bsil/bsil00/", false, false, 1.0);
            cap.Observe(Battle("/btlmap/bsil/bsil07_a/"), "/map/bsil/bsil00/", false, false, 1.1);
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));

            // Returning to the same room keeps the capture (covers immediate post-battle staged exchange).
            cap.Observe(Field("/map/bsil/bsil00/"), "/map/bsil/bsil00/", false, false, 15.0);
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));

            // Moving into another room invalidates it.
            cap.Observe(Field("/map/bsil/bsil02/"), "/map/bsil/bsil02/", false, false, 20.0);
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
        }

        [TestCase(0x1bu, true, TestName = "normal fade-out")]
        [TestCase(0x2bu, true, TestName = "exchange fade-out")]
        [TestCase(6u, true, TestName = "end step 6")]
        [TestCase(7u, true, TestName = "end step 7")]
        [TestCase(8u, true, TestName = "end step 8")]
        [TestCase(0x0au, false, TestName = "rows sliding in")]
        [TestCase(0x0cu, false, TestName = "AP counting")]
        [TestCase(0x18u, false, TestName = "gil counting")]
        [TestCase(0x1au, false, TestName = "waiting for confirm")]
        [TestCase(0x20u, false, TestName = "gear exchange")]
        public void ClosingStatesMatchTkBtlEndCtrl(uint state, bool expected)
        {
            Assert.That(ResultsBackdropCapture.IsClosingState(state), Is.EqualTo(expected));
        }
    }
}
