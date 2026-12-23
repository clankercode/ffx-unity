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
    }
}
