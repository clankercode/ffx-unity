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
    }
}
