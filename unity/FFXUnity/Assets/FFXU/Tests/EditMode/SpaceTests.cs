using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class SpaceTests
    {
        [Test]
        public void MirrorChangesOnlyPointX() => Assert.AreEqual(new Vector3(-2, 3, 4), Gd.Space.Point(new Vector3(2, 3, 4)));

        [Test]
        public void CameraWithIdentityWorldLooksDownMinusZ()
        {
            var (position, rotation) = Gd.Space.Camera(Matrix4x4.Translate(new Vector3(2, 3, 4)));
            Assert.AreEqual(new Vector3(-2, 3, 4), position);
            Assert.That(Vector3.Distance(rotation * Vector3.forward, Vector3.back), Is.LessThan(1e-5));
            Assert.That(Vector3.Distance(rotation * Vector3.up, Vector3.up), Is.LessThan(1e-5));
        }

        [Test]
        public void QuarterTurnAboutYMirrorsForwardToLeft()
        {
            var q = Quaternion.AngleAxis(90, Vector3.up);
            Assert.That(Vector3.Distance(Gd.Space.Rotation(q) * Vector3.forward, Vector3.left), Is.LessThan(1e-5));
            var m = Gd.Space.Matrix(Matrix4x4.TRS(new Vector3(2, 3, 4), q, Vector3.one));
            Assert.That(Vector3.Distance(m.MultiplyPoint3x4(Vector3.forward), new Vector3(-3, 3, 4)), Is.LessThan(1e-5));
        }
    }
}
