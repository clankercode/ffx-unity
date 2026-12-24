// FFXU (lane B597, mp-text-input): mod API 58 — the "text_input" window item, a field the player types into (a room
// code, a password, a name, a chat line). This file is what a field holds and what its mod hears; ModTextFields.cs
// draws it and gives it the keys.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// One text field of a mod's window. It belongs to its id in that window, not to its place among the items: a chat
    /// that adds a line above its field keeps the text, the caret and the focus.
    /// </summary>
    public sealed class ModTextInput
    {
        public const int MaxLength = 256, DefaultLength = 64, PlaceholderLength = 120;

        public string Id = "", Placeholder = "";
        /// <summary>What the field holds now: the player's typing, or what the mod put there.</summary>
        public string Text = "";
        /// <summary>The most characters it takes (UTF-16 units, as Lua's <c>#text</c> counts them here).</summary>
        public int Max = DefaultLength;
        /// <summary>Drawn as dots, and never copied to the clipboard.</summary>
        public bool Password;
        /// <summary>Goes up when code, not the player, changed <see cref="Text"/>: the view then takes it over.</summary>
        internal int TextVersion;
        /// <summary>The <c>value</c> the mod last passed, or null. Passed again, it leaves the typing alone.</summary>
        internal string Asked;
        internal DynValue OnChange, OnSubmit;
        /// <summary>The item's <c>focus = true</c> as last read: only its turning true asks for the keys.</summary>
        internal bool WantsKeys;
        /// <summary>An item of the spec being read names it.</summary>
        internal bool Seen;
        /// <summary>API 66: its item is disabled, so it takes no keys.</summary>
        internal bool Off;

        internal void SetText(string text)
        {
            if (Text == text) return;
            Text = text;
            TextVersion++;
        }

        /// <summary>
        /// <paramref name="s"/> as a field may hold it: control characters, line ends, unseen marks and halves of a surrogate
        /// pair dropped, cut at <paramref name="max"/> UTF-16 units without splitting a pair. The same string when nothing
        /// had to go.
        /// </summary>
        public static string Clean(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = 0;
            while (i < s.Length)
            {
                int n = UnitsAt(s, i);
                if (n == 0 || i + n > max) break;
                i += n;
            }
            if (i == s.Length) return s;
            var b = new StringBuilder(Math.Min(s.Length, max));
            b.Append(s, 0, i);
            while (i < s.Length)
            {
                int n = UnitsAt(s, i);
                if (n == 0) { i++; continue; }
                if (b.Length + n > max) break;
                b.Append(s, i, n);
                i += n;
            }
            return b.ToString();
        }

        /// <summary>The UTF-16 units of the character at <paramref name="i"/>: 1, 2 for a surrogate pair, 0 for one a field drops.</summary>
        private static int UnitsAt(string s, int i)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c)) return i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 0;
            if (char.IsLowSurrogate(c) || char.IsControl(c)) return 0;
            var category = char.GetUnicodeCategory(c);
            return category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator || Unseen(c) ? 0 : 1;
        }

        /// <summary>Characters that draw nothing and make two texts that look the same differ, or turn the text after them
        /// round. The joiners (U+200C, U+200D) stay: scripts and emoji are written with them.</summary>
        private static bool Unseen(char c) => c switch
        {
            '\u00ad' or '\u061c' or '\u180e' or '\u200b' or '\u200e' or '\u200f' or '\ufeff' => true,
            >= '\u202a' and <= '\u202e' => true, // embeddings and overrides of the direction
            >= '\u2060' and <= '\u206f' => true, // word joiner, invisible operators, direction isolates
            >= '\ufff9' and <= '\ufffb' => true, // annotation marks
            _ => false,
        };
    }

    public sealed partial class ModHost
    {
        /// <summary>Lane B597: a mod's ask for the keys: give them to <see cref="Input"/>, or with none, take them from the
        /// window's field.</summary>
        internal struct FocusAsk
        {
            internal ModWindow Window;
            internal ModTextInput Input;
            /// <summary>From an item's <c>focus = true</c>: it waits for its window and for the input to be free.</summary>
            internal bool Waits;
        }

        public sealed partial class Mod
        {
            /// <summary>API 58: this mod's ask since the view last looked (its last one counts).</summary>
            internal FocusAsk Focus;
            /// <summary>API 58: a <c>focus = true</c> of this mod that has not been answered yet: its window is hidden, or
            /// FFXU has the input.</summary>
            internal FocusAsk FocusWaiting;
            /// <summary>API 58: the player left this mod's field. Its asks are refused until it has made none for
            /// <see cref="ModTextFields.QuietSeconds"/>, or the player does something with the mod.</summary>
            internal bool FocusShut;
            /// <summary>API 58: when the player left, or the last ask refused since (the windows' clock).</summary>
            internal double FocusShutAt;
            /// <summary>API 58: the frame the player left in.</summary>
            internal int FocusShutFrame = -1;
            /// <summary>API 58: the frame of the player's last click or key for this mod.</summary>
            internal int FocusActedFrame = -1;
        }

        /// <summary>API 58: the player clicked something of the mod or pressed a key of it, so its asks for the keys are
        /// the player's wish again.</summary>
        private static void PlayerActs(Mod m)
        {
            m.FocusShut = false;
            m.FocusActedFrame = FFXU.Runtime.ModKeys.Frame;
        }

        private void Api58(Mod m, Table ui) => ui.Set("focus", DynValue.NewCallback((c, a) => FocusInput(m, a), "focus"));

        /// <summary><c>ffxu.ui.focus(window [, item])</c>.</summary>
        private DynValue FocusInput(Mod m, CallbackArguments a)
        {
            UiCall(m, "focus");
            string windowId = a.AsType(0, "focus", DataType.String).String;
            var item = a.AsType(1, "focus", DataType.String, true);
            var w = Find(m, windowId);
            if (w == null) return Answer($"no window '{windowId}'");
            ModTextInput input = null;
            if (!item.IsNil())
            {
                for (int i = 0; i < w.Inputs.Count; i++) if (w.Inputs[i].Id == item.String) input = w.Inputs[i];
                if (input == null) return Answer($"no text_input '{item.String}' in window '{windowId}'");
            }
            m.Focus = new FocusAsk { Window = w, Input = input };
            return DynValue.True;
        }

        private static void UnseeInputs(ModWindow w)
        {
            for (int i = 0; i < w.Inputs.Count; i++) w.Inputs[i].Seen = false;
        }

        private static void DropInputs(ModWindow w)
        {
            for (int i = w.Inputs.Count - 1; i >= 0; i--) if (!w.Inputs[i].Seen) w.Inputs.RemoveAt(i);
        }

        /// <summary>A text_input's own values, read and checked before anything of the window changes.</summary>
        private struct InputSpec
        {
            internal ModTextInput Input;
            internal DynValue OnChange, OnSubmit;
            internal string Placeholder, Value;
            internal int Max;
            internal bool Password, Focus;
        }

        /// <summary>Reads <c>{ "text_input", id=, value=, placeholder=, max=, password=, focus=, on_change=, on_submit= }</c>.
        /// A refusal leaves the item and the window's fields as they were (a mod may catch it and go on).</summary>
        private static InputSpec ReadTextInput(Mod m, ModWindow w, string id, Table t, Where where)
        {
            if (id.Length == 0 || id.Length > 64) throw new ScriptRuntimeException($"{where.Format()}: a text_input needs an id of 1 to 64 characters");
            var spec = new InputSpec();
            for (int i = 0; i < w.Inputs.Count; i++) if (w.Inputs[i].Id == id) { spec.Input = w.Inputs[i]; break; }
            if (spec.Input != null && spec.Input.Seen) throw new ScriptRuntimeException($"{where.Format()}: two text_inputs have the id '{id}'");
            spec.OnChange = Function(t, "on_change", where);
            spec.OnSubmit = Function(t, "on_submit", where);
            spec.Placeholder = InputText(m, Text(t, "placeholder", ""), ModTextInput.PlaceholderLength);
            spec.Max = (int)Clamp(Number(t, "max", ModTextInput.DefaultLength), 1, ModTextInput.MaxLength);
            spec.Password = t.Get("password").CastToBool();
            spec.Focus = t.Get("focus").CastToBool();
            var value = t.Get("value");
            if (!value.IsNil()) spec.Value = InputText(m, value.ToPrintString(), spec.Max);
            return spec;
        }

        /// <summary>Gives the item its field; true when something drawn changed.</summary>
        private static bool TakeTextInput(Mod m, ModWindow w, ModItem item, in InputSpec spec)
        {
            var input = spec.Input;
            bool changed = item.Input != input || input == null;
            if (input == null) w.Inputs.Add(input = new ModTextInput { Id = item.Id });
            input.Seen = true;
            item.Input = input;
            input.OnChange = spec.OnChange;
            input.OnSubmit = spec.OnSubmit;
            if (input.Placeholder != spec.Placeholder || input.Max != spec.Max || input.Password != spec.Password)
            {
                input.Placeholder = spec.Placeholder; input.Max = spec.Max; input.Password = spec.Password;
                changed = true;
            }
            if (spec.Focus && !input.WantsKeys) m.Focus = new FocusAsk { Window = w, Input = input, Waits = true };
            input.WantsKeys = spec.Focus;
            int version = input.TextVersion;
            input.SetText(ModTextInput.Clean(input.Text, spec.Max));
            if (spec.Value != null && spec.Value != input.Asked) { input.Asked = spec.Value; input.SetText(spec.Value); }
            return changed || version != input.TextVersion;
        }

        /// <summary><c>ffxu.ui.set</c> on a text field: its text, whatever the player has typed.</summary>
        private static bool SetInputText(Mod m, ModTextInput input, string text)
        {
            int version = input.TextVersion;
            input.SetText(InputText(m, text, input.Max));
            return version != input.TextVersion;
        }

        private static string InputText(Mod m, string s, int max)
        {
            m.Budget.Charge(1 + (s?.Length ?? 0) / 8);
            return ModTextInput.Clean(s, max);
        }

        /// <summary>The player changed a field's text: <c>on_change(text)</c>, under the event budget.</summary>
        internal void InputChanged(ModWindow w, ModTextInput input, string text)
        {
            if (input.Text == text) return;
            input.Text = text;
            InputEvent(w, input, input.OnChange, "on_change");
        }

        /// <summary>The player pressed Enter in a field: <c>on_submit(text)</c>, under the event budget.</summary>
        internal void InputSubmitted(ModWindow w, ModTextInput input) => InputEvent(w, input, input.OnSubmit, "on_submit");

        private void InputEvent(ModWindow w, ModTextInput input, DynValue handler, string what)
        {
            var m = Find(w.ModId);
            if (handler == null || m == null || !m.Running || !m.Windows.Contains(w) || !w.Inputs.Contains(input)) return;
            PushState(m);
            if (w.Modern)
            {
                m.Args2[0] = DynValue.NewString(input.Text);
                m.Args2[1] = DynValue.NewString(input.Id);
                InvokeByPlayer(m, handler, m.Args2, what);
                return;
            }
            m.Args1[0] = DynValue.NewString(input.Text);
            InvokeByPlayer(m, handler, m.Args1, what);
        }
    }
}
