using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B84 part 1: EditMode tests for damage-number placement (<see cref="BattleHudView.PlaceNumber"/>,
    /// <see cref="BattleHudView.ViewportBox"/>, <see cref="BattleHudView.PlaceFallback"/>): normal targets unchanged,
    /// off-screen targets clamped inside safe margins, behind-camera targets clamped to the true directional edge
    /// (never hidden or flipped), huge targets (Sin's Fin scale) placed on the visible renderer box rather than 14
    /// units above an underwater origin, and stacked numbers separated at clamped edges.
    /// </summary>
    public sealed class BattleDamageNumberTests
    {
        private static readonly Vector2 Panel = new Vector2(1280f, 720f);
        private static readonly Rect FullSafe = new Rect(0f, 0f, 1280f, 720f);
        private static readonly Vector2 LabelSize = new Vector2(60f, 42f);

        private static (GameObject Go, Camera Cam, RenderTexture Rt) MakeCamera(Vector3 pos, Quaternion rot, int w = 1280, int h = 720)
        {
            var go = new GameObject("damage-number-test-camera");
            go.transform.SetPositionAndRotation(pos, rot);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 45f;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 65536f;
            var rt = new RenderTexture(w, h, 0);
            cam.targetTexture = rt;
            return (go, cam, rt);
        }

        private static void DisposeCamera(GameObject go, Camera cam, RenderTexture rt)
        {
            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(go);
        }

        private static void AssertInsideSafe(Vector2 pos, Rect safe, Vector2 labelSize, string note)
        {
            float pad = BattleLayout.Margin;
            Assert.That(float.IsFinite(pos.x) && float.IsFinite(pos.y), Is.True, note + ": finite");
            Assert.That(pos.x, Is.GreaterThanOrEqualTo(safe.xMin + pad - 0.01f), note + ": left margin");
            Assert.That(pos.x + labelSize.x, Is.LessThanOrEqualTo(safe.xMax - pad + 0.01f), note + ": right margin");
            Assert.That(pos.y, Is.GreaterThanOrEqualTo(safe.yMin + pad - 0.01f), note + ": top margin");
            Assert.That(pos.y + labelSize.y, Is.LessThanOrEqualTo(safe.yMax - pad + 0.01f), note + ": bottom margin");
        }

        [Test]
        public void NormalOnScreenTargetKeepsClassicPlacementUnchanged()
        {
            var (go, cam, rt) = MakeCamera(new Vector3(0f, 60f, 0f), Quaternion.identity);
            try
            {
                var body = new Vector3(10f, 50f, 150f);
                var defaultWorld = body + 14f * Vector3.up;
                var smallBounds = new Bounds(body + new Vector3(0f, 10f, 0f), new Vector3(18f, 22f, 18f));
                float rise = 6f;

                var pos = BattleHudView.PlaceNumber(cam, defaultWorld, true, smallBounds, Panel, FullSafe, rise, 0, LabelSize);
                var vp = cam.WorldToViewportPoint(defaultWorld);
                Assert.That(pos.x, Is.EqualTo(vp.x * Panel.x - 20f).Within(1e-3f));
                Assert.That(pos.y, Is.EqualTo((1f - vp.y) * Panel.y - rise).Within(1e-3f));

                // Stacked second number ("Overkill") sits 36 panel units higher.
                var stacked = BattleHudView.PlaceNumber(cam, defaultWorld, true, smallBounds, Panel, FullSafe, rise, 1, LabelSize);
                Assert.That(stacked.x, Is.EqualTo(pos.x).Within(1e-3f));
                Assert.That(stacked.y, Is.EqualTo(pos.y - BattleHudView.PopStackStep).Within(1e-3f));
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void OffScreenTargetsClampInsideSafeAreaMargins()
        {
            var (go, cam, rt) = MakeCamera(Vector3.zero, Quaternion.identity);
            try
            {
                var cases = new (string Name, Vector3 World, bool ExpectLeft, bool ExpectRight, bool ExpectTop, bool ExpectBottom)[]
                {
                    ("far right", new Vector3(500f, 0f, 100f), false, true, false, false),
                    ("far left", new Vector3(-500f, 0f, 100f), true, false, false, false),
                    ("far above", new Vector3(0f, 500f, 100f), false, false, true, false),
                    ("far below", new Vector3(0f, -500f, 100f), false, false, false, true),
                };
                var narrowSafe = new Rect(200f, 40f, 880f, 640f);
                float pad = BattleLayout.Margin;

                foreach (var (name, world, left, right, top, bottom) in cases)
                {
                    var pos = BattleHudView.PlaceNumber(cam, world, false, default, Panel, narrowSafe, 5f, 0, LabelSize);
                    AssertInsideSafe(pos, narrowSafe, LabelSize, name);
                    if (left) Assert.That(pos.x, Is.EqualTo(narrowSafe.xMin + pad).Within(0.01f), name);
                    if (right) Assert.That(pos.x, Is.EqualTo(narrowSafe.xMax - pad - LabelSize.x).Within(0.01f), name);
                    if (top) Assert.That(pos.y, Is.EqualTo(narrowSafe.yMin + pad).Within(0.01f), name);
                    if (bottom) Assert.That(pos.y, Is.EqualTo(narrowSafe.yMax - pad - LabelSize.y).Within(0.01f), name);
                }
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void BehindCameraTargetsClampToTrueDirectionalEdgeWithoutFlipping()
        {
            var (go, cam, rt) = MakeCamera(Vector3.zero, Quaternion.identity);
            try
            {
                float pad = BattleLayout.Margin;
                // Behind and to the right (+x, 0, -z): naive projection flips x negative, but edge clamp must pick the RIGHT edge.
                var rightRear = BattleHudView.PlaceNumber(cam, new Vector3(20f, 0f, -15f), false, default, Panel, FullSafe, 0f, 0, LabelSize);
                AssertInsideSafe(rightRear, FullSafe, LabelSize, "right-rear");
                Assert.That(rightRear.x, Is.EqualTo(FullSafe.xMax - pad - LabelSize.x).Within(0.01f), "right-rear lands on right edge");

                // Behind and to the left (-x, 0, -z): must land on LEFT edge.
                var leftRear = BattleHudView.PlaceNumber(cam, new Vector3(-20f, 0f, -15f), false, default, Panel, FullSafe, 0f, 0, LabelSize);
                AssertInsideSafe(leftRear, FullSafe, LabelSize, "left-rear");
                Assert.That(leftRear.x, Is.EqualTo(FullSafe.xMin + pad).Within(0.01f), "left-rear lands on left edge");

                // Behind and above (0, +20, -15): must land on TOP edge.
                var aboveRear = BattleHudView.PlaceNumber(cam, new Vector3(0f, 20f, -15f), false, default, Panel, FullSafe, 0f, 0, LabelSize);
                AssertInsideSafe(aboveRear, FullSafe, LabelSize, "above-rear");
                Assert.That(aboveRear.y, Is.EqualTo(FullSafe.yMin + pad).Within(0.01f), "above-rear lands on top edge");

                // Directly behind camera (0, 0, -30): must still be finite and inside safe margins (bottom center).
                var deadRear = BattleHudView.PlaceNumber(cam, new Vector3(0f, 0f, -30f), false, default, Panel, FullSafe, 0f, 0, LabelSize);
                AssertInsideSafe(deadRear, FullSafe, LabelSize, "dead-rear");
                Assert.That(deadRear.y, Is.EqualTo(FullSafe.yMax - pad - LabelSize.y).Within(0.01f), "dead-rear lands on bottom edge");
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void HugeTargetLikeSinsFinPlacesOnVisibleBodyNotUnderwaterOrigin()
        {
            // Mirrors live Sin's Fin (m113) geometry during Wakka's Attack / Lulu's Thunder:
            // camera near the deck tilted upward toward the towering fin; actor origin BodyPoint+14 is underwater at y=34
            // near/below the bottom of the frame, while the rendered fin extends up to y=+354 across the screen center.
            var camPos = new Vector3(0f, 65f, 100f);
            var camRot = Quaternion.LookRotation((new Vector3(5f, 240f, 880f) - camPos).normalized, Vector3.up);
            var (go, cam, rt) = MakeCamera(camPos, camRot);
            try
            {
                var defaultWorld = new Vector3(1f, 34f, 945f); // BodyPoint(1, 20, 945) + 14*up (below deck)
                var finBounds = new Bounds(new Vector3(9.2f, 68f, 878.4f), new Vector3(328f, 571f, 546f));

                var vpDefault = cam.WorldToViewportPoint(defaultWorld);
                Assert.That(vpDefault.y, Is.LessThan(0.2f), "sanity: BodyPoint+14 sits near or off the bottom of the screen");

                var pos = BattleHudView.PlaceNumber(cam, defaultWorld, true, finBounds, Panel, FullSafe, 5f, 0, LabelSize);
                AssertInsideSafe(pos, FullSafe, LabelSize, "Sin's Fin");
                // Placed on the upper-middle of the visible fin (not buried at the bottom of the screen near y=640+).
                Assert.That(pos.y, Is.InRange(150f, 400f), "number lands on the visible fin body rather than the bottom edge");
                Assert.That(pos.x, Is.InRange(450f, 800f), "number stays horizontally centred on the visible fin");
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void HugeBoundsStraddlingNearPlaneStillProduceVisibleScreenBox()
        {
            var (go, cam, rt) = MakeCamera(new Vector3(0f, 50f, 0f), Quaternion.identity);
            try
            {
                // Huge boss box extending from z=-100 (behind camera) to z=+200 (in front of camera).
                var straddling = new Bounds(new Vector3(0f, 60f, 50f), new Vector3(120f, 160f, 300f));
                Assert.That(BattleHudView.ViewportBox(cam, straddling, out var vpBox), Is.True, "straddling box must clip edges against near plane");
                Assert.That(vpBox.width, Is.GreaterThan(0f));
                Assert.That(vpBox.height, Is.GreaterThan(0f));

                var pos = BattleHudView.PlaceNumber(cam, new Vector3(0f, 10f, -50f), true, straddling, Panel, FullSafe, 4f, 0, LabelSize);
                AssertInsideSafe(pos, FullSafe, LabelSize, "straddling boss");
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void StackedNumbersStaySeparatedEvenWhenClampedAtTopOrBottomEdge()
        {
            var (go, cam, rt) = MakeCamera(Vector3.zero, Quaternion.identity);
            try
            {
                var top0 = BattleHudView.PlaceNumber(cam, new Vector3(0f, 500f, 100f), false, default, Panel, FullSafe, 10f, 0, LabelSize);
                var top1 = BattleHudView.PlaceNumber(cam, new Vector3(0f, 500f, 100f), false, default, Panel, FullSafe, 10f, 1, LabelSize);
                AssertInsideSafe(top0, FullSafe, LabelSize, "top stack 0");
                AssertInsideSafe(top1, FullSafe, LabelSize, "top stack 1");
                Assert.That(Mathf.Abs(top1.y - top0.y), Is.EqualTo(BattleHudView.PopStackStep).Within(0.01f), "top edge stacks downward cleanly");

                var bot0 = BattleHudView.PlaceNumber(cam, new Vector3(0f, -500f, 100f), false, default, Panel, FullSafe, 2f, 0, LabelSize);
                var bot1 = BattleHudView.PlaceNumber(cam, new Vector3(0f, -500f, 100f), false, default, Panel, FullSafe, 2f, 1, LabelSize);
                AssertInsideSafe(bot0, FullSafe, LabelSize, "bottom stack 0");
                AssertInsideSafe(bot1, FullSafe, LabelSize, "bottom stack 1");
                Assert.That(bot0.y - bot1.y, Is.EqualTo(BattleHudView.PopStackStep).Within(0.01f), "bottom edge stacks upward cleanly");
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void ANumberKeepsItsAnchorWhileTheCameraPansItsPointOffScreen()
        {
            // review: a normal-sized target whose point over the body crosses the screen edge mid-life (the battle
            // camera pans) must not jump from that point's left anchor to the centre of its body's box
            var (go, cam, rt) = MakeCamera(Vector3.zero, Quaternion.identity);
            try
            {
                var body = new Vector3(0f, 0f, 100f);
                var at = body + 14f * Vector3.up;
                var bounds = new Bounds(body + new Vector3(0f, 8f, 0f), new Vector3(16f, 20f, 16f));
                sbyte latch = -1;
                var first = BattleHudView.PlaceNumber(cam, at, true, bounds, Panel, FullSafe, 0f, 0, LabelSize, ref latch);
                Assert.That(latch, Is.EqualTo((sbyte)0), "on screen and small: the point over the body");
                var vp0 = cam.WorldToViewportPoint(at);
                Assert.That(first.x, Is.EqualTo(vp0.x * Panel.x - 20f).Within(1e-3f));

                // the camera turns so that the point is just past the right edge while part of the body still shows
                float half = Mathf.Atan(Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect) * Mathf.Rad2Deg;
                cam.transform.rotation = Quaternion.Euler(0f, -half - 0.3f, 0f);
                var vp1 = cam.WorldToViewportPoint(at);
                Assert.That(vp1.x, Is.GreaterThan(1f), "sanity: the point is off screen now");
                var latched = BattleHudView.PlaceNumber(cam, at, true, bounds, Panel, FullSafe, 0f, 0, LabelSize, ref latch);
                Assert.That(latch, Is.EqualTo((sbyte)0), "the anchor stays the one chosen on the first frame");
                Assert.That(latched.x, Is.EqualTo(FullSafe.xMax - BattleLayout.Margin - LabelSize.x).Within(0.01f), "clamped at the right edge");
                AssertInsideSafe(latched, FullSafe, LabelSize, "latched");

                // a new number (latch reset) on the same frame picks the body's box
                sbyte fresh = -1;
                BattleHudView.PlaceNumber(cam, at, true, bounds, Panel, FullSafe, 0f, 0, LabelSize, ref fresh);
                Assert.That(fresh, Is.EqualTo((sbyte)1));
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void PlacementAllocatesNothingAndIsCheap()
        {
            // review: placing numbers runs every frame while they show (up to 8 targets x a few numbers)
            var (go, cam, rt) = MakeCamera(new Vector3(0f, 30f, -40f), Quaternion.Euler(10f, 0f, 0f));
            try
            {
                var small = new Bounds(new Vector3(5f, 10f, 100f), new Vector3(16f, 20f, 16f));
                var huge = new Bounds(new Vector3(9f, 68f, 878f), new Vector3(300f, 571f, 300f));
                var at = new Vector3(5f, 24f, 100f);
                var far = new Vector3(1f, 34f, 945f);
                sbyte a = -1, b = -1;
                for (int i = 0; i < 100; i++)
                {
                    BattleHudView.PlaceNumber(cam, at, true, small, Panel, FullSafe, i, 0, LabelSize, ref a);
                    BattleHudView.PlaceNumber(cam, far, true, huge, Panel, FullSafe, i, 1, LabelSize, ref b);
                }
                const int n = 20000;
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < n; i++)
                {
                    a = -1; b = -1;
                    BattleHudView.PlaceNumber(cam, at, true, small, Panel, FullSafe, i & 31, 0, LabelSize, ref a);
                    BattleHudView.PlaceNumber(cam, far, true, huge, Panel, FullSafe, i & 31, 1, LabelSize, ref b);
                }
                sw.Stop();
                long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
                TestContext.WriteLine($"PlaceNumber: {sw.Elapsed.TotalMilliseconds * 1000.0 / (2 * n):F3} us a call, {bytes} bytes over {2 * n} calls");
                Assert.That(bytes, Is.EqualTo(0), "no allocation per placed number");
            }
            finally { DisposeCamera(go, cam, rt); }
        }

        [Test]
        public void FallbackWithoutActorMapsPs2CoordinatesIntoSafeArea()
        {
            var safe = new Rect(160f, 0f, 960f, 720f);
            var pos = BattleHudView.PlaceFallback(256, 34, safe, 4f, 0, LabelSize);
            AssertInsideSafe(pos, safe, LabelSize, "PS2 fallback");
            Assert.That(pos.x, Is.InRange(safe.xMin + safe.width * 0.4f, safe.xMin + safe.width * 0.6f));
        }
    }
}
