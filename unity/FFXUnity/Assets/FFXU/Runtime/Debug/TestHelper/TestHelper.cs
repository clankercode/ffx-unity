// FFXU (lane B44, debug-launcher): the test helper window, opened from the debug launcher.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The test helper (the owner, 2026-12-05: "a UI window with tabs for a bunch of different tests"): dev builds, opened
    /// from the debug launcher (<c>~</c>). Tabs along the top (<see cref="TestHelperTabs"/>, one call each), the chosen
    /// tab's rows below, and a log of what the helper is doing: a step that doesn't complete in its time is a red line
    /// (and an error in the player log).
    /// <list type="bullet">
    /// <item>While it is open and idle it holds the player's input as the launcher does: ←→ (Tab) change the tab, ↑↓ pick
    /// a row, Enter (Space, pad A, a click) chooses it, Esc, Backspace, <c>~</c>, pad B or the X close it.</item>
    /// <item>A chosen row may start a job (<see cref="Run"/>, one at a time). While a job runs the helper lets go of the
    /// input (the game and its views must run as they would for the player: the cloister skip confirms dialogs only when
    /// no screen holds the input) and Escape cancels the job. The window stays up, showing the job's lines.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(-1080)] // before GameHost polls the input
    public sealed class TestHelper : MonoBehaviour
    {
        public enum Level { Info, Ok, Error }

        public static TestHelper? Instance { get; private set; }
        /// <summary>The helper's window is open (or its closing keys are still held).</summary>
        public static bool Open => Instance != null && (Instance._open || Instance._captured);
        private const int MaxLog = 7;
        private const double RepeatDelay = .4, RepeatEvery = .11;
        private static readonly Color InfoColour = new Color32(0xac, 0xe0, 0xd4, 255), OkColour = new Color32(0x9c, 0xe6, 0x8f, 255),
            ErrorColour = new Color32(0xff, 0x6b, 0x5e, 255);

        private bool _open, _captured, _built;
        private VisualElement? _layer, _tabs, _rows, _log;
        private VisualElement? _box; // lane B280: sized with the Interface scale (ScaledBox.FitCorner)
        private ScrollView? _scroll;
        private int _shownCursor = -1;
        private Label? _info, _help;
        private Button? _close;
        private readonly List<Label> _tabLabels = new List<Label>();
        private readonly List<(VisualElement Element, Label Mark, Label Text, Label Value)> _rowViews = new List<(VisualElement, Label, Label, Label)>();
        private readonly List<TestRow> _current = new List<TestRow>();
        private readonly List<(string Text, Level Level)> _lines = new List<(string, Level)>();
        private readonly List<Label> _logLabels = new List<Label>();
        private int _tab, _cursor, _tabsVersion = -1, _repeatDir;
        private double _repeatAt, _nextRefresh;
        private Coroutine? _job;
        private string _jobName = "";
        private bool _cancel;
        private Func<bool>? _previousClaim, _claim;

        /// <summary>A job is running.</summary>
        public bool Busy => _job != null;
        /// <summary>The job was asked to stop (Escape, or the self-check); a job checks it between steps.</summary>
        public bool CancelRequested => _cancel;
        /// <summary>For the self-check and the tests.</summary>
        internal int TabIndex => _tab;
        internal int Cursor => _cursor;
        internal bool IsOpen => _open;
        internal Button? CloseButton => _close;
        internal IReadOnlyList<(string Text, Level Level)> Lines => _lines;
        internal IReadOnlyList<TestRow> CurrentRows => _current;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<TestHelper>() == null) host.gameObject.AddComponent<TestHelper>();
        }

        private void Awake()
        {
            Instance = this;
            TestHelperTabs.Add(new CloisterTab());
            LauncherEntries.Add("test-helper", "Test helper", "Tabs of test shortcuts: warp to a cloister and skip it, and more to come.",
                () => { if (GameHost.Instance is { } host) Show(host); });
            _previousClaim = PcMenuRouting.EscapeClaimed;
            // Escape is the helper's while it is open (it closes it) and while a job runs (it cancels the job)
            _claim = () => Open || Busy || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        // ---- the log ----------------------------------------------------------------------------------------------------

        /// <summary>A line in the helper's log (and the player log): <see cref="Level.Error"/> is red and an error.</summary>
        public static void Say(string text, Level level = Level.Info)
        {
            string line = "ffx test helper: " + text;
            if (level == Level.Error) Debug.LogError(line);
            else Debug.Log(line);
            if (Instance is not { } helper) return;
            helper._lines.Add((text, level));
            while (helper._lines.Count > MaxLog) helper._lines.RemoveAt(0);
            helper.PresentLog();
        }

        // ---- jobs -------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Starts <paramref name="job"/> unless one is running (then says so and returns false). The helper lets go of the
        /// input while it runs; Escape (or <see cref="Cancel"/>) asks it to stop.
        /// </summary>
        public bool Run(string name, IEnumerator job)
        {
            if (_job != null) { Say($"{_jobName} is still running: wait for it or press Esc to stop it.", Level.Error); return false; }
            _jobName = name;
            _cancel = false;
            ReleaseInput();
            _job = StartCoroutine(Wrap(job));
            Present();
            return true;
        }

        public void Cancel() { if (_job != null) _cancel = true; }

        private IEnumerator Wrap(IEnumerator job)
        {
            // a job's exceptions end it with a red line, never with the helper stuck busy
            while (true)
            {
                object? current;
                try
                {
                    if (!job.MoveNext()) break;
                    current = job.Current;
                }
                catch (Exception e)
                {
                    Say($"{_jobName} failed: {e.Message}", Level.Error);
                    Debug.LogException(e);
                    break;
                }
                yield return current;
            }
            _job = null;
            _cancel = false;
            if (_open && GameHost.Instance is { } host && !_captured) { _captured = true; host.Capture(this, true); }
            Present();
        }

        // ---- open and close ---------------------------------------------------------------------------------------------

        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui) return;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            if (_job == null && !_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!); // over another panel opened since; nothing when already on top
            Ui.Show(_layer, true);
            // lane B280: the box follows the Interface scale
            if (_box != null) UI.ScaledBox.FitCorner(_box, 0.44f, 0.88f);
            _tabsVersion = -1; _repeatDir = 0;
            Present();
            PresentLog();
            Debug.Log("ffx test helper: opened");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx test helper: closed");
        }

        private void ReleaseInput()
        {
            if (!_captured) return;
            _captured = false;
            GameHost.Instance?.Capture(this, false);
            GameInput.BlockHeldInput();
        }

        /// <summary>Opens a built helper without a game (the tests).</summary>
        internal void OpenForTest() { _open = true; if (_layer != null) Ui.Show(_layer, true); Present(); }

        // ---- the frame --------------------------------------------------------------------------------------------------

        private void Update()
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game == null) return;
            if (BugReports.Active) return; // lane B183: the bug report box owns all input while open
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (_job != null)
            {
                // the game has the input; Escape stops the job (the cloister view reads its own Escape for a skip too)
                if (host.Focused && keys != null && keys.escapeKey.wasPressedThisFrame && !_cancel)
                {
                    _cancel = true;
                    Say($"Stopping {_jobName}…");
                }
            }
            else if (_open) ReadOpen(host, keys, pad);
            else if (_captured)
            {
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || keys.backspaceKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher)
                                             || keys.enterKey.isPressed || keys.numpadEnterKey.isPressed || keys.spaceKey.isPressed)
                    || pad != null && (pad.buttonEast.isPressed || pad.buttonSouth.isPressed)
                    || mouse != null && mouse.leftButton.isPressed;
                if (!held) ReleaseInput();
            }
            if (_open && Time.realtimeSinceStartupAsDouble >= _nextRefresh) Present();
        }

        private void ReadOpen(GameHost host, Keyboard? keys, Gamepad? pad)
        {
            bool close = keys != null && (keys.escapeKey.wasPressedThisFrame || keys.backspaceKey.wasPressedThisFrame)
                || FfxuKeys.Pressed(keys, FfxuAction.DebugLauncher)
                || pad != null && (pad.buttonEast.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame)
                || PcMenuRouting.MouseBack;
            if (close) { Close(); return; }
            var tabs = TestHelperTabs.Tabs;
            if (tabs.Count == 0) return;
            bool tabKey = keys != null && keys.tabKey.wasPressedThisFrame;
            bool up = keys != null && (keys.upArrowKey.isPressed || keys.wKey.isPressed) || pad != null && (pad.dpad.up.isPressed || pad.leftStick.ReadValue().y > .6f);
            bool down = keys != null && (keys.downArrowKey.isPressed || keys.sKey.isPressed) || pad != null && (pad.dpad.down.isPressed || pad.leftStick.ReadValue().y < -.6f);
            bool left = keys != null && (keys.leftArrowKey.isPressed || keys.aKey.isPressed) || pad != null && (pad.dpad.left.isPressed || pad.leftShoulder.isPressed);
            bool right = keys != null && (keys.rightArrowKey.isPressed || keys.dKey.isPressed) || pad != null && (pad.dpad.right.isPressed || pad.rightShoulder.isPressed);
            int dir = up ? 1 : down ? 2 : left ? 3 : right ? 4 : 0;
            double now = Time.realtimeSinceStartupAsDouble;
            bool fire = false;
            if (dir != _repeatDir) { _repeatDir = dir; _repeatAt = now + RepeatDelay; fire = dir != 0; }
            else if (dir != 0 && now >= _repeatAt) { _repeatAt = now + RepeatEvery; fire = true; }
            if (tabKey) SelectTab(_tab + 1);
            else if (fire)
                switch (dir)
                {
                    case 1: MoveCursor(-1); break;
                    case 2: MoveCursor(1); break;
                    case 3: SelectTab(_tab - 1); break;
                    case 4: SelectTab(_tab + 1); break;
                }
            bool choose = keys != null && (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame)
                || pad != null && pad.buttonSouth.wasPressedThisFrame;
            if (choose) ChooseRow(_cursor);
        }

        /// <summary>Shows tab <paramref name="index"/> (wrapping).</summary>
        internal void SelectTab(int index)
        {
            int n = TestHelperTabs.Tabs.Count;
            if (n == 0) return;
            _tab = ((index % n) + n) % n;
            _cursor = -1;
            Present();
        }

        /// <summary>Shows the tab titled <paramref name="title"/> (the self-check); false when there is none.</summary>
        internal bool SelectTab(string title)
        {
            var tabs = TestHelperTabs.Tabs;
            for (int i = 0; i < tabs.Count; i++)
                if (tabs[i].Title == title) { SelectTab(i); return true; }
            return false;
        }

        private void MoveCursor(int delta)
        {
            int n = _current.Count;
            if (n == 0) return;
            int at = _cursor;
            for (int i = 0; i < n; i++)
            {
                at = ((at + delta) % n + n) % n;
                if (!_current[at].Header) { _cursor = at; break; }
            }
            Present();
        }

        /// <summary>Chooses row <paramref name="row"/> of the shown tab (Enter, a click and the self-check).</summary>
        internal void ChooseRow(int row)
        {
            if ((uint)row >= (uint)_current.Count) return;
            _cursor = row;
            var r = _current[row];
            if (r.Header) return;
            if (r.Greyed || r.Choose == null) { Present(); return; }
            if (_job != null) { Say($"{_jobName} is still running: wait for it or press Esc to stop it.", Level.Error); return; }
            try { r.Choose(); }
            catch (Exception e) { Say($"{r.Text}: {e.Message}", Level.Error); Debug.LogException(e); }
            Present();
        }

        /// <summary>Chooses the shown tab's row whose text starts with <paramref name="text"/> (the self-check).</summary>
        internal bool ChooseRow(string text)
        {
            Present(true);
            for (int i = 0; i < _current.Count; i++)
                if (!_current[i].Header && _current[i].Text.StartsWith(text, StringComparison.Ordinal)) { ChooseRow(i); return true; }
            return false;
        }

        // ---- drawing ----------------------------------------------------------------------------------------------------

        internal bool Build(VisualElement? root)
        {
            if (root == null) return false;
            _layer = new VisualElement { name = "test-helper-layer", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            if (Resources.Load<StyleSheet>("pc-menu") is { } style) _layer.styleSheets.Add(style);
            UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
            var box = _box = Ui.Panel(_layer, "test-helper");
            box.AddToClassList("pc-shell");
            box.pickingMode = PickingMode.Position;
            var s = box.style;
            // at the left, so the cloister and the player stay in view on the right while a job runs
            s.left = Length.Percent(2.5f); s.right = StyleKeyword.Auto; s.top = Length.Percent(6); s.bottom = StyleKeyword.Auto;
            s.width = Length.Percent(44); s.minWidth = 520; s.maxHeight = Length.Percent(88);
            var content = new VisualElement { pickingMode = PickingMode.Ignore };
            content.AddToClassList("pc-content");
            content.style.flexBasis = StyleKeyword.Auto;
            content.style.flexShrink = 1;
            box.Add(content);
            Ui.Label(content, "pc-heading", "Test helper");
            _close = new Button(Close) { name = "test-helper-close", text = "×", focusable = false };
            _close.AddToClassList("ops-close");
            _close.tooltip = "Close (Esc)";
            box.Add(_close);
            _tabs = new VisualElement { name = "test-helper-tabs", pickingMode = PickingMode.Ignore };
            _tabs.style.flexDirection = FlexDirection.Row;
            _tabs.style.marginBottom = 10;
            _tabs.style.borderBottomWidth = 1;
            _tabs.style.borderBottomColor = (Color)new Color32(0x4c, 0x77, 0x7a, 255);
            _tabs.style.flexShrink = 0;
            content.Add(_tabs);
            // the rows scroll when the window is short (none squashes), the cursor kept in view; info and log stay below
            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "test-helper-scroll" };
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.style.flexShrink = 1; _scroll.style.minHeight = 0;
            FfxuKeys.DisableFocusRecursive(_scroll);
            content.Add(_scroll);
            _rows = new VisualElement { name = "test-helper-rows", pickingMode = PickingMode.Ignore };
            _scroll.Add(_rows);
            _info = Ui.Label(content, "ui-copy");
            _info.style.fontSize = 15;
            _info.style.color = InfoColour;
            _info.style.marginTop = 8;
            _info.style.flexShrink = 0;
            _info.style.whiteSpace = WhiteSpace.Normal;
            _log = new VisualElement { name = "test-helper-log", pickingMode = PickingMode.Ignore };
            _log.style.marginTop = 6;
            _log.style.borderTopWidth = 1;
            _log.style.borderTopColor = (Color)new Color32(0x34, 0x59, 0x60, 255);
            _log.style.paddingTop = 4;
            _log.style.flexShrink = 0;
            content.Add(_log);
            _help = Ui.Label(box, "pc-help", "");
            _help.style.whiteSpace = WhiteSpace.Normal;
            Ui.Show(_layer, false);
            _built = true;
            return true;
        }

        private void Present(bool force = false)
        {
            if ((!_open && !force) || _rows == null || _tabs == null) return;
            _nextRefresh = Time.realtimeSinceStartupAsDouble + .25;
            var tabs = TestHelperTabs.Tabs;
            if (_tabsVersion != TestHelperTabs.Version)
            {
                _tabsVersion = TestHelperTabs.Version;
                while (_tabLabels.Count < tabs.Count)
                {
                    int index = _tabLabels.Count;
                    var label = Ui.Label(_tabs, "ui-copy");
                    label.pickingMode = PickingMode.Position;
                    label.style.paddingLeft = 14; label.style.paddingRight = 14; label.style.paddingTop = 6; label.style.paddingBottom = 6;
                    label.style.marginTop = 0; label.style.marginBottom = 0; label.style.marginRight = 4;
                    label.style.borderTopLeftRadius = 4; label.style.borderTopRightRadius = 4;
                    label.RegisterCallback<ClickEvent>(e => { if (e.button == 0 && _job == null) { e.StopPropagation(); SelectTab(index); } });
                    _tabLabels.Add(label);
                }
            }
            if (_tab >= tabs.Count) _tab = 0;
            for (int i = 0; i < _tabLabels.Count; i++)
            {
                var label = _tabLabels[i];
                bool shown = i < tabs.Count;
                Ui.Show(label, shown);
                if (!shown) continue;
                Ui.Text(label, tabs[i].Title);
                bool on = i == _tab;
                label.style.backgroundColor = on ? (Color)new Color32(0x27, 0x53, 0x5b, 255) : Color.clear;
                label.style.color = on ? (Color)new Color32(0xff, 0xe1, 0xaa, 255) : InfoColour;
                label.style.borderBottomWidth = on ? 2 : 0;
                label.style.borderBottomColor = (Color)new Color32(0xf3, 0xc7, 0x87, 255);
            }
            _current.Clear();
            string info = "";
            if (tabs.Count > 0)
            {
                try { tabs[_tab].Rows(_current); info = tabs[_tab].Info; }
                catch (Exception e) { _current.Clear(); info = "This tab failed: " + e.Message; Debug.LogException(e); }
            }
            if (_cursor < 0 || _cursor >= _current.Count || _current[_cursor].Header)
            {
                _cursor = -1;
                for (int i = 0; i < _current.Count; i++) if (!_current[i].Header) { _cursor = i; break; }
            }
            while (_rowViews.Count < _current.Count) _rowViews.Add(NewRow(_rowViews.Count));
            for (int i = 0; i < _rowViews.Count; i++)
            {
                var v = _rowViews[i];
                bool shown = i < _current.Count;
                Ui.Show(v.Element, shown);
                if (!shown) continue;
                var r = _current[i];
                Ui.Text(v.Text, r.Text ?? "");
                Ui.Text(v.Value, r.Value ?? "");
                Ui.Text(v.Mark, i == _cursor && _job == null ? "▸" : "");
                v.Element.EnableInClassList("ui-row", !r.Header);
                v.Element.EnableInClassList("ui-row-selected", i == _cursor && !r.Header);
                v.Element.EnableInClassList("ui-row-disabled", r.Greyed || _job != null && !r.Header);
                v.Text.style.color = r.Header ? (Color)new Color32(0xb1, 0xdc, 0xcc, 255) : StyleKeyword.Null;
                v.Text.style.unityFontStyleAndWeight = r.Header ? FontStyle.Bold : StyleKeyword.Null;
                v.Element.style.marginTop = r.Header && i > 0 ? 10 : 0;
            }
            if (_scroll?.panel != null && _cursor >= 0 && _cursor != _shownCursor && _cursor < _current.Count)
            {
                _shownCursor = _cursor;
                _scroll.ScrollTo(_rowViews[_cursor].Item1);
            }
            if (_info != null) { Ui.Text(_info, info); Ui.Show(_info, info.Length > 0); }
            if (_help != null)
                Ui.Text(_help, _job != null ? $"Running: {_jobName}.    [Esc] Stop it"
                    : "[←→] Tab    [↑↓] Select    [Enter] Run\n[Esc] or [~] Close");
        }

        private (VisualElement, Label, Label, Label) NewRow(int index)
        {
            var e = new VisualElement { name = "test-helper-row-" + index };
            e.style.flexDirection = FlexDirection.Row;
            e.style.alignItems = Align.Center;
            e.style.flexShrink = 0; // a heading row has no ui-row class (its flex-shrink 0) and must not squash either
            e.style.minHeight = 30;
            _rows!.Add(e);
            var mark = Ui.Label(e, "ui-cursor");
            var text = Ui.Label(e, "ui-copy");
            text.style.flexGrow = 1; text.style.marginTop = 2; text.style.marginBottom = 2;
            var value = Ui.Label(e, "ui-copy");
            value.style.marginTop = 2; value.style.marginBottom = 2; value.style.marginLeft = 12;
            value.style.color = InfoColour;
            e.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if (ev.pointerType != UnityEngine.UIElements.PointerType.mouse || _cursor == index || _job != null) return;
                if (index < _current.Count && !_current[index].Header) { _cursor = index; Present(); }
            });
            e.RegisterCallback<ClickEvent>(ev => { if (ev.button == 0) { ev.StopPropagation(); ChooseRow(index); } });
            return (e, mark, text, value);
        }

        private void PresentLog()
        {
            if (_log == null) return;
            while (_logLabels.Count < MaxLog)
            {
                var label = Ui.Label(_log, "ui-copy");
                label.style.fontSize = 15; label.style.marginTop = 1; label.style.marginBottom = 1;
                _logLabels.Add(label);
            }
            for (int i = 0; i < _logLabels.Count; i++)
            {
                bool shown = i < _lines.Count;
                Ui.Show(_logLabels[i], shown);
                if (!shown) continue;
                var (text, level) = _lines[i];
                Ui.Text(_logLabels[i], text);
                _logLabels[i].style.color = level switch { Level.Error => ErrorColour, Level.Ok => OkColour, _ => InfoColour };
            }
            Ui.Show(_log, _lines.Count > 0);
        }
    }
}
