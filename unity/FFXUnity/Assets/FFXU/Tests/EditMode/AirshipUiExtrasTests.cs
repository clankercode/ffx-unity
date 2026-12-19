// FFXU (lane B463b round 2, airship-map-design): the airship screen's extras: the recent destinations kept in our own
// file, the watch that tells a flight from a refused pick, the airship found among the actors, the course's arc and
// where our screen runs on the board.
#nullable enable
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.AirshipMapLooks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipUiExtrasTests
    {
        [SetUp]
        public void SetUp() => AirshipUiPrefs.ResetForTest();

        [TearDown]
        public void TearDown() => AirshipUiPrefs.ResetForTest();

        // ------------------------------------------------------------------ recent destinations

        [Test]
        public void ARecentDestinationGoesToTheFrontOnceAndTheListKeepsFive()
        {
            // catches: a destination listed twice, the newest at the back, an unbounded list, or a no-op write
            var list = new List<int>();
            Assert.That(AirshipUiPrefs.Push(list, 4, 5), Is.True);
            Assert.That(AirshipUiPrefs.Push(list, 9, 5), Is.True);
            Assert.That(AirshipUiPrefs.Push(list, 4, 5), Is.True);
            Assert.That(list, Is.EqualTo(new[] { 4, 9 }));
            Assert.That(AirshipUiPrefs.Push(list, 4, 5), Is.False, "the newest again changes nothing");
            foreach (int d in new[] { 1, 2, 3, 5, 6 }) AirshipUiPrefs.Push(list, d, 5);
            Assert.That(list, Is.EqualTo(new[] { 6, 5, 3, 2, 1 }));
        }

        [Test]
        public void AKeptListIsCleanedOfUnknownAndRepeatedDestinations()
        {
            // catches: a hand-edited or old file putting row-less or repeated destinations on the screen
            var into = new List<int>();
            AirshipUiPrefs.Clean(new[] { 0, 3, 3, 99, -1, 26, 27, 7, 8, 9, 10 }, into, 5);
            Assert.That(into, Is.EqualTo(new[] { 3, 26, 7, 8, 9 }));
            AirshipUiPrefs.Clean(null, into, 5);
            Assert.That(into, Is.Empty);
        }

        [Test]
        public void RecentDestinationsSurviveARestartInOurOwnFile()
        {
            // catches: nothing written, a write outside FFXU's data folder, or a reload that loses the list
            AirshipUiPrefs.Record(12);
            AirshipUiPrefs.Record(5);
            string path = AirshipUiPrefs.FilePath;
            Assert.That(File.Exists(path), Is.True);
            Assert.That(Path.GetDirectoryName(path), Is.EqualTo(Path.GetFullPath(Paths.Data)));

            AirshipUiPrefs.ResetForTest();
            Assert.That(AirshipUiPrefs.Recent, Is.EqualTo(new[] { 5, 12 }));
            Assert.That(Directory.GetFiles(Paths.Data, "*.tmp"), Is.Empty, "the atomic write leaves no temp file");
        }

        [Test]
        public void AnUnreadableFileReadsAsNothingKeptAndAnOldTakeFieldIsIgnored()
        {
            // catches: a corrupt file throwing into the screen, half of it being trusted, or round 2's take field
            // (the look is a setting now) breaking the read
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllText(AirshipUiPrefs.FilePath, "{ not json");
            Assert.That(AirshipUiPrefs.Recent, Is.Empty);

            AirshipUiPrefs.ResetForTest();
            File.WriteAllText(AirshipUiPrefs.FilePath, "{\"version\":1,\"take\":\"readout\",\"recent\":[3,40,3]}");
            Assert.That(AirshipUiPrefs.Recent, Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public void ASelfTestsSeededListIsNeverWritten()
        {
            // catches: a self-test's recents or flights landing in the player's own airship-ui.json
            AirshipUiPrefs.SeedForSelfTest(new[] { 4, 9 });
            AirshipUiPrefs.Record(7);
            Assert.That(AirshipUiPrefs.Recent, Is.EqualTo(new[] { 7, 4, 9 }));
            Assert.That(File.Exists(AirshipUiPrefs.FilePath), Is.False);
        }

        [Test]
        public void AVersionMovesOnOnlyWhenSomethingChanged()
        {
            // catches: a screen rebuilding its recent rows every frame, or never
            int v0 = AirshipUiPrefs.Version;
            AirshipUiPrefs.Record(4);
            int v1 = AirshipUiPrefs.Version;
            AirshipUiPrefs.Record(4);
            AirshipUiPrefs.Record(0);
            Assert.That(v1, Is.GreaterThan(v0));
            Assert.That(AirshipUiPrefs.Version, Is.EqualTo(v1));
        }

        // ------------------------------------------------------------------ the flight watch

        private static int Run(ref AirshipUiFlightWatch w, params (BoardPhase phase, int target, bool asked, int map, double t)[] frames)
        {
            int flown = 0;
            foreach (var f in frames)
            {
                int r = w.Step(f.phase, f.target, f.asked, f.map, f.t);
                if (r != 0) flown = r;
            }
            return flown;
        }

        [Test]
        public void AFlightIsAPickTheGameAskedAboutAndThenLeftTheMapFor()
        {
            // catches: a flight never recorded, or recorded at the question (before the player answered)
            const int nav = AirshipMapData.NavMapRoom;
            var w = new AirshipUiFlightWatch();
            int flown = Run(ref w,
                (BoardPhase.Board, 0, false, nav, 0.0),
                (BoardPhase.Driving, 7, false, nav, 0.5),
                (BoardPhase.GameAsks, 7, true, nav, 1.0),
                (BoardPhase.GameAsks, 7, true, nav, 2.0));
            Assert.That(flown, Is.EqualTo(0), "not while the game asks");
            flown = Run(ref w,
                (BoardPhase.Off, 0, false, nav, 2.5),
                (BoardPhase.Off, 0, false, 0, 3.0),
                (BoardPhase.Off, 0, false, 208, 4.0),
                (BoardPhase.Off, 0, false, 208, 4.1));
            Assert.That(flown, Is.EqualTo(7));
            Assert.That(w.Pending, Is.EqualTo(0));
        }

        [Test]
        public void SayingNoOrStayingOnTheMapIsNotAFlight()
        {
            // catches: a refused pick or an abandoned list going into the recent destinations
            const int nav = AirshipMapData.NavMapRoom;
            var no = new AirshipUiFlightWatch();
            Assert.That(Run(ref no,
                (BoardPhase.GameAsks, 7, true, nav, 0.0),
                (BoardPhase.Off, 0, false, nav, 0.5),
                (BoardPhase.Board, 0, false, nav, 0.6),
                (BoardPhase.Off, 0, false, 0, 5.0),
                (BoardPhase.Off, 0, false, 20, 6.0)), Is.EqualTo(0), "No brought the list back");

            var quit = new AirshipUiFlightWatch();
            Assert.That(Run(ref quit,
                (BoardPhase.GameAsks, 7, true, nav, 0.0),
                (BoardPhase.Off, 0, false, nav, 0.5),
                (BoardPhase.Off, 0, false, 21, AirshipUiFlightWatch.Patience + 1.0)), Is.EqualTo(0), "too long on the map");

            var never = new AirshipUiFlightWatch();
            Assert.That(Run(ref never,
                (BoardPhase.Board, 0, false, nav, 0.0),
                (BoardPhase.Off, 0, false, nav, 0.5),
                (BoardPhase.Off, 0, false, 21, 1.0)), Is.EqualTo(0), "leaving without a question");

            // catches: "the game did not ask after Confirm" (GameAsks timed out with no question shown, then Off)
            // counted as a flight when the player then leaves the map by another way
            var unasked = new AirshipUiFlightWatch();
            Assert.That(Run(ref unasked,
                (BoardPhase.Driving, 7, false, nav, 0.0),
                (BoardPhase.GameAsks, 7, false, nav, 0.5),
                (BoardPhase.GameAsks, 7, false, nav, 3.0),
                (BoardPhase.Off, 0, false, nav, 3.1),
                (BoardPhase.Off, 0, false, 0, 4.0),
                (BoardPhase.Off, 0, false, 21, 5.0)), Is.EqualTo(0), "the game never asked");
        }

        // ------------------------------------------------------------------ the airship

        private static FFXU.Api.Actor Actor(string model, Vector3 at, byte hidden = 0, float alpha = 1f) =>
            new FFXU.Api.Actor { Model = model, Position = at, Hidden = hidden, Alpha = alpha, Slot = 19 };

        [Test]
        public void TheAirshipIsTheShownF172()
        {
            // catches: tagging the ring stack or route arrow, a hidden or faded ship, or a ship at the wrong height
            var actors = new List<FFXU.Api.Actor>
            {
                Actor("f110", new Vector3(1f, 0f, 2f)),
                Actor("f172", new Vector3(5f, 0f, 6f), hidden: 1),
                Actor("f172", new Vector3(7f, 0f, 8f), alpha: 0f),
                Actor("f176", new Vector3(3f, 0f, 4f)),
                Actor("f172", new Vector3(37.87f, -0.2f, -23.14f)),
            };
            Assert.That(AirshipUiShip.Find(actors, out ushort slot, out var at), Is.True);
            Assert.That(slot, Is.EqualTo(19));
            Assert.That(at, Is.EqualTo(new Vector3(37.87f, AirshipUiShip.Height, -23.14f)));
            Assert.That(AirshipUiShip.Find(actors.GetRange(0, 4), out _, out _), Is.False);
            Assert.That(AirshipUiShip.Find(null, out _, out _), Is.False);
            actors.Add(Actor("f172", new Vector3(float.NaN, 0f, 0f)));
            Assert.That(AirshipUiShip.Find(actors.GetRange(5, 1), out _, out _), Is.False);
        }

        [Test]
        public void TheTagsSpringLandsOnTheShipWithoutOvershoot()
        {
            // catches: a tag that jumps, bounces past the ship, or never lands (the screen would pose forever)
            var s = new AirshipUiSpring();
            s.Snap(0f);
            s.Target = 10f;
            float peak = 0f;
            int frames = 0;
            while (!s.Settled && frames < 600)
            {
                s.Step(AirshipUiScreen.ShipOmega, 1f / 60f);
                peak = Mathf.Max(peak, s.Value);
                frames++;
            }
            Assert.That(s.Settled, Is.True);
            Assert.That(frames, Is.InRange(30, 180), "a hop glides for about a second");
            Assert.That(peak, Is.LessThanOrEqualTo(10f + 1e-4f));
        }

        // ------------------------------------------------------------------ the course

        [Test]
        public void TheCourseBowsTowardTheScreensTopAndMeetsBothEnds()
        {
            // catches: an arc bowing down over the readout, flipping sides as the place moves, or missing its ends
            var a = new Vector2(400f, 600f);
            foreach (var b in new[] { new Vector2(900f, 600f), new Vector2(100f, 620f), new Vector2(700f, 200f), new Vector2(380f, 900f) })
            {
                var c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
                Vector2 mid = (a + b) * 0.5f;
                Assert.That((c - mid).magnitude, Is.EqualTo(AirshipUiCourse.Bow * (b - a).magnitude).Within(1e-2f));
                Assert.That(c.y, Is.LessThanOrEqualTo(mid.y + 1e-3f), "bows up (panel y grows down) for " + b);
                Assert.That((AirshipUiCourse.At(a, c, b, 0f) - a).magnitude, Is.LessThan(1e-4f));
                Assert.That((AirshipUiCourse.At(a, c, b, 1f) - b).magnitude, Is.LessThan(1e-4f));
            }
            var level = AirshipUiCourse.Control(new Vector2(0f, 500f), new Vector2(100f, 500f), 0.2f);
            Assert.That(level, Is.EqualTo(new Vector2(50f, 480f)));
            Assert.That(AirshipUiCourse.Control(a, a, 0.2f), Is.EqualTo(a));
        }

        // ------------------------------------------------------------------ where our screen runs

        [Test]
        public void OurScreenRunsWhereTheBoardDoesInTheSettingsLookButNotUnderTheCoresOwnTest()
        {
            // catches: the board running without our screen, the core's lock-step test losing its own view, the
            // Settings look ignored, or --airship-ui=off not giving the core's view back
            var glass = AirshipMapChoiceKind.Glass;
            Assert.That(AirshipUiBoardScreen.InstallTake(null, board: true, coreSelfTest: false, glass, out var take), Is.True);
            Assert.That(take, Is.EqualTo(AirshipUiTake.Glass));
            Assert.That(AirshipUiBoardScreen.InstallTake(null, board: false, coreSelfTest: false, glass, out _), Is.False);
            Assert.That(AirshipUiBoardScreen.InstallTake(null, board: true, coreSelfTest: true, glass, out _), Is.False);
            Assert.That(AirshipUiBoardScreen.InstallTake("off", board: true, coreSelfTest: false, glass, out _), Is.False);
            Assert.That(AirshipUiBoardScreen.InstallTake("readout", board: true, coreSelfTest: true, glass, out take), Is.True);
            Assert.That(take, Is.EqualTo(AirshipUiTake.Readout));

            var minimal = AirshipMapChoiceKind.Minimal;
            Assert.That(AirshipUiBoardScreen.InstallTake(null, board: true, coreSelfTest: false, minimal, out take), Is.True);
            Assert.That(take, Is.EqualTo(AirshipUiTake.Readout), "Minimal in Settings is the readout take");
            Assert.That(AirshipUiBoardScreen.InstallTake("glass", board: true, coreSelfTest: false, minimal, out take), Is.True);
            Assert.That(take, Is.EqualTo(AirshipUiTake.Glass), "the command line wins over the setting");
            Assert.That(AirshipUiBoardScreen.InstallTake(null, board: true, coreSelfTest: false, AirshipMapChoiceKind.Game, out take),
                Is.True, "made even on the game's list: Settings can bring the board back without a restart");
            Assert.That(take, Is.EqualTo(AirshipUiTake.Glass));
        }

        [Test]
        public void EachTakeIsKeptAsItsOwnSettingAndBack()
        {
            // catches: the V switch saving the wrong look, or Settings' Minimal opening the glass take
            foreach (AirshipUiTake t in new[] { AirshipUiTake.Glass, AirshipUiTake.Readout })
                Assert.That(AirshipUiBoardScreen.TakeOf(AirshipUiBoardScreen.LookOf(t)), Is.EqualTo(t));
            Assert.That(AirshipUiBoardScreen.LookOf(AirshipUiTake.Readout), Is.EqualTo(AirshipMapChoiceKind.Minimal));
            Assert.That(AirshipUiBoardScreen.LookOf(AirshipUiTake.Glass), Is.EqualTo(AirshipMapChoiceKind.Glass));
        }
    }
}
