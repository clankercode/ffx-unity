// FFXU (lanes B90, B116): EditMode unit tests for Smooth hands (Loop subdivision, vertex/skin integrity,
// welded seams, cloth locking, worker-thread data path), High-detail field models (battle rule, retargeting,
// cloth draping, procedural blink, HiddenParts remapping), and Settings defaults/CLI/live-look integration.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ModelDetailTests
    {
        [TearDown]
        public void TearDown()
        {
            ModelDetailSettings.ResetForTest();
            LiveLook.ForgetForTest();
        }

        [Test]
        public void HighDetailFieldNeverSwapsInBattleAndIsRemasteredOnly()
        {
            string[] lows = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };
            string[] highs = { "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c108" };

            for (int i = 0; i < lows.Length; i++)
            {
                // Field + Remastered + Enabled -> swaps to c10x.
                Assert.AreEqual(highs[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: false, inBattle: false));
                // Battle rule: NEVER swaps in battle even when enabled in Remastered!
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: false, inBattle: true));
                // Classic look: NEVER swaps!
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: true, inBattle: false));
                // Option Off: NEVER swaps!
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: false, classic: false, inBattle: false));
            }

            // Battle level path guard.
            Assert.IsTrue(ModelDetailSettings.IsBattleLevel("/btlmap/cdsp/cdsp00_a/"));
            Assert.IsTrue(ModelDetailSettings.IsBattleLevel("/btlmap/bsil/bsil00_a/"));
            Assert.IsFalse(ModelDetailSettings.IsBattleLevel("/map/bsil/bsil00/"));

            // Outfit variants, native cutscene c10x, NPCs, monsters stay untouched.
            Assert.AreEqual("c041", ModelDetailSettings.ResolveModel("c041", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("c101", ModelDetailSettings.ResolveModel("c101", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("n027", ModelDetailSettings.ResolveModel("n027", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("m001", ModelDetailSettings.ResolveModel("m001", enabled: true, classic: false, inBattle: false));
        }

        [Test]
        public void ShouldSmoothModelTargetsCharactersAndNpcsNotWeaponsOrMonsters()
        {
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c001"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c007"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c041"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c102"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "n027"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "m001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "w001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "s001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("map", "c001"));
        }

        [Test]
        public void HiddenPartsRemappingPreventsSwappedActorsFromVanishing()
        {
            // Unswapped passes through untouched.
            Assert.AreEqual(0b1010UL, ModelDetailSettings.RemapHiddenPartsMask("c003", "c003", 0b1010UL));
            // Tidus c001 -> c101 swaps head (0) and body (1).
            Assert.AreEqual(0b10UL, ModelDetailSettings.RemapHiddenPartsMask("c001", "c101", 0b01UL));
            Assert.AreEqual(0b01UL, ModelDetailSettings.RemapHiddenPartsMask("c001", "c101", 0b10UL));
            // Auron c003 field hides battle arm (bit 1): must NOT hide c103's entire body (bit 1)!
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c003", "c103", 1UL << 1));
            // Lulu c006 skirt toggle (bit 1) and Rikku c007 scarf/goggle toggle (bit 2): must NOT hide full body!
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c006", "c106", 1UL << 1));
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c007", "c107", 1UL << 2));
            // Hiding ALL body parts of c003 hides all of c103.
            Assert.AreEqual(ulong.MaxValue, ModelDetailSettings.RemapHiddenPartsMask("c003", "c103", 0b10111UL));
        }

        [Test]
        public void OldSettingsFileGetsSmoothHandsOnAndHighDetailOffDefaults()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-b116-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // Simulate a settings.json written before lane B116 (neither field present).
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"ClassicLook\":false,\"Shadows\":2}");
                var loaded = UserSettings.Load(dir);
                Assert.IsTrue(loaded.SmoothHands, "Old settings.json must default SmoothHands to On.");
                Assert.IsFalse(loaded.HighDetailFieldModels, "Old settings.json must default HighDetailFieldModels to Off.");
                Assert.AreEqual(60, loaded.FrameLimit, "Other rows must not be reset when loading old settings.json.");
                Assert.AreEqual(2, loaded.Shadows, "Other rows must not be reset when loading old settings.json.");
                Assert.IsFalse(loaded.ClassicLook, "Other rows must not be reset when loading old settings.json.");

                // Save and reload round-trip preserves both rows.
                loaded.SmoothHands = false;
                loaded.HighDetailFieldModels = true;
                loaded.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.IsFalse(reloaded.SmoothHands, "Saved SmoothHands=false must reload.");
                Assert.IsTrue(reloaded.HighDetailFieldModels, "Saved HighDetailFieldModels=true must reload.");
                Assert.AreEqual(60, reloaded.FrameLimit);
                Assert.AreEqual(2, reloaded.Shadows);
                // Restore for label checks below.
                loaded.SmoothHands = true;
                loaded.HighDetailFieldModels = false;

                // CLI overrides work cleanly.
                var off = loaded.WithOverrides(k => k == "smooth-hands" ? "off" : null, _ => false);
                Assert.IsFalse(off.SmoothHands);
                var high = loaded.WithOverrides(k => k == "high-detail-field-models" ? "on" : null, _ => false);
                Assert.IsTrue(high.HighDetailFieldModels);
                var alias = loaded.WithOverrides(k => k == "high-poly-models" ? "on" : null, _ => false);
                Assert.IsTrue(alias.HighDetailFieldModels);

                // Graphics row labels reflect Remastered vs Classic and CLI overrides.
                LiveLook.ResetForTest(classic: false, pinned: false);
                Assert.AreEqual("On", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("Off", ModelDetailSettings.HighDetailFieldLabel(loaded));
                ModelDetailSettings.OverrideCliForTest(smoothHands: false, highDetailField: true);
                Assert.AreEqual("Off", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("On", ModelDetailSettings.HighDetailFieldLabel(loaded));
                ModelDetailSettings.ResetForTest();
                LiveLook.ResetForTest(classic: true, pinned: false);
                Assert.AreEqual("Off (Classic look)", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("Off (Classic look)", ModelDetailSettings.HighDetailFieldLabel(loaded));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void MirrorXIsInvolutionAndConjugatesTransform()
        {
            var t = Matrix4x4.TRS(new Vector3(1.5f, -2.0f, 3.25f), Quaternion.Euler(25f, -40f, 15f), Vector3.one);
            var mirrored = ModelRetarget.MirrorX(t);
            var back = ModelRetarget.MirrorX(mirrored);
            for (int i = 0; i < 16; i++)
                Assert.AreEqual(t[i], back[i], 1e-5f);

            var b = Matrix4x4.TRS(new Vector3(-0.3f, 0.7f, 0.2f), Quaternion.Euler(-10f, 60f, 5f), Vector3.one);
            var lhs = ModelRetarget.MirrorX(t * b);
            var rhs = ModelRetarget.MirrorX(t) * ModelRetarget.MirrorX(b);
            for (int i = 0; i < 16; i++)
                Assert.AreEqual(lhs[i], rhs[i], 1e-4f);
        }

        [Test]
        public void NormalSmootherWeldsUvSeamsButPreservesDoubleSidedCards()
        {
            var verts = new[]
            {
                new Vector3(-1, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(-1, 1, 0),
                new Vector3(0, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, -1), new Vector3(0, 1, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 1, 0),
                new Vector3(5, 0, 0), new Vector3(5, 1, 0), new Vector3(6, 0, 0),
            };
            var origNorms = new[]
            {
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.right, Vector3.right, Vector3.right, Vector3.right,
                Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.back, Vector3.back, Vector3.back,
            };
            var tris = new[] { new[] { 0, 2, 1, 0, 3, 2, 4, 7, 5, 5, 7, 6, 8, 10, 9, 11, 13, 12 } };

            var smooth = NormalSmoother.ComputeWeldedSmoothNormals(verts, origNorms, tris, out _, out int split);
            Assert.GreaterOrEqual(split, 2);
            Assert.Greater(Vector3.Dot(smooth[1], smooth[4]), 0.9999f);
            Assert.Greater(Vector3.Dot(smooth[2], smooth[7]), 0.9999f);
            Assert.Less(Vector3.Dot(smooth[8], smooth[11]), -0.99f);
        }

        [Test]
        public void LoopSubdividerPreservesClothIntegrityWeightsAndBlendShapes()
        {
            var src = BuildHandAndClothMesh();
            try
            {
                var clothMask = new[] { false, true };
                var handBones = new HashSet<int> { 1 };
                var dst = LoopSubdivider.Subdivide(src, clothMask, handBones, out var stats);
                try
                {
                    // Submesh 0 (hand tetrahedron, 4 tris) -> 16 tris; submesh 1 (cloth tri) locked at 1 tri!
                    Assert.AreEqual(2, dst.subMeshCount);
                    Assert.AreEqual(16, dst.GetTriangles(0).Length / 3);
                    Assert.AreEqual(1, dst.GetTriangles(1).Length / 3);
                    Assert.AreEqual(4, stats.SubdividedTriangles);

                    // Every vertex finite, within updated bounds, with finite in-range bone weights summing to 1.0.
                    var verts = dst.vertices;
                    var norms = dst.normals;
                    var bw = dst.boneWeights;
                    int boneCount = dst.bindposes.Length;
                    Assert.AreEqual(2, boneCount);
                    Assert.AreEqual(verts.Length, bw.Length);
                    var bounds = dst.bounds;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Assert.IsTrue(float.IsFinite(verts[i].x) && float.IsFinite(verts[i].y) && float.IsFinite(verts[i].z));
                        Assert.IsTrue(float.IsFinite(norms[i].x) && float.IsFinite(norms[i].y) && float.IsFinite(norms[i].z));
                        Assert.LessOrEqual(bounds.SqrDistance(verts[i]), 1e-4f, "Updated bounds must enclose all output vertices.");
                        Assert.IsFalse(float.IsNaN(bw[i].weight0) || float.IsNaN(bw[i].weight1) || float.IsNaN(bw[i].weight2) || float.IsNaN(bw[i].weight3));
                        Assert.GreaterOrEqual(bw[i].boneIndex0, 0); Assert.Less(bw[i].boneIndex0, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex1, 0); Assert.Less(bw[i].boneIndex1, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex2, 0); Assert.Less(bw[i].boneIndex2, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex3, 0); Assert.Less(bw[i].boneIndex3, boneCount);
                        float sum = bw[i].weight0 + bw[i].weight1 + bw[i].weight2 + bw[i].weight3;
                        Assert.AreEqual(1f, sum, 1e-4f);
                    }

                    // Cloth triangle vertex indices, positions, and UV2 cloth index untouched!
                    var clothTris = dst.GetTriangles(1);
                    Assert.AreEqual(src.GetTriangles(1), clothTris);
                    var uv2 = new List<Vector4>();
                    dst.GetUVs(2, uv2);
                    Assert.AreEqual(42f, uv2[clothTris[0]].x, 1e-4f);
                    Assert.AreEqual(src.vertices[clothTris[0]], dst.vertices[clothTris[0]]);

                    // Blend shape carried over cleanly.
                    Assert.AreEqual(1, dst.blendShapeCount);
                    var dv = new Vector3[dst.vertexCount];
                    dst.GetBlendShapeFrameVertices(0, 0, dv, null, null);
                    Assert.Greater(dv[dst.vertexCount - 1].magnitude, 0.05f);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void LoopSubdividerPartialHandSelectionHasZeroTJunctionsAndSkipsNonHumanoid()
        {
            var src = new Mesh();
            try
            {
                src.vertices = new[]
                {
                    new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(2, 0, 0),
                    new Vector3(0, 1, 0), new Vector3(1, 1, 0), new Vector3(2, 1, 0),
                };
                src.normals = new[]
                {
                    Vector3.back, Vector3.back, Vector3.back,
                    Vector3.back, Vector3.back, Vector3.back,
                };
                src.triangles = new[] { 0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5 };
                src.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };

                // Empty hand bones (non-humanoid/prop): must NOT subdivide.
                var snapEmpty = LoopSubdivider.CaptureSnapshot(src, null, new HashSet<int>());
                var emptyRes = LoopSubdivider.SubdivideHandsData(snapEmpty);
                Assert.IsFalse(emptyRes.Modified);

                // Hand bone 1 selected: green refinement stitches shared edge (1,4) with zero T-junctions.
                var dst = LoopSubdivider.Subdivide(src, null, new HashSet<int> { 1 }, out _);
                try
                {
                    var verts = dst.vertices;
                    var idx = dst.triangles;
                    int midCount = 0;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        if (Vector3.Distance(verts[i], new Vector3(1f, 0.5f, 0f)) < 0.05f)
                        {
                            int refs = 0;
                            for (int k = 0; k < idx.Length; k++) if (idx[k] == i) refs++;
                            Assert.GreaterOrEqual(refs, 3);
                            midCount++;
                        }
                    }
                    Assert.AreEqual(1, midCount);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void BlendBoneWeightsSanitizesNaNAndRenormalizesTopFour()
        {
            var a = new BoneWeight { boneIndex0 = 1, weight0 = 0.6f, boneIndex1 = 2, weight1 = 0.3f, boneIndex2 = 3, weight2 = 0.1f };
            var b = new BoneWeight { boneIndex0 = 2, weight0 = 0.5f, boneIndex1 = 4, weight1 = 0.3f, boneIndex2 = 5, weight2 = 0.2f };
            var m = LoopSubdivider.BlendBoneWeights(a, b);
            Assert.AreEqual(1f, m.weight0 + m.weight1 + m.weight2 + m.weight3, 1e-5f);
            Assert.AreEqual(2, m.boneIndex0);
            Assert.AreEqual(1, m.boneIndex1);

            var bad = new BoneWeight { boneIndex0 = 0, weight0 = float.NaN, boneIndex1 = 1, weight1 = float.PositiveInfinity };
            var clean = LoopSubdivider.BlendBoneWeights(bad, bad);
            Assert.IsFalse(float.IsNaN(clean.weight0));
            Assert.AreEqual(1f, clean.weight0 + clean.weight1 + clean.weight2 + clean.weight3, 1e-5f);

            // Out-of-range and negative bone indices are dropped/clamped to [0, boneCount - 1].
            var oobA = new BoneWeight { boneIndex0 = -3, weight0 = 0.5f, boneIndex1 = 99, weight1 = 0.3f, boneIndex2 = 2, weight2 = 0.2f };
            var oobB = new BoneWeight { boneIndex0 = 12, weight0 = 1f };
            var san = LoopSubdivider.SanitizeBoneWeight(oobA, boneCount: 4);
            Assert.AreEqual(2, san.boneIndex2);
            Assert.AreEqual(1f, san.weight2, 1e-5f);
            Assert.AreEqual(0, san.boneIndex0);
            Assert.AreEqual(0, san.boneIndex1);
            var blendedOob = LoopSubdivider.BlendBoneWeights(oobA, oobB, boneCount: 4);
            Assert.AreEqual(2, blendedOob.boneIndex0);
            Assert.AreEqual(1f, blendedOob.weight0, 1e-5f);
            var allInvalid = LoopSubdivider.BlendBoneWeights(oobB, oobB, boneCount: 4);
            Assert.AreEqual(0, allInvalid.boneIndex0);
            Assert.AreEqual(1f, allInvalid.weight0, 1e-5f);
        }

        [Test]
        public void LoopSubdividerHonorsCancellationAndPoolKeyAvoidsCollisions()
        {
            var src = BuildHandAndClothMesh();
            try
            {
                var snap = LoopSubdivider.CaptureSnapshot(src, new[] { false, true }, new HashSet<int> { 1 });
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() => LoopSubdivider.SubdivideHandsData(snap, cts.Token));
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }

            string swapped = ModelDetailSettings.PoolKey("c001", "c101");
            string native = ModelDetailSettings.PoolKey("c101", "c101");
            Assert.AreNotEqual(swapped, native);
            Assert.IsTrue(ReferenceEquals(swapped, ModelDetailSettings.PoolKey("c001", "c101")),
                "Known party swap keys must return cached reference without per-frame allocations.");
        }

        [Test]
        public void LoopSubdividerWeldsUvSeamsAcrossHandTriangles()
        {
            // Two hand triangles sharing a UV seam along x=0 (duplicated vertices 1/4 and 2/5 with different UVs).
            var src = new Mesh();
            try
            {
                src.vertices = new[]
                {
                    new Vector3(-1, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 1, 0),
                    new Vector3(1, 0, 0),  new Vector3(0, 0, 0), new Vector3(0, 1, 0),
                };
                src.normals = new[]
                {
                    Vector3.back, Vector3.back, Vector3.back,
                    new Vector3(0.707f, 0, -0.707f), new Vector3(0.707f, 0, -0.707f), new Vector3(0.707f, 0, -0.707f),
                };
                src.SetUVs(0, new List<Vector4>
                {
                    new(0, 0, 0, 0), new(0.4f, 0, 0, 0), new(0.4f, 1, 0, 0),
                    new(1, 0, 0, 0), new(0.6f, 0, 0, 0), new(0.6f, 1, 0, 0),
                });
                src.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                };
                src.triangles = new[] { 0, 2, 1, 4, 5, 3 };
                var dst = LoopSubdivider.Subdivide(src, null, new HashSet<int> { 1 }, out _);
                try
                {
                    var v = dst.vertices;
                    var n = dst.normals;
                    // Seam vertices (1,4) and (2,5) stay welded at identical positions and smooth normals.
                    Assert.Less(Vector3.Distance(v[1], v[4]), 1e-4f);
                    Assert.Less(Vector3.Distance(v[2], v[5]), 1e-4f);
                    Assert.Greater(Vector3.Dot(n[1], n[4]), 0.999f);
                    Assert.Greater(Vector3.Dot(n[2], n[5]), 0.999f);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void HighDetailClothDrapePivotsHorizontalStripDownwardAndSkipsVerticalMultiBoneAndArmSleeves()
        {
            var mesh = new Mesh();
            try
            {
                // Submesh 0: narrow horizontal strip along -Z on central bone 0 (x=0) -> DRAPED.
                // Submesh 1: vertical hanging cloth strip on bone 0 -> SKIPPED.
                // Submesh 2: multi-bone horizontal chain (50/50 bone 0 & bone 1, like Lulu braids / Rikku scarf) -> SKIPPED.
                // Submesh 3: arm-sleeve horizontal strip on lateral bone 2 (|x|=4.0 >= 2.5, like Yuna sleeves) -> SKIPPED.
                mesh.vertices = new[]
                {
                    // s0 (0..2)
                    new Vector3(0.5f, -11.5f, -1.0f), new Vector3(0.6f, -11.5f, -1.0f), new Vector3(0.55f, -11.5f, -5.0f),
                    // s1 (3..5)
                    new Vector3(-1.0f, -6.0f, 0.5f), new Vector3(1.0f, -6.0f, 0.5f), new Vector3(0.0f, -2.0f, 0.5f),
                    // s2 (6..8)
                    new Vector3(0.2f, -12.8f, 1.0f), new Vector3(0.4f, -12.8f, 1.0f), new Vector3(0.3f, -12.8f, 8.0f),
                    // s3 (9..11)
                    new Vector3(4.0f, -11.5f, 0.5f), new Vector3(4.2f, -11.5f, 0.5f), new Vector3(4.1f, -11.5f, 5.0f),
                };
                mesh.normals = new[]
                {
                    Vector3.up, Vector3.up, Vector3.up,
                    Vector3.forward, Vector3.forward, Vector3.forward,
                    Vector3.up, Vector3.up, Vector3.up,
                    Vector3.up, Vector3.up, Vector3.up,
                };
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                };
                mesh.bindposes = new[]
                {
                    Matrix4x4.TRS(new Vector3(0f, -11.5f, 0f), Quaternion.identity, Vector3.one).inverse,
                    Matrix4x4.TRS(new Vector3(0f, -12.8f, 4f), Quaternion.identity, Vector3.one).inverse,
                    Matrix4x4.TRS(new Vector3(4.0f, -11.5f, 0f), Quaternion.identity, Vector3.one).inverse,
                };
                mesh.subMeshCount = 4;
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                mesh.SetTriangles(new[] { 6, 7, 8 }, 2);
                mesh.SetTriangles(new[] { 9, 10, 11 }, 3);

                var draped = HighDetailClothDrape.DrapeHorizontalClothStrips(mesh, new[] { true, true, true, true }, out int count);
                try
                {
                    Assert.AreEqual(1, count, "Only the single-bone central horizontal strip should be draped.");
                    var dv = draped.vertices;
                    Assert.Greater(dv[2].y, -8.0f, "Draped strip tip must drop toward +Y (gravity).");
                    Assert.Greater(dv[2].z, -2.5f, "Draped strip tip must no longer poke far forward in -Z.");
                    Assert.AreEqual(mesh.vertices[3], dv[3], "Vertical cloth must stay untouched.");
                    Assert.AreEqual(mesh.vertices[8], dv[8], "Multi-bone cloth chain must stay untouched.");
                    Assert.AreEqual(mesh.vertices[11], dv[11], "Lateral arm-sleeve cloth must stay untouched.");
                }
                finally { if (!ReferenceEquals(draped, mesh)) UnityEngine.Object.DestroyImmediate(draped); }
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void ProceduralBlinkCurveCoverageFramerateIndependenceAndPause()
        {
            Assert.AreEqual(0f, ProceduralBlink.EvaluateWeight(0.0), 1e-5f);
            Assert.AreEqual(1f, ProceduralBlink.EvaluateWeight(0.075), 1e-5f);
            Assert.AreEqual(0f, ProceduralBlink.EvaluateWeight(0.25), 1e-5f);
            Assert.IsTrue(ProceduralBlink.Supported("c101"));
            Assert.IsTrue(ProceduralBlink.Supported("c102"));
            Assert.IsTrue(ProceduralBlink.Supported("c103"));
            Assert.IsTrue(ProceduralBlink.Supported("c104"));
            Assert.IsTrue(ProceduralBlink.Supported("c105"));
            Assert.IsTrue(ProceduralBlink.Supported("c106"));
            Assert.IsTrue(ProceduralBlink.Supported("c108"));
            Assert.IsFalse(ProceduralBlink.Supported("c107")); // Rikku already has txAn blinking

            // Verify real-time speed across 30, 60, and 144 fps, rest restoration, and pause freeze.
            var root = new GameObject("c106_test");
            var lid = new GameObject("SkeletonNode_232");
            lid.transform.SetParent(root.transform, false);
            try
            {
                // lane B166: the lids come from the shown model's rig map (Lulu's Eyelid.R chain, element 232)
                Assert.IsNull(ProceduralBlink.TryCreate("c106", root.transform, 1, null), "no map: no blink");
                var blink = ProceduralBlink.TryCreate("c106", root.transform, 1, RigMapTests.EyelidMap("c106", 231, 232));
                Assert.IsNotNull(blink);
                Assert.AreEqual(1, blink!.LidCount, "Lulu blinks with her visible eye's lid only");
                int[] fpsModes = { 30, 60, 144 };
                uint upd = 10;
                foreach (int fps in fpsModes)
                {
                    float dt = 1f / fps;
                    blink!.SetPhaseForTest(0.0);
                    double simAccum = 0.0;
                    int peakSteps = Mathf.RoundToInt(0.075f * fps);
                    for (int f = 0; f < peakSteps; f++)
                    {
                        simAccum += dt;
                        if (simAccum >= 1.0 / 30.0) { simAccum -= 1.0 / 30.0; upd++; }
                        blink.Tick(upd, dt);
                    }
                    Assert.Greater(Quaternion.Angle(Quaternion.identity, lid.transform.localRotation), 28f,
                        $"Blink must reach peak closure at {fps} fps.");

                    int openSteps = Mathf.RoundToInt(0.15f * fps);
                    for (int f = 0; f < openSteps; f++)
                    {
                        simAccum += dt;
                        if (simAccum >= 1.0 / 30.0) { simAccum -= 1.0 / 30.0; upd++; }
                        blink.Tick(upd, dt);
                    }
                    Assert.Less(Quaternion.Angle(Quaternion.identity, lid.transform.localRotation), 0.1f,
                        $"Blink must restore rest pose after opening at {fps} fps.");
                }

                // Immediate pause freeze when World.Paused is true (zero drift from frame 0).
                blink!.SetPhaseForTest(0.05);
                blink.Tick(++upd, 0.016f, paused: false);
                Quaternion atPause = lid.transform.localRotation;
                for (int f = 0; f < 30; f++) blink.Tick(upd, 0.016f, paused: true);
                Assert.Less(Quaternion.Angle(atPause, lid.transform.localRotation), 0.01f);

                // Fallback idle freeze when gameUpdate stops advancing without World.Paused.
                blink.SetPhaseForTest(0.0);
                blink.Tick(upd, 0.05f);
                for (int f = 0; f < 20; f++) blink.Tick(upd, 0.02f);
                Quaternion frozenRot = lid.transform.localRotation;
                for (int f = 0; f < 20; f++) blink.Tick(upd, 0.02f);
                Assert.Less(Quaternion.Angle(frozenRot, lid.transform.localRotation), 0.01f);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static Mesh BuildHandAndClothMesh()
        {
            var m = new Mesh();
            m.vertices = new[]
            {
                new Vector3(0, 0, 0), new Vector3(0.4f, 0, 0), new Vector3(0.2f, 0.4f, 0), new Vector3(0.2f, 0.15f, 0.4f),
                new Vector3(3f, 0, 0), new Vector3(3.5f, 0, 0), new Vector3(3.2f, 0.5f, 0),
            };
            m.normals = new[]
            {
                Vector3.down, Vector3.down, Vector3.up, Vector3.forward,
                Vector3.forward, Vector3.forward, Vector3.forward,
            };
            m.SetUVs(0, new List<Vector4>
            {
                new(0, 0, 0, 0), new(1, 0, 0, 0), new(0.5f, 1, 0, 0), new(0.5f, 0.5f, 0, 0),
                new(0, 0, 0, 0), new(1, 0, 0, 0), new(0.5f, 1, 0, 0),
            });
            m.SetUVs(2, new List<Vector4>
            {
                Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero,
                new(42f, 0, 0, 0), new(43f, 0, 0, 0), new(44f, 0, 0, 0),
            });
            m.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 0.6f, boneIndex1 = 0, weight1 = 0.4f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 0.75f, boneIndex1 = 0, weight1 = 0.25f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            m.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            m.subMeshCount = 2;
            m.SetTriangles(new[] { 0, 2, 1, 0, 1, 3, 1, 2, 3, 2, 0, 3 }, 0);
            m.SetTriangles(new[] { 4, 5, 6 }, 1);
            var dv = new Vector3[7];
            for (int i = 0; i < 4; i++) dv[i] = new Vector3(0, 0.2f, 0);
            m.AddBlendShapeFrame("Morph0", 1f, dv, null, null);
            return m;
        }
    }
}
