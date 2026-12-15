using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B339: Cid's airship avatar rule and side-on framing.</summary>
    public sealed class AirshipPortraitTests
    {
        private static BattlerInfo MakeBattler(int index, int iconType, int id = 0) =>
            new BattlerInfo { Index = index, IconType = iconType, Id = id, Slot = 0, Flags = 0x11 };

        [Test]
        public void PicksAirshipBattlerByGameIconType()
        {
            var cid = MakeBattler(21, BattlePortraits.AirshipIconType, 0x1095);
            Assert.That(BattlePortraits.IsAirshipBattler(cid), Is.True);
        }

        [Test]
        public void RefusesOrdinaryPartyFiendBossAndAeonBattlers()
        {
            Assert.That(BattlePortraits.IsAirshipBattler(null), Is.False);
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(0, 0x00)), Is.False, "party member");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(4, BattlePortraits.AirshipIconType)), Is.False, "party index never airship");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(8, 0x08)), Is.False, "party aeon");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(20, 0x14)), Is.False, "fiend");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(20, 0x15)), Is.False, "boss");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(20, 0x16)), Is.False, "numbered boss");
            Assert.That(BattlePortraits.IsAirshipBattler(MakeBattler(20, 0x08)), Is.False, "enemy aeon");
        }

        [Test]
        public void AirshipMapPartFilterKeepsShipAndRejectsSkyDomeAndSkirts()
        {
            var hull = new Bounds(new Vector3(0, -270, 50), new Vector3(308, 595, 537));
            var wings = new Bounds(new Vector3(0, -100, 96), new Vector3(632, 305, 846));
            var skyDome = new Bounds(new Vector3(0, 3500, 0), new Vector3(13408, 5173, 13408));
            Assert.That(BattlePortraits.IsAirshipMapPart(hull, isSkirt: false), Is.True);
            Assert.That(BattlePortraits.IsAirshipMapPart(wings, isSkirt: false), Is.True);
            Assert.That(BattlePortraits.IsAirshipMapPart(skyDome, isSkirt: false), Is.False, "sky dome excluded");
            Assert.That(BattlePortraits.IsAirshipMapPart(hull, isSkirt: true), Is.False, "horizon skirt excluded");
        }

        [Test]
        public void AimAirshipFramesWholeShipSideOn()
        {
            // Fahrenheit airship world bounds (ssbt00/ssbt01/hiku15: 632 wide X, 766 tall Y, 846 long Z).
            var ship = new Bounds(new Vector3(0f, -180f, 95f), new Vector3(632f, 766f, 846f));
            bool ok = BattlePortraits.AimAirship(ship, new Vector3(140f, 10f, -35f), out var centre, out var dir, out float radius);
            Assert.That(ok, Is.True);
            Assert.That(Vector3.Distance(centre, ship.center), Is.LessThan(1e-2f));
            Assert.That(Mathf.Abs(dir.magnitude - 1f), Is.LessThan(1e-3f));
            // Side-on to the long axis (Z): horizontal X component dominates over Z.
            Assert.That(Mathf.Abs(dir.x), Is.GreaterThan(0.75f), $"expected side-on view (got dir={dir})");
            Assert.That(dir.y, Is.GreaterThan(0.05f).And.LessThan(0.45f), "slightly elevated");
            Assert.That(radius, Is.GreaterThan(300f).And.LessThan(800f));
        }

        [Test]
        public void BattleHudViewDisposeReleasesPortraitRenderTargets()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            var mapRoot = new GameObject("airship-map-dispose-test");
            var hullGo = new GameObject("hull");
            var mesh = new Mesh();
            var mat = shader != null ? new Material(shader) : null;
            var hud = new BattleHudView(new VisualElement());
            try
            {
                hullGo.transform.SetParent(mapRoot.transform, false);
                mesh.vertices = new[] { Vector3.zero, new Vector3(100f, 0f, 0f), new Vector3(0f, 100f, 100f) };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.RecalculateBounds();
                hullGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = hullGo.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                var map = new ClassicLibrary.Instance(mapRoot);
                map.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));

                hud.Portraits.Pass(-1, -1, 64, 48);
                hud.Portraits.EnsureTargets();
                hud.Portraits.AirshipDrawsFor(map, 10.0);
                Assert.That(hud.Portraits.HasRenderTargets, Is.True);
                Assert.That(hud.Portraits.HasAirshipCache, Is.True);

                hud.Portraits.Clear();
                Assert.That(hud.Portraits.HasRenderTargets, Is.False, "Clear must release RTs after battle");
                Assert.That(hud.Portraits.HasAirshipCache, Is.False, "Clear must drop cached map instance after battle");

                hud.Portraits.EnsureTargets();
                hud.Portraits.AirshipDrawsFor(map, 20.0);
                Assert.That(hud.Portraits.HasRenderTargets, Is.True);
                Assert.That(hud.Portraits.HasAirshipCache, Is.True);

                hud.Dispose();
                Assert.That(hud.Portraits.HasRenderTargets, Is.False,
                    "BattleHudView.Dispose must release portrait RenderTextures and clear cached map/model refs");
                Assert.That(hud.Portraits.HasAirshipCache, Is.False);
            }
            finally
            {
                hud.Portraits.Dispose();
                if (mat != null) Object.DestroyImmediate(mat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(mapRoot);
            }
        }

        [Test]
        public void AirshipBattlerBlockReasonRefusesMissingMapInsteadOfDummyFallback()
        {
            Assert.That(BattlePortraits.AirshipBlockReason(hasActor: false, actorVisible: false, hasMap: true), Is.EqualTo("no actor"));
            Assert.That(BattlePortraits.AirshipBlockReason(hasActor: true, actorVisible: false, hasMap: true), Is.EqualTo("hidden"));
            Assert.That(BattlePortraits.AirshipBlockReason(hasActor: true, actorVisible: true, hasMap: false), Is.EqualTo("no airship"));
            Assert.That(BattlePortraits.AirshipBlockReason(hasActor: true, actorVisible: true, hasMap: true), Is.Null);
        }
    }

    /// <summary>Lane B339: mirrored actor roots and mirrored-bone skinning winding rules.</summary>
    public sealed class MirroredPartWindingTests
    {
        /// <summary>Builds a game actor World matrix (row-vector S * R * 0.001 + translation).</summary>
        private static float[] GameWorld(Vector3 scale, float yawRad, Vector3 pos)
        {
            float cy = Mathf.Cos(yawRad), sy = Mathf.Sin(yawRad);
            // Matches calc_element.rs: diag(sx*d, sy*d, sz*d) * Ry(yaw) in row-vector form.
            const float d = 0.001f;
            float sx = scale.x * d, syv = scale.y * d, sz = scale.z * d;
            return new float[]
            {
                sx * cy,  0f,  -sx * sy, 0f,
                0f,       syv,  0f,      0f,
                sz * sy,  0f,   sz * cy, 0f,
                pos.x,    pos.y, pos.z,  1f,
            };
        }

        private static float[] BoneTranslation(Vector3 local) => new float[]
        {
            1f, 0f, 0f, 0f,
            0f, 1f, 0f, 0f,
            0f, 0f, 1f, 0f,
            local.x, local.y, local.z, 1f,
        };

        [Test]
        public void MirroredActorRootKeepsNegativeDeterminantAndMatchesBonePoint()
        {
            // Sin's Right Fin in ssbt01: Scale = (-10, 10, 10), Yaw = pi/2, Position = (-1205, -440, 428).
            var world = GameWorld(new Vector3(-10f, 10f, 10f), Mathf.PI * 0.5f, new Vector3(-1205f, -440f, 428f));
            var scale = StateView3D.RootScale(world);
            Assert.That(scale.x * scale.y * scale.z, Is.LessThan(0f), "mirrored root must keep negative determinant");

            var bone = BoneTranslation(new Vector3(12f, -5f, 23f));
            var actor = new Actor { World = world, Bones = new List<Bone> { new Bone { Matrix = bone } } };
            Vector3 expected = GameStateView.BonePoint(world, bone);
            Vector3 actual = StateView3D.GameBone(actor, 0).GetColumn(3);
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(1e-2f),
                $"mirrored root bone mismatch: actual {actual} vs game {expected}");
        }

        [Test]
        public void AllEightAxisSignCombinationsMatchGameBonePoint()
        {
            float[] signs = { -1f, 1f };
            var bone = BoneTranslation(new Vector3(7.5f, -3.2f, 11.4f));
            foreach (float sx in signs)
                foreach (float sy in signs)
                    foreach (float sz in signs)
                    {
                        var world = GameWorld(new Vector3(sx * 2f, sy * 3f, sz * 4f), 0.7f, new Vector3(10f, -20f, 30f));
                        var actor = new Actor { World = world, Bones = new List<Bone> { new Bone { Matrix = bone } } };
                        Vector3 expected = GameStateView.BonePoint(world, bone);
                        Vector3 actual = StateView3D.GameBone(actor, 0).GetColumn(3);
                        Assert.That(Vector3.Distance(actual, expected), Is.LessThan(1e-2f),
                            $"sign ({sx},{sy},{sz}): actual {actual} vs expected {expected}");
                    }
        }

        [Test]
        public void SkinMirrorCullDetectsOnlySkinningParityDisagreement()
        {
            var pos = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one);
            var neg = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(-1f, 1f, 1f));
            var negAll = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(-10f, -10f, -10f));

            // Positive bone + positive bind -> no flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, pos, 1f), Is.False);
            // Negative root transform (Gemini B, Sin's Right Fin, Penance Left Arm): Unity strips scale from
            // SkinnedMeshRenderer draw matrices (no hardware cull flip), so negative bone world det MUST flip cull.
            Assert.That(SkinMirrorCull.NeedsCullFlip(negAll, negAll, 1f), Is.True);
            // Positive draw + mirrored bone -> mirror baked into skinning -> MUST flip cull.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, neg, 1f), Is.True);
            // Negative draw + positive bone (double mirror) -> world winding is unflipped -> no flip.
            Assert.That(SkinMirrorCull.NeedsCullFlip(negAll, pos, 1f), Is.False);
            // Positive draw + positive bone + mirrored bindpose -> MUST flip cull.
            Assert.That(SkinMirrorCull.NeedsCullFlip(pos, pos, -1f), Is.True);

            Assert.That(SkinMirrorCull.FlippedCull(CullMode.Back), Is.EqualTo(CullMode.Front));
            Assert.That(SkinMirrorCull.FlippedCull(CullMode.Front), Is.EqualTo(CullMode.Back));
            Assert.That(SkinMirrorCull.FlippedCull(CullMode.Off), Is.EqualTo(CullMode.Off));
        }

        [Test]
        public void SkinMirrorCullFlipsAndRestoresSingleSidedMaterialAndKeepsDoubleSided()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            var root = new GameObject("skin-mirror-test");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = new Mesh();
            var singleSided = new Material(shader);
            var doubleSided = new Material(shader);
            var cull = new SkinMirrorCull();
            try
            {
                boneGo.transform.SetParent(root.transform, false);
                smrGo.transform.SetParent(root.transform, false);

                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, new Vector3(1, 1, 0) };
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

                singleSided.SetFloat("_Cull", (float)CullMode.Back);
                doubleSided.SetFloat("_Cull", (float)CullMode.Off);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { singleSided, doubleSided };

                // Normal pose: untouched.
                cull.SyncRenderer(smr);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                Assert.That(smr.sharedMaterials[1].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off));

                // Mirror the bone while the renderer transform stays positive: single-sided flips Back -> Front, double-sided stays Off.
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                cull.SyncRenderer(smr);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));
                Assert.That(smr.sharedMaterials[1].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off));

                // Steady-state re-sync allocates zero bytes.
                long delta = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 20; k++) cull.SyncRenderer(smr);
                    return AllocCounter.Since(before);
                });
                if (delta >= 0) Assert.That(delta, Is.EqualTo(0L), "steady-state SkinMirrorCull.SyncRenderer must not allocate");

                // Unmirror the bone: single-sided restores back to original CullMode.Back.
                boneGo.transform.localScale = Vector3.one;
                cull.SyncRenderer(smr);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
            }
            finally
            {
                cull.Dispose();
                Object.DestroyImmediate(singleSided);
                Object.DestroyImmediate(doubleSided);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MirroredActorPaddedBoundsMatchAcrossRotationAndDirectBasis()
        {
            var world = GameWorld(new Vector3(-10f, 10f, 10f), Mathf.PI * 0.5f, new Vector3(-1205f, -440f, 428f));
            var root = GameStateView.FieldTransform(world);
            var scale = StateView3D.RootScale(world);
            var local = new Bounds(new Vector3(12f, -5f, 23f), new Vector3(4f, 6f, 8f));

            var byDirect = GameStateView.PaddedActorBounds(root.Origin, in root.Basis, scale, local);
            var byRot = GameStateView.PaddedActorBounds(root.Origin, root.Rotation, scale, local);
            Assert.That(Vector3.Distance(byDirect.center, byRot.center), Is.LessThan(1e-2f),
                $"mirrored frustum bounds disagreed: direct {byDirect.center} vs rotation {byRot.center}");
            Assert.That(Vector3.Distance(byDirect.size, byRot.size), Is.LessThan(1e-2f));
        }

        [Test]
        public void MirroredRootDegenerateMatrixMatchesFieldTransformIdentityFallback()
        {
            // Sheared near-coplanar rows with tiny negative normalized determinant (-1e-7):
            // GameStateView.FieldTransform falls back to Basis.Identity (det +1), so RootScale must stay positive.
            const float d = 0.001f;
            var world = new float[]
            {
                d,       0f, 0f,           0f,
                0f,      d,  0f,           0f,
                d,       0f, -1e-7f * d,   0f,
                0f,      0f, 0f,           1f,
            };
            var root = GameStateView.FieldTransform(world);
            Assert.That(root.Basis.Determinant(), Is.GreaterThan(0f), "FieldTransform falls back to identity");
            var scale = StateView3D.RootScale(world);
            Assert.That(scale.x, Is.GreaterThan(0f));
            Assert.That(scale.y, Is.GreaterThan(0f));
            Assert.That(scale.z, Is.GreaterThan(0f));
        }

        [Test]
        public void InterpolatesRejectsThreeAxisReflectionFlip()
        {
            var prev = new Actor { Id = 1, Slot = 0, World = GameWorld(Vector3.one, 0.3f, Vector3.zero) };
            var cur = new Actor { Id = 1, Slot = 0, World = GameWorld(-Vector3.one, 0.3f, Vector3.zero) };
            // Both have identical extracted Rotation (angle 0) because GetRotationQuaternion negates all columns on det < 0.
            Assert.That(Quaternion.Angle(GameStateView.FieldTransform(prev.World).Rotation, GameStateView.FieldTransform(cur.World).Rotation), Is.LessThan(1e-3f));
            var view = new GameStateView();
            Assert.That(view.Interpolates(prev, cur), Is.False, "reflection flip must not interpolate through zero scale");
        }

        [Test]
        public void AllEightAxisSignCombinationsKeepPositivePaddedBoundsAndMatchBasis()
        {
            float[] signs = { -1f, 1f };
            var local = new Bounds(new Vector3(5f, -3f, 8f), new Vector3(4f, 6f, 10f));
            foreach (float sx in signs)
                foreach (float sy in signs)
                    foreach (float sz in signs)
                    {
                        var world = GameWorld(new Vector3(sx * 2f, sy * 3f, sz * 4f), 0.7f, new Vector3(10f, -20f, 30f));
                        var root = GameStateView.FieldTransform(world);
                        var scale = StateView3D.RootScale(world);
                        var byDirect = GameStateView.PaddedActorBounds(root.Origin, in root.Basis, scale, local);
                        var byRot = GameStateView.PaddedActorBounds(root.Origin, root.Rotation, scale, local);
                        Assert.That(byDirect.size.x, Is.GreaterThan(0f));
                        Assert.That(byDirect.size.y, Is.GreaterThan(0f));
                        Assert.That(byDirect.size.z, Is.GreaterThan(0f));
                        Assert.That(Vector3.Distance(byDirect.center, byRot.center), Is.LessThan(1e-2f), $"sign ({sx},{sy},{sz})");
                        Assert.That(Vector3.Distance(byDirect.size, byRot.size), Is.LessThan(1e-2f), $"sign ({sx},{sy},{sz})");
                    }
        }

        [Test]
        public void SkinMirrorCullAndActorFaderPreserveCullAndOriginalMaterial()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            var root = new GameObject("skin-mirror-fader-lifecycle-test");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = new Mesh();
            var origMat = new Material(shader);
            var depthTex = new Texture2D(2, 2);
            var cull = new SkinMirrorCull();
            ActorFader? fader = null;
            try
            {
                boneGo.transform.SetParent(root.transform, false);
                smrGo.transform.SetParent(root.transform, false);
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };
                mesh.bindposes = new[] { Matrix4x4.identity };
                origMat.SetFloat("_Cull", (float)CullMode.Back);
                origMat.SetFloat("_ActorAlpha", 1f);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat };

                // Frame 1: mirrored bone while opaque -> Cull flips Back -> Front.
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                cull.SyncRenderer(smr);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));

                // Frame 2: actor starts fading (e.g. death dissolve) -> must NOT double-flip back to Back or destroy orig.
                StateView3D.ApplyActorFade(ref fader, cull, root, 0.5f);
                cull.SyncRenderer(smr, fadeDepthOn: true, fadeDepthTex: depthTex);
                Assert.That(smr.sharedMaterials[0], Is.Not.Null);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "faded mirrored material must stay Front-culled, not double-flipped");
                Assert.That(smr.sharedMaterials[0].GetFloat("_ActorAlpha"), Is.EqualTo(0.5f).Within(1e-4f));

                // Steady-state re-sync while faded + depth active must not log or allocate.
                long delta = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 20; k++) cull.SyncRenderer(smr, fadeDepthOn: true, fadeDepthTex: depthTex);
                    return AllocCounter.Since(before);
                });
                if (delta >= 0) Assert.That(delta, Is.EqualTo(0L), "steady-state faded SkinMirrorCull must not allocate");

                // Frame 3: opacity updates -> flipped clone receives new opacity with zero mutation to origMat.
                StateView3D.ApplyActorFade(ref fader, cull, root, 0.25f);
                cull.SyncRenderer(smr, fadeDepthOn: true, fadeDepthTex: depthTex);
                Assert.That(smr.sharedMaterials[0].GetFloat("_ActorAlpha"), Is.EqualTo(0.25f).Within(1e-4f));
                Assert.That(origMat.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back), "shared library material must never be mutated");
                Assert.That(origMat.GetFloat("_ActorAlpha"), Is.EqualTo(1f));

                // Frame 4: fade ends -> original live library material is restored cleanly (never a destroyed clone).
                StateView3D.ApplyActorFade(ref fader, cull, root, 1f);
                Assert.That(ReferenceEquals(smr.sharedMaterials[0], origMat), Is.True,
                    "original library material must be restored alive after fade ends");
                Assert.That(smr.sharedMaterials[0] != null, Is.True);

                // Re-sync while still mirrored -> flips cleanly again.
                cull.SyncRenderer(smr);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));
            }
            finally
            {
                cull.Dispose();
                fader?.Dispose();
                Object.DestroyImmediate(depthTex);
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void BattlePortraitsRefreshesDrawsImmediatelyWhenSkinMirrorCullFlips()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            var root = new GameObject("portrait-mirror-refresh-test");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = new Mesh();
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            var portraits = new BattlePortraits();
            try
            {
                boneGo.transform.SetParent(root.transform, false);
                smrGo.transform.SetParent(root.transform, false);
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };
                mesh.bindposes = new[] { Matrix4x4.identity };
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat };

                var instance = new ClassicLibrary.Instance(root);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                var before = portraits.DrawsFor(instance, 10.0);
                Assert.That(before.Count, Is.EqualTo(1));
                Assert.That(before[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));

                // Mirror bone and sync cull: portrait draw list must pick up the flipped clone immediately (< 2 s).
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                cull.Sync(instance);
                var after = portraits.DrawsFor(instance, 10.1);
                Assert.That(after.Count, Is.EqualTo(1));
                Assert.That(after[0].Material.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "BattlePortraits must refresh cached draws immediately when SkinMirrorCull swaps materials");
            }
            finally
            {
                portraits.Dispose();
                cull.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SkinMirrorCullFastPathSkipsUnmirroredActorAndHandlesNegativeBindpose()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.That(shader, Is.Not.Null, "ClassicCharacter shader required");
            var root = new GameObject("skin-mirror-fastpath-test");
            var boneGo = new GameObject("SkeletonNode_0");
            var smrGo = new GameObject("MeshNode0Shape");
            var mesh = new Mesh();
            var negBindMesh = new Mesh();
            var origMat = new Material(shader);
            var cull = new SkinMirrorCull();
            try
            {
                boneGo.transform.SetParent(root.transform, false);
                smrGo.transform.SetParent(root.transform, false);
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };
                mesh.bindposes = new[] { Matrix4x4.identity };
                origMat.SetFloat("_Cull", (float)CullMode.Back);

                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { boneGo.transform };
                smr.sharedMaterials = new[] { origMat };

                var instance = new ClassicLibrary.Instance(root);
                instance.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));

                // Unmirrored actor: one-time bindpose inspection, then O(1) early-out with zero full syncs and zero allocs.
                cull.Sync(instance, maybeBoneMirrored: false);
                Assert.That(cull.FullSyncCount, Is.EqualTo(0), "unmirrored actor must skip full per-renderer sync");
                long delta = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int k = 0; k < 50; k++) cull.Sync(instance, maybeBoneMirrored: false);
                    return AllocCounter.Since(before);
                });
                if (delta >= 0) Assert.That(delta, Is.EqualTo(0L), "unmirrored fast path must allocate zero bytes");
                Assert.That(cull.FullSyncCount, Is.EqualTo(0));

                // Bone mirrors -> full sync runs and flips Cull Back -> Front.
                boneGo.transform.localScale = new Vector3(-1f, 1f, 1f);
                cull.Sync(instance, maybeBoneMirrored: true);
                Assert.That(cull.FullSyncCount, Is.EqualTo(1));
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front));

                // Bone unmirrors -> one restore sync runs, then returns to the O(1) fast path.
                boneGo.transform.localScale = Vector3.one;
                cull.Sync(instance, maybeBoneMirrored: false);
                Assert.That(cull.FullSyncCount, Is.EqualTo(2));
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                cull.Sync(instance, maybeBoneMirrored: false);
                Assert.That(cull.FullSyncCount, Is.EqualTo(2), "must return to O(1) fast path once restored");

                // Negative bindpose is detected during one-time inspection even when maybeBoneMirrored is false.
                negBindMesh.vertices = mesh.vertices;
                negBindMesh.normals = mesh.normals;
                negBindMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                negBindMesh.boneWeights = mesh.boneWeights;
                negBindMesh.bindposes = new[] { Matrix4x4.Scale(new Vector3(-1f, 1f, 1f)) };
                smr.sharedMesh = negBindMesh;
                var negInstance = new ClassicLibrary.Instance(root);
                negInstance.Parts.Add(new ClassicLibrary.Part(smr, negBindMesh, default, 0, 0));
                cull.Sync(negInstance, maybeBoneMirrored: false);
                Assert.That(smr.sharedMaterials[0].GetFloat("_Cull"), Is.EqualTo((float)CullMode.Front),
                    "negative bindpose must still trigger cull flip even when maybeBoneMirrored is false");
            }
            finally
            {
                cull.Dispose();
                Object.DestroyImmediate(origMat);
                Object.DestroyImmediate(negBindMesh);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }
    }
}
