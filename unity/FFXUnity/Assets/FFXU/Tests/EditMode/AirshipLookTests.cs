// FFXU (lane B463b, airship-map-design): the airship screen's pure pieces: easing curves (never linear, ends pinned),
// tweens that never jump on a retarget, the one cursor that the keys, the pad and the mouse
// share (steps, scrolling, wheel, hover, confirm, click, back), held-key repeats, the list's rows and marked places,
// the compass bearing, the view's hop, the faces' CJK fallbacks and the self-test's take names. Each test names the
// broken variant it catches.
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
        public void StepsScrollWithARowOfRoomAndWrapBothWays()
        {
            // catches (lane B572, owner 2026-12-20 16:35): up on the first row staying put instead of going to the last
            // row, a wrap that leaves the list scrolled away from the cursor, or a list that scrolls only at its edge
            var c = new AirshipUiCursor(24, 10);
            for (int i = 0; i < 8; i++) Assert.That(c.Step(1), Is.True);
            Assert.That(c.Index, Is.EqualTo(8));
            Assert.That(c.Top, Is.EqualTo(0), "row 8 of 10 still has a row below it in view");
            c.Step(1);
            Assert.That(c.Index, Is.EqualTo(9));
            Assert.That(c.Top, Is.EqualTo(1), "the next row stays in view");
            for (int i = 0; i < 14; i++) c.Step(1);
            Assert.That(c.Index, Is.EqualTo(23));
            Assert.That(c.Top, Is.EqualTo(14), "the last page, no empty rows under it");
            Assert.That(c.LastStepWrapped, Is.False);

            Assert.That(c.Step(1), Is.True, "down on the last row goes round");
            Assert.That(c.Index, Is.EqualTo(0));
            Assert.That(c.Top, Is.EqualTo(0), "the list scrolls back to the top with it");
            Assert.That(c.LastStepWrapped, Is.True);

            Assert.That(c.Step(-1), Is.True, "up on the first row goes to the last");
            Assert.That(c.Index, Is.EqualTo(23));
            Assert.That(c.Top, Is.EqualTo(14), "the list shows the last page");
            Assert.That(c.LastStepWrapped, Is.True);

            c.Step(-1);
            Assert.That(c.Index, Is.EqualTo(22));
            Assert.That(c.LastStepWrapped, Is.False, "an ordinary step is no wrap");
        }

        [Test]
        public void AOneRowListAndAChoiceNeverWrap()
        {
            // catches: a one-row list counting a "wrap" onto itself (a held key pausing for nothing), or a wrap that
            // drags the cursor off a place being flown to
            var one = new AirshipUiCursor(1, 10);
            Assert.That(one.Step(-1), Is.False);
            Assert.That(one.Step(1), Is.False);
            Assert.That(one.LastStepWrapped, Is.False);
            var c = new AirshipUiCursor(5, 3);
            c.Press();
            Assert.That(c.Step(-1), Is.False, "a choice holds the cursor, wrap or not");
            Assert.That(c.Index, Is.EqualTo(0));
        }

        [Test]
        public void TheWheelStopsAtTheEnds()
        {
            // catches: a spun wheel throwing the list round to its other end, or scrolling past the last page
            var c = new AirshipUiCursor(24, 10);
            Assert.That(c.Wheel(-1), Is.False, "nothing above the first page for the wheel");
            Assert.That(c.Top, Is.EqualTo(0));
            Assert.That(c.Index, Is.EqualTo(0));
            Assert.That(c.Wheel(40), Is.True);
            Assert.That(c.Top, Is.EqualTo(14), "clamped to the last page (24 - 10)");
            Assert.That(c.Index, Is.EqualTo(0), "wheel alone scrolls Top without changing Index");
            Assert.That(c.Wheel(1), Is.False);
            Assert.That(c.Top, Is.EqualTo(14));
        }

        [Test]
        public void TheWheelScrollsTopWithoutMovingIndexUntilHoverUpdatesIt()
        {
            // catches (lane B586): wheel changing selection instead of scrolling the list view
            var c = new AirshipUiCursor(24, 10);
            c.Step(1);
            Assert.That(c.Wheel(3), Is.True);
            Assert.That(c.Top, Is.EqualTo(3));
            Assert.That(c.Index, Is.EqualTo(1), "wheel scrolls Top, not Index");
            Assert.That(c.Wheel(-2), Is.True);
            Assert.That(c.Top, Is.EqualTo(1));
            Assert.That(c.Index, Is.EqualTo(1));
            Assert.That(c.Hover(4), Is.True, "hover updates Index to the row under the pointer");
            Assert.That(c.Index, Is.EqualTo(4));
            Assert.That(c.Top, Is.EqualTo(1), "visible hovered row does not scroll");
            c.Step(1);
            Assert.That(c.Index, Is.EqualTo(5), "keys carry on from the highlighted row");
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
            c.Hover(0);
            c.Wheel(0);
            c.Wheel(-1);
            Assert.That(c.Version, Is.EqualTo(v), "hover on the row it is on, no wheel and the wheel at the top");
            c.Step(1);
            Assert.That(c.Version, Is.EqualTo(v + 1));
            c.Press();
            Assert.That(c.Version, Is.EqualTo(v + 2));
            c.Back();
            Assert.That(c.Version, Is.EqualTo(v + 3));
            c.Step(-1);
            c.Step(-1);
            Assert.That(c.Version, Is.EqualTo(v + 5), "up at the top wraps to the bottom (B572), a change");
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

        [Test]
        public void AHeldKeyPausesABeatAtTheWrap()
        {
            // catches (lane B572): a held key spinning round the list's end and on into the other end at full repeat
            // speed, so the player overshoots the first or last row
            var c = new AirshipUiCursor(4, 10);
            var r = new AirshipUiRepeat();
            int wraps = 0;
            float wrapAt = -1f, afterWrap = -1f;
            for (float t = 0f; t < 1.5f; t += 1f / 60f)
            {
                int step = r.Update(1, t);
                if (step == 0) continue;
                c.Step(step);
                if (wrapAt >= 0f && afterWrap < 0f) afterWrap = t;
                if (c.LastStepWrapped)
                {
                    wraps++;
                    if (wrapAt < 0f) wrapAt = t;
                    r.Pause(t);
                }
            }
            Assert.That(wraps, Is.GreaterThanOrEqualTo(1), "a held key reaches the wrap within 1.5 s on four rows");
            Assert.That(afterWrap - wrapAt, Is.GreaterThanOrEqualTo(AirshipUiRepeat.FirstDelay - 1e-3f),
                "the step after the wrap waits a full first delay, not one repeat interval");
            r.Update(0, 2f);
            r.Pause(2f);
            Assert.That(r.Update(1, 2.01f), Is.EqualTo(1), "a pause with no key held does not delay the next press");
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
            Assert.That(AirshipUiSelfTest.Takes(null).Count, Is.EqualTo(2));
            Assert.That(AirshipUiSelfTest.Takes("readout, glass,readout"), Is.EqualTo(new[] { AirshipUiTake.Readout, AirshipUiTake.Glass }));
            Assert.That(AirshipUiSelfTest.Takes("nope").Count, Is.EqualTo(0));
            Assert.That(AirshipUiSelfTest.Name(AirshipUiTake.Readout), Is.EqualTo("readout"));
        }

        // ---------- the view's move (AirshipHopMath) ----------

        // a camera like the NavMap's: high over the board, looking down and a little north
        private static readonly Vector3 HopCam = new Vector3(40f, 120f, -95f);
        private static readonly Quaternion HopRot = Quaternion.Euler(70f, 8f, 0f);
        private static readonly Matrix4x4 HopProj = Matrix4x4.Perspective(30f, 16f / 9f, 1f, 1000f);

        private static Vector2 HopViewport(Vector3 pos, Quaternion rot, Vector3 world)
        {
            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.Rotate(Quaternion.Inverse(rot)) * Matrix4x4.Translate(-pos);
            Vector4 c = HopProj * view * new Vector4(world.x, world.y, world.z, 1f);
            return new Vector2(c.x / c.w * 0.5f + 0.5f, c.y / c.w * 0.5f + 0.5f);
        }

        private static void Near(Vector2 actual, Vector2 expected, float within, string what) =>
            Assert.That((actual - expected).magnitude, Is.LessThan(within), what + ": " + actual.ToString("F5") + " vs " + expected.ToString("F5"));

        [Test]
        public void TheViewsRayGoesThroughItsScreenPoint()
        {
            // catches: the ray built with a sign or axis wrong (the view space looks down -z), so the held place drifts
            foreach (var vp in new[] { new Vector2(0.5f, 0.5f), new Vector2(0.62f, 0.54f), new Vector2(0.2f, 0.8f) })
            {
                Vector3 ray = AirshipHopMath.Ray(HopRot, HopProj, vp);
                Vector3 hit = HopCam + ray * 50f;
                Near(HopViewport(HopCam, HopRot, hit), vp, 1e-4f, vp.ToString());
            }
        }

        [Test]
        public void AFullHopHoldsThePlaceOnTheAnchorAsTheViewTurnsAndClosesIn()
        {
            // catches: the turn taken about the camera or the old centre (the place swings off the anchor), or the
            // zoom taken toward the screen's middle instead of along the anchor's ray
            var anchor = new Vector2(0.62f, 0.54f);
            Vector3 ray = AirshipHopMath.Ray(HopRot, HopProj, anchor);
            var target = new Vector3(18f, 0f, -55f);
            AirshipHopMath.Pose(HopCam, HopRot, ray, target, 1f, 0f, 0f, out var flat, out _);
            float far = (flat - target).magnitude;
            foreach (var (zoom, spin) in new[] { (0f, 0f), (0.34f, 0f), (0f, 14f), (0.34f, 14f), (-0.12f, -20f) })
            {
                Assert.That(AirshipHopMath.Pose(HopCam, HopRot, ray, target, 1f, zoom, spin, out var pos, out var rot), Is.True);
                Near(HopViewport(pos, rot, target), anchor, 1e-3f, $"zoom {zoom} spin {spin}");
                // a zoom in comes nearer the place by its share, out goes further; a turn alone keeps the height
                Assert.That((pos - target).magnitude, Is.EqualTo(far * (1f - zoom)).Within(far * 1e-3f), $"zoom {zoom} spin {spin}");
                if (zoom == 0f) Assert.That(pos.y, Is.EqualTo(HopCam.y).Within(1e-3f));
            }
        }

        [Test]
        public void NoHopLeavesTheGamesViewAndAPartHopGoesPartWay()
        {
            // catches: an offset at rest (the game's own view moved while nothing asked), or a pull that overshoots
            Vector3 ray = AirshipHopMath.Ray(HopRot, HopProj, new Vector2(0.62f, 0.54f));
            var target = new Vector3(18f, 0f, -55f);
            Assert.That(AirshipHopMath.Pose(HopCam, HopRot, ray, target, 0f, 0f, 0f, out var pos, out var rot), Is.True);
            Assert.That((pos - HopCam).magnitude, Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(rot, HopRot), Is.LessThan(1e-3f));
            float t = -HopCam.y / ray.y;
            Vector3 under = HopCam + ray * t;
            AirshipHopMath.Pose(HopCam, HopRot, ray, target, 0.5f, 0f, 0f, out pos, out _);
            Vector3 meet = pos + ray * t;
            Near(new Vector2(meet.x, meet.z), Vector2.Lerp(new Vector2(under.x, under.z), new Vector2(target.x, target.z), 0.5f), 1e-3f, "half way");
            // a ray that never meets the board (looking up) leaves the camera as it is
            Assert.That(AirshipHopMath.Pose(HopCam, HopRot, Vector3.up, target, 1f, 0.3f, 10f, out pos, out _), Is.False);
            Assert.That(pos, Is.EqualTo(HopCam));
        }

        [Test]
        public void TheViewsSpringLandsWithoutOvershootAndKeepsItsSpeedOnARetarget()
        {
            // catches: an under-damped spring (the view bounces past the place), one that never lands, a step length
            // that changes the path, or a retarget that zeroes the speed (a jerk when the keys step on)
            float a = 0f, va = 0f, b = 0f, vb = 0f, peak = 0f;
            for (int i = 0; i < 120; i++)
            {
                AirshipHopMath.Spring(ref a, ref va, 1f, 6.5f, 1f / 60f);
                if (i % 2 == 1) AirshipHopMath.Spring(ref b, ref vb, 1f, 6.5f, 1f / 30f);
                peak = Mathf.Max(peak, a);
            }
            Assert.That(a, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(peak, Is.LessThanOrEqualTo(1f + 1e-5f));
            Assert.That(b, Is.EqualTo(a).Within(1e-4f));

            float x = 0f, v = 0f;
            for (int i = 0; i < 12; i++) AirshipHopMath.Spring(ref x, ref v, 1f, 6.5f, 1f / 60f);
            float before = v;
            AirshipHopMath.Spring(ref x, ref v, 2f, 6.5f, 1e-4f);
            Assert.That(v, Is.EqualTo(before).Within(Mathf.Abs(before) * 0.01f + 1e-3f));
            Assert.That(before, Is.GreaterThan(0.5f));
        }

        [Test]
        public void AHeldViewCoastsToItsRestWithoutTurningBack()
        {
            // catches: a hold that stops the view dead (a jerk under the pointer), or one aimed at the old target or the
            // current value (the view carries on, then swings back under a resting pointer)
            const float omega = 6.5f;
            float x = 0f, v = 0f;
            for (int i = 0; i < 9; i++) AirshipHopMath.Spring(ref x, ref v, 1f, omega, 1f / 60f);
            Assert.That(v, Is.GreaterThan(0.5f), "moving when held");
            float rest = AirshipHopMath.RestOf(x, v, omega);
            Assert.That(rest, Is.GreaterThan(x).And.LessThan(1f), "ahead of the view, short of the old target");
            float last = x;
            for (int i = 0; i < 240; i++)
            {
                AirshipHopMath.Spring(ref x, ref v, rest, omega, 1f / 60f);
                Assert.That(v, Is.GreaterThanOrEqualTo(-1e-5f), "turned back at step " + i);
                Assert.That(x, Is.GreaterThanOrEqualTo(last - 1e-6f).And.LessThanOrEqualTo(rest + 1e-5f), "step " + i);
                last = x;
            }
            Assert.That(x, Is.EqualTo(rest).Within(1e-3f));
            // at rest, a hold is no move
            Assert.That(AirshipHopMath.RestOf(0.3f, 0f, omega), Is.EqualTo(0.3f));
            Assert.That(AirshipHopMath.RestOf(0.3f, 2f, 0f), Is.EqualTo(0.3f));
        }

        // ---------- the screen's faces ----------

        [Test]
        public void TheFacesTakeTheUisCjkFallbacksOnceAnyAreLoaded()
        {
            // catches: place names (the game's own text) drawn blank on a Japanese, Korean or Chinese game because the
            // screen's Latin faces have no fallback, or an empty list hung behind them (which also draws nothing)
            Assert.That(UiArt.FallbacksFor(null), Is.Null);
            Assert.That(UiArt.FallbacksFor(new List<UnityEngine.TextCore.Text.FontAsset>()), Is.Null);
            var cjk = new List<UnityEngine.TextCore.Text.FontAsset> { null };
            Assert.That(UiArt.FallbacksFor(cjk), Is.SameAs(cjk));
        }
    }
}
