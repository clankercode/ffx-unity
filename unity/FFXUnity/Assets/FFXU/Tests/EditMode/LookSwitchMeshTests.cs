// FFXU (lane B188, look-switch-mesh): EditMode regression tests for cloth binding reset on pool/claim,
// ClothView rebuild triggers on in-place look/model swaps, cross-actor / out-of-range cloth atlas auditing,
// and safe SkinnedMeshRenderer mesh swaps (blend-shape preservation + bindpose guard + SmoothHands cloth UV safety).
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class LookSwitchMeshTests
    {
        private static readonly int ClothBaseId = Shader.PropertyToID("_ClothBase");
        private static readonly int AlphaThresholdId = Shader.PropertyToID("_AlphaThreshold");

        private static Mesh MakeSkinnedMesh(
            string name,
            int boneCount,
            int clothVerts,
            int clothUvChannel = 2,
            int blendShapes = 0)
        {
            int verts = System.Math.Max(3, clothVerts);
            var mesh = new Mesh { name = name };
            var pos = new Vector3[verts];
            var norms = new Vector3[verts];
            var weights = new BoneWeight[verts];
            var uv2 = new Vector4[verts];
            for (int i = 0; i < verts; i++)
            {
                pos[i] = new Vector3(i * 0.5f, (i % 2) * 0.5f, 0f);
                norms[i] = Vector3.forward;
                weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                uv2[i] = new Vector4(i, 1f, 0f, 0f);
            }
            mesh.vertices = pos;
            mesh.normals = norms;
            mesh.boneWeights = weights;
            mesh.SetUVs(clothUvChannel, uv2);
            mesh.subMeshCount = 1;
            var tris = new List<int>();
            for (int i = 0; i + 2 < verts; i++)
            {
                tris.Add(0); tris.Add(i + 1); tris.Add(i + 2);
            }
            mesh.SetTriangles(tris.ToArray(), 0);
            var binds = new Matrix4x4[boneCount];
            for (int b = 0; b < boneCount; b++) binds[b] = Matrix4x4.identity;
            mesh.bindposes = binds;
            for (int s = 0; s < blendShapes; s++)
            {
                var dv = new Vector3[verts];
                dv[0] = new Vector3(0f, 0.25f * (s + 1), 0f);
                mesh.AddBlendShapeFrame("shape_" + s, 1f, dv, null, null);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        [Test]
        public void ClothResetBindingsClearsStaleBaseAndPreservesAlphaThreshold()
        {
            var root = new GameObject("ActorRoot");
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            var mesh = MakeSkinnedMesh("TestClothMesh", 2, 4);
            var mat = new Material(Shader.Find("Sprites/Default"));
            try
            {
                smr.sharedMesh = mesh;
                smr.sharedMaterials = new[] { mat };

                var mpb = new MaterialPropertyBlock();
                mpb.SetVector(ClothBaseId, new Vector4(32f, 1f, 0f, 0f));
                mpb.SetFloat(AlphaThresholdId, 2f);
                smr.SetPropertyBlock(mpb, 0);

                var inst = new ClassicLibrary.Instance(root);
                var binding = new ClothView.Binding
                {
                    Renderer = smr,
                    Submesh = 0,
                    Instance = 0,
                    Base = 32,
                    Mode = 1,
                    Surface = new ClothView.Surface(0, 0, 0, 4, 2),
                    Material = mat,
                };
                inst.Cloth.Add(binding);

                ClothView.ResetBindings(inst);

                Assert.That(binding.Base, Is.EqualTo(int.MinValue));
                Assert.That(binding.Mode, Is.EqualTo(0));

                var read = new MaterialPropertyBlock();
                smr.GetPropertyBlock(read, 0);
                Assert.That(read.GetVector(ClothBaseId), Is.EqualTo(Vector4.zero));
                Assert.That(read.GetFloat(AlphaThresholdId), Is.EqualTo(2f).Within(1e-5f),
                    "ResetBindings must preserve HiddenParts _AlphaThreshold in the same MaterialPropertyBlock");
            }
            finally
            {
                Object.DestroyImmediate(mat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ClothNeedsRebuildTriggersOnInPlacePoolSwapAndLookChange()
        {
            // No change -> false.
            Assert.That(ClothView.NeedsRebuild(0, 0, 11, 11, 5, 5, 2, 2, 1, 1), Is.False);
            // In-place pool swap (e.g. c001 <-> c101 on F7): pending=0, models=11 unchanged, actorRev increments -> true.
            Assert.That(ClothView.NeedsRebuild(0, 0, 11, 11, 5, 6, 2, 2, 1, 1), Is.True);
            // F7 look revision bump alone -> true.
            Assert.That(ClothView.NeedsRebuild(0, 0, 11, 11, 5, 5, 2, 3, 1, 1), Is.True);
            // ModelDetailSettings revision bump (SmoothHands / HighDetail toggle) -> true.
            Assert.That(ClothView.NeedsRebuild(0, 0, 11, 11, 5, 5, 2, 2, 1, 2), Is.True);
            // Existing triggers still work.
            Assert.That(ClothView.NeedsRebuild(1, 0, 11, 11, 5, 5, 2, 2, 1, 1), Is.True);
            Assert.That(ClothView.NeedsRebuild(0, 0, 10, 11, 5, 5, 2, 2, 1, 1), Is.True);
        }

        [Test]
        public void ClothAuditDetectsCrossActorPullAndOutOfRangeIndexUntilReset()
        {
            var root = new GameObject("c001");
            root.transform.position = new Vector3(-13.15f, -0.31f, 581.25f);
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            var mesh = MakeSkinnedMesh("c001_mesh", 2, 4);
            var mat = new Material(Shader.Find("Sprites/Default"));
            try
            {
                smr.sharedMesh = mesh;
                smr.sharedMaterials = new[] { mat };
                var binding = new ClothView.Binding
                {
                    Renderer = smr,
                    Submesh = 0,
                    Instance = 0,
                    Base = 0,
                    Mode = 0,
                    Surface = new ClothView.Surface(0, 0, 0, 4, 2),
                    Material = mat,
                };
                var inst = new ClassicLibrary.Instance(root);
                inst.Cloth.Add(binding);

                var mpb = new MaterialPropertyBlock();
                var uvs = new List<Vector4>();
                var tris = new List<int>();
                var seen = new HashSet<int>();

                // Case 1: Cross-actor pull (mihn08 repro): c001 at Z=581 reads offset 0 where n216 sits at Z=2377.
                mpb.SetVector(ClothBaseId, new Vector4(0f, 1f, 0f, 0f));
                smr.SetPropertyBlock(mpb, 0);
                var texels = new Vector4[16];
                for (int i = 0; i < 8; i++)
                    texels[i] = new Vector4(1.61f, 9.07f, 2377.69f, 1f);

                string? crossIssue = ClothView.AuditBinding(
                    binding, "c001#16", root.transform.position, texels, 4, 1f, false, mpb, uvs, tris, seen);
                Assert.That(crossIssue, Is.Not.Null, "Cross-actor 1796u cloth pull must be caught");
                Assert.That(crossIssue, Does.Contain("from actor root"));

                // Case 2: Out-of-range atlas index (c101 swapped over c001's shorter atlas).
                mpb.SetVector(ClothBaseId, new Vector4(32f, 1f, 0f, 0f));
                smr.SetPropertyBlock(mpb, 0);
                string? oobIssue = ClothView.AuditBinding(
                    binding, "c001#16", root.transform.position, texels, 4, 1f, true, mpb, uvs, tris, seen);
                Assert.That(oobIssue, Is.Not.Null, "Out-of-range cloth atlas read must be caught");
                Assert.That(oobIssue, Does.Contain("out of live range"));

                // Case 3: After ResetBindings (on pool), binding is inactive and clean.
                ClothView.ResetBindings(inst);
                string? afterReset = ClothView.AuditBinding(
                    binding, "c001#16", root.transform.position, texels, 4, 1f, false, mpb, uvs, tris, seen);
                Assert.That(afterReset, Is.Null, "ResetBindings must neutralize stale cloth offsets");

                // Case 4: Proper in-range local cloth texels pass cleanly.
                mpb.SetVector(ClothBaseId, new Vector4(0f, 1f, 0f, 0f));
                smr.SetPropertyBlock(mpb, 0);
                for (int i = 0; i < 8; i++)
                    texels[i] = new Vector4(-13.0f, 0.5f, 581.5f, 1f);
                string? clean = ClothView.AuditBinding(
                    binding, "c001#16", root.transform.position, texels, 4, 1f, false, mpb, uvs, tris, seen);
                Assert.That(clean, Is.Null);

                // Case 5: Displacement mode (cb.z == 1, high-detail hair/cloth) rejects huge displacement (> 20u) and accepts small ones.
                mpb.SetVector(ClothBaseId, new Vector4(0f, 1f, 1f, 0f));
                smr.SetPropertyBlock(mpb, 0);
                for (int i = 0; i < 8; i++)
                    texels[i] = new Vector4(0f, 35f, 0f, 1f);
                string? bigDisp = ClothView.AuditBinding(
                    binding, "c101#16", root.transform.position, texels, 4, 1f, true, mpb, uvs, tris, seen);
                Assert.That(bigDisp, Is.Not.Null, "Huge displacement-mode cloth offset must be caught");
                Assert.That(bigDisp, Does.Contain("cloth disp"));
                for (int i = 0; i < 8; i++)
                    texels[i] = new Vector4(0.1f, -0.2f, 0.05f, 1f);
                string? smallDisp = ClothView.AuditBinding(
                    binding, "c101#16", root.transform.position, texels, 4, 1f, true, mpb, uvs, tris, seen);
                Assert.That(smallDisp, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(mat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SwapSkinnedMeshPreservesBlendShapesAndRejectsBindposeMismatch()
        {
            var root = new GameObject("MorphHost");
            var b0 = new GameObject("Bone0"); b0.transform.SetParent(root.transform, false);
            var b1 = new GameObject("Bone1"); b1.transform.SetParent(root.transform, false);
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            var meshA = MakeSkinnedMesh("MeshA", boneCount: 2, clothVerts: 4, blendShapes: 2);
            var meshB = MakeSkinnedMesh("MeshB", boneCount: 2, clothVerts: 6, blendShapes: 2);
            var meshBadBinds = MakeSkinnedMesh("MeshBadBinds", boneCount: 1, clothVerts: 4, blendShapes: 2);
            try
            {
                smr.bones = new[] { b0.transform, b1.transform };
                smr.sharedMesh = meshA;
                smr.SetBlendShapeWeight(0, 0.65f);
                smr.SetBlendShapeWeight(1, 0.35f);

                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshB), Is.True);
                Assert.That(smr.sharedMesh, Is.SameAs(meshB));
                Assert.That(smr.GetBlendShapeWeight(0), Is.EqualTo(0.65f).Within(1e-4f));
                Assert.That(smr.GetBlendShapeWeight(1), Is.EqualTo(0.35f).Within(1e-4f));

                // Mismatched bindpose count must be rejected without touching sharedMesh.
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshBadBinds), Is.False);
                Assert.That(smr.sharedMesh, Is.SameAs(meshB));
                // Null target rejected too.
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, null), Is.False);
                Assert.That(smr.sharedMesh, Is.SameAs(meshB));

                // 0-bone blend-shape-only SMR (morphed map foliage) swaps cleanly and preserves blend-shape weights.
                var meshNoBoneA = MakeSkinnedMesh("FoliageMorphA", boneCount: 0, clothVerts: 4, blendShapes: 1);
                var meshNoBoneB = MakeSkinnedMesh("FoliageMorphB", boneCount: 0, clothVerts: 4, blendShapes: 1);
                try
                {
                    smr.bones = System.Array.Empty<Transform>();
                    smr.sharedMesh = meshNoBoneA;
                    smr.SetBlendShapeWeight(0, 0.42f);
                    Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshNoBoneB), Is.True);
                    Assert.That(smr.sharedMesh, Is.SameAs(meshNoBoneB));
                    Assert.That(smr.GetBlendShapeWeight(0), Is.EqualTo(0.42f).Within(1e-4f));
                }
                finally
                {
                    Object.DestroyImmediate(meshNoBoneB);
                    Object.DestroyImmediate(meshNoBoneA);
                }
            }
            finally
            {
                Object.DestroyImmediate(meshBadBinds);
                Object.DestroyImmediate(meshB);
                Object.DestroyImmediate(meshA);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RefusedSkinnedMeshSwapKeepsOldMeshAndLogsOnce()
        {
            var root = new GameObject("RefuseHost");
            var b0 = new GameObject("Bone0"); b0.transform.SetParent(root.transform, false);
            var b1 = new GameObject("Bone1"); b1.transform.SetParent(root.transform, false);
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            var meshA = MakeSkinnedMesh("RefuseA", boneCount: 2, clothVerts: 4, blendShapes: 0);
            var meshBad = MakeSkinnedMesh("RefuseBad", boneCount: 3, clothVerts: 4, blendShapes: 0);
            try
            {
                smr.bones = new[] { b0.transform, b1.transform };
                smr.sharedMesh = meshA;
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("ffx mesh swap: refused RefuseBad"));
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshBad), Is.False);
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshBad), Is.False);
                Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, meshBad), Is.False);
                LogAssert.NoUnexpectedReceived();
                Assert.That(smr.sharedMesh, Is.SameAs(meshA), "a refused swap keeps the old mesh drawing");
            }
            finally
            {
                Object.DestroyImmediate(meshBad);
                Object.DestroyImmediate(meshA);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RepeatedSmoothHandsSwapsPreserveClothUvsAndBindposes()
        {
            var root = new GameObject("HumanoidHost");
            var b0 = new GameObject("Torso"); b0.transform.SetParent(root.transform, false);
            var b1 = new GameObject("Hand"); b1.transform.SetParent(b0.transform, false);
            var smr = root.AddComponent<SkinnedMeshRenderer>();

            // Build a 2-submesh mesh: submesh 0 = hand quad (subdivided), submesh 1 = cloth quad (locked, UV2 indices).
            var src = new Mesh { name = "HumanoidTest" };
            src.vertices = new[]
            {
                // hand quad (0..3)
                new Vector3(5f, 0f, 0f), new Vector3(6f, 0f, 0f), new Vector3(6f, 1f, 0f), new Vector3(5f, 1f, 0f),
                // cloth quad (4..7)
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, -1f, 0f), new Vector3(0f, -1f, 0f),
            };
            src.normals = new[]
            {
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
            };
            src.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            src.SetUVs(2, new[]
            {
                Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero,
                new Vector4(10f, 0f, 0f, 0f), new Vector4(11f, 0f, 0f, 0f),
                new Vector4(12f, 0f, 0f, 0f), new Vector4(13f, 0f, 0f, 0f),
            });
            src.subMeshCount = 2;
            src.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            src.SetTriangles(new[] { 4, 5, 6, 4, 6, 7 }, 1);
            src.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            src.RecalculateBounds();

            Mesh? smoothed = null;
            try
            {
                smr.bones = new[] { b0.transform, b1.transform };
                smr.sharedMesh = src;

                var clothMask = new[] { false, true };
                var handBones = new HashSet<int> { 1 };
                smoothed = LoopSubdivider.Subdivide(src, clothMask, handBones, out var stats);
                Assert.That(stats.OutputVertices, Is.GreaterThan(stats.OriginalVertices));

                var uv2 = new List<Vector4>();
                for (int i = 0; i < 20; i++)
                {
                    Mesh target = (i & 1) == 0 ? smoothed : src;
                    Assert.That(ClassicLibrary.SwapSkinnedMesh(smr, target), Is.True);
                    Assert.That(smr.sharedMesh.bindposes.Length, Is.EqualTo(2));
                    var clothTris = smr.sharedMesh.GetTriangles(1);
                    Assert.That(clothTris, Is.EqualTo(new[] { 4, 5, 6, 4, 6, 7 }));
                    uv2.Clear();
                    smr.sharedMesh.GetUVs(2, uv2);
                    Assert.That(uv2[4].x, Is.EqualTo(10f).Within(1e-5f));
                    Assert.That(uv2[5].x, Is.EqualTo(11f).Within(1e-5f));
                    Assert.That(uv2[6].x, Is.EqualTo(12f).Within(1e-5f));
                    Assert.That(uv2[7].x, Is.EqualTo(13f).Within(1e-5f));
                }
            }
            finally
            {
                if (smoothed != null) Object.DestroyImmediate(smoothed);
                Object.DestroyImmediate(src);
                Object.DestroyImmediate(root);
            }
        }
    }
}
