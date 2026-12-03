using System;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FFXU.Runtime
{
    internal sealed class GameInput
    {
        private readonly bool[] _sentKeys = new bool[256];
        private readonly bool[] _blockedKeys = new bool[256];
        private readonly bool[] _blockedMouse = new bool[5];
        private readonly PadState[] _blockedPads = new PadState[4];
        private bool _pcCaptured;
        private readonly double[] _taps = new double[256];
        private readonly bool[] _mouseButtons = new bool[5];
        private readonly Gamepad[] _pads = new Gamepad[4];
        private readonly PadState[] _sentPads = new PadState[4];
        private readonly PadVibration[] _sentVibration = new PadVibration[4];
        private bool _mouseInside;
        private Vector2Int _mousePosition;

        // Update-paced taps (TapUpdates): queued presses per key, the game update a press holds until, and the update
        // a released key stays up until, so the game samples every press down and every release up whatever the
        // frame rate or the machine's load.
        private readonly int[] _queued = new int[256];
        private readonly int[] _queuedHold = new int[256];
        private readonly long[] _holdUntil = new long[256];
        private readonly long[] _upUntil = new long[256];
        // Wall-clock caps on the same: a press that pauses the game (Start, a menu that halts the field) stops the
        // update number, so the release would never come by updates alone.
        private readonly double[] _holdDeadline = new double[256];
        private readonly double[] _upDeadline = new double[256];
        private const double HoldCapBase = 0.25, HoldCapPerUpdate = 0.05, UpCap = 0.1;

        public void Tap(int scan, double until)
        {
            if ((uint)scan > 255 || scan <= 1 || _pcCaptured) return;
            _taps[scan] = Math.Max(until, _taps[scan]);
        }

        /// <summary>
        /// Queues one press of <paramref name="scan"/> held for <paramref name="updates"/> of the game's updates, then
        /// released for at least two before the next queued press of the same key: taps measured in the game's
        /// updates, not wall time, so none is missed when updates come slowly.
        /// </summary>
        public void TapUpdates(int scan, int updates)
        {
            if ((uint)scan > 255 || scan <= 1 || _pcCaptured) return;
            _queued[scan]++;
            _queuedHold[scan] = Math.Max(1, updates);
        }

        /// <summary>
        /// FFXU's own keys, never the game's: Escape (the PC menu, or back), Minus (the FPS HUD), and gd-ffx's
        /// F7 (RemasterKey), F8 (Replacements.Key), F9 (FpsKey), F10 (OptionsKey), F11 (FullscreenKey),
        /// F12 (DebugKey). F1 to F4 are the game's boosters. The game binds nothing to Minus by default.
        /// </summary>
        public static bool OwnKey(Key key) => key is Key.Escape or Key.Minus or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.F12;

        private static readonly int[] PadBits = { 1, 2, 4, 8, 16, 64, 128, 256, 512, 4096, 8192, 16384, 32768 };
        private static readonly string[] PadNames = { "D-pad up", "D-pad down", "D-pad left", "D-pad right", "Start", "Left stick", "Right stick", "L1", "R1", "South", "East", "West", "North" };
        internal static int PressedPad(Gamepad pad)
        {
            if (pad == null) return 0;
            if (pad.dpad.up.wasPressedThisFrame) return 1;
            if (pad.dpad.down.wasPressedThisFrame) return 2;
            if (pad.dpad.left.wasPressedThisFrame) return 4;
            if (pad.dpad.right.wasPressedThisFrame) return 8;
            if (pad.startButton.wasPressedThisFrame) return 16;
            if (pad.leftStickButton.wasPressedThisFrame) return 64;
            if (pad.rightStickButton.wasPressedThisFrame) return 128;
            if (pad.leftShoulder.wasPressedThisFrame) return 256;
            if (pad.rightShoulder.wasPressedThisFrame) return 512;
            if (pad.buttonSouth.wasPressedThisFrame) return 4096;
            if (pad.buttonEast.wasPressedThisFrame) return 8192;
            if (pad.buttonWest.wasPressedThisFrame) return 16384;
            return pad.buttonNorth.wasPressedThisFrame ? 32768 : 0;
        }
        internal static void Bind(int action, int control, bool pad)
        {
            var prefs = UserSettings.Current;
            var table = pad ? prefs.PadButtons : prefs.Keys;
            Array.Resize(ref table, pad ? 16 : 256);
            for (int i = 0; i < table.Length; i++)
                if (table[i] == action) table[i] = 0;
            int source = pad ? PadIndex(action) : action;
            int destination = pad ? PadIndex(control) : control;
            table[source] = action == control ? 0 : -1;
            if (action != control) table[destination] = action;
            if (pad) prefs.PadButtons = table; else prefs.Keys = table;
        }
        private static int PadIndex(int bit) { int i = 0; while ((bit >>= 1) != 0) i++; return i; }
        internal static string BindingName(int action, bool pad)
        {
            var table = pad ? UserSettings.Current.PadButtons : UserSettings.Current.Keys;
            for (int i = 0; i < table.Length && (!pad || i < 16); i++)
                if (table[i] == action) return ControlName(pad ? 1 << i : i, pad);
            int defaultIndex = pad ? PadIndex(action) : action;
            return defaultIndex < table.Length && table[defaultIndex] != 0 ? "Unbound" : ControlName(action, pad);
        }
        private static string ControlName(int control, bool pad)
        {
            if (pad)
            {
                int index = Array.IndexOf(PadBits, control);
                return index < 0 ? "Unbound" : PadNames[index];
            }
            if (Keyboard.current is { } k)
                foreach (var key in k.allKeys)
                    if (ScanCode.Of(key.keyCode) == control) return key.displayName;
            return $"Scan {control:X2}";
        }

        public void Poll(FfxGame game, bool focused, bool captured, long update)
        {
            var keyboard = Keyboard.current;
            bool canSend = focused && !captured && !_pcCaptured;
            double now = Time.realtimeSinceStartupAsDouble;
            // Track the union of real and synthetic downs, and release on device removal.
            Span<bool> down = stackalloc bool[256];
            down.Clear();
            if (keyboard != null)
                foreach (var key in keyboard.allKeys)
                    if (!OwnKey(key.keyCode) && ScanCode.Of(key.keyCode) is int source)
                    {
                        _blockedKeys[source] &= key.isPressed;
                        if (canSend && key.isPressed && !_blockedKeys[source])
                        {
                            var bindings = UserSettings.Current.Keys;
                            int scan = source < bindings.Length ? bindings[source] : 0;
                            down[scan == -1 ? 0 : scan is > 1 and < 256 ? scan : source] = true;
                        }
                    }
            for (int i = 1; i < down.Length; i++)
            {
                // Gameplay views may send their own taps while capturing. The PC menu clears them.
                bool paced = false;
                if (_holdUntil[i] != 0)
                {
                    // released after its updates, or after the wall-clock cap when the game stopped updating
                    if (update >= _holdUntil[i] || now >= _holdDeadline[i])
                    {
                        _holdUntil[i] = 0;
                        _upUntil[i] = update + 2;
                        _upDeadline[i] = now + UpCap;
                    }
                    else paced = true;
                }
                bool upDone = update >= _upUntil[i] || now >= _upDeadline[i];
                if (_holdUntil[i] == 0 && _queued[i] > 0 && update >= 0 && upDone && focused)
                {
                    _queued[i]--;
                    _holdUntil[i] = update + _queuedHold[i];
                    _holdDeadline[i] = now + HoldCapBase + HoldCapPerUpdate * _queuedHold[i];
                    paced = true;
                }
                bool next = down[i] || (focused && (_taps[i] > now || paced));
                if (next != _sentKeys[i]) game.ScanInput(i, _sentKeys[i] = next);
            }
            MousePoll(game, canSend ? Mouse.current : null);
            PadPoll(game, canSend);
        }

        /// <summary>Lets go of the player's keys, mouse buttons and pads for a capturing view; its taps run on.</summary>
        public void ReleaseForCapture(FfxGame game, bool focused, long update) => Poll(game, focused, true, update);

        /// <summary>Lets go of everything, the taps included (focus loss, leaving Play).</summary>
        public void SetPcCapture(FfxGame game, bool on)
        {
            if (_pcCaptured == on) return;
            _pcCaptured = on;
            if (on) { ReleaseHeld(game); return; }
            Array.Clear(_blockedKeys, 0, _blockedKeys.Length);
            if (Keyboard.current is { } k)
                foreach (var key in k.allKeys)
                    if (key.isPressed && ScanCode.Of(key.keyCode) is int scan) _blockedKeys[scan] = true;
            var m = Mouse.current;
            _blockedMouse[0] = m?.leftButton.isPressed == true;
            _blockedMouse[1] = m?.rightButton.isPressed == true;
            _blockedMouse[2] = m?.middleButton.isPressed == true;
            _blockedMouse[3] = m?.backButton.isPressed == true;
            _blockedMouse[4] = m?.forwardButton.isPressed == true;
            for (int i = 0; i < _pads.Length; i++)
                _blockedPads[i] = _pads[i] != null ? ReadPad(_pads[i]) : default;
        }

        public void ReleaseHeld(FfxGame game)
        {
            Array.Clear(_taps, 0, _taps.Length);
            Array.Clear(_queued, 0, _queued.Length);
            Array.Clear(_holdUntil, 0, _holdUntil.Length);
            Array.Clear(_upUntil, 0, _upUntil.Length);
            Array.Clear(_holdDeadline, 0, _holdDeadline.Length);
            Array.Clear(_upDeadline, 0, _upDeadline.Length);
            Poll(game, false, false, -1);
        }

        private void MousePoll(FfxGame game, Mouse mouse)
        {
            var p = mouse != null ? mouse.position.ReadValue() : new Vector2(-1, -1);
            bool inside = p.x >= 0 && p.y >= 0 && p.x < Screen.width && p.y < Screen.height;
            if (inside)
            {
                var pos = new Vector2Int((int)p.x, Screen.height - 1 - (int)p.y);
                var delta = mouse.delta.ReadValue();
                if (!_mouseInside || pos != _mousePosition || delta.sqrMagnitude > 0)
                    game.MouseInput(new MouseEvent { Kind = MouseEvent.Motion, X = pos.x, Y = pos.y,
                        Dx = Mathf.RoundToInt(delta.x), Dy = -Mathf.RoundToInt(delta.y) });
                _mousePosition = pos;
                // Input System's default is normalized notches; raw Windows input is already in DI units.
                bool rawWindows = Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor
                    && InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange;
                int wheel = Mathf.RoundToInt(mouse.scroll.ReadValue().y * (rawWindows ? 1f : 120f));
                if (wheel != 0) game.MouseInput(new MouseEvent { Kind = MouseEvent.Wheel, Dy = wheel });
            }
            else if (_mouseInside) game.MouseExited();
            _mouseInside = inside;
            var physical = Mouse.current;
            Button(game, 0, physical?.leftButton, inside);
            Button(game, 1, physical?.rightButton, inside);
            Button(game, 2, physical?.middleButton, inside);
            Button(game, 3, physical?.backButton, inside);
            Button(game, 4, physical?.forwardButton, inside);
        }

        private void Button(FfxGame game, int index, ButtonControl button, bool active)
        {
            bool pressed = button != null && button.isPressed;
            _blockedMouse[index] &= pressed;
            bool down = active && pressed && !_blockedMouse[index];
            if (_mouseButtons[index] == down) return;
            _mouseButtons[index] = down;
            game.MouseInput(new MouseEvent { Kind = MouseEvent.Button, ButtonId = index + 1, Pressed = down ? 1 : 0 });
        }

        private void PadPoll(FfxGame game, bool active)
        {
            for (int i = 0; i < _pads.Length; i++)
                if (_pads[i] != null && !_pads[i].added)
                {
                    game.PadRemoved(i);
                    _pads[i] = null;
                    _sentPads[i] = default;
                    _blockedPads[i] = default;
                    _sentVibration[i] = default;
                }
            foreach (var pad in Gamepad.all)
            {
                if (Array.IndexOf(_pads, pad) >= 0) continue;
                int i = Array.IndexOf(_pads, null);
                if (i < 0) break;
                _pads[i] = pad;
                _sentPads[i] = new PadState { PacketNumber = 1 };
                game.PadState(i, _sentPads[i]);
            }
            for (int i = 0; i < _pads.Length; i++)
            {
                if (_pads[i] == null) continue;
                var vibration = active ? game.GetPadVibration(i) : default;
                var previous = _sentVibration[i];
                if (vibration.LowFrequency != previous.LowFrequency || vibration.HighFrequency != previous.HighFrequency)
                {
                    _pads[i].SetMotorSpeeds(vibration.LowFrequency / 65535f, vibration.HighFrequency / 65535f);
                    _sentVibration[i] = vibration;
                }
                var next = active ? FilterPad(ReadPad(_pads[i]), ref _blockedPads[i]) : default;
                var old = _sentPads[i];
                if (next.Buttons == old.Buttons && next.LeftTrigger == old.LeftTrigger && next.RightTrigger == old.RightTrigger
                    && next.ThumbLX == old.ThumbLX && next.ThumbLY == old.ThumbLY && next.ThumbRX == old.ThumbRX && next.ThumbRY == old.ThumbRY) continue;
                next.PacketNumber = unchecked(old.PacketNumber + 1);
                game.PadState(i, next);
                _sentPads[i] = next;
            }
        }

        private static PadState FilterPad(PadState state, ref PadState barrier)
        {
            barrier.Buttons &= state.Buttons;
            state.Buttons &= (ushort)~barrier.Buttons;
            var binds = UserSettings.Current.PadButtons;
            int buttons = state.Buttons;
            for (int bit = 0; bit < binds.Length && bit < 16; ++bit)
            {
                int source = 1 << bit, target = binds[bit];
                if (target == 0 || (state.Buttons & source) == 0) continue;
                buttons &= ~source;
            }
            for (int bit = 0; bit < binds.Length && bit < 16; ++bit)
                if (binds[bit] is > 0 and <= 32768 && (state.Buttons & (1 << bit)) != 0) buttons |= binds[bit];
            state.Buttons = (ushort)buttons;
            if (state.LeftTrigger <= 20) barrier.LeftTrigger = 0;
            if (state.RightTrigger <= 20) barrier.RightTrigger = 0;
            if (barrier.LeftTrigger > 20) state.LeftTrigger = 0;
            if (barrier.RightTrigger > 20) state.RightTrigger = 0;
            HoldStick(ref state.ThumbLX, ref state.ThumbLY, ref barrier.ThumbLX, ref barrier.ThumbLY);
            HoldStick(ref state.ThumbRX, ref state.ThumbRY, ref barrier.ThumbRX, ref barrier.ThumbRY);
            return state;
        }

        private static void HoldStick(ref short x, ref short y, ref short bx, ref short by)
        {
            if (Math.Abs((int)x) <= 6000 && Math.Abs((int)y) <= 6000) bx = by = 0;
            if (Math.Abs((int)bx) > 6000 || Math.Abs((int)by) > 6000) x = y = 0;
        }

        private static PadState ReadPad(Gamepad p)
        {
            static int Mask(ButtonControl b, int bit) => b.isPressed ? bit : 0;
            static byte Trigger(ButtonControl b) => (byte)Mathf.RoundToInt(Mathf.Clamp01(b.ReadValue()) * 255);
            static short Axis(float x) => (short)Mathf.RoundToInt(Mathf.Clamp(x, -1, 1) * (x < 0 ? 32768 : 32767));
            var l = p.leftStick.ReadUnprocessedValue();
            var r = p.rightStick.ReadUnprocessedValue();
            return new PadState
            {
                Buttons = (ushort)(Mask(p.dpad.up, 1) | Mask(p.dpad.down, 2) | Mask(p.dpad.left, 4) | Mask(p.dpad.right, 8)
                    | Mask(p.startButton, 0x10) | Mask(p.leftStickButton, 0x40) | Mask(p.rightStickButton, 0x80)
                    | Mask(p.leftShoulder, 0x100) | Mask(p.rightShoulder, 0x200)
                    | Mask(p.buttonSouth, 0x1000) | Mask(p.buttonEast, 0x2000) | Mask(p.buttonWest, 0x4000) | Mask(p.buttonNorth, 0x8000)),
                LeftTrigger = Trigger(p.leftTrigger), RightTrigger = Trigger(p.rightTrigger),
                ThumbLX = Axis(l.x), ThumbLY = Axis(l.y), ThumbRX = Axis(r.x), ThumbRY = Axis(r.y)
            };
        }
    }
}
