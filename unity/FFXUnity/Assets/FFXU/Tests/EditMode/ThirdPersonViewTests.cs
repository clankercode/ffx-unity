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
            // SeeThrough.hlsl and ThirdPersonView.SeeThroughKeep compute the same cone: a drift between them would let
            // the EditMode tests pass on maths the shader no longer runs
            string hlsl = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/SeeThrough.hlsl"));
            foreach (var line in new[]
            {
                "float stop = 1 - margin / len;",
                "if (t < 0 || t > stop) return 1;",
                "float r = radius * lerp(.25, 1, saturate(t / max(stop, 1e-3)));",
                "float inside = (1 - smoothstep(r - edge, r, d)) * saturate((stop - t) * len / margin);",
            })
                StringAssert.Contains(line, hlsl);
            StringAssert.Contains("!FFXU_SHADOW_CASTER", System.IO.File.ReadAllText(
                System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/ClassicSurface.hlsl")), "never in a shadow caster (R7)");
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

        // ---- the see-through fade ----

        [Test]
        public void SceneryOnTheLineToTheChestIsMostlySeeThrough()
        {
            var eye = new Vector3(0, 10, -60); var chest = new Vector3(0, 10, 0);
            float h = 18;
            float r = h * ThirdPersonView.SeeRadiusHeights, m = h * ThirdPersonView.SeeMarginHeights;
            float mid = ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), eye, chest, r, m);
            Assert.That(mid, Is.EqualTo(ThirdPersonView.SeeKeep).Within(.01f), "on the line halfway: a quarter left");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -30), eye, chest, 0, m), Is.EqualTo(1f), "radius 0: off");
        }

        [Test]
        public void TheLeaderAndWhatIsBesideOrBehindStayWhole()
        {
            var eye = new Vector3(0, 10, -60); var chest = new Vector3(0, 10, 0);
            float h = 18, r = h * ThirdPersonView.SeeRadiusHeights, m = h * ThirdPersonView.SeeMarginHeights;
            Assert.That(ThirdPersonView.SeeThroughKeep(chest, eye, chest, r, m), Is.EqualTo(1f), "the chest");
            Assert.That(ThirdPersonView.SeeThroughKeep(chest + new Vector3(0, 0, -m * .5f), eye, chest, r, m), Is.EqualTo(1f), "the body in front of the chest");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, 20), eye, chest, r, m), Is.EqualTo(1f), "behind the leader");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(0, 10, -70), eye, chest, r, m), Is.EqualTo(1f), "behind the camera");
            Assert.That(ThirdPersonView.SeeThroughKeep(new Vector3(r * 1.5f, 10, -20), eye, chest, r, m), Is.EqualTo(1f), "beside the line");
        }

        [Test]
        public void TheEdgeIsSoftAndTheConeNarrowsAtTheCamera()
        {
            var eye = new Vector3(0, 10, -60); var chest = new Vector3(0, 10, 0);
            float h = 18, r = h * ThirdPersonView.SeeRadiusHeights, m = h * ThirdPersonView.SeeMarginHeights;
            float prev = 0;
            for (float x = 0; x <= r * 1.1f; x += r / 10)
            {
                float k = ThirdPersonView.SeeThroughKeep(new Vector3(x, 10, -15), eye, chest, r, m);
                Assert.That(k, Is.GreaterThanOrEqualTo(prev - 1e-5f), $"rises out from the axis ({x:F1})");
                prev = k;
            }
            float nearCamera = ThirdPersonView.SeeThroughKeep(new Vector3(r * .5f, 10, -58), eye, chest, r, m);
            float nearLeader = ThirdPersonView.SeeThroughKeep(new Vector3(r * .5f, 10, -15), eye, chest, r, m);
            Assert.That(nearCamera, Is.GreaterThan(nearLeader), "the same offset fades less by the camera");
        }
    }
}
