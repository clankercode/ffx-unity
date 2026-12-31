// FFXU (lane B615, airship-map-hover-slow): the globe slows while the mouse is over the map, keeps that speed for a while
// after the last move, and eases back. The rig turns a camera about the globe's centre as the game does and steps the view
// (AirshipUiCameraHop) once a frame, so every figure is what is drawn, not the pace's own number.
#nullable enable
using System;
using System.Reflection;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.AirshipMapLooks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipHoverSlowB615Tests
    {
        private const float Idle = AirshipUiCameraHop.OrbitSpeedScale;
        private static readonly Vector3 Pivot = new Vector3(40f, 0f, -40f);

        /// <summary>The game's orbit at a steady rate, and the view over it.</summary>
        private sealed class Rig : IDisposable
        {
            internal const float DegPerSecond = 12f, Radius = 40f, Height = 59f;
            private readonly GameObject _go = new GameObject("TestAirshipHoverSlow");
            internal readonly AirshipUiCameraHop Hop;
            internal readonly float Dt;
            internal float Now = 1f, RawYaw = 20f, DrawnYaw, DrawnStep;
            internal Vector3 RawPos, Pos;
            internal Quaternion RawRot, Rot;

            internal Rig(float fps = 60f)
            {
                Dt = 1f / fps;
                Hop = _go.AddComponent<AirshipUiCameraHop>();
                Hop.Advance(Now);
                Hop.SetOrbitSlow(true);
                Draw();
            }

            /// <summary>The share of the game's own speed the last frame was drawn at.</summary>
            internal float Speed => DrawnStep / (DegPerSecond * Dt);

            internal void Frame(float cut = 0f)
            {
                Now += Dt;
                RawYaw += DegPerSecond * Dt + cut;
                Hop.Advance(Now);
                Draw();
            }

            /// <summary>Frames for <paramref name="seconds"/>, the pointer reported on each (null: no pointer over the map).</summary>
            internal void Run(float seconds, bool? moved = null, bool onPlace = false, Action? each = null)
            {
                int frames = Mathf.RoundToInt(seconds / Dt);
                for (int i = 0; i < frames; i++)
                {
                    if (moved is { } m) Hop.PointOverMap(m, onPlace);
                    Frame();
                    each?.Invoke();
                }
            }

            private void Draw()
            {
                float a = RawYaw * Mathf.Deg2Rad;
                RawPos = new Vector3(Pivot.x + Mathf.Sin(a) * Radius, Height, Pivot.z + Mathf.Cos(a) * Radius);
                RawRot = Quaternion.LookRotation(new Vector3(Pivot.x, -5f, Pivot.z) - RawPos, Vector3.up);
                Hop.ApplySlowOrbit(RawPos, RawRot, Pivot, out Pos, out Rot);
                float yaw = Mathf.Atan2(Pos.x - Pivot.x, Pos.z - Pivot.z) * Mathf.Rad2Deg;
                DrawnStep = Mathf.DeltaAngle(DrawnYaw, yaw);
                DrawnYaw = yaw;
            }

            public void Dispose() => UnityEngine.Object.DestroyImmediate(_go);
        }

        [Test]
        public void PointingAtTheMapEasesTheGlobeAlmostToAStop()
        {
            using var rig = new Rig();
            rig.Run(1f);
            Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "the idle speed before the pointer comes");

            float last = rig.Speed, worst = 0f;
            bool eased = true;
            rig.Run(1f, moved: true, each: () =>
            {
                worst = Mathf.Max(worst, Mathf.Abs(rig.Speed - last));
                eased &= rig.Speed <= last + 0.004f;
                last = rig.Speed;
            });
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "near a stop within a second");
            Assert.That(rig.Speed, Is.GreaterThan(0f), "never frozen, never turning back");
            Assert.That(AirshipOrbitPace.Slow / Idle, Is.InRange(0.05f, 0.1001f), "a tenth of the idle speed or less");
            Assert.That(eased, Is.True, "it only ever slows on the way");
            Assert.That(worst, Is.LessThan(0.06f * Idle * 2f), "no frame takes more than a small part of the change");
            Assert.That(rig.Pos.y, Is.EqualTo(Rig.Height).Within(1e-3f), "the height is the game's");
            Assert.That(new Vector2(rig.Pos.x - Pivot.x, rig.Pos.z - Pivot.z).magnitude, Is.EqualTo(Rig.Radius).Within(1e-2f),
                "so is the distance");
        }

        [Test]
        public void TheSlowSpeedHoldsOnAPlaceAndForAWhileAfterTheLastMove()
        {
            using var rig = new Rig();
            rig.Run(1f, moved: true, onPlace: true);
            rig.Run(3f * AirshipOrbitPace.HoldSeconds, moved: false, onPlace: true);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "a pointer resting on a place holds it");

            rig.Run(AirshipOrbitPace.HoldSeconds - 0.5f);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "still held just before the wait is over");

            // one small move on the open map starts the whole wait again
            rig.Hop.PointOverMap(moved: true, onPlace: false);
            rig.Run(AirshipOrbitPace.HoldSeconds - 0.5f, moved: false);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "a move starts the wait again");

            rig.Run(6f, moved: false);
            Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "a pointer resting on the open map lets it go");
            rig.Run(2f, moved: false, onPlace: true);
            Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle), "a place drifting under that pointer does not stop it again");
        }

        [Test]
        public void AfterTheHoldTheSpeedEasesBackToIdle()
        {
            using var rig = new Rig();
            rig.Run(1f, moved: true);
            rig.Run(AirshipOrbitPace.HoldSeconds - 0.1f);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f));

            float last = rig.Speed, worst = 0f;
            bool rising = true;
            void Watch()
            {
                worst = Mathf.Max(worst, Mathf.Abs(rig.Speed - last));
                rising &= rig.Speed >= last - 0.004f;
                last = rig.Speed;
            }
            rig.Run(1.1f, each: Watch);
            Assert.That(rig.Speed, Is.InRange(0.1f, 0.4f), "a second in it is still on its way");
            rig.Run(5f, each: Watch);
            Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle), "exactly the idle speed at the end");
            Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f));
            Assert.That(rising, Is.True, "it only ever speeds up on the way");
            Assert.That(worst, Is.LessThan(0.02f), "slower to start than to stop");
        }

        [Test]
        public void ChangingSpeedNeverJumpsTheView()
        {
            using var rig = new Rig();
            float full = Rig.DegPerSecond * rig.Dt * Idle, least = float.MaxValue, most = float.MinValue, sum = 0f;
            float from = rig.DrawnYaw;
            bool slowed = false;
            void Watch()
            {
                least = Mathf.Min(least, rig.DrawnStep);
                most = Mathf.Max(most, rig.DrawnStep);
                sum += rig.DrawnStep;
                slowed |= rig.Speed < 0.1f;
            }
            rig.Run(0.7f, each: Watch);
            rig.Run(0.15f, moved: true, each: Watch); // caught on its way down
            rig.Run(AirshipOrbitPace.HoldSeconds + 0.8f, each: Watch); // and on its way up
            rig.Run(0.4f, moved: true, onPlace: true, each: Watch);
            rig.Run(AirshipOrbitPace.HoldSeconds + 6f, each: Watch);
            Assert.That(slowed, Is.True, "the script reached the slow speed");
            Assert.That(least, Is.GreaterThanOrEqualTo(-2e-3f), "no frame turns the globe back");
            Assert.That(most, Is.LessThanOrEqualTo(full + 2e-3f), "no frame catches up what was held back");
            Assert.That(Mathf.DeltaAngle(from + sum, rig.DrawnYaw), Is.EqualTo(0f).Within(0.05f), "the angle is the sum of its steps");
        }

        [Test]
        public void WithoutThePointerTheOrbitIsTheHalfSpeedOneItWas()
        {
            using var rig = new Rig();
            bool has = false;
            float lastYaw = 0f, counter = 0f;
            AirshipHopMath.StepSlowOrbit(rig.RawPos, rig.RawRot, Pivot, Idle, true, ref has, ref lastYaw, ref counter, out _, out _);
            float off = 0f;
            rig.Run(20f, each: () =>
            {
                rig.Hop.KeysMove();
                AirshipHopMath.StepSlowOrbit(rig.RawPos, rig.RawRot, Pivot, Idle, true, ref has, ref lastYaw, ref counter,
                    out var pos, out _);
                off = Mathf.Max(off, Vector3.Distance(pos, rig.Pos));
            });
            Assert.That(off, Is.EqualTo(0f), "every frame is lane B586's, to the bit");
            // a mouse nobody touches does nothing, even with places drifting under it
            rig.Run(3f, moved: false, onPlace: true);
            Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle));
        }

        [Test]
        public void TheKeysTakeTheHoldFromAPointerLeftOnAPlace()
        {
            using var rig = new Rig();
            rig.Run(1f, moved: true, onPlace: true);
            rig.Hop.KeysMove();
            rig.Run(AirshipOrbitPace.HoldSeconds - 0.5f, moved: false, onPlace: true);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "the wait runs from the last move");
            rig.Run(7f, moved: false, onPlace: true);
            Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "then the keys have the idle globe, pointer or not");
        }

        [Test]
        public void ACameraCutPassesThroughWhileSlowed()
        {
            using var rig = new Rig();
            rig.Run(2f, moved: true);
            float counter = rig.Hop.OrbitCounterYaw;
            rig.Hop.PointOverMap(true, false);
            rig.Frame(cut: 90f);
            Assert.That(rig.DrawnStep, Is.EqualTo(90f + Rig.DegPerSecond * rig.Dt).Within(0.05f), "the cut is drawn whole");
            Assert.That(rig.Hop.OrbitCounterYaw, Is.EqualTo(counter), "and is not taken for the orbit");
            rig.Run(0.5f, moved: true);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "the slow speed goes on after it");
        }

        [Test]
        public void APlaceTheViewFlewToStaysOnItsAnchorWhileTheGlobeSlows()
        {
            using var rig = new Rig();
            var panel = new Vector2(1920f, 1080f);
            var anchor = new Vector2(1100f, 520f);
            var uv = new Vector2(0.45f, 0.55f);
            var projection = Matrix4x4.Perspective(42f, panel.x / panel.y, 0.3f, 1000f);
            rig.Hop.Aim(uv, anchor, 1f, 0.34f, 14f);
            rig.Run(3f);
            float size = AirshipMapMath.BoardSize, off = 0f;
            var target = new Vector3(uv.x * size, 0f, uv.y * size - size);
            bool posed = true;
            void Watch()
            {
                posed &= rig.Hop.Pose(rig.Pos, rig.Rot, projection, new Rect(0f, 0f, 1f, 1f), panel, out var pos, out var rot);
                Vector3 ray = AirshipHopMath.Ray(rot, projection, new Vector2(anchor.x / panel.x, 1f - anchor.y / panel.y));
                off = Mathf.Max(off, Vector3.Distance(pos - ray * (pos.y / ray.y), target));
            }
            rig.Run(1.5f, moved: true, each: Watch);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f));
            rig.Run(AirshipOrbitPace.HoldSeconds + 5f, each: Watch);
            Assert.That(posed, Is.True);
            Assert.That(off, Is.LessThan(0.05f), "the place never leaves the point it is held at");
        }

        [Test]
        public void ALookSwitchKeepsTheSlowSpeedAndAReopenedScreenStartsAtIdle()
        {
            using var rig = new Rig();
            rig.Run(1f, moved: true);
            rig.Hop.Release();
            rig.Hop.SetOrbitSlow(true);
            rig.Run(0.5f);
            Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "Glass <-> Minimal in one frame");

            rig.Hop.Release();
            rig.Run(0.5f);
            rig.Hop.SetOrbitSlow(true);
            rig.Frame();
            Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle), "a screen that was shut opens on the idle globe");
        }

        [Test]
        public void TheEaseIsTheSameAtAnyFrameRate()
        {
            using var slow = new Rig(30f);
            using var fast = new Rig(240f);
            foreach (var rig in new[] { slow, fast })
            {
                rig.Run(0.2f, moved: true);
                rig.Run(AirshipOrbitPace.HoldSeconds + 1f);
            }
            Assert.That(slow.Hop.OrbitScale, Is.EqualTo(fast.Hop.OrbitScale).Within(0.02f));
            Assert.That(slow.Hop.OrbitScale, Is.InRange(0.1f, 0.4f), "both caught on the way up");
        }

        // ---- the screen: what counts as pointing at the map ---------------------------------------------------------

        private static void Tick(AirshipUiScreen screen) =>
            typeof(AirshipUiScreen).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(screen, null);

        [TestCase(true)]
        [TestCase(false)]
        public void MovingOverTheMapSlowsTheGlobeAndMovingOverThePanelsDoesNot(bool glass)
        {
            var screen = AirshipUiScreen.Create(glass ? AirshipUiTake.Glass : AirshipUiTake.Readout);
            using var rig = new Rig();
            try
            {
                screen.ReadDevices = false;
                screen.Clock = () => rig.Now;
                screen.UseHopForTest(rig.Hop);

                void Wiggle(Vector2 at)
                {
                    for (int i = 0; i < 60; i++)
                    {
                        screen.PointerMove(at + new Vector2(i % 2 * 4f, 0f));
                        rig.Frame();
                    }
                }
                Wiggle(screen.RowCentre(3));
                Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "the list");
                Wiggle(screen.CoverRect(screen.CoverCount - 1).center);
                Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "the look chip");
                Wiggle(new Vector2(-300f, 500f));
                Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "outside the window");

                var open = new Vector2(800f, 500f);
                screen.PointerMove(open);
                for (int i = 0; i < 60; i++) { screen.PointerMove(open); rig.Frame(); }
                Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "the move onto the open map");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }
        }

        [Test]
        public void ASlowAimAtAHighFrameRateCountsAndATremorDoesNot()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            using var rig = new Rig(240f);
            try
            {
                screen.ReadDevices = false;
                screen.Clock = () => rig.Now;
                screen.UseHopForTest(rig.Hop);
                var at = new Vector2(800f, 500f);
                for (int i = 0; i < 240; i++) { screen.PointerMove(at + new Vector2(i % 2, 0f)); rig.Frame(); }
                Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle), "a mouse trembling by a pixel on the desk");
                // 60 units a second: a quarter of a unit a frame
                for (int i = 0; i < 480; i++) { screen.PointerMove(at + new Vector2(i * 0.25f, 0f)); rig.Frame(); }
                Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.02f), "a slow aim");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }
        }

        [Test]
        public void AScreenShownAgainDoesNotTakeAMouseMovedMeanwhileForAMove()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            using var rig = new Rig();
            try
            {
                screen.ReadDevices = false;
                screen.Clock = () => rig.Now;
                screen.UseHopForTest(rig.Hop);
                screen.PointerMove(new Vector2(800f, 500f));
                screen.Show(false);
                rig.Run(1f);
                screen.Show(true);
                for (int i = 0; i < 60; i++) { screen.PointerMove(new Vector2(700f, 400f)); rig.Frame(); }
                Assert.That(rig.Hop.OrbitScale, Is.EqualTo(Idle));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }
        }

        [Test]
        public void ARestingPointerHoldsOnAPlaceUntilTheKeysMoveTheCursor()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            using var rig = new Rig();
            try
            {
                screen.ReadDevices = false;
                screen.Clock = () => rig.Now;
                screen.UseHopForTest(rig.Hop);
                var at = new Vector2(800f, 500f);
                screen.ConfigureMarkForLabelTest(2, at, new Vector2(120f, 30f));
                void Rest(float seconds)
                {
                    int frames = Mathf.RoundToInt(seconds / rig.Dt);
                    for (int i = 0; i < frames; i++) { screen.PointerMove(at); rig.Frame(); }
                }
                screen.PointerMove(at + new Vector2(60f, 0f));
                Rest(AirshipOrbitPace.HoldSeconds + 8f);
                Assert.That(screen.HoveredMarkIndex, Is.EqualTo(2));
                Assert.That(rig.Speed, Is.EqualTo(AirshipOrbitPace.Slow).Within(0.01f), "held for as long as it rests there");
                screen.Step(1);
                Rest(AirshipOrbitPace.HoldSeconds + 6f);
                Assert.That(rig.Speed, Is.EqualTo(Idle).Within(0.01f), "the keys took over");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }
        }

        [Test]
        public void LettingAPointersChoiceGoKeepsTheGlobeWhereItIs()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            using var rig = new Rig();
            try
            {
                screen.ReadDevices = false;
                screen.Clock = () => rig.Now;
                screen.UseHopForTest(rig.Hop);
                var at = new Vector2(800f, 500f);
                screen.ConfigureMarkForLabelTest(2, at, new Vector2(120f, 30f));
                Tick(screen);
                rig.Run(4f);
                screen.PointerMove(at + new Vector2(60f, 0f));
                screen.PointerMove(at);
                screen.Click(at);
                Tick(screen);
                rig.Run(1f);
                Assert.That(screen.Cursor.Chosen, Is.GreaterThanOrEqualTo(0));

                screen.BackKey();
                Tick(screen);
                Assert.That(screen.Cursor.Chosen, Is.EqualTo(-1));
                float least = float.MaxValue, most = float.MinValue;
                rig.Run(2f, each: () => { least = Mathf.Min(least, rig.Speed); most = Mathf.Max(most, rig.Speed); });
                Assert.That(least, Is.GreaterThan(0f), "the globe does not turn back to the game's own angle");
                Assert.That(most, Is.LessThan(0.1f), "and stays slow: the pointer was just used");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }
        }

        [Test]
        public void ThePaceAllocatesNothingAFrame()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            using var rig = new Rig();
            var hop = rig.Hop;
            float now = rig.Now;
            Vector3 pos = rig.RawPos;
            Quaternion rot = rig.RawRot;
            void Frames(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    now += 1f / 60f;
                    hop.PointOverMap(i % 200 == 0, i % 3 == 0);
                    if (i % 500 == 0) hop.KeysMove();
                    hop.Advance(now);
                    hop.ApplySlowOrbit(pos, rot, Pivot, out _, out _);
                }
            }
            long bytes = Allocations.LeastBytes(() => Frames(10), () =>
            {
                long before = AllocCounter.TotalBytes();
                Frames(2000);
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0L));
        }
    }
}
