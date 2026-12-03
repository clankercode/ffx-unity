using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class SpaceTests
    {
        private static void Near(Vector3 expected, Vector3 actual) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(1e-4f), $"expected {expected:F5}, got {actual:F5}");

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

        /// <summary>
        /// By hand: a quarter turn about z takes game x to game y. Mirrored, Unity's -x (game x) must go to
        /// Unity y, which is a quarter turn the other way: (0, 0, -sin 45, cos 45), the z sign flipped.
        /// About x nothing changes (y and z are not mirrored).
        /// </summary>
        [Test]
        public void QuarterTurnsAboutZFlipAndAboutXKeep()
        {
            var z = Gd.Space.Rotation(Quaternion.AngleAxis(90, Vector3.forward));
            Near(Vector3.up, z * Vector3.left);
            Near(new Vector3(0, 0, -Mathf.Sin(Mathf.PI / 4)), new Vector3(z.x, z.y, z.z));
            var x = Gd.Space.Rotation(Quaternion.AngleAxis(90, Vector3.right));
            Near(Vector3.forward, x * Vector3.up);
        }

        /// <summary>Any rotation and transform commute with the mirror: convert-then-apply equals apply-then-convert.</summary>
        [Test]
        public void RotationAndMatrixCommuteWithTheMirror()
        {
            var q = Quaternion.AngleAxis(70, new Vector3(1, 2, 3).normalized);
            var p = new Vector3(0.3f, -1.2f, 2.5f);
            Near(Gd.Space.Point(q * p), Gd.Space.Rotation(q) * Gd.Space.Point(p));
            var game = Matrix4x4.TRS(new Vector3(7, -2, 5), q, new Vector3(1, 2, 0.5f));
            Near(Gd.Space.Point(game.MultiplyPoint3x4(p)), Gd.Space.Matrix(game).MultiplyPoint3x4(Gd.Space.Point(p)));
            var unity = Matrix4x4.TRS(Gd.Space.Point(new Vector3(7, -2, 5)), Gd.Space.Rotation(q), new Vector3(1, 2, 0.5f));
            for (int i = 0; i < 16; i++) Assert.AreEqual(unity[i], Gd.Space.Matrix(game)[i], 1e-5f);
        }

        /// <summary>
        /// By hand: a game camera at (5, 1, 0) turned a quarter about y looks along game -x (its back axis is
        /// game +x). Mirrored it stands at (-5, 1, 0) and looks along Unity +x, up still up.
        /// </summary>
        [Test]
        public void TurnedCameraLooksAlongTheMirroredDirection()
        {
            var world = Matrix4x4.TRS(new Vector3(5, 1, 0), Quaternion.AngleAxis(90, Vector3.up), Vector3.one);
            var (position, rotation) = Gd.Space.Camera(world);
            Near(new Vector3(-5, 1, 0), position);
            Near(Vector3.right, rotation * Vector3.forward);
            Near(Vector3.up, rotation * Vector3.up);
        }

        /// <summary>
        /// The snapshot's camera layout [Y.x Y.y Y.z X.x | Z.x Z.y Z.z X.y | P.x P.y P.z X.z] (render space): an
        /// identity basis at (2, 3, 4) is a Unity camera at (-2, 3, 4) looking along -z.
        /// </summary>
        [Test]
        public void SnapshotCameraLayoutDecodes()
        {
            var w = new float[] { 0, 1, 0, 1, 0, 0, 1, 0, 2, 3, 4, 0 };
            var t = GameStateView.CameraTransform(w);
            Near(new Vector3(-2, 3, 4), t.Origin);
            Near(Vector3.back, t.Rotation * Vector3.forward);
            Near(Vector3.up, t.Rotation * Vector3.up);
        }
    }
}
