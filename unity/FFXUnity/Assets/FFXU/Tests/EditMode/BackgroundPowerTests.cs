using NUnit.Framework;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class BackgroundPowerTests
    {
        private static readonly FramePace Player = new FramePace(90, 0, 1);

        [Test]
        public void FocusedKeepsThePlayersPace()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, Player), Is.EqualTo(Player));
            var vsync = new FramePace(-1, 1, 1);
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, vsync), Is.EqualTo(vsync));
        }

        [Test]
        public void FullSpeedNeverChangesAnything()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, false, Player), Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, false, Player), Is.EqualTo(Player));
        }

        [Test]
        public void UnfocusedCapsAtThirtyWithoutVSync()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player), Is.EqualTo(new FramePace(30, 0, 1)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(-1, 1, 1)), Is.EqualTo(new FramePace(30, 0, 1)));
            // a lower limit of the player's own stays
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(30, 0, 1)).TargetFrameRate, Is.EqualTo(30));
        }

        [Test]
        public void HiddenRunsAtTenHertzAndDrawsOncePerSecond()
        {
            var hidden = BackgroundPolicy.Plan(WindowState.Hidden, true, Player);
            Assert.That(hidden, Is.EqualTo(new FramePace(10, 0, 10)));
            var movie = BackgroundPolicy.Plan(WindowState.Hidden, true, Player, movie: true);
            Assert.That(movie.TargetFrameRate, Is.EqualTo(30));
            Assert.That((double)movie.TargetFrameRate / movie.RenderInterval, Is.EqualTo(1));
        }

        [Test]
        public void HiddenWinsUnlessThereIsFreshEvidenceOfAReturn()
        {
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Hidden, 0, double.PositiveInfinity), Is.EqualTo(WindowState.Hidden));
            // minimized without Unity ever reporting the focus lost (focus events aren't trusted on KDE): still hidden
            Assert.That(BackgroundPolicy.Classify(true, WindowProbe.Hidden, 0, double.PositiveInfinity, 30), Is.EqualTo(WindowState.Hidden));
            // a fresh "focus gained" or key restores at once, ahead of a window-system reading up to 100 ms old
            Assert.That(BackgroundPolicy.Classify(true, WindowProbe.Hidden, 0, double.PositiveInfinity, 0.05), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Hidden, 10, 0.1), Is.EqualTo(WindowState.Focused));
        }

        [Test]
        public void AFocusFlapDoesNotThrottle()
        {
            // a KDE "focus lost" with the window still active, or lost only for a moment, stays focused
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Active, 10, double.PositiveInfinity), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Unknown, 0.2, double.PositiveInfinity), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Unknown, 0.6, double.PositiveInfinity), Is.EqualTo(WindowState.Unfocused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Inactive, 0.6, double.PositiveInfinity), Is.EqualTo(WindowState.Unfocused));
            // keys still arriving (build 033's lost focus) keep it focused
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Inactive, 5, 1), Is.EqualTo(WindowState.Focused));
        }

        [TestCase("full", true)]
        [TestCase("Full", true)]
        [TestCase("save", false)]
        [TestCase("save-power", false)]
        [TestCase("fast", null)]
        [TestCase(null, null)]
        public void TheCommandLineIsParsed(string value, bool? fullSpeed)
        {
            Assert.That(BackgroundPolicy.ParseFullSpeed(value), Is.EqualTo(fullSpeed));
        }

        [Test]
        public void SelfChecksAndAssumedFocusDoNotThrottleUnlessAsked()
        {
            Assert.That(BackgroundPolicy.Allowed(false, false, false, false, false), Is.True);
            Assert.That(BackgroundPolicy.Allowed(false, false, true, false, false), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, false, false, true, false), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, false, true, true, true), Is.True);
            Assert.That(BackgroundPolicy.Allowed(true, false, false, false, true), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, true, false, false, true), Is.False);
        }

        [TestCase("--look-bench=8", true)]
        [TestCase("--look-test=glass", true)]
        [TestCase("--map-bench=out.json", true)]
        [TestCase("--map-shots=DIR", true)]
        [TestCase("--screen-bench=out.json", true)]
        [TestCase("--fx-sandbox", true)]
        [TestCase("--selftest-background", true)]
        [TestCase("--bench=7", true)]
        [TestCase("--camera-cost=8", true)]
        [TestCase("--devsave=7", false)]
        [TestCase("--frame-limit=90", false)]
        public void BenchesAndPictureChecksCountAsCheckRuns(string arg, bool check)
        {
            Assert.That(BackgroundPolicy.IsCheckRun(new[] { "FFXUnity.x86_64", arg }), Is.EqualTo(check));
        }

        [Test]
        public void TheGamesPictureWorkStopsOnlyWhileHiddenWithSavePower()
        {
            // lane B69: ffxu_set_hidden follows the window, minimized only, and never under Full speed
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, true), Is.True);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, false), Is.False);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Unfocused, true), Is.False);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Focused, true), Is.False);
        }

        [Test]
        public void AMinimizedSaveKeepsTheLastDrawnFieldPicture()
        {
            // shown: only the frame just before is good
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(99, 100, 50, false), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(95, 100, 50, false), Is.False);
            // minimized (one frame in 10 drawn): the last drawn picture of this stretch of field play, up to two pictures old
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(91, 100, 50, true), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(100 - FFXU.Runtime.Saves.SaveThumbnail.HiddenHold, 100, 50, true), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(99 - FFXU.Runtime.Saves.SaveThumbnail.HiddenHold, 100, 50, true), Is.False);
            // a picture from before this stretch of field play (another room, a menu) is never used
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(91, 100, 95, true), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(-2, 1, int.MinValue, true), Is.False);
        }

        [Test]
        public void AMinimizedThumbnailNeverCrossesARoomChangeOrLoad()
        {
            var stamp = new FFXU.Runtime.Saves.SaveThumbnail.SceneStamp(0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 500);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 500, false), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.True);
            // another room (map, level, or event changed)
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x47, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil02/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0200", 560, false), Is.False);
            // a save load into the same room resets EventFrame (or changes story/entrance)
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 12, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 110, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 1, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            // loading or map change in progress, or no valid stamp
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, true), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(default, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
        }

        [Test]
        public void TheSettingDefaultsToSavePowerAndTheCommandLineWins()
        {
            var settings = new UserSettings();
            Assert.That(settings.BackgroundFullSpeed, Is.False);
            Assert.That(settings.WithOverrides(a => a == "background" ? "full" : null, _ => false).BackgroundFullSpeed, Is.True);
            settings.BackgroundFullSpeed = true;
            Assert.That(settings.WithOverrides(a => a == "background" ? "save" : null, _ => false).BackgroundFullSpeed, Is.False);
            Assert.That(settings.WithOverrides(_ => null, _ => false).BackgroundFullSpeed, Is.True);
        }
    }
}
