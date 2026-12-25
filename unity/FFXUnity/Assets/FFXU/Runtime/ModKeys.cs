// FFXU (lane B91, lua-api-2): the keys Lua mods bind (ffxu.keys.bind), shown on Settings › Controls under each mod.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// The keys mods have bound: a mod may take a key nobody else uses (not one of FFXU's own, fixed or rebindable, not
    /// one the game reads, not a modifier, not another mod's). The mod loader (<c>FFXU.Modding</c>) fills it and polls
    /// it; the Controls page lists it under each mod's name. The player picks another key in the mod's
    /// <c>settings.toml</c> (<c>[keys]</c>), so a mod's key never moves under FFXU's or the game's. Main thread only.
    /// </summary>
    public static class ModKeys
    {
        public sealed class Entry
        {
            public string ModId = "", ModName = "", Name = "", Label = "";
            public Key Key;
        }

        private static readonly List<Entry> List = new List<Entry>();
        private static readonly bool[] Held = new bool[512];
        public static IReadOnlyList<Entry> Entries => List;
        /// <summary>Goes up when a key is bound or released (the Controls page re-lists them).</summary>
        public static int Version { get; private set; }
        /// <summary>True while the pointer is over a visible interactive mod window (clicks never reach the game).</summary>
        public static bool PointerOverWindow;

        // ---- a mod window's text field (lane B597, API 58) ------------------------------------------------------
        private static bool _typing;
        private static int _typingFrame = -1;
        /// <summary>Test seam: the frame number, where an EditMode test has no frames (null: Unity's).</summary>
        internal static int? FrameForTest;
        internal static int Frame => FrameForTest ?? UnityEngine.Time.frameCount;

        /// <summary>
        /// A text field in a mod's window has the keys, or a mod's question (<see cref="QuestionHasKeys"/>), or a control of a
        /// mod's window took a press in this frame (<see cref="ControlHasKeys"/>): nothing else acts
        /// on them (the game, FFXU's shortcuts, any mod's bound keys, the menus). Still true for the rest of the frame the
        /// focus leaves in, so the Esc or Enter that ended the typing does nothing else, whichever of UI Toolkit's events and
        /// the readers runs first.
        /// </summary>
        public static bool TextInputFocused => Typing || QuestionHasKeys || ControlHasKeys;

        /// <summary>The text fields alone: for the question itself, and for the bug report's key, which opens over one.</summary>
        internal static bool Typing => _typing || _typingFrame == Frame;

        // ---- a mod's question (lane ui-api66-wire, API 66) ------------------------------------------------------
        private static bool _question;
        private static int _questionFrame = -1;

        /// <summary>A mod's question (<c>ffxu.ui.confirm</c>) is on the screen, or closed in this frame: its keys are nobody
        /// else's. Every gate asks it through <see cref="TextInputFocused"/>.</summary>
        internal static bool QuestionHasKeys => _question || _questionFrame == Frame;

        // ---- a control of a mod's window (lane ui-api66-wire, API 66) -------------------------------------------
        private static int _controlFrame = -1;

        /// <summary>A checkbox, a choice, a number or a named key of a mod's window took a press in this frame: it is nobody else's.</summary>
        internal static bool ControlHasKeys => _controlFrame == Frame;
        internal static void ClaimKeys() => _controlFrame = Frame;

        /// <summary>The mod windows read the keys of the control under the pointer here; null while there are no windows.</summary>
        internal static Action<GameHost>? WindowKeys;

        /// <summary>Read by the host before anything else has the frame's keys, as <see cref="ReadTextInputPad"/> is.</summary>
        internal static void ReadWindowKeys(GameHost host) => WindowKeys?.Invoke(host);

        /// <summary>The question box says whether it is open.</summary>
        internal static void SetQuestion(bool on)
        {
            if (_question && !on) _questionFrame = Frame;
            _question = on;
        }

        /// <summary>The mod windows' view says whether one of their text fields has the keys.</summary>
        internal static void SetTextInput(bool on)
        {
            if (_typing && !on) _typingFrame = Frame;
            _typing = on;
        }

        /// <summary>The mod windows' text fields hear the pad's Confirm and Cancel here; null while there is no field.</summary>
        internal static Action<bool, bool>? TextInputPad;

        /// <summary>
        /// The pad's Confirm on the text field under the pointer gives it the keys, Cancel takes them away. Read by the
        /// host before the Esc menu's keys and before the game's input goes out, so neither gets that press too.
        /// </summary>
        internal static void ReadTextInputPad(GameHost host)
        {
            if (TextInputPad is not { } fields || !host.Focused) return;
            bool cancel = _typing && GameInput.PadPressedThisFrame(GameInput.PadCancelAction);
            bool confirm = !_typing && !host.Captured && FfxuKeys.ScreenInputFree() && GameInput.PadPressedThisFrame(GameInput.PadConfirmAction);
            if (cancel || confirm) fields(confirm, cancel);
        }

        /// <summary>O(1) allocation-free check whether any mod currently holds <paramref name="key"/>.</summary>
        public static bool IsBound(Key key) => (uint)key < (uint)Held.Length && Held[(int)key];

        private static void RebuildHeld()
        {
            Array.Clear(Held, 0, Held.Length);
            for (int i = 0; i < List.Count; i++)
            {
                int k = (int)List[i].Key;
                if ((uint)k < (uint)Held.Length) Held[k] = true;
            }
        }

        /// <summary>The Input System key named <paramref name="name"/> ("H", "F5", "Numpad7"), or Key.None.</summary>
        public static Key Parse(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Key.None;
            string s = name!.Trim();
            if (s.Length == 1 && char.IsDigit(s[0])) s = "Digit" + s;
            return char.IsLetter(s[0]) && Enum.TryParse(s, true, out Key key) && key != Key.None
                && Enum.IsDefined(typeof(Key), key) && ScanCode.Of(key) != null
                ? key : Key.None;
        }

        /// <summary>Binds <paramref name="keyName"/> for mod <paramref name="modId"/>'s action <paramref name="name"/>
        /// (again: its key changes). Null when bound, else who holds the key.</summary>
        public static string? Bind(UserSettings prefs, string modId, string modName, string name, string keyName, string label)
        {
            var key = Parse(keyName);
            if (key == Key.None) return $"'{keyName}' is not a key name (H, F5, Numpad7, ...)";
            foreach (var e in List)
                if (e.Key == key && !(e.ModId == modId && e.Name == name))
                    return $"{FfxuKeys.KeyName(key)} is held by mod {e.ModName}: {e.Label}";
            string? held = FfxuKeys.ModConflict(prefs, key);
            if (held != null) return $"{FfxuKeys.KeyName(key)} is held by {held}";
            foreach (var e in List)
                if (e.ModId == modId && e.Name == name) { e.Key = key; e.Label = label; e.ModName = modName; RebuildHeld(); Version++; return null; }
            List.Add(new Entry { ModId = modId, ModName = modName, Name = name, Label = label, Key = key });
            List.Sort((a, b) => string.CompareOrdinal(a.ModId, b.ModId) is int c && c != 0 ? c : string.CompareOrdinal(a.Name, b.Name));
            RebuildHeld();
            Version++;
            return null;
        }

        /// <summary>Every key of <paramref name="modId"/> goes (it stopped or reloads).</summary>
        public static void Release(string modId)
        {
            if (List.RemoveAll(e => e.ModId == modId) > 0) { RebuildHeld(); Version++; }
        }

        /// <summary>Drops any mod keys that now clash with FFXU or the game (e.g. after Controls Reset to defaults).</summary>
        internal static void DropConflicts(UserSettings prefs)
        {
            int dropped = 0;
            for (int i = List.Count - 1; i >= 0; i--)
            {
                if (FfxuKeys.ModConflict(prefs, List[i].Key) is not { } held) continue;
                UnityEngine.Debug.LogWarning($"ffx mods: released {List[i].ModId} key {FfxuKeys.KeyName(List[i].Key)} (now held by {held})");
                List.RemoveAt(i);
                dropped++;
            }
            if (dropped > 0) { RebuildHeld(); Version++; }
        }

        /// <summary>The mod holding <paramref name="key"/> ("mod Name: Label"), or null: FFXU's and the game's rebinds
        /// refuse a mod's key.</summary>
        public static string? Holder(Key key)
        {
            foreach (var e in List) if (e.Key == key) return $"mod {e.ModName}: {e.Label}";
            return null;
        }

        /// <summary>For the tests: no keys.</summary>
        internal static void ClearForTest() { List.Clear(); RebuildHeld(); PointerOverWindow = false; _typing = false; _typingFrame = -1; _question = false; _questionFrame = -1; _controlFrame = -1; WindowKeys = null; FrameForTest = null; TextInputPad = null; Version++; }
    }
}
