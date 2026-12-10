// FFXU (lane B225, hair-blend): the pose check's close-up camera stands where the owner's free camera does.
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class PoseCloseUpTests
    {
        [Test]
        public void TheCloseUpCameraStandsBehindAndAboveWhenAsked()
        {
            // the owner's view is from behind and above; without the options the framing is the old one
            Vector3 head = new(1, 2, 3), facing = Vector3.forward;
            Vector3 front = PoseSelfTest.CloseUpFrom(head, facing, 2, 0, .1f), back = PoseSelfTest.CloseUpFrom(head, facing, 2, 180, .1f);
            Assert.That((front - (head + facing * 2 + Vector3.up * .2f)).magnitude, Is.LessThan(1e-6f));
            Assert.That((back - (head - facing * 2 + Vector3.up * .2f)).magnitude, Is.LessThan(1e-6f));
            Vector3 above = PoseSelfTest.CloseUpFrom(head, facing, 2, 180, .5f);
            Assert.That(above.x, Is.EqualTo(head.x).Within(1e-6f), "straight behind");
            Assert.That(above.z, Is.EqualTo(head.z - 2).Within(1e-6f), "straight behind");
            Assert.That(Mathf.Atan2(above.y - head.y, 2) * Mathf.Rad2Deg, Is.EqualTo(26.57f).Within(.01f), "looking down");
            Vector3 side = PoseSelfTest.CloseUpFrom(head, facing, 2, 90, .1f);
            Assert.That(Vector3.Dot(side - head - Vector3.up * .2f, facing), Is.EqualTo(0).Within(1e-6f), "a quarter turn");
            Assert.That((side - head - Vector3.up * .2f).magnitude, Is.EqualTo(2).Within(1e-6f));
        }
    }
}
