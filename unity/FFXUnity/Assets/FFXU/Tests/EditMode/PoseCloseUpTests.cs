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

        [Test]
        public void TheFacePointsTheOtherWayFromTheRootsForwardAsTheMeshSays()
        {
            // B225 review: the characters' bind pose is y-down, so the root is rolled half a turn about z and its forward
            // is the back of the head. The close-up took it for the front: every "behind" picture showed the face.
            Vector3 head = new(1, 2, 3);
            var root = new GameObject("root").transform;
            try
            {
                foreach (float yaw in new[] { 0f, 40f, 180f, -95f })
                {
                    root.SetPositionAndRotation(new Vector3(3, 0, -2), Quaternion.Euler(0, yaw, 180));
                    Vector3 facing = PoseSelfTest.FacingOf(root);
                    Assert.That(facing.y, Is.EqualTo(0).Within(1e-6f), "flat");
                    Assert.That(facing.magnitude, Is.EqualTo(1).Within(1e-6f));
                    Assert.That(Vector3.Dot(facing, root.forward), Is.LessThan(-.99f), "the root's back");
                    Assert.That(Vector3.Dot(facing, root.TransformDirection(Vector3.back)), Is.GreaterThan(.99f), "the -z the game builds its characters facing");
                    // the mesh's own word: a standing figure whose face and nose stand ahead of its neck
                    var points = new System.Collections.Generic.List<Vector3>();
                    for (int i = 0; i < 10; i++)
                    {
                        float y = -1.8f + i * .18f;                       // mesh space is y-down: the head at -1.8
                        points.Add(root.TransformPoint(new Vector3(-.1f, y, 0)));
                        points.Add(root.TransformPoint(new Vector3(.1f, y, 0)));
                        if (i == 0) points.Add(root.TransformPoint(new Vector3(0, y, -.12f)));   // the nose
                    }
                    Vector3 ahead = PoseSelfTest.AheadOfNeck(points);
                    Assert.That(Vector3.Dot(ahead.normalized, facing), Is.GreaterThan(.99f), "the mesh says the same way");
                    Assert.That(PoseSelfTest.AheadOfNeck(points).y, Is.EqualTo(0).Within(1e-6f));
                    foreach (float turn in new[] { 180f, 150f, 210f })
                    {
                        var eye = PoseSelfTest.CloseUpFrom(head, facing, 2, turn, .5f);
                        var offset = PoseSelfTest.Offset(eye, head, facing);
                        Assert.That(offset.Along, Is.LessThan(0), "turn {0}: behind the head", turn);
                        Assert.That(offset.Above, Is.GreaterThan(0), "turn {0}: above it", turn);
                    }
                    foreach (float turn in new[] { 0f, 30f, -45f })
                        Assert.That(PoseSelfTest.Offset(PoseSelfTest.CloseUpFrom(head, facing, 2, turn, .1f), head, facing).Along,
                            Is.GreaterThan(0), "turn {0}: in front", turn);
                    Assert.That(PoseSelfTest.Offset(PoseSelfTest.CloseUpFrom(head, facing, 2, 180, 0), head, facing).Above,
                        Is.EqualTo(0).Within(1e-6f), "no lift: level with the head");
                    Assert.That(PoseSelfTest.AheadOfNeck(new Vector3[0]), Is.EqualTo(Vector3.zero), "nothing to read");
                }
            }
            finally { Object.DestroyImmediate(root.gameObject); }
        }

        [Test]
        public void ACoverHoldsTheCloseUpForTwentySecondsFromTheFirstFrameItIsSeen()
        {
            // B227 review: the wait was counted from -1, so a cover first seen 19 s or more after the player started let
            // the close-up go at once, under the fade it was to miss.
            double since = -1;
            Assert.That(PoseSelfTest.CloseUpWaits(true, 37.0, ref since), Is.True, "a cover first seen late still holds the close-up");
            Assert.That(since, Is.EqualTo(37.0), "the wait is counted from the first sight");
            Assert.That(PoseSelfTest.CloseUpWaits(true, 56.9, ref since), Is.True, "held just before the 20 s");
            Assert.That(PoseSelfTest.CloseUpWaits(true, 57.0, ref since), Is.False, "held for 20 s at most");
            Assert.That(PoseSelfTest.CloseUpWaits(false, 5.0, ref since), Is.False, "a clear screen never waits");
            Assert.That(since, Is.EqualTo(37.0), "the first sight is kept for the log line");
        }

        [Test]
        public void ACoverOutlastingTheWatchWaitsWithinTheBoundAndThenFailsInsteadOfPassingWithoutACloseUp()
        {
            // Lane B230 (e): before this fix Watch ended as PASS as soon as now - _entered > _watch without checking
            // _closeUpWait or _closing, so a cover outlasting the watch silently passed without taking a close-up.
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(false, false, false, true, false, true, now: 5.0, waitStart: 1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Continue),
                "watch still running");

            // Cover still up after watch elapsed, within the 20 s wait bound -> wait for it to clear.
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, true, false, true, now: 7.0, waitStart: 1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Wait),
                "waits past watch end while cover is within 20 s bound");
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, true, false, true, now: 20.9, waitStart: 1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Wait),
                "still waits just before the 20 s bound");

            // Cover outlasted both the watch and the 20 s bound without a close-up -> FAIL (never PASS).
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, true, false, true, now: 21.0, waitStart: 1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.FailCover),
                "fails once the cover outlasts the 20 s bound");

            // If the cover clears before the bound expires, Watch waits so TryCloseUp can fire, waits while _closing,
            // and then passes once the close-up finishes.
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, true, false, false, now: 8.0, waitStart: 1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Wait),
                "waits on the frame the cover clears so TryCloseUp runs");
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, true, false, true, false, now: 8.1, waitStart: -1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Wait),
                "waits while CloseUpShots coroutine is running");
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, false, true, false, now: 8.5, waitStart: -1.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Pass),
                "passes once the close-up has finished");

            // A run that already took a close-up earlier in the watch passes when the watch ends.
            Assert.That(
                PoseSelfTest.EvaluateWatchEnd(true, false, false, true, true, true, now: 7.0, waitStart: 6.0),
                Is.EqualTo(PoseSelfTest.WatchEndOutcome.Pass),
                "does not fail on a later fade when a close-up was already taken");
        }
    }
}
