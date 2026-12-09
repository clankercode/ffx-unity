// FFXU (lane B191, battle-models): a bone the game mirrors between two updates is never blended through its mirror
// image (the Ipiria's idle: four tail bones collapsed onto one point for a frame). Poses made here; no game data.
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class MirroredBoneBlendTests
    {
        private static readonly quaternion Turn = quaternion.Euler(0.2f, 0.5f, 0f);

        [Test]
        public void AMirroredBoneSnapsInsteadOfCollapsing()
        {
            var right = new NativePose(new float3(1, 2, 3), new float3(1f, 1f, 1f), quaternion.identity);
            var left = new NativePose(new float3(1, 2, 4), new float3(-1f, -1f, -1f), Turn);
            Assert.IsTrue(NativePose.OtherHand(right, left));
            for (float t = 0f; t <= 1f; t += 0.125f)
            {
                var p = NativePose.Interpolate(right, left, t);
                float size = math.abs(p.Scale.x * p.Scale.y * p.Scale.z);
                Assert.AreEqual(1f, size, 1e-5f, $"the bone keeps its size at t {t}");
            }
            Assert.AreEqual(right.Position, NativePose.Interpolate(right, left, 0.25f).Position, "nearer the older pose");
            Assert.AreEqual(left.Position, NativePose.Interpolate(right, left, 0.75f).Position, "nearer the newer pose");
        }

        [Test]
        public void ABoneOfOneHandStillBlends()
        {
            var a = new NativePose(new float3(0, 0, 0), new float3(-1f, -1f, -1f), quaternion.identity);
            var b = new NativePose(new float3(2, 0, 0), new float3(-3f, -3f, -3f), quaternion.identity);
            Assert.IsFalse(NativePose.OtherHand(a, b), "two mirrored poses are the same hand");
            var half = NativePose.Interpolate(a, b, 0.5f);
            Assert.AreEqual(1f, half.Position.x, 1e-5f);
            Assert.AreEqual(-2f, half.Scale.x, 1e-5f);
        }

        [Test]
        public void TheManagedPoseFollowsTheSameRule()
        {
            var right = new StateView3D.Pose(Vector3.zero, Vector3.one, Quaternion.identity);
            var left = new StateView3D.Pose(Vector3.right, -Vector3.one, Quaternion.Euler(10, 20, 0));
            var p = StateView3D.Pose.Interpolate(right, left, 0.4f);
            Assert.AreEqual(Vector3.one, p.Scale, "nearer the first: its pose, whole");
            p = StateView3D.Pose.Interpolate(right, left, 0.6f);
            Assert.AreEqual(-Vector3.one, p.Scale, "nearer the second: its pose, whole");
            var same = StateView3D.Pose.Interpolate(right, new StateView3D.Pose(Vector3.right, Vector3.one * 3, Quaternion.identity), 0.5f);
            Assert.AreEqual(2f, same.Scale.x, 1e-5f, "one hand: blended as before");
            var sameNeg = StateView3D.Pose.Interpolate(
                new StateView3D.Pose(Vector3.zero, -Vector3.one, Quaternion.identity),
                new StateView3D.Pose(Vector3.right * 2f, -Vector3.one * 3f, Quaternion.identity), 0.5f);
            Assert.AreEqual(-2f, sameNeg.Scale.x, 1e-5f, "negative same-hand still blends");
            var snapped = StateView3D.Pose.Interpolate(right, new StateView3D.Pose(Vector3.right * 100f, Vector3.one * 500f, Quaternion.identity, snap: true), 0.4f);
            Assert.AreEqual(Vector3.one, snapped.Scale, "snap-only target snaps instead of blending");
        }

        [Test]
        public void AShearedFlatMatrixIsCollapsedWhileSolidNonUniformOnesAreNot()
        {
            // Ipiria m023 tongue element 108 pattern: normal-length columns flattened nearly onto a plane (|det| ~ 1e-9)
            var x = new float3(0.5f, 0f, 0f);
            var y = new float3(0f, 0.5f, 0f);
            var zFlat = new float3(0.5f, 0f, 1e-8f);
            float flatDet = math.dot(math.cross(x, y), zFlat);
            Assert.IsTrue(NativePose.IsCollapsed(x, y, zFlat, flatDet), "sheared-flat matrix must collapse");

            // Legitimate thin orthogonal bone (non-uniform scale, orthogonal): |det| == |x|*|y|*|z|
            var zThin = new float3(0f, 0f, 0.005f);
            float thinDet = math.dot(math.cross(x, y), zThin);
            Assert.IsFalse(NativePose.IsCollapsed(x, y, zThin, thinDet), "orthogonal thin bone stays solid");

            // Legitimate mirrored bone
            var zMir = new float3(0f, 0f, -0.2f);
            float mirDet = math.dot(math.cross(x, y), zMir);
            Assert.IsFalse(NativePose.IsCollapsed(x, y, zMir, mirDet), "mirrored solid bone stays solid");
        }

        [Test]
        public void AChildUnderACollapsedParentSnapsInLockstepWithoutExploding()
        {
            // Two-bone chain: parent (0) collapses from scale 0.2 to zero; child (1) sits 0.5 units away at scale 0.2.
            // Without SnapOnly propagation, parent lerps 0.2->0.001 while child lerps local scale 1->200 and local pos
            // 2.5->500, exploding global scale by ~50x and global position by ~50 units at t=0.5.
            var tasks = new NativeArray<LocalsTask>(1, Allocator.TempJob);
            var descs = new NativeArray<NativeBoneDesc>(2, Allocator.TempJob);
            var raw = new NativeArray<float>(32, Allocator.TempJob);
            var has = new NativeArray<byte>(2, Allocator.TempJob);
            var scratch = new NativeArray<float4x4>(2, Allocator.TempJob);
            var buf0 = new NativeArray<NativePose>(2, Allocator.TempJob);
            var buf1 = new NativeArray<NativePose>(2, Allocator.TempJob);
            var solidCounts = new NativeArray<int>(1, Allocator.TempJob);
            try
            {
                descs[0] = new NativeBoneDesc { Parent = -1, Element = 0, RestMatrix = float4x4.identity, RestPose = new NativePose(float3.zero, new float3(1f), quaternion.identity) };
                descs[1] = new NativeBoneDesc { Parent = 0, Element = 1, RestMatrix = float4x4.identity, RestPose = new NativePose(float3.zero, new float3(1f), quaternion.identity) };
                has[0] = 1; has[1] = 1;

                static void WriteDiag(NativeArray<float> arr, int idx, float s, float tx, float ty, float tz)
                {
                    int o = idx * 16;
                    for (int k = 0; k < 16; k++) arr[o + k] = 0f;
                    arr[o + 0] = s; arr[o + 5] = s; arr[o + 10] = s; arr[o + 15] = 1f;
                    arr[o + 12] = tx; arr[o + 13] = ty; arr[o + 14] = tz;
                }

                // Update A (buf0): both parent and child solid at scale 0.2
                WriteDiag(raw, 0, 0.2f, 0f, 0f, 0f);
                WriteDiag(raw, 1, 0.2f, 0f, 0.5f, 0f);
                tasks[0] = new LocalsTask { DescStart = 0, BoneCount = 2, RawStart = 0, ScratchStart = 0, WriteToBuf1 = 0 };
                new ComputeLocalsJob { Tasks = tasks, Descs = descs, RawMatrices = raw, HasElement = has, GlobalsScratch = scratch, Buf0 = buf0, Buf1 = buf1, SolidCounts = solidCounts }.Run(1);

                // Update B (buf1): parent collapses to 0, child stays at scale 0.2 (0.5 units above)
                WriteDiag(raw, 0, 0f, 0f, 0f, 0f);
                WriteDiag(raw, 1, 0.2f, 0f, 0.5f, 0f);
                tasks[0] = new LocalsTask { DescStart = 0, BoneCount = 2, RawStart = 0, ScratchStart = 0, WriteToBuf1 = 1 };
                new ComputeLocalsJob { Tasks = tasks, Descs = descs, RawMatrices = raw, HasElement = has, GlobalsScratch = scratch, Buf0 = buf0, Buf1 = buf1, SolidCounts = solidCounts }.Run(1);

                Assert.AreEqual(NativePose.SnapOnly, buf1[0].Solid, "collapsed parent is snap-only");
                Assert.AreEqual(NativePose.SnapOnly, buf1[1].Solid, "child under collapsed parent is also snap-only");

                for (float t = 0f; t <= 1f; t += 0.1f)
                {
                    var p = NativePose.Interpolate(buf0[0], buf1[0], t);
                    var c = NativePose.Interpolate(buf0[1], buf1[1], t);
                    float4x4 gp = float4x4.TRS(p.Position, p.Rotation, p.Scale);
                    float4x4 gc = math.mul(gp, float4x4.TRS(c.Position, c.Rotation, c.Scale));
                    float scaleX = math.length(gc.c0.xyz);
                    Assert.AreEqual(0.2f, scaleX, 1e-3f, $"child global scale never explodes at t={t}");
                    Assert.AreEqual(0.5f, gc.c3.y, 1e-3f, $"child global position never jumps at t={t}");
                }
            }
            finally
            {
                tasks.Dispose(); descs.Dispose(); raw.Dispose(); has.Dispose();
                scratch.Dispose(); buf0.Dispose(); buf1.Dispose(); solidCounts.Dispose();
            }
        }
    }
}
