using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B17 (character-pose): where and how large a character's model is put, and the host memory watch.</summary>
    public class CharacterPoseTests
    {
        /// <summary>A root matrix as the game writes it: the rotation x 0.001 x <paramref name="size"/>, then the position.</summary>
        private static float[] Root(Quaternion rotation, float size, Vector3 position)
        {
            var m = Matrix4x4.Rotate(rotation);
            var world = new float[16];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    world[4 * r + c] = m[c, r] * .001f * size;
            world[12] = position.x; world[13] = position.y; world[14] = position.z; world[15] = 1;
            return world;
        }

        [Test]
        public void AnOrdinaryCharactersRootHasNoExtraSize()
        {
            var size = StateView3D.RootScale(Root(Quaternion.Euler(10, 70, -25), 1, new Vector3(3, 0, -40)));
            Assert.That(Vector3.Distance(size, Vector3.one), Is.LessThan(1e-4f));
        }

        [Test]
        public void AnAeonsRootKeepsTheSizeTheGameGivesIt()
        {
            // Valefor in battle (2026-12-04, kami00_a): each row of his root matrix x 1000 is 4 long
            var size = StateView3D.RootScale(Root(Quaternion.Euler(0, 135, 0), 4, new Vector3(-23.5f, -37, -35)));
            Assert.That(Vector3.Distance(size, 4 * Vector3.one), Is.LessThan(1e-3f));
        }

        [Test]
        public void TheRotationStaysUnscaledSoTheSizeIsAppliedOnce()
        {
            var plain = GameStateView.FieldTransform(Root(Quaternion.Euler(0, 135, 0), 1, Vector3.zero));
            var large = GameStateView.FieldTransform(Root(Quaternion.Euler(0, 135, 0), 4, Vector3.zero));
            Assert.That(Quaternion.Angle(plain.Rotation, large.Rotation), Is.LessThan(1e-2f));
        }

        [Test]
        public void AParkedObjectsZeroMatrixIsNotASizeOfZero()
        {
            var world = new float[16];
            Assert.That(GameStateView.ZeroSize(world), Is.True);
            Assert.That(StateView3D.RootScale(world), Is.EqualTo(Vector3.one));
        }

        [Test]
        public void EachAxisKeepsItsOwnSize()
        {
            var world = Root(Quaternion.identity, 1, Vector3.zero);
            for (int c = 0; c < 3; c++) world[4 + c] *= 2;
            Assert.That(Vector3.Distance(StateView3D.RootScale(world), new Vector3(1, 2, 1)), Is.LessThan(1e-4f));
        }

        [Test]
        public void ATurnedRootsAxesKeepTheirOwnSizes()
        {
            // rows are the axes: measuring columns instead would mix the three sizes of a turned root
            var world = Root(Quaternion.Euler(20, 50, -35), 1, new Vector3(7, 1, -2));
            var sizes = new Vector3(1.5f, 4, .5f);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    world[4 * r + c] *= sizes[r];
            Assert.That(Vector3.Distance(StateView3D.RootScale(world), sizes), Is.LessThan(1e-3f));
            float column = 1000 * Mathf.Sqrt(world[0] * world[0] + world[4] * world[4] + world[8] * world[8]);
            Assert.That(Mathf.Abs(column - sizes.x), Is.GreaterThan(.1f), "the case tells rows from columns");
        }

        private const string Memory = "{\"heap_blocks\":116854,\"heap_largest\":12582912,\"heap_size\":536870912,\"heap_used\":USED,"
            + "\"largest_gap\":2684354560,\"mapped\":1394536448,\"overlays\":0,\"regions\":53,\"virtual_allocs\":12}";

        [TestCase(401818419L, 0)]  // 75%
        [TestCase(461708985L, 1)]  // 86%
        [TestCase(531502203L, 2)]  // 99%
        public void TheHostMemoryWatchWarnsAsTheHeapFills(long used, int level)
        {
            var reading = HostMemoryWatch.Parse(Memory.Replace("USED", used.ToString()));
            Assert.That(reading, Is.Not.Null);
            Assert.That(reading.heap_size, Is.EqualTo(536870912L));
            Assert.That(reading.largest_gap, Is.EqualTo(2684354560L));
            Assert.That(HostMemoryWatch.Level(reading), Is.EqualTo(level));
            Assert.That(HostMemoryWatch.Describe(reading), Does.Contain("of 512 MB"));
        }

        [TestCase("")]
        [TestCase("{}")]
        [TestCase("not json")]
        public void NoReadingBeforeTheGameRuns(string json) => Assert.That(HostMemoryWatch.Parse(json), Is.Null);

        /// <summary>Row-major 4x4 as the game's element matrix (<see cref="StateView3D"/>'s <c>RowMajor</c>).</summary>
        private static float[] GameElement(Vector3 position, Quaternion rotation)
        {
            // RowMajor maps row-major game matrix into Unity space via Gd.Space.Matrix (negate Z);
            // build a pure translation + rotation matrix in game space directly.
            var m = Matrix4x4.TRS(position, rotation, Vector3.one);
            return new[]
            {
                m.m00, m.m10, m.m20, 0f,
                m.m01, m.m11, m.m21, 0f,
                m.m02, m.m12, m.m22, 0f,
                m.m03, m.m13, m.m23, 1f
            };
        }

        private static Actor RigidWeaponActor(float[] elementMatrix)
        {
            var actor = new Actor
            {
                Slot = 4,
                Id = 0x4001,
                Kind = 4,
                Model = "w001",
                Drawn = true,
                Alpha = 1f,
                World = Root(Quaternion.identity, 1f, Vector3.zero),
                Models = new List<ActorModel>
                {
                    new ActorModel { Base = 1, Skinned = false },
                    new ActorModel { Base = 2, Skinned = false }
                },
                Bones = new List<Bone>
                {
                    new Bone { Matrix = GameElement(Vector3.zero, Quaternion.identity) },
                    new Bone { Matrix = elementMatrix },
                    new Bone { Matrix = elementMatrix }
                }
            };
            return actor;
        }

        [Test]
        public void RigidChildPrimitiveInheritsParentTransformOnceNotTwice()
        {
            // Lane B46 (sword-tassels): glTFast attaches primitive 0 of a multi-primitive mesh to the
            // glTF node and primitive 1 (Brotherhood's cloth tassels on w001) as a child GameObject
            // under it. BoneDriver must drive only primitive 0 so primitive 1 is not transformed twice.
            var rootGo = new GameObject("w001");
            var mesh = new Mesh();
            try
            {
                var holder = new GameObject("MeshNode1");
                holder.transform.SetParent(rootGo.transform, false);
                var prim0 = new GameObject("MeshNodeShape1");
                prim0.transform.SetParent(holder.transform, false);
                var r0 = prim0.AddComponent<MeshRenderer>();
                var prim1 = new GameObject("MeshNodeShape1_prim1");
                prim1.transform.SetParent(prim0.transform, false);
                var r1 = prim1.AddComponent<MeshRenderer>();

                var inst = new ClassicLibrary.Instance(rootGo);
                var meta = default(MeshExtras);
                inst.Parts.Add(new ClassicLibrary.Part(r0, mesh, meta, 11, 0));
                inst.Parts.Add(new ClassicLibrary.Part(r1, mesh, meta, 11, 1));

                var driver = new StateView3D.BoneDriver(inst);
                var poseA = RigidWeaponActor(GameElement(new Vector3(6f, 10f, -3f), Quaternion.Euler(25f, 70f, -15f)));
                var poseB = RigidWeaponActor(GameElement(new Vector3(-4f, 14f, 8f), Quaternion.Euler(-40f, 130f, 30f)));

                // Initial pose: both primitives share the exact same world transform; child stays local identity.
                int posed = driver.Tick(poseA, null, 1, 1f);
                Assert.That(posed, Is.EqualTo(1));
                Assert.That(Vector3.Distance(prim1.transform.position, prim0.transform.position), Is.LessThan(1e-4f));
                Assert.That(Quaternion.Angle(prim1.transform.rotation, prim0.transform.rotation), Is.LessThan(1e-3f));
                Assert.That(prim1.transform.localPosition.magnitude, Is.LessThan(1e-5f));
                Assert.That(Quaternion.Angle(prim1.transform.localRotation, Quaternion.identity), Is.LessThan(1e-3f));

                // Blended update: both primitives move together to the midpoint.
                driver.Tick(poseB, poseA, 2, 0.5f);
                Assert.That(Vector3.Distance(prim1.transform.position, prim0.transform.position), Is.LessThan(1e-4f));
                Assert.That(Quaternion.Angle(prim1.transform.rotation, prim0.transform.rotation), Is.LessThan(1e-3f));

                // Cut (prev == null): both snap directly to poseB with no stale blend.
                var beforeCut = prim0.transform.position;
                driver.Tick(poseB, null, 3, 1f);
                Assert.That(Vector3.Distance(prim0.transform.position, beforeCut), Is.GreaterThan(1f));
                Assert.That(Vector3.Distance(prim1.transform.position, prim0.transform.position), Is.LessThan(1e-4f));
                Assert.That(Quaternion.Angle(prim1.transform.rotation, prim0.transform.rotation), Is.LessThan(1e-3f));
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void RigidSiblingPrimitiveIsStillDrivenDirectly()
        {
            // If an extra primitive (Number > 0) is not parented under a driven primary primitive,
            // it must still be driven directly so non-child layouts stay posed.
            var rootGo = new GameObject("rigid-sibling");
            var mesh = new Mesh();
            try
            {
                var holder = new GameObject("MeshNode0");
                holder.transform.SetParent(rootGo.transform, false);
                var prim0 = new GameObject("Prim0");
                prim0.transform.SetParent(holder.transform, false);
                var r0 = prim0.AddComponent<MeshRenderer>();
                var prim1 = new GameObject("Prim1");
                prim1.transform.SetParent(holder.transform, false);
                var r1 = prim1.AddComponent<MeshRenderer>();

                var inst = new ClassicLibrary.Instance(rootGo);
                var meta = default(MeshExtras);
                inst.Parts.Add(new ClassicLibrary.Part(r0, mesh, meta, 10, 0));
                inst.Parts.Add(new ClassicLibrary.Part(r1, mesh, meta, 10, 1));

                var driven = StateView3D.BoneDriver.BuildRigid(rootGo.transform, inst.Parts);
                Assert.That(driven.Length, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
                Object.DestroyImmediate(mesh);
            }
        }

        private static (ClassicLibrary.Instance Inst, Transform[] Bones) SkinnedChain(string name)
        {
            var rootGo = new GameObject(name);
            var mesh = new Mesh();
            var b0 = new GameObject("SkeletonNode_0").transform;
            b0.SetParent(rootGo.transform, false);
            b0.localPosition = new Vector3(0f, 1f, 0f);
            var b1 = new GameObject("SkeletonNode_1").transform;
            b1.SetParent(b0, false);
            b1.localPosition = new Vector3(0.5f, 0.25f, -0.5f);
            var b2 = new GameObject("SkeletonNode_2").transform;
            b2.SetParent(b1, false);
            b2.localPosition = new Vector3(-0.25f, 0.75f, 0.25f);
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { b0, b1, b2 };
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, mesh, default, 0, 0));
            return (inst, new[] { b0, b1, b2 });
        }

        private static Actor SkinnedActor(float[] m0, float[] m1, float[] m2, bool extraBone = false)
        {
            var bones = new List<Bone>
            {
                new Bone { Matrix = m0 },
                new Bone { Matrix = m1 },
                new Bone { Matrix = m2 },
            };
            if (extraBone) bones.Add(new Bone { Matrix = GameElement(Vector3.zero, Quaternion.identity) });
            return new Actor
            {
                Slot = 1,
                Id = 0x0001,
                Kind = 0,
                Model = "c001",
                Drawn = true,
                Alpha = 1f,
                World = Root(Quaternion.identity, 1f, Vector3.zero),
                Bones = bones,
            };
        }

        private static void AssertSameBones(Transform[] actual, Transform[] expected, string label)
        {
            for (int i = 0; i < actual.Length; i++)
            {
                Assert.That(Vector3.Distance(actual[i].localPosition, expected[i].localPosition), Is.LessThan(1e-5f), $"{label} bone {i} pos");
                Assert.That(Quaternion.Angle(actual[i].localRotation, expected[i].localRotation), Is.LessThan(1e-3f), $"{label} bone {i} rot");
                Assert.That(Vector3.Distance(actual[i].localScale, expected[i].localScale), Is.LessThan(1e-5f), $"{label} bone {i} scale");
            }
        }

        [Test]
        public void BoneDriverReusesPastOnlyForSameActorOneDecodeLaterAndMatchesRecompute()
        {
            // Lane B71: BoneDriver swaps _present into _past only when blend is true, the driver has decoded before,
            // decoded == _decoded + 1, and prev is the exact Actor instance _present was computed from. Otherwise it
            // recomputes both, and every case must match a driver that never reuses (invalidated before each Tick).
            var (inst, bones) = SkinnedChain("reuse-actual");
            var (refInst, refBones) = SkinnedChain("reuse-ref");
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var reference = new StateView3D.BoneDriver(refInst);
                var id = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

                var a1 = SkinnedActor(
                    GameElement(new Vector3(1f, 2f, 3f), Quaternion.Euler(15f, 30f, -10f)),
                    GameElement(new Vector3(2f, 4f, 1f), Quaternion.Euler(-20f, 60f, 25f)),
                    id); // unposed (Solid == false)
                var a2 = SkinnedActor(
                    GameElement(new Vector3(3f, 2.5f, 2f), Quaternion.Euler(35f, 50f, 5f)),
                    GameElement(new Vector3(4f, 5f, -1f), Quaternion.Euler(-5f, 95f, 40f)),
                    GameElement(new Vector3(4.5f, 6f, 0f), Quaternion.Euler(10f, 120f, -15f)));
                var a3 = SkinnedActor(
                    GameElement(new Vector3(-1f, 3f, 5f), Quaternion.Euler(-30f, 15f, 45f)),
                    GameElement(new Vector3(0f, 6f, 4f), Quaternion.Euler(25f, -45f, 10f)),
                    id);
                var otherPrev = SkinnedActor(
                    GameElement(new Vector3(9f, -2f, 7f), Quaternion.Euler(70f, -25f, 15f)),
                    GameElement(new Vector3(8f, 1f, 6f), Quaternion.Euler(-50f, 10f, -35f)),
                    GameElement(new Vector3(7f, 2f, 5f), Quaternion.Euler(5f, 40f, 60f)));
                var a4Extra = SkinnedActor(
                    GameElement(new Vector3(2f, 1f, -3f), Quaternion.Euler(5f, 10f, 15f)),
                    GameElement(new Vector3(3f, 2f, -2f), Quaternion.Euler(15f, 20f, 25f)),
                    GameElement(new Vector3(4f, 3f, -1f), Quaternion.Euler(25f, 30f, 35f)),
                    extraBone: true);

                void Step(Actor cur, Actor prev, long decoded, float alpha, bool expectReuse, string label, StateView3D.BodyOverride over = null)
                {
                    driver.Tick(cur, prev, decoded, alpha, over);
                    reference.Invalidate();
                    reference.Tick(cur, prev, decoded, alpha, over);
                    Assert.That(driver.LastReusedPast, Is.EqualTo(expectReuse), $"{label}: reuse flag");
                    AssertSameBones(bones, refBones, label);
                }

                // 1. First decode: no prior pose to reuse.
                Step(a1, null, 1, 1f, false, "first decode");
                // 2. Same actor one decode later (including unposed bone 2 from a1 becoming _past): must reuse and match.
                Step(a2, a1, 2, 0.35f, true, "consecutive same prev");
                // 3. Same decode again (interpolating between updates): keeps prior LastReusedPast and matches.
                Step(a2, a1, 2, 0.75f, true, "same decode re-interpolate");
                // 4. Different Actor reference on decoded + 1 (e.g. skipped native update decoded into a spare): must recompute.
                Step(a3, otherPrev, 3, 0.4f, false, "different prev instance");
                // 5. Skipped decode (decoded == _decoded + 2, e.g. culled/hidden for an update): must NOT reuse even with same ref.
                Step(a2, a3, 5, 0.5f, false, "skipped decode");
                // 6. Consecutive after skipped decode with same prev: reuses again.
                Step(a3, a2, 6, 0.25f, true, "consecutive after skip");
                // 7. Cut (prev == null): no reuse.
                Step(a1, null, 7, 1f, false, "cut prev null");
                // 8. Bone count change (blend false): no reuse; next matching count reuses.
                Step(a4Extra, a1, 8, 0.5f, false, "bone count mismatch");
                Step(a4Extra, a4Extra, 9, 0.5f, true, "matching extra bone count");
                // 9. Direct BodyOverride still updates _present from game pose without corrupting next decode's reuse.
                var direct = new StateView3D.BodyOverride { Direct = true };
                driver.Tick(a1, a4Extra, 10, 0.5f, direct);
                reference.Invalidate();
                reference.Tick(a1, a4Extra, 10, 0.5f, direct);
                Assert.That(driver.LastReusedPast, Is.False, "direct override mismatch bone count");
                Step(a2, a1, 11, 0.6f, true, "consecutive after direct override");
                // 10. Invalidate (pooled actor): _decoded = -1 prevents reuse on next Tick.
                driver.Invalidate();
                Step(a3, a2, 12, 0.5f, false, "after invalidate");
            }
            finally
            {
                Object.DestroyImmediate(inst.Root);
                Object.DestroyImmediate(inst.Parts[0].Mesh);
                Object.DestroyImmediate(refInst.Root);
                Object.DestroyImmediate(refInst.Parts[0].Mesh);
            }
        }

        private static float[] GameElementScaled(Vector3 position, Quaternion rotation, Vector3 scale, float shearXY = 0f)
        {
            var m = Matrix4x4.TRS(position, rotation, scale);
            m.m01 += shearXY;
            return new[]
            {
                m.m00, m.m10, m.m20, 0f,
                m.m01, m.m11, m.m21, 0f,
                m.m02, m.m12, m.m22, 0f,
                m.m03, m.m13, m.m23, 1f
            };
        }

        private static (ClassicLibrary.Instance Inst, Transform[] Bones) RichSkeleton(string name)
        {
            // 7-bone tree with branching, non-uniform rest, unnumbered intermediate node (Element == -1), and deep children.
            var rootGo = new GameObject(name);
            var mesh = new Mesh();
            var b0 = new GameObject("SkeletonNode_0").transform;
            b0.SetParent(rootGo.transform, false);
            b0.localPosition = new Vector3(0f, 1.2f, 0f);
            b0.localRotation = Quaternion.Euler(5f, -10f, 3f);

            var helper = new GameObject("HelperPivot").transform; // Element == -1
            helper.SetParent(b0, false);
            helper.localPosition = new Vector3(0.2f, 0.4f, -0.1f);
            helper.localRotation = Quaternion.Euler(0f, 15f, 0f);

            var b1 = new GameObject("SkeletonNode_1").transform;
            b1.SetParent(helper, false);
            b1.localPosition = new Vector3(0.5f, 0.3f, -0.4f);

            var b2 = new GameObject("SkeletonNode_2").transform;
            b2.SetParent(b1, false);
            b2.localPosition = new Vector3(-0.3f, 0.6f, 0.2f);
            b2.localScale = new Vector3(1.1f, 0.9f, 1.05f);

            var b3 = new GameObject("SkeletonNode_3").transform;
            b3.SetParent(b0, false);
            b3.localPosition = new Vector3(-0.6f, 0.2f, 0.5f);

            var b4 = new GameObject("SkeletonNode_4").transform;
            b4.SetParent(b3, false);
            b4.localPosition = new Vector3(0.1f, -0.5f, 0.3f);

            var b5 = new GameObject("SkeletonNode_99").transform; // out-of-range element
            b5.SetParent(b4, false);
            b5.localPosition = new Vector3(0.15f, 0.25f, -0.2f);

            var bones = new[] { b0, helper, b1, b2, b3, b4, b5 };
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, mesh, default, 0, 0));
            return (inst, bones);
        }

        private static Actor RichActor(ushort slot, float[] e0, float[] e1, float[] e2, float[] e3, float[] e4, bool extra = false)
        {
            var bones = new List<Bone>
            {
                new Bone { Matrix = e0 },
                new Bone { Matrix = e1 },
                new Bone { Matrix = e2 },
                new Bone { Matrix = e3 },
                new Bone { Matrix = e4 },
            };
            if (extra) bones.Add(new Bone { Matrix = GameElement(Vector3.zero, Quaternion.identity) });
            return new Actor
            {
                Slot = slot,
                Id = (ushort)(0x0100 + slot),
                Kind = 0,
                Model = "c001",
                Drawn = true,
                Alpha = 1f,
                World = Root(Quaternion.identity, 1f, Vector3.zero),
                Bones = bones,
            };
        }

        [Test]
        public void BurstPoseBatchMatchesCSharpBoneDriverAcrossRecordedAndEdgeCasePoses()
        {
            // Lane B77: verify PoseBatch (ComputeLocalsJob + ApplyBonesJob under Burst) matches StateView3D.BoneDriver's
            // C# path within float rounding across multiple characters, reflections, shear, hidden zero-matrix bones
            // with children, unposed identity bones, reuse, cuts, overrides (Direct and mix), and roster changes.
            var (jobInstA, jobBonesA) = RichSkeleton("job-A");
            var (refInstA, refBonesA) = RichSkeleton("ref-A");
            var (jobInstB, jobBonesB) = RichSkeleton("job-B");
            var (refInstB, refBonesB) = RichSkeleton("ref-B");
            var batch = new PoseBatch();
            try
            {
                var jobA = new StateView3D.BoneDriver(jobInstA);
                var refA = new StateView3D.BoneDriver(refInstA);
                var jobB = new StateView3D.BoneDriver(jobInstB);
                var refB = new StateView3D.BoneDriver(refInstB);

                var id = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
                var zeroAt = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2.5f, -1.5f, 3.0f, 1 };

                // Frame 1: normal + reflected (negative scale) + slight shear + zero hidden bone with child + identity bone
                var a1 = RichActor(1,
                    GameElementScaled(new Vector3(1.2f, 2.4f, -0.8f), Quaternion.Euler(20f, 45f, -15f), new Vector3(1f, 1f, 1f)),
                    GameElementScaled(new Vector3(2.1f, 3.8f, 0.5f), Quaternion.Euler(-35f, 110f, 25f), new Vector3(-1f, 1f, 1f), shearXY: 0.03f),
                    GameElementScaled(new Vector3(2.8f, 4.9f, 1.1f), Quaternion.Euler(50f, -70f, 40f), new Vector3(1.2f, 0.85f, 1.1f)),
                    zeroAt, // hidden bone: shrinks to HiddenScale with child e4 under it
                    GameElementScaled(new Vector3(2.6f, -1.2f, 3.1f), Quaternion.Euler(10f, 20f, 30f), Vector3.one));

                var b1 = RichActor(2,
                    GameElementScaled(new Vector3(-3f, 1f, 4f), Quaternion.Euler(-15f, 175f, 10f), new Vector3(2f, 2f, 2f)),
                    id, // unposed identity
                    GameElementScaled(new Vector3(-2.5f, 2.5f, 3.8f), Quaternion.Euler(85f, -30f, -60f), Vector3.one),
                    GameElementScaled(new Vector3(-3.4f, 0.7f, 4.2f), Quaternion.Euler(5f, 12f, 18f), new Vector3(-1f, -1f, -1f)),
                    id);

                // Frame 2: moved poses, some bones switching between posed/unposed/hidden
                var a2 = RichActor(1,
                    GameElementScaled(new Vector3(1.5f, 2.6f, -0.4f), Quaternion.Euler(30f, 65f, -5f), Vector3.one),
                    GameElementScaled(new Vector3(2.4f, 4.0f, 0.9f), Quaternion.Euler(-15f, 130f, 10f), new Vector3(1f, 1f, 1f)),
                    id, // became unposed -> must return to rest
                    GameElementScaled(new Vector3(0.4f, 1.8f, 0.7f), Quaternion.Euler(-45f, 30f, 15f), Vector3.one),
                    GameElementScaled(new Vector3(0.6f, 1.1f, 1.2f), Quaternion.Euler(25f, -50f, 60f), new Vector3(0.7f, 1.3f, 0.9f)));

                var b2 = RichActor(2,
                    GameElementScaled(new Vector3(-2.6f, 1.4f, 3.7f), Quaternion.Euler(15f, -165f, -12f), new Vector3(2f, 2f, 2f)),
                    GameElementScaled(new Vector3(-2.0f, 2.0f, 3.5f), Quaternion.Euler(40f, 80f, -20f), Vector3.one),
                    zeroAt,
                    GameElementScaled(new Vector3(-3.0f, 1.0f, 4.0f), Quaternion.Euler(-20f, 45f, 70f), Vector3.one),
                    GameElementScaled(new Vector3(-2.9f, 0.4f, 4.3f), Quaternion.Euler(0f, 90f, 0f), Vector3.one));

                var a3 = RichActor(1,
                    GameElementScaled(new Vector3(-1f, 3f, 2f), Quaternion.Euler(-40f, 15f, 35f), Vector3.one),
                    GameElementScaled(new Vector3(-0.5f, 4.2f, 2.4f), Quaternion.Euler(12f, -80f, 5f), Vector3.one),
                    GameElementScaled(new Vector3(0.1f, 5.0f, 2.9f), Quaternion.Euler(65f, 15f, -45f), Vector3.one),
                    GameElementScaled(new Vector3(-1.4f, 2.5f, 2.1f), Quaternion.Euler(30f, 60f, 90f), Vector3.one),
                    GameElementScaled(new Vector3(-1.2f, 1.9f, 2.6f), Quaternion.Euler(-10f, -20f, -30f), Vector3.one),
                    extra: true);

                void AssertClose(Transform[] actual, Transform[] expected, string label)
                {
                    for (int i = 0; i < actual.Length; i++)
                    {
                        float posTol = 1e-4f * Mathf.Max(1f, expected[i].localPosition.magnitude);
                        float scaleTol = 1e-4f * Mathf.Max(1f, expected[i].localScale.magnitude);
                        Assert.That(Vector3.Distance(actual[i].localPosition, expected[i].localPosition), Is.LessThan(posTol),
                            $"{label} bone {i} localPos act={actual[i].localPosition:F6} exp={expected[i].localPosition:F6}");
                        Assert.That(Quaternion.Angle(actual[i].localRotation, expected[i].localRotation), Is.LessThan(1e-2f),
                            $"{label} bone {i} localRot act={actual[i].localRotation:F6} exp={expected[i].localRotation:F6}");
                        Assert.That(Vector3.Distance(actual[i].localScale, expected[i].localScale), Is.LessThan(scaleTol),
                            $"{label} bone {i} localScale act={actual[i].localScale:F6} exp={expected[i].localScale:F6}");
                        float worldPosTol = 1e-4f * Mathf.Max(1f, expected[i].position.magnitude);
                        Assert.That(Vector3.Distance(actual[i].position, expected[i].position), Is.LessThan(worldPosTol),
                            $"{label} bone {i} worldPos act={actual[i].position:F6} exp={expected[i].position:F6}");
                        var ls = expected[i].lossyScale;
                        if (Mathf.Abs(ls.x * ls.y * ls.z) > 1e-6f)
                            Assert.That(Quaternion.Angle(actual[i].rotation, expected[i].rotation), Is.LessThan(1e-2f),
                                $"{label} bone {i} worldRot act={actual[i].rotation:F6} exp={expected[i].rotation:F6}");
                    }
                }

                void StepBoth(
                    Actor curA, Actor prevA, StateView3D.BodyOverride overA,
                    Actor curB, Actor prevB, StateView3D.BodyOverride overB,
                    long decoded, float alpha, string label)
                {
                    batch.BeginFrame();
                    if (curA != null) batch.Enqueue(jobA, curA, prevA, decoded, alpha, overA);
                    if (curB != null) batch.Enqueue(jobB, curB, prevB, decoded, alpha, overB);
                    int jobPosed = batch.Execute();

                    int refPosed = 0;
                    if (curA != null) refPosed += refA.Tick(curA, prevA, decoded, alpha, overA);
                    if (curB != null) refPosed += refB.Tick(curB, prevB, decoded, alpha, overB);

                    Assert.That(jobPosed, Is.EqualTo(refPosed), $"{label}: posed count");
                    if (curA != null)
                    {
                        Assert.That(jobA.LastReusedPast, Is.EqualTo(refA.LastReusedPast), $"{label}: A reuse");
                        AssertClose(jobBonesA, refBonesA, $"{label} A");
                    }
                    if (curB != null)
                    {
                        Assert.That(jobB.LastReusedPast, Is.EqualTo(refB.LastReusedPast), $"{label}: B reuse");
                        AssertClose(jobBonesB, refBonesB, $"{label} B");
                    }
                }

                // 1. Initial decode (both actors, no prev).
                StepBoth(a1, null, null, b1, null, null, 1, 1f, "init");
                // 2. Consecutive decode (past reused) at multiple alphas.
                StepBoth(a2, a1, null, b2, b1, null, 2, 0.25f, "blend-0.25");
                StepBoth(a2, a1, null, b2, b1, null, 2, 0.75f, "blend-0.75");
                StepBoth(a2, a1, null, b2, b1, null, 2, 1.0f, "blend-1.0");
                // 3. Mix BodyOverride on A (including unposed bone 2 and helper node).
                var mixOver = new StateView3D.BodyOverride
                {
                    Weight = 0.4f,
                    Position = new Vector3[7],
                    Rotation = new Quaternion[7],
                    Scale = new Vector3[7],
                };
                for (int i = 0; i < 7; i++)
                {
                    mixOver.Position[i] = new Vector3(0.1f * i, -0.2f * i, 0.3f);
                    mixOver.Rotation[i] = Quaternion.Euler(10f * i, -15f * i, 5f * i);
                    mixOver.Scale[i] = new Vector3(1f + 0.05f * i, 1f, 0.95f);
                }
                StepBoth(a1, a2, mixOver, b1, b2, null, 3, 0.6f, "mix-override");
                // 4. Direct BodyOverride on A: transforms must remain where caller left them, while Locals still updates Present().
                var directOver = new StateView3D.BodyOverride { Direct = true };
                var frozenPos = jobBonesA[0].localPosition = refBonesA[0].localPosition = new Vector3(9f, 8f, 7f);
                StepBoth(a2, a1, directOver, b2, b1, null, 4, 0.5f, "direct-override");
                Assert.That(Vector3.Distance(jobBonesA[0].localPosition, frozenPos), Is.LessThan(1e-6f), "direct leaves transform untouched");
                var jp = new Vector3[7]; var jr = new Quaternion[7]; var js = new Vector3[7];
                var rp = new Vector3[7]; var rr = new Quaternion[7]; var rs = new Vector3[7];
                jobA.Present(jp, jr, js);
                refA.Present(rp, rr, rs);
                for (int i = 0; i < 7; i++)
                {
                    Assert.That(Vector3.Distance(jp[i], rp[i]), Is.LessThan(1e-4f), $"Present pos {i}");
                    Assert.That(Quaternion.Angle(jr[i], rr[i]), Is.LessThan(1e-2f), $"Present rot {i}");
                    Assert.That(Vector3.Distance(js[i], rs[i]), Is.LessThan(1e-4f), $"Present scale {i}");
                }
                // 5. After Direct override ends, consecutive decode still reuses past and updates transforms.
                StepBoth(a1, a2, null, b1, b2, null, 5, 0.4f, "after-direct");
                // 6. Roster shrink (B hidden for a frame) then re-added after a skipped decode.
                StepBoth(a2, a1, null, null, null, null, 6, 0.5f, "roster-shrink");
                StepBoth(a3, a2, null, b2, b1, null, 7, 0.3f, "roster-grow-and-bone-count-change");
                // 7. Invalidate (pool) and cut.
                jobA.Invalidate(); refA.Invalidate();
                StepBoth(a1, null, null, b1, null, null, 8, 1f, "after-invalidate-cut");
            }
            finally
            {
                batch.Dispose();
                Object.DestroyImmediate(jobInstA.Root); Object.DestroyImmediate(jobInstA.Parts[0].Mesh);
                Object.DestroyImmediate(refInstA.Root); Object.DestroyImmediate(refInstA.Parts[0].Mesh);
                Object.DestroyImmediate(jobInstB.Root); Object.DestroyImmediate(jobInstB.Parts[0].Mesh);
                Object.DestroyImmediate(refInstB.Root); Object.DestroyImmediate(refInstB.Parts[0].Mesh);
            }
        }

        private static float[] SceneObjectWorld(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var m = Matrix4x4.TRS(position, rotation, scale);
            // Reverse ObjectMatrix packing: col0=(m[3],m[7],m[11]), col1=(m[0],m[1],m[2]), col2=(m[4],m[5],m[6]), col3=(m[8],m[9],m[10]) in game space
            // (apply Space.Matrix = Mirror*M*Mirror first so ObjectMatrix recovers m).
            var g = FFXU.Gd.Space.Matrix(m);
            var c0 = g.GetColumn(0); var c1 = g.GetColumn(1); var c2 = g.GetColumn(2); var c3 = g.GetColumn(3);
            return new[]
            {
                c1.x, c1.y, c1.z, c0.x,
                c2.x, c2.y, c2.z, c0.y,
                c3.x, c3.y, c3.z, c0.z,
            };
        }

        private static SceneObject MakeSceneObject(uint id, float[] world, bool drawn = true, bool dobj = false, float morph = 0f, float morphV = 0f) =>
            new SceneObject
            {
                Id = id,
                Dobj = dobj,
                Morph = morph,
                MorphV = morphV,
                Meshes = new List<SceneMesh> { new SceneMesh { World = world, Drawn = drawn } },
            };

        [Test]
        public void MapObjectSkipNeverSkipsMovedPartAndPreservesInterpolationAndCuts()
        {
            // Lane B77: a map object part skipped by MapObjectEntry is never one that moved, is still interpolating,
            // just stopped after interpolating, changed visibility, or sits under a driven parent.
            var mapRoot = new GameObject("map-root");
            mapRoot.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
            var mesh = new Mesh();
            try
            {
                var holder = new GameObject("holder").transform;
                holder.SetParent(mapRoot.transform, false);
                var partGo = new GameObject("part");
                partGo.transform.SetParent(holder, false);
                var renderer = partGo.AddComponent<MeshRenderer>();

                var childGo = new GameObject("child-part");
                childGo.transform.SetParent(partGo.transform, false);
                var childRenderer = childGo.AddComponent<MeshRenderer>();

                var part = new ClassicLibrary.Part(renderer, mesh, default, 0, 0);
                var childPart = new ClassicLibrary.Part(childRenderer, mesh, default, 1, 0);
                var driven = new HashSet<Transform> { partGo.transform, childGo.transform };
                var morphs = new Dictionary<Renderer, (int Kind, Vector2 Last)>
                {
                    { renderer, (2, new Vector2(float.NaN, float.NaN)) }
                };
                var block = new MaterialPropertyBlock();

                var entry = new StateView3D.MapObjectEntry(new List<ClassicLibrary.Part> { part }, morphs, mapRoot.transform, driven);
                var childEntry = new StateView3D.MapObjectEntry(new List<ClassicLibrary.Part> { childPart }, morphs, mapRoot.transform, driven);
                Assert.That(entry.AnyParentDriven, Is.False);
                Assert.That(childEntry.AnyParentDriven, Is.True);

                var wA = SceneObjectWorld(new Vector3(10f, 2f, -5f), Quaternion.Euler(0f, 30f, 0f), Vector3.one);
                var wB = SceneObjectWorld(new Vector3(20f, 4f, -1f), Quaternion.Euler(0f, 60f, 0f), Vector3.one);
                var wWarp = SceneObjectWorld(new Vector3(500f, 4f, -1f), Quaternion.Euler(0f, 90f, 0f), Vector3.one);

                long tm = 0, tt = 0, tmo = 0;
                int Run(StateView3D.MapObjectEntry e, SceneObject cur, SceneObject prev, long decoded, bool cut, float alpha, float span = 1f)
                {
                    int moved = 0;
                    StateView3D.ApplyObjectMesh(e, cur, prev, 0, decoded, cut, alpha, span, false, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                    return moved;
                }

                // 1. First decode: must apply (not skipped).
                var objA = MakeSceneObject(1, wA, drawn: true, dobj: true, morph: 0.25f);
                int m1 = Run(entry, objA, null, 1, false, 1f);
                Assert.That(entry.LastSkipped, Is.False, "initial placement");
                Assert.That(m1, Is.EqualTo(1));
                Assert.That(Vector3.Distance(partGo.transform.position, new Vector3(10f, 2f, -5f)), Is.LessThan(1e-3f));

                // 2. Same decode & next decode with identical world: skipped!
                Run(entry, objA, null, 1, false, 1f);
                Assert.That(entry.LastSkipped, Is.True, "same decode static skip");
                var objA2 = MakeSceneObject(1, (float[])wA.Clone(), drawn: true, dobj: true, morph: 0.5f);
                int m2 = Run(entry, objA2, objA, 2, false, 0.5f);
                Assert.That(entry.LastSkipped, Is.True, "next decode static transform skip");
                Assert.That(m2, Is.EqualTo(1), "morph still updates while transform skipped");
                Assert.That(morphs[renderer].Last.x, Is.EqualTo(0.375f).Within(1e-4f));

                // 3. Visibility toggle without movement: must NOT skip.
                var objHidden = MakeSceneObject(1, (float[])wA.Clone(), drawn: false);
                Run(entry, objHidden, objA2, 3, false, 1f);
                Assert.That(entry.LastSkipped, Is.False, "drawn toggle must apply");
                Assert.That(renderer.enabled, Is.False);
                Run(entry, objHidden, objA2, 3, false, 1f);
                Assert.That(entry.LastSkipped, Is.True, "drawn already synced");

                // 4. Moving part: interpolates across alphas, never skips.
                var objB = MakeSceneObject(1, wB, drawn: true);
                Run(entry, objB, objA2, 4, false, 0.25f);
                Assert.That(entry.LastSkipped, Is.False, "moving alpha 0.25");
                Assert.That(renderer.enabled, Is.True);
                Assert.That(Vector3.Distance(partGo.transform.position, Vector3.Lerp(new Vector3(10f, 2f, -5f), new Vector3(20f, 4f, -1f), 0.25f)), Is.LessThan(1e-3f));

                Run(entry, objB, objA2, 4, false, 0.75f);
                Assert.That(entry.LastSkipped, Is.False, "moving alpha 0.75");
                Assert.That(Vector3.Distance(partGo.transform.position, Vector3.Lerp(new Vector3(10f, 2f, -5f), new Vector3(20f, 4f, -1f), 0.75f)), Is.LessThan(1e-3f));

                // 5. Part stops at wB on next decode: frame 0 MUST NOT skip (transform held alpha=0.75), then frame 1 skips!
                var objBStop = MakeSceneObject(1, (float[])wB.Clone(), drawn: true);
                Run(entry, objBStop, objB, 5, false, 0.1f);
                Assert.That(entry.LastSkipped, Is.False, "first frame after stop must finish snapping to wB");
                Assert.That(Vector3.Distance(partGo.transform.position, new Vector3(20f, 4f, -1f)), Is.LessThan(1e-3f));
                Run(entry, objBStop, objB, 5, false, 0.5f);
                Assert.That(entry.LastSkipped, Is.True, "second frame after stop skips");

                // 6. Warp (distance 480 >= 200 at span 1): snaps immediately without interpolating, then skips.
                var objWarp = MakeSceneObject(1, wWarp, drawn: true);
                Run(entry, objWarp, objBStop, 6, false, 0.25f, span: 1f);
                Assert.That(entry.LastSkipped, Is.False, "warp snap applies");
                Assert.That(Vector3.Distance(partGo.transform.position, new Vector3(500f, 4f, -1f)), Is.LessThan(1e-2f));
                Run(entry, objWarp, objBStop, 6, false, 0.75f, span: 1f);
                Assert.That(entry.LastSkipped, Is.True, "same decode after warp snap skips");

                // 7. Same move at span 4 (threshold 800 > 480, B27 multi-tick update): interpolates!
                Run(entry, objWarp, objBStop, 7, false, 0.5f, span: 4f);
                Assert.That(entry.LastSkipped, Is.False, "B27 high-span interpolates");
                Assert.That(Vector3.Distance(partGo.transform.position, Vector3.Lerp(new Vector3(20f, 4f, -1f), new Vector3(500f, 4f, -1f), 0.5f)), Is.LessThan(1e-2f));

                // 8. Cut snaps to target even for small move.
                Run(entry, objA, objBStop, 8, cut: true, 0.2f);
                Assert.That(entry.LastSkipped, Is.False, "cut snaps");
                Assert.That(Vector3.Distance(partGo.transform.position, new Vector3(10f, 2f, -5f)), Is.LessThan(1e-3f));

                // 9. Child under a driven parent never skips even with constant world matrix.
                var childObj = MakeSceneObject(2, (float[])wB.Clone(), drawn: true);
                Run(childEntry, childObj, null, 8, false, 1f);
                Assert.That(childEntry.LastSkipped, Is.False);
                Assert.That(Vector3.Distance(childGo.transform.position, new Vector3(20f, 4f, -1f)), Is.LessThan(1e-3f));
                Run(childEntry, childObj, childObj, 9, false, 0.5f);
                Assert.That(childEntry.LastSkipped, Is.False, "driven-parent child never skips");
                Assert.That(Vector3.Distance(childGo.transform.position, new Vector3(20f, 4f, -1f)), Is.LessThan(1e-3f));
            }
            finally
            {
                Object.DestroyImmediate(mapRoot);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void BurstPoseBatchHandlesSingularParentClampedAlphaAndSlerpBoundary()
        {
            // Lane B77 review: verify singular (zero-scale) parent fallback, mirrored parent->child chains,
            // slerp/nlerp boundary (|dot| around 0.95 and negative dot shortest path), out-of-range alpha/weight
            // clamping, and write-skip recovery after Rest(), Direct override, and hide/show.
            var (jobInst, jobBones) = SkinnedChain("edge-job");
            var (refInst, refBones) = SkinnedChain("edge-ref");
            // Give bone 0 a zero rest scale so an unposed bone 0 makes parent matrix p singular for bone 1.
            jobBones[0].localScale = Vector3.zero;
            refBones[0].localScale = Vector3.zero;
            var batch = new PoseBatch();
            try
            {
                var jobD = new StateView3D.BoneDriver(jobInst);
                var refD = new StateView3D.BoneDriver(refInst);
                var id = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

                void Step(Actor cur, Actor prev, long decoded, float alpha, string label, StateView3D.BodyOverride over = null)
                {
                    batch.BeginFrame();
                    batch.Enqueue(jobD, cur, prev, decoded, alpha, over);
                    int jp = batch.Execute();
                    int rp = refD.Tick(cur, prev, decoded, alpha, over);
                    Assert.That(jp, Is.EqualTo(rp), $"{label}: posed count");
                    for (int i = 0; i < jobBones.Length; i++)
                    {
                        Assert.That(float.IsFinite(jobBones[i].localPosition.x) && float.IsFinite(jobBones[i].localPosition.y) && float.IsFinite(jobBones[i].localPosition.z), Is.True, $"{label} bone {i} finite pos");
                        Assert.That(float.IsFinite(jobBones[i].localScale.x) && float.IsFinite(jobBones[i].localScale.y) && float.IsFinite(jobBones[i].localScale.z), Is.True, $"{label} bone {i} finite scale");
                        Assert.That(Vector3.Distance(jobBones[i].localPosition, refBones[i].localPosition), Is.LessThan(1e-4f), $"{label} bone {i} pos");
                        Assert.That(Quaternion.Angle(jobBones[i].localRotation, refBones[i].localRotation), Is.LessThan(1e-2f), $"{label} bone {i} rot");
                        Assert.That(Vector3.Distance(jobBones[i].localScale, refBones[i].localScale), Is.LessThan(1e-4f), $"{label} bone {i} scale");
                    }
                }

                // 1. Singular parent: bone 0 unposed (zero rest scale) while bone 1 & 2 have valid global matrices.
                var singularParent = SkinnedActor(
                    id,
                    GameElement(new Vector3(1f, 2f, 3f), Quaternion.Euler(20f, 40f, -10f)),
                    GameElement(new Vector3(2f, 3f, 4f), Quaternion.Euler(-15f, 70f, 25f)));
                Step(singularParent, null, 1, 1f, "singular-parent");

                // 2. Mirrored parent -> mirrored child -> unmirrored grandchild.
                var mirroredA = SkinnedActor(
                    GameElementScaled(new Vector3(0.5f, 1.0f, -0.5f), Quaternion.Euler(10f, 25f, -5f), new Vector3(-1f, 1f, 1f)),
                    GameElementScaled(new Vector3(1.2f, 2.0f, 0.3f), Quaternion.Euler(-20f, 45f, 15f), new Vector3(-1f, 1f, 1f)),
                    GameElementScaled(new Vector3(1.8f, 2.5f, 0.9f), Quaternion.Euler(5f, 15f, -30f), Vector3.one));
                // 3. Rotation step straddling |dot| = 0.95 (~20 deg nlerp, ~42 deg slerp, ~160 deg slerp).
                var mirroredB = SkinnedActor(
                    GameElementScaled(new Vector3(0.7f, 1.1f, -0.3f), Quaternion.Euler(10f, 45f, -5f), new Vector3(-1f, 1f, 1f)),
                    GameElementScaled(new Vector3(1.5f, 2.3f, 0.1f), Quaternion.Euler(-20f, 87f, 15f), new Vector3(-1f, 1f, 1f)),
                    GameElementScaled(new Vector3(2.1f, 2.7f, 0.6f), Quaternion.Euler(5f, 175f, -30f), Vector3.one));
                Step(mirroredA, null, 2, 1f, "mirrored-init");
                Step(mirroredB, mirroredA, 3, 0.35f, "slerp-nlerp-boundary");
                // Out-of-range alphas must clamp to [0, 1], matching UnityEngine.Vector3.Lerp / Quaternion.Slerp.
                Step(mirroredB, mirroredA, 3, -0.25f, "alpha-clamped-low");
                Step(mirroredB, mirroredA, 3, 1.5f, "alpha-clamped-high");

                // 4. Negative quaternion dot (both dot < -0.95 and -0.95 < dot < 0) via negated override quaternions + weight > 1 clamp.
                var q0 = jobBones[0].localRotation;
                var q1 = jobBones[1].localRotation * Quaternion.Euler(0f, 50f, 0f);
                var q2 = jobBones[2].localRotation * Quaternion.Euler(0f, 12f, 0f);
                var negOver = new StateView3D.BodyOverride
                {
                    Weight = 1.4f,
                    Position = new[] { new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f) },
                    Rotation = new[]
                    {
                        new Quaternion(-q0.x, -q0.y, -q0.z, -q0.w), // dot = -1 (nlerp shortest path)
                        new Quaternion(-q1.x, -q1.y, -q1.z, -q1.w), // -0.95 < dot < 0 (slerp shortest path)
                        new Quaternion(-q2.x, -q2.y, -q2.z, -q2.w), // dot < -0.95 (nlerp shortest path)
                    },
                    Scale = new[] { Vector3.one, Vector3.one, Vector3.one },
                };
                Step(mirroredB, mirroredA, 3, 0.5f, "neg-dot-clamped-weight", negOver);
                negOver.Weight = 0.4f;
                Step(mirroredB, mirroredA, 3, 0.5f, "neg-dot-mid-weight", negOver);

                // 5. Write-skip recovery: perturb transforms (simulating Rest / Direct / hide-show) and re-run same decode.
                jobBones[0].localPosition = new Vector3(99f, 99f, 99f);
                jobBones[1].localRotation = Quaternion.identity;
                jobBones[2].localScale = new Vector3(5f, 5f, 5f);
                jobInst.Root.SetActive(false);
                jobInst.Root.SetActive(true);
                Step(mirroredB, mirroredA, 3, 0.5f, "write-skip-recovery");
            }
            finally
            {
                batch.Dispose();
                Object.DestroyImmediate(jobInst.Root); Object.DestroyImmediate(jobInst.Parts[0].Mesh);
                Object.DestroyImmediate(refInst.Root); Object.DestroyImmediate(refInst.Parts[0].Mesh);
            }
        }

        [Test]
        public void PoseBatchEmptyFrameReleasesRosterAndSurvivesDestroyedActors()
        {
            // Lane B77 review: destroying a child bone between Enqueue and Execute must drop that driver from both
            // _frame and _roster without misaligning other actors' params, and an empty frame must release the roster
            // and TransformAccessArray while preserving Present() via SavedPresent.
            var (instA, bonesA) = SkinnedChain("life-A");
            var (instB, bonesB) = SkinnedChain("life-B");
            var (refInstB, refBonesB) = SkinnedChain("life-ref-B");
            var (instC, bonesC) = SkinnedChain("life-C");
            var batch = new PoseBatch();
            try
            {
                var dA = new StateView3D.BoneDriver(instA);
                var dB = new StateView3D.BoneDriver(instB);
                var refB = new StateView3D.BoneDriver(refInstB);
                var dC = new StateView3D.BoneDriver(instC);

                var poseA = SkinnedActor(
                    GameElement(new Vector3(1f, 1f, 1f), Quaternion.Euler(10f, 20f, 30f)),
                    GameElement(new Vector3(2f, 2f, 2f), Quaternion.Euler(5f, 15f, -10f)),
                    GameElement(new Vector3(3f, 3f, 3f), Quaternion.Euler(-5f, 45f, 10f)));
                var poseB = SkinnedActor(
                    GameElement(new Vector3(-4f, 2f, 5f), Quaternion.Euler(40f, -30f, 15f)),
                    GameElement(new Vector3(-3f, 3f, 6f), Quaternion.Euler(15f, 60f, -20f)),
                    GameElement(new Vector3(-2f, 4f, 7f), Quaternion.Euler(-25f, 10f, 35f)));

                // Frame 1: both A and B active.
                batch.BeginFrame();
                batch.Enqueue(dA, poseA, null, 1, 1f, null);
                batch.Enqueue(dB, poseB, null, 1, 1f, null);
                batch.Execute();
                refB.Tick(poseB, null, 1, 1f);
                AssertSameBones(bonesB, refBonesB, "initial B");

                // Frame 2: enqueue A (with Direct override) and B, then destroy A's child bone before Execute!
                // If _frame and _roster misaligned, B would mistakenly inherit A's Direct override (SkipApply = 1).
                var poseB2 = SkinnedActor(
                    GameElement(new Vector3(-6f, 1f, 2f), Quaternion.Euler(-10f, 75f, 5f)),
                    GameElement(new Vector3(-5f, 2f, 3f), Quaternion.Euler(20f, -40f, 15f)),
                    GameElement(new Vector3(-4f, 3f, 4f), Quaternion.Euler(35f, 25f, -15f)));
                batch.BeginFrame();
                batch.Enqueue(dA, poseA, null, 2, 0.5f, new StateView3D.BodyOverride { Direct = true });
                batch.Enqueue(dB, poseB2, poseB, 2, 0.5f, null);
                Object.DestroyImmediate(bonesA[2].gameObject);
                batch.Execute();
                refB.Tick(poseB2, poseB, 2, 0.5f);
                AssertSameBones(bonesB, refBonesB, "B unaffected by destroyed A child bone");

                // Frame 3: empty frame releases roster/transforms while keeping B.Present() intact via SavedPresent.
                batch.BeginFrame();
                Assert.That(batch.Execute(), Is.EqualTo(0));
                var bp = new Vector3[3]; var br = new Quaternion[3]; var bs = new Vector3[3];
                var rp = new Vector3[3]; var rr = new Quaternion[3]; var rs = new Vector3[3];
                dB.Present(bp, br, bs);
                refB.Present(rp, rr, rs);
                for (int i = 0; i < 3; i++)
                {
                    Assert.That(Vector3.Distance(bp[i], rp[i]), Is.LessThan(1e-4f), $"SavedPresent pos {i}");
                    Assert.That(Quaternion.Angle(br[i], rr[i]), Is.LessThan(1e-2f), $"SavedPresent rot {i}");
                    Assert.That(Vector3.Distance(bs[i], rs[i]), Is.LessThan(1e-4f), $"SavedPresent scale {i}");
                }

                // Destroy B during empty frame, then run a fresh actor C cleanly.
                Object.DestroyImmediate(instB.Root);
                batch.BeginFrame();
                batch.Enqueue(dC, poseB2, null, 3, 1f, null);
                Assert.That(batch.Execute(), Is.EqualTo(3));
                refB.Invalidate();
                refB.Tick(poseB2, null, 3, 1f);
                AssertSameBones(bonesC, refBonesB, "fresh C after empty frame and destroy");
            }
            finally
            {
                batch.Dispose();
                if (instA.Root != null) Object.DestroyImmediate(instA.Root);
                Object.DestroyImmediate(instA.Parts[0].Mesh);
                if (instB.Root != null) Object.DestroyImmediate(instB.Root);
                Object.DestroyImmediate(instB.Parts[0].Mesh);
                Object.DestroyImmediate(refInstB.Root); Object.DestroyImmediate(refInstB.Parts[0].Mesh);
                Object.DestroyImmediate(instC.Root); Object.DestroyImmediate(instC.Parts[0].Mesh);
            }
        }

        [Test]
        public void MapObjectSkipHandlesRareRotationOnlyMoveAndReappearance()
        {
            // Lane B77 review: a map object static for many decodes (e.g. a door or chest lid) must apply immediately
            // when it rotates in place (zero translation) or disappears from s.Objects and reappears moved or hidden.
            var mapRoot = new GameObject("map-root-rare");
            mapRoot.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
            var mesh = new Mesh();
            try
            {
                var partGo = new GameObject("lid");
                partGo.transform.SetParent(mapRoot.transform, false);
                var renderer = partGo.AddComponent<MeshRenderer>();
                var part = new ClassicLibrary.Part(renderer, mesh, default, 0, 0);
                var driven = new HashSet<Transform> { partGo.transform };
                var morphs = new Dictionary<Renderer, (int Kind, Vector2 Last)>();
                var block = new MaterialPropertyBlock();
                var entry = new StateView3D.MapObjectEntry(new List<ClassicLibrary.Part> { part }, morphs, mapRoot.transform, driven);

                var wClosed = SceneObjectWorld(new Vector3(12f, 3f, -7f), Quaternion.Euler(0f, 20f, 0f), Vector3.one);
                var wSlightlyOpen = SceneObjectWorld(new Vector3(12f, 3f, -7f), Quaternion.Euler(0f, 20.5f, 0f), Vector3.one);
                var wTeleported = SceneObjectWorld(new Vector3(80f, 3f, -7f), Quaternion.Euler(0f, 110f, 0f), Vector3.one);

                long tm = 0, tt = 0, tmo = 0;
                void Run(SceneObject cur, SceneObject prev, long decoded, float alpha)
                {
                    int moved = 0;
                    StateView3D.ApplyObjectMesh(entry, cur, prev, 0, decoded, false, alpha, 1f, false, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                }

                var closed = MakeSceneObject(10, wClosed, drawn: true);
                Run(closed, null, 1, 1f);
                Assert.That(entry.LastSkipped, Is.False);
                for (long d = 2; d <= 4; d++)
                {
                    Run(MakeSceneObject(10, (float[])wClosed.Clone(), drawn: true), closed, d, 0.5f);
                    Assert.That(entry.LastSkipped, Is.True, $"static decode {d}");
                }

                // Pure rotation in place (0 translation, 0.5 deg yaw): must NOT skip and must interpolate.
                var opening = MakeSceneObject(10, wSlightlyOpen, drawn: true);
                Run(opening, closed, 5, 0.5f);
                Assert.That(entry.LastSkipped, Is.False, "rare rotation-only move must apply");
                Assert.That(Quaternion.Angle(partGo.transform.rotation, Quaternion.Euler(0f, 20.25f, 0f)), Is.LessThan(1e-2f));

                // Stops at wSlightlyOpen, snaps then skips.
                var opened = MakeSceneObject(10, (float[])wSlightlyOpen.Clone(), drawn: true);
                Run(opened, opening, 6, 0.2f);
                Assert.That(entry.LastSkipped, Is.False);
                Assert.That(Quaternion.Angle(partGo.transform.rotation, Quaternion.Euler(0f, 20.5f, 0f)), Is.LessThan(1e-2f));
                Run(opened, opening, 6, 0.8f);
                Assert.That(entry.LastSkipped, Is.True);

                // Disappears on decode 7, reappears on decode 8 (prev == null) at a teleported pose: must NOT skip.
                var reopened = MakeSceneObject(10, wTeleported, drawn: true);
                Run(reopened, null, 8, 1f);
                Assert.That(entry.LastSkipped, Is.False, "reappeared moved part must apply");
                Assert.That(Vector3.Distance(partGo.transform.position, new Vector3(80f, 3f, -7f)), Is.LessThan(1e-2f));
            }
            finally
            {
                Object.DestroyImmediate(mapRoot);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void MixedSkinnedAndRigidModelPosesBothSkinBonesAndRigidParts()
        {
            // Lane B159 (m133 Crane, m110 Oblitzerator, etc.): models with both a SkinnedMeshRenderer and rigid
            // MeshRenderer parts must build and tick both _bones and _rigid, without adding the skinned renderer to _rigid.
            var (inst, bones) = SkinnedChain("mixed-crane");
            var rigidMesh = new Mesh();
            bool prevLegacy = StateView3D.BoneDriver.LegacySkipMixedRigid;
            StateView3D.BoneDriver.LegacySkipMixedRigid = false;
            try
            {
                var boomNode = new GameObject("MeshNode0");
                boomNode.transform.SetParent(inst.Root.transform, false);
                var boomShape = new GameObject("MeshNode0Shape");
                boomShape.transform.SetParent(boomNode.transform, false);
                var boomRenderer = boomShape.AddComponent<MeshRenderer>();
                var boomMeta = GltfExtras.Parse("{\"meshes\":[{\"extras\":{\"ffx_model_id\":0}}]}").Meshes[0];
                inst.Parts.Add(new ClassicLibrary.Part(boomRenderer, rigidMesh, boomMeta, 1, 0));

                var driver = new StateView3D.BoneDriver(inst);
                Assert.That(driver.BoneCount, Is.EqualTo(3), "skinned skeleton bones are tracked");
                Assert.That(driver.RigidCount, Is.EqualTo(1), "rigid mesh part is tracked while skinned mesh is excluded");

                var rigidPos = new Vector3(12f, 45f, -30f);
                var m0 = GameElement(new Vector3(0f, 1f, 0f), Quaternion.identity);
                var m1 = GameElement(new Vector3(0.5f, 1.25f, -0.5f), Quaternion.identity);
                var m2 = GameElement(new Vector3(0.25f, 2f, -0.25f), Quaternion.identity);
                var m3 = GameElement(rigidPos, Quaternion.Euler(0f, 90f, 0f));
                var actor = new Actor
                {
                    Bones = new List<Bone>
                    {
                        new Bone { Matrix = m0 },
                        new Bone { Matrix = m1 },
                        new Bone { Matrix = m2 },
                        new Bone { Matrix = m3 },
                    },
                    Models = new List<ActorModel>
                    {
                        new ActorModel { Base = 3, Skinned = false },
                        new ActorModel { Base = 0, Skinned = true },
                    },
                };

                int posed = driver.Tick(actor, null, 1, 1f);
                Assert.That(posed, Is.GreaterThanOrEqualTo(4), "both skinned bones and rigid part posed");
                // RowMajor applies Gd.Space (negates X)
                var expectedPos = new Vector3(-rigidPos.x, rigidPos.y, rigidPos.z);
                Assert.That(Vector3.Distance(boomShape.transform.localPosition, expectedPos), Is.LessThan(1e-3f),
                    "rigid part moves to its Models[id].Base bone matrix");
                Assert.That(Quaternion.Angle(boomShape.transform.localRotation, Quaternion.Euler(0f, -90f, 0f)), Is.LessThan(0.1f));
            }
            finally
            {
                StateView3D.BoneDriver.LegacySkipMixedRigid = prevLegacy;
                Object.DestroyImmediate(inst.Root);
                Object.DestroyImmediate(rigidMesh);
            }
        }

        [TestCase("SkeletonNode_0", true, 0, true)]
        [TestCase("SkeletonNode_22", true, 22, true)]
        [TestCase("SkeletonNode_2147483647", true, int.MaxValue, true)]
        [TestCase("SkeletonNode2_0", true, 0, false)]
        [TestCase("SkeletonNode2_22", true, 22, false)]
        [TestCase("SkeletonNode2_25", true, 25, false)]
        [TestCase("SkeletonNode12_480", true, 480, false)]
        [TestCase("SkeletonNode_", false, -1, false)]
        [TestCase("SkeletonNode2_", false, -1, false)]
        [TestCase("SkeletonNode_-1", false, -1, false)]
        [TestCase("SkeletonNode_ 1", false, -1, false)]
        [TestCase("SkeletonNode_2147483648", false, -1, false)]
        [TestCase("SkeletonNode_9999999999", false, -1, false)]
        [TestCase("SkeletonNodeA_1", false, -1, false)]
        [TestCase("MeshNode2Shape", false, -1, false)]
        [TestCase("", false, -1, false)]
        [TestCase(null, false, -1, false)]
        public void TryParseSkeletonElementMatchesPrimaryAndNumberedCopyNames(
            string name, bool expectedOk, int expectedElement, bool expectedPrimary)
        {
            bool ok = StateView3D.BoneDriver.TryParseSkeletonElement(name, out int element, out bool isPrimary);
            Assert.That(ok, Is.EqualTo(expectedOk));
            Assert.That(element, Is.EqualTo(expectedElement));
            Assert.That(isPrimary, Is.EqualTo(expectedPrimary));
        }

        [Test]
        public void TryParseSkeletonElementAndDualSkeletonPosingAllocateZeroBytes()
        {
            long probe = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
            if (probe < 0) Assert.Ignore(FFXU.Runtime.Allocation.AllocCounter.NotMeasurable);

            string[] samples =
            {
                "SkeletonNode_0", "SkeletonNode_22", "SkeletonNode2_25", "SkeletonNode12_480",
                "SkeletonNode_", "SkeletonNode_9999999999", "MeshNode2Shape", "persp", ""
            };
            // Warm up JIT
            for (int i = 0; i < samples.Length; i++)
                StateView3D.BoneDriver.TryParseSkeletonElement(samples[i], out _, out _);

            int sum = 0;
            long parseBytes = Allocations.LeastBytes(() =>
            {
                long beforeParse = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int rep = 0; rep < 200; rep++)
                    for (int i = 0; i < samples.Length; i++)
                        if (StateView3D.BoneDriver.TryParseSkeletonElement(samples[i], out int e, out _)) sum += e;
                return FFXU.Runtime.Allocation.AllocCounter.Since(beforeParse);
            });
            Assert.That(sum, Is.GreaterThan(0));
            Assert.That(parseBytes, Is.EqualTo(0L), "TryParseSkeletonElement must allocate 0 bytes");

            var rootGo = new GameObject("m130-alloc");
            var mesh0 = new Mesh();
            var mesh2 = new Mesh();
            try
            {
                Transform[] MakeTree(string prefix)
                {
                    var b0 = new GameObject(prefix + "0").transform; b0.SetParent(rootGo.transform, false);
                    var b1 = new GameObject(prefix + "1").transform; b1.SetParent(b0, false); b1.localPosition = new Vector3(0.5f, 0.25f, -0.5f);
                    var b2 = new GameObject(prefix + "2").transform; b2.SetParent(b1, false); b2.localPosition = new Vector3(-0.25f, 0.75f, 0.25f);
                    return new[] { b0, b1, b2 };
                }
                var primary = MakeTree("SkeletonNode_");
                var secondary = MakeTree("SkeletonNode2_");
                var go0 = new GameObject("MeshNode0Shape"); go0.transform.SetParent(rootGo.transform, false);
                var skin0 = go0.AddComponent<SkinnedMeshRenderer>(); skin0.bones = primary;
                var go2 = new GameObject("MeshNode2Shape"); go2.transform.SetParent(rootGo.transform, false);
                var skin2 = go2.AddComponent<SkinnedMeshRenderer>(); skin2.bones = secondary;
                var inst = new ClassicLibrary.Instance(rootGo);
                inst.Parts.Add(new ClassicLibrary.Part(skin0, mesh0, default, 0, 0));
                inst.Parts.Add(new ClassicLibrary.Part(skin2, mesh2, default, 1, 0));

                var driver = new StateView3D.BoneDriver(inst);
                var a1 = SkinnedActor(
                    GameElement(new Vector3(1f, 15f, -4f), Quaternion.Euler(10f, 25f, -5f)),
                    GameElement(new Vector3(3f, 22f, -6f), Quaternion.Euler(-15f, 45f, 20f)),
                    GameElement(new Vector3(5f, 30f, -8f), Quaternion.Euler(20f, -30f, 15f)));
                var a2 = SkinnedActor(
                    GameElement(new Vector3(2f, 16f, -3f), Quaternion.Euler(15f, 35f, 0f)),
                    GameElement(new Vector3(4f, 24f, -5f), Quaternion.Euler(-10f, 60f, 10f)),
                    GameElement(new Vector3(7f, 32f, -7f), Quaternion.Euler(25f, -15f, 5f)));

                // Warm up managed Tick
                driver.Tick(a1, null, 1, 1f);
                driver.Tick(a2, a1, 2, 0.5f);
                long tickBytes = Allocations.LeastBytes(() =>
                {
                    long beforeTick = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    for (int f = 0; f < 20; f++)
                        driver.Tick(a2, a1, 2, (f & 1) == 0 ? 0.25f : 0.75f);
                    return FFXU.Runtime.Allocation.AllocCounter.Since(beforeTick);
                });
                Assert.That(tickBytes, Is.EqualTo(0L),
                    "steady-state dual-skeleton BoneDriver.Tick must allocate 0 bytes");

                // Warm up Burst PoseBatch (roster + scratch buffers)
                using (var batch = new PoseBatch())
                {
                    batch.BeginFrame();
                    batch.Enqueue(driver, a1, null, decoded: 3, alpha: 1f, over: null);
                    batch.Execute();
                    batch.BeginFrame();
                    batch.Enqueue(driver, a2, a1, decoded: 4, alpha: 0.5f, over: null);
                    batch.Execute();

                    long batchBytes = Allocations.LeastBytes(() =>
                    {
                        long beforeBatch = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        for (int f = 0; f < 20; f++)
                        {
                            batch.BeginFrame();
                            batch.Enqueue(driver, a2, a1, decoded: 4, alpha: (f & 1) == 0 ? 0.25f : 0.75f, over: null);
                            batch.Execute();
                        }
                        return FFXU.Runtime.Allocation.AllocCounter.Since(beforeBatch);
                    });
                    Assert.That(batchBytes, Is.EqualTo(0L),
                        "steady-state dual-skeleton PoseBatch.Execute must allocate 0 bytes");
                }
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
                Object.DestroyImmediate(mesh0);
                Object.DestroyImmediate(mesh2);
            }
        }

        [Test]
        public void NumberedDuplicateSkeletonHierarchyIsPosedAlongsidePrimarySkeleton()
        {
            // Lane B325 (owner bug 2026-12-14, Yunalesca Phase 3 eyes): m130's MeshNode2Shape (eyes + tongue) binds
            // a numbered copy of the skeleton named SkeletonNode2_<element>, while MeshNode0Shape (body + head shell)
            // binds SkeletonNode_<element>. The game (ChrMeshInstances_buildSuffixes_006a2390) parses the element
            // number past the prefix's '_', so both hierarchies must follow the same game bone matrices in both
            // managed BoneDriver.Tick and Burst PoseBatch.Execute.
            var rootGo = new GameObject("m130-dual-skel");
            var mesh0 = new Mesh();
            var mesh2 = new Mesh();
            try
            {
                Transform[] MakeTree(string prefix)
                {
                    var b0 = new GameObject(prefix + "0").transform;
                    b0.SetParent(rootGo.transform, false);
                    b0.localPosition = new Vector3(0f, 1f, 0f);
                    var b1 = new GameObject(prefix + "1").transform;
                    b1.SetParent(b0, false);
                    b1.localPosition = new Vector3(0.5f, 0.25f, -0.5f);
                    var b2 = new GameObject(prefix + "2").transform;
                    b2.SetParent(b1, false);
                    b2.localPosition = new Vector3(-0.25f, 0.75f, 0.25f);
                    return new[] { b0, b1, b2 };
                }

                var primary = MakeTree("SkeletonNode_");
                var secondary = MakeTree("SkeletonNode2_");

                var go0 = new GameObject("MeshNode0Shape"); go0.transform.SetParent(rootGo.transform, false);
                var skin0 = go0.AddComponent<SkinnedMeshRenderer>(); skin0.bones = primary;
                var go2 = new GameObject("MeshNode2Shape"); go2.transform.SetParent(rootGo.transform, false);
                var skin2 = go2.AddComponent<SkinnedMeshRenderer>(); skin2.bones = secondary;

                var inst = new ClassicLibrary.Instance(rootGo);
                inst.Parts.Add(new ClassicLibrary.Part(skin0, mesh0, default, 0, 0));
                inst.Parts.Add(new ClassicLibrary.Part(skin2, mesh2, default, 1, 0));

                var driver = new StateView3D.BoneDriver(inst);
                Assert.That(driver.BoneCount, Is.EqualTo(6), "both skeleton trees are tracked");

                var m0 = GameElement(new Vector3(1f, 15f, -4f), Quaternion.Euler(10f, 25f, -5f));
                var m1 = GameElement(new Vector3(3f, 22f, -6f), Quaternion.Euler(-15f, 45f, 20f));
                var m2 = GameElement(new Vector3(5f, 30f, -8f), Quaternion.Euler(20f, -30f, 15f));
                var a1 = SkinnedActor(m0, m1, m2);

                var sb = new System.Text.StringBuilder();
                driver.Describe(a1, sb);
                Assert.That(sb.ToString(), Does.Contain("6 posed, 0 without an element"),
                    "every SkeletonNode2_ bone must map to its game element, not be left unmapped");

                // 1. Managed BoneDriver.Tick path
                int posed = driver.Tick(a1, null, 1, 1f);
                Assert.That(posed, Is.EqualTo(6), "both primary and secondary skeleton bones posed");
                AssertSameBones(secondary, primary, "managed Tick");

                // 2. Burst PoseBatch path (including interpolation at alpha=0.5, as used at 1x/2x/4x)
                var a2 = SkinnedActor(
                    GameElement(new Vector3(2f, 16f, -3f), Quaternion.Euler(15f, 35f, 0f)),
                    GameElement(new Vector3(4f, 24f, -5f), Quaternion.Euler(-10f, 60f, 10f)),
                    GameElement(new Vector3(7f, 32f, -7f), Quaternion.Euler(25f, -15f, 5f)));
                driver.Invalidate();
                using (var batch = new PoseBatch())
                {
                    batch.BeginFrame();
                    batch.Enqueue(driver, a2, a1, decoded: 2, alpha: 0.5f, over: null);
                    int batchPosed = batch.Execute();
                    Assert.That(batchPosed, Is.EqualTo(6), "PoseBatch poses all 6 bones across both trees");
                    AssertSameBones(secondary, primary, "Burst PoseBatch alpha=0.5");
                }
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
                Object.DestroyImmediate(mesh0);
                Object.DestroyImmediate(mesh2);
            }
        }

        [Test]
        public void DualSkeletonMapsPreferPrimaryAndNeverClobberOrDropSecondaryNodes()
        {
            // 1. glTF skeleton & world-matrix readers: SkeletonNode2_ appearing AFTER SkeletonNode_ (as on m130)
            //    must NOT clobber primary translation, parent chain, or Skinned flag; and SkeletonNode2_ appearing
            //    BEFORE SkeletonNode_ must yield to primary, while elements present ONLY on SkeletonNode2_ are kept.
            const string primaryFirstJson = @"{
                ""nodes"": [
                    { ""name"": ""SkeletonNode_0"", ""translation"": [1, 2, 3], ""children"": [1] },
                    { ""name"": ""SkeletonNode_22"", ""translation"": [4, 5, 6] },
                    { ""name"": ""SkeletonNode2_0"", ""translation"": [100, 200, 300], ""children"": [3, 4] },
                    { ""name"": ""SkeletonNode2_22"", ""translation"": [400, 500, 600] },
                    { ""name"": ""SkeletonNode2_99"", ""translation"": [7, 8, 9] }
                ],
                ""skins"": [ { ""joints"": [0, 1] } ]
            }";
            const string secondaryFirstJson = @"{
                ""nodes"": [
                    { ""name"": ""SkeletonNode2_0"", ""translation"": [100, 200, 300], ""children"": [1, 2] },
                    { ""name"": ""SkeletonNode2_22"", ""translation"": [400, 500, 600] },
                    { ""name"": ""SkeletonNode2_99"", ""translation"": [7, 8, 9] },
                    { ""name"": ""SkeletonNode_0"", ""translation"": [1, 2, 3], ""children"": [4] },
                    { ""name"": ""SkeletonNode_22"", ""translation"": [4, 5, 6] }
                ],
                ""skins"": [ { ""joints"": [3, 4] } ]
            }";
            foreach (string json in new[] { primaryFirstJson, secondaryFirstJson })
            {
                var skel = FFXU.Runtime.Looks.ModelDetail.ModelRetarget.ReadGltfSkeletonJson(json);
                Assert.That(skel.ContainsKey(0) && skel.ContainsKey(22) && skel.ContainsKey(99), Is.True);
                Assert.That(skel[0].Skinned, Is.True, "primary Skinned=true must not be clobbered by unskinned SkeletonNode2_0");
                Assert.That(skel[22].Skinned, Is.True, "primary Skinned=true must not be clobbered by unskinned SkeletonNode2_22");
                Assert.That(Vector3.Distance(skel[22].LocalTranslation, new Vector3(4f, 5f, 6f)), Is.LessThan(1e-4f));
                Assert.That(Vector3.Distance(skel[99].LocalTranslation, new Vector3(7f, 8f, 9f)), Is.LessThan(1e-4f));

                var worlds = FFXU.Runtime.Looks.ModelDetail.HighDetailClothRetarget.ReadBoneWorldMatricesJson(json);
                Assert.That(Vector3.Distance(worlds[22].GetColumn(3), new Vector3(5f, 7f, 9f)), Is.LessThan(1e-4f),
                    "primary world matrix must win over SkeletonNode2_");
                Assert.That(Vector3.Distance(worlds[99].GetColumn(3), new Vector3(107f, 208f, 309f)), Is.LessThan(1e-4f),
                    "secondary-only element must still be indexed");
            }

            // 2. Transform hierarchy maps (secondary BEFORE primary in sibling order): ElementTransform,
            //    RigMappedView.Create, PartyPickerStage.IndexNodes, and BoneDriver.AttachClipBases.
            var rootGo = new GameObject("dual-order");
            var mesh0 = new Mesh();
            var mesh2 = new Mesh();
            try
            {
                // Place SkeletonNode2_ BEFORE SkeletonNode_ under rootGo
                var s2_0 = new GameObject("SkeletonNode2_0").transform; s2_0.SetParent(rootGo.transform, false);
                var s2_1 = new GameObject("SkeletonNode2_1").transform; s2_1.SetParent(s2_0, false);
                var s2_2 = new GameObject("SkeletonNode2_2").transform; s2_2.SetParent(s2_1, false); // unskinned
                var s1_0 = new GameObject("SkeletonNode_0").transform; s1_0.SetParent(rootGo.transform, false);
                var s1_1 = new GameObject("SkeletonNode_1").transform; s1_1.SetParent(s1_0, false);
                var s1_2 = new GameObject("SkeletonNode_2").transform; s1_2.SetParent(s1_1, false); // unskinned

                var go2 = new GameObject("MeshNode2Shape"); go2.transform.SetParent(rootGo.transform, false);
                var skin2 = go2.AddComponent<SkinnedMeshRenderer>(); skin2.bones = new[] { s2_0, s2_1 };
                var go0 = new GameObject("MeshNode0Shape"); go0.transform.SetParent(rootGo.transform, false);
                var skin0 = go0.AddComponent<SkinnedMeshRenderer>(); skin0.bones = new[] { s1_0, s1_1 };
                var rigidGo = new GameObject("MeshNode1Shape"); rigidGo.transform.SetParent(rootGo.transform, false);
                var rigidRen = rigidGo.AddComponent<MeshRenderer>();

                var inst = new ClassicLibrary.Instance(rootGo);
                // Intentionally add MeshNode2Shape before MeshNode0Shape
                inst.Parts.Add(new ClassicLibrary.Part(skin2, mesh2, MeshExtras.OfModel(2), 0, 0));
                inst.Parts.Add(new ClassicLibrary.Part(skin0, mesh0, MeshExtras.OfModel(0), 1, 0));
                inst.Parts.Add(new ClassicLibrary.Part(rigidRen, mesh0, MeshExtras.OfModel(1), 2, 0));

                var driver = new StateView3D.BoneDriver(inst);
                Assert.That(driver.ElementTransform(0), Is.SameAs(s1_0), "ElementTransform must prefer primary SkeletonNode_0");
                Assert.That(driver.ElementTransform(1), Is.SameAs(s1_1), "ElementTransform must prefer primary SkeletonNode_1");

                var pickerNodes = new Dictionary<int, Transform>();
                FFXU.Runtime.UI.PartyPicker.PartyPickerStage.IndexNodes(rootGo.transform, pickerNodes);
                Assert.That(pickerNodes[0], Is.SameAs(s1_0), "PartyPickerStage.IndexNodes must prefer primary");
                Assert.That(pickerNodes[2], Is.SameAs(s1_2), "PartyPickerStage.IndexNodes must prefer primary");

                string rigJson = RigMapTests.PersonJson("m130", 3,
                    new[] { ("Hips", 0), ("Head", 2) },
                    System.Array.Empty<(string, int, Vector3)>(),
                    System.Array.Empty<(string, int[])>(),
                    kind: "creature");
                var map = FFXU.Runtime.Animation.RigMap.Parse(rigJson, out string rigErr);
                Assert.That(map, Is.Not.Null, rigErr);
                var classicView = new FFXU.Runtime.Animation.ClassicRigView(rootGo) { Instance = inst, Bones = driver };
                var mapped = FFXU.Runtime.Animation.RigMappedView.Create(classicView, map!, map!, rootGo.transform);
                Assert.That(mapped, Is.Not.Null);
                Assert.That(mapped!.Node(0), Is.SameAs(s1_0), "RigMappedView must prefer primary SkeletonNode_0");
                Assert.That(mapped.Node(2), Is.SameAs(s1_2), "RigMappedView must prefer primary SkeletonNode_2");

                // AttachClipBases + Play must pose BOTH unskinned SkeletonNode_2 and unskinned SkeletonNode2_2
                driver.AttachClipBases(new ushort[] { 0, 2, 0 });
                const int bones = 3;
                var v = new float[2 * bones * ReserveIdle.Clip.Stride];
                for (int f = 0; f < 2; f++)
                {
                    int o1 = (f * bones + 1) * ReserveIdle.Clip.Stride;
                    v[o1 + 1] = 2f; v[o1 + 6] = 1f; v[o1 + 7] = 1f; v[o1 + 8] = 1f; v[o1 + 9] = 1f;
                    int o2 = (f * bones + 2) * ReserveIdle.Clip.Stride;
                    v[o2 + 1] = 0.5f; v[o2 + 6] = 1f; v[o2 + 7] = 1f; v[o2 + 8] = 1f; v[o2 + 9] = 1f;
                    int o0 = (f * bones + 0) * ReserveIdle.Clip.Stride;
                    v[o0 + 6] = 1f; v[o0 + 7] = 1f; v[o0 + 8] = 1f; v[o0 + 9] = 1f;
                }
                var clip = new ReserveIdle.Clip(2, bones, 1f, v);
                driver.Play(clip, 0.25f);
                Assert.That(Vector3.Distance(s1_2.localPosition, new Vector3(0f, 0.5f, 0f)), Is.LessThan(1e-4f));
                Assert.That(Vector3.Distance(s2_2.localPosition, new Vector3(0f, 0.5f, 0f)), Is.LessThan(1e-4f),
                    "unskinned secondary SkeletonNode2_2 must also be posed by AttachClipBases + Play");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
                Object.DestroyImmediate(mesh0);
                Object.DestroyImmediate(mesh2);
            }
        }

        [Test]
        public void GagazetRingObjectMatrixAndInterpolationMatchOuterYawAndInnerRoll()
        {
            // Lane B369 (owner report 1035, mtgz07): Wakka's trial outer rings (obj 8/9) spin in yaw (+1.875 deg/tick)
            // and inner rings (obj 10/11) spin in roll (-1.25 deg/tick in Unity space), including across 0/360 deg.
            var mapRoot = new GameObject("mtgz07-root");
            mapRoot.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
            var mesh = new Mesh();
            try
            {
                var ringGo = new GameObject("ring");
                ringGo.transform.SetParent(mapRoot.transform, false);
                var renderer = ringGo.AddComponent<MeshRenderer>();
                var part = new ClassicLibrary.Part(renderer, mesh, default, 0, 0);
                var morphs = new Dictionary<Renderer, (int Kind, Vector2 Last)>();
                var block = new MaterialPropertyBlock();
                var entry = new StateView3D.MapObjectEntry(
                    new List<ClassicLibrary.Part> { part }, morphs, mapRoot.transform, new HashSet<Transform> { ringGo.transform });

                var ringCenter = new Vector3(37.112f, -10.1197f, 37.4081f); // * Scale = (371.12, -101.20, 374.08)
                var cases = new[]
                {
                    (Name: "outer yaw wrap", Prev: Quaternion.Euler(0f, 359.0f, 0f), Cur: Quaternion.Euler(0f, 0.875f, 0f)),
                    (Name: "inner roll wrap", Prev: Quaternion.Euler(0f, 0f, 0.625f), Cur: Quaternion.Euler(0f, 0f, 359.375f)),
                    (Name: "inner roll 180", Prev: Quaternion.Euler(0f, 0f, 181.25f), Cur: Quaternion.Euler(0f, 0f, 180.0f)),
                };
                long decoded = 1, tm = 0, tt = 0, tmo = 0;
                foreach (var c in cases)
                {
                    var wPrev = SceneObjectWorld(ringCenter, c.Prev, Vector3.one * ClassicLibrary.MapScale);
                    var wCur = SceneObjectWorld(ringCenter, c.Cur, Vector3.one * ClassicLibrary.MapScale);
                    var prevObj = MakeSceneObject(10, wPrev);
                    var curObj = MakeSceneObject(10, wCur);
                    decoded++;
                    foreach (float alpha in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
                    {
                        int moved = 0;
                        StateView3D.ApplyObjectMesh(entry, curObj, prevObj, 0, decoded, false, alpha, 1f, false, morphs, block, ref moved, false, ref tm, ref tt, ref tmo);
                        var expected = Quaternion.Slerp(c.Prev, c.Cur, alpha);
                        Assert.That(Quaternion.Angle(expected, ringGo.transform.rotation), Is.LessThan(0.01f),
                            $"{c.Name} alpha={alpha}");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(mapRoot);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
