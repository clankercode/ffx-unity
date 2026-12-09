// FFXU (lane B191, battle-models): a bone the game mirrors between two updates is never blended through its mirror
// image (the Ipiria's idle: four tail bones collapsed onto one point for a frame). Poses made here; no game data.
#nullable enable
using FFXU.Runtime;
using FFXU.Runtime.Animation;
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

        // ---- lane B203 (retarget-snap): shared PoseBlend helper across RetargetJob, DecodeMatrix, ReserveIdle, Pose ----

        [Test]
        public void RetargetBlendSnapsMirroredElementAndBlendsSameHand()
        {
            var right = new RetargetElement { Position = new float3(1f, 2f, 3f), Rotation = quaternion.identity, Scale = new float3(1f, 1f, 1f), Has = 1 };
            var left = new RetargetElement { Position = new float3(1f, 2f, 5f), Rotation = Turn, Scale = new float3(-1f, -1f, -1f), Has = 1 };
            for (float t = 0f; t <= 1f; t += 0.125f)
            {
                var p = RetargetJob.Blend(right, left, t, false, out bool snapped);
                Assert.IsTrue(snapped, $"opposite-hand retarget element must snap at t={t}");
                float size = math.abs(p.Scale.x * p.Scale.y * p.Scale.z);
                Assert.AreEqual(1f, size, 1e-5f, $"scale must not collapse through zero at t={t}");
                var expected = t < 0.5f ? right : left;
                Assert.AreEqual(expected.Position, p.Position, $"snapped position at t={t}");
                Assert.AreEqual(expected.Rotation, p.Rotation, $"snapped rotation at t={t}");
            }

            // Same negative hand still blends smoothly.
            var negA = new RetargetElement { Position = new float3(0f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(-1f, -1f, -1f), Has = 1 };
            var negB = new RetargetElement { Position = new float3(2f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(-3f, -3f, -3f), Has = 1 };
            var negMid = RetargetJob.Blend(negA, negB, 0.5f, false, out bool negSnapped);
            Assert.IsFalse(negSnapped, "same negative hand blends");
            Assert.AreEqual(1f, negMid.Position.x, 1e-5f);
            Assert.AreEqual(-2f, negMid.Scale.x, 1e-5f);

            // Hidden or Snap-marked endpoint snaps to nearer update.
            var hidden = new RetargetElement { Position = new float3(9f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(StateView3D.BoneDriver.HiddenScale), Has = 1, Hidden = 1, Snap = 1 };
            var hBefore = RetargetJob.Blend(right, hidden, 0.25f, false, out bool hSnap1);
            var hAfter = RetargetJob.Blend(right, hidden, 0.75f, false, out bool hSnap2);
            Assert.IsTrue(hSnap1 && hSnap2);
            Assert.AreEqual(0, hBefore.Hidden, "nearer solid update stays visible");
            Assert.AreEqual(1, hAfter.Hidden, "nearer hidden update hides");
        }

        [Test]
        public void RetargetDecodeCollapsesShearedFlatMatrixAndMarksSmallDetSnap()
        {
            // Sheared-flat matrix (Ipiria m023 tongue element 108 pattern): |det| ~ 1e-9 > 1e-10
            var flat = DecodeRetargetElementsJob.DecodeMatrix(
                0.5f, 0f, 0f,
                0f, 0.5f, 0f,
                0.5f, 0f, 1e-8f,
                1f, 2f, 3f, 1f);
            Assert.AreEqual(1, flat.Has);
            Assert.AreEqual(1, flat.Hidden, "sheared-flat matrix collapses to Hidden");
            Assert.AreEqual(1, flat.Snap, "collapsed element is Snap");

            // Legitimate thin orthogonal bone (|det| = 0.5 * 0.5 * 0.005 = 1.25e-3 > BlendMinDet): solid, not Snap
            var thin = DecodeRetargetElementsJob.DecodeMatrix(
                0.5f, 0f, 0f,
                0f, 0.5f, 0f,
                0f, 0f, 0.005f,
                1f, 2f, 3f, 1f);
            Assert.AreEqual(0, thin.Hidden, "orthogonal thin bone stays visible");
            Assert.AreEqual(0, thin.Snap, "det > BlendMinDet stays blendable");

            // Tiny orthogonal bone (|det| = 1e-8 <= BlendMinDet): visible, but marked Snap
            var tiny = DecodeRetargetElementsJob.DecodeMatrix(
                0.002f, 0f, 0f,
                0f, 0.002f, 0f,
                0f, 0f, 0.0025f,
                1f, 2f, 3f, 1f);
            Assert.AreEqual(0, tiny.Hidden, "orthogonal tiny bone stays visible");
            Assert.AreEqual(1, tiny.Snap, "det <= BlendMinDet must snap");

            // Mirrored solid bone: visible, negative scale
            var mir = DecodeRetargetElementsJob.DecodeMatrix(
                0.5f, 0f, 0f,
                0f, 0.5f, 0f,
                0f, 0f, -0.2f,
                1f, 2f, 3f, 1f);
            Assert.AreEqual(0, mir.Hidden);
            Assert.AreEqual(0, mir.Snap);
            Assert.Less(mir.Scale.x * mir.Scale.y * mir.Scale.z, 0f, "mirrored bone keeps negative scale");
        }

        [Test]
        public void RetargetJobSnapsMirroredAndCollapsedParentChildInLockstep()
        {
            // Two-bone parent/child chain through DecodeRetargetElementsJob + RetargetJob:
            // (1) Mirrored parent+child snap across t=0..1 without scale collapse or quaternion spin.
            // (2) Collapsed parent (0.2 -> 0) with solid child (0.2) snaps parent and child in lockstep without
            //     exploding, and marks Output SnapOnly so BodyOverride blends also snap.
            // (3) Permanently hidden parent (0 -> 0) with solid independent child still blends the child smoothly.
            var decodeTasks = new NativeArray<RetargetDecodeTask>(1, Allocator.TempJob);
            var raw = new NativeArray<float>(32, Allocator.TempJob);
            var has = new NativeArray<byte>(2, Allocator.TempJob);
            var buf0 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var buf1 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var tasks = new NativeArray<RetargetTask>(1, Allocator.TempJob);
            var bones = new NativeArray<RetargetBone>(2, Allocator.TempJob);
            var overrides = new NativeArray<NativePose>(2, Allocator.TempJob);
            var gRot = new NativeArray<quaternion>(2, Allocator.TempJob);
            var gPos = new NativeArray<float3>(2, Allocator.TempJob);
            var gScale = new NativeArray<float3>(2, Allocator.TempJob);
            var output = new NativeArray<NativePose>(2, Allocator.TempJob);
            var transSnap = new NativeArray<byte>(2, Allocator.TempJob);
            try
            {
                has[0] = 1; has[1] = 1;
                bones[0] = new RetargetBone
                {
                    Parent = -1, Slot = 0, AimSlot = -1, Offset = quaternion.identity,
                    RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 1, PositionScale = 1f, ScaleFromGame = 1, FollowBone = -1,
                };
                bones[1] = new RetargetBone
                {
                    Parent = 0, Slot = 1, AimSlot = -1, Offset = quaternion.identity,
                    RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 1, PositionScale = 1f, ScaleFromGame = 1, FollowBone = -1,
                };
                overrides[0] = new NativePose(float3.zero, new float3(1f), quaternion.identity);
                overrides[1] = new NativePose(float3.zero, new float3(1f), quaternion.identity);

                static void WriteMat(NativeArray<float> arr, int idx, float sx, float sy, float sz, float tx, float ty, float tz)
                {
                    int o = idx * 16;
                    for (int k = 0; k < 16; k++) arr[o + k] = 0f;
                    arr[o + 0] = sx; arr[o + 5] = sy; arr[o + 10] = sz; arr[o + 15] = 1f;
                    arr[o + 12] = tx; arr[o + 13] = ty; arr[o + 14] = tz;
                }

                void Decode(byte toBuf1)
                {
                    decodeTasks[0] = new RetargetDecodeTask { ElementStart = 0, ElementCount = 2, RawStart = 0, WriteToBuf1 = toBuf1 };
                    new DecodeRetargetElementsJob { Tasks = decodeTasks, RawMatrices = raw, HasElement = has, Buf0 = buf0, Buf1 = buf1 }.Run(1);
                }

                void RunRetarget(float alpha, int overrideOffset = -1, float overrideWeight = 0f)
                {
                    tasks[0] = new RetargetTask
                    {
                        BoneStart = 0, BoneCount = 2, ElementStart = 0, ElementCount = 2,
                        Alpha = alpha, PresentInBuf1 = 1, Blend = 1, ShrinkHidden = 1,
                        AlignRotation = quaternion.identity, AlignScale = 1f, AlignOffset = float3.zero,
                        OverrideOffset = overrideOffset, OverrideWeight = overrideWeight,
                    };
                    new RetargetJob
                    {
                        Tasks = tasks, Bones = bones, Buf0 = buf0, Buf1 = buf1, OverridePoses = overrides,
                        GlobalRotation = gRot, GlobalPosition = gPos, GlobalScale = gScale, Output = output, TransSnap = transSnap,
                    }.Run(1);
                }

                // (1) Mirrored parent (+0.2 -> -0.2) and child (+0.2 -> -0.2)
                WriteMat(raw, 0, 0.2f, 0.2f, 0.2f, 0f, 0f, 0f);
                WriteMat(raw, 1, 0.2f, 0.2f, 0.2f, 0f, 0.5f, 0f);
                Decode(0);
                WriteMat(raw, 0, -0.2f, 0.2f, 0.2f, 0f, 0f, 1f);
                WriteMat(raw, 1, -0.2f, 0.2f, 0.2f, 0f, 0.5f, 1f);
                Decode(1);

                for (float t = 0f; t <= 1f; t += 0.1f)
                {
                    RunRetarget(t);
                    float pSize = math.abs(gScale[0].x * gScale[0].y * gScale[0].z);
                    float cSize = math.abs(gScale[1].x * gScale[1].y * gScale[1].z);
                    Assert.AreEqual(0.008f, pSize, 1e-5f, $"mirrored parent keeps size at t={t}");
                    Assert.AreEqual(0.008f, cSize, 1e-5f, $"mirrored child keeps size at t={t}");
                }

                // (2) Collapsed parent (0.2 -> 0) with solid child (0.2 at y=0.5)
                WriteMat(raw, 0, 0.2f, 0.2f, 0.2f, 0f, 0f, 0f);
                WriteMat(raw, 1, 0.2f, 0.2f, 0.2f, 0f, 0.5f, 0f);
                Decode(0);
                WriteMat(raw, 0, 0f, 0f, 0f, 0f, 0f, 0f);
                WriteMat(raw, 1, 0.2f, 0.2f, 0.2f, 0f, 0.5f, 0f);
                Decode(1);

                for (float t = 0f; t <= 1f; t += 0.1f)
                {
                    RunRetarget(t);
                    Assert.AreEqual(NativePose.SnapOnly, output[0].Solid, $"collapsed parent Output is SnapOnly at t={t}");
                    Assert.AreEqual(NativePose.SnapOnly, output[1].Solid, $"child under collapsed parent Output is SnapOnly at t={t}");
                    // Compose parent * child local Output (as Unity does)
                    float4x4 gp = float4x4.TRS(output[0].Position, output[0].Rotation, output[0].Scale);
                    float4x4 gc = math.mul(gp, float4x4.TRS(output[1].Position, output[1].Rotation, output[1].Scale));
                    Assert.AreEqual(0.2f, math.length(gc.c0.xyz), 1e-3f, $"child global scale never explodes at t={t}");
                    // BodyOverride blend against output[1] must snap rather than lerping 200 -> 1
                    var ovBlended = NativePose.Interpolate(output[1], overrides[1], 0.4f);
                    Assert.AreEqual(output[1].Scale, ovBlended.Scale, $"BodyOverride snaps SnapOnly child at t={t}");
                }

                // (3) Permanently hidden parent (0 -> 0) with solid independent child moving z: 1 -> 3 (non-identity!)
                WriteMat(raw, 0, 0f, 0f, 0f, 0f, 0f, 0f);
                WriteMat(raw, 1, 1f, 1f, 1f, 0f, 0f, 1f);
                Decode(0);
                WriteMat(raw, 0, 0f, 0f, 0f, 0f, 0f, 0f);
                WriteMat(raw, 1, 1f, 1f, 1f, 0f, 0f, 3f);
                Decode(1);
                RunRetarget(0.25f);
                Assert.AreEqual(1.5f, gPos[1].z, 1e-4f, "solid child under permanently hidden parent still blends smoothly");
                Assert.AreEqual(NativePose.SnapOnly, output[1].Solid, "Output still SnapOnly for BodyOverride safety");
            }
            finally
            {
                decodeTasks.Dispose(); raw.Dispose(); has.Dispose(); buf0.Dispose(); buf1.Dispose();
                tasks.Dispose(); bones.Dispose(); overrides.Dispose();
                gRot.Dispose(); gPos.Dispose(); gScale.Dispose(); output.Dispose(); transSnap.Dispose();
            }
        }

        [Test]
        public void RetargetJobAimDirectionSnapsAcrossHandFlip()
        {
            var buf0 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var buf1 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var tasks = new NativeArray<RetargetTask>(1, Allocator.TempJob);
            var bones = new NativeArray<RetargetBone>(2, Allocator.TempJob);
            var overrides = new NativeArray<NativePose>(1, Allocator.TempJob);
            var gRot = new NativeArray<quaternion>(2, Allocator.TempJob);
            var gPos = new NativeArray<float3>(2, Allocator.TempJob);
            var gScale = new NativeArray<float3>(2, Allocator.TempJob);
            var output = new NativeArray<NativePose>(2, Allocator.TempJob);
            var transSnap = new NativeArray<byte>(2, Allocator.TempJob);
            try
            {
                bones[0] = new RetargetBone
                {
                    Parent = -1, Slot = 0, AimSlot = 1, AimLocal = new float3(0f, 1f, 0f),
                    Offset = quaternion.identity, RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 1, PositionScale = 1f, ScaleFromGame = 0, FollowBone = -1,
                };
                bones[1] = new RetargetBone
                {
                    Parent = 0, Slot = 1, AimSlot = -1,
                    Offset = quaternion.identity, RestPosition = new float3(0f, 1f, 0f),
                    RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 0, PositionScale = 1f, ScaleFromGame = 0, FollowBone = -1,
                };
                // Past: right-handed, aiming +Y; Present: left-handed (mirrored), aiming +X
                buf0[0] = new RetargetElement { Position = float3.zero, Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf0[1] = new RetargetElement { Position = new float3(0f, 1f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf1[0] = new RetargetElement { Position = float3.zero, Rotation = Turn, Scale = new float3(-1f), Has = 1 };
                buf1[1] = new RetargetElement { Position = new float3(1f, 0f, 0f), Rotation = Turn, Scale = new float3(-1f), Has = 1 };

                void RunAt(float alpha)
                {
                    tasks[0] = new RetargetTask
                    {
                        BoneStart = 0, BoneCount = 2, ElementStart = 0, ElementCount = 2,
                        Alpha = alpha, PresentInBuf1 = 1, Blend = 1, ShrinkHidden = 0,
                        AlignRotation = quaternion.identity, AlignScale = 1f, AlignOffset = float3.zero,
                        OverrideOffset = -1,
                    };
                    new RetargetJob
                    {
                        Tasks = tasks, Bones = bones, Buf0 = buf0, Buf1 = buf1, OverridePoses = overrides,
                        GlobalRotation = gRot, GlobalPosition = gPos, GlobalScale = gScale, Output = output, TransSnap = transSnap,
                    }.Run(1);
                }

                RunAt(0f);
                var rotStart = gRot[0];
                RunAt(1f);
                var rotEnd = gRot[0];

                RunAt(0.25f);
                Assert.That(Quaternion.Angle(gRot[0], rotStart), Is.LessThan(1e-3f), "nearer past: aimed bone snaps to past");
                RunAt(0.75f);
                Assert.That(Quaternion.Angle(gRot[0], rotEnd), Is.LessThan(1e-3f), "nearer present: aimed bone snaps to present");

                // Asymmetric case: base slot is solid moving x: 0 -> 10, while aimSlot mirrors (+1 -> -1)
                // directly +Y above base in both updates. True aim direction is +Y throughout; subtracting a
                // lerped base from a snapped aim would whip by ~68 deg without same-update base matching.
                buf0[0] = new RetargetElement { Position = new float3(0f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf0[1] = new RetargetElement { Position = new float3(0f, 1f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf1[0] = new RetargetElement { Position = new float3(10f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf1[1] = new RetargetElement { Position = new float3(10f, 1f, 0f), Rotation = quaternion.identity, Scale = new float3(-1f), Has = 1 };

                RunAt(0.25f);
                Assert.That(Quaternion.Angle(gRot[0], Quaternion.identity), Is.LessThan(1e-3f), "asymmetric aim snap at t=0.25 keeps +Y aim");
                RunAt(0.75f);
                Assert.That(Quaternion.Angle(gRot[0], Quaternion.identity), Is.LessThan(1e-3f), "asymmetric aim snap at t=0.75 keeps +Y aim");
            }
            finally
            {
                buf0.Dispose(); buf1.Dispose(); tasks.Dispose(); bones.Dispose(); overrides.Dispose();
                gRot.Dispose(); gPos.Dispose(); gScale.Dispose(); output.Dispose(); transSnap.Dispose();
            }
        }

        [Test]
        public void RetargetJobPropagatesTransSnapForAsymmetricMirroredTinyAndShrinkHiddenOff()
        {
            var buf0 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var buf1 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var tasks = new NativeArray<RetargetTask>(1, Allocator.TempJob);
            var bones = new NativeArray<RetargetBone>(2, Allocator.TempJob);
            var overrides = new NativeArray<NativePose>(1, Allocator.TempJob);
            var gRot = new NativeArray<quaternion>(2, Allocator.TempJob);
            var gPos = new NativeArray<float3>(2, Allocator.TempJob);
            var gScale = new NativeArray<float3>(2, Allocator.TempJob);
            var output = new NativeArray<NativePose>(2, Allocator.TempJob);
            var transSnap = new NativeArray<byte>(2, Allocator.TempJob);
            try
            {
                bones[0] = new RetargetBone
                {
                    Parent = -1, Slot = 0, AimSlot = -1, Offset = quaternion.identity,
                    RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 1, PositionScale = 1f, ScaleFromGame = 1, FollowBone = -1,
                };
                bones[1] = new RetargetBone
                {
                    Parent = 0, Slot = 1, AimSlot = -1, Offset = quaternion.identity,
                    RestRotation = quaternion.identity, RestScale = new float3(1f),
                    PositionFromGame = 1, PositionScale = 1f, ScaleFromGame = 1, FollowBone = -1,
                };

                void RunAt(float alpha, byte shrinkHidden)
                {
                    tasks[0] = new RetargetTask
                    {
                        BoneStart = 0, BoneCount = 2, ElementStart = 0, ElementCount = 2,
                        Alpha = alpha, PresentInBuf1 = 1, Blend = 1, ShrinkHidden = shrinkHidden,
                        AlignRotation = quaternion.identity, AlignScale = 1f, AlignOffset = float3.zero,
                        OverrideOffset = -1,
                    };
                    new RetargetJob
                    {
                        Tasks = tasks, Bones = bones, Buf0 = buf0, Buf1 = buf1, OverridePoses = overrides,
                        GlobalRotation = gRot, GlobalPosition = gPos, GlobalScale = gScale, Output = output, TransSnap = transSnap,
                    }.Run(1);
                }

                // (a) Mirrored parent (+0.2 -> -0.2), same-hand moving child (z: 1 -> 3): child snaps in lockstep
                buf0[0] = new RetargetElement { Position = float3.zero, Rotation = quaternion.identity, Scale = new float3(0.2f), Has = 1 };
                buf1[0] = new RetargetElement { Position = float3.zero, Rotation = Turn, Scale = new float3(-0.2f), Has = 1 };
                buf0[1] = new RetargetElement { Position = new float3(0f, 0f, 1f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf1[1] = new RetargetElement { Position = new float3(0f, 0f, 3f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                RunAt(0.25f, 1);
                Assert.AreEqual(1f, gPos[1].z, 1e-4f, "child under mirrored parent snaps to past at t=0.25");
                RunAt(0.75f, 1);
                Assert.AreEqual(3f, gPos[1].z, 1e-4f, "child under mirrored parent snaps to present at t=0.75");

                // (b) Tiny visible parent (Hidden=0, Snap=1 on both updates) with same-hand moving child
                buf0[0] = new RetargetElement { Position = new float3(1f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(0.005f), Has = 1, Hidden = 0, Snap = 1 };
                buf1[0] = new RetargetElement { Position = new float3(3f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(0.005f), Has = 1, Hidden = 0, Snap = 1 };
                RunAt(0.25f, 1);
                Assert.AreEqual(1f, gPos[1].z, 1e-4f, "child under tiny Snap=1 parent snaps to past at t=0.25");
                RunAt(0.75f, 1);
                Assert.AreEqual(3f, gPos[1].z, 1e-4f, "child under tiny Snap=1 parent snaps to present at t=0.75");

                // (c) ShrinkHidden=0 (replacement rig): parent transitions solid -> hidden, child snaps in lockstep
                buf0[0] = new RetargetElement { Position = new float3(1f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1, Hidden = 0, Snap = 0 };
                buf1[0] = new RetargetElement { Position = new float3(3f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(StateView3D.BoneDriver.HiddenScale), Has = 1, Hidden = 1, Snap = 1 };
                RunAt(0.25f, 0);
                Assert.AreEqual(1f, gPos[0].x, 1e-4f, "ShrinkHidden=0 parent stays at past when t=0.25");
                Assert.AreEqual(1f, gPos[1].z, 1e-4f, "ShrinkHidden=0 child snaps to past when t=0.25");
                RunAt(0.75f, 0);
                Assert.AreEqual(0f, gPos[0].x, 1e-4f, "ShrinkHidden=0 parent falls back to rest when t=0.75");
                Assert.AreEqual(3f, gPos[1].z, 1e-4f, "ShrinkHidden=0 child snaps to present when t=0.75");
            }
            finally
            {
                buf0.Dispose(); buf1.Dispose(); tasks.Dispose(); bones.Dispose(); overrides.Dispose();
                gRot.Dispose(); gPos.Dispose(); gScale.Dispose(); output.Dispose(); transSnap.Dispose();
            }
        }

        /// <summary>
        /// B203 review: the snap marks are per bone for any skeleton size. A replacement (ShrinkHidden off) whose root
        /// element the game keeps hidden on both updates, a chain of 300 rest bones under it, and at index 301 a solid
        /// bone that moves: it blends (the 256-bit register set made every bone past 256 under a hidden parent step at
        /// the update rate). When the root's element turns hidden this frame, the same far bone snaps with it.
        /// </summary>
        [Test]
        public void RetargetJobBlendsSolidBonesPast256UnderAHiddenRootAndStillPropagatesATransition()
        {
            const int n = 302;
            var buf0 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var buf1 = new NativeArray<RetargetElement>(2, Allocator.TempJob);
            var tasks = new NativeArray<RetargetTask>(1, Allocator.TempJob);
            var bones = new NativeArray<RetargetBone>(n, Allocator.TempJob);
            var overrides = new NativeArray<NativePose>(1, Allocator.TempJob);
            var gRot = new NativeArray<quaternion>(n, Allocator.TempJob);
            var gPos = new NativeArray<float3>(n, Allocator.TempJob);
            var gScale = new NativeArray<float3>(n, Allocator.TempJob);
            var output = new NativeArray<NativePose>(n, Allocator.TempJob);
            var transSnap = new NativeArray<byte>(n, Allocator.TempJob);
            try
            {
                for (int i = 0; i < n; i++)
                    bones[i] = new RetargetBone
                    {
                        Parent = i - 1, Slot = -1, AimSlot = -1, Offset = quaternion.identity,
                        RestRotation = quaternion.identity, RestScale = new float3(1f),
                        PositionScale = 1f, FollowBone = -1, FollowRotOffset = quaternion.identity,
                    };
                var root = bones[0]; root.Slot = 0; bones[0] = root;
                var far = bones[n - 1]; far.Slot = 1; far.PositionFromGame = 1; far.ScaleFromGame = 1; bones[n - 1] = far;
                var hidden = new RetargetElement
                {
                    Rotation = quaternion.identity, Scale = new float3(StateView3D.BoneDriver.HiddenScale), Has = 1, Hidden = 1, Snap = 1,
                };
                var solid = new RetargetElement { Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf0[1] = new RetargetElement { Position = new float3(1f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };
                buf1[1] = new RetargetElement { Position = new float3(3f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f), Has = 1 };

                float RunAt(float alpha)
                {
                    tasks[0] = new RetargetTask
                    {
                        BoneStart = 0, BoneCount = n, ElementStart = 0, ElementCount = 2,
                        Alpha = alpha, PresentInBuf1 = 1, Blend = 1, ShrinkHidden = 0,
                        AlignRotation = quaternion.identity, AlignScale = 1f, AlignOffset = float3.zero,
                        OverrideOffset = -1,
                    };
                    new RetargetJob
                    {
                        Tasks = tasks, Bones = bones, Buf0 = buf0, Buf1 = buf1, OverridePoses = overrides,
                        GlobalRotation = gRot, GlobalPosition = gPos, GlobalScale = gScale, Output = output, TransSnap = transSnap,
                    }.Run(1);
                    return gPos[n - 1].x;
                }

                // the root hidden on both updates: a permanent hide, not a transition; the far bone blends
                buf0[0] = hidden; buf1[0] = hidden;
                Assert.AreEqual(1.5f, RunAt(0.25f), 1e-4f, "bone 301 under a permanently hidden root blends at t=0.25");
                Assert.AreEqual(2.5f, RunAt(0.75f), 1e-4f, "bone 301 under a permanently hidden root blends at t=0.75");

                // the root turns hidden this frame: a transition; the far bone snaps with it, past bone 256 too
                buf0[0] = solid; buf1[0] = hidden;
                Assert.AreEqual(1f, RunAt(0.25f), 1e-4f, "bone 301 snaps with its root's transition at t=0.25");
                Assert.AreEqual(3f, RunAt(0.75f), 1e-4f, "bone 301 snaps with its root's transition at t=0.75");
            }
            finally
            {
                buf0.Dispose(); buf1.Dispose(); tasks.Dispose(); bones.Dispose(); overrides.Dispose();
                gRot.Dispose(); gPos.Dispose(); gScale.Dispose(); output.Dispose(); transSnap.Dispose();
            }
        }

        [Test]
        public void ReserveIdleClipSnapsMirroredKeyframeAndBlendsSameHand()
        {
            // 2 frames, 3 bones: bone 0 flips +1 -> -1; bone 1 stays same negative hand (-1 -> -3);
            // bone 2 flips two axes (1,1,1) -> (-1,-1,1) (positive det on both, would still cross zero on X/Y).
            var vals = new float[2 * 3 * ReserveIdle.Clip.Stride];
            static void WriteKey(float[] v, int frame, int bone, Vector3 p, Quaternion r, Vector3 s)
            {
                int o = (frame * 3 + bone) * ReserveIdle.Clip.Stride;
                v[o + 0] = p.x; v[o + 1] = p.y; v[o + 2] = p.z;
                v[o + 3] = r.x; v[o + 4] = r.y; v[o + 5] = r.z; v[o + 6] = r.w;
                v[o + 7] = s.x; v[o + 8] = s.y; v[o + 9] = s.z;
            }
            WriteKey(vals, 0, 0, Vector3.zero, Quaternion.identity, Vector3.one);
            WriteKey(vals, 1, 0, Vector3.right, Quaternion.Euler(0f, 90f, 0f), -Vector3.one);
            WriteKey(vals, 0, 1, Vector3.zero, Quaternion.identity, -Vector3.one);
            WriteKey(vals, 1, 1, Vector3.right * 2f, Quaternion.identity, -Vector3.one * 3f);
            WriteKey(vals, 0, 2, Vector3.zero, Quaternion.identity, new Vector3(1f, 1f, 1f));
            WriteKey(vals, 1, 2, Vector3.up, Quaternion.identity, new Vector3(-1f, -1f, 1f));

            var clip = new ReserveIdle.Clip(2, 3, 1f, vals);
            clip.Sample(0, 0.25f, out var p0, out _, out var s0);
            Assert.AreEqual(Vector3.one, s0, "mirrored reserve-idle keyframe snaps to frame 0 at t=0.25");
            Assert.AreEqual(Vector3.zero, p0);
            clip.Sample(0, 0.5f, out var pMid, out _, out var sMid);
            Assert.AreEqual(1f, Mathf.Abs(sMid.x * sMid.y * sMid.z), 1e-5f, "never collapses at t=0.5");
            Assert.AreEqual(Vector3.right, pMid);

            clip.Sample(1, 0.5f, out var pSame, out _, out var sSame);
            Assert.AreEqual(1f, pSame.x, 1e-5f, "same negative hand blends position");
            Assert.AreEqual(-2f, sSame.x, 1e-5f, "same negative hand blends scale");

            clip.Sample(2, 0.5f, out _, out _, out var sTwo);
            Assert.AreEqual(1f, Mathf.Abs(sTwo.x * sTwo.y * sTwo.z), 1e-5f, "two-axis sign flip snaps instead of crossing zero");
        }

        [Test]
        public void StateView3DPoseFromBoneMatrixCollapsesShearedFlatAndPreservesTranslation()
        {
            var flat = new Matrix4x4(
                new Vector4(0.5f, 0f, 0f, 0f),
                new Vector4(0f, 0.5f, 0f, 0f),
                new Vector4(0.5f, 0f, 1e-8f, 0f),
                new Vector4(3f, 4f, 5f, 1f));
            var pFlat = StateView3D.Pose.FromBoneMatrix(flat);
            Assert.IsFalse(pFlat.Solid, "sheared-flat rigid/prop bone collapses");
            Assert.IsTrue(pFlat.Snap);
            Assert.AreEqual(new Vector3(3f, 4f, 5f), pFlat.Position, "hidden rigid part keeps its translation");

            var tiny = Matrix4x4.TRS(new Vector3(1f, 2f, 3f), Quaternion.identity, Vector3.one * 0.005f);
            var pTiny = StateView3D.Pose.FromBoneMatrix(tiny);
            Assert.IsTrue(pTiny.Solid, "orthogonal tiny bone stays solid");
            Assert.IsTrue(pTiny.Snap, "det <= BlendMinDet marks Snap");
        }
    }
}
