// FFXU (lane B474, bridge-shadow): which room triangles over the walk mesh cast, and the cut map surfaces' caster pass.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public class OverheadCasterTests
    {
        // a 400 x 400 floor at y 0 (two triangles), x and z from -200 to 200
        private static OverheadFloor Floor(float y = 0, float half = 200)
        {
            var pts = new List<Vector3>
            {
                new(-half, y, -half), new(half, y, -half), new(half, y, half), new(-half, y, half),
            };
            return OverheadFloor.Build(pts, new[] { 0, 1, 2, 0, 2, 3 });
        }

        /// <summary>A flat quad (two triangles) at height y over [x0, x1] x [z0, z1].</summary>
        private static OverheadCasters.PartInput Quad(float x0, float x1, float z0, float z1, float y, bool sky = false) => new()
        {
            Points = new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1) },
            Submeshes = new int[]?[] { new[] { 0, 1, 2, 0, 2, 3 } },
            Sky = sky,
        };

        [Test]
        public void ABridgeDeckOverThePathCasts()
        {
            // mihn05 (owner): the Oldroad bridge's deck, 30 units over the path under it, 40 wide: it casts
            var floor = Floor();
            var deck = Quad(-20, 20, -100, 100, 30);
            var plan = OverheadCasters.Plan(floor, new[] { deck });
            Assert.That(plan.Roofed, Is.False);
            Assert.That(plan.CastParts, Is.EqualTo(1), "the deck casts");
            Assert.That(plan.CastTriangles, Is.EqualTo(2));
            Assert.That(plan.Parts[0]!.Kept, Is.True);
            // 40 x 200 of 400 x 400 = 5%; a footprint counts every 8-unit cell a triangle's bounds touch (as the
            // census did), so the edge cells make it 6 x 26 of 50 x 50 cells
            Assert.That(plan.Parts[0]!.Footprint, Is.InRange(.05f, .07f));
        }

        [Test]
        public void TheGroundAndALowStepNeverCast()
        {
            // a triangle on the floor, or less than a person's height over it, is not overhead (its shade is baked)
            var floor = Floor();
            var ground = Quad(-100, 100, -100, 100, 0);
            var step = Quad(-10, 10, -10, 10, OverheadCasters.Clearance - 1);
            var plan = OverheadCasters.Plan(floor, new[] { ground, step });
            Assert.That(plan.OverheadTriangles, Is.Zero);
            Assert.That(plan.CastParts, Is.Zero);
        }

        [Test]
        public void ACeilingOverMostOfTheFloorDoesNotCast()
        {
            // a part whose overhead triangles cover more than PartMax of the floor is a ceiling or a dome
            var floor = Floor();
            var ceiling = Quad(-150, 150, -150, 150, 60);
            var plan = OverheadCasters.Plan(floor, new[] { ceiling });
            Assert.That(plan.OverheadTriangles, Is.EqualTo(2), "it is over the floor");
            Assert.That(plan.Parts[0]!.Footprint, Is.GreaterThan(OverheadCasters.PartMax));
            Assert.That(plan.Parts[0]!.Kept, Is.False);
            Assert.That(plan.CastTriangles, Is.Zero);
        }

        [Test]
        public void ABeamUnderOneBigCeilingDoesNotCast()
        {
            // review B474 (bvyt10, djyt01, dome01): indoors under one ceiling part, which PartMax drops; the beams
            // hung under it must not cast either, so the ceiling still counts towards the room's roof
            var floor = Floor();
            var ceiling = Quad(-200, 200, -200, 200, 80);
            var beam = Quad(-10, 10, -200, 200, 40);
            var plan = OverheadCasters.Plan(floor, new[] { ceiling, beam });
            Assert.That(plan.Parts[0]!.Kept, Is.False, "the ceiling is over PartMax");
            Assert.That(plan.Parts[1]!.Footprint, Is.LessThanOrEqualTo(OverheadCasters.PartMax));
            Assert.That(plan.RoomShare, Is.GreaterThan(OverheadCasters.RoomMax));
            Assert.That(plan.Roofed, Is.True);
            Assert.That(plan.CastTriangles, Is.Zero);
        }

        [Test]
        public void ASkyDomeDoesNotRoofTheRoom()
        {
            // the sky over an outdoor room is not a roof: the bridge under it still casts
            var floor = Floor();
            var sky = Quad(-200, 200, -200, 200, 300, sky: true);
            var deck = Quad(-20, 20, -100, 100, 30);
            var plan = OverheadCasters.Plan(floor, new[] { sky, deck });
            Assert.That(plan.Roofed, Is.False);
            Assert.That(plan.CastTriangles, Is.EqualTo(2));
        }

        [Test]
        public void ARoomRoofedByManySmallPartsCastsNothingOverhead()
        {
            // indoors: beams and panels each under PartMax, together over RoomMax of the floor
            var floor = Floor();
            var parts = new List<OverheadCasters.PartInput?>();
            for (int i = 0; i < 5; i++) parts.Add(Quad(-200 + i * 80, -200 + (i + 1) * 80, -200, 200, 50));
            var plan = OverheadCasters.Plan(floor, parts);
            foreach (var p in plan.Parts) Assert.That(p!.Footprint, Is.LessThanOrEqualTo(OverheadCasters.PartMax));
            Assert.That(plan.RoomShare, Is.GreaterThan(OverheadCasters.RoomMax));
            Assert.That(plan.Roofed, Is.True);
            Assert.That(plan.CastParts, Is.Zero);
            Assert.That(plan.CastTriangles, Is.Zero);
        }

        [Test]
        public void SkyPartsNeverCast()
        {
            var floor = Floor();
            var cloud = Quad(-20, 20, -20, 20, 300, sky: true);
            var plan = OverheadCasters.Plan(floor, new[] { cloud });
            Assert.That(plan.OverheadTriangles, Is.EqualTo(2));
            Assert.That(plan.CastParts, Is.Zero);
        }

        [Test]
        public void AWallBesideTheFloorDoesNotThrowAStripAcrossIt()
        {
            // a vertical wall face standing at the floor's edge (x = 200), its centre off the floor: only its corners
            // reach the floor's rim, and a steep face counts by its centre alone
            var floor = Floor();
            var wall = new OverheadCasters.PartInput
            {
                Points = new[] { new Vector3(200, 40, -50), new Vector3(200, 80, -50), new Vector3(205, 80, 50), new Vector3(205, 40, 50) },
                Submeshes = new int[]?[] { new[] { 0, 1, 2, 0, 2, 3 } },
            };
            Assert.That(OverheadCasters.Plan(floor, new[] { wall }).OverheadTriangles, Is.Zero);
        }

        [Test]
        public void ARailEdgeOverTheFloorCountsByItsCorner()
        {
            // a level rail card that only reaches over the path with one corner still casts (not steep)
            var floor = Floor(half: 100);
            var rail = new OverheadCasters.PartInput
            {
                Points = new[] { new Vector3(95, 30, 0), new Vector3(140, 30, 0), new Vector3(140, 30, 10) },
                Submeshes = new int[]?[] { new[] { 0, 1, 2 } },
            };
            var plan = OverheadCasters.Plan(floor, new[] { rail });
            Assert.That(plan.CastTriangles, Is.EqualTo(1));
        }

        [Test]
        public void SubmeshesThatCannotCastAreLeftOut()
        {
            // a null submesh (a glow, a film: no caster pass) is skipped; the other casts
            var floor = Floor();
            var deck = Quad(-20, 20, -100, 100, 30);
            deck.Submeshes = new int[]?[] { null, new[] { 0, 1, 2, 0, 2, 3 } };
            var plan = OverheadCasters.Plan(floor, new[] { deck });
            Assert.That(plan.Parts[0]!.Submeshes[0], Is.Empty);
            Assert.That(plan.Parts[0]!.Submeshes[1].Length, Is.EqualTo(6));
        }

        [Test]
        public void BlockedWalkTrianglesAreNotFloor()
        {
            // the walk mesh's blocked kinds (1, 14) keep the player out: a deck over them is not over the path
            var walk = new FFXU.Runtime.RoomMap.WalkMesh
            {
                Vertices = new float[] { -100, 0, -100, 100, 0, -100, 100, 0, 100, -100, 0, 100 },
                Triangles = new[] { 0, 1, 2, 0, 0, 0, 1, 0, 2, 3, 0, 0, 0, 14 },
            };
            Assert.That(OverheadFloor.FromWalk(walk).TriangleCount, Is.Zero);
            walk.Triangles[6] = 0;
            Assert.That(OverheadFloor.FromWalk(walk).TriangleCount, Is.EqualTo(1));
        }

        [Test]
        public void CompactKeepsOnlyTheUsedVertices()
        {
            var verts = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, Vector3.one };
            var uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one, Vector2.zero };
            var mesh = OverheadCasters.Compact(new[] { System.Array.Empty<int>(), new[] { 4, 2, 1 } }, verts, null, uv, null, null);
            Assert.That(mesh.Vertices, Is.EqualTo(new[] { Vector3.one, Vector3.up, Vector3.right }));
            Assert.That(mesh.Uv0, Is.EqualTo(new[] { Vector2.zero, Vector2.up, Vector2.right }));
            Assert.That(mesh.Submeshes.Length, Is.EqualTo(1));
            Assert.That(mesh.SourceSubmesh, Is.EqualTo(new[] { 1 }));
            Assert.That(mesh.Submeshes[0], Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(mesh.Triangles, Is.EqualTo(1));
        }

        [Test]
        public void ACutMapSurfaceHasTheCasterPassButAPartOfCutCardsAloneDoesNotCastWhole()
        {
            // mihn05: the bridge's deck and rails are cut cards (SrcAlpha/OneMinusSrcAlpha, cut, depth write); the map
            // rule gave them no caster pass, so even drawn over the path they threw nothing
            LiveLook.ResetForTest(classic: false, pinned: false);
            var deck = MapMaterial(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, .5f);
            var solid = MapMaterial(BlendMode.One, BlendMode.Zero, 0);
            var go = new GameObject("part");
            try
            {
                ShadowSettings.Material(deck, "map");
                ShadowSettings.Material(solid, "map");
                Assert.IsTrue(deck.GetShaderPassEnabled("ShadowCaster"), "a cut map surface casts (clipped by its cut)");
                Assert.That(deck.GetFloat("_ShadowReceive"), Is.EqualTo(1));
                Assert.IsTrue(solid.GetShaderPassEnabled("ShadowCaster"));
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { deck };
                Assert.IsFalse(ShadowSettings.HasMapShadowMaterial(r), "a part of cut cards alone never casts whole (grass props)");
                r.sharedMaterials = new[] { deck, solid };
                Assert.IsTrue(ShadowSettings.HasMapShadowMaterial(r));
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(deck); Object.DestroyImmediate(solid); }
        }

        [Test]
        public void ClassicGivesCutMapSurfacesNoCasterPass()
        {
            LiveLook.ResetForTest(classic: true, pinned: true);
            var deck = MapMaterial(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, .5f);
            try
            {
                ShadowSettings.Material(deck, "map");
                Assert.IsFalse(deck.GetShaderPassEnabled("ShadowCaster"));
            }
            finally { Object.DestroyImmediate(deck); LiveLook.ResetForTest(classic: false, pinned: false); }
        }

        [Test]
        public void DrawingTheCastersEachFrameAllocatesNothing()
        {
            // the test-box bench (mihn05, bvyt10) showed +0.6 KB a frame from Renderer.sharedMaterials, a new array per call
            LiveLook.ResetForTest(classic: false, pinned: false);
            var deck = MapMaterial(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, .5f);
            ShadowSettings.Material(deck, "map");
            var go = new GameObject("bridge");
            try
            {
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { deck, deck };
                r.shadowCastingMode = ShadowCastingMode.Off;
                var verts = new[] { Vector3.zero, Vector3.right, Vector3.forward, Vector3.one };
                var data = OverheadCasters.Compact(new[] { new[] { 0, 1, 2 }, new[] { 1, 3, 2 } }, verts, null, null, null, null);
                OverheadCasterView.AddForTest(r, data);
                for (int i = 0; i < 4; i++) OverheadCasterView.DrawForTest();
                Assert.That(OverheadCasterView.Draws, Is.EqualTo(2), "both submeshes go to the shadow map");
                if (!AllocCounter.Available) Assert.Ignore("no allocation counter in this editor");
                long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 64; i++) OverheadCasterView.DrawForTest();
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0L), $"64 frames of caster draws allocated {bytes} bytes");
            }
            finally { OverheadCasterView.Clear(); Object.DestroyImmediate(go); Object.DestroyImmediate(deck); }
        }

        private static Material MapMaterial(BlendMode src, BlendMode dst, float cut)
        {
            var m = new Material(Resources.Load<Shader>("ClassicMap"));
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_ZWrite", 1);
            m.SetFloat("_AlphaThreshold", cut);
            if (cut > 0) m.EnableKeyword("FFX_ALPHA_TEST");
            return m;
        }
    }
}
