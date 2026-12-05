using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>Lane B39: the game's direction for a first-person view's yaw, and back.</summary>
    public sealed class FirstPersonTurnTests
    {
        private static Vector2 ViewForward(float yaw) => new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));

        [Test]
        public void TheHeadingFacesWhereTheViewLooks([Values(0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f, 359f)] float yaw)
        {
            // the view looks along (sin ψ, cos ψ); the game's direction θ walks along (cos θ, sin θ) on Unity's x, z
            float heading = CameraMath.HeadingForViewYaw(yaw);
            var walk = CameraMath.HeadingDirection(heading);
            Assert.That(Vector2.Angle(walk, ViewForward(yaw)), Is.LessThan(.01f), $"yaw {yaw}: heading {heading}");
            Assert.That(heading, Is.InRange(-Mathf.PI, Mathf.PI));
        }

        [Test]
        public void TheGamesWalkAtTheHeadingGoesWhereTheViewLooks([Values(0f, 30f, 90f, 200f, 300f)] float yaw)
        {
            // the game moves a character by (cos θ, 0, sin θ) per unit of speed (Ch_CalcMain, +0x168); taken through the
            // drawn world's own mapping, that step must point along the view (not mirrored, not a quarter off)
            float heading = CameraMath.HeadingForViewYaw(yaw);
            var from = FFXU.Runtime.GameStateView.FieldPoint(Vector3.zero);
            var to = FFXU.Runtime.GameStateView.FieldPoint(new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading)));
            var step = new Vector2(to.x - from.x, to.z - from.z);
            Assert.That(Vector2.Angle(step, ViewForward(yaw)), Is.LessThan(.01f), $"yaw {yaw}: step {step}");
        }

        [Test]
        public void TheEyeBoneIsTheHighestTheSkinFollows()
        {
            // Tidus standing (live, save 7): skull 15.9, an unskinned element 21.9, shoulders 14.7
            var heights = new[] { 0f, 14.7f, 15.9f, 21.9f, 12f };
            var used = new[] { true, true, true, false, true };
            Assert.That(CameraMath.HighestUsedBone(heights, heights.Length, used), Is.EqualTo(2));
            // lying or swimming the skull is no longer highest: the highest skinned bone still wins, never the unused one
            Assert.That(CameraMath.HighestUsedBone(new[] { 3f, 9f, 4f, 30f }, 4, new[] { true, true, true, false }), Is.EqualTo(1));
            Assert.That(CameraMath.HighestUsedBone(heights, heights.Length, new bool[5]), Is.EqualTo(-1));
            // a skin mask shorter than the snapshot's elements (a model drawn with fewer): only the known ones count
            Assert.That(CameraMath.HighestUsedBone(heights, heights.Length, new[] { true, true }), Is.EqualTo(1));
        }

        [Test]
        public void TheViewYawComesBackFromTheHeading([Values(-3f, -1.5f, 0f, .7f, 3.1f)] float heading)
        {
            float yaw = CameraMath.ViewYawForHeading(heading);
            Assert.That(CameraMath.HeadingGap(CameraMath.HeadingForViewYaw(yaw), heading), Is.LessThan(.01f));
        }

        [Test]
        public void AnglesWrapIntoOneTurn()
        {
            Assert.That(CameraMath.WrapRadians(3 * Mathf.PI - .5f), Is.EqualTo(Mathf.PI - .5f).Within(1e-4));
            Assert.That(CameraMath.WrapRadians(-Mathf.PI), Is.EqualTo(Mathf.PI).Within(1e-5));
            Assert.That(CameraMath.WrapRadians(float.NaN), Is.EqualTo(0));
            Assert.That(CameraMath.HeadingGap(3.1f, -3.1f), Is.EqualTo((2 * Mathf.PI - 6.2f) * Mathf.Rad2Deg).Within(1e-3));
        }

        [Test]
        public void TurningTheViewAQuarterTurnsTheHeadingAQuarter()
        {
            // the mouse to the right raises the yaw (CameraModes.Look); the heading follows a quarter turn too
            float a = CameraMath.HeadingForViewYaw(10), b = CameraMath.HeadingForViewYaw(100);
            Assert.That(CameraMath.HeadingGap(a, b), Is.EqualTo(90).Within(.01f));
        }
    }
}
