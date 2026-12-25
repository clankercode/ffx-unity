// FFXU (lane mp-fiends-host): the walkable floor in the game's own coordinates (Field.WalkMeshFloor), on made-up walk
// meshes: slopes, a bridge over a road, ledges, gaps, steps, parts a script closes. y grows downwards, as in the game.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using Floor = FFXU.Runtime.Field.WalkMeshFloor;

public sealed class WalkMeshFloorTests
{
    /// <summary>Makes a walk mesh out of corners: triangles that share two corners are linked, as the game's files have them.</summary>
    private sealed class Maker
    {
        private readonly List<float> _v = new List<float>();
        private readonly List<int> _t = new List<int>();

        private int Corner(float x, float y, float z)
        {
            for (int i = 0; i < _v.Count; i += 3)
                if (_v[i] == x && _v[i + 1] == y && _v[i + 2] == z) return i / 3;
            _v.Add(x); _v.Add(y); _v.Add(z);
            return _v.Count / 3 - 1;
        }

        public Maker Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, int kind = 0)
        {
            _t.Add(Corner(ax, ay, az)); _t.Add(Corner(bx, by, bz)); _t.Add(Corner(cx, cy, cz));
            _t.Add(-1); _t.Add(-1); _t.Add(-1); _t.Add(kind);
            return this;
        }

        /// <summary>A rectangle on the ground from (x0, z0) to (x1, z1), y0 high at x0 and y1 at x1.</summary>
        public Maker Quad(float x0, float z0, float x1, float z1, float y0 = 0f, float? y1 = null, int kind = 0)
        {
            float b = y1 ?? y0;
            Tri(x0, y0, z0, x1, b, z0, x1, b, z1, kind);
            return Tri(x0, y0, z0, x1, b, z1, x0, y0, z1, kind);
        }

        /// <summary>An upright face at x from height y0 to y1: no area seen from above.</summary>
        public Maker Riser(float x, float z0, float z1, float y0, float y1)
        {
            Tri(x, y0, z0, x, y1, z0, x, y1, z1);
            return Tri(x, y0, z0, x, y1, z1, x, y0, z1);
        }

        public WalkMesh Mesh()
        {
            var t = _t.ToArray();
            for (int a = 0; a < t.Length; a += 7)
                for (int e = 0; e < 3; e++)
                    for (int b = 0; b < t.Length && t[a + 3 + e] < 0; b += 7)
                        for (int g = 0; b != a && g < 3; g++)
                            if ((t[a + e] == t[b + g] && t[a + (e + 1) % 3] == t[b + (g + 1) % 3])
                                || (t[a + e] == t[b + (g + 1) % 3] && t[a + (e + 1) % 3] == t[b + g])) t[a + 3 + e] = b / 7;
            return new WalkMesh { Vertices = _v.ToArray(), Triangles = t };
        }

        public Floor Build() => new Floor(Mesh());
    }

    /// <summary>A road at y 0 along x, and over it a bridge at y -35 along z with a ramp up to it from the road's side.</summary>
    private static Floor Bridge() => new Maker()
        .Quad(-100, -10, 100, 10)            // the road
        .Quad(-10, -60, 10, 40, -35)         // the bridge across it
        .Quad(-10, 40, 10, 60, -35)          // its end, where the ramp begins
        .Quad(10, 40, 60, 60, -35, 0)        // the ramp from the bridge's end down to a yard
        .Quad(60, 40, 100, 60)               // the yard
        .Build();

    private static float Y(Floor f, float x, float y, float z)
    {
        Assert.That(f.TrySample(x, y, z, out float floor, out int t), Is.True, $"a floor at {x}, {y}, {z}");
        Assert.That(t, Is.GreaterThanOrEqualTo(0));
        return floor;
    }

    [Test]
    public void TheFloorIsInTheGamesOwnCoordinates()
    {
        // not mirrored in x and not turned over in y, as Unity's space is: this mesh is only at x 20 to 40, y -7
        var f = new Maker().Quad(20, 0, 40, 10, -7).Build();
        Assert.That(Y(f, 30, -7, 5), Is.EqualTo(-7f));
        Assert.That(f.TrySample(-30, -7, 5, out _, out _), Is.False);
        Assert.That(f.TrySample(30, -7, -5, out _, out _), Is.False);
    }

    [Test]
    public void ASlopesHeightIsReadWhereThePointIs()
    {
        var f = new Maker().Quad(0, 0, 100, 40, 0, -50).Build();
        Assert.That(Y(f, 0, 0, 20), Is.EqualTo(0f).Within(1e-3f));
        Assert.That(Y(f, 30, -10, 7), Is.EqualTo(-15f).Within(1e-3f));
        Assert.That(Y(f, 100, -45, 40), Is.EqualTo(-50f).Within(1e-3f), "its last corner belongs to it");
        Assert.That(f.TrySample(100.5f, -50, 20, out _, out _), Is.False, "half a unit beside it");
    }

    [Test]
    public void OfTwoFloorsOverOneSpotTheNearestIsMeant()
    {
        var f = Bridge();
        Assert.That(Y(f, 0, 0, 0), Is.EqualTo(0f), "on the road, under the bridge");
        Assert.That(Y(f, 0, -12, 0), Is.EqualTo(0f), "a jump on the road");
        Assert.That(Y(f, 0, -35, 0), Is.EqualTo(-35f), "on the bridge");
        Assert.That(Y(f, 0, -60, 0), Is.EqualTo(-35f), "over the bridge");
        Assert.That(Y(f, 0, -17.5f, 0), Is.EqualTo(0f), "halfway between them: the one underfoot");
        Assert.That(Y(f, 50, -35, 0), Is.EqualTo(0f), "beside the bridge only the road is left");
    }

    [Test]
    public void AFloorFarOverOrUnderThePointIsNotItsFloor()
    {
        var f = new Maker().Quad(0, 0, 10, 10).Build();
        Assert.That(f.TrySample(5, -Floor.Reach, 5, out _, out _), Is.True);
        Assert.That(f.TrySample(5, -Floor.Reach - 0.1f, 5, out _, out _), Is.False);
        Assert.That(f.TrySample(5, Floor.Reach + 0.1f, 5, out _, out _), Is.False);
    }

    [Test]
    public void APartThatKeepsThePlayerOutIsNoFloor()
    {
        foreach (int kind in new[] { 1, 14 })
        {
            var f = new Maker().Quad(0, 0, 10, 10).Quad(10, 0, 20, 10, kind: kind).Build();
            Assert.That(f.TrySample(15, 0, 5, out _, out _), Is.False);
            Assert.That(f.TryStep(9, 0, 5, 3, 0, out _, out _, out _), Is.False);
            Assert.That(f.TryNearest(15, 0, 5, 20, out float x, out _, out _), Is.True);
            Assert.That(x, Is.EqualTo(10f).Within(0.01f));
        }
        Assert.That(new Maker().Quad(0, 0, 10, 10, kind: 2).Build().TrySample(5, 0, 5, out _, out _), Is.True, "closed to all but the player");
    }

    [Test]
    public void APartAScriptClosesAndOpensFollowsTheRoomsSwitches()
    {
        var f = new Maker().Quad(0, 0, 10, 10).Quad(10, 0, 20, 10, kind: 0x31).Build();
        Assert.That(f.HasSwitches, Is.True);
        Assert.That(f.TryStep(9, 0, 5, 3, 0, out _, out _, out _), Is.True, "open until the room says otherwise");
        var kinds = new uint[WalkMesh.SwitchKinds];
        kinds[1] = 1;
        Assert.That(f.SetKinds(kinds), Is.True);
        Assert.That(f.TryStep(9, 0, 5, 3, 0, out _, out _, out _), Is.False);
        Assert.That(f.TrySample(15, 0, 5, out _, out _), Is.False);
        Assert.That(f.SetKinds(kinds), Is.False, "nothing changed");
        kinds[1] = 0;
        Assert.That(f.SetKinds(kinds), Is.True);
        Assert.That(f.TrySample(15, 0, 5, out _, out _), Is.True);
        Assert.That(new Maker().Quad(0, 0, 10, 10).Build().HasSwitches, Is.False);
    }

    [Test]
    public void TheNearestPlaceIsTheSpotItselfWhereThereIsFloor()
    {
        var f = new Maker().Quad(0, 0, 100, 40, 0, -50).Build();
        Assert.That(f.TryNearest(30, -14, 7, 10, out float x, out float y, out float z), Is.True);
        Assert.That((x, z), Is.EqualTo((30f, 7f)));
        Assert.That(y, Is.EqualTo(-15f).Within(1e-3f));
    }

    [Test]
    public void BesideTheFloorTheNearestPlaceIsOnItsEdge()
    {
        var f = new Maker().Quad(0, 0, 40, 40, -3).Build();
        Assert.That(f.TryNearest(52, 0, 10, 12.5f, out float x, out float y, out float z), Is.True);
        Assert.That((x, y, z), Is.EqualTo((40f, -3f, 10f)));
        Assert.That(f.TryNearest(43, 0, 44, 6, out x, out _, out z), Is.True, "past a corner");
        Assert.That((x, z), Is.EqualTo((40f, 40f)));
        Assert.That(f.TryNearest(52, 0, 10, 11.5f, out _, out _, out _), Is.False, "further than asked");
        Assert.That(f.TryNearest(-4000, 0, 10, Floor.MaxRadius, out _, out _, out _), Is.False);
    }

    [Test]
    public void OffALedgeTheNearestPlaceIsTheLedgeAndNotTheGroundBelow()
    {
        var f = Bridge();
        Assert.That(f.TryNearest(11, -35, 0, 30, out float x, out float y, out _), Is.True);
        Assert.That(x, Is.EqualTo(10f).Within(0.01f));
        Assert.That(y, Is.EqualTo(-35f));
        Assert.That(f.TryNearest(11, -2, 0, 30, out x, out y, out _), Is.True, "from the road it is the road");
        Assert.That((x, y), Is.EqualTo((11f, 0f)));
    }

    [Test]
    public void AStepKeepsToTheGroundItIsOn()
    {
        var f = Bridge();
        // under the bridge along the road, over the bridge across it
        float x = -30, y = 0, z = 0;
        for (int i = 0; i < 20; i++) Assert.That(f.TryStep(x, y, z, 3, 0, out x, out y, out z), Is.True, "step " + i);
        Assert.That((x, y, z), Is.EqualTo((30f, 0f, 0f)));
        x = 0; y = -35; z = -30;
        for (int i = 0; i < 20; i++) Assert.That(f.TryStep(x, y, z, 0, 3, out x, out y, out z), Is.True, "step " + i);
        Assert.That((x, y, z), Is.EqualTo((0f, -35f, 30f)));
    }

    [Test]
    public void AWayUpTheRampLeadsOntoTheBridge()
    {
        var f = Bridge();
        float x = 90, y = 0, z = 50, last = 0;
        for (int i = 0; i < 30; i++)
        {
            Assert.That(f.TryStep(x, y, z, -3, 0, out x, out y, out z), Is.True, "step " + i);
            Assert.That(y, Is.LessThanOrEqualTo(last + 1e-3f), "up, never down");
            Assert.That(last - y, Is.LessThan(3f), "and never in a jump");
            last = y;
        }
        Assert.That((x, y, z), Is.EqualTo((0f, -35f, 50f)));
    }

    [Test]
    public void AStepOffALedgeOrOverAGapIsRefused()
    {
        var f = Bridge();
        Assert.That(f.TryStep(9, -35, 0, 3, 0, out float x, out float y, out float z), Is.False, "off the bridge, with the road under it");
        Assert.That((x, y, z), Is.EqualTo((0f, 0f, 0f)));
        Assert.That(f.TryStep(99, 0, 0, 3, 0, out _, out _, out _), Is.False, "off the road's end");
        var gap = new Maker().Quad(0, 0, 10, 10).Quad(12, 0, 20, 10).Build();
        Assert.That(gap.TryStep(9, 0, 5, 5, 0, out _, out _, out _), Is.False, "floor on the other side is no way over");
        Assert.That(gap.TrySample(14, 0, 5, out _, out _), Is.True);
        Assert.That(gap.TryStep(11, 0, 5, 3, 0, out _, out _, out _), Is.False, "a step begins on floor");
    }

    [Test]
    public void AWallBetweenTwoEndsOnTheFloorStopsTheStep()
    {
        // a U: both ends are floor and joined round the bend, the straight way between them is not
        var joined = new Maker().Quad(0, 0, 10, 20).Quad(0, 20, 10, 30).Quad(10, 20, 20, 30).Quad(20, 20, 30, 30).Quad(20, 0, 30, 20).Build();
        Assert.That(joined.TryStep(8, 0, 5, 14, 0, out _, out _, out _), Is.False);
        Assert.That(joined.TryStep(8, 0, 25, 14, 0, out float x, out _, out _), Is.True, "round the bend it is open");
        Assert.That(x, Is.EqualTo(22f));
    }

    [Test]
    public void AStepAlongAnEdgeOrThroughACornerIsNoWall()
    {
        var m = new Maker();
        for (int i = 0; i < 4; i++) for (int k = 0; k < 4; k++) m.Quad(i * 10, k * 10, i * 10 + 10, k * 10 + 10);
        var f = m.Build();
        Assert.That(f.TryStep(5, 0, 10, 30, 0, out float x, out _, out float z), Is.True, "along the edges between two rows");
        Assert.That((x, z), Is.EqualTo((35f, 10f)));
        Assert.That(f.TryStep(5, 0, 5, 30, 30, out x, out _, out z), Is.True, "through every corner and down every diagonal");
        Assert.That((x, z), Is.EqualTo((35f, 35f)));
        Assert.That(f.TryStep(35, 0, 5, -30, 30, out x, out _, out z), Is.True, "through the corners the other way");
        Assert.That((x, z), Is.EqualTo((5f, 35f)));
        Assert.That(f.TryStep(0, 0, 0, 0, 40, out x, out _, out z), Is.True, "along the floor's own border");
        Assert.That((x, z), Is.EqualTo((0f, 40f)));
        Assert.That(f.TryStep(10, 0, 10, -10, -10, out _, out _, out _), Is.True, "from corner to corner");
        Assert.That(f.TryStep(0, 0, 0, -0.5f, 5, out _, out _, out _), Is.False, "beside it there is nothing");
    }

    [Test]
    public void ALowStepIsWalkedOverAndAHighFaceIsNot()
    {
        var low = new Maker().Quad(0, 0, 10, 10).Riser(10, 0, 10, 0, -4).Quad(10, 0, 20, 10, -4).Build();
        Assert.That(low.TryStep(8, 0, 5, 4, 0, out _, out float y, out _), Is.True, "an upright face of the walk mesh joins the two");
        Assert.That(y, Is.EqualTo(-4f));
        Assert.That(low.TryStep(12, -4, 5, -4, 0, out _, out y, out _), Is.True, "and down again");
        Assert.That(y, Is.EqualTo(0f));
        var high = new Maker().Quad(0, 0, 10, 10).Riser(10, 0, 10, 0, -20).Quad(10, 0, 20, 10, -20).Build();
        Assert.That(high.TryStep(8, 0, 5, 4, 0, out _, out _, out _), Is.False);
        Assert.That(high.TryStep(12, -20, 5, -4, 0, out _, out _, out _), Is.False, "nor down it");
        var cliff = new Maker().Quad(0, 0, 10, 10).Quad(10, 0, 14, 10, 0, -30).Quad(14, 0, 24, 10, -30).Build();
        for (float s = 0.25f; s <= 8f; s *= 2f)
            Assert.That(cliff.TryStep(9.9f, 0, 5, s, 0, out _, out _, out _), Is.False, "a cliff is none in small steps either: " + s);
        Assert.That(cliff.TryStep(10.5f, -3.75f, 5, -3, 0, out _, out y, out _), Is.True, "what stands on it can leave it");
        Assert.That(y, Is.EqualTo(0f));
    }

    [Test]
    public void NumbersThatAreNoPlaceAreRefused()
    {
        var f = new Maker().Quad(0, 0, 10, 10).Build();
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e9f, -1e9f, float.MaxValue })
        {
            Assert.That(f.TrySample(bad, 0, 5, out _, out int t), Is.False);
            Assert.That(t, Is.EqualTo(-1));
            Assert.That(f.TrySample(5, bad, 5, out _, out _) || f.TrySample(5, 0, bad, out _, out _), Is.False);
            Assert.That(f.TryNearest(bad, 0, 5, 10, out _, out _, out _) || f.TryNearest(5, bad, 5, 10, out _, out _, out _)
                || f.TryNearest(5, 0, bad, 10, out _, out _, out _) || f.TryNearest(5, 0, 5, bad, out _, out _, out _), Is.False);
            Assert.That(f.TryStep(bad, 0, 5, 1, 0, out _, out _, out _) || f.TryStep(5, 0, 5, bad, 0, out _, out _, out _)
                || f.TryStep(5, 0, 5, 0, bad, out _, out _, out _), Is.False);
        }
        Assert.That(f.TryNearest(5, 0, 5, -1, out _, out _, out _), Is.False);
        Assert.That(f.TryStep(5, 0, 5, 0, 0, out float x, out _, out _), Is.True, "standing still is a step");
        Assert.That(x, Is.EqualTo(5f));
    }

    [Test]
    public void AMeshWithNothingInItOrBrokenRowsHasNoFloorAndDoesNotThrow()
    {
        foreach (var mesh in new[]
                 {
                     new WalkMesh(),
                     new WalkMesh { Vertices = new float[] { 0, 0, 0, 1, 0, 0, 0, 0, 1 }, Triangles = new[] { 0, 1, 9, -1, -1, -1, 0 } },
                     new WalkMesh { Vertices = new float[] { 0, 0, 0, 1, 0, 0, 0, 0, 1 }, Triangles = new[] { 0, -4, 2, -1, -1, -1, 0 } },
                     new WalkMesh { Vertices = new[] { 0, 0, 0, float.NaN, 0, 0, 0, 0, 1 }, Triangles = new[] { 0, 1, 2, -1, -1, -1, 0 } },
                     new WalkMesh { Vertices = new float[] { 5, 0, 5, 5, 0, 5, 5, 0, 5 }, Triangles = new[] { 0, 1, 2, 0, 0, 0, 0 } },
                 })
        {
            var f = new Floor(mesh);
            Assert.That(f.TrySample(0.2f, 0, 0.2f, out _, out _), Is.False);
            Assert.That(f.TryNearest(0.2f, 0, 0.2f, 1, out _, out _, out _), Is.False);
            Assert.That(f.TryStep(0.2f, 0, 0.2f, 0.1f, 0, out _, out _, out _), Is.False);
        }
        // links to nowhere, to itself and to a broken row
        var links = new Floor(new WalkMesh
        {
            Vertices = new float[] { 0, 0, 0, 10, 0, 0, 0, 0, 10 },
            Triangles = new[] { 0, 1, 2, 999, 0, 1, 0, 0, 1, 77, -5, 0, 0, 0 },
        });
        Assert.That(links.TryStep(1, 0, 1, 20, 0, out _, out _, out _) || links.TryStep(1, 0, 1, 20, 20, out _, out _, out _)
            || links.TryStep(1, 0, 1, 0, -20, out _, out _, out _), Is.False);
    }

    /// <summary>Uneven ground of 16 x 16 squares with holes, a second floor over a part of it, and rows out of order.</summary>
    private static WalkMesh Rough(int seed)
    {
        var r = new Random(seed);
        var h = new float[17, 17];
        for (int i = 0; i < 17; i++) for (int k = 0; k < 17; k++) h[i, k] = (float)(r.NextDouble() * 8);
        var m = new Maker();
        for (int i = 0; i < 16; i++)
            for (int k = 0; k < 16; k++)
            {
                if (r.NextDouble() < 0.1) continue;
                float x = i * 12 - 100, z = k * 12 - 90;
                m.Tri(x, h[i, k], z, x + 12, h[i + 1, k], z, x + 12, h[i + 1, k + 1], z + 12);
                m.Tri(x, h[i, k], z, x + 12, h[i + 1, k + 1], z + 12, x, h[i, k + 1], z + 12);
                if (i > 4 && i < 9) m.Quad(x, z, x + 12, z + 12, -30);
            }
        return m.Mesh();
    }

    [Test]
    public void TheGridAnswersAsTheWholeMeshDoes()
    {
        var mesh = Rough(3);
        var f = new Floor(mesh);
        var r = new Random(5);
        int found = 0, near = 0;
        for (int n = 0; n < 4000; n++)
        {
            float x = (float)(r.NextDouble() * 260 - 130), y = (float)(r.NextDouble() * 60 - 45), z = (float)(r.NextDouble() * 260 - 130);
            double want = double.PositiveInfinity;
            for (int t = 0; t < mesh.TriangleCount; t++)
                if (Over(mesh, t, x, z, out double at) && Math.Abs(at - y) < Math.Abs(want - y)) want = at;
            bool has = f.TrySample(x, y, z, out float got, out _);
            if (!double.IsInfinity(want))
            {
                Assert.That(has, Is.True, $"{x}, {y}, {z}");
                Assert.That(Math.Abs(got - y), Is.LessThanOrEqualTo(Math.Abs(want - y) + 1e-2), $"{x}, {y}, {z}");
                found++;
            }
            if (!f.TryNearest(x, y, z, 30, out float nx, out float ny, out float nz)) { Assert.That(has, Is.False); continue; }
            near++;
            Assert.That(Math.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)), Is.LessThanOrEqualTo(30.01));
            Assert.That(f.TrySample(nx, ny, nz, out float again, out _), Is.True, "the place it gives is floor");
            Assert.That(again, Is.EqualTo(ny).Within(0.05f));
        }
        Assert.That(found, Is.GreaterThan(1000));
        Assert.That(near, Is.GreaterThan(found));
    }

    private static bool Over(WalkMesh m, int t, double x, double z, out double y)
    {
        double[] X = new double[3], Y = new double[3], Z = new double[3];
        for (int k = 0; k < 3; k++) { int v = m.Triangles[t * 7 + k] * 3; X[k] = m.Vertices[v]; Y[k] = m.Vertices[v + 1]; Z[k] = m.Vertices[v + 2]; }
        double area = (X[1] - X[0]) * (Z[2] - Z[0]) - (Z[1] - Z[0]) * (X[2] - X[0]);
        double a = ((X[1] - x) * (Z[2] - z) - (Z[1] - z) * (X[2] - x)) / area, b = ((X[2] - x) * (Z[0] - z) - (Z[2] - z) * (X[0] - x)) / area;
        y = a * Y[0] + b * Y[1] + (1 - a - b) * Y[2];
        return a >= 0 && b >= 0 && a + b <= 1;
    }

    [Test]
    public void AWanderersEveryStepIsFloorAndTheWayBackIsOpen()
    {
        var f = new Floor(Rough(7));
        var r = new Random(11);
        Assert.That(f.TryNearest(0, 0, 0, 40, out float x, out float y, out float z), Is.True);
        int walked = 0;
        for (int n = 0; n < 5000; n++)
        {
            double a = r.NextDouble() * Math.PI * 2, way = r.NextDouble() * 9;
            float dx = (float)(Math.Cos(a) * way), dz = (float)(Math.Sin(a) * way);
            if (!f.TryStep(x, y, z, dx, dz, out float nx, out float ny, out float nz)) continue;
            walked++;
            Assert.That(f.TrySample(nx, ny, nz, out float at, out _), Is.True, "step " + n);
            Assert.That(at, Is.EqualTo(ny).Within(0.05f), "step " + n);
            Assert.That(f.TryStep(nx, ny, nz, x - nx, z - nz, out _, out float back, out _), Is.True, "back from step " + n);
            Assert.That(back, Is.EqualTo(y).Within(0.1f));
            x = nx; y = ny; z = nz;
        }
        Assert.That(walked, Is.GreaterThan(2000));
    }

    [Test]
    public void TheSameQuestionHasTheSameAnswer()
    {
        var mesh = Rough(9);
        Floor a = new Floor(mesh), b = new Floor(mesh);
        var r = new Random(13);
        for (int n = 0; n < 2000; n++)
        {
            float x = (float)(r.NextDouble() * 220 - 110), y = (float)(r.NextDouble() * 50 - 40), z = (float)(r.NextDouble() * 220 - 110);
            // b is asked in another order: an answer must not hang on what was asked before it
            bool bs = b.TryStep(x, y, z, 4, -3, out float b1, out float b2, out float b3), bn = b.TryNearest(x, y, z, 25, out float b4, out float b5, out float b6);
            bool an = a.TryNearest(x, y, z, 25, out float a4, out float a5, out float a6), @as = a.TryStep(x, y, z, 4, -3, out float a1, out float a2, out float a3);
            Assert.That((@as, a1, a2, a3, an, a4, a5, a6), Is.EqualTo((bs, b1, b2, b3, bn, b4, b5, b6)));
        }
    }

#if UNITY_5_3_OR_NEWER
    [Test]
    public void AskingAllocatesNothing()
    {
        var f = new Floor(Rough(17));
        var kinds = new uint[WalkMesh.SwitchKinds];
        int hits = 0;
        long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
        {
            long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
            for (int i = 0; i < 500; i++)
            {
                float x = i % 97 - 48, z = i % 89 - 44;
                if (f.TrySample(x, 3, z, out _, out _)) hits++;
                if (f.TryNearest(x * 3, 3, z * 3, 60, out _, out _, out _)) hits++;
                if (f.TryStep(x, 3, z, 2, 1, out _, out _, out _)) hits++;
                f.SetKinds(kinds);
            }
            return FFXU.Runtime.Allocation.AllocCounter.Since(before);
        });
        if (bytes < 0) Assert.Ignore("no allocation counter here");
        Assert.That(hits, Is.GreaterThan(500));
        Assert.That(bytes, Is.Zero);
    }
#endif
}
