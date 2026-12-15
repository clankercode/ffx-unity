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
                long before = AllocCounter.TotalBytes();
                for (int k = 0; k < 20; k++) cull.Sync(instance, maybeBoneMirrored: false);
                long delta = AllocCounter.Since(before);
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
    }
}
