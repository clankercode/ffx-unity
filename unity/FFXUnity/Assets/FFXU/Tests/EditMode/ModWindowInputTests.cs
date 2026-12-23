// FFXU (lane B610, mod-ui-repairs): the wheel, the right stick and the triggers go to a mod window or to the cameras, never both.
#nullable enable
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Tests
{
    public sealed class ModWindowInputTests
    {
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        private InputSettings.BackgroundBehavior _behaviour;
        private Gamepad? _pad;
        private Mouse? _mouse;
        private GameObject? _object;
        private Camera? _camera;
        private CameraModes? _modes;

        [SetUp]
        public void SetUp()
        {
            _behaviour = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _pad = InputSystem.AddDevice<Gamepad>("B610Pad");
            _pad.MakeCurrent();
            _mouse = InputSystem.AddDevice<Mouse>("B610Mouse");
            _object = new GameObject("B610 camera") { hideFlags = HideFlags.HideAndDontSave };
            _camera = _object.AddComponent<Camera>();
            _modes = FrameCall.Bare<CameraModes>();
            FrameCall.Set(_modes, "_freeFov", 60f);
            FrameCall.Set(_modes, "_freeFovWanted", 60f);
            ModKeys.PointerOverWindow = false;
            ModWindowInput.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            ModKeys.PointerOverWindow = false;
            ModWindowInput.Clear();
            if (_pad is { added: true }) InputSystem.RemoveDevice(_pad);
            if (_mouse is { added: true }) InputSystem.RemoveDevice(_mouse);
            InputSystem.settings.backgroundBehavior = _behaviour;
            if (_object != null) Object.DestroyImmediate(_object);
        }

        private T Get<T>(string field) => (T)typeof(CameraModes).GetField(field, Any)!.GetValue(_modes)!;

        /// <summary>One frame of the Free camera with its input on, as LateUpdate runs it.</summary>
        private void Free() => typeof(CameraModes).GetMethod("Free", Any)!.Invoke(_modes, new object?[] { null, _camera, 1f / 60f, true });

        private static float Wheel() => (float)typeof(CameraModes).GetMethod("Wheel", Any)!.Invoke(null, null)!;

        [Test]
        public void TheWheelOverAModWindowLeavesTheCameraAlone()
        {
            InputSystem.QueueStateEvent(_mouse!, new MouseState { scroll = new Vector2(0, 1) });
            InputSystem.Update();
            Assert.That(Wheel(), Is.GreaterThan(0f), "off the window the wheel is the camera's");
            ModKeys.PointerOverWindow = true;
            Free();
            Assert.That(Get<float>("_freeFovWanted"), Is.EqualTo(60f), "over the window the Free camera's view stays as wide as it was");
            Assert.That(Wheel(), Is.EqualTo(0f), "Third person's zoom reads the same wheel");
            ModKeys.PointerOverWindow = false;
            Free();
            Assert.That(Get<float>("_freeFovWanted"), Is.Not.EqualTo(60f), "off it again the wheel changes the view");
        }

        [Test]
        public void TheStickThatScrollsAModWindowDoesNotTurnTheCamera()
        {
            InputSystem.QueueStateEvent(_pad!, new GamepadState { rightStick = new Vector2(1f, -1f) });
            InputSystem.Update();
            ModWindowInput.SetPad(stick: true, left: false, right: false);
            Free();
            Assert.That(Get<float>("_yaw"), Is.EqualTo(0f), "the stick is the window's");
            Assert.That(Get<float>("_pitch"), Is.EqualTo(0f));
            ModWindowInput.SetPad(false, false, false);
            Free();
            Assert.That(Get<float>("_yaw"), Is.Not.EqualTo(0f), "with no window to scroll it turns the camera");
        }

        [Test]
        public void TheTriggerThatWorksAModWindowDoesNotMoveTheFreeCamera()
        {
            InputSystem.QueueStateEvent(_pad!, new GamepadState { rightTrigger = 1f });
            InputSystem.Update();
            ModWindowInput.SetPad(stick: false, left: true, right: true);
            Free();
            Assert.That(Get<Vector3>("_freePosition").y, Is.EqualTo(0f), "R2 is the window's");
            ModWindowInput.SetPad(stick: false, left: true, right: false);
            Free();
            float up = Get<Vector3>("_freePosition").y;
            Assert.That(up, Is.GreaterThan(0f), "a window that takes L2 alone leaves R2 to the camera");
            InputSystem.QueueStateEvent(_pad!, new GamepadState { leftTrigger = 1f });
            InputSystem.Update();
            Free();
            Assert.That(Get<Vector3>("_freePosition").y, Is.EqualTo(up), "and L2 is the window's");
        }

        // ---- the game's half ----

        private static object? Field(GameInput input, string name) => typeof(GameInput).GetField(name, Any)!.GetValue(input);

        [Test]
        public void TheGameGetsNeitherTheWheelNorThePadAWindowTakes()
        {
            using var game = new FFXU.Interop.FfxGame(false);
            using var input = new GameInput();
            long update = 100;
            void Frame()
            {
                InputSystem.Update();
                input.Poll(game, focused: true, captured: false, update: ++update);
            }
            FFXU.Interop.PadState Sent() => ((FFXU.Interop.PadState[])Field(input, "_sentPads")!)[System.Array.IndexOf((Gamepad[])Field(input, "_pads")!, _pad)];
            var wheel = new MouseState { position = new Vector2(Screen.width / 2f, Screen.height / 2f), scroll = new Vector2(0, 1) };
            var pushed = new GamepadState { rightStick = new Vector2(0, -1), leftTrigger = 1f, rightTrigger = 1f };
            _mouse!.MakeCurrent();
            try
            {
                ModKeys.PointerOverWindow = true;
                ModWindowInput.SetPad(true, true, true);
                int before = GameInput.WheelsSent;
                InputSystem.QueueStateEvent(_mouse, wheel);
                InputSystem.QueueStateEvent(_pad!, pushed);
                Frame();
                Assert.That(GameInput.WheelsSent, Is.EqualTo(before), "the wheel is the window's");
                Assert.That((Sent().ThumbRY, Sent().LeftTrigger, Sent().RightTrigger), Is.EqualTo(((short)0, (byte)0, (byte)0)), "and so is the pad's part");

                ModKeys.PointerOverWindow = false;
                ModWindowInput.SetPad(false, false, false);
                InputSystem.QueueStateEvent(_mouse, wheel);
                Frame();
                Assert.That(GameInput.WheelsSent, Is.EqualTo(before + 1), "off the window the game gets the wheel");
                Assert.That(Sent().ThumbRY, Is.Not.Zero, "and the stick");
                Assert.That(Sent().LeftTrigger, Is.Zero, "a trigger the window took stays from the game until it is let go");
                InputSystem.QueueStateEvent(_pad!, new GamepadState());
                Frame();
                InputSystem.QueueStateEvent(_pad!, pushed);
                Frame();
                Assert.That(Sent().LeftTrigger, Is.Not.Zero, "pressed again it is the game's");
            }
            finally { input.ReleaseHeld(game); }
        }
    }
}
