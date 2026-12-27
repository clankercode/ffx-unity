// FFXU (lane B173, anim-readers-2): Classic-equal and replacement EditMode tests for every §2.3 bone reader
// moved onto IRigView (ragdolls, BodyOverride sockets, non-uniform root scale, cloth modes & chains, portraits,
// BodySampler, LoopSubdivider). Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks.ModelDetail;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests
{
    public sealed class AnimReadersTests
    {
        [TearDown]
        public void TearDown()
        {
            ClothModes.ResetForTest();
            RagdollModels.ResetForTest();
            RigReadAudit.Reset();
        }

        // ---- shared test fixtures (no game data) ----

        private static readonly (string Name, int Elem, int Parent, Vector3 At)[] GameRest =
        {
            ("Hips", 0, -1, new Vector3(0, -10f, 0)),
            ("Spine", 1, 0, new Vector3(0, -11.5f, 0)),
            ("Chest", 2, 1, new Vector3(0, -13.5f, 0)),
            ("Neck", 3, 2, new Vector3(0, -15.2f, 0)),
            ("Head", 4, 3, new Vector3(0, -16.2f, 0)),
            ("LeftUpperArm", 5, 2, new Vector3(1.8f, -14.8f, 0)),
            ("LeftLowerArm", 6, 5, new Vector3(4.3f, -14.8f, 0)),
            ("LeftHand", 7, 6, new Vector3(6.6f, -14.8f, 0)),
            ("RightUpperArm", 8, 2, new Vector3(-1.8f, -14.8f, 0)),
            ("RightLowerArm", 9, 8, new Vector3(-4.3f, -14.8f, 0)),
            ("RightHand", 10, 9, new Vector3(-6.6f, -14.8f, 0)),
            ("LeftUpperLeg", 11, 0, new Vector3(1.0f, -9.6f, 0)),
            ("LeftLowerLeg", 12, 11, new Vector3(1.0f, -5.0f, 0)),
            ("LeftFoot", 13, 12, new Vector3(1.0f, -0.8f, 0)),
            ("RightUpperLeg", 14, 0, new Vector3(-1.0f, -9.6f, 0)),
            ("RightLowerLeg", 15, 14, new Vector3(-1.0f, -5.0f, 0)),
            ("RightFoot", 16, 15, new Vector3(-1.0f, -0.8f, 0)),
        };

        private static RigMap BuildGameMap(bool withTailChain = false)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"{{\"format\":{RigMap.Format},\"model\":\"test\",\"kind\":\"person\",\"source\":\"tool\",\"bone_count\":24,");
            sb.Append("\"alignment\":{\"rotation\":[0,0,1,0],\"y_down\":true,\"mirror_x\":true,\"height\":18,\"feet_y\":0,\"hips_height\":10},\"bones\":[");
            for (int i = 0; i < GameRest.Length; i++)
            {
                var b = GameRest[i];
                if (i > 0) sb.Append(',');
                sb.Append(FormattableString.Invariant(
                    $"{{\"name\":\"{b.Name}\",\"element\":{b.Elem},\"rest_position\":[{b.At.x:R},{b.At.y:R},{b.At.z:R}],\"rest_rotation\":[0,0,0,1]}}"));
            }
            sb.Append("],\"chains\":[");
            if (withTailChain)
            {
                sb.Append("{\"name\":\"Tail\",\"elements\":[18,19,20],\"joints\":[");
                sb.Append("{\"element\":18,\"rest_position\":[0,-9.5,-1],\"rest_rotation\":[0,0,0,1]},");
                sb.Append("{\"element\":19,\"rest_position\":[0,-9.0,-2.5],\"rest_rotation\":[0,0,0,1]},");
                sb.Append("{\"element\":20,\"rest_position\":[0,-8.5,-4.0],\"rest_rotation\":[0,0,0,1]}]}");
            }
            sb.Append("],\"sockets\":[");
            sb.Append("{\"name\":\"Head\",\"point\":1,\"kind\":1,\"element\":4,\"offset\":[0,0,0]},");
            sb.Append("{\"name\":\"Weapon.R\",\"point\":14,\"kind\":0,\"element\":17,\"offset\":[0,0,0]}]}");
            var map = RigMap.Parse(sb.ToString(), out string err);
            Assert.IsNotNull(map, err);
            return map!;
        }

        private static float[] GameMatrix(Vector3 pos, Quaternion rot)
        {
            var m = Matrix4x4.TRS(pos, rot, Vector3.one);
            return new[]
            {
                m.m00, m.m10, m.m20, 0f,
                m.m01, m.m11, m.m21, 0f,
                m.m02, m.m12, m.m22, 0f,
                m.m03, m.m13, m.m23, 1f,
            };
        }

        private static float[] WorldMatrix(Vector3 pos, Quaternion rot, Vector3 scale)
        {
            // StateView3D.RootScale reads row lengths * 1000; FieldTransform reads position and orthonormalised rotation
            var mirror = Matrix4x4.Scale(new Vector3(-1, 1, 1));
            var unity = Matrix4x4.TRS(pos, rot, scale * 0.001f);
            var g = mirror * unity * mirror;
            return new[]
            {
                g.m00, g.m10, g.m20, 0f,
                g.m01, g.m11, g.m21, 0f,
                g.m02, g.m12, g.m22, 0f,
                -pos.x, pos.y, pos.z, 1f,
            };
        }

        private static Actor BuildActor(float armRaise = 0f, Vector3? rootPos = null, Quaternion? rootRot = null, Vector3? rootScale = null)
        {
            var a = new Actor
            {
                Slot = 1, Id = 1, Model = "c001", Alpha = 1f,
                World = WorldMatrix(rootPos ?? Vector3.zero, rootRot ?? Quaternion.identity, rootScale ?? Vector3.one),
            };
            for (int i = 0; i < 24; i++) a.Bones.Add(new Bone { Matrix = GameMatrix(Vector3.zero, Quaternion.identity) });
            var lTurn = Quaternion.AngleAxis(-60f * armRaise, Vector3.forward);
            var rTurn = Quaternion.AngleAxis(45f * armRaise, Vector3.forward);
            foreach (var b in GameRest)
            {
                Vector3 at = b.At;
                Quaternion rot = Quaternion.identity;
                if (b.Elem is 5 or 6 or 7)
                {
                    at = GameRest[5].At + lTurn * (b.At - GameRest[5].At);
                    rot = lTurn;
                }
                else if (b.Elem is 8 or 9 or 10)
                {
                    at = GameRest[8].At + rTurn * (b.At - GameRest[8].At);
                    rot = rTurn;
                }
                a.Bones[b.Elem] = new Bone { Matrix = GameMatrix(at, rot) };
            }
            // Unmapped attach point 17 (Weapon.R) offset from RightHand (elem 10)
            Vector3 rHand = GameRest[8].At + rTurn * (GameRest[10].At - GameRest[8].At);
            a.Bones[17] = new Bone { Matrix = GameMatrix(rHand + rTurn * new Vector3(-0.3f, 0.2f, 0.4f), rTurn * Quaternion.Euler(15, -40, 25)) };
            // Tail chain elements 18..20
            var tRot = Quaternion.AngleAxis(30f * armRaise, Vector3.up);
            a.Bones[18] = new Bone { Matrix = GameMatrix(new Vector3(0, -9.5f, -1f), tRot) };
            a.Bones[19] = new Bone { Matrix = GameMatrix(new Vector3(0, -9.5f, -1f) + tRot * new Vector3(0, 0.5f, -1.5f), tRot) };
            a.Bones[20] = new Bone { Matrix = GameMatrix(new Vector3(0, -9.5f, -1f) + tRot * new Vector3(0, 1.0f, -3.0f), tRot) };
            return a;
        }

        /// <summary>Builds a small classic-style skinned instance with SkeletonNode_0..3 for Classic-equal tests.</summary>
        private static (GameObject Node, ClassicLibrary.Instance Inst, StateView3D.BoneDriver Driver, ClassicRigView Classic, Mesh Mesh) BuildClassicFixture()
        {
            var node = new GameObject("classic_node");
            var instRoot = new GameObject("chr c001");
            instRoot.transform.SetParent(node.transform, false);
            var b0 = new GameObject("SkeletonNode_0").transform; b0.SetParent(instRoot.transform, false); b0.localPosition = new Vector3(0, 10, 0);
            var b1 = new GameObject("SkeletonNode_1").transform; b1.SetParent(b0, false); b1.localPosition = new Vector3(0, 4, 0);
            var b2 = new GameObject("SkeletonNode_4").transform; b2.SetParent(b1, false); b2.localPosition = new Vector3(0, 3, 0);
            var b3 = new GameObject("SkeletonNode_10").transform; b3.SetParent(b1, false); b3.localPosition = new Vector3(4, 1, 0);
            var bones = new[] { b0, b1, b2, b3 };

            var meshGo = new GameObject("Body");
            meshGo.transform.SetParent(instRoot.transform, false);
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var tris = new List<int>();
            void AddBox(Vector3 centre, Vector3 half, int bi)
            {
                int o = verts.Count;
                Vector3[] c =
                {
                    centre + new Vector3(-half.x, -half.y, -half.z), centre + new Vector3(half.x, -half.y, -half.z),
                    centre + new Vector3(half.x, half.y, -half.z), centre + new Vector3(-half.x, half.y, -half.z),
                    centre + new Vector3(-half.x, -half.y, half.z), centre + new Vector3(half.x, -half.y, half.z),
                    centre + new Vector3(half.x, half.y, half.z), centre + new Vector3(-half.x, half.y, half.z),
                };
                for (int i = 0; i < 8; i++) { verts.Add(c[i]); weights.Add(new BoneWeight { boneIndex0 = bi, weight0 = 1f }); }
                int[] f = { 0,1,2, 0,2,3, 4,6,5, 4,7,6, 0,4,5, 0,5,1, 2,6,7, 2,7,3, 0,3,7, 0,7,4, 1,5,6, 1,6,2 };
                for (int i = 0; i < f.Length; i++) tris.Add(o + f[i]);
            }
            AddBox(new Vector3(0, 10, 0), new Vector3(1.5f, 2f, 1f), 0);
            AddBox(new Vector3(0, 14, 0), new Vector3(1.6f, 2f, 1f), 1);
            AddBox(new Vector3(0, 17, 0), new Vector3(1f, 1.2f, 1f), 2);
            AddBox(new Vector3(4, 15, 0), new Vector3(1.5f, 0.6f, 0.6f), 3);

            var mesh = new Mesh { name = "classic_test" };
            mesh.SetVertices(verts);
            mesh.boneWeights = weights.ToArray();
            mesh.SetTriangles(tris, 0);
            var binds = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++) binds[i] = bones[i].worldToLocalMatrix * meshGo.transform.localToWorldMatrix;
            mesh.bindposes = binds;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = bones;
            smr.rootBone = b0;

            var inst = new ClassicLibrary.Instance(instRoot);
            inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));
            var driver = new StateView3D.BoneDriver(inst);
            var classic = new ClassicRigView(node) { Instance = inst, Bones = driver };
            return (node, inst, driver, classic, mesh);
        }

        private static (GameObject Node, ClassicLibrary.Instance Inst, StateView3D.BoneDriver Driver, RetargetState State, RetargetRigView View) BuildStandInFixture(RigMap? gameMap = null)
        {
            var node = new GameObject("standin_node");
            var game = gameMap ?? BuildGameMap();
            var inst = StandInHumanoid.Build(node.transform);
            var driver = new StateView3D.BoneDriver(inst);
            var bones = new Transform[driver.BoneCount];
            for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
            var rig = RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero);
            var st = new RetargetState(rig) { GameMap = game };
            driver.Retarget = st;
            driver.RetargetAlways = true;
            var classic = new ClassicRigView(node) { Instance = inst, Bones = driver };
            var view = new RetargetRigView(classic, driver, st);
            return (node, inst, driver, st, view);
        }

        // ---- 1. Classic-equal tests (every reader through ClassicRigView gives bit-identical numbers) ----

        [Test]
        public void RagdollPlanAndGripThroughClassicRigViewMatchDirectClassicBitEqual()
        {
            var (node, inst, driver, classic, mesh) = BuildClassicFixture();
            try
            {
                var bones = new List<Transform>(); var parents = new List<int>(); var elements = new List<int>(); var rests = new List<Matrix4x4>();
                Assert.IsTrue(classic.Skeleton(bones, parents, elements, rests));
                Assert.AreEqual(4, bones.Count);

                var bindA = new Matrix4x4[bones.Count]; var skinA = new SkinMoment[bones.Count];
                var bindB = new Matrix4x4[bones.Count]; var skinB = new SkinMoment[bones.Count];
                Assert.IsTrue(RagdollPlan.Measure(inst, bones, parents, rests, bindA, skinA, out float sizeA));
                Assert.IsTrue(RagdollPlan.Measure(classic, bones, parents, rests, bindB, skinB, out float sizeB));
                Assert.That(sizeB, Is.EqualTo(sizeA));
                var planA = RagdollPlan.Build(parents.ToArray(), bindA, skinA, sizeA);
                var planB = RagdollPlan.Build(parents.ToArray(), bindB, skinB, sizeB);
                Assert.That(planB.Bodies.Length, Is.EqualTo(planA.Bodies.Length));
                for (int i = 0; i < planA.Bodies.Length; i++)
                {
                    Assert.That(planB.Bodies[i].Lead, Is.EqualTo(planA.Bodies[i].Lead));
                    Assert.That(planB.Bodies[i].Radius, Is.EqualTo(planA.Bodies[i].Radius));
                    Assert.That(planB.Bodies[i].Height, Is.EqualTo(planA.Bodies[i].Height));
                    Assert.That(planB.Bodies[i].Centre, Is.EqualTo(planA.Bodies[i].Centre));
                }

                // ClassicRagdollGameGrip matches direct GameBonePose + inverse bit-identically
                var a = BuildActor(0.5f);
                var wPos = new Vector3(1.5f, 14.5f, 0.8f);
                var wRot = Quaternion.Euler(10, 40, -20);
                Assert.IsTrue(StateView3D.GameBonePose(a, null, 1f, 10, out var handAt, out var handTurn));
                var inv = Quaternion.Inverse(handTurn);
                var expectedAt = inv * (wPos - handAt);
                var expectedTurn = inv * wRot;
                Assert.IsTrue(classic.RagdollGameGrip(a, null, 1f, 10, 10, bones[3], wPos, wRot, out var gotAt, out var gotTurn));
                Assert.That(gotAt, Is.EqualTo(expectedAt));
                Assert.That(gotTurn, Is.EqualTo(expectedTurn));

                // Classic WeaponReturnTarget returns game weapon placement unchanged
                Assert.IsTrue(classic.WeaponReturnTarget(a, null, 1f, 10, wPos, wRot, out var tgtPos, out var tgtRot));
                Assert.That(tgtPos, Is.EqualTo(wPos));
                Assert.That(tgtRot, Is.EqualTo(wRot));
            }
            finally { Object.DestroyImmediate(mesh); Object.DestroyImmediate(node); }
        }

        [Test]
        public void ClassicRagdollPlanMeasuresStoredMeshNotSwappedRendererMesh()
        {
            // review B173: smooth hands / cloth draping swap a classic renderer's sharedMesh; the ragdoll plan must still
            // come from the stored mesh (ClassicLibrary.Part.Mesh), as before the seam, not from whichever mesh is shown.
            var (node, inst, _, classic, mesh) = BuildClassicFixture();
            var swapped = Object.Instantiate(mesh);
            try
            {
                var verts = new List<Vector3>();
                swapped.GetVertices(verts);
                for (int i = 0; i < verts.Count; i++) verts[i] *= 1.5f;
                swapped.SetVertices(verts);
                swapped.RecalculateBounds();
                var smr = (SkinnedMeshRenderer)inst.Parts[0].Renderer;

                var bones = new List<Transform>(); var parents = new List<int>(); var elements = new List<int>(); var rests = new List<Matrix4x4>();
                Assert.IsTrue(classic.Skeleton(bones, parents, elements, rests));
                var bindA = new Matrix4x4[bones.Count]; var skinA = new SkinMoment[bones.Count];
                Assert.IsTrue(RagdollPlan.Measure(inst, bones, parents, rests, bindA, skinA, out float sizeA));

                smr.sharedMesh = swapped;
                var bindB = new Matrix4x4[bones.Count]; var skinB = new SkinMoment[bones.Count];
                Assert.IsTrue(RagdollPlan.Measure(classic, bones, parents, rests, bindB, skinB, out float sizeB));
                Assert.That(sizeB, Is.EqualTo(sizeA), "classic measure ignores the renderer's swapped mesh");
                for (int i = 0; i < bones.Count; i++) Assert.That(bindB[i], Is.EqualTo(bindA[i]));

                RagdollModels.ResetForTest();
                var model = RagdollModels.Of(classic, "c001", bones, parents, elements, rests, inst);
                var planA = RagdollPlan.Build(parents.ToArray(), bindA, skinA, sizeA);
                Assert.IsNotNull(model?.Plan);
                Assert.That(model!.Plan!.Size, Is.EqualTo(planA.Size));
            }
            finally
            {
                RagdollModels.ResetForTest();
                Object.DestroyImmediate(swapped); Object.DestroyImmediate(mesh); Object.DestroyImmediate(node);
            }
        }

        [Test]
        public void BodySamplerThroughClassicRigViewMatchesDirectInstanceBitEqual()
        {
            var (node, inst, _, classic, mesh) = BuildClassicFixture();
            try
            {
                var samplerA = new BodySampler();
                var samplerB = new BodySampler();
                var ptsA = new Vector3[32];
                var ptsB = new Vector3[32];
                int nA = samplerA.Sample(inst, ptsA, 42u);
                int nB = samplerB.Sample(classic, ptsB, 42u, inst);
                Assert.That(nA, Is.EqualTo(32));
                Assert.That(nB, Is.EqualTo(nA));
                Assert.That(samplerB.Centre, Is.EqualTo(samplerA.Centre));
                Assert.That(samplerB.Radius, Is.EqualTo(samplerA.Radius));
                for (int i = 0; i < nA; i++) Assert.That(ptsB[i], Is.EqualTo(ptsA[i]));

                // Also verify SkinnedRenderers path directly without fallbackModel matches bit-identically
                var ptsC = new Vector3[32];
                int nC = samplerB.Sample(classic, ptsC, 42u, null);
                Assert.That(nC, Is.EqualTo(nA));
                for (int i = 0; i < nA; i++) Assert.That(ptsC[i], Is.EqualTo(ptsA[i]));
            }
            finally { Object.DestroyImmediate(mesh); Object.DestroyImmediate(node); }
        }

        [Test]
        public void PortraitBodyThroughClassicRigViewMatchesDirectInstanceBitEqual()
        {
            var (node, inst, _, classic, mesh) = BuildClassicFixture();
            try
            {
                var bodyA = PortraitBody.Sample(inst, (string?)null, 64);
                var bodyB = PortraitBody.Sample(inst, classic, 64);
                Assert.IsNotNull(bodyA);
                Assert.IsNotNull(bodyB);
                Assert.That(bodyB!.Count, Is.EqualTo(bodyA!.Count));
                Assert.That(bodyB.RestSolid, Is.EqualTo(bodyA.RestSolid));
                var pA = new Vector3[bodyA.Count];
                var pB = new Vector3[bodyB.Count];
                Assert.That(bodyB.Pose(pB), Is.EqualTo(bodyA.Pose(pA)));
                for (int i = 0; i < pA.Length; i++) Assert.That(pB[i], Is.EqualTo(pA[i]));
            }
            finally { Object.DestroyImmediate(mesh); Object.DestroyImmediate(node); }
        }

        [Test]
        public void LoopSubdividerStaysClassicOnlyAndSkipsReplacements()
        {
            var (cNode, _, _, classic, cMesh) = BuildClassicFixture();
            var (sNode, _, _, _, standIn) = BuildStandInFixture();
            try
            {
                Assert.IsTrue(LoopSubdivider.ShouldSmooth(classic, "chr", "c001"), "classic party model stays eligible");
                Assert.IsFalse(LoopSubdivider.ShouldSmooth(standIn, "chr", "c001"), "replacement skips classic-only LoopSubdivider");
                Assert.That(RigReadAudit.LoopSubdividerSkipped, Is.GreaterThanOrEqualTo(1));
            }
            finally { Object.DestroyImmediate(cMesh); Object.DestroyImmediate(cNode); Object.DestroyImmediate(sNode); }
        }

        // ---- 2. Replacement Ragdolls + BodyOverride socket blending ----

        [Test]
        public void ReplacementStandInBuildsRagdollPlanGripAndReturnTargetThroughRigView()
        {
            var (node, inst, driver, st, view) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                var a = BuildActor(0.5f, new Vector3(10f, 0f, -5f), Quaternion.Euler(0, 35f, 0));
                var ft = GameStateView.FieldTransform(a.World);
                node.transform.SetPositionAndRotation(ft.Origin, ft.Rotation);
                node.transform.localScale = StateView3D.RootScale(a.World);

                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();

                // 1) RagdollModels.Of builds multi-body plan through RetargetRigView with mapped game elements
                var bones = new List<Transform>(); var parents = new List<int>(); var elements = new List<int>(); var rests = new List<Matrix4x4>();
                var model = RagdollModels.Of(view, "c001", bones, parents, elements, rests);
                Assert.IsNotNull(model);
                Assert.IsNotNull(model!.Plan, "stand-in builds a ragdoll plan");
                Assert.That(model.Plan!.Bodies.Length, Is.InRange(5, 15));
                int rHandIdx = view.BoneIndexForElement(17, elements); // Weapon.R socket -> RightHand
                Assert.That(rHandIdx, Is.GreaterThanOrEqualTo(0));
                Assert.That(bones[rHandIdx].name, Is.EqualTo("RightHand"));
                Assert.That(elements[rHandIdx], Is.EqualTo(10), "RightHand mapped to game element 10");

                // 2) GamePose reads retargeted local poses for run-cycle recording
                var gp = new Vector3[bones.Count]; var gr = new Quaternion[bones.Count]; var gs = new Vector3[bones.Count];
                Assert.IsTrue(view.GamePose(gp, gr, gs));
                Assert.That(Vector3.Distance(gp[0], bones[0].localPosition), Is.LessThan(1e-4f));

                // 3) RagdollGameGrip matches PlaceOnSockets drawn grip both standing and after rotating hand (lying on floor)
                Assert.IsTrue(StateView3D.GameBonePose(a, null, 1f, 17, out var gHandAt, out var gHandRot));
                Assert.IsTrue(st.ElementFrame(17, driver, a, null, 1, 1f, out var sockPos, out var sockRot));
                Vector3 gameWeaponPos = gHandAt + gHandRot * new Vector3(0.4f, -0.2f, 0.9f);
                Quaternion gameWeaponRot = gHandRot * Quaternion.Euler(20, -35, 50);
                StateView3D.CarryGrip(gHandAt, gHandRot, sockPos, sockRot, gameWeaponPos, gameWeaponRot, out var drawnWPos, out var drawnWRot);
                var hand = bones[rHandIdx];
                var drawnGripAt = Quaternion.Inverse(hand.rotation) * (drawnWPos - hand.position);
                var drawnGripTurn = Quaternion.Inverse(hand.rotation) * drawnWRot;

                Assert.IsTrue(view.RagdollGameGrip(a, null, 1f, 17, elements[rHandIdx], hand, gameWeaponPos, gameWeaponRot, out var gameGripAt, out var gameGripTurn));
                Assert.That(Vector3.Distance(gameGripAt, drawnGripAt), Is.LessThan(1e-3f), "standing RagdollGameGrip matches drawn grip");
                Assert.That(Quaternion.Angle(gameGripTurn, drawnGripTurn), Is.LessThan(0.05f));

                // Rotate the hand 135 deg (simulating lying on the floor during TakeUp): grip in hand frame stays identical!
                hand.SetPositionAndRotation(hand.position + new Vector3(3f, -12f, -2f), hand.rotation * Quaternion.Euler(135f, -45f, 30f));
                Assert.IsTrue(view.RagdollGameGrip(a, null, 1f, 17, elements[rHandIdx], hand, gameWeaponPos, gameWeaponRot, out var lyingGripAt, out var lyingGripTurn));
                Assert.That(Vector3.Distance(lyingGripAt, drawnGripAt), Is.LessThan(1e-3f), "lying TakeUp grip matches standing grip");
                Assert.That(Quaternion.Angle(lyingGripTurn, drawnGripTurn), Is.LessThan(0.05f));

                // 4) WeaponReturnTarget matches PlaceOnSockets target even while a blended BodyOverride is active
                var over = new StateView3D.BodyOverride
                {
                    Direct = false, Weight = 0.6f,
                    Position = new Vector3[bones.Count], Rotation = new Quaternion[bones.Count], Scale = new Vector3[bones.Count],
                };
                for (int i = 0; i < bones.Count; i++) { over.Position[i] = gp[i]; over.Rotation[i] = gr[i]; over.Scale[i] = gs[i]; }
                over.Rotation[rHandIdx] = gr[rHandIdx] * Quaternion.Euler(0, 75f, 0);
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, over, retarget: true);
                batch.Execute();
                Assert.IsTrue(view.WeaponReturnTarget(a, null, 1f, 17, gameWeaponPos, gameWeaponRot, out var retPos, out var retRot));
                Assert.That(Vector3.Distance(retPos, drawnWPos), Is.LessThan(1e-3f), "WeaponReturnTarget matches pre-override PlaceOnSockets");
                Assert.That(Quaternion.Angle(retRot, drawnWRot), Is.LessThan(0.05f));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void BlendedAndDirectBodyOverridesUpdateSocketReadsOnReplacement()
        {
            var (node, inst, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                var a = BuildActor(0.2f);
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();

                int n = driver.BoneCount;
                int rUpperIdx = st.Rig.ByName[CanonicalRig.RightUpperArm];
                int rHandIdx = st.Rig.ByName[CanonicalRig.RightHand];
                var basePos = new Vector3[n]; var baseRot = new Quaternion[n]; var baseScale = new Vector3[n];
                driver.Present(basePos, baseRot, baseScale);
                Vector3 preHandPos = driver.BoneTransform(rHandIdx).position;

                // Non-direct BodyOverride turning RightUpperArm by 80 deg at Weight = 0.75
                var over = new StateView3D.BodyOverride
                {
                    Direct = false, Weight = 0.75f,
                    Position = (Vector3[])basePos.Clone(),
                    Rotation = (Quaternion[])baseRot.Clone(),
                    Scale = (Vector3[])baseScale.Clone(),
                };
                over.Rotation[rUpperIdx] = baseRot[rUpperIdx] * Quaternion.Euler(0, 80f, 0);

                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, over, retarget: true);
                batch.Execute();

                // RetargetJob globals (and ElementFrame socket read) must reflect the post-override hand Transform!
                Assert.IsTrue(driver.TryReadRetargetGlobal(rHandIdx, out var skelPos, out var skelRot));
                Vector3 jobHandPos = inst.Root.transform.TransformPoint(skelPos);
                Vector3 actualHandPos = driver.BoneTransform(rHandIdx).position;
                Assert.That(Vector3.Distance(actualHandPos, preHandPos), Is.GreaterThan(1.0f), "override moved the hand");
                Assert.That(Vector3.Distance(jobHandPos, actualHandPos), Is.LessThan(1e-3f), "job globals match post-override hand");
                Assert.IsTrue(st.ElementFrame(10, driver, a, null, 1, 1f, out var sockPos, out _));
                Assert.That(Vector3.Distance(sockPos, actualHandPos), Is.LessThan(1e-3f), "socket follows blended override");

                // Pure GamePose (Present) stays untouched for run-cycle recording
                var gp = new Vector3[n]; var gr = new Quaternion[n]; var gs = new Vector3[n];
                driver.Present(gp, gr, gs);
                Assert.That(Quaternion.Angle(gr[rUpperIdx], baseRot[rUpperIdx]), Is.LessThan(0.01f), "GamePose stays un-overridden");

                // Direct BodyOverride (ragdoll physics): TryReadRetargetGlobal yields to live Transform
                var directOver = new StateView3D.BodyOverride { Direct = true, Weight = 1f };
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, directOver, retarget: true);
                batch.Execute();
                Assert.IsFalse(driver.TryReadRetargetGlobal(rHandIdx, out _, out _), "DirectOverride disables stale job globals");
                Vector3 fallenPos = new Vector3(7f, 1.5f, -4f);
                driver.BoneTransform(rHandIdx).position = fallenPos;
                Assert.IsTrue(st.ElementFrame(10, driver, a, null, 1, 1f, out var directSockPos, out _));
                Assert.That(Vector3.Distance(directSockPos, fallenPos), Is.LessThan(1e-4f), "DirectOverride socket reads falling hand");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        // ---- 3. Non-uniform root scale (RetargetState.ElementFrame) & StateView3D's prop blend (blendProp) nit ----

        [Test]
        public void UnmappedSocketOnNonUniformlyScaledTurnedHolderMatchesMatrixReference()
        {
            var (node, inst, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                node.transform.SetPositionAndRotation(new Vector3(5f, -2f, 14f), Quaternion.Euler(15f, 135f, -10f));
                node.transform.localScale = new Vector3(2.1f, 0.7f, 1.4f);

                var a = BuildActor(0.8f);
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();

                Assert.IsTrue(st.ElementFrame(17, driver, a, null, 1, 1f, out var sockPos, out var sockRot));

                // Independent reference using RetargetRig.Decode and full holder TransformVector (non-uniform scale)
                var handElem = RetargetRig.Decode(a, 10);
                var ptElem = RetargetRig.Decode(a, 17);
                int handIdx = st.Rig.ByName[CanonicalRig.RightHand];
                var handTf = driver.BoneTransform(handIdx);
                var viaRot = handTf.rotation * Quaternion.Inverse((Quaternion)st.Rig.Bones[handIdx].Offset);
                var relPos = Quaternion.Inverse((Quaternion)handElem.Rotation) * ((Vector3)ptElem.Position - (Vector3)handElem.Position);
                var relRot = Quaternion.Inverse((Quaternion)handElem.Rotation) * (Quaternion)ptElem.Rotation;
                Vector3 localOffset = (Quaternion.Inverse(node.transform.rotation) * viaRot) * relPos;
                Vector3 expectedPos = handTf.position + node.transform.TransformVector(localOffset);
                Quaternion expectedRot = viaRot * relRot;

                Assert.That(Vector3.Distance(sockPos, expectedPos), Is.LessThan(1e-3f),
                    $"non-uniform scale socket {sockPos} vs expected {expectedPos}");
                Assert.That(Quaternion.Angle(sockRot, expectedRot), Is.LessThan(0.05f));

                // Confirm old uniform lossyScale.x formula would have been significantly wrong (> 0.15 u off)
                Vector3 wrongUniform = handTf.position + viaRot * (relPos * node.transform.lossyScale.x);
                Assert.That(Vector3.Distance(wrongUniform, expectedPos), Is.GreaterThan(0.15f), "test genuinely exercises non-uniform scale");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void ElementFrameWithoutPropPreviousEvaluatesUnmappedRelationAtT1()
        {
            // Guards StateView3D's prop blend (its blendProp): when prop.FramePrevious is null (blendProp == false),
            // ElementFrame receives prev = null, alpha = 1f and matches t=1.0 rather than blending with holder.FramePrevious.
            var (node, _, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                var a0 = BuildActor(0f);
                var a1 = BuildActor(0.9f);
                // Give attach element 17 a distinct relative offset between updates
                a1.Bones[17] = new Bone { Matrix = GameMatrix(GameRest[10].At + new Vector3(-2f, 1.5f, 1.2f), Quaternion.Euler(40, 30, -20)) };

                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                batch.BeginFrame();
                batch.Enqueue(driver, a1, a0, 2, 0.25f, null, retarget: true);
                batch.Execute();

                Assert.IsTrue(st.ElementFrame(17, driver, a1, null, 2, 1f, out var posT1, out var rotT1));
                Assert.IsTrue(st.ElementFrame(17, driver, a1, a0, 2, 0.25f, out var posBlended, out var rotBlended));
                Assert.That(Vector3.Distance(posT1, posBlended), Is.GreaterThan(0.5f), "t=1 differs from blended t=0.25");
                Assert.That(Quaternion.Angle(rotT1, rotBlended), Is.GreaterThan(5f));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        // ---- 4. Cloth modes & unmapped helper chains ----

        [Test]
        public void ClothChainDriverDiscoversPonytailAndDrivesPhysicsAndOffModes()
        {
            var (node, _, driver, st, view) = BuildStandInFixture();
            try
            {
                var cloth = ClothChainDriver.Create(driver, st.Rig, view);
                Assert.IsNotNull(cloth, "discovers StandInHumanoid ponytail chain");
                Assert.That(cloth!.ChainCount, Is.EqualTo(1));
                var chainNodes = new List<Transform>();
                Assert.That(view.ChainNodes("Hair.Tail_1", chainNodes), Is.EqualTo(4), "Tail_1..Tail_End registered on IRigView");

                // First tick initializes cleanly to rest (0 deg deflection)
                cloth.Tick(null, 1, 1f / 60f, 1f, cut: false, null, node.transform);
                Assert.That(cloth.LastMaxAngleDeg, Is.EqualTo(0f).Within(0.01f));

                // Physics mode: swing Head rapidly and step several frames -> ponytail deflects smoothly within cone limit
                var head = view.Bone(CanonicalRig.Head)!;
                for (int f = 0; f < 20; f++)
                {
                    head.localRotation = Quaternion.Euler(0, Mathf.Sin(f * 0.35f) * 55f, 20f);
                    cloth.Tick(null, 1, 1f / 60f, 1f, cut: false, null, node.transform);
                }
                Assert.That(cloth.LastMaxAngleDeg, Is.GreaterThan(1.5f), "ponytail swings under Physics mode");
                Assert.That(cloth.LastMaxAngleDeg, Is.LessThanOrEqualTo(70.1f), "clamped to MaxAngleDeg");

                // Pause (dt = 0): holds current angle without NaN or drift
                float pausedAngle = cloth.LastMaxAngleDeg;
                cloth.Tick(null, 1, 0f, 1f, cut: false, null, node.transform);
                Assert.That(cloth.LastMaxAngleDeg, Is.EqualTo(pausedAngle).Within(0.1f));

                // Cut resets cleanly to rest
                cloth.Tick(null, 1, 1f / 60f, 1f, cut: true, null, node.transform);
                Assert.That(cloth.LastMaxAngleDeg, Is.EqualTo(0f).Within(0.01f));

                // Off mode: leaves chain at rest under parent
                ClothModes.SetOverrideForTest(ClothMode.Off);
                head.localRotation = Quaternion.Euler(0, 60f, 0);
                cloth.Tick(null, 1, 1f / 60f, 1f, cut: false, null, node.transform);
                Assert.That(cloth.LastMaxAngleDeg, Is.EqualTo(0f));

                Assert.That(ClothModes.Parse("game"), Is.EqualTo(ClothMode.Game));
                Assert.That(ClothModes.Parse("physics"), Is.EqualTo(ClothMode.Physics));
                Assert.That(ClothModes.Parse("off"), Is.EqualTo(ClothMode.Off));
            }
            finally { Object.DestroyImmediate(node); }
        }

        [Test]
        public void ClothChainDrapeFollowsTheBodyEachTick()
        {
            // review (B302): the drape reads the body bones (chest, hips, legs, head) from a snapshot taken once per Tick.
            // A draped chain's pose must move rigidly with its body: the same tick after the whole body moves gives the
            // same chain shape. A snapshot that went stale (or was never taken) puts the capsules and the chest-height
            // test where the body was, and the chain hangs differently.
            var (node, _, driver, st, view) = BuildStandInFixture();
            try
            {
                var bones = new List<int>();
                foreach (string n in new[] { "Tail_1", "Tail_2", "Tail_3", "Tail_End" })
                {
                    int i = -1;
                    for (int b = 0; b < driver.BoneCount; b++) if (driver.BoneTransform(b).name == n) i = b;
                    Assert.That(i, Is.GreaterThanOrEqualTo(0), n);
                    bones.Add(i);
                }
                var spec = new ClothChainSpec
                {
                    Name = "Cloth.drape-test", Bones = bones.ToArray(), Mode = ClothMode.Physics,
                    DrapeWithGravity = true, OutwardBias = 0.08f, Gravity = 98.1f, Stiffness = 5.5f, Drag = 0.25f,
                    MaxAngleDeg = 75f,
                };
                var cloth = ClothChainDriver.Create(driver, st.Rig, view, new[] { spec });
                Assert.IsNotNull(cloth);
                Assert.IsNotNull(view.Bone(CanonicalRig.Chest), "the stand-in has body bones, so the drape uses them");
                Transform t1 = driver.BoneTransform(bones[0]), tEnd = driver.BoneTransform(bones[3]);

                cloth!.Tick(null, 1, 1f / 60f, 1f, cut: true, null, node.transform);
                Vector3 before = tEnd.position - t1.position;

                node.transform.position += new Vector3(3f, -50f, 7f);
                cloth.Tick(null, 1, 1f / 60f, 1f, cut: true, null, node.transform);
                Vector3 after = tEnd.position - t1.position;

                Assert.That(Vector3.Distance(before, after), Is.LessThan(1e-3f * Mathf.Max(1f, before.magnitude)),
                    $"draped chain kept its shape after the body moved: {before} vs {after}");
            }
            finally { Object.DestroyImmediate(node); }
        }

        [Test]
        public void RetargetRigMapsMatchingGameChainsIntoBurstJob()
        {
            var node = new GameObject("tail_node");
            var batch = new PoseBatch();
            try
            {
                var game = BuildGameMap(withTailChain: true);
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                int t1 = Array.FindIndex(bones, b => b.name == "Tail_1");
                int t2 = Array.FindIndex(bones, b => b.name == "Tail_2");
                int t3 = Array.FindIndex(bones, b => b.name == "Tail_3");
                var rig = RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero,
                    HipsScaling.LegLength, new[] { ("Tail", new[] { t1, t2, t3 }) });
                Assert.That(rig.Bones[t1].Slot, Is.GreaterThanOrEqualTo(0), "Tail_1 mapped to game Tail chain");
                Assert.That(rig.Bones[t2].Slot, Is.GreaterThanOrEqualTo(0), "Tail_2 mapped to game Tail chain");
                Assert.That(rig.Bones[t3].Slot, Is.GreaterThanOrEqualTo(0), "Tail_3 mapped to game Tail chain");

                driver.Retarget = new RetargetState(rig) { GameMap = game };
                var a0 = BuildActor(0f);
                var a1 = BuildActor(1f);
                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Quaternion rot0 = bones[t1].rotation;

                batch.BeginFrame();
                batch.Enqueue(driver, a1, null, 2, 1f, null, retarget: true);
                batch.Execute();
                Quaternion rot1 = bones[t1].rotation;
                Assert.That(Quaternion.Angle(rot0, rot1), Is.GreaterThan(15f), "mapped Tail chain turns with game motion");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        // ---- 5. Portraits on Replacement ----

        [Test]
        public void PortraitsFrameStandInHeadAndSamplePortraitBodyThroughRigView()
        {
            var (node, inst, _, _, view) = BuildStandInFixture();
            try
            {
                // Party person head framing through IRigView (no SkeletonNode_ names on StandInHumanoid)
                Assert.IsTrue(BattlePortraits.FindHeadFromRig(view, out var headBone, out var crownBone, out var crownLocal, out bool hasCrownLocal, out float rigHeight));
                Assert.That(headBone?.name, Is.EqualTo("Head"));
                Assert.That(crownBone?.name, Is.EqualTo("HeadTop"));
                Assert.IsFalse(hasCrownLocal);
                Assert.That(rigHeight, Is.EqualTo(18f).Within(0.5f));
                BattlePortraits.PersonFrame(headBone!.position, crownBone!.position, rigHeight, out var centre, out float radius);
                Assert.That(centre.y, Is.InRange(15.5f, 17.0f), "centred on stand-in head");
                Assert.That(radius, Is.InRange(3.0f, 4.0f));

                // PortraitBody.Sample through IRigView finds Head bone without SkeletonNode_ string matching
                var body = PortraitBody.Sample(inst, view, 128);
                Assert.IsNotNull(body);
                Assert.IsTrue(body!.RestIsBound);
                var scratch = new Vector3[body.Count];
                Assert.IsTrue(view.SocketFrame(CanonicalRig.SocketHead, out var sockHead, out _));
                var shape = body.RestShape(sockHead, scratch);
                Assert.That(shape.Height, Is.InRange(16f, 20f));
                Assert.That(shape.HeadUp, Is.GreaterThan(0.8f));
            }
            finally { Object.DestroyImmediate(node); }
        }

        [Test]
        public void PortraitFindHeadFromRigEstimatesCrownWhenModelLacksHeadTopBone()
        {
            var (node, inst, driver, st, view) = BuildStandInFixture();
            try
            {
                // Destroy HeadTop to simulate a replacement model whose Head bone has no child above it
                var head = view.Bone(CanonicalRig.Head)!;
                var headTop = head.Find("HeadTop");
                Assert.IsNotNull(headTop);
                Object.DestroyImmediate(headTop!.gameObject);

                Assert.IsTrue(BattlePortraits.FindHeadFromRig(view, out var headBone, out var crownBone, out var crownLocal, out bool hasCrownLocal, out float rigHeight));
                Assert.That(headBone, Is.SameAs(head));
                Assert.That(crownBone, Is.SameAs(head));
                Assert.IsTrue(hasCrownLocal, "estimates crown from Head skinned vertices");
                float crownY = head.TransformPoint(crownLocal).y;
                Assert.That(crownY, Is.InRange(17.0f, 19.0f), "crown sits near top of head sphere");
                Assert.That(rigHeight, Is.InRange(17.0f, 19.0f));
            }
            finally { Object.DestroyImmediate(node); }
        }

        // ---- 6. BodySampler on Replacement ----

        [Test]
        public void BodySamplerSamplesReplacementSkinnedRenderersAsPosed()
        {
            var (node, _, driver, _, view) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                Vector3 at = new Vector3(20f, 5f, -10f);
                node.transform.position = at;
                var a = BuildActor(0.3f, at);
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();

                var sampler = new BodySampler();
                var points = new Vector3[64];
                int n = sampler.Sample(view, points, 7u);
                Assert.That(n, Is.EqualTo(64));
                Assert.That(Vector3.Distance(sampler.Centre, at + new Vector3(0, 9.5f, 0)), Is.LessThan(4f),
                    $"sampled centre {sampler.Centre} lies on posed stand-in");
                Assert.That(sampler.Radius, Is.InRange(5f, 14f));
                Assert.That(RigReadAudit.BodySamplersMapped, Is.GreaterThanOrEqualTo(1));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }
            // ---- lane B482: swaps hold the game's gear ----

        /// <summary>Lane B482: the grip weight is full near the weapon's line and gone a forearm away.</summary>
        [Test]
        public void GripWeightIsFullOnTheLineAndGoneAForearmAway()
        {
            Assert.That(HeldGear.GripWeight(0f, 2f), Is.EqualTo(1f));
            Assert.That(HeldGear.GripWeight(1.1f, 2f), Is.EqualTo(1f), "within 0.6 forearms: a grip");
            Assert.That(HeldGear.GripWeight(1.6f, 2f), Is.InRange(0.01f, 0.99f), "between: fading");
            Assert.That(HeldGear.GripWeight(2.0f, 2f), Is.EqualTo(0f), "a forearm away: not on the weapon");
            Assert.That(HeldGear.GripWeight(0.5f, 0f), Is.EqualTo(0f), "no forearm: no grip");
            Assert.That(HeldGear.GripWeight(float.NaN, 2f), Is.EqualTo(0f));
        }

        /// <summary>Lane B482: the two-bone solve puts the hand on a staff's grip line, keeps both bone lengths and the elbow's side.</summary>
        [Test]
        public void TwoBoneSolvePutsTheHandOnTheGripLine()
        {
            var root = new GameObject("arm");
            try
            {
                var upper = new GameObject("upper").transform; upper.SetParent(root.transform, false);
                var lower = new GameObject("lower").transform; lower.SetParent(upper, false); lower.localPosition = new Vector3(2.5f, 0f, 0.3f);
                var hand = new GameObject("hand").transform; hand.SetParent(lower, false); hand.localPosition = new Vector3(2.3f, 0f, -0.3f);
                float lab = lower.localPosition.magnitude, lbc = hand.localPosition.magnitude;
                Vector3 a = new Vector3(1.5f, -3f, 2.5f), b = new Vector3(1.5f, 3f, 2.5f); // a staff held in front
                Vector3 grip = HeldGear.ClosestOnSegment(hand.position, a, b) + new Vector3(0f, 0.4f, 0f);
                Assert.That(HeldGear.DistanceToSegment(hand.position, a, b), Is.GreaterThan(1f), "the hand starts off the staff");
                Vector3 elbowSide = Vector3.Cross(hand.position - upper.position, lower.position - upper.position);
                Assert.IsTrue(HeldGear.SolveTwoBone(upper, lower, hand, grip, Quaternion.Euler(0f, 30f, 0f), 1f));
                Assert.That(HeldGear.DistanceToSegment(hand.position, a, b), Is.LessThan(0.02f), "the hand is on the grip line");
                Assert.That((hand.position - grip).magnitude, Is.LessThan(0.02f));
                Assert.That((lower.position - upper.position).magnitude, Is.EqualTo(lab).Within(1e-3f));
                Assert.That((hand.position - lower.position).magnitude, Is.EqualTo(lbc).Within(1e-3f));
                Assert.That(Quaternion.Angle(hand.rotation, Quaternion.Euler(0f, 30f, 0f)), Is.LessThan(0.1f));
                Vector3 after = Vector3.Cross(hand.position - upper.position, lower.position - upper.position);
                Assert.That(Vector3.Dot(after.normalized, elbowSide.normalized), Is.GreaterThan(0f), "the elbow keeps its side");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// Lane B482 (owner report 1946): on a retargeted holder the off hand closes on a two-handed weapon where the game's
        /// off hand holds it: the shown hand ends within a tenth of a forearm of the shown weapon's grip line, though the
        /// shown arm (another model's proportions) left it off the staff.
        /// </summary>
        [Test]
        public void OffHandClosesOnTheStaffOnARetargetedHolder()
        {
            var (node, _, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                var a = BuildActor(0.5f);
                var ft = GameStateView.FieldTransform(a.World);
                node.transform.SetPositionAndRotation(ft.Origin, ft.Rotation);
                node.transform.localScale = StateView3D.RootScale(a.World);
                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();
                // the game's staff: rooted at the right hand's weapon socket (17), running through the game's left hand
                Assert.IsTrue(StateView3D.GameBonePose(a, null, 1f, 17, out var gAt, out var gTurn));
                Assert.IsTrue(StateView3D.GameBonePose(a, null, 1f, 7, out var gLeft, out _));
                Vector3 axis = (gLeft - gAt).normalized;
                Vector3 gTip = gAt + axis * ((gLeft - gAt).magnitude + 2f);
                Assert.IsTrue(st.ElementFrame(17, driver, a, null, 1, 1f, out var sAt, out var sTurn), "the socket rides the nearest mapped bone");
                var carry = sTurn * Quaternion.Inverse(gTurn);
                Vector3 lineA = sAt, lineB = sAt + carry * (gTip - gAt);
                Assert.IsTrue(HeldGear.OffArm(st.GameMap, a, 17, out var off));
                Assert.That(off.Hand, Is.EqualTo(7), "the off hand is the left");
                // another model's proportions: the shown left arm swings off the staff
                int bu = st.ShownBoneOf(off.Upper), bl = st.ShownBoneOf(off.Lower), bh = st.ShownBoneOf(off.Hand);
                var upper = driver.BoneTransform(bu);
                upper.rotation = Quaternion.AngleAxis(25f, Vector3.forward) * upper.rotation;
                float forearm = (driver.BoneTransform(bh).position - driver.BoneTransform(bl).position).magnitude;
                float before = HeldGear.DistanceToSegment(driver.BoneTransform(bh).position, lineA, lineB);
                Assert.That(before, Is.GreaterThan(0.25f * forearm), "the shown hand starts off the staff");
                Assert.IsTrue(HeldGear.CloseOffHand(st, driver, a, null, 1f, off, gAt, gTurn, sAt, sTurn, lineA, lineB, out var grip));
                Assert.That(grip.Weight, Is.EqualTo(1f), "the game's hand is on its staff");
                Assert.That(grip.ShownAfter, Is.LessThan(0.1f * forearm),
                    $"shown hand {grip.ShownAfter:F3} from the grip line (forearm {forearm:F3}, before {before:F3})");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        /// <summary>
        /// Lane B482 review: the off hand lets go of the staff without a pop. The grip is measured on the game's hand as
        /// drawn (blended between the last two updates, as the shown arm is), so when the game's hand leaves the staff
        /// between two updates the weight starts where the last drawn frame left it and falls smoothly, not at once.
        /// </summary>
        [Test]
        public void OffHandLetsGoOfTheStaffSmoothlyBetweenUpdates()
        {
            var (node, _, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                var grip = BuildActor(0.5f);
                // the next update: the left arm swings up off the staff (a cast), the right hand keeps the staff
                var release = BuildActor(0.5f);
                var lTurn = Quaternion.AngleAxis(-30f, Vector3.forward);
                var lift = Quaternion.AngleAxis(-80f, Vector3.forward);
                Vector3 shoulder = GameRest[5].At;
                foreach (int e in new[] { 6, 7 })
                    release.Bones[e] = new Bone { Matrix = GameMatrix(shoulder + lift * lTurn * (GameRest[e].At - shoulder), lift * lTurn) };
                var ft = GameStateView.FieldTransform(release.World);
                node.transform.SetPositionAndRotation(ft.Origin, ft.Rotation);
                node.transform.localScale = StateView3D.RootScale(release.World);
                batch.BeginFrame();
                batch.Enqueue(driver, release, grip, 1, 0.5f, null, retarget: true);
                batch.Execute();
                Assert.IsTrue(StateView3D.GameBonePose(grip, null, 1f, 17, out var gAt, out var gTurn));
                Assert.IsTrue(StateView3D.GameBonePose(grip, null, 1f, 7, out var gLeft, out _));
                Vector3 gTip = gAt + (gLeft - gAt).normalized * ((gLeft - gAt).magnitude + 2f);
                Assert.IsTrue(st.ElementFrame(17, driver, release, null, 1, 1f, out var sAt, out var sTurn));
                var carry = sTurn * Quaternion.Inverse(gTurn);
                Vector3 lineA = sAt, lineB = sAt + carry * (gTip - gAt);
                Assert.IsTrue(HeldGear.OffArm(st.GameMap, grip, 17, out var off));

                float WeightAt(Actor current, Actor? previous, float alpha)
                {
                    HeldGear.CloseOffHand(st, driver, current, previous, alpha, off, gAt, gTurn, sAt, sTurn, lineA, lineB, out var r);
                    Assert.That(r.Stage, Is.EqualTo(3));
                    return r.Weight;
                }
                Assert.That(WeightAt(grip, null, 1f), Is.EqualTo(1f), "the game's hand holds the staff");
                Assert.That(WeightAt(release, null, 1f), Is.EqualTo(0f), "the next update's hand is off the staff");
                Assert.That(WeightAt(release, grip, 0f), Is.EqualTo(1f),
                    "the first drawn frame after the update still grips, as the last frame before it did");
                float last = 1f, maxStep = 0f;
                for (int i = 1; i <= 40; i++)
                {
                    float w = WeightAt(release, grip, i / 40f);
                    Assert.That(w, Is.LessThanOrEqualTo(last + 1e-5f), $"the grip only loosens (alpha {i / 40f:F3})");
                    maxStep = Mathf.Max(maxStep, last - w);
                    last = w;
                }
                Assert.That(last, Is.EqualTo(0f), "let go by the update");
                Assert.That(maxStep, Is.LessThan(0.5f), "no drawn frame drops the grip at once");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        /// <summary>
        /// Lane B482 (owner report 1944), a guard: a weapon whose holder's shown rig has no bone for the game's weapon
        /// socket (an outfit swap: the socket is unmapped) still sits in the shown hand: the socket rides the nearest mapped
        /// bone, and the weapon's place is within a fraction of a forearm of the shown hand, both still and blended between
        /// updates. The fallback is B166/B169's (<see cref="RetargetState.ElementFrame"/>), so this passed before B482;
        /// report 1944's cause was the socket gate (no HD battle holders) and B302's claw hide, which
        /// <c>ModelDetailTests.EverySwapHoldsItsWeaponOnItsSocket</c> covers.
        /// </summary>
        [Test]
        public void SwapWithNoWeaponSocketStillHoldsTheWeapon()
        {
            var (node, _, driver, st, _) = BuildStandInFixture();
            var batch = new PoseBatch();
            try
            {
                Assert.That(st.ShownBoneOf(17), Is.LessThan(0), "the shown rig has no bone for the weapon socket");
                var a0 = BuildActor(0.1f);
                var a1 = BuildActor(0.6f);
                var ft = GameStateView.FieldTransform(a1.World);
                node.transform.SetPositionAndRotation(ft.Origin, ft.Rotation);
                node.transform.localScale = StateView3D.RootScale(a1.World);
                batch.BeginFrame();
                batch.Enqueue(driver, a1, null, 1, 1f, null, retarget: true);
                batch.Execute();
                int rh = st.ShownBoneOf(10), rl = st.ShownBoneOf(9);
                float forearm = (driver.BoneTransform(rh).position - driver.BoneTransform(rl).position).magnitude;
                Assert.IsTrue(st.ElementFrame(17, driver, a1, null, 1, 1f, out var sAt, out var sTurn));
                Assert.IsTrue(StateView3D.GameBonePose(a1, null, 1f, 17, out var gAt, out var gTurn));
                Vector3 gWeapon = gAt + gTurn * new Vector3(0.2f, 1.5f, 0.1f);
                StateView3D.CarryGrip(gAt, gTurn, sAt, sTurn, gWeapon, gTurn, out var at, out _);
                Vector3 shownHand = driver.BoneTransform(rh).position;
                Assert.That((sAt - shownHand).magnitude, Is.LessThan(0.5f * forearm), "the socket is at the shown hand");
                Assert.That((at - sAt).magnitude, Is.EqualTo((gWeapon - gAt).magnitude).Within(1e-3f), "the grip keeps the game's offset");
                batch.BeginFrame();
                batch.Enqueue(driver, a1, a0, 2, 0.5f, null, retarget: true);
                batch.Execute();
                Assert.IsTrue(st.ElementFrame(17, driver, a1, a0, 2, 0.5f, out var bAt, out _), "blended frames keep the socket");
                Assert.That((bAt - driver.BoneTransform(rh).position).magnitude, Is.LessThan(0.5f * forearm));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }
    }
}
