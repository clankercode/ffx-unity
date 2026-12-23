// FFXU (lane B597, mp-text-input): the text fields of the mods' windows (API 58, "text_input") as UI Toolkit fields.
using System.Collections.Generic;
using FFXU.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// One <see cref="TextField"/> for each <see cref="ModTextInput"/>, kept while its window has it, whichever place
    /// it has among the items. A field takes the keys only when asked (a click), so UI Toolkit's own navigation never
    /// moves into one. While one has them the player's input is held from the game (<see cref="GameHost.Capture"/>) and
    /// from every other reader (<see cref="ModKeys.TextInputFocused"/>).
    /// </summary>
    internal sealed class ModTextFields
    {
        internal const string Class = "mod-text-input";

        private sealed class Field
        {
            internal ModWindow Window;
            internal ModTextInput Input;
            internal TextField Box;
            internal int TextVersion;
        }

        private readonly ModHost _host;
        private readonly List<Field> _fields = new List<Field>();
        private Field _focused;
        private GameHost _held;
        private bool _moving, _had;
        private int _caret, _select;

        /// <summary>EditMode tests: the host whose input is held (they have no <see cref="GameHost.Instance"/>).</summary>
        internal GameHost HostForTest;

        internal ModTextFields(ModHost host) => _host = host;

        /// <summary>The field that has the keys, or null.</summary>
        internal ModTextInput Focused => _focused?.Input;

        internal TextField BoxOf(ModTextInput input) => Of(input)?.Box;

        private Field Of(ModTextInput input)
        {
            for (int i = 0; i < _fields.Count; i++) if (ReferenceEquals(_fields[i].Input, input)) return _fields[i];
            return null;
        }

        // ---- drawing ------------------------------------------------------------------------------------------------

        /// <summary>Puts the field of <paramref name="item"/> into its place in the window and draws what changed.</summary>
        internal void Place(ModWindow w, ModItem item, VisualElement place)
        {
            var f = Of(item.Input) ?? Make(w, item.Input);
            if (f.Box.parent != place)
            {
                place.Clear();
                place.Add(f.Box);
            }
            place.style.width = item.Width > 0 ? new StyleLength(item.Width) : new StyleLength(StyleKeyword.Auto);
            var input = f.Input;
            if (f.Box.maxLength != input.Max) f.Box.maxLength = input.Max;
            if (f.Box.isPasswordField != input.Password) f.Box.isPasswordField = input.Password;
            if (f.Box.textEdition.placeholder != input.Placeholder) f.Box.textEdition.placeholder = input.Placeholder;
            TakeText(f);
        }

        private Field Make(ModWindow w, ModTextInput input)
        {
            var box = new TextField { isDelayed = false, maskChar = '•' };
            var f = new Field { Window = w, Input = input, Box = box, TextVersion = input.TextVersion - 1 };
            box.AddToClassList(Class);
            box.textEdition.hidePlaceholderOnFocus = false;
            box.selectAllOnFocus = false;
            box.selectAllOnMouseUp = false;
            FfxuKeys.SetInputFocusable(box, false);
            box.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) Enter(f); }, TrickleDown.TrickleDown);
            box.RegisterCallback<KeyDownEvent>(e => KeyDown(f, e), TrickleDown.TrickleDown);
            box.RegisterCallback<NavigationMoveEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            box.RegisterCallback<NavigationSubmitEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            box.RegisterCallback<NavigationCancelEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            box.RegisterCallback<FocusOutEvent>(e =>
            {
                // moved within its window (the tick gives it back), or between the field and its own parts: not leaving
                if (_moving || e.relatedTarget is VisualElement next && (next == box || box.Contains(next))) return;
                Left(f);
            });
            box.RegisterValueChangedCallback(e => { e.StopPropagation(); Typed(f, e.newValue); });
            _fields.Add(f);
            return f;
        }

        /// <summary>The text code put into the field replaces what is drawn; the caret goes to its end.</summary>
        private static void TakeText(Field f)
        {
            if (f.TextVersion == f.Input.TextVersion) return;
            f.TextVersion = f.Input.TextVersion;
            Show(f, f.Input.Text.Length);
        }

        private static void Show(Field f, int caret)
        {
            f.Box.SetValueWithoutNotify(f.Input.Text);
            caret = Mathf.Clamp(caret, 0, f.Input.Text.Length);
            f.Box.SelectRange(caret, caret);
        }

        // ---- the player's keys --------------------------------------------------------------------------------------

        private void Typed(Field f, string text)
        {
            int caret = f.Box.cursorIndex;
            string clean = ModTextInput.Clean(text, f.Input.Max);
            _host.InputChanged(f.Window, f.Input, clean);
            // what the mod put there from on_change is drawn now: the next key types into it
            if (f.TextVersion != f.Input.TextVersion) { TakeText(f); return; }
            if (clean == text) return;
            // a character outside the first plane may be typed as two halves: the first waits in the box for the second
            if (caret > 0 && caret <= text.Length && char.IsHighSurrogate(text[caret - 1])
                && text.Length - clean.Length == 1 && clean.Length + 2 <= f.Input.Max) return;
            Show(f, caret - (text.Length - clean.Length));
        }

        private void KeyDown(Field f, KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Escape) { Swallow(e); Leave(); return; }
            bool control = e.character != '\0' && char.IsControl(e.character);
            bool plain = e.keyCode == KeyCode.None && control; // a key's second event, with its character alone
            if (plain || e.keyCode == KeyCode.Tab || e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter
                || f.Input.Password && Copies(e))
                Swallow(e);
        }

        /// <summary>The keys that would put a password's text on the clipboard.</summary>
        private static bool Copies(KeyDownEvent e) =>
            (e.ctrlKey || e.commandKey) && (e.keyCode == KeyCode.C || e.keyCode == KeyCode.X || e.keyCode == KeyCode.Insert)
            || e.shiftKey && e.keyCode == KeyCode.Delete;

        private static void Swallow(EventBase e)
        {
            e.StopImmediatePropagation();
            (e.target as VisualElement)?.focusController?.IgnoreEvent(e);
        }

        // ---- focus --------------------------------------------------------------------------------------------------

        private static bool HasKeys(Field f) =>
            f.Box.panel?.focusController?.focusedElement is VisualElement at && (at == f.Box || f.Box.Contains(at));

        private void Enter(Field f)
        {
            if (_focused == f && HasKeys(f)) return;
            _focused = f; // before the old field hears of it: the keys go from one to the other without being let go
            FfxuKeys.FocusField(f.Box); // inside an event the change is still to come: Settle checks that it did
            Hold();
        }

        /// <summary>The field that has the keys lets them go.</summary>
        internal void Leave()
        {
            if (_focused is not { } f) return;
            FfxuKeys.SetInputFocusable(f.Box, false); // blurs it: Left follows from its FocusOut
            Left(f);
        }

        private void Left(Field f)
        {
            if (f.Box.value != f.Input.Text) Show(f, f.Input.Text.Length); // half a character typed
            if (_focused != f) return;
            _focused = null;
            Hold();
        }

        /// <summary>Holds the player's input from the game while a field has the keys. The keys down when it lets go
        /// stay from the game, and from FFXU's shortcuts, until they are released.</summary>
        private void Hold()
        {
            bool on = _focused != null;
            ModKeys.SetTextInput(on);
            var host = on ? HostForTest != null ? HostForTest : GameHost.Instance : null;
            if (ReferenceEquals(_held, host)) return;
            if (_held != null) { _held.Capture(this, false); GameInput.BlockHeldInput(); }
            _held = host;
            if (_held != null) _held.Capture(this, true);
        }

        // ---- each frame ---------------------------------------------------------------------------------------------

        /// <summary>Before the windows are laid out: moving an element in the tree takes the focus off it, which is not
        /// the player leaving the field.</summary>
        internal void BeginMoves()
        {
            _moving = true;
            _had = _focused != null && HasKeys(_focused);
            if (!_had) return;
            _caret = _focused.Box.cursorIndex;
            _select = _focused.Box.selectIndex;
        }

        internal void EndMoves()
        {
            if (_had && _focused is { } f && !HasKeys(f) && f.Box.panel != null)
            {
                FfxuKeys.FocusField(f.Box);
                f.Box.SelectRange(_caret, _select);
            }
            _moving = false;
        }

        /// <summary>After the windows are laid out: fields that are gone are dropped, and one that is out of sight, or
        /// whose focus went elsewhere, lets the keys go.</summary>
        internal void Settle(ModWindows view)
        {
            for (int i = _fields.Count - 1; i >= 0; i--)
            {
                var f = _fields[i];
                if (view.Has(f.Window) && f.Window.Inputs.Contains(f.Input)) continue;
                if (_focused == f) Leave();
                f.Box.RemoveFromHierarchy();
                _fields.RemoveAt(i);
            }
            // (not from its FocusOut: a blur in the middle of a change of focus would undo the change)
            for (int i = 0; i < _fields.Count; i++)
                if (_fields[i] != _focused && _fields[i].Box.focusable) FfxuKeys.SetInputFocusable(_fields[i].Box, false);
            if (_focused is { } on && (!HasKeys(on) || !view.IsShown(on.Window) || on.Window.Collapsed)) Leave();
        }

        internal void Dispose()
        {
            Leave();
            foreach (var f in _fields) f.Box.RemoveFromHierarchy();
            _fields.Clear();
        }
    }
}
