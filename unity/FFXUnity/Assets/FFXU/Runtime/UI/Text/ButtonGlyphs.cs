// FFXU (lane B29, message-text): what a game button is called on the player's device, for every view.
using UnityEngine.InputSystem;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>The game's buttons (the PS2 pad's).</summary>
    internal enum GameButton : byte
    {
        Up, Down, Left, Right, Cross, Circle, Triangle, Square, L1, R1, L2, R2, Start, Select,
    }

    /// <summary>The device a prompt is drawn for.</summary>
    internal enum PromptDevice : byte { Keyboard, Xbox, PlayStation }

    /// <summary>
    /// The label a prompt shows for a game button: the key bound to it in <see cref="GameInput"/> for the keyboard,
    /// the pad button bound to it for a pad (Xbox or PlayStation names, by the pad last used). FFXU's own text,
    /// nothing drawn from the game. Any view can call it (messages, battle help, the field menu, the Overdrive
    /// screens): <see cref="Label(GameButton)"/> for the current device, <see cref="Label(GameButton, PromptDevice)"/>
    /// for a given one. <see cref="Version"/> changes when the device or a binding does, for views that cache text.
    /// </summary>
    internal static class ButtonGlyphs
    {
        /// <summary>The device prompts are drawn for: the one last used (the keyboard until a pad is).</summary>
        internal static PromptDevice Current { get; private set; } = PromptDevice.Keyboard;
        /// <summary>Changes whenever a label may have: the device, or a binding.</summary>
        internal static int Version { get; private set; }
        private static int _bindings, _checkedFrame = -1000;

        // The keyboard actions GameInput sends for each button (harness.md, "Input facts": the game's defaults).
        private static readonly int[] KeyAction =
        {
            0xc8, 0xd0, 0xcb, 0xcd, // arrows
            0x2d, 0x2e, 0x2f, 0x2c, // X (cross), C (circle), V (triangle), Z (square)
            0x1f, 0x20, 0xc9, 0xd1, // S (L1), D (R1), PgUp (L2), PgDn (R2)
            0x30, 0x31,             // B (start), N (select)
        };
        // The pad actions: XInput button bits, which the game reads as the PS2 buttons (platform.md, "Pad buttons":
        // A cross, B circle, X square, Y triangle). L2 and R2 are the triggers, which have no binding.
        private static readonly int[] PadAction =
        {
            0x1, 0x2, 0x4, 0x8, 0x1000, 0x2000, 0x8000, 0x4000, 0x100, 0x200, 0, 0, 0x10, 0x20,
        };

        /// <summary>The label for the current device.</summary>
        internal static string Label(GameButton button) => Label(button, Current);

        /// <summary>The label for <paramref name="device"/>, with the player's bindings.</summary>
        internal static string Label(GameButton button, PromptDevice device) => Label(UserSettings.Current, button, device);

        internal static string Label(UserSettings prefs, GameButton button, PromptDevice device)
        {
            int i = (int)button;
            if ((uint)i >= (uint)KeyAction.Length) return "?";
            if (device == PromptDevice.Keyboard)
            {
                int key = GameInput.ControlOf(prefs, KeyAction[i], false);
                return key == 0 ? "?" : KeyName(key);
            }
            int action = PadAction[i];
            if (action == 0) return device == PromptDevice.PlayStation ? (button == GameButton.L2 ? "L2" : "R2") : (button == GameButton.L2 ? "LT" : "RT");
            int pad = GameInput.ControlOf(prefs, action, true);
            return pad == 0 ? "?" : PadName(pad, device == PromptDevice.PlayStation);
        }

        /// <summary>A pad button (an XInput bit) by its name on that pad.</summary>
        internal static string PadName(int bit, bool playStation) => bit switch
        {
            0x1 => "↑", 0x2 => "↓", 0x4 => "←", 0x8 => "→",
            // (Lato, the UI font, has ×, Δ, ○ and □; it has no ✕ or △)
            0x1000 => playStation ? "×" : "A",
            0x2000 => playStation ? "○" : "B",
            0x4000 => playStation ? "□" : "X",
            0x8000 => playStation ? "Δ" : "Y",
            0x100 => playStation ? "L1" : "LB",
            0x200 => playStation ? "R1" : "RB",
            0x10 => playStation ? "Options" : "Menu",
            0x20 => playStation ? "Share" : "View",
            0x40 => playStation ? "L3" : "LS",
            0x80 => playStation ? "R3" : "RS",
            _ => "?",
        };

        /// <summary>A key (a scan code) by a short name: the arrows as arrows, letters and digits as themselves.</summary>
        internal static string KeyName(int scan)
        {
            switch (scan)
            {
                case 0xc8: return "↑";
                case 0xd0: return "↓";
                case 0xcb: return "←";
                case 0xcd: return "→";
                case 0xc9: return "PgUp";
                case 0xd1: return "PgDn";
                case 0x1c: return "Enter";
                case 0x0e: return "Backspace";
                case 0x39: return "Space";
            }
            if ((uint)scan >= (uint)KeyNames.Length) return "?";
            if (KeyNames[scan] != null) return KeyNames[scan];
            string name = "?";
            foreach (Key key in System.Enum.GetValues(typeof(Key)))
                if (ScanCode.Of(key) == scan)
                {
                    name = key.ToString();
                    if (name.Length == 6 && name.StartsWith("Digit", System.StringComparison.Ordinal)) name = name.Substring(5);
                    break;
                }
            return KeyNames[scan] = name;
        }
        private static readonly string[] KeyNames = new string[256];

        /// <summary>
        /// Called once a frame (Ui): the device last used, and every half second the bindings, bump
        /// <see cref="Version"/> when they change. Cheap: a key or pad press is a flag read.
        /// </summary>
        internal static void Observe(Keyboard keyboard, Gamepad pad, int frame)
        {
            var device = Current;
            if (pad != null && GameInput.PressedPad(pad) != 0)
                device = pad is UnityEngine.InputSystem.DualShock.DualShockGamepad ? PromptDevice.PlayStation : PromptDevice.Xbox;
            else if (keyboard != null && keyboard.anyKey.wasPressedThisFrame) device = PromptDevice.Keyboard;
            if (device != Current) { Current = device; Version++; }
            if (frame - _checkedFrame < 30 && frame >= _checkedFrame) return;
            _checkedFrame = frame;
            int bindings = Signature(UserSettings.Current);
            if (bindings != _bindings) { _bindings = bindings; Version++; }
        }

        /// <summary>Sets the device (tests, self-tests).</summary>
        internal static void UseForTest(PromptDevice device) { if (device != Current) { Current = device; Version++; } }

        private static int Signature(UserSettings prefs)
        {
            unchecked
            {
                int h = 17;
                foreach (int v in prefs.Keys) h = h * 31 + v;
                foreach (int v in prefs.PadButtons) h = h * 31 + v;
                return h;
            }
        }
    }
}
