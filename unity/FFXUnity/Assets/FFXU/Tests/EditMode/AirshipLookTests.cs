// FFXU (lane B463b, airship-map-design): the airship screen's pure pieces: easing curves (never linear, ends pinned),
// tweens that never jump on a retarget, the WCAG contrast measure, the one cursor that the keys, the pad and the mouse
// share (steps, scrolling, wheel, hover, confirm, click, back), held-key repeats, the list's rows and marked places,
// the compass bearing and the self-test's take names. Each test names the broken variant it catches.
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.AirshipMapLooks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipLookTests
    {
        // ---------- motion ----------

        [Test]
        public void EveryCurveStartsAtZeroEndsAtOneAndIsNotLinear()
        {
            // catches: a curve left linear (t), or one that does not land on its target
            foreach (LookCurve c in System.Enum.GetValues(typeof(LookCurve)))
            {
                Assert.That(LookEase.Apply(c, 0f), Is.EqualTo(0f).Within(1e-5f), c + " at 0");
                Assert.That(LookEase.Apply(c, 1f), Is.EqualTo(1f).Within(1e-5f), c + " at 1");
                float worst = 0f;
                for (int i = 1; i < 20; i++)
                {
                    float t = i / 20f;
                    worst = Mathf.Max(worst, Mathf.Abs(LookEase.Apply(c, t) - t));
                }
                Assert.That(worst, Is.GreaterThan(0.05f), c + " is eased, not linear");
            }
        }

        [Test]
        public void OutAndInOutCurvesNeverGoBackwards()
        {
            // catches: a sign slip that makes a hover or select ease run backwards part way
            foreach (var c in new[] { LookCurve.OutCubic, LookCurve.InOutCubic, LookCurve.InOutQuad })
            {
                float last = 0f;
                for (int i = 1; i <= 100; i++)
                {
                    float v = LookEase.Apply(c, i / 100f);
                    Assert.That(v, Is.GreaterThanOrEqualTo(last - 1e-6f), c + " at " + i);
                    last = v;
                }
            }
        }

        [Test]
        public void OutBackOvershootsALittleThenSettles()
        {
            // catches: an overshoot big enough to read as a bounce (over 6 %)
            float peak = 0f;
            for (int i = 0; i <= 200; i++) peak = Mathf.Max(peak, LookEase.Apply(LookCurve.OutBack, i / 200f));
            Assert.That(peak, Is.GreaterThan(1.01f));
            Assert.That(peak, Is.LessThan(1.06f));
        }

        [Test]
        public void ATweenRetargetedMidwayStartsFromWhereItIs()
        {
            // catches: a retarget that restarts from the old start (a visible jump back)
            var tw = new LookTween();
            tw.Snap(0f);
            tw.To(1f, 0f, 0.5f, LookCurve.OutCubic);
            float mid = tw.Value(0.2f);
            tw.To(0f, 0.2f, 0.5f, LookCurve.OutCubic);
            Assert.That(tw.Value(0.2f), Is.EqualTo(mid).Within(1e-5f));
            Assert.That(tw.Value(0.7f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(tw.Settled(0.7f), Is.True);
            Assert.That(tw.Settled(0.5f), Is.False);
        }

        // ---------- colour ----------

        [Test]
        public void ContrastMatchesWcagReferencePairs()
        {
            // catches: luminance taken on sRGB values (no linearising), which overstates mid-grey contrast
            Assert.That(LookColour.Contrast(Color.black, Color.white), Is.EqualTo(21f).Within(0.01f));
            Assert.That(LookColour.Contrast(LookColour.Hex("#777777"), Color.white), Is.EqualTo(4.48f).Within(0.02f));
        }

        [Test]
        public void TheMotionTimingsAreEasedNotSnappedNorSluggish()
        {
            // catches: a hover or cursor move so short it reads as a pop, or so long the screen feels slow
            foreach (float t in new[] { AirshipUiScreen.CursorMove, AirshipUiScreen.ScrollMove, AirshipUiScreen.HoverIn,
                         AirshipUiScreen.HoverOut, AirshipUiScreen.ChooseOut })
                Assert.That(t, Is.InRange(0.12f, 0.32f));
            Assert.That(AirshipUiScreen.ChooseIn, Is.InRange(0.25f, 0.5f));
            Assert.That(AirshipUiScreen.ReticleMove, Is.InRange(0.2f, 0.45f));
            Assert.That(AirshipUiScreen.NeedleMove, Is.InRange(0.3f, 0.8f));
            // catches: a readout that fades each new name in from nothing (it blinks when stepping fast)
            Assert.That(AirshipUiScreen.ReadoutIn, Is.InRange(0.12f, 0.32f));
            Assert.That(AirshipUiScreen.ReadoutFloor, Is.InRange(0.25f, 0.6f));
        }

        // ---------- the one cursor ----------

        [Test]
        public void StepsStopAtTheEndsAndScrollWithARowOfRoom()
        {
            // catches: a cursor that wraps or runs off the list, or a list that scrolls only once the cursor hits its edge
            var c = new AirshipUiCursor(24, 10);
            Assert.That(c.Step(-1), Is.False, "nothing above the first row");
            for (int i = 0; i < 8; i++) Assert.That(c.Step(1), Is.True);
            Assert.That(c.Index, Is.EqualTo(8));
            Assert.That(c.Top, Is.EqualTo(0), "row 8 of 10 still has a row below it in view");
            c.Step(1);
            Assert.That(c.Index, Is.EqualTo(9));
            Assert.That(c.Top, Is.EqualTo(1), "the next row stays in view");
            for (int i = 0; i < 30; i++) c.Step(1);
            Assert.That(c.Index, Is.EqualTo(23));
            Assert.That(c.Top, Is.EqualTo(14), "the last page, no empty rows under it");
            Assert.That(c.Step(1), Is.False);
            for (int i = 0; i < 30; i++) c.Step(-1);
            Assert.That(c.Index, Is.EqualTo(0));
            Assert.That(c.Top, Is.EqualTo(0));
        }

        [Test]
        public void TheWheelMovesTheSameCursorOneRowANotch()
        {
            // catches: a wheel that scrolls the list on its own and leaves the keys' cursor behind
            var c = new AirshipUiCursor(24, 10);
            c.Step(1);
            Assert.That(c.Wheel(3), Is.True);
            Assert.That(c.Index, Is.EqualTo(4));
            c.Wheel(-2);
            Assert.That(c.Index, Is.EqualTo(2));
            c.Step(1);
            Assert.That(c.Index, Is.EqualTo(3), "keys carry on from where the wheel left the cursor");
            Assert.That(c.Wheel(0), Is.False);
        }

        [Test]
        public void HoverMovesTheCursorAndKeysCarryOnFromThere()
        {
            // catches: a hover kept apart from the keys' cursor (two highlights), or a hover that scrolls a shown row
            var c = new AirshipUiCursor(24, 10);
            Assert.That(c.Hover(6), Is.True);
            Assert.That(c.Index, Is.EqualTo(6));
            Assert.That(c.Top, Is.EqualTo(0), "a row in view is not scrolled to");
            c.Step(1);
            Assert.That(c.Index, Is.EqualTo(7));
            Assert.That(c.Hover(20), Is.True, "a place on the map whose row is out of view");
            Assert.That(c.Top + c.Visible, Is.GreaterThan(20), "the list scrolls to show its row");
            Assert.That(c.Hover(20), Is.False, "the same row again is no change");
            Assert.That(c.Hover(-1), Is.False);
            Assert.That(c.Hover(24), Is.False);
        }

        [Test]
        public void ConfirmChoosesThenFliesAndBackUnchoosesThenLeaves()
        {
            // catches: a confirm that flies at once (no second look), or a back that leaves with a choice in flight
            var c = new AirshipUiCursor(24, 10);
            c.Step(1);
            c.Step(1);
            Assert.That(c.Press(), Is.EqualTo(-1), "the first press chooses");
            Assert.That(c.Chosen, Is.EqualTo(2));
            Assert.That(c.Step(1), Is.False, "the cursor holds on a choice");
            Assert.That(c.Hover(5), Is.False, "and the pointer cannot drag it off");
            Assert.That(c.Press(), Is.EqualTo(2), "the second press flies there");
            Assert.That(c.Back(), Is.False, "back un-chooses first");
            Assert.That(c.Chosen, Is.EqualTo(-1));
            Assert.That(c.Index, Is.EqualTo(2), "the cursor stays where it was");
            Assert.That(c.Back(), Is.True, "then back leaves the screen");
        }

        [Test]
        public void AClickChoosesAClickOnTheChosenRowFlies()
        {
            // catches: a click on a second place while one is chosen being lost, or a click that flies at once
            var c = new AirshipUiCursor(24, 10);
            Assert.That(c.Click(4), Is.EqualTo(-1));
            Assert.That(c.Chosen, Is.EqualTo(4));
            Assert.That(c.Index, Is.EqualTo(4));
            Assert.That(c.Click(19), Is.EqualTo(-1), "another row moves the choice");
            Assert.That(c.Chosen, Is.EqualTo(19));
            Assert.That(c.Top + c.Visible, Is.GreaterThan(19), "its row scrolled into view");
            Assert.That(c.Click(19), Is.EqualTo(19), "the chosen row again flies");
            Assert.That(c.Click(-1), Is.EqualTo(-1), "a click on nothing does nothing");
            Assert.That(c.Chosen, Is.EqualTo(19));
        }

        [Test]
        public void EveryChangeBumpsTheVersionAndNoChangeDoesNot()
        {
            // catches: a change the screen never redraws for, or a redraw every frame for nothing
            var c = new AirshipUiCursor(5, 3);
            int v = c.Version;
            c.Step(-1);
            c.Hover(0);
            c.Wheel(0);
            Assert.That(c.Version, Is.EqualTo(v));
            c.Step(1);
            Assert.That(c.Version, Is.EqualTo(v + 1));
            c.Press();
            Assert.That(c.Version, Is.EqualTo(v + 2));
            c.Back();
            Assert.That(c.Version, Is.EqualTo(v + 3));
        }

        [Test]
        public void AnEmptyListIgnoresEverything()
        {
            // catches: an index error on a NavMap with no destinations yet
            var c = new AirshipUiCursor(0, 10);
            Assert.That(c.Step(1), Is.False);
            Assert.That(c.Wheel(2), Is.False);
            Assert.That(c.Hover(0), Is.False);
            Assert.That(c.Press(), Is.EqualTo(-1));
            Assert.That(c.Click(0), Is.EqualTo(-1));
            Assert.That(c.Chosen, Is.EqualTo(-1));
            Assert.That(c.Back(), Is.True);
        }

        [Test]
        public void AHeldKeyRepeatsAfterAPauseThenSteadily()
        {
            // catches: a held key that fires every frame (the list flies past) or never repeats
            var r = new AirshipUiRepeat();
            Assert.That(r.Update(1, 0f), Is.EqualTo(1), "the press itself");
            Assert.That(r.Update(1, 0.2f), Is.EqualTo(0), "the pause");
            Assert.That(r.Update(1, AirshipUiRepeat.FirstDelay), Is.EqualTo(1), "the first repeat");
            Assert.That(r.Update(1, AirshipUiRepeat.FirstDelay + 0.01f), Is.EqualTo(0));
            Assert.That(r.Update(1, AirshipUiRepeat.FirstDelay + AirshipUiRepeat.Interval), Is.EqualTo(1));
            int n = 0;
            for (float t = 1f; t < 2f; t += 1f / 60f) n += r.Update(1, t) != 0 ? 1 : 0;
            Assert.That(n, Is.InRange(10, 13), "about one step every 85 ms over a second");
            Assert.That(r.Update(0, 2f), Is.EqualTo(0));
            Assert.That(r.Update(-1, 2.01f), Is.EqualTo(-1), "a new press is at once");
            Assert.That(r.Update(1, 2.02f), Is.EqualTo(1), "and so is a change of direction");
        }

        // ---------- the list and the places ----------

        [Test]
        public void TheListFollowsTheGamesOrderAndLinksTheFourPlaces()
        {
            // catches: a place marked on the map whose row the cursor can never reach, or a row pointing at the wrong place
            AirshipUiModel.Build(null, out var rows, out var places);
            Assert.That(rows.Length, Is.EqualTo(AirshipUiModel.ListOrder.Length));
            Assert.That(places.Length, Is.EqualTo(4));
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.That(rows[i].DestId, Is.EqualTo(AirshipUiModel.ListOrder[i]));
                Assert.That(rows[i].Name, Is.Not.Empty, "row " + i + " has a name");
            }
            var names = new HashSet<string>();
            for (int k = 0; k < places.Length; k++)
            {
                var p = places[k];
                Assert.That(p.Row, Is.InRange(0, rows.Length - 1), p.Name + " has a row");
                Assert.That(rows[p.Row].Mark, Is.EqualTo(k), p.Name + "'s row points back at it");
                Assert.That(p.Uv.x, Is.InRange(0f, 1f));
                Assert.That(p.Uv.y, Is.InRange(0f, 1f));
                Assert.That(p.LeaderLength, Is.GreaterThan(20f), p.Name + "'s label hangs clear of its mark");
                Assert.That(p.Side == 1 || p.Side == -1, Is.True);
                Assert.That(names.Add(p.Name), Is.True, "four different places");
            }
            int marked = 0;
            foreach (var r in rows) if (r.Mark >= 0) marked++;
            Assert.That(marked, Is.EqualTo(4), "only the four places' rows carry a mark");
        }

        [Test]
        public void TheLiveNameWinsOverTheStandIn()
        {
            // catches: the game's own text for a discoverable place thrown away for the English stand-in
            AirshipUiModel.Build(bit => bit == AirshipUiModel.PlaceBits[0] ? "LIVE" : null, out var rows, out var places);
            Assert.That(places[0].Name, Is.EqualTo("LIVE"));
            Assert.That(rows[places[0].Row].Name, Is.EqualTo("LIVE"));
            Assert.That(places[1].Name, Is.Not.EqualTo("LIVE"));
        }

        [Test]
        public void TheGamesOwnListGivesTheRowsAndOnlyItsPlacesAreMarked()
        {
            // catches: rows built from the full catalog when the save lists fewer (a pick the game cannot take), a place
            // marked whose row is not in the list, or a mark pointing at another row once the list is shorter
            int ruins = NavMapDestinations.IdOfBit(AirshipUiModel.PlaceBits[2]);
            int second = NavMapDestinations.IdOfBit(AirshipUiModel.PlaceBits[1]);
            var ids = new List<int> { 16, 1, second, 19, 0, ruins, 99, 2 };
            AirshipUiModel.Build(ids, ids.Count, null, out var rows, out var places);
            Assert.That(rows.Length, Is.EqualTo(6), "ids naming no destination (0, 99) are skipped");
            Assert.That(rows[0].DestId, Is.EqualTo(16));
            Assert.That(rows[2].DestId, Is.EqualTo(second));
            Assert.That(rows[4].DestId, Is.EqualTo(ruins));
            Assert.That(places.Length, Is.EqualTo(2), "only the places in this list");
            for (int k = 0; k < places.Length; k++)
            {
                Assert.That(rows[places[k].Row].Mark, Is.EqualTo(k));
                Assert.That(rows[places[k].Row].DestId, Is.EqualTo(NavMapDestinations.IdOfBit(places[k].Bit)));
            }
            int marked = 0;
            foreach (var r in rows) if (r.Mark >= 0) marked++;
            Assert.That(marked, Is.EqualTo(2));
        }

        [Test]
        public void AShortCountReadsOnlyThatManyIds()
        {
            // catches: a count past the list's end read as rows, or a negative count throwing
            var ids = new List<int> { 16, 1, 2 };
            AirshipUiModel.Build(ids, 2, null, out var rows, out _);
            Assert.That(rows.Length, Is.EqualTo(2));
            AirshipUiModel.Build(ids, 9, null, out rows, out _);
            Assert.That(rows.Length, Is.EqualTo(3));
            AirshipUiModel.Build(ids, -1, null, out rows, out var places);
            Assert.That(rows.Length, Is.EqualTo(0));
            Assert.That(places.Length, Is.EqualTo(0));
        }

        [Test]
        public void PlacePutsTheCursorOnARowWithNothingChosen()
        {
            // catches: the screen opening on the top row while the game's cursor is further down, a choice left over
            // from the last open, or a far row left out of view
            var c = new AirshipUiCursor(24, 10);
            c.Confirm(3);
            int v = c.Version;
            Assert.That(c.Place(20), Is.True);
            Assert.That(c.Index, Is.EqualTo(20));
            Assert.That(c.Chosen, Is.EqualTo(-1));
            Assert.That(c.Index, Is.InRange(c.Top, c.Top + c.Visible - 1), "the row is in view");
            Assert.That(c.Version, Is.GreaterThan(v));
            Assert.That(c.Place(24), Is.False, "past the end");
            Assert.That(c.Place(-1), Is.False);
            Assert.That(c.Index, Is.EqualTo(20));
        }

        // ---------- on the board's seam ----------

        [Test]
        public void TheBoardScreenNamesItsTake()
        {
            // catches: a misspelt --airship-ui quietly running the core's view, or a padded or cased name refused
            Assert.That(AirshipUiBoardScreen.TryTake("glass", out var t), Is.True);
            Assert.That(t, Is.EqualTo(AirshipUiTake.Glass));
            Assert.That(AirshipUiBoardScreen.TryTake(" Readout ", out t), Is.True);
            Assert.That(t, Is.EqualTo(AirshipUiTake.Readout));
            Assert.That(AirshipUiBoardScreen.TryTake("nope", out _), Is.False);
            Assert.That(AirshipUiBoardScreen.TryTake(null, out _), Is.False);
            Assert.That(AirshipUiBoardScreen.TryTake("", out _), Is.False);
        }

        [Test]
        public void TheBoardsPlacesAreTheRowsWithTheirDestinations()
        {
            // catches: PlaceConfirmed's index (a row) looking up another place than the row the player flew to, which
            // would drive the game's cursor to the wrong destination
            var ids = new List<int> { 16, 1, 2, 19, 20 };
            AirshipUiModel.Build(ids, ids.Count, null, out var rows, out _);
            var world = AirshipUiBoardScreen.WorldOf(rows);
            Assert.That(world.Places.Length, Is.EqualTo(rows.Length));
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.That(world.Places[i].DestId, Is.EqualTo(rows[i].DestId), "place " + i);
                Assert.That(world.Places[i].Row, Is.EqualTo(i));
                Assert.That(world.Places[i].Found, Is.True);
            }
            Assert.That(AirshipUiBoardScreen.RowOfDest(rows, 19), Is.EqualTo(3));
            Assert.That(AirshipUiBoardScreen.RowOfDest(rows, 7), Is.EqualTo(-1), "not in the list");
            Assert.That(AirshipUiBoardScreen.RowOfDest(rows, 0), Is.EqualTo(-1));
        }

        [Test]
        public void TheListReadTakesOnlyWhatTheReaderGave()
        {
            // catches: a reader's bad count (negative, past the buffer) read as rows, or a stale id from the last read
            var buffer = new byte[8];
            var ids = new int[8];
            Assert.That(AirshipUiBoardScreen.ReadList(null, buffer, ids), Is.EqualTo(0));
            Assert.That(AirshipUiBoardScreen.ReadList(b => { b[0] = 16; b[1] = 2; return 2; }, buffer, ids), Is.EqualTo(2));
            Assert.That(ids[0], Is.EqualTo(16));
            Assert.That(ids[1], Is.EqualTo(2));
            Assert.That(AirshipUiBoardScreen.ReadList(b => 9, buffer, ids), Is.EqualTo(0), "more than the buffer");
            Assert.That(AirshipUiBoardScreen.ReadList(b => -1, buffer, ids), Is.EqualTo(0));
            int seen = -1;
            AirshipUiBoardScreen.ReadList(b => { seen = b[0]; return 0; }, buffer, ids);
            Assert.That(seen, Is.EqualTo(0), "the buffer is cleared before each read");
        }

        [Test]
        public void BearingsGoClockwiseFromNorth()
        {
            // catches: a compass turned the wrong way (east at 270) or measured from east like screen angles
            var c = AirshipUiModel.ViewCentre;
            Assert.That(AirshipUiModel.Bearing(c + new Vector2(0f, 0.1f)), Is.EqualTo(0f).Within(0.01f), "north");
            Assert.That(AirshipUiModel.Bearing(c + new Vector2(0.1f, 0f)), Is.EqualTo(90f).Within(0.01f), "east");
            Assert.That(AirshipUiModel.Bearing(c + new Vector2(0f, -0.1f)), Is.EqualTo(180f).Within(0.01f), "south");
            Assert.That(AirshipUiModel.Bearing(c + new Vector2(-0.1f, 0f)), Is.EqualTo(270f).Within(0.01f), "west");
            Assert.That(AirshipUiModel.Bearing(c), Is.EqualTo(0f));
        }

        [Test]
        public void AlBhedIsTheGamesLetterSwapAndGridRefsStayOnTheBoard()
        {
            // catches: a cipher table off by one, or a grid reference past P·16 at the board's edge
            Assert.That(UiArt.AlBhed("Fahrenheit"), Is.EqualTo("Vyrnahraed"));
            Assert.That(UiArt.AlBhed("Mi’ihen 2"), Is.EqualTo("Se’erah 2"));
            Assert.That(UiArt.Grid(new Vector2(0f, 0f)), Is.EqualTo("A·01"));
            Assert.That(UiArt.Grid(new Vector2(1f, 1f)), Is.EqualTo("P·16"));
        }

        [Test]
        public void ALabelKeepsAClearPoseAndGoesHomeOnlyWithRoomToSpare()
        {
            // catches: a label that flickers between two poses on a slowly moving view, or never goes back home
            var screen = new Rect(12f, 12f, 1896f, 1056f);
            var home = new LabelPose(105f, 96f, 1);
            var size = new Vector2(150f, 30f);
            var avoid = new List<Rect>();
            var at = new Vector2(900f, 600f);
            Assert.That(AirshipUiLabels.Choose(at, size, home, AirshipUiLabels.None, screen, avoid, 0), Is.EqualTo(AirshipUiLabels.Designed),
                "an open map: the designed pose");
            // something sits just inside twice the margin from home's plate: a label away from home stays where it is,
            // one already home stays home
            var plate = home.Plate(at, size);
            avoid.Add(new Rect(plate.xMax + AirshipUiLabels.Margin + 2f, plate.y, 40f, plate.height));
            Assert.That(AirshipUiLabels.Choose(at, size, home, 0, screen, avoid, 1), Is.EqualTo(0), "kept away from home");
            Assert.That(AirshipUiLabels.Choose(at, size, home, AirshipUiLabels.Designed, screen, avoid, 1),
                Is.EqualTo(AirshipUiLabels.Designed), "kept at home");
            avoid.Clear();
            Assert.That(AirshipUiLabels.Choose(at, size, home, 0, screen, avoid, 0), Is.EqualTo(AirshipUiLabels.Designed),
                "home again once it is clear by twice the margin");
        }

        [Test]
        public void ALabelLeavesTheScreensEdgeAndThePanels()
        {
            // catches: Besaid Falls' name running off the top of the screen, Omega Ruins' out from under the list's glass
            var screen = new Rect(12f, 12f, 1896f, 1056f);
            var home = new LabelPose(105f, 96f, 1);
            var size = new Vector2(150f, 30f);
            var avoid = new List<Rect>();
            var top = new Vector2(900f, 60f);
            int pick = AirshipUiLabels.Choose(top, size, home, AirshipUiLabels.Designed, screen, avoid, 0);
            Assert.That(pick, Is.Not.EqualTo(AirshipUiLabels.Designed), "home runs off the top");
            var plate = AirshipUiLabels.PoseOf(pick, home).Plate(top, size);
            Assert.That(screen.Contains(plate.min) && screen.Contains(plate.max), Is.True, "the pick is on screen: " + plate);

            // a panel over home and every pose to the right: the label hangs to the left, clear of it
            var at = new Vector2(500f, 600f);
            avoid.Add(new Rect(470f, 300f, 600f, 600f));
            pick = AirshipUiLabels.Choose(at, size, home, AirshipUiLabels.None, screen, avoid, 1);
            plate = AirshipUiLabels.PoseOf(pick, home).Plate(at, size);
            Assert.That(plate.Overlaps(avoid[0]), Is.False, "clear of the panel: " + plate);
            Assert.That(AirshipUiLabels.PoseOf(pick, home).Side, Is.EqualTo(-1));

            // nowhere clear: the least covered pose, never an exception
            avoid[0] = new Rect(0f, 0f, 1920f, 1080f);
            pick = AirshipUiLabels.Choose(at, size, home, AirshipUiLabels.None, screen, avoid, 1);
            Assert.That(pick == AirshipUiLabels.Designed || (pick >= 0 && pick < AirshipUiLabels.Around.Length), Is.True);
        }

        [Test]
        public void TheSelfTestNamesItsTakes()
        {
            // catches: a misspelt --airship-ui-takes silently showing every take, or a take shown twice
            Assert.That(AirshipUiSelfTest.Takes(null).Count, Is.EqualTo(3));
            Assert.That(AirshipUiSelfTest.Takes("console, glass,console"), Is.EqualTo(new[] { AirshipUiTake.Console, AirshipUiTake.Glass }));
            Assert.That(AirshipUiSelfTest.Takes("nope").Count, Is.EqualTo(0));
            Assert.That(AirshipUiSelfTest.Name(AirshipUiTake.Readout), Is.EqualTo("readout"));
        }
    }
}
