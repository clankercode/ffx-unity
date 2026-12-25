// FFXU (lane ui-api66-foundations): mod API 66: the host's question box (ffxu.ui.confirm). Modelled on the save screen's
// prompt (AnywhereLoadView): a card on a dimmed screen that starts on Cancel. It is the only thing of a mod's that takes the
// whole input, so it opens only at the player's own press and always lets go.
using System;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>What a mod asks.</summary>
    public struct ModUiQuestion
    {
        public string Title, Text, Ok, Cancel;
        public bool Danger;
        public DynValue OnOk, OnCancel;
    }

    /// <summary>
    /// A mod's words as the host draws or copies them: no control characters, no half characters, and nothing that draws
    /// nothing (what <see cref="ModTextInput.Clean"/> leaves of that goes here: tags, fillers, variation selectors). The two
    /// joiners and the two emoji selectors stay, one at a time, where scripts and emoji are written with them.
    /// </summary>
    internal static class ModPlainText
    {
        internal static string OneLine(string s, int most)
        {
            s = Head(s, most);
            return Drawn(ModTextInput.Clean(s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '), most));
        }

        /// <summary>With its line ends, each as one <c>\n</c>.</summary>
        internal static string Lines(string s, int most, bool tabs = false)
        {
            s = Head(s, most).Replace("\r\n", "\n").Replace('\r', '\n');
            var b = new StringBuilder(Math.Min(s.Length, most));
            for (int at = 0; at < s.Length && b.Length < most;)
            {
                char c = s[at];
                if (c == '\n' || c == '\t') { b.Append(c == '\t' && !tabs ? ' ' : c); at++; continue; }
                int end = at;
                while (end < s.Length && s[end] != '\n' && s[end] != '\t') end++;
                b.Append(ModTextInput.Clean(s.Substring(at, end - at), most - b.Length));
                at = end;
            }
            return Drawn(b.ToString());
        }

        private static string Drawn(string s)
        {
            int plain = 0;
            while (plain < s.Length && s[plain] < '\u00ad') plain++; // nothing under it goes: most texts are done here
            if (plain == s.Length) return s;
            var b = new StringBuilder(s.Length);
            int before = 0; // the character a joiner or a selector would belong to; 0 for none, or a blank
            char joiner = '\0';
            bool selected = false;
            for (int i = 0; i < s.Length;)
            {
                int c = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i], units = c > 0xFFFF ? 2 : 1;
                int at = i;
                i += units;
                if (c == 0x200C || c == 0x200D)
                {
                    if (joiner == '\0' && Joins(before)) joiner = (char)c; // kept once what it joins to is there
                }
                else if (c == 0xFE0E || c == 0xFE0F)
                {
                    bool keycap = before != 0 && i < s.Length && s[i] == '\u20e3';
                    if (selected || joiner != '\0' || !(keycap || Pictured(before))) continue;
                    b.Append((char)c);
                    selected = true;
                }
                else if (!DrawsNothing(c))
                {
                    if (joiner != '\0' && Joins(c)) b.Append(joiner);
                    b.Append(s, at, units);
                    joiner = '\0';
                    selected = false;
                    before = units == 1 && char.IsWhiteSpace((char)c) ? 0 : c;
                }
            }
            return b.ToString();
        }

        /// <summary>A character of a script that is written with joiners (Arabic, those of India, ...), or a picture.</summary>
        private static bool Joins(int c) => c >= 0x0600 && c < 0x1E00 || c >= 0xA800 && c < 0xAC00 || c >= 0x10A00 && c < 0x12000 || Pictured(c);

        /// <summary>A sign that is drawn as a letter or as an emoji, by the selector after it.</summary>
        private static bool Pictured(int c) => c switch
        {
            0xA9 or 0xAE or 0x3297 or 0x3299 => true,
            >= 0x203C and <= 0x303D => true,
            >= 0x1F000 and <= 0x1FAFF => true,
            _ => false,
        };

        /// <summary>Unicode's Default_Ignorable_Code_Point and its other format marks that draw nothing, less what is
        /// looked at above, and the letters and signs that are blank.</summary>
        private static bool DrawsNothing(int c) => c switch
        {
            0x00AD or 0x034F or 0x061C or 0x17B4 or 0x17B5 or 0xFEFF => true,
            0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0 => true, // Hangul's fillers and Braille's blank
            >= 0x180B and <= 0x180F => true,
            >= 0x200B and <= 0x200F => true,
            >= 0x202A and <= 0x202E => true,
            >= 0x2060 and <= 0x206F => true,
            >= 0xFE00 and <= 0xFE0F => true,
            >= 0xFFF0 and <= 0xFFFB => true,
            >= 0x13430 and <= 0x1343F => true, // how hieroglyphs are stacked
            >= 0x1BCA0 and <= 0x1BCA3 => true,
            0x1D159 => true, // a note with no head
            >= 0x1D173 and <= 0x1D17A => true,
            >= 0xE0000 and <= 0xE0FFF => true, // tags, and variation selectors with a byte each
            _ => false,
        };

        /// <summary>A mod's string may be a megabyte: the part that can matter.</summary>
        private static string Head(string s, int most) => s == null ? "" : s.Length > most * 4L ? s.Substring(0, most * 4) : s;
    }

    /// <summary>
    /// The one question box of the host. The rules (API-REQUIREMENTS 8.4):
    /// <list type="bullet">
    /// <item>a mod opens it only inside a handler the player caused (<see cref="ModPlayerHandler"/>), so none can take the input in
    /// the middle of a fight, and not from the <c>on_cancel</c> of the last one, so Cancel always gets out;</item>
    /// <item>one at a time, for all mods;</item>
    /// <item>it starts on Cancel, and neither the press that opened it nor the second one of a double click answers it;</item>
    /// <item>it goes without an answer when its mod stops, and whenever it is not on the screen;</item>
    /// <item>however it goes, the keys held then stay from the game until they are let go (<see cref="BlockHeldInput"/>).</item>
    /// </list>
    /// The host calls <see cref="Attach"/> when the game UI's root is there, <see cref="Tick"/> once a frame and
    /// <see cref="ModStopped"/> when a mod stops or reloads. A menu under it must not read its keys while <see cref="HasKeys"/>:
    /// <see cref="ModKeys.QuestionHasKeys"/> says the same to every gate of FFXU's (<see cref="FfxuKeys.ScreenInputFree()"/>).
    /// </summary>
    public sealed class ModUiConfirm
    {
        public const string LayerName = "mod-question-layer";
        /// <summary>Presses are not heard for this long: a list acts on the press, so the second of a double click lands here.</summary>
        internal const double DoubleClickSeconds = 0.35;
        private const float CardWidth = 520f, CardMinWidth = 320f, ButtonMinWidth = 96f;
        /// <summary>How far one press of Up or Down moves a text that does not fit: two lines or three.</summary>
        private const float ScrollStep = 48f;

        /// <summary>What the player pressed this frame.</summary>
        internal struct Keys { internal bool Left, Right, Toggle, Confirm, Cancel, Up, Down; }

        private readonly ModPlayerHandler _player;
        private readonly Action<string, DynValue, string> _call;

        /// <summary>Takes the player's input from the game, and gives it back.</summary>
        internal Action<bool> HoldInput;
        /// <summary>Keeps the keys that are down now from the game until they are let go.</summary>
        internal Action BlockHeldInput = GameInput.BlockHeldInput;
        internal Func<Keys> ReadKeys;
        internal Func<double> Clock = () => Time.realtimeSinceStartupAsDouble;
        /// <summary>EditMode tests: the host (there is no <see cref="GameHost.Instance"/>).</summary>
        internal GameHost HostForTest;

        private VisualElement _layer, _card;
        private ScrollView _scroll;
        private Label _from, _title, _text;
        private Button _cancel, _ok, _hover;
        private ModUiLook _look;

        private ModUiQuestion _question;
        private string _mod;
        private bool _onOk, _cancelling;
        private MenuRepeatDirections _scrollRepeat;
        private double _askedAt;
        private int _askedFrame = -1, _closedFrame = -1;
        private GameHost _held;

        /// <param name="call">Runs a handler of a mod's under the event budget (mod id, handler, its name for messages).</param>
        public ModUiConfirm(ModPlayerHandler player, Action<string, DynValue, string> call)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _call = call ?? throw new ArgumentNullException(nameof(call));
            HoldInput = HoldGame;
            ReadKeys = ReadDevices;
        }

        /// <summary>A question is on the screen.</summary>
        public bool Open { get; private set; }
        /// <summary>The keys are the box's: while it is open, and for the rest of the frame it closed in, whichever reads first.</summary>
        public bool HasKeys => Open || _closedFrame == ModKeys.Frame;

        // ---- asking ----------------------------------------------------------------------------------------------------------

        /// <summary><c>ffxu.ui.confirm(spec)</c>: true, or nil and why. A spec that is wrong raises an error.</summary>
        public DynValue Call(string modId, string modName, CallbackArguments a, ModUiSpecCheck check, ModUiUnknownFields unknown)
        {
            var spec = a.AsType(0, "confirm", DataType.Table).Table;
            if (!check.CheckQuestion(spec, unknown)) throw new ScriptRuntimeException(check.Error);
            string refused = Ask(modId, modName, new ModUiQuestion
            {
                Title = Words(spec, "title"), Text = Words(spec, "text"), Ok = Words(spec, "ok"), Cancel = Words(spec, "cancel"),
                Danger = spec.Get("danger").CastToBool(), OnOk = Handler(spec, "on_ok"), OnCancel = Handler(spec, "on_cancel"),
            });
            return refused == null ? DynValue.True : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused));
        }

        private static string Words(Table spec, string name) { var v = spec.Get(name); return v.IsNil() ? "" : v.ToPrintString(); }
        private static DynValue Handler(Table spec, string name) { var v = spec.Get(name); return v.IsNil() ? null : v; }

        /// <summary>Opens the box. Null when it did, else why not (then nothing changed).</summary>
        public string Ask(string modId, string modName, in ModUiQuestion question)
        {
            if (!_player.Inside(modId)) return "only after the player's own press: in a click, a change, a key or a menu row";
            if (_cancelling) return "the player just cancelled a question";
            if (Open) return "a question is already open";
            if (_layer?.panel == null) return "there is no screen to ask on yet";
            string title = TitleOf(question.Title);
            if (title.Length == 0) return "the question has no title";
            _question = question;
            _mod = modId;
            _askedAt = Clock();
            _askedFrame = ModKeys.Frame;
            _onOk = false;
            _hover = null;
            Open = true;
            ModKeys.SetQuestion(true);
            _from.text = "Mod: " + ModPlainText.OneLine(modName, ModHost.TitleLength);
            _title.text = title;
            _text.text = ModPlainText.Lines(question.Text, MostOf("text"));
            _text.style.display = _scroll.style.display = _text.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _scroll.scrollOffset = Vector2.zero;
            _scrollRepeat.Reset();
            _ok.text = Or(ModPlainText.OneLine(question.Ok, MostOf("ok")), "OK");
            _cancel.text = Or(ModPlainText.OneLine(question.Cancel, MostOf("cancel")), "Cancel");
            Place();
            Style();
            _layer.style.display = DisplayStyle.Flex;
            _ok.focusable = _cancel.focusable = true;
            HoldInput(true);
            // a text field the player was typing in lets go, or it would keep the box's keys
            _layer.panel.focusController?.focusedElement?.Blur();
            _cancel.Focus();
            return null;
        }

        /// <summary>A title as it is drawn; "" for one with nothing in it to read.</summary>
        internal static string TitleOf(string title) => Or(ModPlainText.OneLine(title, MostOf("title")), "");
        private static int MostOf(string field) => (int)ModUiSchema.Question.Named(field).Hi;
        private static string Or(string words, string none) => string.IsNullOrWhiteSpace(words) ? none : words;

        // ---- a frame ---------------------------------------------------------------------------------------------------------

        /// <summary>Once a frame, after the frame's input came in.</summary>
        /// <param name="hidden">Something is up that hides what mods draw (a movie, the map, a save screen). Not FFXU's Esc
        /// menu: its Mods page may be where the player was asked from.</param>
        public void Tick(bool hidden)
        {
            if (!Open) return;
            if (hidden || _layer.panel == null) { Close(); return; }
            if (!ReferenceEquals(_look, ModUiTheme.Current)) Style();
            KeepFocus();
            if (_askedFrame == ModKeys.Frame) return; // the press that opened it
            var keys = ReadKeys();
            if (keys.Up != keys.Down) Scroll(keys.Down ? ScrollStep : -ScrollStep);
            if (keys.Cancel) Answer(false);
            else if (keys.Left || keys.Right || keys.Toggle) Mark(!keys.Left && (keys.Right || !_onOk));
            else if (keys.Confirm) Answer(_onOk);
        }

        /// <summary>
        /// Something under the box may take the focus back while it is open: a click on a mod's window beside the password screen
        /// gives it to that screen's field, right after the handler that asked. With it there, Enter would send the password off,
        /// and the box would hear no key at all. The bug report's own box, which lies over this one, keeps it.
        /// </summary>
        private void KeepFocus()
        {
            var marked = _onOk ? _ok : _cancel;
            if (_layer.panel.focusController.focusedElement == marked) return;
            if (FfxuKeys.BugReportUpOverrideForTest != null ? FfxuKeys.BugReportUpOverrideForTest() : BugReports.Active) return;
            marked.Focus();
        }

        /// <summary>The keys of FFXU's menus, while nothing else has the keyboard (the bug report's box, another program).</summary>
        internal Keys ReadDevices()
        {
            if (!FfxuKeys.QuestionInput(Host, out var k, out var p)) { _scrollRepeat.Reset(); return default; }
            int pad = GameInput.FreshPadDirMask(p); // 1 up, 2 down, 4 left, 8 right
            // up and down repeat while they are held, as in FFXU's menus; the right stick scrolls too, as it does in the windows
            float stick = p != null ? p.rightStick.ReadValue().y : 0f;
            int held = GameInput.HeldPadDirMask(p) & 3 | (stick > 0.55f || k?.upArrowKey.isPressed == true ? 1 : 0)
                | (stick < -0.55f || k?.downArrowKey.isPressed == true ? 2 : 0);
            int fresh = pad & 3 | (k?.upArrowKey.wasPressedThisFrame == true ? 1 : 0) | (k?.downArrowKey.wasPressedThisFrame == true ? 2 : 0);
            int scroll = _scrollRepeat.StepMask(held, fresh, Clock());
            return new Keys
            {
                Up = (scroll & 1) != 0,
                Down = (scroll & 2) != 0,
                Left = (pad & 4) != 0 || k?.leftArrowKey.wasPressedThisFrame == true,
                Right = (pad & 8) != 0 || k?.rightArrowKey.wasPressedThisFrame == true,
                Toggle = k?.tabKey.wasPressedThisFrame == true,
                Confirm = p?.buttonSouth.wasPressedThisFrame == true || k != null && (k.enterKey.wasPressedThisFrame
                    || k.numpadEnterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame || k.cKey.wasPressedThisFrame),
                Cancel = p?.buttonEast.wasPressedThisFrame == true || PcMenuRouting.MouseBackPressed(Mouse.current) || k != null
                    && (k.escapeKey.wasPressedThisFrame || k.xKey.wasPressedThisFrame || k.backspaceKey.wasPressedThisFrame),
            };
        }

        private GameHost Host => HostForTest != null ? HostForTest : GameHost.Instance;

        internal void HoldGame(bool on)
        {
            if (_held != null) _held.Capture(this, false);
            _held = on ? Host : null;
            if (_held != null) _held.Capture(this, true);
        }

        /// <summary>Moves a text that does not fit. Never by more than is in view, so no line is passed over.</summary>
        private void Scroll(float by)
        {
            float view = _scroll.contentViewport.layout.height, over = _scroll.contentContainer.layout.height - view;
            if (!(over > 0f)) return; // it fits, or there is none (then the sizes are no numbers)
            by = Mathf.Clamp(by, -view, view);
            _scroll.scrollOffset = new Vector2(0f, Mathf.Clamp(_scroll.scrollOffset.y + by, 0f, over));
        }

        private void Mark(bool ok)
        {
            _onOk = ok;
            Style();
            (ok ? _ok : _cancel).Focus();
        }

        // ---- the end of it ---------------------------------------------------------------------------------------------------

        private void Answer(bool ok)
        {
            if (!Open) return;
            string mod = _mod;
            var fn = ok ? _question.OnOk : _question.OnCancel;
            Close(); // first: the handler may ask the next one, or stop its mod
            if (fn == null) return;
            _cancelling = !ok;
            try { using (_player.Enter(mod)) _call(mod, fn, ok ? "on_ok" : "on_cancel"); }
            finally { _cancelling = false; }
        }

        /// <summary>The mod stopped or is loaded again: its question goes, and none of its handlers is called.</summary>
        public void ModStopped(string modId)
        {
            if (Open && _mod == modId) Close();
        }

        private void Close()
        {
            Open = false;
            _closedFrame = ModKeys.Frame;
            ModKeys.SetQuestion(false); // and nobody else's for the rest of this frame
            _question = default;
            _mod = null;
            if (_layer.panel?.focusController?.focusedElement is VisualElement at && _layer.Contains(at)) at.Blur();
            _ok.focusable = _cancel.focusable = false;
            _layer.style.display = DisplayStyle.None;
            HoldInput(false);
            BlockHeldInput();
        }

        public void Dispose()
        {
            if (Open) Close();
            _layer?.RemoveFromHierarchy();
        }

        // ---- the box ----------------------------------------------------------------------------------------------------------

        /// <summary>Puts the box's layer on the game UI's root (again: when that was made anew).</summary>
        public void Attach(VisualElement root)
        {
            if (_layer == null) Build();
            if (_layer.parent == root) return;
            if (Open) Close();
            _layer.RemoveFromHierarchy();
            UiOrder.AddFront(root, _layer);
        }

        /// <summary>Right over the mods' windows on the Esc menu, or the menu itself, and so under the bug report.</summary>
        private void Place()
        {
            var root = _layer.parent;
            VisualElement menu = null, windows = null;
            for (int i = 0; i < root.childCount; i++)
            {
                if (root[i].name == UiOrder.PcOverlayLayerName) windows = root[i];
                else if (root[i].name == "pause-layer") menu = root[i];
            }
            UiOrder.PlaceAfter(_layer, windows ?? menu);
        }

        private void Build()
        {
            _layer = new VisualElement { name = LayerName, pickingMode = PickingMode.Position };
            var st = _layer.style;
            st.position = Position.Absolute;
            st.left = 0; st.top = 0; st.right = 0; st.bottom = 0;
            st.alignItems = Align.Center; st.justifyContent = Justify.Center;
            st.display = DisplayStyle.None;

            _card = new VisualElement { name = "mod-question-card", pickingMode = PickingMode.Position };
            var card = _card.style;
            card.maxWidth = CardWidth; card.minWidth = CardMinWidth;
            card.maxHeight = Length.Percent(92f);
            card.flexShrink = 1;
            _layer.Add(_card);

            _from = Words("mod-question-mod");
            _title = Words("mod-question-title");
            _title.style.marginTop = 2;
            _card.Add(_from);
            _card.Add(_title);
            // more lines than the screen has room for scroll: the buttons stay in view
            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-question-scroll", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            _scroll.style.flexShrink = 1;
            _scroll.style.minHeight = 0;
            _scroll.style.marginTop = 6;
            _text = Words("mod-question-text");
            _scroll.Add(_text);
            FfxuKeys.DisableFocusRecursive(_scroll);
            _card.Add(_scroll);

            var buttons = new VisualElement { name = "mod-question-buttons", pickingMode = PickingMode.Ignore };
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.flexShrink = 0;
            buttons.style.marginTop = 14;
            _card.Add(buttons);
            _cancel = Command(buttons, "mod-question-cancel", false);
            _ok = Command(buttons, "mod-question-ok", true);
            _ok.style.marginLeft = 10;

            _layer.RegisterCallback<PointerDownEvent>(Pressed, TrickleDown.TrickleDown);
            // nothing under the box hears the mouse
            _layer.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _layer.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            _layer.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            // Tick reads the keys and the pad; the panel's own navigation would press or move a second time
            _layer.RegisterCallback<NavigationSubmitEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationMoveEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
            _layer.RegisterCallback<KeyDownEvent>(FfxuKeys.StopNavigation, TrickleDown.TrickleDown);
        }

        private static Label Words(string name)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore, enableRichText = false };
            var st = l.style;
            st.whiteSpace = WhiteSpace.Normal;
            st.flexShrink = 0;
            st.marginLeft = 0; st.marginRight = 0; st.marginTop = 0; st.marginBottom = 0;
            ModUiTheme.Padding(l, 0f, 0f);
            return l;
        }

        private Button Command(VisualElement row, string name, bool ok)
        {
            var b = new Button { name = name, focusable = false, enableRichText = false };
            var st = b.style;
            st.marginLeft = 0; st.marginRight = 0; st.marginTop = 0; st.marginBottom = 0;
            st.minWidth = ButtonMinWidth;
            st.flexShrink = 1;
            b.clicked += () => Answer(ok);
            b.RegisterCallback<PointerEnterEvent>(_ => { _hover = b; Style(); });
            b.RegisterCallback<PointerLeaveEvent>(_ => { if (_hover == b) _hover = null; Style(); });
            row.Add(b);
            return b;
        }

        private void Pressed(PointerDownEvent e)
        {
            // the focus stays with the button that is marked, whatever is pressed
            _layer.panel?.focusController?.IgnoreEvent(e);
            if (Clock() - _askedAt < DoubleClickSeconds) { e.StopImmediatePropagation(); return; }
            if (e.target != _layer || e.button != 0) return;
            e.StopImmediatePropagation();
            Answer(false);
        }

        private void Style()
        {
            _look = ModUiTheme.Current;
            _layer.style.backgroundColor = _look[ModUiColor.Scrim];
            _card.style.backgroundColor = _look[ModUiColor.Window];
            ModUiTheme.Border(_card, 1f, _look[ModUiColor.Outline], _look.Corner);
            if (!_look.IsClassic)
            {
                _card.style.borderTopWidth = 3;
                _card.style.borderTopColor = _look[ModUiColor.Accent];
            }
            ModUiTheme.Padding(_card, 20f, 16f);
            ModUiTheme.StyleText(_from, _look, ModUiRole.Note);
            ModUiTheme.StyleText(_title, _look, ModUiRole.Heading);
            _title.style.fontSize = ModUiTheme.QuestionText;
            ModUiTheme.StyleText(_text, _look, ModUiRole.None);
            ModUiTheme.StyleButton(_cancel, _look, ModUiRole.None, StateOf(_cancel, !_onOk));
            ModUiTheme.StyleButton(_ok, _look, _question.Danger ? ModUiRole.Danger : ModUiRole.Primary, StateOf(_ok, _onOk));
        }

        private ModUiState StateOf(Button b, bool marked) => marked ? ModUiState.Focus : _hover == b ? ModUiState.Hover : ModUiState.Normal;
    }
}
