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

        // ---- the see-through fade (lane B104: on-screen ellipse + floor guard) ----

        private static ThirdPersonView.SeeThroughFrame MakeCamera(float distance = 90f, float fov = 50f, float aspect = 16f / 9f,
            float pitchDeg = 15f, SeeThroughSize size = SeeThroughSize.Half, float leaderHeight = 18f)
        {
            var feet = Vector3.zero;
            var chest = new Vector3(0, leaderHeight * .6f, 0);
            var pivot = new Vector3(0, leaderHeight * .85f, 0);
            var rot = Quaternion.Euler(pitchDeg, 0, 0);
            var eye = pivot - rot * Vector3.forward * distance;
            return ThirdPersonView.MakeSeeThrough(eye, rot * Vector3.right, rot * Vector3.up, rot * Vector3.forward,
                fov, aspect, chest, feet.y, leaderHeight, ThirdPersonView.SeeScreenShare(size));
        }

        private static Vector3 PointAtNdc(in ThirdPersonView.SeeThroughFrame frame, float sx, float sy, float depth)
        {
            // Invert screen = (dot(v, rx), dot(v, uy)) / z where rx = right/tanX, uy = up/tanY.
            var eye = new Vector3(frame.From.x, frame.From.y, frame.From.z);
            var rx = new Vector3(frame.Right.x, frame.Right.y, frame.Right.z);
            var uy = new Vector3(frame.Up.x, frame.Up.y, frame.Up.z);
            var fwd = new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z);
            var rightUnit = rx.normalized;
            var upUnit = uy.normalized;
            float tanX = 1f / rx.magnitude, tanY = 1f / uy.magnitude;
            return eye + fwd * depth + rightUnit * (sx * tanX * depth) + upUnit * (sy * tanY * depth);
        }

        private static float MeasureScreenShare(in ThirdPersonView.SeeThroughFrame frame, float depth, int grid = 120)
        {
            int faded = 0, total = grid * grid;
            var wallNormal = -new Vector3(frame.Fwd.x, frame.Fwd.y, frame.Fwd.z);
            for (int iy = 0; iy < grid; iy++)
            {
                float sy = -1f + 2f * (iy + .5f) / grid;
                for (int ix = 0; ix < grid; ix++)
                {
                    float sx = -1f + 2f * (ix + .5f) / grid;
                    var w = PointAtNdc(frame, sx, sy, depth);
                    if (ThirdPersonView.SeeThroughKeep(w, wallNormal, frame) < 1f - 1e-4f) faded++;
                }
            }
            return (float)faded / total;
        }

        [Test]
        public void EachSizeSettingCoversItsOnScreenShareWithKeepAtCentreAndOneAtEdge()
        {
            Assert.That(ThirdPersonView.SeeSizeNames, Is.EqualTo(new[] { "Small", "Half the view", "Large" }));
            Assert.That(CameraModes.SeeThroughSize, Is.EqualTo(SeeThroughSize.Half), "default is Half the view");

            foreach (var (size, expectedShare) in new[]
            {
                (SeeThroughSize.Small, .20f),
                (SeeThroughSize.Half, .50f),
                (SeeThroughSize.Large, .75f),
            })
            {
                var frame = MakeCamera(distance: 90f, fov: 50f, aspect: 16f / 9f, pitchDeg: 0f, size: size);
                float midZ = frame.Fwd.w * .5f;
                float cx = frame.Right.w, cy = frame.Up.w, r = frame.From.w;
                var wallNormal = Vector3.back;

                // Centre on the leader keeps SeeKeep
                var atCentre = PointAtNdc(frame, cx, cy, midZ);
                Assert.That(ThirdPersonView.SeeThroughKeep(atCentre, wallNormal, frame),
                    Is.EqualTo(ThirdPersonView.SeeKeep).Within(.01f), $"{size}: centre keeps SeeKeep");

                // Points right at the region's edge on screen (left, right, top, bottom) keep ~1, just inside fade
                foreach (var dir in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
                {
                    var atEdge = PointAtNdc(frame, cx + dir.x * r, cy + dir.y * r, midZ);
                    var justIn = PointAtNdc(frame, cx + dir.x * (r * .85f), cy + dir.y * (r * .85f), midZ);
                    Assert.That(ThirdPersonView.SeeThroughKeep(atEdge, wallNormal, frame),
                        Is.EqualTo(1f).Within(1e-4f), $"{size}: edge {dir} keeps 1");
                    Assert.That(ThirdPersonView.SeeThroughKeep(justIn, wallNormal, frame),
                        Is.LessThan(1f), $"{size}: just inside {dir} fades");
                }

                // Total area share on screen matches 20% / 50% / 75% (within ~2%)
                float measured = MeasureScreenShare(frame, midZ);
                Assert.That(measured, Is.EqualTo(expectedShare).Within(.02f), $"{size}: screen share");
            }

            // Radius 0 (Game mode and every other camera): always 1
            var off = ThirdPersonView.SeeThroughFrame.Off;
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), Vector3.back, off), Is.EqualTo(1f), "off keeps 1");
            var zeroShare = ThirdPersonView.MakeSeeThrough(new Vector3(0, 10, -90), Vector3.right, Vector3.up, Vector3.forward,
                50f, 16f / 9f, new Vector3(0, 10, 0), 0f, 18f, 0f);
            Assert.That(zeroShare.From.w, Is.EqualTo(0f), "share 0 produces radius 0");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), Vector3.back, zeroShare), Is.EqualTo(1f), "share 0 keeps 1");
        }

        [Test]
        public void OnScreenShareStaysTheSameAcrossZoomsFieldsOfViewAndAspects()
        {
            var near = MakeCamera(distance: 60f, fov: 50f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Half);
            var far = MakeCamera(distance: 240f, fov: 50f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Half);
            var narrowFov = MakeCamera(distance: 90f, fov: 35f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Half);
            var wideFov = MakeCamera(distance: 90f, fov: 80f, aspect: 16f / 9f, pitchDeg: 0f, size: SeeThroughSize.Half);
            var square43 = MakeCamera(distance: 90f, fov: 50f, aspect: 4f / 3f, pitchDeg: 0f, size: SeeThroughSize.Half);

            float sNear = MeasureScreenShare(near, near.Fwd.w * .5f);
            float sFar = MeasureScreenShare(far, far.Fwd.w * .5f);
            float sNarrow = MeasureScreenShare(narrowFov, narrowFov.Fwd.w * .5f);
            float sWide = MeasureScreenShare(wideFov, wideFov.Fwd.w * .5f);
            float s43 = MeasureScreenShare(square43, square43.Fwd.w * .5f);

            Assert.That(sNear, Is.EqualTo(.50f).Within(.02f), "near zoom");
            Assert.That(sFar, Is.EqualTo(sNear).Within(.01f), "far zoom matches near zoom");
            Assert.That(sNarrow, Is.EqualTo(sNear).Within(.01f), "narrow FOV matches");
            Assert.That(sWide, Is.EqualTo(sNear).Within(.01f), "wide FOV matches");
            Assert.That(s43, Is.EqualTo(sNear).Within(.01f), "4:3 aspect matches 16:9");
        }

        [Test]
        public void TheFloorStaysWholeWhileWallsRoofsAndCeilingsFade()
        {
            var frame = MakeCamera(distance: 90f, fov: 50f, aspect: 16f / 9f, pitchDeg: 18f, size: SeeThroughSize.Large);
            var eye = new Vector3(frame.From.x, frame.From.y, frame.From.z);
            float h = 18f;

            // Ground directly in front of the leader inside the fade ellipse stays completely whole
            var onFloor = new Vector3(0, 0f, -35f);
            Assert.That(ThirdPersonView.SeeThroughKeep(onFloor, Vector3.up, frame), Is.EqualTo(1f), "flat floor at feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, -10f, -35f), Vector3.up, frame), Is.EqualTo(1f), "water/ground below feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, h * .10f, -35f), new Vector3(0, .9f, -.43f), frame), Is.EqualTo(1f), "gentle sloped ground near feet");
            Assert.That(ThirdPersonView.SeeThroughKeep(onFloor, Vector3.down, frame), Is.EqualTo(1f), "double-sided floor with flipped normal viewed from above");

            // Vertical walls at the same spot (even down at floor height) fade cleanly
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 0f, -35f), Vector3.back, frame),
                Is.LessThan(.5f), "vertical wall base at floor height fades");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, h * .6f, -35f), Vector3.back, frame),
                Is.EqualTo(ThirdPersonView.SeeKeep).Within(.05f), "vertical wall at chest height fades");

            // Upward-facing hut/house roofs above the leader fade so roofs don't block the view
            var onRoof = PointAtNdc(frame, frame.Right.w, frame.Up.w + .2f, frame.Fwd.w * .5f);
            onRoof.y = h * 1.6f;
            Assert.That(ThirdPersonView.SeeThroughKeep(onRoof, Vector3.up, frame),
                Is.LessThan(.5f), "upward-facing roof well above feet fades");

            // Downward-facing underside/ceiling viewed from below (eye lower than surface) fades
            var lowCam = MakeCamera(distance: 90f, fov: 50f, aspect: 16f / 9f, pitchDeg: -10f, size: SeeThroughSize.Half);
            var underBridge = new Vector3(0, lowCam.From.y + 8f, -35f);
            Assert.That(ThirdPersonView.SeeThroughKeep(underBridge, Vector3.down, lowCam),
                Is.LessThan(.5f), "ceiling/underside viewed from below fades");
            Assert.That(eye.y, Is.GreaterThan(0f));
        }

        [Test]
        public void TheLeaderAndWhatIsBehindStayWholeAndTheEdgeIsSoft()
        {
            float h = 18f;
            var frame = MakeCamera(distance: 90f, fov: 50f, aspect: 16f / 9f, pitchDeg: 15f, size: SeeThroughSize.Half, leaderHeight: h);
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
            var steep = MakeCamera(distance: 90f, fov: 50f, aspect: 16f / 9f, pitchDeg: 70f, size: SeeThroughSize.Large, leaderHeight: h);
            Assert.That(ThirdPersonView.SeeThroughKeep(head, Vector3.back, steep), Is.EqualTo(1f), "head kept at 70 deg pitch");

            // Soft edge rises monotonically from centre out to radius
            float midZ = frame.Fwd.w * .5f;
            float cx = frame.Right.w, cy = frame.Up.w, r = frame.From.w;
            float prev = 0f;
            for (int i = 0; i <= 12; i++)
            {
                float frac = i / 10f;
                var p = PointAtNdc(frame, cx + frac * r, cy, midZ);
                float k = ThirdPersonView.SeeThroughKeep(p, Vector3.back, frame);
                Assert.That(k, Is.GreaterThanOrEqualTo(prev - 1e-5f), $"rises out from centre ({frac:F1}r)");
                prev = k;
            }
            Assert.That(prev, Is.EqualTo(1f).Within(1e-5f), "reaches 1 past radius");
        }
    }
}
