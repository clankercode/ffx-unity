// FFXU (lane B588, showcase-clips): the showcase capture's rules. A clip of S seconds is S x 60 frames; its WAV lasts
// exactly as long as those frames whatever the recording gave; the overlays a frame must never show are hidden; a
// normal launch never records; a showcase run counts as a self-ending check (no FPS counter, measured); the camera's
// path passes its keys and eases to a stop; the timeline of actions reads in time order.
#nullable enable
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI.Battle.Overdrive;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class ShowcaseClipTests
    {
        [TestCase(10.0, 600)]
        [TestCase(6.0, 360)]
        [TestCase(20.0, 1200)]
        [TestCase(7.5, 450)]
        [TestCase(0.001, 1)]
        public void AClipOfSSecondsIsSTimesSixtyFrames(double seconds, int frames) =>
            Assert.That(ShowcaseMath.FrameCount(seconds), Is.EqualTo(frames));

        [TestCase(600, 48000, 480000L)]
        [TestCase(600, 44100, 441000L)]
        [TestCase(361, 48000, 288800L)]
        public void TheAudioLastsAsLongAsTheFrames(int frames, int rate, long audioFrames)
        {
            Assert.That(ShowcaseMath.AudioFramesFor(frames, rate), Is.EqualTo(audioFrames));
            // the length the WAV says, in seconds, is the frames' length to a sample
            Assert.That(audioFrames / (double)rate, Is.EqualTo(frames / 60.0).Within(1.0 / rate));
        }

        [Test]
        public void TheWavIsCutOrPaddedToTheFramesLength()
        {
            long want = ShowcaseMath.AudioFramesFor(600, 48000);
            foreach (int got in new[] { 0, 1000, 480000, 480000 + 4800, 2 * 48000 * 12 })
            {
                var recorded = new float[got * 2];
                for (int i = 0; i < recorded.Length; i++) recorded[i] = 0.5f;
                var fitted = ShowcaseMath.Fit(recorded, 2, want);
                Assert.That(fitted.Length, Is.EqualTo(want * 2), "recorded " + got);
                using var stream = new MemoryStream();
                ShowcaseMath.WriteWav(stream, fitted, 2, 48000);
                Assert.That(stream.Length, Is.EqualTo(ShowcaseMath.WavBytes(want, 2)), "recorded " + got);
                var bytes = stream.ToArray();
                Assert.That(System.Text.Encoding.ASCII.GetString(bytes, 0, 4), Is.EqualTo("RIFF"));
                Assert.That(BitConverter.ToInt32(bytes, 4), Is.EqualTo(bytes.Length - 8), "RIFF size");
                Assert.That(BitConverter.ToInt16(bytes, 22), Is.EqualTo(2), "channels");
                Assert.That(BitConverter.ToInt32(bytes, 24), Is.EqualTo(48000), "rate");
                Assert.That(BitConverter.ToInt32(bytes, 40), Is.EqualTo(want * 4), "data size");
                // what was recorded comes first; silence after it
                if (got > 0) Assert.That(BitConverter.ToInt16(bytes, 44), Is.EqualTo((short)Math.Round(0.5 * 32767)));
                if (got < want) Assert.That(BitConverter.ToInt16(bytes, bytes.Length - 2), Is.EqualTo(0));
            }
        }

        [Test]
        public void SamplesAreClampedNotWrapped()
        {
            using var stream = new MemoryStream();
            ShowcaseMath.WriteWav(stream, new[] { 2f, -2f, 1f, -1f }, 2, 48000);
            var b = stream.ToArray();
            Assert.That(BitConverter.ToInt16(b, 44), Is.EqualTo(32767));
            Assert.That(BitConverter.ToInt16(b, 46), Is.EqualTo(-32767));
            Assert.That(BitConverter.ToInt16(b, 48), Is.EqualTo(32767));
            Assert.That(BitConverter.ToInt16(b, 50), Is.EqualTo(-32767));
        }

        [Test]
        public void TheNoticeLayerIsHidden()
        {
            // the notice layer holds the save notice, the F7 look toast, the free camera's toast and the mod toast
            var root = new VisualElement();
            var layer = new VisualElement { name = "save-notice-safe" };
            var toast = new Label("Look: Classic");
            layer.Add(toast);
            root.Add(layer);
            var other = new VisualElement { name = "battle-hud" };
            root.Add(other);
            Assert.That(ShowcaseMath.HideOverlays(root), Is.EqualTo(1));
            Assert.That(layer.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(other.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "only the notice layer is hidden");
            Assert.That(ShowcaseMath.HideOverlays(null), Is.EqualTo(0));
        }

        [Test]
        public void TheNoticeLayerNameIsTheUisOwn()
        {
            // the name the capture hides must be the one Ui gives its notice layer
            string ui = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "Ui.cs"));
            foreach (string name in ShowcaseMath.HiddenOverlayNames)
                Assert.That(ui, Does.Contain("\"" + name + "\""), name);
        }

        [Test]
        public void BoostersReadAndTapUntilTheGameHoldsThem()
        {
            Assert.That(ShowcaseMath.ParseBoost(null), Is.EqualTo(ShowcaseMath.Boost.None));
            Assert.That(ShowcaseMath.ParseBoost("noenc"), Is.EqualTo(ShowcaseMath.Boost.NoEncounters));
            Assert.That(ShowcaseMath.ParseBoost(" super , NOENC"), Is.EqualTo(ShowcaseMath.Boost.NoEncounters | ShowcaseMath.Boost.Supercharge));
            Assert.That(ShowcaseMath.ParseBoost("noenc,fast"), Is.Null, "an unknown word fails the clip, not ignored");
            var both = ShowcaseMath.Boost.NoEncounters | ShowcaseMath.Boost.Supercharge;
            Assert.That(ShowcaseMath.BoostKey(both, encounters: 1, supercharge: false), Is.EqualTo(0x3d), "F3 cycles encounters first");
            Assert.That(ShowcaseMath.BoostKey(both, encounters: 2, supercharge: false), Is.EqualTo(0x3d), "frequent is not none");
            Assert.That(ShowcaseMath.BoostKey(both, encounters: 0, supercharge: false), Is.EqualTo(0x3c), "then F2");
            Assert.That(ShowcaseMath.BoostKey(both, encounters: 0, supercharge: true), Is.EqualTo(0));
            Assert.That(ShowcaseMath.BoostKey(ShowcaseMath.Boost.Supercharge, encounters: 1, supercharge: true), Is.EqualTo(0), "encounters left alone");
            Assert.That(ShowcaseMath.BoostKey(ShowcaseMath.Boost.None, encounters: 2, supercharge: false), Is.EqualTo(0));
        }

        [Test]
        public void ANormalLaunchNeverRecords()
        {
            var normal = new[] { "FFXUnity", "--devsave=7" };
            Assert.That(ShowcaseClip.WantedFor(normal, dev: true), Is.False);
            var showcase = new[] { "FFXUnity", "--devsave=7", "--selftest-showcase=/tmp/x" };
            Assert.That(ShowcaseClip.WantedFor(showcase, dev: true), Is.True);
            Assert.That(ShowcaseClip.WantedFor(showcase, dev: false), Is.False, "never in a player's build");
            Assert.That(ShowcaseClip.WantedFor(new[] { "FFXUnity", "--selftest-showcase=" }, dev: true), Is.False, "an empty folder records nothing");
        }

        [Test]
        public void AShowcaseRunIsASelfEndingCheck()
        {
            // the FPS counter and the dev overlays stay off; the run's rates are measured
            var args = new[] { "FFXUnity", "--devsave=7", "--selftest-showcase=/tmp/x" };
            Assert.That(FpsHud.IsAutomated(args), Is.True, "no FPS counter");
            Assert.That(FpsHud.InitialVisibility(true, args), Is.False);
            Assert.That(SelfTestRates.IsCheckRun(args), Is.True);
        }

        [Test]
        public void ClipsAtShowcaseQualityNameTheirFrames()
        {
            Assert.That(FrameClip.FileName(0, png: false), Is.EqualTo("0000.jpg"));
            Assert.That(FrameClip.FileName(1199, png: true), Is.EqualTo("1199.png"));
            Assert.That(FrameClip.FileName(12345, png: false), Is.EqualTo("12345.jpg"));
        }

        [Test]
        public void APathPassesEveryKeyAndHoldsAtBothEnds()
        {
            var keys = ShowcaseMath.ParsePath("0,0,1,-10,0,1,0;4,10,2,-10,10,1,0;8,10,3,0,10,1,10,40");
            Assert.That(keys, Is.Not.Null);
            Assert.That(keys!.Count, Is.EqualTo(3));
            foreach (var k in keys)
            {
                var at = ShowcaseMath.Sample(keys, k.Time, ease: false, clipSeconds: 8);
                Assert.That(Vector3.Distance(at.Eye, k.Eye), Is.LessThan(1e-4f), "key at " + k.Time);
                Assert.That(Vector3.Distance(at.Target, k.Target), Is.LessThan(1e-4f), "key at " + k.Time);
            }
            Assert.That(ShowcaseMath.Sample(keys, -1, false, 8).Eye, Is.EqualTo(keys[0].Eye));
            Assert.That(ShowcaseMath.Sample(keys, 99, false, 8).Eye, Is.EqualTo(keys[2].Eye));
            Assert.That(keys[2].Fov, Is.EqualTo(40));
        }

        [Test]
        public void AnEasedPathStartsAndEndsStill()
        {
            var keys = ShowcaseMath.ParsePath("0,0,0,0,0,0,1;10,10,0,0,10,0,1")!;
            float step(float t) => Vector3.Distance(ShowcaseMath.Sample(keys, t + 1f / 60, true, 10).Eye, ShowcaseMath.Sample(keys, t, true, 10).Eye);
            float start = step(0), middle = step(5), end = step(10 - 1f / 60);
            Assert.That(start, Is.LessThan(middle * 0.01f));
            Assert.That(end, Is.LessThan(middle * 0.01f));
            Assert.That(Vector3.Distance(ShowcaseMath.Sample(keys, 10, true, 10).Eye, keys[1].Eye), Is.LessThan(1e-4f));
        }

        [Test]
        public void APathThatDoesNotReadIsRefused()
        {
            Assert.That(ShowcaseMath.ParsePath(null), Is.Null);
            Assert.That(ShowcaseMath.ParsePath("0,1,2"), Is.Null);
            Assert.That(ShowcaseMath.ParsePath("1,0,0,0,0,0,1;0,0,0,0,0,0,1"), Is.Null, "times go backwards");
            Assert.That(ShowcaseMath.ParsePath("0,a,0,0,0,0,1"), Is.Null);
        }

        [Test]
        public void AnOrbitKeepsItsRadiusAndLooksAtTheCentre()
        {
            var o = ShowcaseMath.ParseOrbit("6,2,0,90,1")!.Value;
            var centre = new Vector3(3, 1, -2);
            for (float s = 0; s <= 1; s += 0.125f)
            {
                var (eye, target) = ShowcaseMath.OrbitAt(o, centre, s);
                var flat = new Vector2(eye.x - centre.x, eye.z - centre.z);
                Assert.That(flat.magnitude, Is.EqualTo(6).Within(1e-4f));
                Assert.That(eye.y - centre.y, Is.EqualTo(2).Within(1e-4f));
                Assert.That(target, Is.EqualTo(centre + Vector3.up));
            }
            // yaw 0 looks along +z: the eye is south of the centre
            var (e0, _) = ShowcaseMath.OrbitAt(o, centre, 0);
            Assert.That(e0.z, Is.LessThan(centre.z));
            Assert.That(ShowcaseMath.ParseOrbit("-1,1,0,90"), Is.Null, "a radius below 0");
            Assert.That(ShowcaseMath.ParseOrbit("6,1,0"), Is.Null, "three numbers");
        }

        [Test]
        public void AnOrbitWithoutARadiusTakesItFromTheRoomsScale()
        {
            // auto and 0 both read as "no radius given"
            var auto = ShowcaseMath.ParseOrbit(" auto ,60,0,90,20")!.Value;
            Assert.That(auto.Radius, Is.EqualTo(0));
            Assert.That(auto.Height, Is.EqualTo(60));
            Assert.That(auto.LookUp, Is.EqualTo(20));
            Assert.That(ShowcaseMath.ParseOrbit("AUTO,1,0,90")!.Value.Radius, Is.EqualTo(0));
            Assert.That(ShowcaseMath.ParseOrbit("0,1,0,90")!.Value.Radius, Is.EqualTo(0));
            Assert.That(ShowcaseMath.ParseOrbit("autox,1,0,90"), Is.Null);

            // the room's scale is the game camera's level distance from the leader (the Gagazet trail: ~157 units)
            var camera = new Vector3(-1163.62f, 451.75f, 317.40f);
            var leader = new Vector3(-1224.37f, 517.37f, 172.89f);
            float scale = ShowcaseMath.RoomScale(camera, leader);
            Assert.That(scale, Is.EqualTo(156.76f).Within(0.05f));

            // no radius: 1.2-1.5x the room's scale; everything else kept
            var sized = ShowcaseMath.OrbitRadiusFor(auto, scale)!.Value;
            Assert.That(sized.Radius, Is.InRange(1.2f * scale, 1.5f * scale));
            Assert.That(sized.Radius, Is.EqualTo(ShowcaseMath.AutoOrbitScale * scale).Within(1e-3f));
            Assert.That((sized.Height, sized.Yaw0, sized.Yaw1, sized.LookUp), Is.EqualTo((60f, 0f, 90f, 20f)));

            // a given radius always wins, even where the room's scale is unknown
            var given = ShowcaseMath.ParseOrbit("40,14,-30,50,9")!.Value;
            Assert.That(ShowcaseMath.OrbitRadiusFor(given, scale)!.Value.Radius, Is.EqualTo(40));
            Assert.That(ShowcaseMath.OrbitRadiusFor(given, float.NaN)!.Value.Radius, Is.EqualTo(40));

            // no radius and no scale (no game camera, or the camera on the leader): the clip fails rather than guess
            Assert.That(ShowcaseMath.OrbitRadiusFor(auto, float.NaN), Is.Null);
            Assert.That(ShowcaseMath.OrbitRadiusFor(auto, 0.2f), Is.Null);
        }

        [Test]
        public void TheClipLogsTheRoomsScaleAndSizesAnAutoOrbitBeforePlacingTheCamera()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/SelfTests/ShowcaseClip.cs"));
            int log = src.IndexOf("room scale: game camera", StringComparison.Ordinal);
            int size = src.IndexOf("ShowcaseMath.OrbitRadiusFor(", StringComparison.Ordinal);
            int place = src.IndexOf("Place(modes, path, orbit", StringComparison.Ordinal);
            Assert.That(log, Is.GreaterThan(0), "the room's scale is logged");
            Assert.That(size, Is.GreaterThan(log), "an auto orbit is sized from it");
            Assert.That(place, Is.GreaterThan(size), "before the camera is first placed");
        }

        [Test]
        public void AClipZoomReadsAndStaysInsideTheOperationsRowLimits()
        {
            Assert.That(ShowcaseMath.ParseZoom("0.7"), Is.EqualTo(0.7f).Within(1e-6f));
            Assert.That(ShowcaseMath.ParseZoom(" 2 "), Is.EqualTo(2f));
            Assert.That(ShowcaseMath.ParseZoom("0.1"), Is.EqualTo(ThirdPersonView.MinZoom), "clamped up");
            Assert.That(ShowcaseMath.ParseZoom("50"), Is.EqualTo(ThirdPersonView.MaxZoom), "clamped down");
            foreach (var bad in new[] { null, "", "x", "0", "-1", "NaN", "Infinity" })
                Assert.That(ShowcaseMath.ParseZoom(bad), Is.Null, bad ?? "null");
        }

        [Test]
        public void APushGlidesAlongTheCamerasOwnAxes()
        {
            var p = ShowcaseMath.ParsePush("4,1,0,0")!.Value;
            var (start, f0) = ShowcaseMath.PushAt(p, Vector3.zero, Vector3.right, 0);
            var (end, f1) = ShowcaseMath.PushAt(p, Vector3.zero, Vector3.right, 1);
            Assert.That(start, Is.EqualTo(Vector3.zero));
            Assert.That(Vector3.Distance(end, new Vector3(4, 1, 0)), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(f1, Vector3.right), Is.LessThan(1e-4f));
            var turn = ShowcaseMath.ParsePush("0,0,0,90")!.Value;
            var (_, turned) = ShowcaseMath.PushAt(turn, Vector3.zero, Vector3.forward, 1);
            Assert.That(Vector3.Distance(turned, Vector3.right), Is.LessThan(1e-4f), "90 degrees right of +z is +x");
        }

        [Test]
        public void TheTimelineReadsInTimeOrder()
        {
            var list = ShowcaseMath.ParseTimeline("5:look=classic; 2:speed=2;2:key=F7;0.5:Cam=free")!;
            Assert.That(list.Count, Is.EqualTo(4));
            Assert.That(list[0].Seconds, Is.EqualTo(0.5f));
            Assert.That(list[0].Name, Is.EqualTo("cam"));
            Assert.That(list[1].Name, Is.EqualTo("speed"), "two at one time keep their order");
            Assert.That(list[2].Name, Is.EqualTo("key"));
            Assert.That(list[2].Value, Is.EqualTo("F7"));
            Assert.That(list[3].Value, Is.EqualTo("classic"));
            Assert.That(ShowcaseMath.ParseTimeline(null)!.Count, Is.EqualTo(0));
            Assert.That(ShowcaseMath.ParseTimeline("x:look=classic"), Is.Null);
            Assert.That(ShowcaseMath.ParseTimeline("look=classic"), Is.Null);
        }
    
        [Test]
        public void LockstepStepsThirtyUpdatesASecondAtOneTimes()
        {
            // 60 video frames a second, 30 game updates: one update every other frame, the frame between half way
            Assert.That(ShowcaseMath.UpdatesBy(0, 1), Is.EqualTo(0));
            Assert.That(ShowcaseMath.UpdatesBy(1, 1), Is.EqualTo(1));
            Assert.That(ShowcaseMath.AlphaAt(1, 1), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(ShowcaseMath.UpdatesBy(2, 1), Is.EqualTo(1));
            Assert.That(ShowcaseMath.AlphaAt(2, 1), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(ShowcaseMath.UpdatesBy(3, 1), Is.EqualTo(2));
            Assert.That(ShowcaseMath.UpdatesBy(720, 1), Is.EqualTo(360), "12 s of clip is 360 updates");
        }

        [TestCase(1.0)]
        [TestCase(2.0)]
        [TestCase(0.5)]
        [TestCase(1.5)]
        [TestCase(4.0)]
        public void LockstepMovesTheDrawnMomentEvenlyEveryFrame(double speed)
        {
            // the moment drawn (updates before the newest + alpha) moves the same amount each frame: no judder
            double step = 30 * speed / 60, owed = 0;
            for (int f = 1; f <= 600; f++)
            {
                owed += ShowcaseMath.UpdatesPerFrame(speed);
                long n = ShowcaseMath.UpdatesFor(owed);
                double drawn = n - 1 + ShowcaseMath.AlphaFor(owed);
                Assert.That(drawn, Is.EqualTo(f * step).Within(1e-4), $"frame {f} at x{speed}");
                Assert.That(n, Is.EqualTo(ShowcaseMath.UpdatesBy(f, speed)), "the running sum and the closed form agree");
                Assert.That(n, Is.GreaterThanOrEqualTo(owed - 1e-6), "the newest update is at or past the moment drawn");
            }
            Assert.That(ShowcaseMath.UpdatesBy(600, speed), Is.EqualTo((long)Math.Round(300 * speed)), "10 s of clip");
        }

        [Test]
        public void NFramesMoveTheGameNOverSixtySecondsWithinOneUpdate()
        {
            // shot 01's first take (real-time clock written at ~20 fps): 720 frames moved the game 1,095 updates
            Assert.That(ShowcaseMath.PaceHolds(720, 1095, 1), Is.False, "the real-time take ran 3x fast");
            // lockstep at 1x: 720 frames = 12 s = 360 updates (719 intervals of half an update, rounded up)
            Assert.That(ShowcaseMath.PaceHolds(720, 360, 1), Is.True);
            Assert.That(ShowcaseMath.PaceHolds(720, 359, 1), Is.True, "within one update");
            Assert.That(ShowcaseMath.PaceHolds(720, 358, 1), Is.False);
            Assert.That(ShowcaseMath.PaceHolds(720, 362, 1), Is.False);
            // what the lockstep loop itself steps lands inside the rule at every speed
            foreach (double speed in new[] { 0.5, 1, 1.5, 2, 4 })
            {
                double owed = 0; long stepped = 0;
                for (int f = 1; f < 720; f++) { owed += ShowcaseMath.UpdatesPerFrame(speed); stepped = ShowcaseMath.UpdatesFor(owed); }
                Assert.That(ShowcaseMath.PaceHolds(720, stepped, speed), Is.True, $"x{speed}");
            }
        }

        [Test]
        public void AClipWhoseSpeedChangesIsJudgedOnWhatEachFrameOwed()
        {
            // shot 18: 900 frames, x1 to 5 s, x2 to 10 s, x4 after; the loop owed and ran 1,048 updates
            double owed = 0; long stepped = 0;
            for (int f = 1; f < 900; f++)
            {
                double speed = f < 300 ? 1 : f < 600 ? 2 : 4;
                owed += ShowcaseMath.UpdatesPerFrame(speed); stepped = ShowcaseMath.UpdatesFor(owed);
            }
            Assert.That(stepped, Is.InRange(1046, 1050));
            Assert.That(ShowcaseMath.PaceHolds(900, stepped, 4), Is.False, "the one-speed rule reads x4 throughout");
            Assert.That(ShowcaseMath.PaceHoldsOwed(900, stepped, owed), Is.True);
            Assert.That(ShowcaseMath.PaceHoldsOwed(900, stepped - 2, owed), Is.False, "two updates short");
            Assert.That(ShowcaseMath.PaceHoldsOwed(900, stepped + 2, owed), Is.False, "two updates over");
            Assert.That(ShowcaseMath.PaceHoldsOwed(0, 0, 0), Is.False, "no frames");
        }

        [Test]
        public void TheBoosterBadgeIsHiddenOnlyWhileAClipRuns()
        {
            // the boosters a clip turns on (no encounters, supercharge) are a capture aid: their badge is never in frame
            string clip = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests", "ShowcaseClip.cs"));
            string view = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "BoosterView.cs"));
            Assert.That(clip, Does.Contain("UI.BoosterView.ShowcaseHide = true"));
            Assert.That(System.Text.RegularExpressions.Regex.Matches(clip, @"UI\.BoosterView\.ShowcaseHide = false").Count,
                Is.EqualTo(2), "cleared at the clip's end and in Finish");
            Assert.That(view, Does.Contain("!ShowcaseHide"));
        }

        [Test]
        public void ASpeedThatIsNotAPositiveNumberIsOneTimes()
        {
            Assert.That(ShowcaseMath.UpdatesPerFrame(0), Is.EqualTo(0.5));
            Assert.That(ShowcaseMath.UpdatesPerFrame(-2), Is.EqualTo(0.5));
            Assert.That(ShowcaseMath.UpdatesPerFrame(double.NaN), Is.EqualTo(0.5));
            Assert.That(ShowcaseMath.UpdatesPerFrame(double.PositiveInfinity), Is.EqualTo(0.5));
        }

        [Test]
        public void TheClipsAlphaWinsOverTheRealClockAndClears()
        {
            try
            {
                GameStateView.ClipAlpha = 0.25f;
                Assert.That(GameStateView.ClipAlpha, Is.EqualTo(0.25f));
            }
            finally { GameStateView.ClipAlpha = null; }
            Assert.That(GameStateView.ClipAlpha, Is.Null, "a normal run draws on the real clock");
        }

        // Lane B588: the lockstep pull of the game's mix (route A): each frame takes its own share, the queue's lead is
        // dropped so update k's block starts on update k's frame, and only a 1x moving clip pulls
        [TestCase(48000)]
        [TestCase(44100)]
        public void EachFramesPullSumsToTheClipsAudio(int rate)
        {
            long sum = 0;
            for (int f = 0; f < 721; f++)
            {
                int n = ShowcaseMath.AudioFramesOfFrame(f, rate);
                Assert.That(n, Is.InRange(rate / 60, rate / 60 + 1), "frame " + f);
                sum += n;
            }
            Assert.That(sum, Is.EqualTo(ShowcaseMath.AudioFramesFor(721, rate)));
            if (rate == 48000) Assert.That(ShowcaseMath.AudioFramesOfFrame(0, rate), Is.EqualTo(800));
        }

        [TestCase(4800L, 3200L)]
        [TestCase(6399L, 4799L)]
        [TestCase(1600L, 0L)]
        [TestCase(0L, 0L)]
        public void ThePullDropsTheQueueLessOneUpdate(long queued, long drop) =>
            Assert.That(ShowcaseMath.PulledLead(queued, 48000), Is.EqualTo(drop));

        [Test]
        public void UpdateKsBlockStartsOnUpdateKsFrame()
        {
            // the queue holds Q frames at the start; block k (mixed after update k) starts at pulled frame Q + (k-1) x 1600
            const long q = 4800;
            long drop = ShowcaseMath.PulledLead(q, 48000);
            for (int k = 1; k <= 10; k++)
            {
                long blockStart = q + (k - 1) * 1600 - drop;
                int frameShown = (int)ShowcaseMath.FrameCount(k / 30.0); // update k drawn whole at k / 30 s
                Assert.That(blockStart, Is.EqualTo(ShowcaseMath.AudioFramesFor(frameShown, 48000)), "update " + k);
            }
        }

        [Test]
        public void OnlyAMovingOneTimesClipPullsInStep()
        {
            Assert.That(ShowcaseMath.PullsInStep(1, false, false, false), Is.True);
            Assert.That(ShowcaseMath.PullsInStep(2, false, false, false), Is.False, "the stretch reads the wall clock");
            Assert.That(ShowcaseMath.PullsInStep(0.5, false, false, false), Is.False);
            Assert.That(ShowcaseMath.PullsInStep(1, true, false, false), Is.False, "a still world");
            Assert.That(ShowcaseMath.PullsInStep(1, false, true, false), Is.False, "a speed change mid-clip");
            Assert.That(ShowcaseMath.PullsInStep(1, false, false, true), Is.False, "--showcase-audio-take");
        }

        [Test]
        public void ThePulledAudioSkipsTheLeadAndPads()
        {
            var pulled = new float[20];
            for (int i = 0; i < pulled.Length; i++) pulled[i] = i;
            var fitted = ShowcaseMath.FitFrom(pulled, 2, 3, 5);
            Assert.That(fitted, Is.EqualTo(new float[] { 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }));
            var padded = ShowcaseMath.FitFrom(pulled, 2, 8, 4);
            Assert.That(padded, Is.EqualTo(new float[] { 16, 17, 18, 19, 0, 0, 0, 0 }));
            Assert.That(ShowcaseMath.FitFrom(pulled, 2, 50, 2), Is.EqualTo(new float[4]));
        }

        // Lane B588 (lead): the free camera gives the stick back only to a showcase clip; a player's free camera keeps
        // all input (B497/B520/B528)
        [Test]
        public void TheFreeCameraPassesTheStickOnlyInAShowcaseClip()
        {
            Assert.That(ShowcaseMath.FreeCamPassesStick(true, true, true), Is.True);
            Assert.That(ShowcaseMath.FreeCamPassesStick(false, true, true), Is.False, "a normal launch: the camera keeps input");
            Assert.That(ShowcaseMath.FreeCamPassesStick(true, false, true), Is.False, "an unscripted camera reads the keys");
            Assert.That(ShowcaseMath.FreeCamPassesStick(true, true, false), Is.False, "no walk asked");
            // a normal launch never even creates the clip, so nothing can lift the hold
            Assert.That(ShowcaseClip.WantedFor(new[] { "FFXUnity" }, dev: true), Is.False);
            Assert.That(ShowcaseClip.WantedFor(new[] { "FFXUnity", "--selftest-showcase=x" }, dev: false), Is.False);
            Assert.That(ShowcaseClip.WantedFor(new[] { "FFXUnity", "--selftest-showcase=x" }, dev: true), Is.True);
            // and the player's free camera holds every input in the field (the hold the clip lifts)
            Assert.That(FFXU.Runtime.Cameras.CameraModes.HoldsInput(FFXU.Runtime.Cameras.CameraMode.Free, false, false), Is.True);
        }

        [Test]
        public void ThePreClipWalkStopsByDistanceTimeOrARoomChange()
        {
            Assert.That(ShowcaseMath.WalkStops(5, ShowcaseMath.WalkMaxDefault, 0.5, 1.5, false), Is.False);
            Assert.That(ShowcaseMath.WalkStops(ShowcaseMath.WalkMaxDefault, ShowcaseMath.WalkMaxDefault, 0.5, 1.5, false), Is.True, "far enough");
            Assert.That(ShowcaseMath.WalkStops(5, ShowcaseMath.WalkMaxDefault, 1.5, 1.5, false), Is.True, "time up");
            Assert.That(ShowcaseMath.WalkStops(0, ShowcaseMath.WalkMaxDefault, 0, 1.5, true), Is.True, "an exit: stop at once");
            Assert.That(ShowcaseMath.WalkMaxDefault, Is.InRange(10f, 40f), "off the sphere, short of an exit");
        }

        [Test]
        public void AHeldStickLetsGoShortOfAnExitButWalksAwayFromOne()
        {
            // one exit line along z = 100 from x = -50 to 50 (a door across the path ahead)
            var exits = new[] { new FFXU.Runtime.RoomMap.MapExit(new Vector3(-50, 0, 100), new Vector3(50, 3, 100), new[] { 7 }) };
            Assert.That(ShowcaseMath.NearestExitXZ(exits, new Vector3(0, 40, 40)), Is.EqualTo(60f).Within(1e-4f), "along the floor, height ignored");
            Assert.That(ShowcaseMath.NearestExitXZ(exits, new Vector3(80, 0, 100)), Is.EqualTo(30f).Within(1e-4f), "past the line's end");
            Assert.That(ShowcaseMath.NearestExitXZ(Array.Empty<FFXU.Runtime.RoomMap.MapExit>(), Vector3.zero), Is.EqualTo(float.PositiveInfinity));
            // walking toward it from 60 away: free until within the margin, then let go
            float start = ShowcaseMath.NearestExitXZ(exits, new Vector3(0, 0, 40));
            Assert.That(ShowcaseMath.StickStopsBeforeExit(start, 40), Is.False);
            Assert.That(ShowcaseMath.StickStopsBeforeExit(start, ShowcaseMath.WalkExitMargin - 0.5f), Is.True, "inside the margin");
            // starting by the door (a save sphere often is) and walking away is not stopped; turning back toward it is
            Assert.That(ShowcaseMath.StickStopsBeforeExit(10, 12), Is.False, "walking away from a near exit");
            Assert.That(ShowcaseMath.StickStopsBeforeExit(10, 9), Is.True, "back toward it");
            Assert.That(ShowcaseMath.StickStopsBeforeExit(float.PositiveInfinity, float.PositiveInfinity), Is.False, "a room without exits");
            Assert.That(ShowcaseMath.WalkExitMargin, Is.EqualTo(FFXU.Modding.FieldLoopPlanner.ExitMargin), "the field loop's margin");
        }

        [Test]
        public void TheGameRunsOnlyAfterThreeUpdatesWithTheHoldsClear()
        {
            var r = new WarpWait.GameRunning();
            Assert.That(r.Step(false, 100), Is.False, "a hold is up");
            Assert.That(r.Step(true, 100), Is.False, "clear, but the game has not advanced");
            Assert.That(r.Step(true, 102), Is.False, "two updates are not enough");
            Assert.That(r.Step(false, 103), Is.False, "a hold coming back starts the count again");
            Assert.That(r.Step(true, 103), Is.False);
            Assert.That(r.Step(true, 105), Is.False);
            Assert.That(r.Step(true, 106), Is.True, "three updates with the holds clear");
            Assert.That(ShowcaseMath.WalkElapsed(0, 1.5 * ShowcaseMath.WalkWallCap, 1.5), Is.EqualTo(double.MaxValue),
                "the wall-clock cap is the constant the clip fails on");
        }

        // Review (B588): the game's update count goes back on a load (MapLayers, TickMeter); the count starts again
        // from there instead of waiting for the old count to come back (a walker then sat out the 20 s cap and failed)
        [Test]
        public void TheGameRunsCountsAgainAfterTheUpdatesGoBack()
        {
            var r = new WarpWait.GameRunning();
            Assert.That(r.Step(true, 5000), Is.False);
            Assert.That(r.Step(true, 5002), Is.False);
            Assert.That(r.Step(true, 40), Is.False, "a load: the updates went back");
            Assert.That(r.Step(true, 42), Is.False);
            Assert.That(r.Step(true, 43), Is.True, "three updates since the count went back");
        }

        [Test]
        public void ACappedWaitForTheGameToRunReportsItAndEveryWalkerStops()
        {
            // the cap calls back with the hold it saw (here: no game at all) and ends the wait at once
            string? why = null;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("warp-wait: the game did not run"));
            var wait = WarpWait.UntilGameRunning(null, w => why = w, 0);
            Assert.That(wait.MoveNext(), Is.False, "a capped wait ends instead of yielding on");
            Assert.That(why, Does.Contain("did not run").And.Contain("no game"), "the cap names what held the game");

            // every caller acts on the cap (fails the run) before it steers: no walk "as if the game ran"
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            int callers = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].Contains("WarpWait.UntilGameRunning(")) continue;
                    callers++;
                    Assert.That(i + 1 < lines.Length && System.Text.RegularExpressions.Regex.IsMatch(lines[i + 1], @"if \((held|capped) != null\)")
                        && (lines[i + 1].Contains("Finish(false") || lines[i + 1].Contains("_failures.Add") || lines[i + 1].Contains("Quit(1)")),
                        Is.True, $"{Path.GetFileName(file)}:{i + 1}: the line after UntilGameRunning must fail the run on the cap");
                }
            }
            Assert.That(callers, Is.GreaterThanOrEqualTo(3), "UnderwaterCensus, RoomShadowSelfTest and FarplaneProbe wait on it");
        }

        [Test]
        public void TheTurnRingIsHiddenButNotTheBubblesOrSparksOnItsTexture()
        {
            // follow-up (e): UV cells read from shot 11's fx-list (devsave 7, battle 67,0,0)
            const string atlas = "bat_eff/et_tex/tex/D3D11/15456_19_0_0_256_1024.dds.phyre";
            static Vector2[] Quad(float u0, float u1, float v0, float v1) =>
                new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u0, v1), new Vector2(u1, v1) };
            var ring4 = Quad(0.7539f, 0.8711f, 0.5010f, 0.5303f);
            var ring8 = new Vector2[8];
            Quad(0.1289f, 0.2500f, 0.5010f, 0.5303f).CopyTo(ring8, 0);
            Quad(0.2500f, 0.3711f, 0.5010f, 0.5303f).CopyTo(ring8, 4);
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, ring4, 0, 4), Is.True, "a 4-vertex ring piece");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, ring8, 0, 8), Is.True, "an 8-vertex ring piece");

            var bubble = Quad(0.6250f, 0.7500f, 0.4688f, 0.5000f);
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 1, bubble, 0, 4), Is.False, "a bubble (technique 1)");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, bubble, 0, 4), Is.False, "a bubble (technique 2) ends at v 0.500");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, Quad(0.5f, 0.625f, 0.7813f, 0.8125f), 0, 4), Is.False, "an attack spark");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 1, ring4, 0, 4), Is.False, "the ring's cell on technique 1");
            Assert.That(ShowcaseMath.IsTurnRing("btlmap/mtgz/12800_19_0_0_128_128.dds.phyre", 2, ring4, 0, 4), Is.False, "another texture");
            Assert.That(ShowcaseMath.IsTurnRing(null, 2, ring4, 0, 4), Is.False);

            var mixed = new Vector2[8];
            ring4.CopyTo(mixed, 0);
            bubble.CopyTo(mixed, 4);
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, mixed, 0, 8), Is.False, "a draw reaching outside the ring's row is not the ring");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, mixed, 0, 4), Is.True, "the draw's own vertices only");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, ring4, 2, 4), Is.False, "past the end");
            Assert.That(ShowcaseMath.IsTurnRing(atlas, 2, null, 0, 4), Is.False);

            // only a showcase clip sets the flag: a normal launch draws the ring
            Assert.That(FFXU.Runtime.Effects.EffectDrawView.HideTurnRing, Is.False);
            string clip = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests", "ShowcaseClip.cs"));
            Assert.That(System.Text.RegularExpressions.Regex.Matches(clip, @"HideTurnRing = false").Count, Is.GreaterThanOrEqualTo(2),
                "cleared when the clip restores its overlays and when it finishes");
            string draw = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Effects", "EffectDrawView.Rendering.cs"));
            Assert.That(draw, Does.Contain("HideTurnRing && ShowcaseMath.IsTurnRing("), "the draw loop asks the rule only under the flag");
        }

        [Test]
        public void TheWalkCountsGameTimeSoAHeldRoomDoesNotEatIt()
        {
            Assert.That(ShowcaseMath.WalkElapsed(1, 1.5, 1.5), Is.EqualTo(1 / 30.0).Within(1e-9), "a held game: 1 update in 1.5 s is not the walk");
            Assert.That(ShowcaseMath.WalkElapsed(45, 1.5, 1.5), Is.EqualTo(1.5).Within(1e-9), "a running game: 45 updates are 1.5 s");
            Assert.That(ShowcaseMath.WalkElapsed(0, 6.0, 1.5), Is.EqualTo(double.MaxValue), "a game that never runs still ends the walk");
            Assert.That(ShowcaseMath.WalkStops(0, ShowcaseMath.WalkMaxDefault, ShowcaseMath.WalkElapsed(0, 6.0, 1.5), 1.5, false), Is.True);
        }

        [Test]
        public void AGlideEasesFromItsStartToItsEndAndStays()
        {
            var a = new Vector2(100, 200); var b = new Vector2(500, 600);
            Assert.That(ShowcaseMath.GlideAt(a, b, 2, 1, 1.5f), Is.EqualTo(a), "before it starts");
            Assert.That(ShowcaseMath.GlideAt(a, b, 2, 1, 2), Is.EqualTo(a));
            Assert.That((ShowcaseMath.GlideAt(a, b, 2, 1, 2.5f) - (a + b) / 2).magnitude, Is.LessThan(0.01f), "half way at half time");
            Assert.That(ShowcaseMath.GlideAt(a, b, 2, 1, 3), Is.EqualTo(b));
            Assert.That(ShowcaseMath.GlideAt(a, b, 2, 1, 9), Is.EqualTo(b), "after it ends");
            Assert.That(ShowcaseMath.GlideAt(a, b, 2, 0, 2), Is.EqualTo(b), "a zero-length glide is a jump");
            float early = (ShowcaseMath.GlideAt(a, b, 2, 1, 2.1f) - a).magnitude, mid = (ShowcaseMath.GlideAt(a, b, 2, 1, 2.6f)
                - ShowcaseMath.GlideAt(a, b, 2, 1, 2.5f)).magnitude;
            Assert.That(early, Is.LessThan(mid), "eased: slow out of the start, faster in the middle");
        }

        [Test]
        public void ThePointerIsAnArrowWithItsTipAtTheTopLeft()
        {
            Assert.That(ShowcaseMath.InArrow(0.05f, 0.2f), Is.True, "down the left edge");
            Assert.That(ShowcaseMath.InArrow(0.35f, 0.75f), Is.True, "the tail");
            Assert.That(ShowcaseMath.InArrow(0.6f, 0.1f), Is.False, "top right is empty");
            Assert.That(ShowcaseMath.InArrow(-0.01f, 0.3f), Is.False, "nothing left of the tip");
            Assert.That(ShowcaseMath.InArrow(0.1f, 0.95f), Is.False, "below the left edge's end");

            const int size = 32;
            var px = ShowcaseMath.PointerPixels(size);
            Assert.That(px.Length, Is.EqualTo(size * size));
            Assert.That(px[0].a, Is.GreaterThan(0), "the tip pixel (row 0 is the top) is drawn");
            Assert.That(px[size - 1].a, Is.EqualTo(0), "top right is clear");
            Assert.That(px[(size - 1) * size].a, Is.EqualTo(0), "bottom left is clear");
            // a white fill inside a dark rim, so it shows on light and dark screens alike
            var inner = px[(int)(0.5f * size) * size + (int)(0.12f * size)];
            Assert.That(inner.a, Is.EqualTo(255)); Assert.That(inner.r, Is.GreaterThan(200), "white inside");
            bool darkRim = false;
            foreach (var c in px) if (c.a > 128 && c.r < 80) darkRim = true;
            Assert.That(darkRim, Is.True, "a dark outline");
        }

        [Test]
        public void TheClipDrawsItsPointerOnlyOnceTheMouseMoved()
        {
            string clip = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "SelfTests", "ShowcaseClip.cs"));
            Assert.That(clip, Does.Contain("if (_mouse == null || Event.current.type != EventType.Repaint) return;"),
                "no pointer in clips that never touch the mouse");
            Assert.That(clip, Does.Contain("case \"glide\":").And.Contain("case \"drag\":").And.Contain("case \"wheel\":"));
            Assert.That(clip, Does.Contain("MovePointer(t);"), "glides step once a captured frame");
        }
}
}
