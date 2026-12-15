#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B372: negative-determinant mirrored models must flip single-sided culling for skinned meshes
    /// regardless of whether the mirror enters from the actor root (Gemini B, Sin Right Fin, Penance Left Arm),
    /// a bone, or a bindpose — across main, depth/normals, shadow caster, outline, fade depth, portraits, and previews.
    /// </summary>
    public sealed class MirroredModelCullTests
    {
        private static Shader CharacterShader()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            return shader!;
        }

        private static Mesh MakeSkinnedTwoSubmeshMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1f, 1f, 0f) };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 1, 3, 2 }, 1);
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            mesh.bindposes = new[] { Matrix4x4.identity };
            return mesh;
        }

        [Test]
        public void NeedsCullFlipFollowsWorldSpaceSkinnedDeterminantNotDrawTransformSign()
        {
            var pos = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one);
            var negRoot = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(-1f, -1f, -1f));
            var negBone = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(-1f, 1f, 1f));

            // Positive bone + positive bindpose -> no flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, pos, 1f), Is.False);
            // Root-mirrored actor (Gemini B m184, Sin Right Fin m137, Penance Left Arm m346):
            // both drawTransform and bone inherit negative root scale, but Unity SkinnedMeshRenderer strips scale from
            // unity_ObjectToWorld (never inverting hardware culling), so single-sided _Cull MUST flip Back <-> Front.
            Assert.That(SkinMirrorCull.NeedsCullFlip(negRoot, negRoot, 1f), Is.True,
                "root-mirrored skinned mesh must flip _Cull because Unity never flips hardware culling for SkinnedMeshRenderer");
            // Positive root + mirrored bone -> MUST flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, negBone, 1f), Is.True);
            // Double mirror (negative root + negative local bone -> positive bone world det) -> cancels out, no flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(negRoot, pos, 1f), Is.False,
                "double reflection (root mirror + bone mirror -> positive bone world det) cancels out and must not flip");
            // Positive bone + negative bindpose -> MUST flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, pos, -1f), Is.True);
            // Negative root + negative bindpose -> double reflection -> cancels out, no flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(negRoot, negRoot, -1f), Is.False);
        }

        [Test]
        public void RootMirroredSkinnedActorFlipsCullEvenWhenLocalBonesArePositiveAndLeavesRigidUntouched()
        {
            var shader = CharacterShader();
            var actorRoot = new GameObject("gemini-b-actor-root");
            var instanceRoot = new GameObject("m184-instance-root");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var rigidGo = new GameObject("MeshNode2Shape");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var rigidMesh = new Mesh();
            var singleSided = new Material(shader);
            var doubleSided = new Material(shader);
            var rigidMat = new Material(shader);
            var cull = new SkinMirrorCull();
            try
            {
                // Exact StateView3D hierarchy for Gemini B (m184):
                // actorRoot carries RootScale = (-1, -1, -1); instanceRoot carries FlipXY Euler(0, 0, 180).
                actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                instanceRoot.transform.SetParent(actorRoot.transform, false);
                instanceRoot.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                smrGo.transform.SetParent(instanceRoot.transform, false);
                rigidGo.transform.SetParent(instanceRoot.transform, false);

                singleSided.SetFloat("_Cull", (float)CullMode.Back);
                doubleSided.SetFloat("_Cull", (float)CullMode.Off);
                rigidMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { singleSided, doubleSided };

                rigidMesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                rigidMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                rigidGo.AddComponent<MeshFilter>().sharedMesh = rigidMesh;
                var mr = rigidGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { rigidMat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));
                instance.Parts.Add(new ClassicLibrary.Part(mr, rigidMesh, default, 1, 0));

                // Even when local BoneDriver reports no mirrored local bone, root mirror must still flip skinned single-sided cull!
                cull.Sync(instance, maybeBoneMirrored: false);

                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "root-mirrored skinned single-sided submesh must flip Cull Back -> Front");
                Assert.That(smr.sharedMaterials[1].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off),
                    "double-sided submesh must stay Cull Off");
                Assert.That(ReferenceEquals(mr.sharedMaterials[0], rigidMat), Is.True,
                    "rigid MeshRenderer stays Cull Back because Unity natively flips culling for negative-det MeshRenderers");
                Assert.That(mr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                // Steady-state re-sync allocates zero bytes.
                long delta = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 20; k++) cull.Sync(instance, maybeBoneMirrored: false);
                    return AllocCounter.Since(before);
                });
                if (delta >= 0) Assert.That(delta, Is.EqualTo(0L), "steady-state mirrored sync must not allocate");

                // Unmirror root -> restores original library material cleanly.
                actorRoot.transform.localScale = Vector3.one;
                cull.Sync(instance, maybeBoneMirrored: false);
                Assert.That(ReferenceEquals(smr.sharedMaterials[0], singleSided), Is.True,
                    "unmirroring actor root must restore original material");
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
            }
            finally
            {
                cull.Dispose();
                Object.DestroyImmediate(singleSided);
                Object.DestroyImmediate(doubleSided);
                Object.DestroyImmediate(rigidMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(rigidMesh);
                Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void MirroredActorFadeDepthPrepassUsesFlippedCullMaterial()
        {
            var shader = CharacterShader();
            var actorRoot = new GameObject("mirrored-fade-depth-root");
            var instanceRoot = new GameObject("mirrored-fade-depth-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            ActorFader? fader = null;
            try
            {
                ActorFadeDepth.ResetForTest();
                ActorFadeDepth.SupportedForTest = true;

                actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                instanceRoot.transform.SetParent(actorRoot.transform, false);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                smrGo.transform.SetParent(instanceRoot.transform, false);

                origMat.SetFloat("_Cull", (float)CullMode.Back);
                origMat.SetFloat("_ActorAlpha", 1f);
                origMat.SetFloat("_DstBlend", 0f);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat, origMat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                // Start death fade on root-mirrored actor, then run SkinMirrorCull.Sync (exact UpdateActors order).
                StateView3D.ApplyActorFade(ref fader, cull, instanceRoot, 0.5f);
                cull.Sync(instance, fader, maybeBoneMirrored: false);

                Assert.That(fader, Is.Not.Null);
                int slot = fader!.DepthSlotForTest;
                Assert.That(slot, Is.GreaterThanOrEqualTo(0), "ActorFadeDepth slot must be acquired");
                var draws = ActorFadeDepth.DrawsForTest(slot);
                Assert.That(draws, Is.Not.Null);
                Assert.That(draws!.Length, Is.GreaterThan(0));
                for (int i = 0; i < draws.Length; i++)
                {
                    Assert.That(draws[i].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                        $"ActorFadeDepth pre-pass draw {i} must use flipped Cull Front so mirrored fading actor writes front-face depth");
                }

                // Unmirror while still fading -> fade-depth pre-pass must revert to Cull Back.
                actorRoot.transform.localScale = Vector3.one;
                cull.Sync(instance, fader, maybeBoneMirrored: false);
                draws = ActorFadeDepth.DrawsForTest(slot);
                for (int i = 0; i < draws!.Length; i++)
                {
                    Assert.That(draws[i].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back),
                        $"ActorFadeDepth pre-pass draw {i} must revert to Cull Back when unmirrored");
                }
            }
            finally
            {
                StateView3D.DisposeActorFade(ref fader, cull);
                cull.Dispose();
                ActorFadeDepth.ResetForTest();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void RootMirroredActorUpdatesPortraitsAndAllCullPassesOnCharacterAndClothShaders()
        {
            var charShader = CharacterShader();
            var clothShader = Resources.Load<Shader>("ClassicCloth") ?? Shader.Find("FFXU/Classic/Cloth");
            Assert.That(clothShader, Is.Not.Null, "ClassicCloth shader required");

            // Every pass that culls on Character & Cloth shaders uses the material's _Cull property
            // (UniversalForward, DepthOnly, FFXU_FadeDepth, DepthNormals, ShadowCaster, FFXU_TargetMask, FFXU_TargetId, FFXU_CardCore).
            var charProbe = new Material(charShader);
            var clothProbe = new Material(clothShader!);
            try
            {
                string[] requiredPasses =
                {
                    "FFXU_FadeDepth", "DepthNormals", "TargetMask", "TargetId", "FFXU_CardCore",
                };
                foreach (var p in requiredPasses)
                {
                    Assert.That(charProbe.FindPass(p), Is.GreaterThanOrEqualTo(0), $"ClassicCharacter missing pass {p}");
                    Assert.That(clothProbe.FindPass(p), Is.GreaterThanOrEqualTo(0), $"ClassicCloth missing pass {p}");
                }
                Assert.That(charProbe.passCount, Is.GreaterThanOrEqualTo(8), "ClassicCharacter covers all 8 passes");
                Assert.That(clothProbe.passCount, Is.GreaterThanOrEqualTo(8), "ClassicCloth covers all 8 passes");
            }
            finally
            {
                Object.DestroyImmediate(charProbe);
                Object.DestroyImmediate(clothProbe);
            }

            // BattlePortraits must immediately pick up the flipped Cull Front material on a root-mirrored actor.
            var actorRoot = new GameObject("portrait-root-mirror-actor");
            var instanceRoot = new GameObject("portrait-root-mirror-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var origMat = new Material(charShader);
            var cull = new SkinMirrorCull();
            var portraits = new BattlePortraits();
            try
            {
                instanceRoot.transform.SetParent(actorRoot.transform, false);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                smrGo.transform.SetParent(instanceRoot.transform, false);
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat, origMat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                var before = portraits.DrawsFor(instance, 10.0);
                Assert.That(before[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                cull.Sync(instance, maybeBoneMirrored: false);
                var after = portraits.DrawsFor(instance, 10.1);
                Assert.That(after[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "BattlePortraits must draw root-mirrored skinned actor with flipped Cull Front");
            }
            finally
            {
                portraits.Dispose();
                cull.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void EnemyModelPreviewFlipsCullForMirroredSkinnedModel()
        {
            var shader = CharacterShader();
            var instanceRoot = new GameObject("preview-mirrored-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var origMat = new Material(shader);
            var preview = new EnemyModelPreview();
            try
            {
                boneGo.transform.SetParent(instanceRoot.transform, false);
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                smrGo.transform.SetParent(instanceRoot.transform, false);
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat, origMat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                preview.StageModelForTest(instance, "m006");
                Assert.That(preview.DrawCountForTest, Is.GreaterThan(0));
                Assert.That(preview.DrawMaterialForTest(0)!.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "EnemyModelPreview must flip single-sided cull on mirrored skinned models");
            }
            finally
            {
                preview.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                if (instanceRoot != null) Object.DestroyImmediate(instanceRoot);
            }
        }

        [Test]
        public void DoubleMirroredAncestorsAndRigidOnlyModelsStayOnFastPath()
        {
            var shader = CharacterShader();
            var grandParent = new GameObject("double-mirror-gp");
            var parent = new GameObject("double-mirror-parent");
            var instanceRoot = new GameObject("double-mirror-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var rigidRoot = new GameObject("rigid-only-root");
            var rigidInstRoot = new GameObject("rigid-only-inst");
            var rigidGo = new GameObject("RigidMesh");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var rigidMesh = new Mesh();
            var mat = new Material(shader);
            var cull = new SkinMirrorCull();
            var rigidCull = new SkinMirrorCull();
            try
            {
                // Two negative-scale ancestors cancel out (combined det = +1): must stay on the O(1) fast path.
                grandParent.transform.localScale = new Vector3(-1f, 1f, 1f);
                parent.transform.SetParent(grandParent.transform, false);
                parent.transform.localScale = new Vector3(-1f, 1f, 1f);
                instanceRoot.transform.SetParent(parent.transform, false);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                smrGo.transform.SetParent(instanceRoot.transform, false);
                mat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { mat, mat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                cull.Sync(instance, maybeBoneMirrored: false);
                Assert.That(cull.FullSyncCount, Is.EqualTo(0),
                    "double-mirrored ancestors with positive combined determinant must stay on O(1) fast path");
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                long alloc = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 40; k++) cull.Sync(instance, maybeBoneMirrored: false);
                    return AllocCounter.Since(before);
                });
                if (alloc >= 0) Assert.That(alloc, Is.EqualTo(0L), "unmirrored fast path must allocate zero bytes");

                // Rigid-only instance (e.g. a map with no SkinnedMeshRenderers) under a negative root stays on O(1) fast path.
                rigidRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                rigidInstRoot.transform.SetParent(rigidRoot.transform, false);
                rigidGo.transform.SetParent(rigidInstRoot.transform, false);
                rigidMesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                rigidMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                rigidGo.AddComponent<MeshFilter>().sharedMesh = rigidMesh;
                var mr = rigidGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { mat };
                var rigidInst = new ClassicLibrary.Instance(rigidInstRoot);
                rigidInst.Parts.Add(new ClassicLibrary.Part(mr, rigidMesh, default, 0, 0));

                rigidCull.Sync(rigidInst, maybeBoneMirrored: false);
                Assert.That(rigidCull.FullSyncCount, Is.EqualTo(0),
                    "rigid-only instance with no SkinnedMeshRenderers must skip SkinMirrorCull completely");
            }
            finally
            {
                cull.Dispose();
                rigidCull.Dispose();
                Object.DestroyImmediate(mat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(rigidMesh);
                Object.DestroyImmediate(grandParent);
                Object.DestroyImmediate(rigidRoot);
            }
        }

        [Test]
        public void DoubleMirrorRootAndBoneCancelsOutWithoutFlippingTwice()
        {
            var shader = CharacterShader();
            var actorRoot = new GameObject("double-root-bone-actor");
            var instanceRoot = new GameObject("double-root-bone-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var mat = new Material(shader);
            var cull = new SkinMirrorCull();
            try
            {
                actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                instanceRoot.transform.SetParent(actorRoot.transform, false);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                smrGo.transform.SetParent(instanceRoot.transform, false);
                mat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { mat, mat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                cull.Sync(instance, maybeBoneMirrored: true);
                Assert.That(ReferenceEquals(smr.sharedMaterials[0], mat), Is.True,
                    "root mirror + bone mirror cancel out to positive world determinant and must not flip cull");
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
            }
            finally
            {
                cull.Dispose();
                Object.DestroyImmediate(mat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void MeshSwapDuringFadeRestoresFadeDepthMaterialBeforeDestroyingClone()
        {
            var shader = CharacterShader();
            var actorRoot = new GameObject("mesh-swap-fade-root");
            var instanceRoot = new GameObject("mesh-swap-fade-inst");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var meshPos = MakeSkinnedTwoSubmeshMesh();
            var meshNegBind = MakeSkinnedTwoSubmeshMesh();
            meshNegBind.bindposes = new[] { Matrix4x4.Scale(new Vector3(-1f, 1f, 1f)) };
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            ActorFader? fader = null;
            try
            {
                ActorFadeDepth.ResetForTest();
                ActorFadeDepth.SupportedForTest = true;

                actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                instanceRoot.transform.SetParent(actorRoot.transform, false);
                boneGo.transform.SetParent(instanceRoot.transform, false);
                smrGo.transform.SetParent(instanceRoot.transform, false);

                origMat.SetFloat("_Cull", (float)CullMode.Back);
                origMat.SetFloat("_ActorAlpha", 1f);
                origMat.SetFloat("_DstBlend", 0f);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = meshPos;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat, origMat };

                var instance = new ClassicLibrary.Instance(instanceRoot);
                instance.Parts.Add(new ClassicLibrary.Part(smr, meshPos, default, 0, 0));

                StateView3D.ApplyActorFade(ref fader, cull, instanceRoot, 0.5f);
                cull.Sync(instance, fader, maybeBoneMirrored: false);
                int slot = fader!.DepthSlotForTest;
                Assert.That(slot, Is.GreaterThanOrEqualTo(0));
                Assert.That(ActorFadeDepth.DrawsForTest(slot)![0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));

                // Swap mesh (e.g. detail/look swap) to one whose negative bindpose cancels root mirror (wantFlip == false).
                smr.sharedMesh = meshNegBind;
                cull.Sync(instance, fader, maybeBoneMirrored: false);

                var draws = ActorFadeDepth.DrawsForTest(slot);
                Assert.That(draws, Is.Not.Null);
                for (int i = 0; i < draws!.Length; i++)
                {
                    Assert.That(draws[i].Material != null, Is.True,
                        $"ActorFadeDepth draw {i} must not hold a destroyed SkinMirrorCull clone after mesh swap");
                    Assert.That(draws[i].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back),
                        $"ActorFadeDepth draw {i} must revert to Cull Back when swapped mesh no longer needs flip");
                }
            }
            finally
            {
                StateView3D.DisposeActorFade(ref fader, cull);
                cull.Dispose();
                ActorFadeDepth.ResetForTest();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(meshPos);
                Object.DestroyImmediate(meshNegBind);
                Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void AirshipDrawsRefreshImmediatelyWhenSkinMirrorCullFlips()
        {
            var shader = CharacterShader();
            var mapRoot = new GameObject("airship-mirror-refresh-map");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("ShipPart");
            var mesh = new Mesh();
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            var otherCull = new SkinMirrorCull();
            var portraits = new BattlePortraits();
            try
            {
                boneGo.transform.SetParent(mapRoot.transform, false);
                smrGo.transform.SetParent(mapRoot.transform, false);
                mesh.vertices = new[] { Vector3.zero, new Vector3(100f, 0f, 0f), new Vector3(0f, 100f, 100f) };
                mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };
                mesh.bindposes = new[] { Matrix4x4.identity };
                mesh.RecalculateBounds();
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat };

                var map = new ClassicLibrary.Instance(mapRoot);
                map.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                var before = portraits.AirshipDrawsFor(map, 10.0);
                Assert.That(before.Count, Is.EqualTo(1));
                Assert.That(before[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                int otherRevBefore = otherCull.LocalRevision;
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                cull.Sync(map, maybeBoneMirrored: true);
                Assert.That(cull.LocalRevision, Is.GreaterThan(0), "flipping renderer must bump own LocalRevision");
                Assert.That(otherCull.LocalRevision, Is.EqualTo(otherRevBefore),
                    "unrelated SkinMirrorCull instances must not have their LocalRevision bumped");
                var after = portraits.AirshipDrawsFor(map, 10.1);
                Assert.That(after.Count, Is.EqualTo(1));
                Assert.That(after[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "BattlePortraits.AirshipDrawsFor must refresh immediately when SkinMirrorCull swaps materials");
            }
            finally
            {
                portraits.Dispose();
                cull.Dispose();
                otherCull.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(mapRoot);
            }
        }

        [Test]
        public void TwentyBattleLifecycleReleasesAllMirrorCullClonesWithoutLeak()
        {
            var shader = CharacterShader();
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var origMat = new Material(shader);
            var lookMat = new Material(shader);
            origMat.SetFloat("_Cull", (float)CullMode.Back);
            origMat.SetFloat("_ActorAlpha", 1f);
            origMat.SetFloat("_DstBlend", 0f);
            lookMat.SetFloat("_Cull", (float)CullMode.Back);
            lookMat.SetFloat("_ActorAlpha", 1f);
            lookMat.SetFloat("_DstBlend", 0f);

            static int CountMirrorCullMaterials()
            {
                var all = Resources.FindObjectsOfTypeAll<Material>();
                int n = 0;
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].name.Contains("(MirrorCull)")) n++;
                return n;
            }

            int baseline = CountMirrorCullMaterials();
            try
            {
                ActorFadeDepth.ResetForTest();
                ActorFadeDepth.SupportedForTest = true;
                for (int battle = 0; battle < 20; battle++)
                {
                    var actorRoot = new GameObject($"battle-{battle}-root");
                    var instanceRoot = new GameObject($"battle-{battle}-inst");
                    var boneGo = new GameObject("SkeletonNode_0");
                    var smrGo = new GameObject("MeshNode0Shape");
                    var cull = new SkinMirrorCull();
                    ActorFader? fader = null;
                    try
                    {
                        actorRoot.transform.localScale = new Vector3(-1f, -1f, -1f);
                        instanceRoot.transform.SetParent(actorRoot.transform, false);
                        boneGo.transform.SetParent(instanceRoot.transform, false);
                        smrGo.transform.SetParent(instanceRoot.transform, false);

                        var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                        smr.sharedMesh = mesh;
                        smr.rootBone = boneGo.transform;
                        smr.bones = new[] { boneGo.transform };
                        smr.sharedMaterials = new[] { origMat, origMat };

                        var instance = new ClassicLibrary.Instance(instanceRoot);
                        instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                        // Battle start -> mirror flip
                        cull.Sync(instance, maybeBoneMirrored: false);
                        Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));

                        // F7 look switch material replacement while mirrored
                        smr.sharedMaterials = new[] { lookMat, lookMat };
                        cull.Sync(instance, maybeBoneMirrored: false);
                        Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));

                        // Death fade-out and restore
                        StateView3D.ApplyActorFade(ref fader, cull, instanceRoot, 0.4f);
                        cull.Sync(instance, fader, maybeBoneMirrored: false);
                        StateView3D.ApplyActorFade(ref fader, cull, instanceRoot, 1f);
                    }
                    finally
                    {
                        StateView3D.DisposeActorFade(ref fader, cull);
                        cull.Dispose();
                        Object.DestroyImmediate(actorRoot);
                    }
                }
                Assert.That(CountMirrorCullMaterials(), Is.EqualTo(baseline),
                    "20 battle cycles (mirror + look switch + fade + dispose) must leak zero MirrorCull material clones");
            }
            finally
            {
                ActorFadeDepth.ResetForTest();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(lookMat);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void DynamicNegativeScaleMapObjectFlipsSkinnedMapSubmesh()
        {
            var shader = CharacterShader();
            var mapRoot = new GameObject("dyn-map-root");
            var smrGo = new GameObject("DynSkinnedMapObject");
            var boneGo = new GameObject("SkeletonNode_0");
            var mesh = MakeSkinnedTwoSubmeshMesh();
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            try
            {
                smrGo.transform.SetParent(mapRoot.transform, false);
                boneGo.transform.SetParent(smrGo.transform, false);
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.rootBone = boneGo.transform;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat, origMat };

                var part = new ClassicLibrary.Part(smr, mesh, default, 0, 0);
                var map = new ClassicLibrary.Instance(mapRoot);
                map.Parts.Add(part);

                var morphs = new Dictionary<Renderer, (int Kind, Vector2 Last)>();
                var driven = new HashSet<Transform> { smrGo.transform };
                var entry = new StateView3D.MapObjectEntry(new List<ClassicLibrary.Part> { part }, morphs, mapRoot.transform, driven);
                var block = new MaterialPropertyBlock();

                // Frame 1: positive map object matrix -> inspected as positive, stays Cull Back.
                // ObjectMatrix(m) reads cols: (m[3],-m[7],-m[11]), (-m[0],m[1],m[2]), (-m[4],m[5],m[6]).
                float[] posWorld = { 0f, 1f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f };
                var objPos = new FFXU.Api.SceneObject
                {
                    Id = 1,
                    Meshes = new List<FFXU.Api.SceneMesh> { new FFXU.Api.SceneMesh { Drawn = true, World = posWorld } },
                };
                int moved = 0; long tm = 0, tt = 0, tmo = 0;
                StateView3D.ApplyObjectMesh(entry, objPos, null, 0, 1, cut: true, 1f, 1f, noMorph: true, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                Assert.That(StateView3D.HasNegativeMapObjectPose(entry), Is.False);
                cull.Sync(map, maybeBoneMirrored: StateView3D.HasNegativeMapObjectPose(entry));
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                // Frame 2: dynamic map object flips to negative determinant (X axis negated: m[3] = -1).
                float[] negWorld = { 0f, 1f, 0f, -1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f };
                var objNeg = new FFXU.Api.SceneObject
                {
                    Id = 1,
                    Meshes = new List<FFXU.Api.SceneMesh> { new FFXU.Api.SceneMesh { Drawn = true, World = negWorld } },
                };
                StateView3D.ApplyObjectMesh(entry, objNeg, objPos, 0, 2, cut: true, 1f, 1f, noMorph: true, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                Assert.That(StateView3D.HasNegativeMapObjectPose(entry), Is.True,
                    "negative-determinant map object pose must be flagged so SkinMirrorCull does not early-out");
                cull.Sync(map, maybeBoneMirrored: StateView3D.HasNegativeMapObjectPose(entry));
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "dynamically mirrored skinned map object must flip Cull Back -> Front");

                // Frame 3: back to positive -> restores Cull Back.
                StateView3D.ApplyObjectMesh(entry, objPos, objNeg, 0, 3, cut: true, 1f, 1f, noMorph: true, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                Assert.That(StateView3D.HasNegativeMapObjectPose(entry), Is.False);
                cull.Sync(map, maybeBoneMirrored: StateView3D.HasNegativeMapObjectPose(entry));
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
            }
            finally
            {
                cull.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(mapRoot);
            }
        }
    }
}
