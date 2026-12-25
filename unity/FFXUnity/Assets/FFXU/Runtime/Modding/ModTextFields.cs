// FFXU (lane B597, mp-text-input): the text fields of the mods' windows (API 58, "text_input") as UI Toolkit fields.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// One <see cref="TextField"/> for each <see cref="ModTextInput"/>, kept while its window has it, whichever place
    /// it has among the items. A field takes the keys only when asked (a click, Tab from another, the pad), so UI Toolkit's own navigation never
    /// moves into one. While one has them the player's input is held from the game (<see cref="GameHost.Capture"/>) and
    /// from every other reader (<see cref="ModKeys.TextInputFocused"/>).
    /// </summary>
    internal sealed class ModTextFields
    {
        internal const string Class = "mod-text-input", EmptyClass = "mod-text-input--empty";

        private sealed class Field
        {
            internal ModWindow Window;
            internal ModTextInput Input;
            internal TextField Box;
            internal int TextVersion;
            /// <summary>API 66: how it was last drawn (<see cref="Style66"/>).</summary>
            internal ModUiLook Look;
            internal bool Focus, Empty, Off;
        }

        private readonly ModHost _host;
        private readonly List<Field> _fields = new List<Field>();
        private Field _focused;
        private GameHost _held;
        private bool _moving, _had, _entered;
        private int _caret, _select;
        private Vector2 _mouse;
        private double _mouseUsed = double.NegativeInfinity;
        /// <summary>The field that had the keys at the end of the last frame, unless the player or its mod let them go.</summary>
        private Field _kept;
        /// <summary>The field a mod's question (<c>ffxu.ui.confirm</c>) took the keys from: it has them again when that is over.</summary>
        private Field _asked;

        /// <summary>How long a mod must have asked for nothing before its asks are heard again, once the player left its field.</summary>
        internal const double QuietSeconds = 1;

        /// <summary>The last key a field got (any but Esc, Enter and Tab), or the last frame the game ran in, whichever is later.</summary>
        private double _typedAt;

        /// <summary>How long the player must have typed nothing before a field gives the keys to the stopped game's screen.</summary>
        internal const double StoppedSeconds = 1;

        /// <summary>The keys that were down when a field got the keys, until they are up or another key goes down (lane B610).</summary>
        private readonly List<Key> _heldBefore = new List<Key>(8);
        /// <summary>The Input System's update they were read in: "pressed this frame" is counted in those.</summary>
        private uint _heldUpdate;

        /// <summary>The windows' clock (seconds), set each frame before they are laid out.</summary>
        internal double Now;

        /// <summary>EditMode tests: the host whose input is held (they have no <see cref="GameHost.Instance"/>).</summary>
        internal GameHost HostForTest;

        /// <summary>EditMode tests: an input method is in the middle of a character.</summary>
        internal bool ComposingForTest;
        private bool Composing => ComposingForTest || _focused != null && Input.compositionString.Length > 0;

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
            if (item.Input == null) { place.Clear(); return; } // its spec was refused and the mod caught that
            var f = Of(item.Input) ?? Make(w, item.Input);
            if (f.Box.parent != place)
            {
                place.Clear();
                place.Add(f.Box);
            }
            place.style.width = item.Width > 0 ? new StyleLength(item.Width) : new StyleLength(StyleKeyword.Auto);
            // API 66: its place says how wide it is, and gives that up where there is less (ffxu.uss has a least width, which stood out of it)
            if (w.Modern) f.Box.style.minWidth = 0f;
            var input = f.Input;
            if (f.Box.maxLength != input.Max) f.Box.maxLength = input.Max;
            if (f.Box.isPasswordField != input.Password) f.Box.isPasswordField = input.Password;
            if (f.Box.textEdition.placeholder != input.Placeholder) f.Box.textEdition.placeholder = input.Placeholder;
            TakeText(f);
        }

        /// <summary>API 66: the field is a control of the theme table: in the look the game has now, gold where the keys are. (An older
        /// mod's field has its colours in ffxu.uss.)</summary>
        private void Style66(Field f)
        {
            var look = ModUiTheme.Current;
            bool focus = _focused == f, empty = string.IsNullOrEmpty(f.Box.value), off = f.Input.Off;
            if (ReferenceEquals(f.Look, look) && f.Focus == focus && f.Empty == empty && f.Off == off) return;
            f.Look = look; f.Focus = focus; f.Empty = empty; f.Off = off;
            var box = f.Box.Q(className: TextField.inputUssClassName);
            if (box == null) return;
            ModUiTheme.StyleControl(box, look, off ? ModUiState.Disabled : focus ? ModUiState.Focus : ModUiState.Normal);
            if (empty && !off) box.style.color = look[ModUiColor.Muted];
            if (f.Box.Q<TextElement>() is { } words) words.style.color = box.style.color;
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
            box.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                if (input.Off) { e.StopImmediatePropagation(); return; }
                bool had = _focused == f;
                PlayerEnters(f);
                // the click that gives the keys puts the caret at the end; the next ones put it where they are
                if (!had) e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            box.RegisterCallback<KeyDownEvent>(e => KeyDown(f, e), TrickleDown.TrickleDown);
            box.RegisterCallback<ValidateCommandEvent>(e => Command(f, e, e.commandName), TrickleDown.TrickleDown);
            box.RegisterCallback<ExecuteCommandEvent>(e => Command(f, e, e.commandName), TrickleDown.TrickleDown);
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
            ModKeys.TextInputPad = ReadPad;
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
            Look(f);
            caret = Mathf.Clamp(caret, 0, f.Input.Text.Length);
            f.Box.SelectRange(caret, caret);
        }

        /// <summary>The placeholder's colour goes with an empty box alone. UI Toolkit's own placeholder class stays on a
        /// box without the keys that code filled, so it does not say this.</summary>
        private static void Look(Field f) => f.Box.EnableInClassList(EmptyClass, string.IsNullOrEmpty(f.Box.value));

        // ---- the player's keys --------------------------------------------------------------------------------------

        private void Typed(Field f, string text)
        {
            _typedAt = Now; // a paste too
            Look(f);
            int caret = f.Box.cursorIndex;
            string clean = ModTextInput.Clean(text, f.Input.Max);
            _host.InputChanged(f.Window, f.Input, clean);
            // what the mod put there from on_change is drawn now: the next key types into it
            if (f.TextVersion != f.Input.TextVersion)
            {
                // a filter (capitals, digits only) changed what was typed, not where: as far from the end as it was
                f.TextVersion = f.Input.TextVersion;
                Show(f, f.Input.Text.Length - (text.Length - caret));
                return;
            }
            if (clean == text) return;
            // a character outside the first plane may be typed as two halves: the first waits in the box for the second
            if (caret > 0 && caret <= text.Length && char.IsHighSurrogate(text[caret - 1])
                && text.Length - clean.Length == 1 && clean.Length + 2 <= f.Input.Max) return;
            Show(f, caret - (text.Length - clean.Length));
        }

        private void KeyDown(Field f, KeyDownEvent e)
        {
            if (BugReportUp) return;
            if (!EndsALine(e)) _typedAt = Now;
            if (RepeatsAHeldKey()) { Swallow(e); return; }
            if (f.Input.Password && Copies(e)) { Swallow(e); return; }
            if (Composing) return; // an input method is composing: Enter, Tab and Esc are its own
            switch (e.keyCode)
            {
                case KeyCode.Escape: Swallow(e); PlayerLeaves(); return;
                case KeyCode.Tab: Swallow(e); Next(f, e.shiftKey ? -1 : 1); return;
                case KeyCode.Return:
                case KeyCode.KeypadEnter: Swallow(e); Submit(f); return;
            }
            bool control = e.character != '\0' && char.IsControl(e.character);
            bool plain = e.keyCode == KeyCode.None && control; // a key's second event, with its character alone
            if (plain) Swallow(e);
        }

        /// <summary>Esc, Enter or Tab, by the key or by its second event, which has the character alone. Every other key is
        /// typing: a held Backspace and the caret's keys too.</summary>
        private static bool EndsALine(KeyDownEvent e) => e.keyCode == KeyCode.None
            ? e.character is '\u001b' or '\n' or '\r' or '\u0003' or '\t'
            : e.keyCode is KeyCode.Escape or KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Tab;

        /// <summary>A field gets the keys from the game: what is down now was not pressed for it (the bound key that opened a
        /// chat, a key the player walks with), and the keyboard goes on repeating it.</summary>
        private void NoteHeldKeys()
        {
            _heldBefore.Clear();
            _heldUpdate = InputState.updateCount;
            if (Keyboard.current is not { } k) return;
            var all = k.allKeys;
            for (int i = 0; i < all.Count; i++)
            {
                // (asked first: the first read turns on the count of presses shorter than a frame)
                if (CanRepeat(all[i]) && (all[i].wasPressedThisFrame || all[i].isPressed)) _heldBefore.Add(all[i].keyCode);
            }
        }

        /// <summary>Not Shift and its like, and not the Input System's "an input method is on", which is in the list as a key.</summary>
        private static bool CanRepeat(KeyControl key) => key != null && !key.synthetic && !IntroSkipRules.IsModifierOrSystemKey(key.keyCode);

        /// <summary>A key event now is the repeat of a key held since before the field had the keys. A keyboard repeats only
        /// the key pressed last, so the first key to go down after that ends it, whatever else is still held.</summary>
        private bool RepeatsAHeldKey()
        {
            if (_heldBefore.Count == 0) return false;
            if (Keyboard.current is not { } k) { _heldBefore.Clear(); return false; }
            bool later = InputState.updateCount != _heldUpdate;
            var all = k.allKeys;
            for (int i = 0; i < all.Count; i++)
            {
                var key = all[i];
                if (!CanRepeat(key) || !(later && key.wasPressedThisFrame) && !(key.isPressed && !_heldBefore.Contains(key.keyCode))) continue;
                _heldBefore.Clear();
                return false;
            }
            return true;
        }

        /// <summary>Each frame, after its key events: a key that went up is no longer held. (Its last repeat may have come in
        /// this very frame.)</summary>
        private void ReadHeldKeys()
        {
            if (BugReportUp || !RepeatsAHeldKey()) return;
            var k = Keyboard.current;
            for (int i = _heldBefore.Count - 1; i >= 0; i--) if (!k[_heldBefore[i]].isPressed) _heldBefore.RemoveAt(i);
        }

        /// <summary>Enter: the mod hears it once a press, and the field keeps the keys unless the mod does something about it.</summary>
        private void Submit(Field f)
        {
            if (_entered) return; // the keyboard's repeat of a held key
            _entered = true;
            _host.InputSubmitted(f.Window, f.Input);
            TakeText(f); // a chat line sent and emptied: the next key types into what the mod left
        }

        /// <summary>Tab: the window's next field, in the order of its items, round to the first after the last.</summary>
        private void Next(Field f, int step)
        {
            var w = f.Window;
            int at = w.Items.IndexOf(ItemOf(f)), count = w.Count;
            for (int n = 1; at >= 0 && n < count; n++)
            {
                var item = w.Items[((at + step * n) % count + count) % count];
                if (item.Kind != ModItemKind.TextInput || item.Input is not { Off: false } || Of(item.Input) is not { } next) continue;
                Enter(next);
                next.Box.GetFirstAncestorOfType<ScrollView>()?.ScrollToIfChild(next.Box);
                return;
            }
        }

        private static ModItem ItemOf(Field f)
        {
            for (int i = 0; i < f.Window.Count; i++) if (f.Window.Items[i].Input == f.Input) return f.Window.Items[i];
            return null;
        }

        /// <summary>The keys that would put a password's text on the clipboard.</summary>
        private static bool Copies(KeyDownEvent e) =>
            (e.ctrlKey || e.commandKey) && (e.keyCode == KeyCode.C || e.keyCode == KeyCode.X || e.keyCode == KeyCode.Insert)
            || e.shiftKey && e.keyCode == KeyCode.Delete;

        /// <summary>The same as a command, however it was given: a password is neither copied nor cut.</summary>
        private static void Command(Field f, EventBase e, string name)
        {
            if (f.Input.Password && (name == "Copy" || name == "Cut")) Swallow(e);
        }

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
            if (_focused == null) NoteHeldKeys(); // from field to field the typing goes on
            _focused = f; // before the old field hears of it: the keys go from one to the other without being let go
            FfxuKeys.FocusField(f.Box); // inside an event the change is still to come: Settle checks that it did
            f.Box.SelectRange(f.Box.value.Length, f.Box.value.Length);
            Hold();
        }

        /// <summary>The player gave a field the keys: a click, or the pad's Confirm. The mod whose field had them does not
        /// take them back by itself.</summary>
        private void PlayerEnters(Field f)
        {
            if (_focused is { } from && from.Window.ModId != f.Window.ModId) Shut(from);
            if (_host.Find(f.Window.ModId) is { } m) { m.FocusShut = false; m.FocusWaiting = default; }
            Enter(f);
        }

        /// <summary>The player took the keys from the field that has them, or had them until this frame: Esc, a click
        /// elsewhere (which may have moved the focus already), the pad's Cancel.</summary>
        private void PlayerLeaves()
        {
            if ((_focused ?? _kept) is not { } f) return;
            Shut(f);
            Leave();
        }

        /// <summary>The field's mod gets the keys no more by asking, until it has been quiet or the player acts on it.</summary>
        private void Shut(Field f)
        {
            // a click shorter than a frame: the button's handler ran before its press is read here
            if (_host.Find(f.Window.ModId) is not { } m || m.FocusActedFrame == ModKeys.Frame) return;
            m.FocusShut = true;
            m.FocusShutAt = Now;
            m.FocusShutFrame = ModKeys.Frame;
            m.FocusWaiting = default;
        }

        /// <summary>The player pressed the mouse on a window: its mod may ask again. The press that takes the keys from
        /// the mod's own field is not that; the panel may hear of it before or after <see cref="Pressed"/>.</summary>
        internal void WindowPressed(ModWindow w)
        {
            if (_host.Find(w.ModId) is not { FocusShut: true } m || ModKeys.Frame - m.FocusShutFrame <= 1) return;
            if ((_focused ?? _kept)?.Window.ModId != w.ModId) m.FocusShut = false;
        }

        /// <summary>The field that has the keys lets them go.</summary>
        internal void Leave()
        {
            _kept = null;
            if (_focused is not { } f) return;
            FfxuKeys.SetInputFocusable(f.Box, false); // blurs it: Left follows from its FocusOut
            Left(f);
        }

        private void Left(Field f)
        {
            if (f.Box.value != f.Input.Text) Show(f, f.Input.Text.Length); // half a character typed
            if (_focused != f) return;
            _focused = null;
            if (ModKeys.QuestionHasKeys) _asked = f;
            Hold();
        }

        /// <summary>The question is over and the player types on where they were, unless its handler gave the keys to another field
        /// or took them away, or the field is gone, off or out of sight.</summary>
        private void AfterQuestion(ModWindows view)
        {
            var f = _asked;
            _asked = null;
            if (f == null || _focused != null || !view.Has(f.Window) || !f.Window.Inputs.Contains(f.Input)) return;
            if (OnScreen(view, f.Window) && !f.Input.Off && !BugReportUp) Enter(f);
        }

        /// <summary>Holds the player's input from the game while a field has the keys. The keys down when it lets go
        /// stay from the game, and from FFXU's shortcuts, until they are released.</summary>
        private void Hold()
        {
            bool on = _focused != null;
            ModKeys.SetTextInput(on);
            // (under a question too: between its end and the field's next frame the game would hear a key)
            var host = on || _asked != null && ModKeys.QuestionHasKeys ? HostForTest != null ? HostForTest : GameHost.Instance : null;
            if (ReferenceEquals(_held, host)) return;
            if (_held != null) { _held.Capture(this, false); GameInput.BlockHeldInput(); }
            _held = host;
            if (_held != null) _held.Capture(this, true);
        }

        /// <summary>
        /// The mods' own asks for the keys, each mod's by itself. An ask is answered once and never with somebody else's keys
        /// (another mod's field, an FFXU menu, text box, dialog or key bind). <c>ffxu.ui.focus</c> is answered now or not at
        /// all. An item's <c>focus = true</c> waits until its window is on the screen and nothing of FFXU's has the input: a
        /// mod may draw its window under the loading screen. It does not wait behind another mod's field. Once the player
        /// left a mod's field, a mod that goes on asking is not heard, however far apart its asks are (the mods' "update" is
        /// about 30 a second), or the player could not keep the keys to reach the Mods page.
        /// </summary>
        private void Answer(ModWindows view)
        {
            var mods = _host.Mods;
            for (int i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                if (m.Focus.Window != null)
                {
                    var ask = m.Focus;
                    m.Focus = default;
                    Answer(view, m, ask);
                }
                else if (m.FocusWaiting.Window != null) Waiting(view, m);
            }
        }

        private void Answer(ModWindows view, ModHost.Mod m, ModHost.FocusAsk ask)
        {
            var w = ask.Window;
            m.FocusWaiting = default;
            if (ask.Input == null)
            {
                if (_asked?.Window == w) _asked = null;
                if (_focused?.Window == w) Leave();
                return;
            }
            if (m.FocusShut)
            {
                bool quiet = Now - m.FocusShutAt >= QuietSeconds;
                m.FocusShutAt = Now;
                if (!quiet) return;
                m.FocusShut = false;
            }
            var f = view.Has(w) && OnScreen(view, w) && !ask.Input.Off ? Of(ask.Input) : null;
            if (_focused != null) { if (f != null && _focused.Window.ModId == w.ModId) Enter(f); }
            else if (f != null && InputFree()) Enter(f);
            else if (ask.Waits) m.FocusWaiting = ask;
        }

        private void Waiting(ModWindows view, ModHost.Mod m)
        {
            var (w, input) = (m.FocusWaiting.Window, m.FocusWaiting.Input);
            if (_focused != null && _focused.Input != input || !input.WantsKeys || !view.Has(w) || !w.Inputs.Contains(input)) m.FocusWaiting = default;
            else if (OnScreen(view, w) && !input.Off && Of(input) is { } f && InputFree()) { m.FocusWaiting = default; Enter(f); }
        }

        private static bool OnScreen(ModWindows view, ModWindow w) => view.IsShown(w) && !w.Collapsed;

        private static bool BugReportUp => FfxuKeys.BugReportUpOverrideForTest != null ? FfxuKeys.BugReportUpOverrideForTest() : BugReports.Active;

        /// <summary>Nothing of FFXU's holds the player's input or types with it: no screen or dialog, not the Esc menu (a
        /// "pc_menu" window is on the screen over it), not the screen of a game that stopped.</summary>
        private bool InputFree()
        {
            var host = HostForTest != null ? HostForTest : GameHost.Instance;
            return !BugReportUp && (host == null || !host.Captured && !host.PcCaptured && !host.GameStopped) && FfxuKeys.TypingFree() && !FfxuKeys.BindingKey();
        }

        // ---- the mouse and the pad -------------------------------------------------------------------------------------

        private Field At(Vector2 at)
        {
            if (_fields.Count == 0 || _fields[0].Box.panel?.Pick(at) is not { } hit) return null;
            for (int i = 0; i < _fields.Count; i++) if (_fields[i].Box == hit || _fields[i].Box.Contains(hit)) return _fields[i];
            return null;
        }

        /// <summary>A mouse button went down at a point of the panel. Off every field, the one that has the keys lets go
        /// (a press on a field is that field's own, <see cref="Make"/>). The game never has that press: it is still held
        /// from it, and then kept from it until the button is up.</summary>
        internal void Pressed(Vector2 at)
        {
            if (At(at) == null) PlayerLeaves();
        }

        /// <summary>
        /// The pad's Confirm gives the keys to the field under the pointer, its Cancel takes them away. The windows have no
        /// pad cursor, so the pointer says which field; it counts only while the mouse is in use
        /// (<paramref name="used"/>), or a mouse left lying on a chat's field would take every Confirm of a pad player.
        /// </summary>
        internal void ReadPad(bool confirm, bool cancel, Vector2 pointer, bool used)
        {
            if (_focused != null) { if (cancel) PlayerLeaves(); }
            else if (confirm && used && At(pointer) is { } f && !f.Input.Off) PlayerEnters(f);
        }

        private void ReadPad(bool confirm, bool cancel)
        {
            bool used = Mouse.current != null && Time.realtimeSinceStartupAsDouble - _mouseUsed < CursorPolicy.HideAfter;
            ReadPad(confirm, cancel, used ? PanelPoint(_mouse) : default, used);
        }

        private Vector2 PanelPoint(Vector2 screen) =>
            _fields.Count > 0 && _fields[0].Box.panel is { } panel
                ? RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y)) : default;

        private void ReadMouse()
        {
            if (_fields.Count == 0 || Mouse.current is not { } mouse) return;
            var at = mouse.position.ReadValue();
            if (at != _mouse) { _mouse = at; _mouseUsed = Time.realtimeSinceStartupAsDouble; }
            if ((_focused ?? _kept) != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame
                || mouse.middleButton.wasPressedThisFrame)) Pressed(PanelPoint(at));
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
            if (_entered && !FfxuKeys.EnterHeld()) _entered = false;
            ReadHeldKeys();
            ReadMouse();
            LeaveStopped();
            // a movie or the Esc menu took the window away: with focus = true it has the keys again when it is back
            if (_kept is { } kept && kept.Input.WantsKeys && view.Has(kept.Window) && !view.IsShown(kept.Window)
                && _host.Find(kept.Window.ModId) is { } mod) mod.FocusWaiting = new ModHost.FocusAsk { Window = kept.Window, Input = kept.Input, Waits = true };
            bool over = _asked != null && !ModKeys.QuestionHasKeys;
            if (over) Hold(); // the question's end lets go first: its handler may have given the keys to another field
            Answer(view); // before the fields that are gone let go: a window may hand its keys to the next one
            if (over) AfterQuestion(view);
            for (int i = _fields.Count - 1; i >= 0; i--)
            {
                var f = _fields[i];
                if (view.Has(f.Window) && f.Window.Inputs.Contains(f.Input)) continue;
                if (_focused == f) Leave();
                f.Box.RemoveFromHierarchy();
                _fields.RemoveAt(i);
                if (_fields.Count == 0) ModKeys.TextInputPad = null;
            }
            // (not from its FocusOut: a blur in the middle of a change of focus would undo the change)
            for (int i = 0; i < _fields.Count; i++)
                if (_fields[i] != _focused && _fields[i].Box.focusable) FfxuKeys.SetInputFocusable(_fields[i].Box, false);
            if (_focused is { } on && (BugReportUp || !HasKeys(on) || !view.IsShown(on.Window) || on.Window.Collapsed || on.Input.Off)) Leave();
            _kept = _focused;
            for (int i = 0; i < _fields.Count; i++) if (_fields[i].Window.Modern) Style66(_fields[i]);
        }

        /// <summary>The stopped game's screen covers the windows, so a field there keeps the keys only for the rest of the
        /// line being typed: let go at once, its next letters would press the screen's buttons.</summary>
        private void LeaveStopped()
        {
            var host = HostForTest != null ? HostForTest : GameHost.Instance;
            if (host == null || !host.GameStopped || Composing) _typedAt = Now;
            else if (_focused != null && Now - _typedAt >= StoppedSeconds) Leave();
        }

        internal void Dispose()
        {
            Leave();
            _asked = null;
            Hold();
            foreach (var f in _fields) f.Box.RemoveFromHierarchy();
            _fields.Clear();
            ModKeys.TextInputPad = null;
        }
    }
}
