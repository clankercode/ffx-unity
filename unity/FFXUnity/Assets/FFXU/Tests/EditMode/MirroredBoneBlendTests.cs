// FFXU (lane B191, battle-models): a bone the game mirrors between two updates is never blended through its mirror
// image (the Ipiria's idle: four tail bones collapsed onto one point for a frame). Poses made here; no game data.
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;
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
        }
    }
}
