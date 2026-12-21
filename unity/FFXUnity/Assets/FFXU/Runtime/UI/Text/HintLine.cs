// FFXU (lane B509, shop-lists): a hint line of FFXU's own; its keys are named for the player's device and bindings.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// A text and the keys it names: <see cref="Plain"/> has each as <c>[label]</c> (as a game text cleaned by
    /// <c>MessageView.Clean</c> has) and <see cref="Spans"/> are their places (pairs: a <c>[</c> and the index just
    /// past its <c>]</c>), or null when it names none. A label shows it through <see cref="Ui.Text(Label, string, int[])"/>.
    /// </summary>
    internal readonly struct KeyedText
    {
        internal readonly string Plain;
        internal readonly int[] Spans;

        internal KeyedText(string plain, int[] spans)
        {
            Plain = plain;
            Spans = spans;
        }

        internal bool HasKeys => Spans != null && Spans.Length >= 2;
    }

    /// <summary>
    /// Lane B509: one of FFXU's own hint lines (a footer, a modal's line, a battle help: "which key does what"). The
    /// source writes it as a template with each key a bracketed token: a key of the game's by its button
    /// (<c>[L1]</c>, <c>[↑]</c>), FFXU's by its action (<c>[Mark]</c>), confirm and back as <c>[Confirm]</c> and
    /// <c>[Back]</c> (Enter and Esc at the keyboard, South and East on a pad), a keyboard key as its name
    /// (<c>[End]</c>, <c>[F5]</c>). Shown, the tokens are the names for the player's device and bindings (the same
    /// names <see cref="ButtonGlyphs"/> gives a game text) and each is a badge, as B465 draws a game text's keys
    /// (<see cref="KeyRunLabel"/>): a hint never writes a key as plain words, which would not follow a rebind or a pad.
    /// <para>
    /// <see cref="Of"/> resolves a template and keeps the result while the device and the bindings stay (nothing is
    /// made again while a view sets the same line every frame). <see cref="Joined"/> puts a hint under a game help
    /// text as one line block. The rule test reads the sources: a hint literal in Runtime/UI names no bare key and
    /// every token it writes is one <see cref="IsKey"/> knows.
    /// </para>
    /// </summary>
    internal static class HintLine
    {
        private const string DPad = "D-pad";

        /// <summary>The template as the current device shows it: its keys named and placed. Null for no text.</summary>
        internal static KeyedText Of(string template) => Of(template, ButtonGlyphs.Current, UserSettings.Current);

        /// <summary>The template for <paramref name="device"/> and the bindings in <paramref name="prefs"/>, not cached.</summary>
        internal static KeyedText Resolve(string template, PromptDevice device, UserSettings prefs)
        {
            if (string.IsNullOrEmpty(template)) return new KeyedText(template ?? "", null);
            var sb = new System.Text.StringBuilder(template.Length + 16);
            List<int> spans = null;
            // i: the start of the text not yet copied; from: where the next bracket is looked for
            int i = 0, from = 0;
            while (from < template.Length)
            {
                int open = template.IndexOf('[', from);
                if (open < 0) break;
                int close = template.IndexOf(']', open + 1);
                if (close < 0) break;
                string name = KeyName(template.Substring(open + 1, close - open - 1), device, prefs);
                from = close + 1;
                if (name == null) continue; // not a key: it stays as written, with the text before it
                sb.Append(template, i, open - i);
                spans ??= new List<int>(8);
                spans.Add(sb.Length);
                sb.Append('[').Append(name).Append(']');
                spans.Add(sb.Length);
                i = close + 1;
            }
            if (spans == null) return new KeyedText(template, null);
            sb.Append(template, i, template.Length - i);
            return new KeyedText(sb.ToString(), spans.ToArray());
        }

        /// <summary>
        /// The name a token stands for on <paramref name="device"/> with the bindings in <paramref name="prefs"/>, or
        /// null when the token is no key. A game button follows the player's bindings (<see cref="ButtonGlyphs.Label"/>).
        /// </summary>
        internal static string KeyName(string token, PromptDevice device, UserSettings prefs)
        {
            switch (token)
            {
                case "Confirm":
                case "Enter":
                    return device == PromptDevice.Keyboard ? "Enter" : South(device);
                case "Back":
                case "Cancel":
                case "Esc":
                    return device == PromptDevice.Keyboard ? "Esc" : East(device);
                case "Mark":
                    return FfxuActionName(FfxuAction.EquipMark, device, prefs);
                case "ModAction":
                    return FfxuActionName(FfxuAction.AbilityAction, device, prefs);
                case "↑↓":
                case "▲▼":
                    return device == PromptDevice.Keyboard ? "↑↓" : DPad;
                case "←→":
                case "◀▶":
                    return device == PromptDevice.Keyboard ? "←→" : DPad;
                case "Arrows":
                    return device == PromptDevice.Keyboard ? "Arrows" : DPad;
                // lane B587: the mouse's buttons are the mouse's on every device (a hint shown while the mouse is used)
                case "Left Click":
                case "Right Click":
                    return token;
            }
            if (token.Length == 1)
            {
                // an arrow is the arrow key (or the d-pad's direction): what FFXU's own windows read themselves
                switch (token[0])
                {
                    case '↑':
                    case '↓':
                    case '←':
                    case '→':
                    case '▲':
                    case '▼':
                    case '◀':
                    case '▶':
                        return token;
                }
            }
            // the game's four directions by its binding (a page that walks the game's cursor with them)
            switch (token)
            {
                case "Up": return ButtonGlyphs.Label(prefs, GameButton.Up, device);
                case "Down": return ButtonGlyphs.Label(prefs, GameButton.Down, device);
                case "Left": return ButtonGlyphs.Label(prefs, GameButton.Left, device);
                case "Right": return ButtonGlyphs.Label(prefs, GameButton.Right, device);
            }
            // the sticks click: the game's L3 and R3, whose names a pad has too (LS and RS on an Xbox one)
            if (token == "L3" || token == "R3")
                return device == PromptDevice.Keyboard ? token : ButtonGlyphs.PadName(token == "L3" ? 0x40 : 0x80,
                    device == PromptDevice.PlayStation);
            if (GameButtons.TryGetValue(token, out GameButton button)) return ButtonGlyphs.Label(prefs, button, device);
            return IsKeyboardKey(token) ? token : null;
        }

        private static readonly Dictionary<string, GameButton> GameButtons = new Dictionary<string, GameButton>(12)
        {
            ["L1"] = GameButton.L1, ["R1"] = GameButton.R1, ["L2"] = GameButton.L2, ["R2"] = GameButton.R2,
            ["Start"] = GameButton.Start, ["Select"] = GameButton.Select,
            ["Cross"] = GameButton.Cross, ["Circle"] = GameButton.Circle, ["Triangle"] = GameButton.Triangle,
            ["Square"] = GameButton.Square,
        };

        private static string FfxuActionName(FfxuAction action, PromptDevice device, UserSettings prefs)
        {
            var info = FfxuKeys.Info(action);
            if (device == PromptDevice.Keyboard || info.Pad == null) return FfxuKeys.KeyName(FfxuKeys.KeyOf(prefs, action));
            return info.Pad switch
            {
                "West" => West(device), "South" => South(device), "East" => East(device), "North" => North(device),
                _ => info.Pad,
            };
        }

        private static string South(PromptDevice device) => ButtonGlyphs.PadName(0x1000, device == PromptDevice.PlayStation);
        private static string East(PromptDevice device) => ButtonGlyphs.PadName(0x2000, device == PromptDevice.PlayStation);
        private static string West(PromptDevice device) => ButtonGlyphs.PadName(0x4000, device == PromptDevice.PlayStation);
        private static string North(PromptDevice device) => ButtonGlyphs.PadName(0x8000, device == PromptDevice.PlayStation);

        /// <summary>
        /// Whether <paramref name="token"/> is a key a template may write: one of the names above, or a keyboard key
        /// as its name (a letter, a digit, <c>Space</c>, <c>Home</c>, <c>F5</c>, or a chord of them with <c>+</c>).
        /// </summary>
        internal static bool IsKey(string token)
        {
            if (token.Length == 0) return false;
            if (KeyName(token, PromptDevice.Xbox, UserSettings.Current) != null) return true;
            return IsKeyboardKey(token);
        }

        private static readonly string[] KeyboardKeys =
        {
            "Esc", "Enter", "Space", "Backspace", "Tab", "Home", "End", "PgUp", "PgDn", "PageUp", "PageDown",
            "Delete", "Del", "Insert", "Ins", "Shift", "Ctrl", "Alt", "NumpadEnter", "UpArrow",
            "DownArrow", "LeftArrow", "RightArrow",
        };

        private static bool IsKeyboardKey(string token)
        {
            int from = 0;
            while (true)
            {
                int plus = token.IndexOf('+', from);
                string part = plus < 0 ? token.Substring(from) : token.Substring(from, plus - from);
                if (!IsKeyPart(part)) return false;
                if (plus < 0) return true;
                from = plus + 1;
            }
        }

        private static bool IsKeyPart(string part)
        {
            if (part.Length == 0) return false;
            char c = part[0];
            if (part.Length == 1)
                return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || "\\[]-;,'./`~".IndexOf(c) >= 0 || c == '=';
            if (c == 'F' && part.Length <= 3)
            {
                for (int i = 1; i < part.Length; i++) if (part[i] < '0' || part[i] > '9') return false;
                return true;
            }
            return Array.IndexOf(KeyboardKeys, part) >= 0;
        }

        // ---- the cache: a template's text is made once per device and bindings ------------------------------------------------------------

        private const int Limit = 256;
        private static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.Ordinal);

        private sealed class Entry
        {
            internal KeyedText Text;
            internal PromptDevice Device;
            internal Key Mark, Action;
            internal int Game;
        }

        private static KeyedText Of(string template, PromptDevice device, UserSettings prefs)
        {
            if (template == null) return new KeyedText("", null);
            if (template.IndexOf('[') < 0) return new KeyedText(template, null);
            // the two keys of FFXU's the tokens name (FfxuKeys.Version alone is not enough: a test resets it)
            Key mark = FfxuKeys.KeyOf(prefs, FfxuAction.EquipMark), action = FfxuKeys.KeyOf(prefs, FfxuAction.AbilityAction);
            int game = ButtonGlyphs.Version;
            if (Cache.TryGetValue(template, out Entry known) && known.Device == device && known.Mark == mark
                && known.Action == action && known.Game == game)
                return known.Text;
            var text = Resolve(template, device, prefs);
            if (Cache.Count >= Limit) Cache.Clear();
            Cache[template] = new Entry { Text = text, Device = device, Mark = mark, Action = action, Game = game };
            return text;
        }

        /// <summary>
        /// <paramref name="text"/> (a game help text, its keys as the game cleaned them) with the hint
        /// <paramref name="hint"/> under it on its own line: one text for a label that shows game text
        /// (<see cref="Ui.Text(Label, string)"/>), whose keys, the game's and the hint's, are remembered for it.
        /// </summary>
        internal static string Joined(string text, string hint)
        {
            // the texts a model hands on every update are the same strings until the game's help changes
            if (ReferenceEquals(text, _joinText) && ReferenceEquals(hint, _joinHint)) return _joinBlock;
            KeyedText keyed = Of(hint);
            string block = text.Length == 0 ? keyed.Plain : text + "\n" + keyed.Plain;
            if (text.Length > 0 && (keyed.HasKeys || KeyRunText.KeysOf(text) != null))
            {
                var spans = new List<int>(12);
                int[] own = KeyRunText.KeysOf(text);
                if (own != null) spans.AddRange(own);
                int shift = text.Length + 1;
                if (keyed.HasKeys)
                    for (int k = 0; k < keyed.Spans.Length; k++) spans.Add(keyed.Spans[k] + shift);
                if (spans.Count >= 2) KeyRunText.Remember(block, spans);
            }
            _joinText = text;
            _joinHint = hint;
            _joinBlock = block;
            return block;
        }

        private static string _joinText, _joinHint, _joinBlock;

        /// <summary>Tests: forgets the cached texts.</summary>
        internal static void ResetForTest()
        {
            Cache.Clear();
            _joinText = _joinHint = _joinBlock = null;
        }
    }
}
