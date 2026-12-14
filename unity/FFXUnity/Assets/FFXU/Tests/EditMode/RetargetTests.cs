// FFXU (lane B168, anim-retarget): the retarget maths and job (spec 2026-12-07 §4.2, §4.4, §7, §8) on synthetic and
// recorded-shape globals; the stand-in; Classic untouched by a driver that carries no retarget. No game data.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public class RetargetTests
    {
        [TearDown]
        public void TearDown()
        {
            RigMaps.ResetForTest();
            RigSeam.SetIdentityForTest(null);
            StandInHumanoid.SetForTest(null);
        }

        // ---- a game skeleton and its poses (game space: row-major, y down) ----

        private static float[] Game(Vector3 p, Quaternion r, Vector3? s = null)
        {
            var m = Matrix4x4.TRS(p, r, s ?? Vector3.one);
            return new[] { m.m00, m.m10, m.m20, 0f, m.m01, m.m11, m.m21, 0f, m.m02, m.m12, m.m22, 0f, m.m03, m.m13, m.m23, 1f };
        }

        private static readonly float[] Identity16 = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        /// <summary>A chain of <paramref name="n"/> SkeletonNode_i bones (a branch at 3), placed under a root turned half
        /// about z as StateView3D places a classic model.</summary>
        private static (ClassicLibrary.Instance Inst, GameObject Node, Transform[] Bones) Skeleton(int n, string name = "rt")
        {
            var node = new GameObject(name);
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            rootGo.transform.localRotation = Quaternion.Euler(0, 0, 180);
            var bones = new Transform[n];
            for (int i = 0; i < n; i++)
            {
                var t = new GameObject("SkeletonNode_" + i).transform;
                t.SetParent(i == 0 ? rootGo.transform : i == 3 ? bones[1] : bones[i - 1], false);
                t.localPosition = new Vector3(0.1f * i, -1.2f, 0.05f * i);
                t.localRotation = Quaternion.Euler(4 * i, -6 * i, 3);
                bones[i] = t;
            }
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));
            return (inst, node, bones);
        }

        /// <summary>A pose like a recorded update: each element moved and turned a little per frame, one hidden (zero
        /// matrix), one unposed (identity), one reflected, one scaled.</summary>
        private static Actor Pose(int n, float t, bool odd = true)
        {
            var a = new Actor { Slot = 2, Id = 9, Model = "c001", Drawn = true, Alpha = 1f, Motion = 7, MotionHokan = 0 };
            a.World = Game(Vector3.zero, Quaternion.identity, Vector3.one * .001f);
            for (int i = 0; i < n; i++)
            {
                float[] m;
                if (odd && i == 4) m = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.4f, -3.1f + t, 0.2f, 1 };
                else if (odd && i == 5) m = Identity16;
                else if (odd && i == 2) m = Game(new Vector3(0.2f + t, -2.5f, 0.3f), Quaternion.Euler(30 + 20 * t, -15, 40), new Vector3(-1, 1, 1));
                else if (odd && i == 6) m = Game(new Vector3(0.5f, -4f - t, 0.1f), Quaternion.Euler(-20, 50 * t, 10), new Vector3(1.15f, 1.15f, 1.15f)); // uniform: a non-uniform parent shears its children in Unity's transforms, retarget or not
                else m = Game(new Vector3(0.3f * i + 0.2f * t + 0.05f, -1.4f * i - 0.3f * t, 0.1f * i), Quaternion.Euler(6 * i + 25 * t + 5, -11 * i + 9 * t, 4 * i - 13 * t)); // never exactly identity (unposed)
                a.Bones.Add(new Bone { Matrix = m });
            }
            return a;
        }

        /// <summary>The game element's global in the node's space, as drawn (StateView3D.GameBone without GameRoot),
        /// blended between two updates as the spec blends globals.</summary>
        private static (Vector3 P, Quaternion R) GameInNode(Actor now, Actor? before, float alpha, int e)
        {
            var dec = RetargetRig.Decode(now, e);
            if (before != null)
            {
                var b = RetargetRig.Decode(before, e);
                if (b.Has != 0 && dec.Has != 0) dec = RetargetJob.Blend(b, dec, alpha);
            }
            return (dec.Position, dec.Rotation);
        }

        // ---- the maths ----

        [Test]
        public void DecodeMatchesTheClassicGameBoneInTheNodesSpace()
        {
            var a = Pose(8, 0.37f);
            for (int e = 0; e < 8; e++)
            {
                var dec = RetargetRig.Decode(a, e);
                if (e == 5) { Assert.AreEqual(0, dec.Has, "an identity matrix is unposed"); continue; }
                Assert.AreEqual(1, dec.Has, $"element {e}");
                var m = Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180)) * StateView3DRowMajor(a.Bones[e].Matrix);
                Assert.That(Vector3.Distance(dec.Position, m.GetColumn(3)), Is.LessThan(1e-5f), $"element {e} place");
                if (e == 4) { Assert.AreEqual(1, dec.Hidden, "a zero matrix hides the part"); continue; }
                var pose = new StateView3D.Pose(m);
                Assert.That(Quaternion.Angle(dec.Rotation, pose.Rotation), Is.LessThan(1e-3f), $"element {e} turn");
                Assert.That(Vector3.Distance(dec.Scale, pose.Scale), Is.LessThan(1e-5f), $"element {e} scale");
            }
            Assert.AreEqual(0, RetargetRig.Decode(a, 99).Has, "outside the skeleton");
        }

        private static Matrix4x4 StateView3DRowMajor(float[] m) => new Matrix4x4(
            new Vector4(m[0], -m[1], -m[2], 0), new Vector4(-m[4], m[5], m[6], 0),
            new Vector4(-m[8], m[9], m[10], 0), new Vector4(-m[12], m[13], m[14], 1));

        [Test]
        public void BlendNlerpsTheShorterWayAndLerpsThePlace()
        {
            var a = new RetargetElement { Rotation = quaternion.identity, Position = new float3(0, 0, 0), Scale = new float3(1), Has = 1 };
            var q = (quaternion)Quaternion.Euler(0, 90, 0);
            var b = new RetargetElement { Rotation = new quaternion(-q.value), Position = new float3(2, 4, 6), Scale = new float3(1), Has = 1 };
            var m = RetargetJob.Blend(a, b, 0.5f);
            Assert.That(Quaternion.Angle(m.Rotation, Quaternion.Euler(0, 45, 0)), Is.LessThan(1e-3f), "the shorter way, halfway");
            Assert.That(Vector3.Distance(m.Position, new Vector3(1, 2, 3)), Is.LessThan(1e-6f));
            Assert.That(Quaternion.Angle(RetargetJob.Blend(a, b, 0f).Rotation, Quaternion.identity), Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(RetargetJob.Blend(a, b, 1f).Rotation, q), Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(RetargetJob.Blend(a, b, 7f).Rotation, q), Is.LessThan(1e-3f), "alpha is clamped");
        }

        [Test]
        public void ArcTurnsOneDirectionOntoAnother()
        {
            var cases = new[] { (Vector3.up, Vector3.right), (Vector3.forward, new Vector3(1, 2, 3).normalized), (Vector3.up, Vector3.up), (Vector3.up, Vector3.down), (Vector3.right, Vector3.left) };
            foreach (var (f, t) in cases)
            {
                var q = RetargetJob.Arc(f, t);
                Assert.That(Vector3.Angle((Quaternion)q * f, t), Is.LessThan(0.05f), $"{f} to {t}");
            }
        }

        [Test]
        public void BlendsOnlyTheSameMotionOrTheGamesOwnBlend()
        {
            var now = Pose(4, 1f); var before = Pose(4, 0f);
            Assert.IsTrue(RetargetState.Blends(now, before));
            Assert.IsFalse(RetargetState.Blends(now, null), "a cut or a warp: the view gives no previous");
            before.Motion = 3;
            Assert.IsFalse(RetargetState.Blends(now, before), "a motion change with hokan 0 snaps");
            now.MotionHokan = 1;
            Assert.IsFalse(RetargetState.Blends(now, before), "hokan 1 is also a 1/1 snap (B157: Ch_MotionSetNextHokan(0) stores 1)");
            now.MotionHokan = 6;
            Assert.IsTrue(RetargetState.Blends(now, before), "hokan > 1: the game blends the change itself");
            Assert.IsFalse(RetargetState.Blends(now, Pose(5, 0f)), "a different skeleton");
        }

        // ---- the identity check (spec §7): through the real PoseBatch, Burst job and ApplyBonesJob ----

        [Test]
        public void AnIdentityRigReproducesTheGamesPoseThroughTheBatch()
        {
            const int n = 8;
            var (inst, node, bones) = Skeleton(n);
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.IdentityOf(driver.Descs, inst.Root.transform.localRotation);
                Assert.IsNotNull(rig);
                Assert.AreEqual(n, rig!.Mapped);
                driver.Retarget = new RetargetState(rig);

                var frames = new[] { Pose(n, 0f), Pose(n, 0.5f), Pose(n, 1f), Pose(n, 1.5f) };
                float worst = 0f, worstD = 0f;
                long decoded = 0;
                for (int f = 0; f < frames.Length; f++)
                {
                    decoded++;
                    foreach (float alpha in new[] { 0f, 0.25f, 0.6f, 1f })
                    {
                        var prev = f > 0 ? frames[f - 1] : null;
                        batch.BeginFrame();
                        batch.Enqueue(driver, frames[f], prev, decoded, alpha, null, retarget: true);
                        batch.Execute();
                        Assert.AreEqual(1, batch.LastRetargeted);
                        var toNode = node.transform.worldToLocalMatrix;
                        for (int i = 0; i < n; i++)
                        {
                            if (i == 5) continue; // unposed: its rest under its parent, as classic
                            var (p, r) = GameInNode(frames[f], prev, alpha, i);
                            var drawn = toNode * bones[i].localToWorldMatrix;
                            float d = Vector3.Distance(drawn.GetColumn(3), p);
                            worstD = Mathf.Max(worstD, d);
                            Assert.That(d, Is.LessThan(1e-3f), $"frame {f} alpha {alpha} bone {i} place");
                            if (i == 4) continue; // hidden: a point at its place
                            float ang = Quaternion.Angle(new StateView3D.Pose(drawn).Rotation, r);
                            worst = Mathf.Max(worst, ang);
                        }
                    }
                }
                Assert.That(worst, Is.LessThan(0.05f), $"identity within 0.05° (worst {worst:F4}°, {worstD:F6} units)");
                TestContext.WriteLine($"identity worst {worst:F5} deg, {worstD:F7} units");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void AnIdentityRigMatchesTheClassicPathWhenNotBlending()
        {
            // the classic BoneDriver path and the identity retarget give the same drawn globals at alpha 1
            const int n = 8;
            var (instA, nodeA, bonesA) = Skeleton(n, "classic");
            var (instB, nodeB, bonesB) = Skeleton(n, "identity");
            var batch = new PoseBatch();
            try
            {
                var classic = new StateView3D.BoneDriver(instA);
                var ret = new StateView3D.BoneDriver(instB);
                ret.Retarget = new RetargetState(RetargetRig.IdentityOf(ret.Descs, instB.Root.transform.localRotation)!);
                var pose = Pose(n, 0.8f);
                batch.BeginFrame();
                batch.Enqueue(classic, pose, null, 1, 1f, null);
                batch.Enqueue(ret, pose, null, 1, 1f, null, retarget: true);
                batch.Execute();
                for (int i = 0; i < n; i++)
                {
                    var a = nodeA.transform.worldToLocalMatrix * bonesA[i].localToWorldMatrix;
                    var b = nodeB.transform.worldToLocalMatrix * bonesB[i].localToWorldMatrix;
                    Assert.That(Vector3.Distance(a.GetColumn(3), b.GetColumn(3)), Is.LessThan(1e-3f), $"bone {i} place");
                    var ls = bonesA[i].lossyScale;
                    if (Mathf.Abs(ls.x * ls.y * ls.z) > 1e-4f)
                        Assert.That(Quaternion.Angle(new StateView3D.Pose(a).Rotation, new StateView3D.Pose(b).Rotation), Is.LessThan(0.05f), $"bone {i} turn");
                }
            }
            finally { batch.Dispose(); Object.DestroyImmediate(nodeA); Object.DestroyImmediate(nodeB); }
        }

        // ---- Classic: a driver with no retarget is today's path, bit-equal (the B166 review's swapped case) ----

        [Test]
        public void ClassicIsBitEqualWithTheRetargetPassInTheBatch()
        {
            // two classic drivers, one swapped (B90 offsets), posed alone and then beside a retargeted character: the
            // classic bones are bit-equal either way
            const int n = 8;
            var (i1, n1, b1) = Skeleton(n, "alone");
            var (i2, n2, b2) = Skeleton(n, "beside");
            var (i3, n3, _) = Skeleton(n, "retargeted");
            var (i4, n4, b4) = Skeleton(n, "swapped-alone");
            var (i5, n5, b5) = Skeleton(n, "swapped-beside");
            PoseBatch? alone = new PoseBatch(), beside = new PoseBatch();
            try
            {
                FFXU.Runtime.Looks.ModelDetail.SkeletonRetargetMap Swap()
                {
                    var m = new FFXU.Runtime.Looks.ModelDetail.SkeletonRetargetMap("c900", "c901");
                    for (int e = 0; e < n; e++) m.HighToLowElement[e] = (e * 3) % n;
                    m.HighOffsets[2] = Matrix4x4.TRS(new Vector3(0.1f, 0, 0), Quaternion.Euler(10, 0, 0), Vector3.one);
                    return m;
                }
                var dAlone = new StateView3D.BoneDriver(i1);
                var dBeside = new StateView3D.BoneDriver(i2);
                var dRet = new StateView3D.BoneDriver(i3);
                dRet.Retarget = new RetargetState(RetargetRig.IdentityOf(dRet.Descs, i3.Root.transform.localRotation)!);
                var sAlone = new StateView3D.BoneDriver(i4, Swap());
                var sBeside = new StateView3D.BoneDriver(i5, Swap());
                Assert.IsNull(sAlone.Retarget, "Classic builds no retarget");
                long dec = 0;
                Actor? prev = null;
                for (int f = 0; f < 4; f++)
                {
                    var pose = Pose(n, f * 0.4f);
                    dec++;
                    foreach (float alpha in new[] { 0.3f, 1f })
                    {
                        alone.BeginFrame();
                        alone.Enqueue(dAlone, pose, prev, dec, alpha, null);
                        alone.Enqueue(sAlone, pose, prev, dec, alpha, null);
                        alone.Execute();
                        beside.BeginFrame();
                        beside.Enqueue(dBeside, pose, prev, dec, alpha, null);
                        beside.Enqueue(dRet, pose, prev, dec, alpha, null, retarget: true);
                        beside.Enqueue(sBeside, pose, prev, dec, alpha, null);
                        beside.Execute();
                        for (int i = 0; i < n; i++)
                        {
                            Assert.IsTrue(b1[i].localPosition.Equals(b2[i].localPosition) && b1[i].localRotation.Equals(b2[i].localRotation)
                                && b1[i].localScale.Equals(b2[i].localScale), $"frame {f} bone {i}: bit-equal");
                            Assert.IsTrue(b4[i].localPosition.Equals(b5[i].localPosition) && b4[i].localRotation.Equals(b5[i].localRotation)
                                && b4[i].localScale.Equals(b5[i].localScale), $"frame {f} swapped bone {i}: bit-equal");
                        }
                    }
                    prev = pose;
                }
            }
            finally
            {
                alone.Dispose(); beside.Dispose();
                foreach (var g in new[] { n1, n2, n3, n4, n5 }) Object.DestroyImmediate(g);
            }
        }

        [Test]
        public void TurningTheRetargetOffGivesTheClassicPoseBack()
        {
            // F7 to Classic: the identity driver goes back to the classic locals, and they are the classic driver's
            const int n = 8;
            var (iA, nA, bA) = Skeleton(n, "classic");
            var (iB, nB, bB) = Skeleton(n, "toggled");
            var batch = new PoseBatch();
            try
            {
                var classic = new StateView3D.BoneDriver(iA);
                var toggled = new StateView3D.BoneDriver(iB);
                toggled.Retarget = new RetargetState(RetargetRig.IdentityOf(toggled.Descs, iB.Root.transform.localRotation)!);
                var p0 = Pose(n, 0f); var p1 = Pose(n, 0.5f);
                batch.BeginFrame();
                batch.Enqueue(classic, p0, null, 1, 1f, null);
                batch.Enqueue(toggled, p0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                batch.BeginFrame();
                batch.Enqueue(classic, p1, p0, 2, 0.4f, null);
                batch.Enqueue(toggled, p1, p0, 2, 0.4f, null, retarget: false);
                batch.Execute();
                for (int i = 0; i < n; i++)
                    Assert.IsTrue(bA[i].localPosition.Equals(bB[i].localPosition) && bA[i].localRotation.Equals(bB[i].localRotation)
                        && bA[i].localScale.Equals(bB[i].localScale), $"bone {i}: the classic pose, bit-equal");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(nA); Object.DestroyImmediate(nB); }
        }

        // ---- the stand-in and a real (different-proportion) retarget ----

        /// <summary>A game person map whose bones sit where <see cref="GamePerson"/> poses them at rest (game space).</summary>
        private static readonly (string Name, Vector3 At)[] GameRest =
        {
            ("Hips", new Vector3(0, -10.8f, 0)), ("Spine", new Vector3(0, -12.5f, 0)), ("Chest", new Vector3(0, -15f, 0)),
            ("Neck", new Vector3(0, -15f, 0)), ("Head", new Vector3(0, -15.8f, 0)),
            ("LeftUpperArm", new Vector3(1.9f, -14.7f, 0)), ("LeftLowerArm", new Vector3(4.6f, -14.7f, 0)), ("LeftHand", new Vector3(7.2f, -14.7f, 0)),
            ("RightUpperArm", new Vector3(-1.9f, -14.7f, 0)), ("RightLowerArm", new Vector3(-4.6f, -14.7f, 0)), ("RightHand", new Vector3(-7.2f, -14.7f, 0)),
            ("LeftUpperLeg", new Vector3(0.85f, -9.7f, 0)), ("LeftLowerLeg", new Vector3(0.85f, -5.4f, 0)), ("LeftFoot", new Vector3(0.85f, -0.9f, 0)),
            ("RightUpperLeg", new Vector3(-0.85f, -9.7f, 0)), ("RightLowerLeg", new Vector3(-0.85f, -5.4f, 0)), ("RightFoot", new Vector3(-0.85f, -0.9f, 0)),
        };

        internal static RigMap GameMap()
        {
            var bones = new List<(string, int)>();
            for (int i = 0; i < GameRest.Length; i++) bones.Add((GameRest[i].Name, i));
            var json = RigMapTests.PersonJson("c900", GameRest.Length + 2, bones, Array.Empty<(string, int, Vector3)>(), Array.Empty<(string, int[])>());
            // PersonJson rests every bone at (0, -i, 0): put each where the game has it
            for (int i = 0; i < GameRest.Length; i++)
            {
                string from = $"\"element\":{i},\"rest_position\":[0,{(i == 0 ? "0" : (-i).ToString(System.Globalization.CultureInfo.InvariantCulture))},0]";
                var at = GameRest[i].At;
                string to = FormattableString.Invariant($"\"element\":{i},\"rest_position\":[{at.x},{at.y},{at.z}]");
                Assert.IsTrue(json.Contains(from), from);
                json = json.Replace(from, to);
            }
            var map = RigMap.Parse(json, out var error);
            Assert.IsNotNull(map, error);
            return map!;
        }

        /// <summary>The game's person at rest, then with the left arm raised (shoulder turned 60° about the body's front).</summary>
        internal static Actor GamePerson(float raise, Vector3 hipsShift)
        {
            var a = new Actor { Slot = 1, Id = 3, Model = "c900", Drawn = true, Alpha = 1f };
            a.World = Game(Vector3.zero, Quaternion.identity, Vector3.one * .001f);
            var turn = Quaternion.AngleAxis(-60f * raise, Vector3.forward);
            var shoulder = GameRest[5].At;
            for (int i = 0; i < GameRest.Length; i++)
            {
                var p = GameRest[i].At + hipsShift;
                if (i == 6 || i == 7) p = shoulder + hipsShift + turn * (GameRest[i].At - shoulder);
                var r = i == 5 || i == 6 || i == 7 ? turn : Quaternion.identity;
                a.Bones.Add(new Bone { Matrix = Game(p, r) });
            }
            a.Bones.Add(new Bone { Matrix = Identity16 });
            a.Bones.Add(new Bone { Matrix = Identity16 });
            return a;
        }

        [Test]
        public void TheStandInHasTheCanonicalBonesAndNoGameData()
        {
            var node = new GameObject("node");
            try
            {
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var names = StandInHumanoid.CanonicalNames(bones);
                foreach (var required in CanonicalRig.PersonRequired)
                    Assert.Contains(required, names, $"the stand-in names {required}");
                Assert.That(Array.FindAll(names, x => x == null).Length, Is.GreaterThan(5), "helpers (fingers, toe ends, ponytail) unmapped");
                var skin = inst.Root.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.IsNotNull(skin);
                Assert.That(skin.sharedMesh.vertexCount, Is.GreaterThan(500));
                Assert.AreEqual(skin.bones.Length, skin.sharedMesh.bindposes.Length);
                // 1.8 m tall in game units, feet on the node's floor, facing the game's way
                var head = Array.Find(bones, b => b.name == "HeadTop")!;
                Assert.That(node.transform.InverseTransformPoint(head.position).y, Is.EqualTo(18f).Within(0.01f));
            }
            finally { Object.DestroyImmediate(node); }
        }

        [Test]
        public void TheStandInFollowsTheGamesLimbDirectionsAndKeepsItsFeetDown()
        {
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var rig = RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero);
                Assert.That(rig.Mapped, Is.GreaterThanOrEqualTo(16));
                driver.Retarget = new RetargetState(rig);
                int B(string name) => Array.FindIndex(bones, b => b.name == name);
                Vector3 InNode(string name) => node.transform.InverseTransformPoint(bones[B(name)].position);

                // at the game's rest: the stand-in stands on the floor
                batch.BeginFrame();
                batch.Enqueue(driver, GamePerson(0f, Vector3.zero), null, 1, 1f, null, retarget: true);
                batch.Execute();
                Assert.That(Mathf.Abs(InNode("LeftFoot").y - 0.85f), Is.LessThan(0.05f), $"left foot at its height {InNode("LeftFoot")}");
                Assert.That(Mathf.Abs(InNode("RightFoot").y - 0.85f), Is.LessThan(0.05f), "right foot");

                // the left arm raised: the stand-in's upper arm points where the game's does, within the aim's tolerance
                var raised = GamePerson(1f, Vector3.zero);
                batch.BeginFrame();
                batch.Enqueue(driver, raised, null, 2, 1f, null, retarget: true);
                batch.Execute();
                var gUp = RetargetRig.Decode(raised, 5).Position; var gLow = RetargetRig.Decode(raised, 6).Position;
                var want = ((Vector3)(gLow - gUp)).normalized;
                var have = (InNode("LeftLowerArm") - InNode("LeftUpperArm")).normalized;
                Assert.That(Vector3.Angle(want, have), Is.LessThan(0.1f), $"upper arm {have} along the game's {want}");

                // the hips lowered by the game (a crouch): the stand-in's hips follow, scaled by its legs
                var crouch = GamePerson(0f, new Vector3(0, 1f, 0)); // y down: +1 is lower
                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 3, 1f, null, retarget: true);
                batch.Execute();
                float legRatio = 1.0f * StandInHumanoid.UnitsPerMetre / 10.8f;
                Assert.That(InNode("Hips").y, Is.EqualTo((10.8f - 1f) * legRatio).Within(0.02f), "hips by the leg ratio");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void HipsByLegLengthKeepFeetPlantedBetterThanByHeight()
        {
            // the game walks its hips forward over planted feet; the stand-in's feet slide less with the leg ratio
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                double SlideWith(HipsScaling mode)
                {
                    var inst = StandInHumanoid.Build(node.transform);
                    var driver = new StateView3D.BoneDriver(inst);
                    var bones = new Transform[driver.BoneCount];
                    for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                    driver.Retarget = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                        StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero, mode));
                    var foot = Array.Find(bones, b => b.name == "LeftFoot")!;
                    var report = new RetargetReport.Foot();
                    // a planted squat: the hips sink 2 units, the knees bend forward, the feet stay where they are
                    float firstY = float.NaN;
                    for (int f = 0; f < 10; f++)
                    {
                        var a = GamePerson(0f, Vector3.zero);
                        var sink = new Vector3(0, 0.2f * f, 0); // y down: + is lower
                        for (int i = 0; i < 11; i++) a.Bones[i] = new Bone { Matrix = Game(GameRest[i].At + sink, Quaternion.identity) };
                        foreach (var (hip, knee, ankle) in new[] { (11, 12, 13), (14, 15, 16) })
                        {
                            var h = GameRest[hip].At + sink; var footAt = GameRest[ankle].At;
                            float l1 = Vector3.Distance(GameRest[hip].At, GameRest[knee].At);
                            float l2 = Vector3.Distance(GameRest[knee].At, footAt);
                            float d = Vector3.Distance(h, footAt);
                            float along = (l1 * l1 - l2 * l2 + d * d) / (2 * d);
                            float side = Mathf.Sqrt(Mathf.Max(0, l1 * l1 - along * along));
                            var k = h + (footAt - h).normalized * along + Vector3.forward * side;
                            a.Bones[hip] = new Bone { Matrix = Game(h, Quaternion.identity) };
                            a.Bones[knee] = new Bone { Matrix = Game(k, Quaternion.identity) };
                            a.Bones[ankle] = new Bone { Matrix = Game(footAt, Quaternion.identity) };
                        }
                        batch.BeginFrame();
                        batch.Enqueue(driver, a, null, 10 + f, 1f, null, retarget: true);
                        batch.Execute();
                        var gameFoot = (Vector3)RetargetRig.Decode(a, 13).Position;
                        var drawn = node.transform.InverseTransformPoint(foot.position);
                        if (float.IsNaN(firstY)) firstY = drawn.y;
                        report.Add(gameFoot, drawn, 1f / 30f);
                    }
                    Object.DestroyImmediate(inst.Root);
                    Assert.That(report.PlantedSeconds, Is.GreaterThan(0.25), "the game's foot is planted");
                    return report.Slide + Math.Abs(report.LastDrawn.y - firstY);
                }
                double legs = SlideWith(HipsScaling.LegLength), height = SlideWith(HipsScaling.Height);
                TestContext.WriteLine($"foot error over a squat: legs {legs:F4}, height {height:F4}");
                Assert.That(legs, Is.LessThanOrEqualTo(height + 1e-4));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void APropOnTheStandInHangsFromItsHandInTheGamesTurn()
        {
            // review (B168): a held weapon on the stand-in follows its hand (B166's sockets), and an attach point the map
            // does not name rides the nearest mapped element; the frame turns as the game's element does
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var st = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));
                driver.Retarget = st;
                var raised = GamePerson(1f, Vector3.zero);
                // element 17: an attach point just off the raised left hand (a weapon point no map names), turned its own way
                var turn = Quaternion.AngleAxis(-60f, Vector3.forward);
                var handGame = GameRest[5].At + turn * (GameRest[7].At - GameRest[5].At);
                raised.Bones[17] = new Bone { Matrix = Game(handGame + new Vector3(0.2f, 0.1f, 0.3f), Quaternion.Euler(10, 70, -20)) };
                batch.BeginFrame();
                batch.Enqueue(driver, raised, null, 1, 1f, null, retarget: true);
                batch.Execute();

                var hand = Array.Find(bones, b => b.name == "LeftHand")!;
                Assert.IsTrue(st.ElementFrame(7, driver, raised, null, 1f, out var handFrame), "the hand element is mapped");
                Assert.That(Vector3.Distance(handFrame.GetColumn(3), hand.position), Is.LessThan(1e-4f), "on the shown hand");
                // the hand has no aim: its frame is the game's element turn (node at the origin: world = C)
                Assert.That(Quaternion.Angle(handFrame.rotation, RetargetRig.Decode(raised, 7).Rotation), Is.LessThan(0.05f),
                    "turned as the game's hand");

                Assert.IsTrue(st.ElementFrame(17, driver, raised, null, 1f, out var pointFrame), "an unnamed point rides the nearest");
                Assert.That(Quaternion.Angle(pointFrame.rotation, RetargetRig.Decode(raised, 17).Rotation), Is.LessThan(0.05f),
                    "turned as the game's point");
                Assert.IsFalse(st.ElementFrame(99, driver, raised, null, 1f, out _), "outside the skeleton");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void StandInsShareOneMeshAndLeakNoneWhenDropped()
        {
            // review (B168): StateView3D drops a stand-in with Destroy(root), which frees no Mesh or Material; a copy per
            // build leaked one mesh and two materials per character per room
            var node = new GameObject("node");
            try
            {
                var a = StandInHumanoid.Build(node.transform);
                int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int materials = Resources.FindObjectsOfTypeAll<Material>().Length;
                for (int i = 0; i < 5; i++) Object.DestroyImmediate(StandInHumanoid.Build(node.transform).Root);
                Assert.AreEqual(meshes, Resources.FindObjectsOfTypeAll<Mesh>().Length, "no mesh per build");
                Assert.AreEqual(materials, Resources.FindObjectsOfTypeAll<Material>().Length, "no material per build");
                var b = StandInHumanoid.Build(node.transform);
                var sa = a.Root.GetComponentInChildren<SkinnedMeshRenderer>();
                var sb = b.Root.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.AreSame(sa.sharedMesh, sb.sharedMesh);
                Assert.AreSame(sa.sharedMaterials[0], sb.sharedMaterials[0]);
            }
            finally { Object.DestroyImmediate(node); }
        }

        [Test]
        public void TheDevSwitchNamesModelsOrAll()
        {
            StandInHumanoid.SetForTest("c001,c004");
            Assert.IsTrue(StandInHumanoid.Wants("c001"));
            Assert.IsTrue(StandInHumanoid.Wants("C004"));
            Assert.IsFalse(StandInHumanoid.Wants("c002"));
            StandInHumanoid.SetForTest("all");
            Assert.IsTrue(StandInHumanoid.Wants("n066"));
            Assert.IsFalse(StandInHumanoid.Wants("m112"), "people only");
            StandInHumanoid.SetForTest("");
            Assert.IsFalse(StandInHumanoid.Wants("c001"));
        }

        // ---- lane B169: independent slerp reference, Burst decode, cuts at speed, fast sockets, drawn-moment smoothness ----

        /// <summary>Independent reference pose in node space using classic Matrix4x4 + Quaternion.Slerp (never calls RetargetRig.Decode or RetargetJob.Blend).</summary>
        private static (Vector3 Pos, Quaternion Rot) IndependentSlerpReference(Actor now, Actor? before, float alpha, int element)
        {
            var halfTurnZ = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 180f));
            var curMat = halfTurnZ * StateView3DRowMajor(now.Bones[element].Matrix);
            var curPose = new StateView3D.Pose(curMat);
            if (before != null)
            {
                var prevMat = halfTurnZ * StateView3DRowMajor(before.Bones[element].Matrix);
                var prevPose = new StateView3D.Pose(prevMat);
                if (prevPose.Solid && curPose.Solid)
                    return (Vector3.Lerp(prevPose.Position, curPose.Position, alpha),
                        Quaternion.Slerp(prevPose.Rotation, curPose.Rotation, alpha));
            }
            return (curPose.Position, curPose.Rotation);
        }

        /// <summary>Exact angular difference in degrees between two unit quaternions via atan2 (accurate down to ~1e-5 deg, without acos precision loss or Unity's 0.16 deg zero-clamp).</summary>
        private static float ExactAngle(Quaternion a, Quaternion b)
        {
            double ax = a.x, ay = a.y, az = a.z, aw = a.w;
            double an = Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw);
            if (an > 0) { ax /= an; ay /= an; az /= an; aw /= an; }
            double bx = b.x, by = b.y, bz = b.z, bw = b.w;
            double bn = Math.Sqrt(bx * bx + by * by + bz * bz + bw * bw);
            if (bn > 0) { bx /= bn; by /= bn; bz /= bn; bw /= bn; }
            if (ax * bx + ay * by + az * bz + aw * bw < 0) { bx = -bx; by = -by; bz = -bz; bw = -bw; }
            double dx = ax - bx, dy = ay - by, dz = az - bz, dw = aw - bw;
            double sx = ax + bx, sy = ay + by, sz = az + bz, sw = aw + bw;
            double diff = Math.Sqrt(dx * dx + dy * dy + dz * dz + dw * dw);
            double sum = Math.Sqrt(sx * sx + sy * sy + sz * sz + sw * sw);
            // |a - b| = 2 sin(theta/4), |a + b| = 2 cos(theta/4) => theta = 4 * atan2(diff, sum)
            return (float)(4.0 * Math.Atan2(diff, sum) * (180.0 / Math.PI));
        }

        [Test]
        public void AnIdentityRigMatchesIndependentSlerpReferenceAtSmallAngles()
        {
            // B169 follow-up 3c: compares the Burst retarget identity path against an independent Quaternion.Slerp
            // reference (not RetargetJob.Blend) across realistic per-update bone turns (up to ~15 deg/update), using
            // exact double-precision quaternion angle (never relying on Unity's 0.16 deg zero-clamp).
            const int n = 8;
            var (inst, node, bones) = Skeleton(n, "id-slerp-ref");
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.IdentityOf(driver.Descs, inst.Root.transform.localRotation)!;
                driver.Retarget = new RetargetState(rig);

                // Small realistic 30 Hz per-update turns (~8-15 deg per update)
                Actor SmallStepPose(int step)
                {
                    var a = new Actor { Slot = 2, Id = 9, Model = "c001", Drawn = true, Alpha = 1f, Motion = 7, MotionHokan = 4 };
                    a.World = Game(Vector3.zero, Quaternion.identity, Vector3.one * 0.001f);
                    for (int i = 0; i < n; i++)
                    {
                        var pos = new Vector3(0.3f * i + 0.1f * step + 0.05f, -1.4f * i - 0.15f * step, 0.1f * i);
                        var rot = Quaternion.Euler(6 * i + 10f * step + 5f, -11 * i + 7f * step, 4 * i - 6f * step);
                        a.Bones.Add(new Bone { Matrix = Game(pos, rot) });
                    }
                    return a;
                }

                var frames = new[] { SmallStepPose(0), SmallStepPose(1), SmallStepPose(2), SmallStepPose(3) };
                float worstAng = 0f, worstDist = 0f;
                long decoded = 0;
                for (int f = 0; f < frames.Length; f++)
                {
                    decoded++;
                    foreach (float alpha in new[] { 0f, 0.21f, 0.5f, 0.79f, 1f })
                    {
                        var prev = f > 0 ? frames[f - 1] : null;
                        batch.BeginFrame();
                        batch.Enqueue(driver, frames[f], prev, decoded, alpha, null, retarget: true);
                        batch.Execute();
                        var toNode = node.transform.worldToLocalMatrix;
                        for (int i = 0; i < n; i++)
                        {
                            var (refPos, refRot) = IndependentSlerpReference(frames[f], prev, alpha, i);
                            var drawn = toNode * bones[i].localToWorldMatrix;
                            float d = Vector3.Distance(drawn.GetColumn(3), refPos);
                            float ang = ExactAngle(new StateView3D.Pose(drawn).Rotation, refRot);
                            worstDist = Mathf.Max(worstDist, d);
                            worstAng = Mathf.Max(worstAng, ang);
                        }
                    }
                }
                Assert.That(worstAng, Is.LessThan(0.05f), $"independent slerp identity worst {worstAng:F4} deg");
                Assert.That(worstDist, Is.LessThan(1e-3f), $"independent slerp identity worst dist {worstDist:F6}");
                TestContext.WriteLine($"independent slerp reference worst {worstAng:F5} deg, {worstDist:F7} units");

                // Large single-update turn (75 deg): SlerpLikeUnity (|dot| < 0.95) switches to exact slerp so
                // RetargetJob.Blend matches Quaternion.Slerp to < 0.001 deg (eliminating plain nlerp's ~0.52 deg peak
                // seen on NPCs n175/n176 at 75-82 deg single-update turns), while staying nlerp for |dot| >= 0.95.
                var q0 = Quaternion.identity;
                var q1 = Quaternion.AngleAxis(75f, Vector3.up);
                var e0 = new RetargetElement { Rotation = q0, Position = float3.zero, Scale = new float3(1f), Has = 1 };
                var e1 = new RetargetElement { Rotation = q1, Position = float3.zero, Scale = new float3(1f), Has = 1 };
                float diff21 = ExactAngle(RetargetJob.Blend(e0, e1, 0.2113f).Rotation, Quaternion.Slerp(q0, q1, 0.2113f));
                float diff50 = ExactAngle(RetargetJob.Blend(e0, e1, 0.5f).Rotation, Quaternion.Slerp(q0, q1, 0.5f));
                Assert.That(diff21, Is.LessThan(0.01f), "75 deg turn uses slerp branch and matches Quaternion.Slerp");
                Assert.That(diff50, Is.LessThan(0.01f), "midpoint agrees with Quaternion.Slerp");
                // Confirm why plain nlerp produced the ~0.52 deg peak at 75 deg before B169
                var plainNlerp = math.normalize(new quaternion(math.lerp(((quaternion)q0).value, ((quaternion)q1).value, 0.2113f)));
                Assert.That(ExactAngle(plainNlerp, Quaternion.Slerp(q0, q1, 0.2113f)), Is.InRange(0.45f, 0.60f),
                    "plain nlerp at 75 deg has ~0.52 deg deviation from slerp");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void BurstDecodeReusesPastAndSkipsDecodeOnBetweenUpdateFrames()
        {
            // B169 follow-up 3a: element decoding runs in Burst on update frames only, reuses Past on consecutive updates,
            // and schedules zero decodes on between-update frames.
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var st = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));
                driver.Retarget = st;

                var p0 = GamePerson(0f, Vector3.zero);
                var p1 = GamePerson(0.5f, new Vector3(0, 0.2f, 0));
                var p2 = GamePerson(1.0f, new Vector3(0, 0.4f, 0));
                var pJump = GamePerson(0.2f, Vector3.zero);

                // Update 1 (first frame, no previous): 1 decode task
                batch.BeginFrame();
                batch.Enqueue(driver, p0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Assert.AreEqual(1, batch.LastRetargetDecodes, "first update decodes current only");

                // Between-update frames on update 1: 0 decode tasks
                batch.BeginFrame();
                batch.Enqueue(driver, p0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Assert.AreEqual(0, batch.LastRetargetDecodes, "between-update frame decodes nothing");

                // Consecutive update 2 (previous == p0): reuses Past, 1 decode task
                batch.BeginFrame();
                batch.Enqueue(driver, p1, p0, 2, 0.25f, null, retarget: true);
                batch.Execute();
                Assert.AreEqual(1, batch.LastRetargetDecodes, "consecutive update decodes current only (past reused)");
                Assert.IsTrue(st.LastReusedPast, "past buffer flipped instead of re-decoded");

                // Between-update frames on update 2 at higher alphas: 0 decode tasks, pose still advances smoothly
                Vector3 arm25 = bones[Array.FindIndex(bones, b => b.name == "LeftLowerArm")].position;
                batch.BeginFrame();
                batch.Enqueue(driver, p1, p0, 2, 0.75f, null, retarget: true);
                batch.Execute();
                Assert.AreEqual(0, batch.LastRetargetDecodes, "second drawn frame on same update decodes nothing");
                Vector3 arm75 = bones[Array.FindIndex(bones, b => b.name == "LeftLowerArm")].position;
                Assert.That(Vector3.Distance(arm25, arm75), Is.GreaterThan(0.05f), "pose advances smoothly with Alpha without re-decoding");

                // Non-consecutive update (skipped update: previous != PresentOf): 2 decode tasks (both Current and Previous)
                batch.BeginFrame();
                batch.Enqueue(driver, p2, pJump, 4, 0.4f, null, retarget: true);
                batch.Execute();
                Assert.AreEqual(2, batch.LastRetargetDecodes, "non-consecutive update decodes both current and previous");
                Assert.IsFalse(st.LastReusedPast);
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void CutsAndHokanAtSpeedSnapOrBlendAsTheGameDoes()
        {
            // B169 item 2: battle transitions, room warps, unblended motion changes (hokan <= 1) and clip-span cuts snap
            // at every Span; blended motion changes (hokan > 1) blend smoothly.
            // review: a battle start or end changes the level (/map/... <-> /btlmap/...); the flag alone is no cut
            // (GameFramesTests.TheBattleFlagAloneIsNoCut)
            var sField = new Snapshot { World = new World { Map = 17, Level = "/map/bsvr/bsvr00/", Battle = false } };
            var sBattle = new Snapshot { World = new World { Map = 17, Level = "/btlmap/bsvr/bsvr00_a/", Battle = true } };
            var sWarp = new Snapshot { World = new World { Map = 104, Level = "luca01", Battle = false } };
            Assert.IsTrue(GameStateView.IsCut(sField, sBattle, 1f), "battle start is a cut at x1");
            Assert.IsTrue(GameStateView.IsCut(sField, sBattle, GameStateView.MostTicks), "battle start is a cut at x4 widened Span");
            Assert.IsTrue(GameStateView.IsCut(sBattle, sField, GameStateView.MostTicks), "battle end is a cut at x4 widened Span");
            Assert.IsTrue(GameStateView.IsCut(sField, sWarp, GameStateView.MostTicks), "room warp is a cut at x4 widened Span");

            // Clip-span cut under same motion id and parked-actor appearance
            var prev = Pose(4, 0f);
            prev.MotionStart = 0f; prev.MotionLength = 40f;
            var cur = Pose(4, 1f);
            cur.MotionStart = 10f; cur.MotionLength = 20f; cur.MotionHokan = 1;
            Assert.IsFalse(RetargetState.Blends(cur, prev), "clip-span change with hokan 1 snaps");
            cur.MotionHokan = 4;
            Assert.IsTrue(RetargetState.Blends(cur, prev), "clip-span change with hokan 4 blends");

            var hiddenPrev = Pose(4, 0f);
            hiddenPrev.Alpha = 0f;
            Assert.IsFalse(RetargetState.Blends(Pose(4, 1f), hiddenPrev), "appearing from alpha 0 snaps");
            var zeroPrev = Pose(4, 0f);
            zeroPrev.World = new float[16];
            Assert.IsFalse(RetargetState.Blends(Pose(4, 1f), zeroPrev), "appearing from zero-size matrix snaps");

            // Live batch check: unblended motion change (hokan=1) snaps to Current at alpha=0.25, while hokan=4 blends
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var st = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));
                driver.Retarget = st;
                int elbow = Array.FindIndex(bones, b => b.name == "LeftLowerArm");

                var a0 = GamePerson(0f, Vector3.zero); a0.Motion = 10; a0.MotionHokan = 4;
                var aSnap = GamePerson(1f, Vector3.zero); aSnap.Motion = 20; aSnap.MotionHokan = 1;
                var aBlend = GamePerson(1f, Vector3.zero); aBlend.Motion = 20; aBlend.MotionHokan = 4;

                batch.BeginFrame();
                batch.Enqueue(driver, aSnap, null, 10, 1f, null, retarget: true);
                batch.Execute();
                Vector3 atFull = bones[elbow].position;

                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Vector3 at0 = bones[elbow].position;

                // Hokan 1 motion change at alpha 0.25 -> must snap to full raised pose (LastBlend == false)
                batch.BeginFrame();
                batch.Enqueue(driver, aSnap, a0, 2, 0.25f, null, retarget: true);
                batch.Execute();
                Assert.IsFalse(st.LastBlend, "hokan 1 motion change snapped");
                Vector3 atSnapped = bones[elbow].position;
                Assert.That(Vector3.Distance(atSnapped, atFull), Is.LessThan(1e-4f), "snapped pose equals alpha=1 pose");

                // Reset to a0, then hokan 4 motion change at alpha 0.25 -> must blend partway between at0 and atSnapped
                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 3, 1f, null, retarget: true);
                batch.Execute();
                batch.BeginFrame();
                batch.Enqueue(driver, aBlend, a0, 4, 0.25f, null, retarget: true);
                batch.Execute();
                Assert.IsTrue(st.LastBlend, "hokan 4 motion change blended");
                Vector3 atBlended = bones[elbow].position;
                Assert.That(Vector3.Distance(atBlended, at0), Is.GreaterThan(0.1f), "moved away from previous pose");
                Assert.That(Vector3.Distance(atBlended, atSnapped), Is.GreaterThan(0.5f), "not yet at full new pose at alpha=0.25");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void FastSocketPlacementReadsJobOutputAndCachesAttachRelationPerUpdate()
        {
            // B169 follow-up 3b: MappedFrame reads Burst job output (TryReadRetargetGlobal) and ElementFrame caches
            // unmapped attach point relations per update, matching the classic grip across alphas.
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var st = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));
                driver.Retarget = st;

                Actor WithAttach(float raise, Vector3 offset, Quaternion attachRot)
                {
                    var a = GamePerson(raise, Vector3.zero);
                    var turn = Quaternion.AngleAxis(-60f * raise, Vector3.forward);
                    var handGame = GameRest[5].At + turn * (GameRest[7].At - GameRest[5].At);
                    a.Bones[17] = new Bone { Matrix = Game(handGame + turn * offset, turn * attachRot) };
                    return a;
                }

                var a0 = WithAttach(0f, new Vector3(0.2f, 0.1f, 0.3f), Quaternion.Euler(10, 70, -20));
                var a1 = WithAttach(0.6f, new Vector3(0.2f, 0.1f, 0.3f), Quaternion.Euler(10, 70, -20));
                var a2 = WithAttach(1.0f, new Vector3(0.2f, 0.1f, 0.3f), Quaternion.Euler(10, 70, -20));

                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 1, 1f, null, retarget: true);
                batch.Execute();

                int handIdx = Array.FindIndex(bones, b => b.name == "LeftHand");
                foreach (float alpha in new[] { 0.25f, 0.5f, 0.75f, 1f })
                {
                    batch.BeginFrame();
                    batch.Enqueue(driver, a1, a0, 2, alpha, null, retarget: true);
                    batch.Execute();

                    Assert.IsTrue(driver.TryReadRetargetGlobal(handIdx, out var skelPos, out var skelRot), "job output readable");
                    Assert.That(Vector3.Distance(inst.Root.transform.TransformPoint(skelPos), bones[handIdx].position), Is.LessThan(1e-4f));
                    Assert.That(Quaternion.Angle(inst.Root.transform.rotation * skelRot, bones[handIdx].rotation), Is.LessThan(0.01f));

                    Assert.IsTrue(st.ElementFrame(17, driver, a1, a0, 2, alpha, out var sockPos, out var sockRot));
                    Assert.IsTrue(st.GameElementWorldPose(17, driver, node.transform, a1, a0, 2, alpha, out var gamePos, out var gameRot));
                    Assert.That(ExactAngle(sockRot, gameRot), Is.LessThan(0.05f), $"alpha={alpha}: attach frame matches game element turn");
                    Assert.That(Vector3.Distance(sockPos, bones[handIdx].position), Is.GreaterThan(0.1f), "attach offset carried from hand");

                    // Also check mapped element GameElementWorldPose reads batch buffers directly
                    Assert.IsTrue(st.GameElementWorldPose(7, driver, node.transform, a1, a0, 2, alpha, out var mappedPos, out var mappedRot));
                    Assert.That(ExactAngle(mappedRot, RetargetJob.Blend(RetargetRig.Decode(a0, 7), RetargetRig.Decode(a1, 7), alpha).Rotation), Is.LessThan(0.05f));
                    Assert.That(mappedPos.sqrMagnitude, Is.GreaterThan(0f));
                }

                // Update 3 (consecutive): exercises ViaCache reuse path
                batch.BeginFrame();
                batch.Enqueue(driver, a2, a1, 3, 0.5f, null, retarget: true);
                batch.Execute();
                Assert.IsTrue(st.ElementFrame(17, driver, a2, a1, 3, 0.5f, out var sock3Pos, out var sock3Rot));
                Assert.IsTrue(st.GameElementWorldPose(17, driver, node.transform, a2, a1, 3, 0.5f, out _, out var game3Rot));
                Assert.That(ExactAngle(sock3Rot, game3Rot), Is.LessThan(0.05f), "update 3 ViaCache reuse matches game turn");
                Assert.That(Vector3.Distance(sock3Pos, bones[handIdx].position), Is.GreaterThan(0.1f));

                // Invalidate resets RetargetState and GameElementWorldPose safely falls back to Decode
                driver.Invalidate();
                Assert.AreEqual(-1, st.Decoded);
                Assert.IsTrue(st.GameElementWorldPose(7, driver, node.transform, a2, null, 3, 1f, out _, out var fallbackRot));
                Assert.That(ExactAngle(fallbackRot, RetargetRig.Decode(a2, 7).Rotation), Is.LessThan(0.05f));
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void AnUnmappedSocketOnAScaledTurnedHolderMatchesTheMatrixReference()
        {
            // review (B169): the job-globals socket path against B168's own matrix rule, on a holder placed as StateView3D
            // places a stand-in (turned, moved, scaled by the game's root, here n050's 0.0895): the shown via bone's
            // Transform times the game's via-to-point relation in world units (viaShown · TRS(via)⁻¹ · TRS(point)).
            // Shares no code with ElementFrame's cache: the reference reads Transforms and decodes the raw matrices itself.
            var node = new GameObject("holder");
            var batch = new PoseBatch();
            try
            {
                node.transform.SetPositionAndRotation(new Vector3(12f, -3f, 40f), Quaternion.Euler(0f, 135f, 0f));
                node.transform.localScale = Vector3.one * 0.0895f;
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                var st = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));
                driver.Retarget = st;
                var a = GamePerson(1f, Vector3.zero);
                var turn = Quaternion.AngleAxis(-60f, Vector3.forward);
                var handGame = GameRest[5].At + turn * (GameRest[7].At - GameRest[5].At);
                a.Bones[17] = new Bone { Matrix = Game(handGame + turn * new Vector3(0.2f, 0.1f, 0.3f), turn * Quaternion.Euler(10, 70, -20)) };

                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Assert.IsTrue(st.ElementFrame(17, driver, a, null, 1, 1f, out var sockPos, out var sockRot), "an unnamed point");

                // the reference: game poses in the holder's frame (its world matrix stands in for the game's root)
                Matrix4x4 GameWorld(int e) => node.transform.localToWorldMatrix * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180))
                    * StateView3DRowMajor(a.Bones[e].Matrix);
                static Matrix4x4 Unit(Matrix4x4 m) => Matrix4x4.TRS(m.GetColumn(3), m.rotation, Vector3.one);
                var point = Unit(GameWorld(17));
                // the via is the mapped element nearest the point in the game's pose (the hand, element 7)
                var hand = Array.Find(bones, b => b.name == "LeftHand")!;
                int handBone = Array.IndexOf(bones, hand);
                var viaShown = Matrix4x4.TRS(hand.position, hand.rotation * Quaternion.Inverse((Quaternion)st.Rig.Bones[handBone].Offset),
                    Vector3.one);
                var reference = viaShown * (Unit(GameWorld(7)).inverse * point);
                Assert.That(Vector3.Distance(sockPos, reference.GetColumn(3)), Is.LessThan(1e-3f),
                    $"socket {sockPos} vs reference {(Vector3)reference.GetColumn(3)}");
                Assert.That(ExactAngle(sockRot, reference.rotation), Is.LessThan(0.05f), "turned as the reference");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void DrawnMomentSmoothnessHasNoRepeatsBackwardsOrJumpsAcrossRates()
        {
            // B169 item 1: verifies RetargetSmoothness over simulated 60 fps and 144 fps at x1 and x4 (including a 150 deg
            // limb swing in one update), plus a hokan-4 blended motion change, a hokan-1 snap, and alpha-clamped frames.
            var node = new GameObject("node");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var inst = StandInHumanoid.Build(node.transform);
                var driver = new StateView3D.BoneDriver(inst);
                var bones = new Transform[driver.BoneCount];
                for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
                driver.Retarget = new RetargetState(RetargetRig.Build(game, StandInHumanoid.CanonicalNames(bones), driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero));

                foreach (var (framesPerUpdate, stepScale) in new[] { (2, 0.08f), (5, 0.08f), (2, 0.25f), (5, 0.25f) })
                {
                    var smooth = new RetargetSmoothness();
                    driver.Invalidate();
                    Actor? prev = null;
                    int frameIndex = 0;
                    for (uint u = 1; u <= 7; u++)
                    {
                        var cur = GamePerson((u - 1) * stepScale, new Vector3(0, 0.1f * u, 0));
                        cur.Motion = u >= 6 ? 30u : u >= 4 ? 20u : 10u;
                        cur.MotionHokan = u == 6 ? (ushort)1 : (ushort)4;
                        for (int sub = 0; sub < framesPerUpdate; sub++)
                        {
                            float alpha = (sub + 1f) / framesPerUpdate;
                            batch.BeginFrame();
                            batch.Enqueue(driver, cur, prev, u, alpha, null, retarget: true);
                            batch.Execute();
                            smooth.Record(1, "c900", driver, cur, u, u, false, frameIndex++);
                        }
                        prev = cur;
                    }
                    Assert.AreEqual(0, smooth.RepeatFrames, $"fpu={framesPerUpdate} step={stepScale}: no repeats");
                    Assert.AreEqual(0, smooth.BackwardSteps, $"fpu={framesPerUpdate} step={stepScale}: no backwards");
                    Assert.AreEqual(0, smooth.JumpFrames, $"fpu={framesPerUpdate} step={stepScale}: no jumps");
                    Assert.Greater(smooth.MovingFrames, 0);
                    Assert.AreEqual(1, smooth.HokanBlends, "hokan-4 motion change blended");
                    Assert.AreEqual(1, smooth.UnblendedMotionSnaps, "hokan-1 motion change snapped");
                }

                // Alpha-clamped detection (Finding #3 regression): holding Alpha=1.0 across two frames increments AlphaClampedFrames
                var clampSmooth = new RetargetSmoothness();
                driver.Invalidate();
                var c0 = GamePerson(0f, Vector3.zero);
                var c1 = GamePerson(0.5f, Vector3.zero);
                batch.BeginFrame(); batch.Enqueue(driver, c0, null, 1, 1f, null, retarget: true); batch.Execute();
                clampSmooth.Record(1, "c900", driver, c0, 1, 1, false, 0);
                batch.BeginFrame(); batch.Enqueue(driver, c1, c0, 2, 1f, null, retarget: true); batch.Execute();
                clampSmooth.Record(1, "c900", driver, c1, 2, 2, false, 1);
                batch.BeginFrame(); batch.Enqueue(driver, c1, c0, 2, 1f, null, retarget: true); batch.Execute();
                clampSmooth.Record(1, "c900", driver, c1, 2, 2, false, 2);
                Assert.AreEqual(1, clampSmooth.AlphaClampedFrames, "repeated Alpha=1.0 on same update counted as alphaClamped");
                Assert.AreEqual(0, clampSmooth.RepeatFrames, "alphaClamped is not counted as a retarget repeat");
                Assert.AreEqual(0, clampSmooth.Cuts, "normal blended update arriving at Alpha=1.0 is not a cut");

                // Large x4 limb swing (150 deg in a single folded update): spherical aim avoids chord-collapse whip
                var bigSmooth = new RetargetSmoothness();
                driver.Invalidate();
                var b0 = GamePerson(0f, Vector3.zero);
                var b1 = GamePerson(2.5f, Vector3.zero); // 2.5 * 60 = 150 deg arm swing in one update!
                batch.BeginFrame(); batch.Enqueue(driver, b0, null, 1, 1f, null, retarget: true); batch.Execute();
                bigSmooth.Record(1, "c900", driver, b0, 1, 1, false, 0);
                int idx = 1;
                foreach (float alpha in new[] { 0.2f, 0.4f, 0.6f, 0.8f, 1.0f })
                {
                    batch.BeginFrame(); batch.Enqueue(driver, b1, b0, 2, alpha, null, retarget: true); batch.Execute();
                    bigSmooth.Record(1, "c900", driver, b1, 2, 2, false, idx++);
                }
                Assert.AreEqual(0, bigSmooth.JumpFrames, "150 deg single-update swing has no chord-collapse whip");
                Assert.AreEqual(0, bigSmooth.BackwardSteps, "150 deg single-update swing has no backward steps");
                Assert.That(bigSmooth.MaxFrameStepDeg, Is.LessThan(35f), $"150 deg / 5 frames = ~30 deg/frame (got {bigSmooth.MaxFrameStepDeg:F1})");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void RosterSwapPreservesExistingElementBuffersWithoutCorruptingNewState()
        {
            // Finding #1 regression: attaching/swapping RetargetState on a driver already in _roster must save the old
            // _rosterRetarget[a] state and never overwrite the new state's buffers with slot 0's elements.
            var n1 = new GameObject("a1");
            var n2 = new GameObject("a2");
            var batch = new PoseBatch();
            try
            {
                var game = GameMap();
                var i1 = StandInHumanoid.Build(n1.transform);
                var i2 = StandInHumanoid.Build(n2.transform);
                var d1 = new StateView3D.BoneDriver(i1);
                var d2 = new StateView3D.BoneDriver(i2);
                Transform[] BonesOf(StateView3D.BoneDriver d)
                {
                    var arr = new Transform[d.BoneCount];
                    for (int i = 0; i < arr.Length; i++) arr[i] = d.BoneTransform(i);
                    return arr;
                }
                var rig1 = RetargetRig.Build(game, StandInHumanoid.CanonicalNames(BonesOf(d1)), d1.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero);
                var rig2 = RetargetRig.Build(game, StandInHumanoid.CanonicalNames(BonesOf(d2)), d2.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero);
                d1.Retarget = new RetargetState(rig1);
                // Frame 1: d1 retargeted, d2 classic
                var p0 = GamePerson(0f, Vector3.zero);
                var p1 = GamePerson(0.8f, Vector3.zero);
                batch.BeginFrame();
                batch.Enqueue(d1, p0, null, 1, 1f, null, retarget: true);
                batch.Enqueue(d2, p0, null, 1, 1f, null, retarget: false);
                batch.Execute();

                // Now attach a fresh RetargetState onto d2 while d1 stays in the roster mid-update
                var freshState = new RetargetState(rig2);
                d2.Retarget = freshState;
                batch.BeginFrame();
                batch.Enqueue(d1, p1, p0, 2, 0.5f, null, retarget: true);
                batch.Enqueue(d2, p1, p0, 2, 0.5f, null, retarget: true);
                batch.Execute();

                Assert.IsTrue(d1.Retarget.LastReusedPast, "d1 preserved its Past across roster rebuild");
                Assert.AreEqual(2, freshState.Decoded, "fresh state decoded cleanly");
                Assert.That(Vector3.Distance(BonesOf(d1)[5].position, BonesOf(d2)[5].position), Is.LessThan(1e-4f),
                    "both stand-ins posed identically after roster swap");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(n1); Object.DestroyImmediate(n2); }
        }

        /// <summary>
        /// Lane B316: synthetic Softimage/FFX/FFX-2 split-pelvis skeleton where COG branches independently into the
        /// upper-body waist (<c>Hips -> Spine -> Chest -> Neck -> Head</c>) and the lower pelvis
        /// (<c>Pelvis -> PelvisSplit -> Left/RightUpperLeg -> LowerLeg -> Foot</c>), plus a matching game RigMap.
        /// </summary>
        internal static (ClassicLibrary.Instance Inst, GameObject Node, Transform[] Bones, string?[] ShownNames, RigMap GameMap)
            BuildSplitPelvisPair(bool includeGamePelvis, float shownScale = 1f)
        {
            // Shown skeleton in game y-down space under a root turned 180 about Z (same as classic/FFX-2 models).
            // 0: Root (0,0,0), 1: COG (0,-10,0)
            // Upper branch: 2: Hips (0,0,0 under COG), 3: Spine (0,-2,0), 4: Chest (0,-2,0), 5: Neck (0,-1,0), 6: Head (0,-1,0)
            // Arms under Chest(4): 7..9 LeftUpperArm..Hand, 10..12 RightUpperArm..Hand
            // Lower branch: 13: PelvisHelper (0,0,0 under COG), 14: Pelvis (0,0,0 under 13), 15: PelvisSplit (0,+1.5,0 under 14)
            // Legs under PelvisSplit(15): 16: LUpperLeg (+0.8,0,0), 17: LLowerLeg (0,+4,0), 18: LFoot (0,+4.5,0)
            //                             19: RUpperLeg (-0.8,0,0), 20: RLowerLeg (0,+4,0), 21: RFoot (0,+4.5,0)
            var node = new GameObject("split_pelvis");
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);

            int[] parents = { -1, 0, 1, 2, 3, 4, 5, 4, 7, 8, 4, 10, 11, 1, 13, 14, 15, 16, 17, 15, 19, 20 };
            Vector3[] locals =
            {
                Vector3.zero,                 // 0 Root
                new Vector3(0f, -10f, 0f),    // 1 COG
                Vector3.zero,                 // 2 Hips
                new Vector3(0f, -2f, 0f),     // 3 Spine
                new Vector3(0f, -2f, 0f),     // 4 Chest
                new Vector3(0f, -1f, 0f),     // 5 Neck
                new Vector3(0f, -1f, 0f),     // 6 Head
                new Vector3(1.5f, 0f, 0f),    // 7 LeftUpperArm
                new Vector3(2.5f, 0f, 0f),    // 8 LeftLowerArm
                new Vector3(2.5f, 0f, 0f),    // 9 LeftHand
                new Vector3(-1.5f, 0f, 0f),   // 10 RightUpperArm
                new Vector3(-2.5f, 0f, 0f),   // 11 RightLowerArm
                new Vector3(-2.5f, 0f, 0f),   // 12 RightHand
                Vector3.zero,                 // 13 PelvisHelper
                Vector3.zero,                 // 14 Pelvis
                new Vector3(0f, 1.5f, 0f),    // 15 PelvisSplit
                new Vector3(0.8f, 0f, 0f),    // 16 LeftUpperLeg
                new Vector3(0f, 4f, 0f),      // 17 LeftLowerLeg
                new Vector3(0f, 4.5f, 0f),    // 18 LeftFoot
                new Vector3(-0.8f, 0f, 0f),   // 19 RightUpperLeg
                new Vector3(0f, 4f, 0f),      // 20 RightLowerLeg
                new Vector3(0f, 4.5f, 0f),    // 21 RightFoot
            };
            var bones = new Transform[parents.Length];
            for (int i = 0; i < parents.Length; i++)
            {
                var t = new GameObject("SkeletonNode_" + i).transform;
                t.SetParent(parents[i] < 0 ? rootGo.transform : bones[parents[i]], false);
                t.localPosition = locals[i] * shownScale;
                t.localRotation = Quaternion.identity;
                bones[i] = t;
            }
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));

            var shownNames = new string?[bones.Length];
            shownNames[2] = CanonicalRig.Hips;
            shownNames[3] = CanonicalRig.Spine;
            shownNames[4] = CanonicalRig.Chest;
            shownNames[5] = CanonicalRig.Neck;
            shownNames[6] = CanonicalRig.Head;
            shownNames[7] = CanonicalRig.LeftUpperArm;
            shownNames[8] = CanonicalRig.LeftLowerArm;
            shownNames[9] = CanonicalRig.LeftHand;
            shownNames[10] = CanonicalRig.RightUpperArm;
            shownNames[11] = CanonicalRig.RightLowerArm;
            shownNames[12] = CanonicalRig.RightHand;
            shownNames[14] = CanonicalRig.Pelvis;
            shownNames[16] = CanonicalRig.LeftUpperLeg;
            shownNames[17] = CanonicalRig.LeftLowerLeg;
            shownNames[18] = CanonicalRig.LeftFoot;
            shownNames[19] = CanonicalRig.RightUpperLeg;
            shownNames[20] = CanonicalRig.RightLowerLeg;
            shownNames[21] = CanonicalRig.RightFoot;

            // Matching game RigMap with identical rest coordinates in game y-down space.
            var gPos = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                gPos[i] = parents[i] < 0 ? locals[i] : gPos[parents[i]] + locals[i];
            var mapBones = new List<RigMap.Bone>();
            for (int i = 0; i < shownNames.Length; i++)
            {
                if (shownNames[i] is not { Length: > 0 } nm) continue;
                if (!includeGamePelvis && nm == CanonicalRig.Pelvis) continue;
                mapBones.Add(new RigMap.Bone(nm, i, gPos[i], Quaternion.identity));
            }
            var gameMap = RigMap.Create("c902", RigKind.Person, "labelled", bones.Length, 16f, 0f, 10f,
                mapBones.ToArray(), Array.Empty<RigMap.Chain>(), Array.Empty<RigMap.Socket>(), out string err);
            Assert.IsNotNull(gameMap, err);
            return (inst, node, bones, shownNames, gameMap!);
        }

        internal static Actor SplitPelvisActorPose(Vector3 cogOffset, Quaternion hipsRot, Quaternion pelvisRot)
        {
            // Mirrors the 22-bone split-pelvis skeleton in game y-down space (same indices as BuildSplitPelvisPair).
            Vector3 cog = new Vector3(0f, -10f, 0f) + cogOffset;
            var pos = new Vector3[22];
            var rot = new Quaternion[22];
            for (int i = 0; i < 22; i++) rot[i] = Quaternion.identity;

            pos[0] = Vector3.zero;
            pos[1] = cog;
            pos[2] = cog; rot[2] = hipsRot;
            pos[3] = pos[2] + rot[2] * new Vector3(0f, -2f, 0f); rot[3] = hipsRot;
            pos[4] = pos[3] + rot[3] * new Vector3(0f, -2f, 0f); rot[4] = hipsRot;
            pos[5] = pos[4] + rot[4] * new Vector3(0f, -1f, 0f); rot[5] = hipsRot;
            pos[6] = pos[5] + rot[5] * new Vector3(0f, -1f, 0f); rot[6] = hipsRot;
            pos[7] = pos[4] + rot[4] * new Vector3(1.5f, 0f, 0f); rot[7] = hipsRot;
            pos[8] = pos[7] + rot[7] * new Vector3(2.5f, 0f, 0f); rot[8] = hipsRot;
            pos[9] = pos[8] + rot[8] * new Vector3(2.5f, 0f, 0f); rot[9] = hipsRot;
            pos[10] = pos[4] + rot[4] * new Vector3(-1.5f, 0f, 0f); rot[10] = hipsRot;
            pos[11] = pos[10] + rot[10] * new Vector3(-2.5f, 0f, 0f); rot[11] = hipsRot;
            pos[12] = pos[11] + rot[11] * new Vector3(-2.5f, 0f, 0f); rot[12] = hipsRot;

            pos[13] = cog; rot[13] = pelvisRot;
            pos[14] = cog; rot[14] = pelvisRot;
            pos[15] = pos[14] + rot[14] * new Vector3(0f, 1.5f, 0f); rot[15] = pelvisRot;
            pos[16] = pos[15] + rot[15] * new Vector3(0.8f, 0f, 0f); rot[16] = pelvisRot;
            pos[17] = pos[16] + rot[16] * new Vector3(0f, 4f, 0f); rot[17] = pelvisRot;
            pos[18] = pos[17] + rot[17] * new Vector3(0f, 4.5f, 0f); rot[18] = pelvisRot;
            pos[19] = pos[15] + rot[15] * new Vector3(-0.8f, 0f, 0f); rot[19] = pelvisRot;
            pos[20] = pos[19] + rot[19] * new Vector3(0f, 4f, 0f); rot[20] = pelvisRot;
            pos[21] = pos[20] + rot[20] * new Vector3(0f, 4.5f, 0f); rot[21] = pelvisRot;

            var a = new Actor { Slot = 1, Id = 2, Model = "c902", Drawn = true, Alpha = 1f, Motion = 0x210a7, MotionHokan = 4 };
            a.World = Game(Vector3.zero, Quaternion.identity, Vector3.one);
            for (int i = 0; i < 22; i++)
                a.Bones.Add(new Bone { Matrix = Game(pos[i], rot[i]) });
            return a;
        }

        [Test]
        public void SplitPelvisKeepsLegsLockedToHipsAndRotatesPelvisIndependently()
        {
            var (inst, node, bones, shownNames, gameMap) = BuildSplitPelvisPair(includeGamePelvis: true);
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                    inst.Root.transform.localRotation, 1f, Vector3.zero, HipsScaling.LegLength);
                driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;

                float restHipToLeftLeg = Vector3.Distance(bones[2].position, bones[16].position);
                var stand = SplitPelvisActorPose(Vector3.zero, Quaternion.identity, Quaternion.identity);
                // Low-HP crouch: COG drops 2.5u (+Y in y-down) and shifts +2.0u in Z; upper body pitches 25 deg while
                // lower pelvis yaws 40 deg independently.
                var crouch = SplitPelvisActorPose(
                    new Vector3(0.3f, 2.5f, 2.0f),
                    Quaternion.Euler(25f, 0f, 0f),
                    Quaternion.Euler(0f, 40f, 0f));

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, stand, 2, 1f, null, retarget: true);
                batch.Execute();

                Assert.That(Vector3.Distance(bones[2].position, bones[14].position), Is.LessThan(1e-3f),
                    "Pelvis must stay co-located with Hips during low-HP crouch");
                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[16].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "LeftUpperLeg must stay at exact rest distance from Hips");
                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[19].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "RightUpperLeg must stay at exact rest distance from Hips");
                // Pelvis rotated 40 deg yaw independently of Hips' 25 deg pitch: hip-to-hip line must twist by ~40 deg.
                Vector3 hipAxis = (bones[16].position - bones[19].position).normalized;
                float yawDeg = Mathf.Rad2Deg * Mathf.Atan2(Mathf.Abs(hipAxis.z), Mathf.Abs(hipAxis.x));
                Assert.That(yawDeg, Is.InRange(35f, 45f), $"lower pelvis hip axis should yaw ~40 deg independently (got {yawDeg:F1})");

                // Drawn-moment smoothness: Alpha=0.5 interpolates Pelvis halfway between stand and crouch (never 30 Hz stepped).
                Vector3 crouchPelvisPos = bones[14].position;
                batch.BeginFrame();
                batch.Enqueue(driver, stand, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Vector3 standPelvisPos = bones[14].position;

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, stand, 2, 0.5f, null, retarget: true);
                batch.Execute();
                Vector3 midPelvisPos = bones[14].position;
                Vector3 expectedMid = Vector3.Lerp(standPelvisPos, crouchPelvisPos, 0.5f);
                Assert.That(Vector3.Distance(midPelvisPos, expectedMid), Is.LessThan(1e-3f),
                    "Pelvis must blend smoothly between updates at Alpha=0.5");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void SplitPelvisWithoutPelvisInGameMapStillKeepsLegsAnchoredToHips()
        {
            var (inst, node, bones, shownNames, gameMap) = BuildSplitPelvisPair(includeGamePelvis: false);
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                    inst.Root.transform.localRotation, 1f, Vector3.zero, HipsScaling.LegLength);
                driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;

                float restHipToLeftLeg = Vector3.Distance(bones[2].position, bones[16].position);
                var crouch = SplitPelvisActorPose(new Vector3(-0.4f, 2.8f, 1.8f), Quaternion.Euler(20f, 15f, 0f), Quaternion.identity);

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 1, 1f, null, retarget: true);
                batch.Execute();

                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[16].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "Fallback sibling-branch binding must keep LeftUpperLeg anchored to Hips even without Pelvis in game map");
                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[19].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "Fallback sibling-branch binding must keep RightUpperLeg anchored to Hips even without Pelvis in game map");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void SplitPelvisWithDifferentLegRatioKeepsPelvisScaledWithHips()
        {
            // Shown rig is 1.25x taller than the game rig (hipsRatio = 1.25 != 1): catches Pelvis.PositionScale = 1 bugs.
            var (inst, node, bones, shownNames, gameMap) = BuildSplitPelvisPair(includeGamePelvis: true, shownScale: 1.25f);
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                    inst.Root.transform.localRotation, 1f, Vector3.zero, HipsScaling.LegLength);
                Assert.That(rig.Bones[2].PositionScale, Is.EqualTo(1.25f).Within(1e-3f));
                Assert.That(rig.Bones[14].PositionScale, Is.EqualTo(rig.Bones[2].PositionScale).Within(1e-5f),
                    "Pelvis must share Hips's leg-length PositionScale");
                driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;

                float restHipToLeftLeg = Vector3.Distance(bones[2].position, bones[16].position);
                var crouch = SplitPelvisActorPose(
                    new Vector3(0.4f, 3.0f, 2.2f),
                    Quaternion.Euler(25f, 0f, 0f),
                    Quaternion.Euler(0f, 35f, 0f));

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 1, 1f, null, retarget: true);
                batch.Execute();

                Assert.That(Vector3.Distance(bones[2].position, bones[14].position), Is.LessThan(1e-3f),
                    "Scaled split-pelvis Pelvis must stay co-located with Hips during crouch");
                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[16].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "Scaled split-pelvis LeftUpperLeg must keep exact rest separation from Hips");
                Assert.That(Mathf.Abs(Vector3.Distance(bones[2].position, bones[19].position) - restHipToLeftLeg), Is.LessThan(1e-3f),
                    "Scaled split-pelvis RightUpperLeg must keep exact rest separation from Hips");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void PelvisUnderHipsDoesNotPinOrDoubleLegs()
        {
            // Shown rig where Pelvis sits UNDER Hips (Hips -> Pelvis -> Legs), paired with a split-pelvis game map.
            var (_, splitNode, _, _, gameMap) = BuildSplitPelvisPair(includeGamePelvis: true);
            Object.DestroyImmediate(splitNode);

            var node = new GameObject("pelvis_under_hips");
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);

            int[] parents = { -1, 0, 1, 2, 3, 4, 5, 2, 7, 8, 9, 10, 8, 12, 13 };
            Vector3[] locals =
            {
                Vector3.zero,                 // 0 Root
                new Vector3(0f, -10f, 0f),    // 1 COG
                Vector3.zero,                 // 2 Hips
                new Vector3(0f, -2f, 0f),     // 3 Spine
                new Vector3(0f, -2f, 0f),     // 4 Chest
                new Vector3(0f, -1f, 0f),     // 5 Neck
                new Vector3(0f, -1f, 0f),     // 6 Head
                Vector3.zero,                 // 7 Pelvis (child of Hips!)
                new Vector3(0f, 1.5f, 0f),    // 8 PelvisSplit
                new Vector3(0.8f, 0f, 0f),    // 9 LeftUpperLeg
                new Vector3(0f, 4f, 0f),      // 10 LeftLowerLeg
                new Vector3(0f, 4.5f, 0f),    // 11 LeftFoot
                new Vector3(-0.8f, 0f, 0f),   // 12 RightUpperLeg
                new Vector3(0f, 4f, 0f),      // 13 RightLowerLeg
                new Vector3(0f, 4.5f, 0f),    // 14 RightFoot
            };
            var bones = new Transform[parents.Length];
            for (int i = 0; i < parents.Length; i++)
            {
                var t = new GameObject("SkeletonNode_" + i).transform;
                t.SetParent(parents[i] < 0 ? rootGo.transform : bones[parents[i]], false);
                t.localPosition = locals[i];
                t.localRotation = Quaternion.identity;
                bones[i] = t;
            }
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));

            var shownNames = new string?[bones.Length];
            shownNames[2] = CanonicalRig.Hips;
            shownNames[3] = CanonicalRig.Spine;
            shownNames[4] = CanonicalRig.Chest;
            shownNames[5] = CanonicalRig.Neck;
            shownNames[6] = CanonicalRig.Head;
            shownNames[7] = CanonicalRig.Pelvis;
            shownNames[9] = CanonicalRig.LeftUpperLeg;
            shownNames[10] = CanonicalRig.LeftLowerLeg;
            shownNames[11] = CanonicalRig.LeftFoot;
            shownNames[12] = CanonicalRig.RightUpperLeg;
            shownNames[13] = CanonicalRig.RightLowerLeg;
            shownNames[14] = CanonicalRig.RightFoot;

            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                    inst.Root.transform.localRotation, 1f, Vector3.zero, HipsScaling.LegLength);
                Assert.That(rig.Bones[2].PositionFromGame, Is.EqualTo(1), "Hips takes game position");
                Assert.That(rig.Bones[7].PositionFromGame, Is.EqualTo(0), "Pelvis under Hips must not set PositionFromGame");

                driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;

                float restHipToLeg = Vector3.Distance(bones[2].position, bones[9].position);
                var stand = SplitPelvisActorPose(Vector3.zero, Quaternion.identity, Quaternion.identity);
                var crouch = SplitPelvisActorPose(
                    new Vector3(0.3f, 2.5f, 1.5f),
                    Quaternion.Euler(20f, 0f, 0f),
                    Quaternion.Euler(0f, 35f, 0f));

                batch.BeginFrame();
                batch.Enqueue(driver, stand, null, 1, 1f, null, retarget: true);
                batch.Execute();
                Vector3 standHips = bones[2].position;
                Vector3 standLeg = bones[9].position;

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 2, 1f, null, retarget: true);
                batch.Execute();
                Vector3 crouchHips = bones[2].position;
                Vector3 crouchLeg = bones[9].position;

                // Legs must move with Hips (neither pinned at standing height nor double-translated) and keep exact rest distance.
                Assert.That(Vector3.Distance(crouchHips, bones[7].position), Is.LessThan(1e-3f),
                    "Pelvis under Hips must stay at Hips without doubling translation");
                Assert.That(Mathf.Abs(Vector3.Distance(crouchHips, crouchLeg) - restHipToLeg), Is.LessThan(1e-3f),
                    "LeftUpperLeg under Hips->Pelvis must keep exact rest separation from Hips");
                Assert.That(Mathf.Abs(Vector3.Distance(crouchHips, bones[12].position) - restHipToLeg), Is.LessThan(1e-3f),
                    "RightUpperLeg under Hips->Pelvis must keep exact rest separation from Hips");
                Assert.That(Mathf.Abs((crouchHips.y - standHips.y) - (-2.5f)), Is.LessThan(1e-2f),
                    "Hips drops by 2.5u in crouch");
                Assert.That(Mathf.Abs((crouchLeg.y - standLeg.y) - (-2.5f)), Is.LessThan(0.15f),
                    "Legs drop with Hips (not pinned and not doubled)");
                Vector3 hipAxis = (bones[9].position - bones[12].position).normalized;
                float yawDeg = Mathf.Rad2Deg * Mathf.Atan2(Mathf.Abs(hipAxis.z), Mathf.Abs(hipAxis.x));
                Assert.That(yawDeg, Is.InRange(30f, 40f), $"Pelvis under Hips still yaws independently (~35 deg, got {yawDeg:F1})");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void BindDetachedBodyBranchesIgnoresDecoyWeaponOrClothRootsAtCog()
        {
            // Test both FFX scale (alignScale=1) and metre-scale glTF (alignScale=10, shownScale=0.1) so colocTol
            // scaling is verified alongside decoy-sibling rejection.
            foreach (float alignScale in new[] { 1f, 10f })
            {
                float shownScale = 1f / alignScale;
                var (inst, node, baseBones, baseNames, gameMap) = BuildSplitPelvisPair(includeGamePelvis: false, shownScale: shownScale);
                var batch = new PoseBatch();
                try
                {
                    // Add two decoy roots directly under COG (bone 1) co-located with Hips (0,0,0 local under COG):
                    // a weapon root and a cloth root with children.
                    var weaponRoot = new GameObject("DecoyWeaponRoot").transform;
                    weaponRoot.SetParent(baseBones[1], false);
                    weaponRoot.localPosition = Vector3.zero;
                    weaponRoot.localRotation = Quaternion.identity;
                    var weaponTip = new GameObject("DecoyWeaponTip").transform;
                    weaponTip.SetParent(weaponRoot, false);
                    weaponTip.localPosition = new Vector3(0f, 0f, -2f * shownScale);

                    var clothRoot = new GameObject("DecoyClothRoot").transform;
                    clothRoot.SetParent(baseBones[1], false);
                    clothRoot.localPosition = Vector3.zero;
                    clothRoot.localRotation = Quaternion.identity;

                    var allBones = new Transform[baseBones.Length + 3];
                    Array.Copy(baseBones, allBones, baseBones.Length);
                    int weaponIdx = baseBones.Length;
                    int tipIdx = baseBones.Length + 1;
                    int clothIdx = baseBones.Length + 2;
                    allBones[weaponIdx] = weaponRoot;
                    allBones[tipIdx] = weaponTip;
                    allBones[clothIdx] = clothRoot;
                    inst.Root.GetComponent<SkinnedMeshRenderer>().bones = allBones;

                    var shownNames = new string?[allBones.Length];
                    Array.Copy(baseNames, shownNames, baseNames.Length);

                    var driver = new StateView3D.BoneDriver(inst);
                    var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                        inst.Root.transform.localRotation, alignScale, Vector3.zero, HipsScaling.LegLength);

                    // Decoy roots must NEVER be bound by BindDetachedBodyBranches (no Slot, no PositionFromGame).
                    Assert.That(rig.Bones[weaponIdx].Slot, Is.EqualTo(-1), $"alignScale={alignScale}: decoy weapon root must stay unbound");
                    Assert.That(rig.Bones[weaponIdx].PositionFromGame, Is.EqualTo(0), $"alignScale={alignScale}: decoy weapon root must not get PositionFromGame");
                    Assert.That(rig.Bones[clothIdx].Slot, Is.EqualTo(-1), $"alignScale={alignScale}: decoy cloth root must stay unbound");
                    Assert.That(rig.Bones[clothIdx].PositionFromGame, Is.EqualTo(0), $"alignScale={alignScale}: decoy cloth root must not get PositionFromGame");
                    // COG itself must stay unbound because PelvisHelper (bone 13) is on the leg branch.
                    Assert.That(rig.Bones[1].Slot, Is.EqualTo(-1), $"alignScale={alignScale}: COG must stay unbound when sibling root exists");
                    Assert.That(rig.Bones[13].PositionFromGame, Is.EqualTo(1), $"alignScale={alignScale}: leg branch root (bone 13) must be bound");

                    driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                    driver.RetargetAlways = true;

                    float restHipToLeg = Vector3.Distance(allBones[2].position, allBones[16].position);
                    var crouch = SplitPelvisActorPose(new Vector3(-0.3f, 2.5f, 1.5f), Quaternion.Euler(25f, 30f, 0f), Quaternion.identity);

                    batch.BeginFrame();
                    batch.Enqueue(driver, crouch, null, 1, 1f, null, retarget: true);
                    batch.Execute();

                    Assert.That(Mathf.Abs(Vector3.Distance(allBones[2].position, allBones[16].position) - restHipToLeg), Is.LessThan(1e-3f),
                        $"alignScale={alignScale}: LeftUpperLeg stays anchored to Hips");
                    Assert.That(Mathf.Abs(Vector3.Distance(allBones[2].position, allBones[19].position) - restHipToLeg), Is.LessThan(1e-3f),
                        $"alignScale={alignScale}: RightUpperLeg stays anchored to Hips");
                }
                finally { batch.Dispose(); Object.DestroyImmediate(node); }
            }
        }
    }
}
