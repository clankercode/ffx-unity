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
        public void EqualPriorityLabelsAreSeparatedByIndex()
        {
            // Step J (live382: search_4 and search_5, both Idle, drawn over each other with neither crowded): within a
            // priority the lower index is placed first and the other moves clear of it.
            var rects = new[] { new Rect(0f, 0f, 80f, 20f), new Rect(10f, 10f, 80f, 20f) };
            var prio = new[] { 0, 0 };
            var off = new float[2];
            var crowded = new bool[2];
            AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 90f);
            Assert.That(off[0], Is.EqualTo(0f), "the lower index keeps its place");
            Assert.That(off[1], Is.EqualTo(10f), "the other moves down just clear of it");
            Assert.False(crowded[0] || crowded[1], "both readable");
        }

        [Test]
        public void ALabelIsPlacedAfterEveryLabelThatOutranksIt()
        {
            // Index order placed label 0 against label 1's first place; label 1 then moved (clear of 2) onto label 0 and
            // neither was crowded. Rank order places 2, then 1 against 2's final place, then 0 against both.
            var rects = new[] { new Rect(0f, 100f, 80f, 20f), new Rect(0f, 90f, 80f, 20f), new Rect(0f, 85f, 80f, 20f) };
            var prio = new[] { 0, 1, 2 };
            var off = new float[3];
            var crowded = new bool[3];
            AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 90f);
            Assert.That(off[2], Is.EqualTo(0f), "the top label never moves");
            Assert.That(UnresolvedPairs(rects, off, crowded), Is.EqualTo(0));
            Assert.That(rects[1].y + off[1], Is.EqualTo(105f), "label 1 sits just under label 2");
            Assert.That(rects[0].y + off[0], Is.EqualTo(125f), "label 0 just under label 1's final place");
        }

        [Test]
        public void NoTwoLabelsAreLeftOverlappingUnlessOneIsCrowded()
        {
            // The class: many labels of every priority (locked -1 .. Selected 3) piled into a small area, many seeds. Every
            // overlapping pair after the resolve has its lower-ranked label crowded; the top-ranked label never moves.
            var rnd = new System.Random(463);
            for (int round = 0; round < 200; round++)
            {
                int n = 2 + rnd.Next(25);
                var rects = new Rect[n];
                var prio = new int[n];
                for (int i = 0; i < n; i++)
                {
                    rects[i] = new Rect(rnd.Next(0, 160), rnd.Next(0, 120), 40 + rnd.Next(80), 14 + rnd.Next(16));
                    prio[i] = rnd.Next(-1, 4);
                }
                var off = new float[n];
                var crowded = new bool[n];
                AirshipMapMath.ResolveOverlaps(rects, prio, off, crowded, 90f);
                Assert.That(UnresolvedPairs(rects, off, crowded), Is.EqualTo(0), "round " + round);
                int top = 0;
                for (int i = 1; i < n; i++) if (prio[i] > prio[top]) top = i;
                Assert.That(off[top], Is.EqualTo(0f), "round " + round + ": the top-ranked label moved");
                for (int i = 0; i < n; i++)
                    Assert.That(off[i], Is.InRange(0f, 90f), "round " + round + ": shift within the budget");
            }
        }

        private static int UnresolvedPairs(Rect[] rects, float[] off, bool[] crowded)
        {
            int bad = 0;
            for (int i = 0; i < rects.Length; i++)
            for (int j = i + 1; j < rects.Length; j++)
            {
                var a = new Rect(rects[i].x, rects[i].y + off[i], rects[i].width, rects[i].height);
                var b = new Rect(rects[j].x, rects[j].y + off[j], rects[j].width, rects[j].height);
                if (a.Overlaps(b) && !crowded[i] && !crowded[j]) bad++;
            }
            return bad;
        }

        [Test]
        public void PlaceLabelsCarryNoThemeMargin()
        {
            // Step J (live: every label drawn 3.4 px from its layout rect at 1280x720 and 1680x720): the default theme puts
            // a margin on Label, and an absolute element's box starts after its margin. Place labels set it to zero.
            var label = AirshipMapView.MakePlaceLabel("Besaid");
            var sides = new[] { label.style.marginLeft, label.style.marginTop, label.style.marginRight, label.style.marginBottom };
            foreach (var m in sides)
            {
                // an inline value has keyword Undefined; Null would leave the theme's margin in force
                Assert.That(m.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Undefined), "set inline, not left to the theme");
                Assert.That(m.value.value, Is.EqualTo(0f));
            }
            Assert.That(label.style.position.value, Is.EqualTo(UnityEngine.UIElements.Position.Absolute));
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

        [Test]
        public void ACoastalPlaceReadsLandWithinOneCell()
        {
            // Review: search_2 (X 72, Y 36) sits in the open sea on the live board while the other five Search
            // places read land, and the count alone passed the self-test. HeightAt at the exact uv is a bilinear
            // blend of the four surrounding cells, so a place on a coast diagonal reads sea though its own cell
            // or a neighbour is land. OnLand (one cell of slack, every place checked) is the class rule; the
            // exact-height read still judges placement (the census's HeightAt seam).
            const int n = 64;
            var h = new float[n * n];
            // Coast diagonal: uv (0.89, 0.55) -> grid (56.07, 34.65); the one land cell (57, 35) carries only
            // weight 0.07*0.65 of the bilinear blend, so the exact point reads sea though land is one cell away.
            h[35 * n + 57] = 1f;
            var world = new AirshipMapWorld { GridN = n, SeaLevel = 0.1f, Heights = h };
            Vector2 uv = new Vector2(0.89f, 0.55f);
            Assert.That(world.HeightAt(uv.x, uv.y), Is.LessThanOrEqualTo(world.SeaLevel),
                "the exact point blends to sea at the coast diagonal");
            Assert.That(AirshipMapData.OnLand(world, uv), Is.True, "land within one cell counts as on land");

            var open = new AirshipMapWorld { GridN = n, SeaLevel = 0.1f, Heights = new float[n * n] };
            Assert.That(AirshipMapData.OnLand(open, uv), Is.False, "open sea is not land");

            // the census: every one of the six measured places is checked, each by name
            var places = AirshipMapData.BuildPlaces(0x07f5, null);
            var coast = new AirshipMapWorld { GridN = 2, SeaLevel = 0.1f, Heights = new[] { 1f, 1f, 1f, 1f }, Places = places };
            Assert.That(AirshipMapData.SearchPlacesOnLand(coast, out _), Is.EqualTo(6));
            var wet = new AirshipMapWorld { GridN = 2, SeaLevel = 0.1f, Heights = new float[4], Places = places };
            Assert.That(AirshipMapData.SearchPlacesOnLand(wet, out _), Is.Zero);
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

        // One place table (lead note): the API-17 catalog is built from AirshipMapData.Destinations, so this checks
        // the build carries every field across, and the one table's facts that the Lua API's text lookups rely on.
        [Test]
        public void Api17CatalogIsBuiltFromTheOnePlaceTable()
        {
            var api = FFXU.Modding.ModAirshipDestinations.All;
            var mine = AirshipMapData.Destinations;
            Assert.That(api.Length, Is.EqualTo(mine.Length), "the Lua API catalog has every place of the one table");
            for (int i = 0; i < mine.Length; i++)
            {
                string id = mine[i].Id;
                Assert.That(api[i].Id, Is.EqualTo(id), "id of place " + i);
                Assert.That(api[i].Bit, Is.EqualTo(mine[i].Bit), "bit of " + id);
                Assert.That(api[i].IsPassword, Is.EqualTo(mine[i].IsPassword), "kind of " + id);
                Assert.That(api[i].SearchX, Is.EqualTo(mine[i].SearchX), "Search x of " + id);
                Assert.That(api[i].SearchY, Is.EqualTo(mine[i].SearchY), "Search y of " + id);
                Assert.That(api[i].PasswordNum, Is.EqualTo(mine[i].PasswordNum), "password of " + id);
                Assert.That(api[i].HikuMessageIndex, Is.EqualTo(mine[i].HikuMessageIndex), "message index of " + id);
                Assert.That(api[i].MacroPlaceKey, Is.EqualTo(mine[i].MacroPlaceKey), "place-name key of " + id);
                Assert.That(api[i].Suffix, Is.EqualTo(mine[i].Suffix), "suffix of " + id);
            }
            int mask = 0;
            foreach (var d in mine) mask |= 1 << d.Bit;
            Assert.That((uint)mask, Is.EqualTo(FFXU.Modding.ModAirshipDestinations.AllMask), "bits cover the discoverable mask");
            // hiku2100's message layout: discovery lines 14..19 for the 6 Search places, password text 8..10.
            for (int i = 0; i < mine.Length; i++)
            {
                var d = mine[i];
                if (d.IsPassword)
                {
                    Assert.That(d.HikuMessageIndex, Is.EqualTo(7 + d.PasswordNum), "password text index of " + d.Id);
                    Assert.That(d.MacroPlaceKey, Is.Not.Null.And.Not.Empty, "place-name key of " + d.Id);
                    Assert.That(d.SearchX + d.SearchY, Is.EqualTo(0), "no Search position for " + d.Id);
                }
                else
                {
                    Assert.That(d.HikuMessageIndex, Is.EqualTo(14 + i), "discovery line index of " + d.Id);
                    Assert.That(d.MacroPlaceKey, Is.Null, "no place-name key for " + d.Id);
                    Assert.That(d.Suffix, Is.Empty, "no suffix for " + d.Id);
                }
            }
            // The two password places in the same room are told apart only by their suffix.
            Assert.That(mine[7].MacroPlaceKey, Is.EqualTo(mine[8].MacroPlaceKey));
            Assert.That(mine[7].Suffix, Is.Not.EqualTo(mine[8].Suffix), "password_2 and password_3 differ by suffix");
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

        // ---------- step H: panel units, the overview, the land's triangles, the sea from the board ----------

        [Test]
        public void LabelRectsAreWrittenInPanelUnitsNotPixels()
        {
            // Live run 382 (step G): 1280 x 720 screen, interface scale 1.25 -> the panel is 1024 x 576 units. A label laid
            // out at screen (640, 360) 100 x 30 px must be styled at panel (512, 288) 80 x 24. Red (panel-units): the rect
            // written unchanged drew every label at 1.25x its place, away from its pin.
            var panel = new Vector2(1024f, 576f);
            var screen = new Vector2(1280f, 720f);
            Rect p = AirshipMapMath.ScreenToPanelRect(new Rect(640f, 360f, 100f, 30f), panel, screen);
            Assert.That(p.x, Is.EqualTo(512f).Within(1e-3f));
            Assert.That(p.y, Is.EqualTo(288f).Within(1e-3f));
            Assert.That(p.width, Is.EqualTo(80f).Within(1e-3f));
            Assert.That(p.height, Is.EqualTo(24f).Within(1e-3f));
            Rect back = AirshipMapMath.PanelToScreenRect(p, panel, screen);
            Assert.That(back.x, Is.EqualTo(640f).Within(1e-3f), "panel -> screen is the inverse");
            Assert.That(back.height, Is.EqualTo(30f).Within(1e-3f));
            Rect same = AirshipMapMath.ScreenToPanelRect(new Rect(1f, 2f, 3f, 4f), Vector2.zero, screen);
            Assert.That(same, Is.EqualTo(new Rect(1f, 2f, 3f, 4f)), "an unlaid panel passes the rect through");
        }

        [Test]
        public void OrbitOffsetLooksFromTheSouthAtItsElevation()
        {
            Vector3 o = AirshipMapMath.OrbitOffset(0f, 50f, 100f);
            Assert.That(o.magnitude, Is.EqualTo(100f).Within(1e-3f));
            Assert.That(o.x, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(o.z, Is.LessThan(0f), "azimuth 0 is south of the target (-z)");
            Assert.That(Mathf.Asin(o.y / 100f) * Mathf.Rad2Deg, Is.EqualTo(50f).Within(1e-2f));
            Assert.That(AirshipMapMath.OrbitOffset(90f, 50f, 100f).x, Is.GreaterThan(0f), "azimuth 90 is east");
            Assert.That(AirshipMapMath.OrbitOffset(0f, 89f, 100f).y, Is.EqualTo(100f * Mathf.Sin(85f * Mathf.Deg2Rad)).Within(1e-3f),
                "elevation clamps to 85");
        }

        /// <summary>Projects <paramref name="p"/> for a camera at the orbit (what the stage's camera does) into screen px.</summary>
        private static Vector2 Project(Vector3 p, Vector3 centre, float az, float el, float dist, float fov, float w, float h,
            out float depth)
        {
            Vector3 cam = centre + AirshipMapMath.OrbitOffset(az, el, dist);
            Vector3 f = (centre - cam).normalized;
            Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
            Vector3 u = Vector3.Cross(f, r);
            Vector3 q = p - cam;
            depth = Vector3.Dot(q, f);
            float tanV = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad), tanH = tanV * w / h;
            float sx = Vector3.Dot(q, r) / (depth * tanH), sy = Vector3.Dot(q, u) / (depth * tanV);
            return new Vector2((sx * 0.5f + 0.5f) * w, (0.5f - sy * 0.5f) * h);
        }

        [Test]
        public void TheOverviewFramesEveryPlaceAndItsLabel()
        {
            // Live run 382 (step G): the census ran at the active place's close camera (distance 72) and only 4 of 9 found
            // labels were on screen. The overview distance puts every pin and its label inside the screen with the margins
            // kept; a little nearer, one would leave. Red (fit-ignores-labels): margins left out, the labels' tops and
            // sides run off the screen.
            var pts = new[]
            {
                new Vector3(-30f, 2f, 28f), new Vector3(25f, 6f, 30f), new Vector3(32f, 1f, -26f),
                new Vector3(-28f, 4f, -30f), new Vector3(0f, 8f, 0f), new Vector3(12f, 3f, -5f),
            };
            var half = new[] { 70f, 55f, 90f, 60f, 50f, 45f };
            const float above = 40f, below = 80f, edge = 24f, fov = 42f, w = 1280f, h = 720f, az = 0f, el = 50f;
            Vector3 centre = Vector3.zero;
            float d = AirshipMapMath.FitDistance(pts, null, half, above, below, edge, centre, az, el, fov, w, h);
            Assert.That(d, Is.GreaterThan(0f));
            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 s = Project(pts[i], centre, az, el, d, fov, w, h, out float depth);
                Assert.That(depth, Is.GreaterThan(0f));
                Assert.That(s.x - half[i], Is.GreaterThanOrEqualTo(edge - 0.5f), "label " + i + " clears the left edge");
                Assert.That(s.x + half[i], Is.LessThanOrEqualTo(w - edge + 0.5f), "label " + i + " clears the right edge");
                Assert.That(s.y - above, Is.GreaterThanOrEqualTo(edge - 0.5f), "label " + i + " clears the top");
                Assert.That(s.y + below, Is.LessThanOrEqualTo(h - edge + 0.5f), "pin " + i + " clears the bottom");
            }
            bool someLeaves = false;
            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 s = Project(pts[i], centre, az, el, d * 0.9f, fov, w, h, out _);
                if (s.x - half[i] < edge - 0.5f || s.x + half[i] > w - edge + 0.5f
                    || s.y - above < edge - 0.5f || s.y + below > h - edge + 0.5f) someLeaves = true;
            }
            Assert.True(someLeaves, "the fit is the nearest that holds: 10 % nearer, a label leaves the frame");
            Assert.That(AirshipMapMath.FitDistance(pts, new bool[pts.Length], half, above, below, edge, centre, az, el, fov, w, h),
                Is.EqualTo(0f), "no place used: no distance");
        }

        /// <summary>A coarse land like map 382's: a 9 x 9 vertex grid over x 4..76, z -77..-7 (9 units apart, far wider than a
        /// 64-cell grid's 1.25), a ridge down the middle, the coast on the board plane (y 0).</summary>
        private static void CoarseLand(out List<Vector3> verts, out List<int> tris)
        {
            verts = new List<Vector3>();
            tris = new List<int>();
            for (int j = 0; j < 9; j++)
            for (int i = 0; i < 9; i++)
            {
                float x = 4f + i * 9f, z = -77f + j * 8.75f;
                bool coast = i == 0 || j == 0 || i == 8 || j == 8;
                verts.Add(new Vector3(x, coast ? 0f : 0.5f + 1.5f * (1f - Mathf.Abs(i - 4) / 4f), z));
            }
            for (int j = 0; j < 8; j++)
            for (int i = 0; i < 8; i++)
            {
                int a = j * 9 + i, b = a + 1, c = a + 9, e = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(e);
            }
        }

        [Test]
        public void TheLandIsReadFromItsTrianglesWithoutHoles()
        {
            // Live run 382 (step G): the land read from its vertices alone came out in fragments with the sea between, and
            // 3 of the 6 Search places stood in the sea. Read from its triangles, every cell inside the coast is land.
            // Red (no-triangles): the vertex-only read leaves most inland cells at the sea floor.
            CoarseLand(out var verts, out var tris);
            Assert.True(AirshipMapWorld.SampleBoardMesh(verts, tris, 64, 0f, 0.12f, out var h, out float sea));
            var world = new AirshipMapWorld { GridN = 64, Heights = h, SeaLevel = sea };
            int inland = 0, wet = 0;
            for (int j = 0; j < 64; j++)
            for (int i = 0; i < 64; i++)
            {
                // well inside the coast ring (one grid step of 9 units in from it)
                float x = (i + 0.5f) * 80f / 64f, z = -80f + (j + 0.5f) * 80f / 64f;
                if (x < 14f || x > 66f || z < -67f || z > -17f) continue;
                inland++;
                if (world.HeightAt((i + 0.5f) / 64f, (j + 0.5f) / 64f) <= sea) wet++;
            }
            Assert.That(inland, Is.GreaterThan(1000));
            Assert.That(wet, Is.Zero, "no inland cell is under the sea");
            Vector2 offshore = AirshipMapMath.FieldToUv(1f, -79f);
            Assert.That(world.HeightAt(offshore.x, offshore.y), Is.LessThanOrEqualTo(sea), "off the coast is sea");
        }

        [Test]
        public void ATriangleCoversTheCellCentresUnderItOnly()
        {
            var frame = new Rect(0f, 0f, 8f, 8f);
            var grid = new float[64];
            var seen = new bool[64];
            // the lower-left half of the square, height 4 everywhere (min 0, span 8 -> 0.5)
            AirshipMapWorld.RasterTriangle(new Vector3(0f, 4f, 0f), new Vector3(8f, 4f, 0f), new Vector3(0f, 4f, 8f),
                frame, 8, 0f, 8f, grid, seen);
            int covered = 0;
            for (int j = 0; j < 8; j++)
            for (int i = 0; i < 8; i++)
            {
                bool under = (i + 0.5f) + (j + 0.5f) <= 8f;
                Assert.That(seen[j * 8 + i], Is.EqualTo(under), $"cell {i},{j}");
                if (under) { covered++; Assert.That(grid[j * 8 + i], Is.EqualTo(0.5f).Within(1e-4f)); }
            }
            Assert.That(covered, Is.EqualTo(36));
            var none = new bool[64];
            AirshipMapWorld.RasterTriangle(new Vector3(0f, 1f, 0f), new Vector3(8f, 1f, 0f), new Vector3(4f, 9f, 0f),
                frame, 8, 0f, 8f, new float[64], none);
            Assert.That(System.Array.IndexOf(none, true), Is.EqualTo(-1), "an edge-on (vertical) triangle covers nothing");
        }

        [Test]
        public void TheSeaIsTheBoardPlaneNotAFixedShare()
        {
            // Map 382: board plane at y 0, land 0..2. The sea sits at the land's foot (plus the shore lift); the fixed 12 %
            // drowned every coast under a quarter unit. Red (sea-fixed): the fallback share is used with a plane present.
            Assert.That(AirshipMapWorld.SeaFromBoard(0f, 0f, 2f, 0.12f), Is.EqualTo(AirshipMapWorld.SeaLift).Within(1e-5f));
            Assert.That(AirshipMapWorld.SeaFromBoard(0.5f, 0f, 2f, 0.12f), Is.EqualTo(0.25f + AirshipMapWorld.SeaLift).Within(1e-5f));
            Assert.That(AirshipMapWorld.SeaFromBoard(float.NaN, 0f, 2f, 0.12f), Is.EqualTo(0.12f), "no plane: the fallback");
            Assert.That(AirshipMapWorld.SeaFromBoard(0f, 1f, 1f, 0.12f), Is.EqualTo(0.12f), "no range: the fallback");
            Assert.That(AirshipMapWorld.SeaFromBoard(9f, 0f, 2f, 0.12f), Is.EqualTo(0.95f), "a plane over the land still leaves a peak");
        }

        [Test]
        public void TheBoardPlaneIsFoundAmongTheStageParts()
        {
            // B463a probe, map 382: part 0 board 80 x 0 x 80 at y 0, part 1 land 72 x 2 x 70, part 2 sea 240 x 0 x 240 at
            // y -2. Red (board-picks-sea): any flat part counts, and the wider sea under the board gives -2.
            var parts = new List<Bounds>
            {
                new Bounds(new Vector3(40f, -2f, -40f), new Vector3(240f, 0f, 240f)),
                new Bounds(new Vector3(40f, 1f, -42f), new Vector3(72f, 2f, 70f)),
                new Bounds(new Vector3(40f, 0f, -40f), new Vector3(80f, 0f, 80f)),
            };
            Assert.That(AirshipMapWorld.BoardPlaneY(parts), Is.EqualTo(0f));
            parts.RemoveAt(2);
            Assert.That(float.IsNaN(AirshipMapWorld.BoardPlaneY(parts)), "no board-sized plane: none");
        }

        [Test]
        public void TheMapLayerGoesOverTheGameUiAndUnderTheFrontTier()
        {
            // Live run 382 (step G): the game's own help line ("Select airship destination list.") drew over the map. The
            // screen's layer must be above the game's safe area and below every FFXU front layer (Esc menu, toasts, bug
            // report), and stay there when a newcomer is added to the root. Red (layer-forward): brought to the very front,
            // it covers the Esc menu.
            var root = new UnityEngine.UIElements.VisualElement();
            var backdrop = new UnityEngine.UIElements.VisualElement { name = "field-backdrop" };
            var safe = new UnityEngine.UIElements.VisualElement { name = FFXU.Runtime.UI.SafeArea.Name };
            var hud = new UnityEngine.UIElements.VisualElement { name = "hud" };
            var map = new UnityEngine.UIElements.VisualElement { name = "airship-map" };
            var pause = FFXU.Runtime.UI.UiOrder.MarkFront(new UnityEngine.UIElements.VisualElement { name = "pause-layer" });
            var toast = FFXU.Runtime.UI.UiOrder.MarkFront(new UnityEngine.UIElements.VisualElement { name = "save-notice-safe" });
            root.Add(backdrop); root.Add(map); root.Add(safe); root.Add(hud); root.Add(pause); root.Add(toast);
            Assert.True(AirshipMapView.PlaceOverGameUi(map));
            Assert.That(root.IndexOf(map), Is.GreaterThan(root.IndexOf(safe)), "over the game's UI");
            Assert.That(root.IndexOf(map), Is.EqualTo(root.IndexOf(pause) - 1), "right under the first front layer");
            Assert.False(AirshipMapView.PlaceOverGameUi(map), "already in place: nothing moves");
            var late = new UnityEngine.UIElements.VisualElement { name = "late" };
            root.Add(late);
            Assert.False(AirshipMapView.PlaceOverGameUi(map), "a latecomer after the front tier does not move the map");
            root.Remove(pause); root.Remove(toast);
            Assert.True(AirshipMapView.PlaceOverGameUi(map), "with no front tier the map goes last");
            Assert.That(root.IndexOf(map), Is.EqualTo(root.childCount - 1));
        }

        [Test]
        public void LabelSizesAreSharedByTheLayoutAndTheOverview()
        {
            Assert.That(AirshipMapView.LabelWidth("Besaid", 14f, 1f), Is.EqualTo(6 * 14f * 0.62f).Within(1e-4f));
            Assert.That(AirshipMapView.LabelWidth("Ab", 14f, 1f), Is.EqualTo(40f), "at least 40 px wide");
            Assert.That(AirshipMapView.LabelWidth(null, 14f, 1f), Is.EqualTo(40f));
            Assert.That(AirshipMapView.LabelHeight(14f, 1.5f), Is.EqualTo(29f).Within(1e-4f));
        }
    }
}
