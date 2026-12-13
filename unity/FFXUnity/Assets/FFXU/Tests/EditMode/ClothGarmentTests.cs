// FFXU (lane B247): EditMode tests for the garment rules. A cloth surface drawn by its skin (nothing simulates it:
// the party picker, a reserve portrait, a character the game's camera does not draw) hangs from its pins and never
// from a leg joint deeper than they are (GarmentSkin.Hang); a high-detail cloth surface driven by the low-poly cloth
// of the game keeps its own pins (GarmentSkin.PinHold, ClothView.EvalSwappedSurface); and the party models are
// counted in both looks (FFXU_HD_CENSUS_DIR).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothGarmentTests
    {
        private static readonly int[] StripTriangles = { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 };
        private static readonly int[] StripSlots = { 0, 1, 2, 3, 4, 5 };
        /// <summary>Off the legs, the left thigh, its knee, the right thigh, its knee.</summary>
        private static readonly byte[] Depth = { 0, 1, 2, 1, 2 };

        [TearDown]
        public void TearDown() => LiveLook.ForgetForTest();

        private static BoneWeight Only(int bone) => new BoneWeight { boneIndex0 = bone, weight0 = 1f };

        private static BoneWeight Mix(int a, float wa, int b, float wb) =>
            new BoneWeight { boneIndex0 = a, weight0 = wa, boneIndex1 = b, weight1 = wb };

        private static float Weight(in BoneWeight w, int bone) =>
            (w.boneIndex0 == bone ? w.weight0 : 0f) + (w.boneIndex1 == bone ? w.weight1 : 0f)
            + (w.boneIndex2 == bone ? w.weight2 : 0f) + (w.boneIndex3 == bone ? w.weight3 : 0f);

        /// <summary>Same skin: the same weight on every bone (the order of a vertex's influences does not matter).</summary>
        private static bool Same(in BoneWeight a, in BoneWeight b)
        {
            int[] bones = { a.boneIndex0, a.boneIndex1, a.boneIndex2, a.boneIndex3, b.boneIndex0, b.boneIndex1, b.boneIndex2, b.boneIndex3 };
            foreach (int bone in bones)
                if (Mathf.Abs(Weight(a, bone) - Weight(b, bone)) > 1e-4f) return false;
            return true;
        }

        /// <summary>
        /// Pelvis (element 10), the left thigh (20) with its knee (21) under it, the right thigh (30) with its knee (31).
        /// </summary>
        private static SkinnedMeshRenderer Rig()
        {
            var root = new GameObject("garment rig");
            var bones = new Transform[5];
            int[] element = { 10, 20, 21, 30, 31 };
            for (int b = 0; b < bones.Length; b++)
            {
                bones[b] = new GameObject("SkeletonNode_" + element[b]).transform;
                bones[b].parent = b == 2 ? bones[1] : b == 4 ? bones[3] : root.transform;
            }
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.bones = bones;
            smr.rootBone = bones[0];
            return smr;
        }

        /// <summary>
        /// A cloth strip of three rows: the top row sewn on, two free rows. Each vertex is its own slot (100 + vertex)
        /// of the surface in UV channel 2.
        /// </summary>
        private static Mesh Strip(BoneWeight[] weights, Color32[] colours)
        {
            var mesh = new Mesh { name = "garment strip" };
            mesh.vertices = new[]
            {
                new Vector3(0f, -10f, 0f), new Vector3(1f, -10f, 0f), new Vector3(0f, -9f, 0f),
                new Vector3(1f, -9f, 0f), new Vector3(0f, -8f, 0f), new Vector3(1f, -8f, 0f),
            };
            mesh.colors32 = colours;
            mesh.boneWeights = weights;
            var uv = new Vector4[6];
            for (int i = 0; i < uv.Length; i++) uv[i] = new Vector4(100 + i, 0f, 0f, 0f);
            mesh.SetUVs(2, uv);
            var bind = new Matrix4x4[5];
            for (int b = 0; b < bind.Length; b++) bind[b] = Matrix4x4.identity;
            mesh.bindposes = bind;
            mesh.triangles = StripTriangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static List<ClothView.Binding> Bindings(SkinnedMeshRenderer smr) => new()
        {
            new ClothView.Binding { Renderer = smr, Submesh = 0, Surface = new ClothView.Surface(1, 5, 100, 6, 2) },
        };

        /// <summary>The top row sewn on (raw red 26); the rest free (raw red 255).</summary>
        private static Color32[] TopRowPinned() => new[]
        {
            new Color32(26, 0, 0, 0), new Color32(26, 0, 0, 0), new Color32(255, 0, 0, 0),
            new Color32(255, 0, 0, 0), new Color32(255, 0, 0, 0), new Color32(255, 0, 0, 0),
        };

        private static Mesh Hung(Mesh source, BoneWeight[] weights)
        {
            var copy = UnityEngine.Object.Instantiate(source);
            copy.boneWeights = weights;
            return copy;
        }

        /// <summary>The rule for a mesh nothing simulates: no free cloth vertex follows a leg deeper than its pin does.</summary>
        private static void AssertHangs(Mesh mesh, IReadOnlyList<ClothView.Binding> bindings)
        {
            var left = GarmentSkin.Hang(mesh, bindings, Depth);
            if (left == null) return;
            var before = mesh.boneWeights;
            for (int v = 0; v < before.Length; v++)
                if (!Same(left[v], before[v]))
                    Assert.Fail($"vertex {v} follows the legs deeper than its pin (leg weight {GarmentSkin.OnLegs(before[v], Depth):F2}, depth {GarmentSkin.LegDepthOf(before[v], Depth):F2})");
        }

        [Test]
        public void PinHoldIsOneAtAPinAndHalfWayNextToIt()
        {
            var hold = GarmentSkin.PinHold(StripTriangles, StripSlots, new[] { true, false, false, false, false, false }, 6);
            Assert.IsNotNull(hold);
            Assert.AreEqual(1f, hold![0], "the pin holds its skin");
            Assert.AreEqual(0.5f, hold[1], "the slot next to the pin keeps half");
            Assert.AreEqual(0.5f, hold[2], "the slot next to the pin keeps half");
            Assert.AreEqual(0f, hold[3]);
            Assert.AreEqual(0f, hold[4]);
            Assert.AreEqual(0f, hold[5]);
        }

        [Test]
        public void PinHoldIsNothingWithoutAPinAndLeavesAFarPieceAlone()
        {
            Assert.IsNull(GarmentSkin.PinHold(StripTriangles, StripSlots, new bool[6], 6), "nothing is sewn on: nothing is held");

            // pinned one edge in from the end: the slots beyond stay with the low-poly cloth
            var late = new[] { false, false, false, false, true, false };
            var hold = GarmentSkin.PinHold(StripTriangles, StripSlots, late, 6)!;
            Assert.AreEqual(0f, hold[0]);
            Assert.AreEqual(0f, hold[1]);
            Assert.AreEqual(1f, hold[4]);
            Assert.AreEqual(0.5f, hold[2]);
            Assert.AreEqual(0.5f, hold[3]);
            Assert.AreEqual(0.5f, hold[5]);
        }

        [Test]
        public void AHeldSlotKeepsItsSkinAndItsNeighbourHalf()
        {
            var positions = new[] { new Vector3(1f, 2f, 3f), new Vector3(10f, 20f, 30f), new Vector3(100f, 200f, 300f) };
            var weights = new[] { 1f, 1f, 1f };
            var binds = new[]
            {
                new ClothRetargetMap.TriBind(0, 1, 2, 1f, 0f, 0f, 0f),
                new ClothRetargetMap.TriBind(0, 1, 2, 0f, 1f, 0f, 0f),
                new ClothRetargetMap.TriBind(0, 1, 2, 0f, 0f, 1f, 0f),
            };
            var dst = new Vector4[3];
            float[]? hold = { 1f, 0.5f, 0f };
            int weighted = ClothView.EvalSwappedSurface(positions, weights, 3, binds, dst, hold);
            Assert.AreEqual(0f, dst[0].w, 1e-6f, "a pin is drawn by its own skin");
            Assert.AreEqual(0.5f, dst[1].w, 1e-6f);
            Assert.AreEqual(1f, dst[2].w, 1e-6f);
            Assert.AreEqual(1f, dst[0].x, 1e-6f, "the point is still the transferred one");
            Assert.AreEqual(20f, dst[1].y, 1e-6f);
            Assert.AreEqual(300f, dst[2].z, 1e-6f);
            Assert.AreEqual(2, weighted, "a held pin is not one the low-poly cloth moves");

            // without the hold the low-poly cloth took all three: pins sewn to the body drawn off it (the tear)
            weighted = ClothView.EvalSwappedSurface(positions, weights, 3, binds, dst);
            Assert.AreEqual(1f, dst[0].w, 1e-6f);
            Assert.AreEqual(3, weighted);
        }

        [Test]
        public void FreeClothVerticesHangFromTheirPinsNotTheLegs()
        {
            var smr = Rig();
            Mesh? copy = null;
            try
            {
                var source = new[]
                {
                    Only(0), Only(0),                               // the top row: sewn on the pelvis
                    Only(1), Only(4),                               // a thigh, the other knee
                    Mix(0, 0.4f, 2, 0.6f), Only(0),                 // part pelvis, part a knee; one already off the legs
                };
                BoneWeight[] expected = { source[0], source[1], Only(0), Only(0), Only(0), source[5] };
                var mesh = Strip(source, TopRowPinned());
                var bindings = Bindings(smr);
                smr.sharedMesh = mesh;

                var hung = GarmentSkin.Hang(mesh, bindings, Depth);
                Assert.IsNotNull(hung, "vertices on the legs change");
                Assert.AreEqual(source.Length, hung!.Length);
                for (int v = 0; v < source.Length; v++)
                {
                    Assert.AreEqual(Weight(expected[v], 0), Weight(hung[v], 0), 1e-5f, $"vertex {v}: the pin's skin");
                    Assert.AreEqual(0f, GarmentSkin.OnLegs(hung[v], Depth), 1e-5f, $"vertex {v}: no leg bone");
                }
                copy = Hung(mesh, hung);
                AssertHangs(copy, bindings);
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(smr.gameObject);
            }
        }

        [Test]
        public void TheRuleFailsOnAModelThatKeepsTheLegWeights()
        {
            // the same strip as the party picker stages it: with the weights the model came with, the free rows
            // follow the legs
            var smr = Rig();
            try
            {
                var source = new[] { Only(0), Only(0), Only(1), Only(4), Mix(0, 0.4f, 2, 0.6f), Only(0) };
                var mesh = Strip(source, TopRowPinned());
                var bindings = Bindings(smr);
                smr.sharedMesh = mesh;

                Assert.Greater(GarmentSkin.OnLegs(source[2], Depth), 0.99f);
                Assert.Throws<AssertionException>(() => AssertHangs(mesh, bindings));
            }
            finally { UnityEngine.Object.DestroyImmediate(smr.gameObject); }
        }

        [Test]
        public void AKneeFollowsItsThighPinAndAThighNextToAThighPinIsKept()
        {
            // both pins on a thigh: the knee under it follows the thigh; a vertex half on that thigh is within its pin
            var smr = Rig();
            Mesh? copy = null;
            try
            {
                var source = new[] { Only(1), Only(1), Only(2), Mix(0, 0.5f, 1, 0.5f), Only(4), Only(1) };
                var mesh = Strip(source, TopRowPinned());
                var bindings = Bindings(smr);
                smr.sharedMesh = mesh;
                var hung = GarmentSkin.Hang(mesh, bindings, Depth)!;
                Assert.AreEqual(1f, Weight(hung[2], 1), 1e-5f, "the knee now follows the thigh its pin is on");
                Assert.AreEqual(0f, GarmentSkin.BelowThigh(hung[2], Depth), 1e-5f);
                Assert.IsTrue(Same(hung[3], source[3]), "half a thigh is not deeper than a thigh");
                Assert.AreEqual(1f, Weight(hung[4], 1), 1e-5f, "the other knee follows the other thigh's pin");
                copy = Hung(mesh, hung);
                AssertHangs(copy, bindings);
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(smr.gameObject);
            }
        }

        [Test]
        public void AFreeVertexNeverHangsDeeperThanItsPin()
        {
            // Kimahri's loincloth: one of its pins is part on a thigh. A corner on a knee takes the pin's skin.
            var smr = Rig();
            Mesh? copy = null;
            try
            {
                var source = new[] { Mix(0, 0.6f, 1, 0.4f), Only(0), Only(2), Only(4), Only(2), Only(0) };
                var mesh = Strip(source, TopRowPinned());
                var bindings = Bindings(smr);
                smr.sharedMesh = mesh;
                var hung = GarmentSkin.Hang(mesh, bindings, Depth)!;
                for (int v = 2; v <= 4; v++)
                {
                    Assert.AreEqual(0f, GarmentSkin.BelowThigh(hung[v], Depth), 1e-5f, $"vertex {v}: no knee");
                    Assert.LessOrEqual(GarmentSkin.LegDepthOf(hung[v], Depth), 0.4f + 1e-5f, $"vertex {v}: no deeper than its pin");
                }
                copy = Hung(mesh, hung);
                AssertHangs(copy, bindings);
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(smr.gameObject);
            }
        }

        [Test]
        public void AGarmentWithinItsPinsIsLeftAlone()
        {
            var smr = Rig();
            try
            {
                // the second pin is 30 % on a thigh; the free vertex next to it 20 %: kept, mesh and all
                var source = new[] { Only(0), Mix(0, 0.7f, 1, 0.3f), Only(0), Mix(0, 0.8f, 1, 0.2f), Only(0), Only(0) };
                var mesh = Strip(source, TopRowPinned());
                smr.sharedMesh = mesh;
                Assert.IsNull(GarmentSkin.Hang(mesh, Bindings(smr), Depth), "nothing to change: the model's own mesh is kept");
                Assert.IsNull(GarmentSkin.Hang(mesh, Array.Empty<ClothView.Binding>(), Depth), "no cloth bound");
            }
            finally { UnityEngine.Object.DestroyImmediate(smr.gameObject); }
        }

        [Test]
        public void APieceTheModelPinsNowhereIsLeftAlone()
        {
            // no vertex is marked: the simulation's own pins (nearest the carrying bone) are not seams of the model
            var smr = Rig();
            try
            {
                var source = new[] { Only(1), Only(1), Only(2), Only(2), Only(2), Only(2) };
                var colours = Enumerable.Repeat(new Color32(255, 0, 0, 0), 6).ToArray();
                var mesh = Strip(source, colours);
                smr.sharedMesh = mesh;
                Assert.IsNull(GarmentSkin.Hang(mesh, Bindings(smr), Depth));
            }
            finally { UnityEngine.Object.DestroyImmediate(smr.gameObject); }
        }

        [Test]
        public void LegDepthIsZeroOffTheLegsOneOnAThighTwoUnderIt()
        {
            var smr = Rig();
            try
            {
                var depth = GarmentSkin.LegDepth(smr.bones, 20, 30);
                Assert.AreEqual(0, depth[0], "the pelvis");
                Assert.AreEqual(1, depth[1], "the left thigh");
                Assert.AreEqual(2, depth[2], "the knee under it");
                Assert.AreEqual(1, depth[3], "the right thigh");
                Assert.AreEqual(2, depth[4], "its knee");
                var w = Mix(0, 0.5f, 4, 0.5f);
                Assert.AreEqual(0.5f, GarmentSkin.OnLegs(w, depth), 1e-6f);
                Assert.AreEqual(0.5f, GarmentSkin.BelowThigh(w, depth), 1e-6f);
                Assert.AreEqual(1f, GarmentSkin.LegDepthOf(w, depth), 1e-6f);
                Assert.AreEqual(0f, GarmentSkin.OnLegs(w, new byte[5]), 1e-6f);
                Assert.IsFalse(GarmentSkin.Deeper(Mix(0, 0.5f, 1, 0.5f), Only(1), depth), "half a thigh is not deeper than a thigh");
                Assert.IsTrue(GarmentSkin.Deeper(Mix(0, 0.2f, 2, 0.8f), Mix(0, 0.5f, 1, 0.5f), depth), "a knee under a pin half on a thigh");
            }
            finally { UnityEngine.Object.DestroyImmediate(smr.gameObject); }
        }

        [Test]
        public void TheLegShareGoesToThePinAndTheRestStays()
        {
            // 60 % on a knee and 40 % on the pelvis, hanging from a pin 70 % pelvis and 30 % on a thigh
            var r = GarmentSkin.OffLegs(Mix(2, 0.6f, 0, 0.4f), Mix(0, 0.7f, 1, 0.3f), 0.6f, Depth);
            Assert.AreEqual(0.82f, Weight(r, 0), 1e-5f, "its own pelvis and the pin's");
            Assert.AreEqual(0.18f, Weight(r, 1), 1e-5f, "the share given to the pin, as the pin is");
            Assert.AreEqual(0f, Weight(r, 2), 1e-5f, "the knee is gone");
            Assert.AreEqual(1f, r.weight0 + r.weight1 + r.weight2 + r.weight3, 1e-5f);

            // all on a leg: the pin's skin
            r = GarmentSkin.OffLegs(Only(2), Mix(0, 0.7f, 1, 0.3f), 1f, Depth);
            Assert.AreEqual(0.7f, Weight(r, 0), 1e-5f);
            Assert.AreEqual(0.3f, Weight(r, 1), 1e-5f);

            // more influences than a vertex can carry: the four largest survive and add up to 1
            var many = new BoneWeight { boneIndex0 = 0, weight0 = 0.4f, boneIndex1 = 1, weight1 = 0.15f, boneIndex2 = 2, weight2 = 0.15f, boneIndex3 = 3, weight3 = 0.3f };
            r = GarmentSkin.OffLegs(many, new BoneWeight { boneIndex0 = 4, weight0 = 0.6f, boneIndex1 = 5, weight1 = 0.4f }, 0.6f, Depth);
            Assert.AreEqual(1f, r.weight0 + r.weight1 + r.weight2 + r.weight3, 1e-5f);
            Assert.AreEqual(0f, Weight(r, 1) + Weight(r, 2) + Weight(r, 3), 1e-5f, "no leg bone is left of its own");
            Assert.AreEqual(0.4f, Weight(r, 0), 1e-5f);
            Assert.AreEqual(0.36f, Weight(r, 4), 1e-5f);
            Assert.AreEqual(0.24f, Weight(r, 5), 1e-5f);
        }

        [Test]
        public void AVertexPartlyOnALegGivesOnlyThatPartToItsPin()
        {
            var smr = Rig();
            Mesh? copy = null;
            try
            {
                var source = new[] { Only(0), Only(0), Only(0), Mix(0, 0.5f, 3, 0.5f), Only(0), Only(0) };
                var mesh = Strip(source, TopRowPinned());
                var bindings = Bindings(smr);
                smr.sharedMesh = mesh;
                var hung = GarmentSkin.Hang(mesh, bindings, Depth)!;
                Assert.AreEqual(1f, Weight(hung[3], 0), 1e-5f, "its own pelvis and the half that was on the thigh");
                Assert.AreEqual(0f, GarmentSkin.OnLegs(hung[3], Depth), 1e-5f);
                copy = Hung(mesh, hung);
                AssertHangs(copy, bindings);
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(smr.gameObject);
            }
        }

        // ---- the party models -------------------------------------------------------------------------------------------

        private static readonly string[] Party =
        {
            "c001", "c002", "c003", "c004", "c005", "c006", "c007",
            "c101", "c102", "c103", "c104", "c105", "c106", "c107",
        };

        private sealed class Count
        {
            public int Piece, Sub, Free, Pins, Real, Added, OnLeg, Beyond, Moved;
            public float LegBefore, LegAfter;
            public string Mesh = "";
        }

        /// <summary>
        /// The cloth surfaces of <paramref name="inst"/> as its renderers stand: per surface its pins (those the model
        /// marks, and those the simulation adds to a piece it pins nowhere), its free vertices, those on leg bones,
        /// those that follow a leg deeper than the pin they hang from, those <see cref="GarmentSkin.Hang"/> changes,
        /// and the leg weight before and after it. <paramref name="hair"/>: the sheets rebuilt as hair cards in the
        /// Remastered look, skipped in both. <paramref name="left"/>: something is still changed.
        /// </summary>
        private static List<Count> Census(ClassicLibrary.Instance inst, string id, string path,
            HashSet<ClothView.Binding> hair, out bool left)
        {
            var map = RigMaps.For(id, path);
            Assert.IsNotNull(map, $"{id}: rig map beside the glb");
            Assert.IsTrue(GarmentSkin.Thighs(map!, out int leftThigh, out int rightThigh), $"{id}: both thighs in the rig map");
            var list = new List<Count>();
            left = false;
            var tris = new List<int>();
            var verts = new List<Vector3>();
            var uvs = new List<Vector4>();
            foreach (var part in inst.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr || smr.sharedMesh == null) continue;
                var mine = new List<ClothView.Binding>();
                foreach (var b in inst.Cloth) if (b.Renderer == smr) mine.Add(b);
                if (mine.Count == 0) continue;
                var mesh = smr.sharedMesh;
                var depth = GarmentSkin.LegDepth(smr.bones, leftThigh, rightThigh);
                var weights = mesh.boneWeights;
                var colours = mesh.colors32;
                var hung = GarmentSkin.Hang(mesh, mine, depth);
                mesh.GetVertices(verts);
                mesh.GetUVs(mine[0].Surface.UV, uvs);
                var bind = mesh.bindposes;
                var origins = new Vector3[bind.Length];
                for (int b = 0; b < bind.Length; b++) origins[b] = bind[b].inverse.MultiplyPoint3x4(Vector3.zero);
                foreach (var binding in mine)
                {
                    // a hair sheet hangs from the head by the hair's own weights: not a garment
                    if (binding.HairSurface || hair.Contains(binding)) continue;
                    mesh.GetTriangles(tris, binding.Submesh);
                    var seen = new HashSet<int>(tris);
                    var c = new Count { Piece = binding.Surface.Piece, Sub = binding.Submesh, Mesh = mesh.name };
                    // the surface as the cloth sees it: one slot per place, its pins, and the pin each free slot hangs from
                    var slot = new float[verts.Count];
                    var red = new float[verts.Count];
                    for (int i = 0; i < verts.Count; i++)
                    {
                        slot[i] = i < uvs.Count ? uvs[i].x : -1f;
                        red[i] = i < colours.Length ? colours[i].r / 255f : 1f;
                    }
                    var topology = uvs.Count == verts.Count
                        ? ClothFallback.Build(verts, slot, red, tris, weights, binding.Surface.First, binding.Surface.Count, origins) : null;
                    for (int k = 0; topology != null && k < topology.Count; k++)
                    {
                        if (topology.Rep[k] < 0 || !topology.Pinned[k]) continue;
                        if (red[topology.Rep[k]] <= 0.3f) c.Real++; else c.Added++;
                    }
                    foreach (int v in seen)
                    {
                        if ((uint)v >= (uint)weights.Length) continue;
                        bool pin = colours.Length == weights.Length && colours[v].r <= 76;
                        if (pin) { c.Pins++; continue; }
                        c.Free++;
                        float before = GarmentSkin.OnLegs(weights[v], depth);
                        c.LegBefore += before;
                        if (hung != null && !Same(hung[v], weights[v])) { c.Moved++; left = true; }
                        c.LegAfter += hung != null ? GarmentSkin.OnLegs(hung[v], depth) : before;
                        if (before <= 0.01f) continue;
                        c.OnLeg++;
                        int k = topology != null && v < slot.Length ? Mathf.RoundToInt(slot[v]) - binding.Surface.First : -1;
                        int anchor = k >= 0 && k < topology!.Count ? topology.Anchor[k] : -1;
                        if (anchor < 0 || !topology.Pinned[anchor]) continue;
                        int mark = topology.Rep[anchor];
                        if (red[mark] <= 0.3f && GarmentSkin.Deeper(weights[v], weights[mark], depth)) c.Beyond++;
                    }
                    list.Add(c);
                }
            }
            return list;
        }

        /// <summary>The rule on a character as it stands: Hang changes nothing.</summary>
        private static void AssertInstanceHangs(ClassicLibrary.Instance inst, string id, string path, HashSet<ClothView.Binding> hair)
        {
            Census(inst, id, path, hair, out bool left);
            Assert.IsFalse(left, $"{id}: a free cloth vertex still follows a leg deeper than its pin");
        }

        [UnityTest]
        public IEnumerator PartyModelsHangFromTheirPinsCensus()
        {
            // Lane B247: every party model through the player's own import path, switched between the looks the way a
            // live switch does (SyncDetailMeshes): Classic shows the model as it came, Remastered the garment mesh.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");

            var root = new GameObject("GarmentCensus");
            var lines = new StringBuilder();
            var problems = new List<string>();
            var beyondAsTheyCame = new Dictionary<string, int>();
            int freeTotal = 0, onLegBefore = 0, onLegAfter = 0, beyondBefore = 0, beyondAfter = 0, modelsWithLegs = 0;
            var reported = new HashSet<string>();
            try
            {
                foreach (string id in Party)
                {
                    string path = Path.Combine(dir!, id + ".glb");
                    Assert.IsTrue(File.Exists(path), $"missing {path}");
                    var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
                    while (!load.IsCompleted) yield return null;
                    Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
                    Assert.IsNotNull(load.Result, $"{id}: loaded ClassicLibrary.Asset");
                    using var asset = load.Result!;
                    var make = asset.Instantiate(root.transform, CancellationToken.None);
                    while (!make.IsCompleted) yield return null;
                    Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
                    Assert.IsNotNull(make.Result, $"{id}: instantiated ClassicLibrary.Instance");
                    var inst = make.Result!;
                    try
                    {
                        bool smooth = inst.AppliedSmooth;

                        // the Remastered look: the garment mesh, and which cloth sheets are rebuilt as hair cards
                        LiveLook.ResetForTest(classic: false, pinned: false);
                        inst.SyncDetailMeshes(smooth);
                        // The hair is prepared on a worker (lane B246): the look is on when the call says so.
                        for (int ready = 0; !inst.SyncDetailMeshes(smooth) && ready < 20000; ready++) yield return null;
                        var hair = new HashSet<ClothView.Binding>(inst.Cloth.Where(b => b.HairSurface));
                        var after = Census(inst, id, path, hair, out _);

                        // the Classic look: the model as it came
                        LiveLook.ResetForTest(classic: true, pinned: false);
                        inst.SyncDetailMeshes(smooth);
                        // The hair is prepared on a worker (lane B246): the look is on when the call says so.
                        for (int ready = 0; !inst.SyncDetailMeshes(smooth) && ready < 20000; ready++) yield return null;
                        var before = Census(inst, id, path, hair, out _);
                        int came = 0;
                        foreach (var c in before) came += c.Beyond;
                        beyondAsTheyCame[id] = came;
                        // the rule fails on the model as it came (the picker's loincloth, the portrait's skirt)
                        if (came > 0)
                            Assert.Throws<AssertionException>(() => AssertInstanceHangs(inst, id, path, hair), $"{id}: the rule fails on the model as it came");

                        if (before.Count != after.Count)
                        {
                            problems.Add($"{id}: {before.Count} cloth surfaces in Classic, {after.Count} in Remastered");
                            continue;
                        }
                        for (int i = 0; i < before.Count; i++)
                        {
                            Count b = before[i], a = after[i];
                            string where = $"{id} piece {b.Piece} (sub {b.Sub}, mesh {a.Mesh})";
                            if (b.Piece != a.Piece || b.Free != a.Free || b.Pins != a.Pins)
                                problems.Add($"{where}: the surfaces differ between the looks");
                            if (a.Beyond != 0)
                                problems.Add($"{where}: {a.Beyond} free vertices follow a leg deeper than their pin in the Remastered look");
                            if (a.Moved != 0) problems.Add($"{where}: {a.Moved} free vertices would still change in the Remastered look");
                            if (a.LegAfter > b.LegBefore + 1e-3f) problems.Add($"{where}: leg weight gained {b.LegBefore:F2} -> {a.LegAfter:F2}");
                            freeTotal += b.Free; onLegBefore += b.OnLeg; onLegAfter += a.OnLeg; beyondBefore += b.Beyond; beyondAfter += a.Beyond;
                            lines.Append("garment census ").Append(id).Append(" piece ").Append(b.Piece).Append(" (sub ").Append(b.Sub)
                                .Append("): pins ").Append(b.Real).Append(" marked + ").Append(b.Added).Append(" added, free ").Append(b.Free)
                                .Append(", on a leg ").Append(b.OnLeg).Append(" -> ").Append(a.OnLeg).Append(", deeper than its pin ")
                                .Append(b.Beyond).Append(" -> ").Append(a.Beyond).Append(", changed ").Append(b.Moved).Append(" -> ")
                                .Append(a.Moved).Append(", leg weight ").Append(b.LegBefore.ToString("F1")).Append(" -> ")
                                .Append(a.LegAfter.ToString("F1")).AppendLine();
                        }
                        if (came > 0) modelsWithLegs++;
                        reported.Add(id);
                    }
                    finally
                    {
                        inst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                TestContext.WriteLine(lines.ToString());
            }
            Assert.AreEqual(Party.Length, reported.Count);
            TestContext.WriteLine($"garment census total: free vertices {freeTotal}, on a leg {onLegBefore} -> {onLegAfter}, deeper than its pin "
                + $"{beyondBefore} -> {beyondAfter}, models with such cloth as they came {modelsWithLegs} of {Party.Length}: "
                + string.Join(", ", beyondAsTheyCame.Select(kv => $"{kv.Key} {kv.Value}")));
            Assert.That(problems, Is.Empty, "the garment rule on the party models");
            Assert.Greater(beyondAsTheyCame["c002"], 0, "Yuna's skirts follow the legs deeper than their pins as the model came");
            Assert.Greater(beyondAsTheyCame["c004"], 0, "Kimahri's loincloth follows the legs deeper than its pins as the model came");
            Assert.AreEqual(0, beyondAfter, "in the Remastered look no free cloth vertex follows a leg deeper than its pin");
        }

        [UnityTest]
        public IEnumerator NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync()
        {
            // Lane B258: models without a PartyHairProfile (c008 Seymour) previously ran GetOrCreateGarment
            // synchronously on the main thread inside ApplyBaseMeshes. It must now run on the worker and cache.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c008");
            string path = Path.Combine(dir!, "c008.glb");
            if (!File.Exists(path)) Assert.Ignore($"missing {path}");

            var root = new GameObject("GarmentWorkerTest");
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                var load = ClassicLibrary.LoadForTestAsync(path, "chr", "c008", CancellationToken.None);
                while (!load.IsCompleted) yield return null;
                Assert.IsNull(load.Exception);
                using var asset = load.Result!;
                Assert.IsNotNull(asset);

                FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                ClassicLibrary.Asset.ForceSyncHairForTest = false;
                var make1 = asset.Instantiate(root.transform, CancellationToken.None);
                while (!make1.IsCompleted) yield return null;
                var workerInst = make1.Result!;
                Assert.IsNotNull(workerInst);
                try
                {
                    Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.SessionMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6,
                        "c008 garment hang must not solve on the main thread");
                    Assert.Greater(FFXU.Runtime.Looks.Hair.HairPrepCost.WorkerMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 0.0,
                        "c008 garment hang must run on a worker");
                    Assert.GreaterOrEqual(asset.GarmentCachedCount, 1, "garment result cached per source mesh");

                    // Second instance reuses the cache: neither main thread nor worker runs Hang again.
                    FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                    var make2 = asset.Instantiate(root.transform, CancellationToken.None);
                    while (!make2.IsCompleted) yield return null;
                    var cachedInst = make2.Result!;
                    try
                    {
                        Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.SessionMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6);
                        Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.WorkerMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6,
                            "cached garment mesh must skip the worker pass");
                    }
                    finally
                    {
                        cachedInst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(cachedInst.Root);
                    }

                    // Fresh asset on the synchronous path must produce identical boneWeights.
                    var loadSync = ClassicLibrary.LoadForTestAsync(path, "chr", "c008", CancellationToken.None);
                    while (!loadSync.IsCompleted) yield return null;
                    using var syncAsset = loadSync.Result!;
                    ClassicLibrary.Asset.ForceSyncHairForTest = true;
                    var makeSync = syncAsset.Instantiate(root.transform, CancellationToken.None);
                    while (!makeSync.IsCompleted) yield return null;
                    ClassicLibrary.Asset.ForceSyncHairForTest = false;
                    var syncInst = makeSync.Result!;
                    try
                    {
                        Assert.AreEqual(workerInst.Parts.Count, syncInst.Parts.Count);
                        for (int i = 0; i < workerInst.Parts.Count; i++)
                        {
                            if (workerInst.Parts[i].Renderer is not SkinnedMeshRenderer a
                                || syncInst.Parts[i].Renderer is not SkinnedMeshRenderer b) continue;
                            var wa = a.sharedMesh.boneWeights;
                            var wb = b.sharedMesh.boneWeights;
                            Assert.AreEqual(wa.Length, wb.Length, $"c008 part {i} boneWeight count");
                            for (int v = 0; v < wa.Length; v++)
                                Assert.IsTrue(Same(wa[v], wb[v]), $"c008 part {i} vertex {v} differs between worker and sync");
                        }
                    }
                    finally
                    {
                        syncInst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(syncInst.Root);
                    }
                }
                finally
                {
                    ClassicLibrary.Asset.ForceSyncHairForTest = false;
                    FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                    workerInst.DisposeCloth();
                    UnityEngine.Object.DestroyImmediate(workerInst.Root);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses()
        {
            // Lane B258: c005 / c105 have no free garment vertices to rebind. After the first pass discovers nothing to
            // change, later variants that hang the same input must skip the garment pass completely. Review B258: the
            // drape turns strips before the hang reads them, so a draped variant runs its own pass (on the worker,
            // never the main thread) and only a later variant with the same drape skips it.
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c005 and c105");

            var root = new GameObject("GarmentNoChangeTest");
            try
            {
                foreach (string id in new[] { "c005", "c105" })
                {
                    string path = Path.Combine(dir!, id + ".glb");
                    Assert.IsTrue(File.Exists(path), $"missing {path}");
                    LiveLook.ResetForTest(classic: false, pinned: false);
                    FFXU.Runtime.Looks.Hair.PartyHairSettings.SetTestOverride(true);
                    var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
                    while (!load.IsCompleted) yield return null;
                    using var asset = load.Result!;
                    var make = asset.Instantiate(root.transform, CancellationToken.None);
                    while (!make.IsCompleted) yield return null;
                    var inst = make.Result!;
                    try
                    {
                        Assert.GreaterOrEqual(asset.GarmentNoChangeCount, 1, $"{id}: no-change cached after first variant");

                        // A draped variant of the same source mesh: its own pass, all of it on the worker.
                        FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                        var make2 = asset.Instantiate(root.transform, CancellationToken.None, drapeCloth: true);
                        while (!make2.IsCompleted) yield return null;
                        var inst2 = make2.Result!;
                        try
                        {
                            Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.SessionMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6,
                                $"{id}: main thread must do no garment work on the draped variant");
                            int drapedNoChange = asset.GarmentNoChangeCount;

                            // Another draped variant (sheets off): the same hang input, so a cached "nothing to change"
                            // skips the pass.
                            FFXU.Runtime.Looks.Hair.PartyHairSettings.SetTestOverride(false);
                            FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                            bool smooth = FFXU.Runtime.Looks.ModelDetail.ModelDetailSettings.SmoothHandsEnabled;
                            for (int guard = 0; !inst2.SyncDetailMeshes(smooth); guard++)
                            {
                                if (guard > 20000) Assert.Fail($"{id}: the sheets-off variant was never ready");
                                yield return null;
                            }
                            Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.SessionMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6,
                                $"{id}: main thread must do no garment work on the second draped variant");
                            Assert.GreaterOrEqual(drapedNoChange, 1, $"{id}: the draped hang changed nothing either");
                            Assert.Less(FFXU.Runtime.Looks.Hair.HairPrepCost.WorkerMs(FFXU.Runtime.Looks.Hair.HairPrepCost.Garment), 1e-6,
                                $"{id}: cached no-change draped mesh must skip the garment pass on the second draped variant");
                        }
                        finally
                        {
                            inst2.DisposeCloth();
                            UnityEngine.Object.DestroyImmediate(inst2.Root);
                        }
                    }
                    finally
                    {
                        FFXU.Runtime.Looks.Hair.PartyHairSettings.ResetForTest();
                        FFXU.Runtime.Looks.Hair.HairPrepCost.ResetForTest();
                        inst.DisposeCloth();
                        UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
