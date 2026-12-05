using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B50: battle results backdrop capture selection, fallback rules, layer order and fades.</summary>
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
            // Entry fade into battle is ignored until a clean battle frame has drawn.
            var entryFade = Battle("/btlmap/bsil/bsil07_a/", filterMode: 3);
            Assert.That(cap.Observe(entryFade, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 4.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

            // Cutscene or save straight into battle: clean battle frame runs.
            var mid = Battle("/btlmap/bsil/bsil07_a/");
            Assert.That(cap.Observe(mid, "/btlmap/bsil/bsil07_a/", overlayBlocking: false, screenFadeVisible: false, now: 5.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

            // First frame of Sg_FadeOut (mode 3) at battle end captures the unfaded battle frame once.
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

            // Clean battle frame runs before the battle-end fade.
            Assert.That(cap.Observe(start, "/btlmap/bsil/bsil07_a/", false, false, 20.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));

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

        [Test]
        public void MidBattleFadeIsReplacedByTheBattleEndFade()
        {
            using var cap = new ResultsBackdropCapture();
            const string arena = "/btlmap/bsil/bsil07_a/";
            cap.Observe(Battle(arena), arena, false, false, 1.0);
            cap.Observe(Battle(arena), arena, false, false, 1.5);
            // a summon's or a script's fade in the battle: captured (there may be no other)
            Assert.That(cap.Observe(Battle(arena, filterMode: 5), arena, false, false, 2.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.Battle));
            Assert.That(cap.Observe(Battle(arena, filterMode: 5), arena, false, false, 2.1),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None), "one capture per fade, on its first frame");
            // the battle goes on, then ends with its own fade: that frame replaces the earlier one
            cap.Observe(Battle(arena), arena, false, false, 3.0);
            Assert.That(cap.Observe(Battle(arena, filterMode: 3), arena, false, false, 9.0),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.Battle));
            Assert.That(cap.Observe(Battle(arena, filterMode: 3), arena, false, false, 9.1),
                Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
        }

        [Test]
        public void OverworldCaptureIsNeverReplacedByABattleFade()
        {
            using var cap = new ResultsBackdropCapture();
            const string field = "/map/bsil/bsil00/", arena = "/btlmap/bsil/bsil07_a/";
            cap.Observe(Field(field), field, false, false, 1.0);
            Assert.That(cap.Observe(Battle(arena), field, false, false, 1.1), Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
            cap.Observe(Battle(arena), arena, false, false, 2.0);
            Assert.That(cap.Observe(Battle(arena, filterMode: 5), arena, false, false, 3.0), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            cap.Observe(Battle(arena), arena, false, false, 4.0);
            Assert.That(cap.Observe(Battle(arena, filterMode: 3), arena, false, false, 9.0), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
        }

        [Test]
        public void NoOverworldCaptureWhenTheArenaIsAlreadyDrawnOrAMenuCoversTheField()
        {
            const string field = "/map/bsil/bsil00/", arena = "/btlmap/bsil/bsil07_a/";
            using (var cap = new ResultsBackdropCapture())
            {
                cap.Observe(Field(field), field, false, false, 1.0);
                Assert.That(cap.Observe(Battle(arena), arena, false, false, 1.1), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None),
                    "the world view already holds the arena: that frame is not the overworld");
            }
            using (var cap = new ResultsBackdropCapture())
            {
                cap.Observe(Field(field), field, false, false, 1.0);
                Assert.That(cap.Observe(Battle(arena), field, true, false, 1.1), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None),
                    "the Esc menu or a save screen covers the frame");
            }
            using (var cap = new ResultsBackdropCapture())
            {
                var busy = Field(field);
                busy.World.PlayerControl = false; // a cutscene in the same room, no control
                cap.Observe(busy, field, false, false, 1.0);
                Assert.That(cap.Observe(Battle(arena), field, false, false, 1.1), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None),
                    "no clean field frame was seen in this room");
            }
        }

        [Test]
        public void AChainedBattleDropsThePreviousBattlesCapture()
        {
            using var cap = new ResultsBackdropCapture();
            const string field = "/map/bsil/bsil00/", arena = "/btlmap/bsil/bsil07_a/", next = "/btlmap/bsil/bsil08_a/";
            cap.Observe(Field(field), field, false, false, 1.0);
            cap.Observe(Battle(arena), field, false, false, 1.1);
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.Overworld));
            // the battle ends and the next one starts without a clean field frame between (a boss chain)
            var between = Field(field);
            between.World.PlayerControl = false;
            cap.Observe(between, arena, false, false, 30.0);
            Assert.That(cap.Observe(Battle(next), next, false, false, 30.5), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
            Assert.That(cap.Kind, Is.EqualTo(ResultsBackdropCapture.CaptureKind.None), "the first battle's frame must not show for the second");
        }

        [Test]
        public void NoBattleCaptureOnceTheResultsAreOpenOrOffTheArena()
        {
            using var cap = new ResultsBackdropCapture();
            const string arena = "/btlmap/bsil/bsil07_a/", field = "/map/bsil/bsil00/";
            cap.Observe(Battle(arena), arena, false, false, 1.0);
            cap.Observe(Battle(arena), arena, false, false, 1.5);
            var results = Battle(arena, filterMode: 3);
            results.Menus.BattleEnd.Open = true;
            Assert.That(cap.Observe(results, arena, false, false, 2.0), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None),
                "a fade under the open results is not the battle");
            // the field reloading behind the results (StateView3D on the field, battle flag still up)
            var reload = Battle(field);
            cap.Observe(reload, field, false, false, 3.0);
            Assert.That(cap.Observe(Battle(field, filterMode: 3), field, false, false, 3.5), Is.EqualTo(ResultsBackdropCapture.CaptureKind.None));
        }

        [Test]
        public void TheBacklayerHasNoStylesheetDimAndClassicKeepsItsPanel()
        {
            var layer = BattleEndView.NewBackdropLayer();
            Assert.That(layer.ClassListContains("ui-dimmer"), Is.False,
                "its dim is PcMenuBackdrop's inline one; a class dim flashed for a frame when the close fade cleared it");
            Assert.That(BattleEndView.FadesPanelOnClose(closing: true, hadBackdrop: true), Is.True);
            Assert.That(BattleEndView.FadesPanelOnClose(closing: true, hadBackdrop: false), Is.False,
                "over the gradient (Classic) the panel stays until the screen closes, as before");
            Assert.That(BattleEndView.FadesPanelOnClose(closing: false, hadBackdrop: true), Is.False);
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

        [Test]
        public void UsesBackdropFollowsLookCaptureAndOverlayRules()
        {
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: false,
                overlayBlocking: false, suppressed: false, hasCapture: true, staged: false), Is.True);
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: true,
                overlayBlocking: false, suppressed: false, hasCapture: true, staged: false), Is.False,
                "Classic keeps the sea-glass gradient");
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: false,
                overlayBlocking: false, suppressed: false, hasCapture: false, staged: false), Is.False,
                "no capture keeps the sea-glass gradient fallback");
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: false,
                overlayBlocking: false, suppressed: false, hasCapture: false, staged: true), Is.True,
                "staged exchange over a live field uses live capture");
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: true, warm: true, classic: false,
                overlayBlocking: false, suppressed: false, hasCapture: true, staged: false), Is.False,
                "closing states release the backdrop for its 0.2 s fade-out");
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: false,
                overlayBlocking: true, suppressed: false, hasCapture: true, staged: false), Is.False,
                "Esc/Settings overlay takes the backdrop over");
            Assert.That(BattleEndView.UsesBackdrop(open: true, closing: false, warm: true, classic: false,
                overlayBlocking: false, suppressed: true, hasCapture: true, staged: false), Is.False,
                "suppressed switch keeps the gradient baseline");
            Assert.That(BattleEndView.UsesBackdrop(open: false, closing: false, warm: true, classic: false,
                overlayBlocking: false, suppressed: false, hasCapture: true, staged: false), Is.False);
        }

        [Test]
        public void UnsupportedHardwareResolvesGlassToBlurAndMatchesFadeTiming()
        {
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Glass, glassSupported: false), Is.EqualTo(MenuBackground.Blur));
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Blur, glassSupported: false), Is.EqualTo(MenuBackground.Blur));
            Assert.That(PcMenuBackdrop.Resolve(MenuBackground.Dim, glassSupported: false), Is.EqualTo(MenuBackground.Dim));
            Assert.That(PcMenuBackdrop.FadeSeconds, Is.EqualTo(0.2f));

            float fade = 0f;
            int frames = 0;
            while (fade < 1f && frames < 1000) { fade = PcMenuBackdrop.Step(fade, 1f, 1f / 60f); frames++; }
            Assert.That(frames / 60f, Is.EqualTo(0.2f).Within(1.01f / 60f));
            frames = 0;
            while (fade > 0f && frames < 1000) { fade = PcMenuBackdrop.Step(fade, 0f, 1f / 60f); frames++; }
            Assert.That(frames / 60f, Is.EqualTo(0.2f).Within(1.01f / 60f));
        }

        [Test]
        public void BackdropLayerSitsBehindBattleResultsPanelAndHandoverCutsGlass()
        {
            var root = new VisualElement();
            var safe = FFXU.Runtime.UI.Battle.BattleLayout.Container(root);
            var layer = new VisualElement { name = "battle-results-backdrop" };
            root.Insert(root.IndexOf(safe), layer);
            var results = new PcMenuBackdrop(layer);
            var esc = new PcMenuBackdrop(new VisualElement());
            try
            {
                Assert.That(root.IndexOf(results.Still), Is.LessThan(root.IndexOf(layer)),
                    "the backdrop still sits behind the dimmer layer");
                Assert.That(root.IndexOf(layer), Is.LessThan(root.IndexOf(safe)),
                    "the dimmer layer sits behind battle-safe so the results panel and text stay sharp on top");

                results.EaseOutForTest(0.75f);
                esc.Start();
                Assert.That(results.GlassFade, Is.EqualTo(0f), "opening Settings over results cuts its glass");
                esc.Stop();
            }
            finally
            {
                results.Dispose();
                esc.Dispose();
            }
        }
    }
}
