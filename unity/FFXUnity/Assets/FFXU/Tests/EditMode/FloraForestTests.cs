// FFXU (lane B549, macalania-forest): the crystal forest's rules. Which rooms are the forest, the strengths a run asks
// for, how the game's crystal plants are found, where copies of them may stand (rooted, never hanging over a drop, never
// under a branch, never on the walk), and a small made-up forest room planned end to end.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Looks.Flora;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class FloraForestTests
    {
        private const float U = FloraForest.UnitsPerMetre;

        // ---- which rooms --------------------------------------------------------------------------------------------

        // the census of the Macalania rooms (B548 logs): crystal tree mats, crystal plant mats
        [TestCase(6, 45, true, TestName = "mcfr00 is the forest")]
        [TestCase(13, 21, true, TestName = "mcfr02 is the forest")]
        [TestCase(0, 6, true, TestName = "mcfr14 (no trees, six plant mats) is the forest")]
        [TestCase(0, 1, false, TestName = "maca03 (one plant mat) is not")]
        [TestCase(0, 0, false, TestName = "maca04 is not")]
        public void AForestRoomHasCrystalTreesOrSeveralCrystalPlantMats(int trees, int plants, bool forest)
        {
            Assert.AreEqual(forest, FloraMacalania.IsForestRoom(FloraSet.Macalania, false, trees, plants));
        }

        [Test]
        public void AFrozenLakeOrAnotherRegionIsNeverTheForest()
        {
            Assert.IsFalse(FloraMacalania.IsForestRoom(FloraSet.Macalania, true, 3, 10), "a lake keeps the lake");
            Assert.IsFalse(FloraMacalania.IsForestRoom(FloraSet.Default, false, 6, 45), "crystal elsewhere keeps the general flora");
        }

        [Test]
        public void ForestRoomsTakeTheForestAndTheOldLooksStayAskable()
        {
            Assert.AreEqual(FloraMacalania.CrystalLook.Forest, FloraMacalania.RoomLook(false, true, null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Lake, FloraMacalania.RoomLook(true, false, null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(false, false, null));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(false, true, FloraMacalania.CrystalLook.Current),
                "--crystal-look=current shows the old look in the forest");
            Assert.AreEqual(FloraMacalania.CrystalLook.Rooted, FloraMacalania.RoomLook(false, true, FloraMacalania.CrystalLook.Rooted));
            Assert.AreEqual(FloraMacalania.CrystalLook.Current, FloraMacalania.RoomLook(false, false, FloraMacalania.CrystalLook.Forest),
                "the forest look needs a forest");
            Assert.AreEqual(FloraMacalania.CrystalLook.Lake, FloraMacalania.RoomLook(true, false, FloraMacalania.CrystalLook.Forest));
            Assert.AreEqual(FloraMacalania.CrystalLook.Forest, FloraMacalania.ParseLook(" Forest "));
            Assert.AreNotEqual(FloraMacalania.CrystalLook.Forest, FloraMacalania.Look, "the B404 pieces are never drawn in Forest");
        }

        // ---- strengths ----------------------------------------------------------------------------------------------

        [Test]
        public void StrengthsComeFromPresetsOrNumbers()
        {
            Assert.AreEqual(FloraForest.DefaultStrengths, FloraForest.ParseStrengths(null));
            Assert.AreEqual(FloraForest.DefaultStrengths, FloraForest.ParseStrengths("rich"));
            Assert.AreEqual(new Vector4(0f, 1f, 0f, 0f), FloraForest.ParseStrengths("wood"));
            Assert.AreEqual(Vector4.zero, FloraForest.ParseStrengths("off"));
            Assert.AreEqual(new Vector4(.5f, 2f, 1f, 1f), FloraForest.ParseStrengths("0.5, 2"));
            Assert.AreEqual(new Vector4(3f, 0f, 1f, 1f), FloraForest.ParseStrengths("9,-1"), "clamped to 0..3");
            Assert.AreEqual(FloraForest.DefaultStrengths, FloraForest.ParseStrengths("1,2,3,4,5"));
            Assert.AreEqual(FloraForest.DefaultStrengths, FloraForest.ParseStrengths("bright"));
            Assert.AreEqual(FloraForest.DefaultStrengths, FloraForest.ParseStrengths("NaN"));
            Assert.IsTrue(FloraForest.IsOff(" Classic "));
            Assert.IsTrue(FloraForest.IsOff("none"));
            Assert.IsFalse(FloraForest.IsOff(null));
            Assert.IsFalse(FloraForest.IsOff("subtle"));
        }

        // ---- finding the game's plants ------------------------------------------------------------------------------

        [Test]
        public void IslandsWeldBySharedPositionsAcrossUvSeams()
        {
            // two triangles of one card split at a seam (no shared index, the same positions), and a separate card
            var s = new FloraForest.SourceMesh
            {
                Vertices = new[]
                {
                    new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
                    new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0),
                    new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 1, 0),
                },
                Triangles = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 },
                Kind = SceneKind.CrystalFoliage,
            };
            var islands = FloraForest.IslandsOf(s);
            Assert.AreEqual(2, islands.Count);
            CollectionAssert.AreEqual(new[] { 0, 1 }, islands[0]);
            CollectionAssert.AreEqual(new[] { 2 }, islands[1]);
        }

        [Test]
        public void NearbyCardsJoinIntoOnePlantButALitterFieldStaysMany()
        {
            var sources = new List<FloraForest.SourceMesh>();
            // a plant of two crossed cards at x = 0, and a row of 12 small cards 0.5 m apart along x (6 m: past the width cap)
            sources.Add(Plant(Vector3.zero, 1f, 0));
            var row = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i < 12; i++)
            {
                var c = new Vector3(40f + i * 5f, 0, 0);
                int b = row.Count;
                row.Add(c + new Vector3(-2.6f, 0, 0)); row.Add(c + new Vector3(2.6f, 0, 0)); row.Add(c + new Vector3(0, 3f, 0));
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            }
            sources.Add(new FloraForest.SourceMesh { Vertices = row.ToArray(), Triangles = tris.ToArray(), Kind = SceneKind.CrystalFoliage, MaterialIndex = 0 });
            var clusters = FloraForest.FindClusters(sources, Mats(1));
            Assert.AreEqual(1, clusters.FindAll(c => c.Bounds.center.x < 20f).Count, "the crossed cards are one plant");
            int litter = clusters.FindAll(c => c.Bounds.center.x > 20f).Count;
            Assert.GreaterOrEqual(litter, 2, "a row longer than a plant's widest is split");
            foreach (var c in clusters) Assert.LessOrEqual(c.WidthMetres, FloraForest.MaxClusterWidth + .01f);
        }

        // ---- where a copy may stand ---------------------------------------------------------------------------------

        [Test]
        public void APlacedCopyStandsOnItsAnchorSunkALittle()
        {
            var donorBase = new Vector3(10f, 2f, -4f);
            var anchor = new Vector3(100f, 7f, 50f);
            var m = FloraForest.Placement(donorBase, anchor, Vector3.up, 37f, 1.1f);
            var at = m.MultiplyPoint3x4(donorBase);
            Assert.AreEqual(anchor.x, at.x, 1e-3f);
            Assert.AreEqual(anchor.z, at.z, 1e-3f);
            Assert.AreEqual(anchor.y - FloraForest.SinkMetres * U * 1.1f, at.y, 1e-3f, "the base sinks into the ground: no gap under it");
            var top = m.MultiplyPoint3x4(donorBase + Vector3.up * 10f);
            Assert.AreEqual(11f, top.y - at.y, 1e-3f, "upright on level ground, scaled");

            // on a slope it leans a third of the way, so it still reads as growing up
            var slope = new Vector3(1f, 1f, 0f).normalized;
            var ms = FloraForest.Placement(donorBase, anchor, slope, 0f, 1f);
            var up = (ms.MultiplyPoint3x4(donorBase + Vector3.up * 10f) - ms.MultiplyPoint3x4(donorBase)).normalized;
            Assert.Greater(up.y, Mathf.Cos(20f * Mathf.Deg2Rad));
            Assert.Greater(up.x, 0f);
        }

        [Test]
        public void ACopyOverADropUnderABranchOrOnTheWalkIsRefused()
        {
            // a 4 m square of level ground at y = 0
            var g = new FloraForest.SurfaceGrid(2f * U);
            Square(g, -20f, 20f, 0f);
            var points = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(0, 10, 0) };
            Assert.IsNull(FloraForest.Refusal(Vector3.zero, 3f, points, g, null), "a copy in the middle of the ground stands");
            Assert.AreEqual("hangs", FloraForest.Refusal(new Vector3(19f, 0, 0), 3f, points, g, null),
                "at the edge its foot hangs over the drop (the owner's floating crystals)");

            // a branch 1.5 m over it
            var covered = new FloraForest.SurfaceGrid(2f * U);
            Square(covered, -20f, 20f, 0f);
            Square(covered, -5f, 5f, 15f);
            Assert.AreEqual("covered", FloraForest.Refusal(Vector3.zero, 3f, points, covered, null));

            // the walk floor 0.5 m away: refused; the same plant with only its top over the walk at 4 m: kept
            Func<float, float, Vector2> walkBeside = (x, z) => new Vector2(5f, 0f);
            Assert.AreEqual("walk", FloraForest.Refusal(Vector3.zero, 3f, points, g, walkBeside));
            var high = new List<Vector3> { new Vector3(0, 40, 0) };
            Assert.IsNull(FloraForest.Refusal(Vector3.zero, 3f, high, g, walkBeside), "over head height it never blocks the path");
        }

        [Test]
        public void ALowBladeJuttingOverADropIsRefused()
        {
            // level ground 4 m square; a 2 m copy whose low blade reaches 1.5 m past the edge (the floating shard of mcfr00)
            var g = new FloraForest.SurfaceGrid(2f * U);
            Square(g, -20f, 20f, 0f);
            var anchor = new Vector3(14f, 0, 0);
            var upright = new List<Vector3> { anchor, anchor + new Vector3(0, 20f, 0), anchor + new Vector3(3f, 4f, 0) };
            Assert.IsNull(FloraForest.Refusal(anchor, 3f, upright, g, null), "its blades over the ground: it stands");
            var jutting = new List<Vector3> { anchor, anchor + new Vector3(0, 20f, 0), anchor + new Vector3(21f, 4f, 0) };
            Assert.AreEqual("juts", FloraForest.Refusal(anchor, 3f, jutting, g, null));
            var highTip = new List<Vector3> { anchor, anchor + new Vector3(0, 20f, 0), anchor + new Vector3(21f, 18f, 0) };
            Assert.IsNull(FloraForest.Refusal(anchor, 3f, highTip, g, null), "an upper tip may lean out over the edge");
        }

        [Test]
        public void ALyingShardIsNeverADonor()
        {
            var upright = new FloraForest.Cluster { Bounds = new Bounds(new Vector3(0, 10f, 0), new Vector3(8f, 20f, 8f)), Triangles = 40 };
            var lying = new FloraForest.Cluster { Bounds = new Bounds(new Vector3(0, 2f, 0), new Vector3(20f, 4f, 6f)), Triangles = 40 };
            Assert.IsTrue(FloraForest.IsDonor(upright, null));
            Assert.IsFalse(FloraForest.IsDonor(lying, null), "a flat shard lying on a root is litter, never copied onto a slope");
        }

        // ---- a made-up forest room, end to end ----------------------------------------------------------------------

        [Test]
        public void AForestRoomGetsRootedCopiesLightsWoodAndAir()
        {
            var built = FloraForest.ComputeData(Room(FloraForest.DefaultStrengths));
            Assert.AreEqual(3, built.GameClusters, "the three game plants");
            Assert.AreEqual(3, built.Donors);
            Assert.Greater(built.Placed, 0, built.Log);
            Assert.LessOrEqual(built.Placed, 6, "clamp(3 x .55, 6, 30) = 6");
            Assert.Greater(built.Plants.Count, 0);

            // every copy point stays off the walk below head height, and no point floats: the lowest of each copy is
            // at or under the ground (y 0)
            foreach (var pm in built.Plants)
            {
                Assert.AreEqual(pm.Vertices.Count, pm.Weights.Length, "sway weights for every vertex");
                foreach (var v in pm.Vertices)
                {
                    var f = WalkField(v.x, v.z);
                    if (v.y - f.y <= 3f * U) Assert.GreaterOrEqual(f.x, FloraForest.ClearMetres * U - 1e-3f, "clear of the walk");
                }
                float lowest = float.PositiveInfinity;
                foreach (var v in pm.Vertices) lowest = Mathf.Min(lowest, v.y);
                Assert.LessOrEqual(lowest, .01f, "rooted on the ground");
                Assert.GreaterOrEqual(lowest, -FloraForest.SinkMetres * U * 1.2f - .01f, "sunk only a little");
            }

            // lights: the game's plants and ours, each in its crystal's own hue at full value
            Assert.LessOrEqual(built.Lights.Count, FloraForest.MaxLights);
            Assert.IsTrue(built.Lights.Exists(l => l.Ours), "the copies light the ground too");
            Assert.IsTrue(built.Lights.Exists(l => !l.Ours), "and the game's own plants");
            foreach (var l in built.Lights) Assert.AreEqual(1f, l.Colour.maxColorComponent, 1e-3f);

            // the dark root mat is wood; the overlays cover it
            Assert.AreEqual(1, built.WoodMats);
            Assert.IsTrue(built.Overlays.Exists(o => o.Wood));
            foreach (var o in built.Overlays) Assert.AreEqual(o.Vertices.Count, o.Heights.Count);

            Assert.Greater(built.Motes, 0);
            Assert.LessOrEqual(built.Shafts, 3);
            StringAssert.StartsWith("ffx flora forest: test: plants ", built.Log);
        }

        [Test]
        public void ThePlanIsTheSameEveryTime()
        {
            var a = FloraForest.ComputeData(Room(FloraForest.DefaultStrengths));
            var b = FloraForest.ComputeData(Room(FloraForest.DefaultStrengths));
            Assert.AreEqual(a.Log, b.Log);
            Assert.AreEqual(a.Plants.Count, b.Plants.Count);
            for (int i = 0; i < a.Plants.Count; i++) CollectionAssert.AreEqual(a.Plants[i].Vertices, b.Plants[i].Vertices);
        }

        [Test]
        public void EachStrengthTurnsItsOwnPartOff()
        {
            var none = FloraForest.ComputeData(Room(Vector4.zero));
            Assert.AreEqual(0, none.Placed);
            Assert.AreEqual(0, none.Overlays.Count);
            Assert.AreEqual(0, none.Air.Count);
            Assert.IsTrue(none.IsEmpty);

            var woodOnly = FloraForest.ComputeData(Room(new Vector4(0f, 1f, 0f, 0f)));
            Assert.AreEqual(0, woodOnly.Placed);
            Assert.IsTrue(woodOnly.Overlays.TrueForAll(o => o.Wood), "only bark when the pools are off");

            var low = Room(FloraForest.DefaultStrengths);
            low.High = false;
            Assert.LessOrEqual(FloraForest.ComputeData(low).Placed, 4, "Low plants about 0.6 as many");
        }

        [Test]
        public void TheShadersAddLightAndNeverWriteDepth()
        {
            string dir = Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "Flora", "Resources");
            string light = File.ReadAllText(Path.Combine(dir, "FloraForestLight.shader"));
            StringAssert.Contains("Blend One One", light);
            StringAssert.Contains("ZWrite Off", light);
            StringAssert.Contains("ForestFinish(c0 + add, depth)", light, "the light goes in before the room's own tone curve");
            string air = File.ReadAllText(Path.Combine(dir, "FloraForestAir.shader"));
            StringAssert.Contains("ZWrite Off", air);
            StringAssert.Contains("FloraNearKeep", air, "the motes fade by the camera");
            string plant = File.ReadAllText(Path.Combine(dir, "FloraForestPlant.shader"));
            StringAssert.Contains("FoliageSurface.hlsl", plant, "the copies draw as the game's own plants do");
            StringAssert.Contains("FloraNearDitherClip", plant, "and clear the camera");
            Assert.IsNotNull(Resources.Load<Shader>("FloraForestLight"));
            Assert.IsNotNull(Resources.Load<Shader>("FloraForestAir"));
            Assert.IsNotNull(Resources.Load<Shader>("FloraForestPlant"));
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        /// <summary>A path 4 m wide along x (|z| under 2 m) at height 0: (distance from it, its height).</summary>
        private static Vector2 WalkField(float x, float z) => new Vector2(Mathf.Max(0f, Mathf.Abs(z) - 2f * U), 0f);

        /// <summary>Two crossed cards, <paramref name="metres"/> tall and wide, standing on <paramref name="at"/>.</summary>
        private static FloraForest.SourceMesh Plant(Vector3 at, float metres, int material)
        {
            float h = metres * U, w = metres * U * .5f;
            var v = new[]
            {
                at + new Vector3(-w, 0, 0), at + new Vector3(w, 0, 0), at + new Vector3(w, h, 0), at + new Vector3(-w, h, 0),
                at + new Vector3(0, 0, -w), at + new Vector3(0, 0, w), at + new Vector3(0, h, w), at + new Vector3(0, h, -w),
            };
            return new FloraForest.SourceMesh
            {
                Vertices = v,
                Uvs = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up, Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                Triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
                Kind = SceneKind.CrystalFoliage,
                MaterialIndex = material,
            };
        }

        private static FloraForest.MatFacts[] Mats(int count)
        {
            var m = new FloraForest.MatFacts[count];
            for (int i = 0; i < count; i++) m[i] = new FloraForest.MatFacts { Kind = SceneKind.CrystalFoliage, Glow = new Color(.3f, .6f, .9f, 1f) };
            return m;
        }

        private static void Square(FloraForest.SurfaceGrid g, float lo, float hi, float y)
        {
            g.Add(new Vector3(lo, y, lo), new Vector3(hi, y, lo), new Vector3(hi, y, hi), SceneKind.Mound);
            g.Add(new Vector3(lo, y, lo), new Vector3(hi, y, hi), new Vector3(lo, y, hi), SceneKind.Mound);
        }

        /// <summary>A 30 m square of dark root ground with a path across it and three of the game's crystal plants.</summary>
        private static FloraForest.Inputs Room(Vector4 strengths)
        {
            var input = new FloraForest.Inputs { Room = "test", Field = WalkField, Strengths = strengths, High = true };
            input.Materials = new[]
            {
                new FloraForest.MatFacts { Kind = SceneKind.CrystalFoliage, Glow = new Color(.3f, .6f, .9f, 1f), Saturation = .5f, Luminance = .6f },
                new FloraForest.MatFacts { Kind = SceneKind.Mound, Saturation = .1f, Luminance = .25f, Opaque = true },
            };
            // the ground: a grid of 5 m cells so the sampler has many triangles
            var gv = new List<Vector3>();
            var gt = new List<int>();
            float lo = -150f, cell = 50f;
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < 6; j++)
                {
                    int b = gv.Count;
                    float x = lo + i * cell, z = lo + j * cell;
                    gv.Add(new Vector3(x, 0, z)); gv.Add(new Vector3(x + cell, 0, z)); gv.Add(new Vector3(x + cell, 0, z + cell)); gv.Add(new Vector3(x, 0, z + cell));
                    gt.Add(b); gt.Add(b + 2); gt.Add(b + 1); gt.Add(b); gt.Add(b + 3); gt.Add(b + 2);
                }
            var gn = new Vector3[gv.Count];
            for (int i = 0; i < gn.Length; i++) gn[i] = Vector3.up;
            input.Sources.Add(new FloraForest.SourceMesh
            {
                Vertices = gv.ToArray(), Normals = gn, Uvs = new Vector2[gv.Count], Triangles = gt.ToArray(), Kind = SceneKind.Mound, MaterialIndex = 1,
            });
            input.Sources.Add(Plant(new Vector3(-80f, 0, 60f), 1.2f, 0));
            input.Sources.Add(Plant(new Vector3(40f, 0, -70f), .9f, 0));
            input.Sources.Add(Plant(new Vector3(100f, 0, 90f), 1.5f, 0));
            for (float x = -140f; x <= 140f; x += 10f) input.WalkPoints.Add(new Vector3(x, 0, 0));
            return input;
        }
    }
}
