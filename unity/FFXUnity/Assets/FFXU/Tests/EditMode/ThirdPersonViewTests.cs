using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>Lane B41: the third-person distance, the Free camera's field of view, and the see-through fade.</summary>
    public sealed class ThirdPersonViewTests
    {
        [Test]
        public void TheBoomIsAThirdOfWhatItWas()
        {
            // a third of the distance the owner saw: 9.6 heights of every element (Tidus 28 units) before, the leader's
            // height now counted on the skinned elements only (Tidus about 16.8)
            const float before = 9.6f * 28f, tidusSkinned = 16.8f;
            Assert.That(CameraModes.ThirdBoomHeights * tidusSkinned, Is.EqualTo(before / 3).Within(before / 3 * .05f));
        }

        [Test]
        public void TheDistanceStepsReachTenTimesAndBackToTheNearest()
        {
            float z = 1;
            int steps = 0;
            while (z < ThirdPersonView.MaxZoom && steps < 100) { z = ThirdPersonView.StepZoom(z, 1); steps++; }
            Assert.That(z, Is.EqualTo(10f), "steps out stop at 10×");
            Assert.That(steps, Is.InRange(15, 20), "about five steps a doubling from 1× to 10×");
            while (z > ThirdPersonView.MinZoom && steps < 200) { z = ThirdPersonView.StepZoom(z, -1); steps++; }
            Assert.That(z, Is.EqualTo(ThirdPersonView.MinZoom), "steps in stop at the nearest");
        }

        [Test]
        public void EachStepIsTheSameShareOfTheDistance()
        {
            foreach (float at in new[] { .5f, 1f, 2f, 4f, 8f })
            {
                float next = ThirdPersonView.StepZoom(at, 1);
                Assert.That(next / at, Is.EqualTo(Mathf.Pow(2, .2f)).Within(.01f), $"a step out from {at}×");
                Assert.That(ThirdPersonView.StepZoom(next, -1), Is.EqualTo(at).Within(1e-4f), $"and back to {at}×");
            }
        }

        [Test]
        public void TheStepsMeetOneTwoFourAndEightExactlyAndHoldAtTheEnds()
        {
            float z = 1;
            var met = new System.Collections.Generic.List<float>();
            for (int i = 0; i < 20 && z < ThirdPersonView.MaxZoom; i++)
            {
                z = ThirdPersonView.StepZoom(z, 1);
                if (Mathf.Abs(z - Mathf.Round(z)) < 1e-4f) met.Add(Mathf.Round(z));
            }
            Assert.That(met, Is.EqualTo(new[] { 2f, 4f, 8f, 10f }), "on the grid 2^(k/5): 2×, 4×, 8×, then the 10× limit");
            Assert.That(ThirdPersonView.StepZoom(ThirdPersonView.MaxZoom, 1), Is.EqualTo(ThirdPersonView.MaxZoom), "no step past 10×");
            Assert.That(ThirdPersonView.StepZoom(ThirdPersonView.MinZoom, -1), Is.EqualTo(ThirdPersonView.MinZoom), "no step under the nearest");
            Assert.That(ThirdPersonView.StepZoom(ThirdPersonView.MinZoom, 1), Is.EqualTo(.5f).Within(1e-4f), "from the nearest, the next is 0.5×");
            Assert.That(ThirdPersonView.StepZoom(10, -1), Is.EqualTo(Mathf.Pow(2, 16 / 5f)).Within(1e-3f), "from 10× back onto the grid (9.19×)");
            Assert.That(ThirdPersonView.WheelZoom(50, 1), Is.EqualTo(ThirdPersonView.MaxZoom), "a wheel from out of range clamps");
        }

        [Test]
        public void TheShaderAndTheTestsShareTheFadesArithmetic()
        {
            // SeeThrough.hlsl and ThirdPersonView.SeeThroughKeep compute the same on-screen ellipse and floor guard:
            // a drift between them would let the EditMode tests pass on maths the shader no longer runs
            string hlsl = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/SeeThrough.hlsl"));
            foreach (var line in new[]
            {
                "if (_ffxu_see_from.w <= 0) return;",
                "if (z <= 1e-3 || z >= stop) return 1;",
                "float2 screen = float2(dot(v, _ffxu_see_right.xyz), dot(v, _ffxu_see_up.xyz)) / z;",
                "float d = length(screen - float2(_ffxu_see_right.w, _ffxu_see_up.w));",
                "if (d >= radius) return 1;",
                "float inside = (1 - smoothstep(radius - edge, radius, d)) * saturate((stop - z) / margin);",
                "if (dot(nn, -v) < 0) nn = -nn;",
                "float floorKeep = smoothstep(_ffxu_see_params.z, _ffxu_see_params.w, nn.y)",
                "inside *= 1 - floorKeep;",
            })
                StringAssert.Contains(line, hlsl);
            StringAssert.Contains("!FFXU_SHADOW_CASTER && !FFX_CHARACTER", System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/ClassicSurface.hlsl")),
                "never in a shadow caster (R7), never on characters or cloth (B104 review)");
            StringAssert.Contains("SeeThroughClip(v.world, v.normal, v.clip);", System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Look/Flora/FloraMossSurface.hlsl")), "moss depth pass uses the same guard");
        }

        [Test]
        public void AnOddDistanceStepsOntoTheGrid()
        {
            // the wheel leaves the distance between the row's steps: the row's next step goes on from the nearest one
            float z = ThirdPersonView.WheelZoom(1, 1);
            Assert.That(z, Is.EqualTo(.88f).Within(1e-5f));
            Assert.That(ThirdPersonView.StepZoom(z, 1), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(ThirdPersonView.StepZoom(float.NaN, 1), Is.GreaterThan(1f));
        }

        [Test]
        public void TheWheelReachesBothEnds()
        {
            float z = 1;
            for (int i = 0; i < 40; i++) z = ThirdPersonView.WheelZoom(z, -1);
            Assert.That(z, Is.EqualTo(ThirdPersonView.MaxZoom));
            for (int i = 0; i < 80; i++) z = ThirdPersonView.WheelZoom(z, 1);
            Assert.That(z, Is.EqualTo(ThirdPersonView.MinZoom));
            Assert.That(ThirdPersonView.WheelZoom(3, 0), Is.EqualTo(3));
        }

        [Test]
        public void TheWheelNarrowsAndWidensTheFreeView()
        {
            Assert.That(ThirdPersonView.WheelFov(60, 1), Is.LessThan(60f), "a notch in narrows");
            Assert.That(ThirdPersonView.WheelFov(60, -1), Is.GreaterThan(60f), "a notch out widens");
            Assert.That(ThirdPersonView.WheelFov(60, 0), Is.EqualTo(60f));
            float f = 60;
            for (int i = 0; i < 50; i++) f = ThirdPersonView.WheelFov(f, 1);
            Assert.That(f, Is.EqualTo(ThirdPersonView.MinFov));
            for (int i = 0; i < 50; i++) f = ThirdPersonView.WheelFov(f, -1);
            Assert.That(f, Is.EqualTo(ThirdPersonView.MaxFov));
        }

        // ---- the camera lock (Tab) ----

        private static CameraMath.Scene Field() => new CameraMath.Scene { PlayerControl = true, Scene3d = true, Leader = true };

        [Test]
        public void LockOffATalkOrCutsceneGivesWayToTheGamesCamera()
        {
            var talk = Field(); talk.PlayerControl = false;
            Assert.That(CameraMath.Effective(CameraMode.Third, talk, false), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.Effective(CameraMode.First, talk, false), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.Effective(CameraMode.Third, talk), Is.EqualTo(CameraMode.Game), "the old call is lock off");
        }

        [Test]
        public void LockOnKeepsTheOwnCameraThroughTalksAndCutscenes()
        {
            var talk = Field(); talk.PlayerControl = false;
            Assert.That(CameraMath.Effective(CameraMode.Third, talk, true), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.Effective(CameraMode.First, talk, true), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.Effective(CameraMode.Third, Field(), true), Is.EqualTo(CameraMode.Third));
        }

        [Test]
        public void LockOnStillGivesWayToWhatCantBeDrawnFromTheOwnCamera()
        {
            foreach (var (name, change) in new (string, System.Func<CameraMath.Scene, CameraMath.Scene>)[]
            {
                ("battle", s => { s.Battle = true; return s; }),
                ("movie", s => { s.Movie = true; return s; }),
                ("menu", s => { s.Menu = true; return s; }),
                ("2D room", s => { s.Scene3d = false; return s; }),
                ("room change", s => { s.Loading = true; return s; }),
                ("no leader", s => { s.Leader = false; return s; }),
            })
            {
                var scene = change(Field());
                scene.PlayerControl = false;
                Assert.That(CameraMath.Effective(CameraMode.Third, scene, true), Is.EqualTo(CameraMode.Game), name);
            }
            Assert.That(CameraMath.Effective(CameraMode.Free, Field(), false), Is.EqualTo(CameraMode.Free), "Free is not touched");
            Assert.That(CameraMath.Effective(CameraMode.Game, Field(), true), Is.EqualTo(CameraMode.Game), "Game is not touched");
        }

        [Test]
        public void TheCursorIsFreeAtAChoiceWithTheLockOffOnly()
        {
            Assert.That(CameraMath.CursorLocked(true, false, false), Is.True, "walking: the mouse turns the view");
            Assert.That(CameraMath.CursorLocked(true, false, true), Is.False, "lock off, a choice up: free to click");
            Assert.That(CameraMath.CursorLocked(true, true, true), Is.True, "lock on: keys answer");
            Assert.That(CameraMath.CursorLocked(false, true, false), Is.False, "another screen has the input");
        }

        [Test]
        public void TheLeadersSizeCountsOnlyTheSkinnedElementsOnceKnown()
        {
            var used = new[] { true, false, true };
            Assert.That(CameraMath.Counts(used, 0), Is.True);
            Assert.That(CameraMath.Counts(used, 1), Is.False, "an attach point no skin follows");
            Assert.That(CameraMath.Counts(used, 3), Is.False, "past the known elements");
            Assert.That(CameraMath.Counts(null, 1), Is.True, "every element while the skin is not known");
        }

        // ---- E, Q, R and Tab ----

        [Test]
        public void EQAndRPressConfirmCancelAndTriangle()
        {
            Assert.That(GameInput.OwnModeAction(0x12), Is.EqualTo(0x2e), "E: C, confirm");
            Assert.That(GameInput.OwnModeAction(0x10), Is.EqualTo(0x2d), "Q: X, cancel");
            Assert.That(GameInput.OwnModeAction(0x13), Is.EqualTo(0x2f), "R: V, triangle");
            Assert.That(GameInput.OwnModeAction(0x0f), Is.EqualTo(0), "Tab sends the game nothing");
            Assert.That(GameInput.OwnModeAction(0x11), Is.EqualTo(-1), "other keys keep their binding");
        }

        // ---- the see-through fade (lanes B104, B115: pixel-round world-sized circle + floor guard) ----

        private static ThirdPersonView.SeeThroughFrame MakeCamera(float zoom = 1f, float fov = 50f, float aspect = 16f / 9f,
            float pitchDeg = 15f, SeeThroughSize size = SeeThroughSize.Normal, float leaderHeight = 18f)
        {
            float distance = CameraModes.ThirdBoomHeights * zoom * leaderHeight;
            var feet = Vector3.zero;
            var chest = new Vector3(0, leaderHeight * .6f, 0);
            var pivot = new Vector3(0, leaderHeight * .85f, 0);
            var rot = Quaternion.Euler(pitchDeg, 0, 0);
            var eye = pivot - rot * Vector3.forward * distance;
            return ThirdPersonView.MakeSeeThrough(eye, rot * Vector3.right, rot * Vector3.up, rot * Vector3.forward,
                fov, aspect, chest, feet.y, leaderHeight, size);
        }

        private static Vector3 PointAtViewportPixelOffset(Vector3 eye, Quaternion camRot, float fov, float widthPx, float heightPx,
            Vector3 chest, float dxPx, float dyPx, float depth)
        {
            // Independent projection from viewport pixel coordinates (does not reuse frame.Right/frame.Up).
            var right = camRot * Vector3.right;
            var up = camRot * Vector3.up;
            var fwd = camRot * Vector3.forward;
            float tanY = Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
            float aspect = widthPx / heightPx;
            float tanX = tanY * aspect;
            var dChest = chest - eye;
            float zc = Vector3.Dot(dChest, fwd);
            float chestNdcX = Vector3.Dot(dChest, right) / (zc * tanX);
            float chestNdcY = Vector3.Dot(dChest, up) / (zc * tanY);
            float ndcX = chestNdcX + dxPx / (widthPx * .5f);
            float ndcY = chestNdcY + dyPx / (heightPx * .5f);
            return eye + fwd * depth + right * (ndcX * tanX * depth) + up * (ndcY * tanY * depth);
        }

        private static Vector3 PointAtScreen(in ThirdPersonView.SeeThroughFrame frame, float sx, float sy, float depth)
        {
            var eye = new Vector3(frame.From.x, frame.From.y, frame.From.z);
            var rx = new Vector3(frame.Right.x, frame.Right.y, frame.Right.z);
            var uy = new Vector3(frame.Up.x, frame.Up.y, frame.Up.z);
            var fwd = new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z);
            float tanY = 1f / uy.magnitude;
            return eye + fwd * depth + rx.normalized * (sx * tanY * depth) + uy.normalized * (sy * tanY * depth);
        }

        private static float MeasureScreenShare(in ThirdPersonView.SeeThroughFrame frame, float aspect, float depth, int grid = 120)
        {
            int faded = 0, total = grid * grid;
            var wallNormal = -new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z);
            for (int iy = 0; iy < grid; iy++)
            {
                float sy = -1f + 2f * (iy + .5f) / grid;
                for (int ix = 0; ix < grid; ix++)
                {
                    float sx = (-1f + 2f * (ix + .5f) / grid) * aspect;
                    var w = PointAtScreen(frame, sx, sy, depth);
                    if (ThirdPersonView.SeeThroughKeep(w, wallNormal, frame) < 1f - 1e-4f) faded++;
                }
            }
            return (float)faded / total;
        }

        [Test]
        public void TheCircleIsRoundInPixelsAtEveryAspectRatio()
        {
            float h = 18f, fov = 50f;
            var chest = new Vector3(0, h * .6f, 0);
            var pivot = new Vector3(0, h * .85f, 0);
            var rot = Quaternion.Euler(15f, 0, 0);
            float dist = CameraModes.ThirdBoomHeights * 3f * h;
            var eye = pivot - rot * Vector3.forward * dist;
            var wallNormal = -(rot * Vector3.forward);

            foreach (var (name, wPx, hPx) in new[]
            {
                ("16:9", 1920f, 1080f),
                ("21:9", 2560f, 1080f),
                ("4:3", 1440f, 1080f),
                ("9:16 portrait", 1080f, 1920f),
            })
            {
                float aspect = wPx / hPx;
                var frame = ThirdPersonView.MakeSeeThrough(eye, rot * Vector3.right, rot * Vector3.up, rot * Vector3.forward,
                    fov, aspect, chest, 0f, h, SeeThroughSize.Normal);
                float midZ = frame.Fwd.w * .5f;
                float radiusPx = frame.From.w * (hPx * .5f);

                // Centre keeps SeeKeep
                var atCentre = PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, 0f, 0f, midZ);
                Assert.That(ThirdPersonView.SeeThroughKeep(atCentre, wallNormal, frame),
                    Is.EqualTo(ThirdPersonView.SeeKeep).Within(.01f), $"{name}: centre keeps SeeKeep");

                // Same pixel distance left, right, up, down and diagonal all keep the exact same value
                float samplePx = radiusPx * .85f;
                float kLeft = ThirdPersonView.SeeThroughKeep(PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, -samplePx, 0f, midZ), wallNormal, frame);
                float kRight = ThirdPersonView.SeeThroughKeep(PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, samplePx, 0f, midZ), wallNormal, frame);
                float kUp = ThirdPersonView.SeeThroughKeep(PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, 0f, samplePx, midZ), wallNormal, frame);
                float kDown = ThirdPersonView.SeeThroughKeep(PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, 0f, -samplePx, midZ), wallNormal, frame);
                float diag = samplePx / Mathf.Sqrt(2f);
                float kDiag = ThirdPersonView.SeeThroughKeep(PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, diag, diag, midZ), wallNormal, frame);

                Assert.That(kLeft, Is.LessThan(1f), $"{name}: inside soft edge fades");
                Assert.That(kLeft, Is.EqualTo(kUp).Within(1e-4f), $"{name}: left matches up at same pixel distance");
                Assert.That(kRight, Is.EqualTo(kUp).Within(1e-4f), $"{name}: right matches up at same pixel distance");
                Assert.That(kDown, Is.EqualTo(kUp).Within(1e-4f), $"{name}: down matches up at same pixel distance");
                Assert.That(kDiag, Is.EqualTo(kUp).Within(1e-4f), $"{name}: diagonal matches up at same pixel distance");

                // At the pixel radius in every cardinal direction, keep reaches 1
                foreach (var (dx, dy) in new[] { (radiusPx, 0f), (-radiusPx, 0f), (0f, radiusPx), (0f, -radiusPx) })
                {
                    var onEdge = PointAtViewportPixelOffset(eye, rot, fov, wPx, hPx, chest, dx, dy, midZ);
                    Assert.That(ThirdPersonView.SeeThroughKeep(onEdge, wallNormal, frame),
                        Is.EqualTo(1f).Within(1e-4f), $"{name}: edge ({dx:F0},{dy:F0}) keeps 1");
                }
            }
        }

        [Test]
        public void NormalDiameterIsSixLeaderHeightsAcrossZoomsUntilClamped()
        {
            float h = 18f, fov = 50f, aspect = 16f / 9f;
            var chest = new Vector3(0, h * .6f, 0);
            var pivot = new Vector3(0, h * .85f, 0);

            // Unclamped zooms (3x, 5x, 8x): each size matches its world diameter (4h / 6h / 9h) at the leader's depth
            foreach (var (size, expectedHeights) in new[]
            {
                (SeeThroughSize.Small, 4f),
                (SeeThroughSize.Normal, 6f),
                (SeeThroughSize.Large, 9f),
            })
            {
                float prevRadius = float.MaxValue;
                foreach (float zoom in new[] { 3f, 5f, 8f })
                {
                    float dist = CameraModes.ThirdBoomHeights * zoom * h;
                    var eye = pivot - Vector3.forward * dist;
                    var frame = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                        fov, aspect, chest, 0f, h, size);
                    // Ray from eye through (chest + dir * R) intersected halfway to the leader
                    float halfDiam = expectedHeights * .5f * h;
                    var edgeRight = Vector3.Lerp(eye, chest + Vector3.right * halfDiam, .5f);
                    var edgeUp = Vector3.Lerp(eye, chest + Vector3.up * halfDiam, .5f);
                    var inRight = Vector3.Lerp(eye, chest + Vector3.right * (halfDiam * .85f), .5f);
                    var inUp = Vector3.Lerp(eye, chest + Vector3.up * (halfDiam * .85f), .5f);

                    Assert.That(ThirdPersonView.SeeThroughKeep(edgeRight, Vector3.back, frame), Is.EqualTo(1f).Within(1e-4f), $"{size} z={zoom}: right at {expectedHeights}h diameter");
                    Assert.That(ThirdPersonView.SeeThroughKeep(edgeUp, Vector3.back, frame), Is.EqualTo(1f).Within(1e-4f), $"{size} z={zoom}: up at {expectedHeights}h diameter");
                    Assert.That(ThirdPersonView.SeeThroughKeep(inRight, Vector3.back, frame), Is.LessThan(1f), $"{size} z={zoom}: inside right fades");
                    Assert.That(ThirdPersonView.SeeThroughKeep(inUp, Vector3.back, frame), Is.LessThan(1f), $"{size} z={zoom}: inside up fades");
                    Assert.That(frame.From.w, Is.LessThan(prevRadius), $"{size} z={zoom}: shrinks on screen as zoom increases");
                    prevRadius = frame.From.w;
                }
            }

            // At zoom 1x (5.3h boom, 50 deg FOV: viewport height is 4.94h), the upper screen-area clamp engages so
            // Small (6%) < Normal (11%) < Large (20% = B104 Small) stay distinct and never cover half the view
            var z1Small = MakeCamera(zoom: 1f, pitchDeg: 0f, size: SeeThroughSize.Small);
            var z1Normal = MakeCamera(zoom: 1f, pitchDeg: 0f, size: SeeThroughSize.Normal);
            var z1Large = MakeCamera(zoom: 1f, pitchDeg: 0f, size: SeeThroughSize.Large);
            Assert.That(z1Small.From.w, Is.LessThan(z1Normal.From.w), "zoom 1: Small < Normal");
            Assert.That(z1Normal.From.w, Is.LessThan(z1Large.From.w), "zoom 1: Normal < Large");
            Assert.That(MeasureScreenShare(z1Small, aspect, z1Small.Fwd.w * .5f), Is.EqualTo(.06f).Within(.01f), "zoom 1: Small capped at 6%");
            Assert.That(MeasureScreenShare(z1Normal, aspect, z1Normal.Fwd.w * .5f), Is.EqualTo(.11f).Within(.01f), "zoom 1: Normal capped at 11%");
            Assert.That(MeasureScreenShare(z1Large, aspect, z1Large.Fwd.w * .5f), Is.EqualTo(.20f).Within(.015f), "zoom 1: Large capped at 20% (B104 Small)");

            // Unclamped zoom 1 when FOV is wide enough that 6h fits inside the 11% clamp: diameter is exact 6 heights
            var wideZ1 = MakeCamera(zoom: 1f, fov: 100f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Normal);
            float wideDist = CameraModes.ThirdBoomHeights * h;
            var wideEye = pivot - Vector3.forward * wideDist;
            var wideEdge = Vector3.Lerp(wideEye, chest + Vector3.right * (3f * h), .5f);
            var wideIn = Vector3.Lerp(wideEye, chest + Vector3.right * (2.6f * h), .5f);
            Assert.That(ThirdPersonView.SeeThroughKeep(wideEdge, Vector3.back, wideZ1), Is.EqualTo(1f).Within(1e-4f), "wide zoom 1: exact 6h edge");
            Assert.That(ThirdPersonView.SeeThroughKeep(wideIn, Vector3.back, wideZ1), Is.LessThan(1f), "wide zoom 1: inside 6h fades");

            // Off / radius 0 (Game mode and every other camera)
            var off = ThirdPersonView.SeeThroughFrame.Off;
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), Vector3.back, off), Is.EqualTo(1f), "off keeps 1");
            var zeroDiam = ThirdPersonView.MakeSeeThrough(new Vector3(0, 10, -90), Vector3.right, Vector3.up, Vector3.forward,
                50f, aspect, new Vector3(0, 10, 0), 0f, h, 0f, .20f);
            Assert.That(zeroDiam.From.w, Is.EqualTo(0f), "diameter 0 produces radius 0");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), Vector3.back, zeroDiam), Is.EqualTo(1f), "diameter 0 keeps 1");
        }

        [Test]
        public void UpperAndLowerClampsHoldAtNearestAndMaxZoom()
        {
            // Nearest zoom (MinZoom = 0.45x): upper screen-area cap holds at every aspect, and a wall in front still fades
            foreach (float aspect in new[] { 16f / 9f, 21f / 9f, 4f / 3f, 9f / 16f })
            {
                var nearLarge = MakeCamera(zoom: ThirdPersonView.MinZoom, aspect: aspect, pitchDeg: 0f, size: SeeThroughSize.Large);
                float share = MeasureScreenShare(nearLarge, aspect, nearLarge.Fwd.w * .5f);
                Assert.That(share, Is.LessThanOrEqualTo(.215f), $"near zoom aspect {aspect:F2}: Large never exceeds 20%");
                var wall = PointAtScreen(nearLarge, nearLarge.Right.w, nearLarge.Up.w, nearLarge.Fwd.w * .5f);
                Assert.That(ThirdPersonView.SeeThroughKeep(wall, Vector3.back, nearLarge),
                    Is.EqualTo(ThirdPersonView.SeeKeep).Within(.01f), $"near zoom aspect {aspect:F2}: wall in front fades");
            }

            // Max zoom (MaxZoom = 10x): stays within upper/lower clamps; wide FOV at max zoom hits lower radius clamp
            var maxNormal = MakeCamera(zoom: ThirdPersonView.MaxZoom, fov: 50f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Normal);
            Assert.That(maxNormal.From.w, Is.GreaterThanOrEqualTo(ThirdPersonView.SeeMinScreenRadius), "max zoom: at or above min radius");
            Assert.That(MeasureScreenShare(maxNormal, 16f / 9f, maxNormal.Fwd.w * .5f), Is.LessThan(.02f), "max zoom: small circle on screen");

            var maxWideSmall = MakeCamera(zoom: ThirdPersonView.MaxZoom, fov: 90f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Small);
            Assert.That(maxWideSmall.From.w, Is.EqualTo(ThirdPersonView.SeeMinScreenRadius).Within(1e-5f), "max zoom wide FOV: lower clamp holds");
            var wallFar = PointAtScreen(maxWideSmall, maxWideSmall.Right.w, maxWideSmall.Up.w, maxWideSmall.Fwd.w * .5f);
            Assert.That(ThirdPersonView.SeeThroughKeep(wallFar, Vector3.back, maxWideSmall),
                Is.EqualTo(ThirdPersonView.SeeKeep).Within(.01f), "max zoom: wall in front still fades");
        }

        [Test]
        public void SettingsLabelsDefaultsAndOldNamesMapOver()
        {
            Assert.That(ThirdPersonView.SeeSizeNames, Is.EqualTo(new[] { "Small", "Normal", "Large" }));
            Assert.That(CameraModes.SeeThroughSize, Is.EqualTo(SeeThroughSize.Normal), "default is Normal");
            Assert.That((int)SeeThroughSize.Small, Is.EqualTo(0));
            Assert.That((int)SeeThroughSize.Normal, Is.EqualTo(1));
            Assert.That((int)SeeThroughSize.Large, Is.EqualTo(2));

            Assert.That(ThirdPersonView.ParseSeeThroughSize("Half the view"), Is.EqualTo(SeeThroughSize.Normal), "B104 label maps to Normal");
            Assert.That(ThirdPersonView.ParseSeeThroughSize("half the view"), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("Half"), Is.EqualTo(SeeThroughSize.Normal), "B104 enum name maps to Normal");
            Assert.That(ThirdPersonView.ParseSeeThroughSize("half-the-view"), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("Normal"), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("Small"), Is.EqualTo(SeeThroughSize.Small));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("Large"), Is.EqualTo(SeeThroughSize.Large));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("0"), Is.EqualTo(SeeThroughSize.Small));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("1"), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("2"), Is.EqualTo(SeeThroughSize.Large));
            Assert.That(ThirdPersonView.ParseSeeThroughSize(null), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize(""), Is.EqualTo(SeeThroughSize.Normal));
            Assert.That(ThirdPersonView.ParseSeeThroughSize("unknown", SeeThroughSize.Large), Is.EqualTo(SeeThroughSize.Large));
        }

        [Test]
        public void TheFloorStaysWholeWhileWallsRoofsAndCeilingsFade()
        {
            var frame = MakeCamera(zoom: 1f, fov: 50f, aspect: 16f / 9f, pitchDeg: 18f, size: SeeThroughSize.Large);
            var eye = new Vector3(frame.From.x, frame.From.y, frame.From.z);
            float h = 18f;

            // Ground directly in front of the leader inside the fade circle stays completely whole
            var onFloor = new Vector3(0, 0f, -20f);
            Assert.That(ThirdPersonView.SeeThroughKeep(onFloor, Vector3.up, frame), Is.EqualTo(1f), "flat floor at feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, -10f, -20f), Vector3.up, frame), Is.EqualTo(1f), "water/ground below feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, h * .10f, -20f), new Vector3(0, .9f, -.43f), frame), Is.EqualTo(1f), "gentle sloped ground near feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(onFloor, Vector3.down, frame), Is.EqualTo(1f), "double-sided floor with flipped normal viewed from above");

            // Vertical walls at the same spot (even down at floor height) fade cleanly
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 0f, -20f), Vector3.back, frame),
                Is.LessThan(.5f), "vertical wall base at floor height fades");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, h * .6f, -20f), Vector3.back, frame),
                Is.EqualTo(ThirdPersonView.SeeKeep).Within(.05f), "vertical wall at chest height fades");

            // Upward-facing hut/house roofs above the leader fade so roofs don't block the view
            var onRoof = PointAtScreen(frame, frame.Right.w, frame.Up.w + .2f, frame.Fwd.w * .5f);
            onRoof.y = h * 1.6f;
            Assert.That(ThirdPersonView.SeeThroughKeep(onRoof, Vector3.up, frame),
                Is.LessThan(.5f), "upward-facing roof well above feet fades");

            // Downward-facing underside/ceiling viewed from below (eye lower than surface) fades
            var lowCam = MakeCamera(zoom: 1f, fov: 50f, aspect: 16f / 9f, pitchDeg: -10f, size: SeeThroughSize.Normal);
            var underBridge = new Vector3(0, lowCam.From.y + 8f, -35f);
            Assert.That(ThirdPersonView.SeeThroughKeep(underBridge, Vector3.down, lowCam),
                Is.LessThan(.5f), "ceiling/underside viewed from below fades");
            Assert.That(eye.y, Is.GreaterThan(0f));
        }

        [Test]
        public void TheLeaderAndWhatIsBehindStayWholeAndTheEdgeIsSoft()
        {
            float h = 18f;
            var frame = MakeCamera(zoom: 1f, fov: 50f, aspect: 16f / 9f, pitchDeg: 15f, size: SeeThroughSize.Normal, leaderHeight: h);
            var chest = new Vector3(0, h * .6f, 0);
            var head = new Vector3(0, h, 0);
            var feet = Vector3.zero;
            var fwd = new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z);
            float m = h * ThirdPersonView.SeeMarginHeights;

            Assert.That(ThirdPersonView.SeeThroughKeep(chest, Vector3.back, frame), Is.EqualTo(1f), "the chest");
            Assert.That(ThirdPersonView.SeeThroughKeep(head, Vector3.back, frame), Is.EqualTo(1f), "the head");
            Assert.That(ThirdPersonView.SeeThroughKeep(feet, Vector3.back, frame), Is.EqualTo(1f), "the feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(chest - fwd * (m * .5f), Vector3.back, frame), Is.EqualTo(1f), "body within margin in front of chest");
            Assert.That(ThirdPersonView.SeeThroughKeep(chest + fwd * 20f, Vector3.back, frame), Is.EqualTo(1f), "behind the leader");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(frame.From.x, frame.From.y, frame.From.z) - fwd * 10f, Vector3.back, frame), Is.EqualTo(1f), "behind the camera");

            // Even at steep top-down pitch (70°), the leader's head stays whole
            var steep = MakeCamera(zoom: 1f, fov: 50f, aspect: 16f / 9f, pitchDeg: 70f, size: SeeThroughSize.Large, leaderHeight: h);
            Assert.That(ThirdPersonView.SeeThroughKeep(head, Vector3.back, steep), Is.EqualTo(1f), "head kept at 70 deg pitch");

            // Soft edge rises monotonically from centre out to radius
            float midZ = frame.Fwd.w * .5f;
            float cx = frame.Right.w, cy = frame.Up.w, r = frame.From.w;
            float prev = 0f;
            for (int i = 0; i <= 12; i++)
            {
                float frac = i / 10f;
                var p = PointAtScreen(frame, cx + frac * r, cy, midZ);
                float k = ThirdPersonView.SeeThroughKeep(p, Vector3.back, frame);
                Assert.That(k, Is.GreaterThanOrEqualTo(prev - 1e-5f), $"rises out from centre ({frac:F1}r)");
                prev = k;
            }
            Assert.That(prev, Is.EqualTo(1f).Within(1e-5f), "reaches 1 past radius");
        }

        [Test]
        public void InvalidInputsAndLeaderBehindOrInsideMarginProduceOffWithoutNaN()
        {
            var eye = new Vector3(0, 10, -90);
            var chest = new Vector3(0, 10, 0);

            Assert.That(ThirdPersonView.SeeCircleRadius(float.NaN, 18f, 90f, .5f, 16f / 9f, .11f), Is.EqualTo(0f));
            Assert.That(ThirdPersonView.SeeCircleRadius(6f, float.NaN, 90f, .5f, 16f / 9f, .11f), Is.EqualTo(0f));
            Assert.That(ThirdPersonView.SeeCircleRadius(6f, 18f, float.NaN, .5f, 16f / 9f, .11f), Is.EqualTo(0f));
            Assert.That(ThirdPersonView.SeeCircleRadius(6f, 18f, 90f, float.NaN, 16f / 9f, .11f), Is.EqualTo(0f));
            Assert.That(ThirdPersonView.SeeCircleRadius(6f, 18f, 90f, .5f, float.PositiveInfinity, .11f), Is.EqualTo(0f));

            var nanChest = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                50f, 16f / 9f, new Vector3(float.NaN, 10, 0), 0f, 18f, SeeThroughSize.Normal);
            Assert.That(nanChest.From.w, Is.EqualTo(0f), "NaN chest turns off");

            var badFov = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                180f, 16f / 9f, chest, 0f, 18f, SeeThroughSize.Normal);
            Assert.That(badFov.From.w, Is.EqualTo(0f), "FOV >= 180 turns off");

            var behind = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                50f, 16f / 9f, eye - Vector3.forward * 5f, 0f, 18f, SeeThroughSize.Normal);
            Assert.That(behind.From.w, Is.EqualTo(0f), "leader behind camera turns off");

            var atCam = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                50f, 16f / 9f, eye, 0f, 18f, SeeThroughSize.Normal);
            Assert.That(atCam.From.w, Is.EqualTo(0f), "leader at camera turns off");

            var insideMargin = ThirdPersonView.MakeSeeThrough(eye, Vector3.right, Vector3.up, Vector3.forward,
                50f, 16f / 9f, eye + Vector3.forward * (18f * ThirdPersonView.SeeMarginHeights * .5f), 0f, 18f, SeeThroughSize.Normal);
            Assert.That(insideMargin.From.w, Is.EqualTo(0f), "leader closer than chest margin turns off");

            var nanFrame = new ThirdPersonView.SeeThroughFrame(new Vector4(0, 0, 0, float.NaN), default, default, default, default, default);
            Assert.That(ThirdPersonView.SeeThroughKeep(Vector3.zero, Vector3.back, nanFrame), Is.EqualTo(1f), "NaN radius keeps 1");
        }

        [Test]
        public void SmallNormalLargeStayStrictlyOrderedAcrossZoomsAndAspects()
        {
            foreach (float aspect in new[] { 16f / 9f, 21f / 9f, 4f / 3f, 9f / 16f })
            {
                foreach (float zoom in new[] { ThirdPersonView.MinZoom, 1f, 2f, 3f, 5f, ThirdPersonView.MaxZoom })
                {
                    var s = MakeCamera(zoom: zoom, fov: 50f, aspect: aspect, pitchDeg: 15f, size: SeeThroughSize.Small);
                    var n = MakeCamera(zoom: zoom, fov: 50f, aspect: aspect, pitchDeg: 15f, size: SeeThroughSize.Normal);
                    var l = MakeCamera(zoom: zoom, fov: 50f, aspect: aspect, pitchDeg: 15f, size: SeeThroughSize.Large);
                    Assert.That(s.From.w, Is.GreaterThan(0f).And.LessThan(n.From.w), $"aspect {aspect:F2} zoom {zoom}: Small < Normal");
                    Assert.That(n.From.w, Is.LessThan(l.From.w), $"aspect {aspect:F2} zoom {zoom}: Normal < Large");
                }
            }
        }
    }
}
