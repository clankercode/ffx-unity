// FFXU (lane B463a, airship-world-map): the pure mechanics of the 3D world-map screen — easing,
// distance scale, edge fade, overlap resolution, directional picking, the heightfield sample, and
// the place/uv mapping. Red step: each rule test names the broken variant it would catch (the lane's
// REPORT runs them against a mutated core and records the failures).
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipMapTests
    {
        // ---------- easing ----------

        [Test]
        public void EaseConvergesWithoutOvershoot()
        {
            float v = 0f;
            for (int i = 0; i < 240; i++)
            {
                v = AirshipMapMath.Ease(v, 1f, 10f, 1f / 60f);
                Assert.LessOrEqual(v, 1f, "ease overshot its target at step " + i);
            }
            Assert.That(v, Is.GreaterThan(0.99f), "after 4 s at rate 10 the ease should be done");
        }

        [Test]
        public void EaseIsFrameRateIndependent()
        {
            // 0.3 s of easing as 3 long frames (a 10 fps hitch) and as 72 frames at 240 fps: same place,
            // still mid-ease (a frame-rate dependent step like k = rate*dt lands ~0.1 apart here).
            float coarse = 0f, fine = 0f;
            for (int i = 0; i < 3; i++) coarse = AirshipMapMath.Ease(coarse, 1f, 5f, 0.1f);
            for (int i = 0; i < 72; i++) fine = AirshipMapMath.Ease(fine, 1f, 5f, 1f / 240f);
            Assert.That(Mathf.Abs(coarse - fine), Is.LessThan(0.005f),
                "the same real time of easing must land in the same place at any frame rate");
            Assert.That(coarse, Is.EqualTo(1f - Mathf.Exp(-1.5f)).Within(0.005f), "and it is the exponential approach");
        }

        [Test]
        public void EaseNeverOvershootsOnALongFrame()
        {
            Assert.That(AirshipMapMath.Ease(0f, 1f, 10f, 0.1f), Is.LessThanOrEqualTo(1f), "a 100 ms hitch");
            Assert.That(AirshipMapMath.Ease(0f, 1f, 10f, 0.5f), Is.LessThanOrEqualTo(1f), "a half-second stall");
            Assert.That(AirshipMapMath.Ease(1f, 0f, 10f, 0.5f), Is.GreaterThanOrEqualTo(0f), "easing down too");
        }

        [Test]
        public void EaseDegenerateInputsAreSafe()
        {
            Assert.That(AirshipMapMath.Ease(0.25f, 1f, 10f, 0f), Is.EqualTo(0.25f), "dt=0 keeps the value");
            Assert.That(AirshipMapMath.Ease(0.25f, 1f, 0f, 0.016f), Is.EqualTo(1f), "rate=0 snaps to the target");
        }

        // ---------- distance scale / edge fade ----------

        [Test]
        public void DistanceScaleGrowsComingInAndClamps()
        {
            Assert.That(AirshipMapMath.DistanceScale(100f, 100f, 0.7f, 1.8f), Is.EqualTo(1f));
            Assert.That(AirshipMapMath.DistanceScale(50f, 100f, 0.7f, 1.8f), Is.EqualTo(1.8f), "half distance hits the cap");
            Assert.That(AirshipMapMath.DistanceScale(80f, 100f, 0.7f, 1.8f), Is.EqualTo(1.25f).Within(1e-4f));
            Assert.That(AirshipMapMath.DistanceScale(1000f, 100f, 0.7f, 1.8f), Is.EqualTo(0.7f), "far away hits the floor");
            Assert.That(AirshipMapMath.DistanceScale(0f, 100f, 0.7f, 1.8f), Is.EqualTo(1f), "zero distance is safe");
        }

        [Test]
        public void EdgeFadeIsOneInsideAndZeroOutside()
        {
            Assert.That(AirshipMapMath.EdgeFade(new Vector2(960f, 540f), 1920f, 1080f, 60f), Is.EqualTo(1f));
            Assert.That(AirshipMapMath.EdgeFade(new Vector2(-10f, 540f), 1920f, 1080f, 60f), Is.EqualTo(0f));
            // Half a margin from the left edge fades to one half.
            Assert.That(AirshipMapMath.EdgeFade(new Vector2(30f, 540f), 1920f, 1080f, 60f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(AirshipMapMath.EdgeFade(new Vector2(100f, 100f), 0f, 1080f, 60f), Is.EqualTo(0f), "degenerate size fades out");
        }

        // ---------- overlap resolution ----------

        [Test]
        public void LowerPriorityLabelShiftsClearOfHigher()
        {
            var rects = new[] { new Rect(100f, 100f, 80f, 20f), new Rect(120f, 110f, 80f, 20f) };
            var prio = new[] { 2, 0 }; // rect 0 is Active, rect 1 is Idle
            var off = new float[2];
            var crowded = new bool[2];
            AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 90f);
            Assert.That(off[0], Is.EqualTo(0f), "the higher priority label never moves");
            Assert.That(off[1], Is.GreaterThan(0f), "the idle label shifts down");
            var moved = new Rect(rects[1].x, rects[1].y + off[1], rects[1].width, rects[1].height);
            Assert.False(moved.Overlaps(rects[0]), "after the shift the rects are disjoint");
            Assert.False(crowded[1], "a cleared label is not crowded");
        }

        [Test]
        public void LabelIsCrowdedWhenTheShiftBudgetRunsOut()
        {
            var rects = new[] { new Rect(0f, 0f, 200f, 200f), new Rect(50f, 50f, 80f, 20f) };
            var prio = new[] { 3, 0 };
            var off = new float[2];
            var crowded = new bool[2];
            AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 40f);
            Assert.That(off[1], Is.EqualTo(40f), "shift clamps at the budget");
            Assert.True(crowded[1], "still overlapping after the budget means crowded");
        }

        [Test]
        public void EqualPriorityLabelsNeverMoveEachOther()
        {
            var rects = new[] { new Rect(0f, 0f, 80f, 20f), new Rect(10f, 10f, 80f, 20f) };
            var prio = new[] { 0, 0 };
            var off = new float[2];
            var crowded = new bool[2];
            AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 90f);
            Assert.That(off[0], Is.EqualTo(0f));
            Assert.That(off[1], Is.EqualTo(0f), "deterministic rule: only strictly higher priorities push");
        }

        // ---------- picking ----------

        [Test]
        public void DirectionalPickTakesTheNearestInTheCone()
        {
            var pts = new[] { new Vector2(100f, 100f), new Vector2(300f, 110f), new Vector2(100f, 300f), new Vector2(500f, 100f) };
            Assert.That(AirshipMapMath.PickInDirection(pts[0], Vector2.right, pts, null), Is.EqualTo(1), "near right wins over far right");
            Assert.That(AirshipMapMath.PickInDirection(pts[0], Vector2.up, pts, null), Is.EqualTo(2), "screen y down: up vector (0,1) means toward larger y");
            Assert.That(AirshipMapMath.PickInDirection(pts[0], Vector2.left, pts, null), Is.EqualTo(-1), "nothing to the left");
        }

        [Test]
        public void DirectionalPickRejectsOutsideThe45Cone()
        {
            var from = new Vector2(0f, 0f);
            var pts = new[] { from, new Vector2(100f, 100f), new Vector2(30f, 80f) }; // 45.0° (141 px) and 69.4° (85 px)
            Assert.That(AirshipMapMath.PickInDirection(from, Vector2.right, pts, null), Is.EqualTo(1),
                "the 45° point is in; the 69° point is out of the cone even though it is nearer");
        }

        [Test]
        public void PicksRespectSelectability()
        {
            var pts = new[] { new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(200f, 0f) };
            var sel = new[] { true, false, true };
            Assert.That(AirshipMapMath.PickInDirection(pts[0], Vector2.right, pts, sel), Is.EqualTo(2), "skips the locked one");
            Assert.That(AirshipMapMath.PickNearest(new Vector2(95f, 3f), pts, sel, 40f), Is.EqualTo(-1), "nearest is locked; next is out of radius");
            Assert.That(AirshipMapMath.PickNearest(new Vector2(190f, 5f), pts, sel, 40f), Is.EqualTo(2));
            Assert.That(AirshipMapMath.PickNearest(new Vector2(400f, 0f), pts, sel, 40f), Is.EqualTo(-1), "radius enforced");
        }

        // ---------- heightfield ----------

        private static List<Vector3> HillPoints()
        {
            var pts = new List<Vector3>();
            for (int i = 0; i <= 10; i++)
            for (int j = 0; j <= 10; j++)
            {
                float x = i * 10f, z = j * 10f;
                float dx = x - 50f, dz = z - 50f;
                float y = Mathf.Max(0f, 20f - 0.02f * (dx * dx + dz * dz));
                pts.Add(new Vector3(x, y, z));
            }
            return pts;
        }

        [Test]
        public void SampleHeightfieldFindsTheHill()
        {
            Assert.True(AirshipMapWorld.SampleHeightfield(HillPoints(), 16, 0.12f, out var heights, out var sea));
            Assert.That(heights.Length, Is.EqualTo(256));
            Assert.That(sea, Is.EqualTo(0.12f));
            var world = new AirshipMapWorld { GridN = 16, Heights = heights, SeaLevel = sea };
            Assert.That(world.HeightAt(0.5f, 0.5f), Is.GreaterThan(0.8f), "the hilltop is the highest ground");
            Assert.That(world.HeightAt(0.02f, 0.02f), Is.LessThan(sea), "the corners are under water");
        }

        [Test]
        public void SampleHeightfieldRefusesUnusableInput()
        {
            Assert.False(AirshipMapWorld.SampleHeightfield(new List<Vector3>(), 16, 0.12f, out _, out _), "no points");
            var flat = new List<Vector3>();
            for (int i = 0; i < 16; i++) flat.Add(new Vector3(i * 10f, 0f, i * 10f));
            Assert.False(AirshipMapWorld.SampleHeightfield(flat, 16, 0.12f, out _, out _), "a flat plane has no height span");
            Assert.False(AirshipMapWorld.SampleHeightfield(HillPoints(), 3, 0.12f, out _, out _), "grid too small");
            Assert.False(AirshipMapWorld.HasLand(new float[0], 0.1f));
            Assert.True(AirshipMapWorld.HasLand(new[] { 0f, 0.5f }, 0.1f));
        }

        [Test]
        public void SampleHeightfieldSkipsNonFinitePoints()
        {
            var pts = HillPoints();
            pts.Add(new Vector3(float.NaN, 0f, 0f));
            pts.Add(new Vector3(0f, float.PositiveInfinity, 0f));
            Assert.True(AirshipMapWorld.SampleHeightfield(pts, 16, 0.12f, out _, out _),
                "one bad vertex must not poison the whole read");
        }

        [Test]
        public void ProceduralHeightsHaveLandAboveTheSea()
        {
            var h = AirshipMapWorld.ProceduralHeights(64);
            Assert.True(AirshipMapWorld.HasLand(h, 0.12f));
        }

        [Test]
        public void HeightAtBilinearAndClamps()
        {
            var world = new AirshipMapWorld { GridN = 2, SeaLevel = 0.1f, Heights = new[] { 0f, 1f, 1f, 0f } };
            Assert.That(world.HeightAt(0.5f, 0.5f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(world.HeightAt(0f, 0f), Is.EqualTo(0f));
            Assert.That(world.HeightAt(1f, 0f), Is.EqualTo(1f));
            Assert.That(world.HeightAt(2f, -1f), Is.EqualTo(1f), "outside the square clamps to the edge");
            var empty = new AirshipMapWorld { GridN = 64, SeaLevel = 0.1f, Heights = new float[0] };
            Assert.That(empty.HeightAt(0.5f, 0.5f), Is.EqualTo(0.1f), "an empty grid reads as sea level");
        }

        // ---------- coordinates / places ----------

        [Test]
        public void UvWorldRoundTrips()
        {
            Vector3 w = AirshipMapMath.UvToWorld(new Vector2(0.25f, 0.75f), 7f, 100f);
            Assert.That(w.x, Is.EqualTo(-25f).Within(1e-4f));
            Assert.That(w.z, Is.EqualTo(25f).Within(1e-4f));
            Assert.That(w.y, Is.EqualTo(7f));
            Vector2 back = AirshipMapMath.WorldToUv(w, 100f);
            Assert.That(back.x, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(back.y, Is.EqualTo(0.75f).Within(1e-4f));
        }

        [Test]
        public void SearchToUvUsesTheBoardFrameAndClamps()
        {
            // The Search display shows X = |x|, Y = |z| of a point on the board (x 0..80, z -80..0); the terrain's v runs
            // north with z. Y = 0 is the board's north edge (z = 0, v = 1), Y = 80 its south edge (v = 0).
            // Red: the old v = Y / 80 put Y = 0 at the south edge, mirroring every place against the land.
            Assert.That(AirshipMapMath.SearchToUv(0, 0), Is.EqualTo(new Vector2(0f, 1f)));
            Assert.That(AirshipMapMath.SearchToUv(80, 80), Is.EqualTo(new Vector2(1f, 0f)));
            Assert.That(AirshipMapMath.SearchToUv(40, 20), Is.EqualTo(new Vector2(0.5f, 0.75f)));
            Vector2 over = AirshipMapMath.SearchToUv(200, -5);
            Assert.That(over.x, Is.EqualTo(1f), "beyond the display square clamps in");
            Assert.That(over.y, Is.EqualTo(1f));
            Assert.That(AirshipMapMath.SearchToUv(14, 60), Is.EqualTo(AirshipMapMath.FieldToUv(14f, -60f)),
                "a Search place and the board point it names share one uv");
        }

        /// <summary>A board-shaped scene like map 382's (B463a probe): the land inside x 4..76, z -77..-7 with relief,
        /// a hill in the north-west quarter; a flat board plane at y 0 over the square; a wider flat sea at y -2.</summary>
        private static List<Vector3> BoardScene(bool withPlanes)
        {
            var pts = new List<Vector3>();
            for (int i = 0; i <= 36; i++)
            for (int j = 0; j <= 35; j++)
            {
                float x = 4f + i * 2f, z = -77f + j * 2f;
                float dx = x - 20f, dz = z + 20f;
                pts.Add(new Vector3(x, Mathf.Max(0f, 2f - 0.01f * (dx * dx + dz * dz)), z));
            }
            if (withPlanes)
            {
                for (int i = 0; i <= 8; i++)
                for (int j = 0; j <= 8; j++)
                {
                    pts.Add(new Vector3(i * 10f, 0f, -j * 10f));
                    pts.Add(new Vector3(-80f + i * 30f, -2f, -160f + j * 30f));
                }
            }
            return pts;
        }

        [Test]
        public void TheLiveReadSamplesOnTheBoardFrameThePlacesUse()
        {
            // Red: framing on the points' own range (old SampleHeightfield; the 240-wide sea plane is among them) puts
            // the land in the middle ninth, so the place at the hill (Search 20, 20 = field 20, -20) reads open sea;
            // and the old v = Y / 80 puts that place at field (20, -60), far from the hill.
            Assert.True(AirshipMapWorld.SampleBoard(BoardScene(true), 32, 0.12f, out var h, out var sea));
            var world = new AirshipMapWorld { GridN = 32, Heights = h, SeaLevel = sea };
            Vector2 hill = AirshipMapMath.SearchToUv(20, 20);
            Assert.That(world.HeightAt(hill.x, hill.y), Is.GreaterThan(0.8f), "the hill is under the place that names it");
            Assert.True(AirshipMapWorld.SampleBoard(BoardScene(false), 32, 0.12f, out var land, out _));
            var landOnly = new AirshipMapWorld { GridN = 32, Heights = land, SeaLevel = sea };
            Vector2 far = AirshipMapMath.SearchToUv(70, 70);
            Assert.That(landOnly.HeightAt(far.x, far.y), Is.LessThan(sea), "the opposite corner is low ground");
            Assert.That(landOnly.HeightAt(hill.x, hill.y), Is.GreaterThan(0.8f));
        }

        [Test]
        public void PointsOutsideTheBoardDoNotMoveTheLand()
        {
            // The wider sea plane under map 382 spans x -80..160, z -160..80. Framed on all points (the live bug) the
            // land shrank into one corner; framed on the board it stays put and the outside points are dropped.
            var inside = BoardScene(false);
            var all = BoardScene(true);
            Assert.True(AirshipMapWorld.SampleBoard(inside, 32, 0.12f, out var a, out _));
            Assert.True(AirshipMapWorld.SampleBoard(all, 32, 0.12f, out var b, out _));
            var wa = new AirshipMapWorld { GridN = 32, Heights = a, SeaLevel = 0.12f };
            var wb = new AirshipMapWorld { GridN = 32, Heights = b, SeaLevel = 0.12f };
            Vector2 hill = AirshipMapMath.FieldToUv(20f, -20f);
            Assert.That(wb.HeightAt(hill.x, hill.y), Is.EqualTo(wa.HeightAt(hill.x, hill.y)).Within(0.25f),
                "the hill keeps its place and most of its height");
            Assert.That(wb.HeightAt(hill.x, hill.y), Is.GreaterThan(0.5f));
        }

        [Test]
        public void FlatPlanesAreNotTerrain()
        {
            // B463a probe, map 382: part 0 board 80 x 0 x 80, part 1 land 72 x 2 x 70, part 2 sea 240 x 0 x 240.
            Assert.False(AirshipMapWorld.IsTerrainPart(new Bounds(new Vector3(40f, 0f, -40f), new Vector3(80f, 0f, 80f))), "board");
            Assert.True(AirshipMapWorld.IsTerrainPart(new Bounds(new Vector3(40f, 1f, -42f), new Vector3(72f, 2f, 70f))), "land");
            Assert.False(AirshipMapWorld.IsTerrainPart(new Bounds(new Vector3(40f, -2f, -40f), new Vector3(240f, 0f, 240f))), "sea");
            Assert.False(AirshipMapWorld.IsTerrainPart(new Bounds(Vector3.zero, new Vector3(float.NaN, 1f, 1f))), "non-finite");
            Assert.False(AirshipMapWorld.IsTerrainPart(new Bounds(Vector3.zero, Vector3.zero)), "empty");
        }

        [Test]
        public void SearchPlacesOnLandCountsOnlyMeasuredPlaces()
        {
            var places = AirshipMapData.BuildPlaces(0x07f5, null);
            var land = new AirshipMapWorld { GridN = 2, SeaLevel = 0.1f, Heights = new[] { 1f, 1f, 1f, 1f }, Places = places };
            Assert.That(AirshipMapData.SearchPlacesOnLand(land, out int n), Is.EqualTo(6));
            Assert.That(n, Is.EqualTo(6), "the 3 password rows have no measured place");
            var sea = new AirshipMapWorld { GridN = 2, SeaLevel = 0.1f, Heights = new float[4], Places = places };
            Assert.That(AirshipMapData.SearchPlacesOnLand(sea, out _), Is.Zero);
        }

        // ---------- mouse hover ----------

        [Test]
        public void AStillPointerKeepsTheHoverTheKeysGave()
        {
            // Live run (B463a, local-box): the self-test set the hover on search_1, then the resting pointer took it back
            // to "nothing under me" every frame, and the label never settled. Only a moving pointer hovers.
            var p = new Vector2(400f, 300f);
            Assert.That(AirshipMapMath.PointerHover(p, p, current: 3, underPointer: -1), Is.EqualTo(3), "still pointer");
            Assert.That(AirshipMapMath.PointerHover(p + new Vector2(0.2f, 0.2f), p, 3, -1), Is.EqualTo(3), "sub-pixel jitter");
            Assert.That(AirshipMapMath.PointerHover(p + new Vector2(5f, 0f), p, 3, -1), Is.EqualTo(-1), "moved off");
            Assert.That(AirshipMapMath.PointerHover(p + new Vector2(5f, 0f), p, 3, 5), Is.EqualTo(5), "moved onto another");
            Assert.That(AirshipMapMath.PointerHover(p, null, 3, 5), Is.EqualTo(5), "first frame open: the pointer's place counts");
        }

        [Test]
        public void TheSelfTestMaskKeepsOnlyDiscoverableBits()
        {
            // --airship-map-mask gives the some-found still from developer save 108 (all found); a bit outside the
            // nine discoverable ones would ask the cheat seam for a place the game never lets the player find.
            Assert.That(AirshipMapSelfTest.ParseMask("0x385"), Is.EqualTo(0x385u & 0x7f5u));
            Assert.That(AirshipMapSelfTest.ParseMask("7F5"), Is.EqualTo(0x7f5u));
            Assert.That(AirshipMapSelfTest.ParseMask("0xffff"), Is.EqualTo(0x7f5u), "only the 9 discoverable bits");
            Assert.That(AirshipMapSelfTest.ParseMask("0x0"), Is.EqualTo(0u), "none found is a real request");
            Assert.That(AirshipMapSelfTest.ParseMask(null), Is.Null);
            Assert.That(AirshipMapSelfTest.ParseMask("zz"), Is.Null, "unreadable keeps the save's own mask");
        }

        [Test]
        public void BuildPlacesReadsTheMaskAndMapsBits()
        {
            var places = AirshipMapData.BuildPlaces(1 << 0, null);
            Assert.That(places.Length, Is.EqualTo(9), "the catalog has 9 discoverable places");
            bool search1Found = false, othersAllLocked = true;
            foreach (var p in places)
            {
                Assert.False(string.IsNullOrEmpty(p.Id), "every place has an id");
                Assert.False(string.IsNullOrEmpty(p.Name), "with no game text the id stands in for the name");
                Assert.Greater(p.Map, 0, "every discoverable bit has a landing map");
                Assert.GreaterOrEqual(p.Uv.x, 0f); Assert.LessOrEqual(p.Uv.x, 1f);
                Assert.GreaterOrEqual(p.Uv.y, 0f); Assert.LessOrEqual(p.Uv.y, 1f);
                if (p.Bit == 0) search1Found = p.Found;
                else othersAllLocked &= !p.Found;
            }
            Assert.True(search1Found, "bit 0 set means found");
            Assert.True(othersAllLocked, "no other bit set means locked");
            var none = AirshipMapData.BuildPlaces(-1, null);
            foreach (var p in none) Assert.False(p.Found, "mask -1 (no game) means nothing is found");
        }

        [Test]
        public void PlaceFactsMatchTheApi17Catalog()
        {
            var api = FFXU.Modding.ModAirshipDestinations.All;
            var mine = AirshipMapData.Destinations;
            Assert.That(mine.Length, Is.EqualTo(api.Length), "same number of places as the Lua API catalog");
            for (int i = 0; i < api.Length; i++)
            {
                Assert.That(mine[i].Id, Is.EqualTo(api[i].Id), "id of place " + i);
                Assert.That(mine[i].Bit, Is.EqualTo(api[i].Bit), "bit of " + api[i].Id);
                Assert.That(mine[i].IsPassword, Is.EqualTo(api[i].IsPassword), "kind of " + api[i].Id);
                Assert.That(mine[i].SearchX, Is.EqualTo(api[i].SearchX), "Search x of " + api[i].Id);
                Assert.That(mine[i].SearchY, Is.EqualTo(api[i].SearchY), "Search y of " + api[i].Id);
                Assert.That(mine[i].PasswordNum, Is.EqualTo(api[i].PasswordNum), "password of " + api[i].Id);
            }
            int mask = 0;
            foreach (var d in mine) mask |= 1 << d.Bit;
            Assert.That((uint)mask, Is.EqualTo(FFXU.Modding.ModAirshipDestinations.AllMask), "bits cover the discoverable mask");
        }

        [Test]
        public void MapForBitMatchesTheDisassemblyTable()
        {
            Assert.That(AirshipMapData.MapForBit(0), Is.EqualTo(49));
            Assert.That(AirshipMapData.MapForBit(2), Is.EqualTo(258));
            Assert.That(AirshipMapData.MapForBit(7), Is.EqualTo(22));
            Assert.That(AirshipMapData.MapForBit(8), Is.EqualTo(58));
            Assert.That(AirshipMapData.MapForBit(9), Is.EqualTo(254));
            Assert.That(AirshipMapData.MapForBit(10), Is.EqualTo(137));
            Assert.That(AirshipMapData.MapForBit(5), Is.EqualTo(92));
            Assert.That(AirshipMapData.MapForBit(4), Is.EqualTo(21));
            Assert.That(AirshipMapData.MapForBit(6), Is.EqualTo(21));
            Assert.That(AirshipMapData.MapForBit(1), Is.EqualTo(-1), "unused bits have no landing map");
        }

        // ---------- label runtime ----------

        private static void StepFor(AirshipLabelRuntime label, AirshipMapLook look, bool found, float seconds)
        {
            float dt = 1f / 60f;
            for (int i = 0; i < seconds * 60; i++) label.Step(look, found, 1f, 1f, dt);
        }

        [Test]
        public void LabelStatesSettleToOrderedSizesAndAlphas()
        {
            var look = AirshipMapLook.Greybox();
            var idle = new AirshipLabelRuntime { State = AirshipLabelState.Idle };
            var hover = new AirshipLabelRuntime { State = AirshipLabelState.Hover };
            var active = new AirshipLabelRuntime { State = AirshipLabelState.Active };
            var locked = new AirshipLabelRuntime { State = AirshipLabelState.Active };
            StepFor(idle, look, true, 2f);
            StepFor(hover, look, true, 2f);
            StepFor(active, look, true, 2f);
            StepFor(locked, look, false, 2f);
            Assert.That(Mathf.Abs(idle.Scale - 1f), Is.LessThan(0.01f), "idle scale is the reference");
            Assert.Greater(hover.Scale, idle.Scale, "hover grows over idle");
            Assert.Greater(active.Scale, hover.Scale, "active grows over hover");
            Assert.Greater(active.Alpha, idle.Alpha, "active is brighter than idle");
            Assert.Less(locked.Alpha, idle.Alpha, "a not-found place reads quietest even when its state says Active");
            Assert.That(Mathf.Abs(active.Alpha - 1f), Is.LessThan(0.01f));
        }

        [Test]
        public void LabelEasesNeverPopOrOvershootOnStateChange()
        {
            var look = AirshipMapLook.Greybox();
            var label = new AirshipLabelRuntime { State = AirshipLabelState.Idle };
            StepFor(label, look, true, 2f);
            float idleScale = label.Scale, idleAlpha = label.Alpha;
            label.State = AirshipLabelState.Active;
            for (int i = 0; i < 120; i++)
            {
                label.Step(look, true, 1f, 1f, 1f / 60f);
                Assert.LessOrEqual(label.Scale, 1.36f, "scale stays under the active/idle size ratio during the ease");
                Assert.LessOrEqual(label.Alpha, 1.001f, "alpha never overshoots 1");
            }
            Assert.Greater(label.Scale, idleScale + 0.3f, "the ease really reaches the active size");
            Assert.Greater(label.Alpha, idleAlpha + 0.3f);
        }

        [Test]
        public void StyleForPrefersLockedAndPrioritiesOrder()
        {
            var look = AirshipMapLook.Greybox();
            Assert.That(look.StyleFor(AirshipLabelState.Active, false).SizePx, Is.EqualTo(look.Locked.SizePx));
            Assert.That(look.StyleFor(AirshipLabelState.Selected, true).SizePx, Is.EqualTo(look.Selected.SizePx));
            Assert.Less(AirshipMapMath.Priority(AirshipLabelState.Selected, false),
                AirshipMapMath.Priority(AirshipLabelState.Idle, true), "locked yields to everything");
            Assert.Greater(AirshipMapMath.Priority(AirshipLabelState.Selected, true),
                AirshipMapMath.Priority(AirshipLabelState.Active, true));
            Assert.Greater(AirshipMapMath.Priority(AirshipLabelState.Active, true),
                AirshipMapMath.Priority(AirshipLabelState.Hover, true));
            Assert.Greater(AirshipMapMath.Priority(AirshipLabelState.Hover, true),
                AirshipMapMath.Priority(AirshipLabelState.Idle, true));
        }

        // ---------- occlusion ----------

        [Test]
        public void AnchorBehindATallRidgeIsOccludedAndAboveIsNot()
        {
            // 16x16 grid, ridge across the middle rows.
            int n = 16;
            var h = new float[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                h[y * n + x] = (y >= 6 && y <= 9) ? 1f : 0f;
            var world = new AirshipMapWorld { GridN = n, Heights = h, SeaLevel = 0.1f };
            Vector2 ToUv(Vector3 p) => new Vector2(p.x / 100f, p.z / 100f);
            float ToY(float hh) => hh * 10f;
            var camera = new Vector3(50f, 3f, 0f);
            Assert.True(AirshipMapMath.AnchorOccluded(world, camera, new Vector3(50f, 1f, 95f), ToUv, ToY),
                "a low anchor past the ridge is hidden by it");
            Assert.False(AirshipMapMath.AnchorOccluded(world, new Vector3(50f, 30f, 0f), new Vector3(50f, 20f, 95f), ToUv, ToY),
                "a high ray over the ridge sees its anchor");
        }
    }
}
