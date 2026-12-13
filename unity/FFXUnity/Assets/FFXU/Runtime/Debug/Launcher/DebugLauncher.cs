// FFXU (lane B44, debug-launcher): the debug launcher, a start menu of the debug features, on ~.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The debug launcher (the owner, 2026-12-05: "debug launcher menu (<c>~</c>). kind of like a start menu for debug
    /// features"): dev builds only (<see cref="BuildFlavor.IsDev"/>, as F12). <c>~</c> (the <c>`</c> key, DIK 0x29, which
    /// the game's default key table leaves unbound; <see cref="FfxuAction.DebugLauncher"/>, fixed and withheld from the game)
    /// opens and closes it; Escape, Backspace, pad B, the mouse's back button and the X at its top right close it too.
    /// <list type="bullet">
    /// <item>Its entries come from <see cref="LauncherEntries"/>: a name and one line each. Enter (Space, pad A, a click)
    /// opens one: the launcher closes and the entry's action runs on the next frame, so the press that chose it never
    /// reaches the feature it opened. An entry that can't open here says why under the list and the launcher stays.</item>
    /// <item>While it is open the player's keys, mouse and pads are its own (a capture, as the operations menu's): the
    /// game gets none of them, and the keys still held when it closes stay away from the game until they are let go.</item>
    /// <item>It doesn't open over another screen that holds the input (name entry, the Esc menu, the save screens, the
    /// room map, F12's panel, the operations menu).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(-1090)] // before GameHost polls the input; after the operations menu's double tap
    public sealed class DebugLauncher : MonoBehaviour
    {
        public static DebugLauncher? Instance { get; private set; }
        /// <summary>The launcher is open (or its closing keys are still held).</summary>
        public static bool Open => Instance != null && (Instance._open || Instance._captured);
        /// <summary>The <c>`</c>/<c>~</c> key's DirectInput scan code; the game's default table binds nothing to it.</summary>
        internal const int TildeScan = 0x29;
        private const double RepeatDelay = .4, RepeatEvery = .11;

        private bool _open, _captured, _built;
        private VisualElement? _layer;
        private VisualElement? _box; // lane B280: sized with the Interface scale (ScaledBox.FitCorner)
        private VisualElement? _rows;
        private ScrollView? _scroll;
        private int _shownCursor = -1;
        private Label? _status;
        private Button? _close;
        private readonly List<RowView> _views = new List<RowView>();
        private int _cursor, _version = -1;
        private double _repeatAt, _nextRefresh;
        private int _repeatDir;
        private Action? _pending;
        private string _said = "";
        private Func<bool>? _previousClaim, _claim;

        private sealed class RowView
        {
            internal VisualElement Element = null!;
            internal Label Mark = null!, Name = null!, Line = null!;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<DebugLauncher>() == null) host.gameObject.AddComponent<DebugLauncher>();
        }

        private void Awake()
        {
            Instance = this;
            LauncherBuiltIns.Register();
            _previousClaim = PcMenuRouting.EscapeClaimed;
            // F10 opens Settings over anything but a screen that claimed Escape: the launcher is one while it is open
            _claim = () => Open || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        /// <summary>Whether <c>~</c> may open the launcher: not while another screen owns the input. Pure, for the tests.</summary>
        internal static bool MayOpen(bool captured, bool nameEntry, bool claimed, bool pauseBlocking, bool mapActive, bool operations) =>
            !(captured || nameEntry || claimed || pauseBlocking || mapActive || operations);

        private void Update()
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game == null) return;
            if (BugReports.Active) return; // lane B183: the bug report box owns all input while open
            if (_pending is { } run && !_open)
            {
                _pending = null;
                try { run(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (host.Focused && FfxuKeys.Pressed(keys, FfxuAction.DebugLauncher))
            {
                if (_open) { Close(); return; }
                if (FfxuKeys.PressedFree(host, keys, FfxuAction.DebugLauncher)
                    && MayOpen(host.Captured, Ui.Instance?.NameEntry?.Open == true, PcMenuRouting.Claimed,
                        Ui.Instance?.Pause?.Blocking == true, RoomMap.MapView.Active, Operations.OperationsMenu.Open))
                { Show(host); return; }
            }
            if (_open) ReadOpen(keys, pad);
            else if (_captured)
            {
                // the closing keys are still held: keep them (and Escape's PC menu) from the game until they are let go
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher) || keys.enterKey.isPressed
                                             || keys.numpadEnterKey.isPressed || keys.spaceKey.isPressed || keys.backspaceKey.isPressed)
                    || pad != null && (pad.buttonEast.isPressed || pad.buttonSouth.isPressed)
                    || mouse != null && mouse.leftButton.isPressed;
                if (!held) { _captured = false; host.Capture(this, false); GameInput.BlockHeldInput(); }
            }
        }

        /// <summary>Opens the launcher (the key and the self-check).</summary>
        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui) return;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            if (!_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!); // over another panel opened since; nothing when already on top
            Ui.Show(_layer, true);
            // lane B280: the box follows the Interface scale
            if (_box != null) UI.ScaledBox.FitCorner(_box, 0.36f, 0.88f);
            _version = -1; _repeatDir = 0; _said = "";
            Present();
            Debug.Log("ffx launcher: opened");
        }

        /// <summary>Closes it; the input stays the launcher's until the closing keys (or the X's button) are let go.</summary>
        internal void Close()
        {
            if (!_open) return;
            _open = false;
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx launcher: closed");
        }

        /// <summary>The launcher is open (this instance; the tests have no <see cref="Instance"/>).</summary>
        internal bool IsOpen => _open;
        internal Button? CloseButton => _close;
        internal int Cursor => _cursor;
        internal string Said => _said;
        /// <summary>For the tests: the rows drawn, and their text.</summary>
        internal int RowCount => _views.Count;
        internal string RowName(int i) => (uint)i < (uint)_views.Count ? _views[i].Name.text : "";
        internal string RowLine(int i) => (uint)i < (uint)_views.Count ? _views[i].Line.text : "";

        /// <summary>Opens a built launcher without a game (the tests): no capture.</summary>
        internal void OpenForTest() { _open = true; if (_layer != null) Ui.Show(_layer, true); Present(); }

        /// <summary>Builds the launcher's tree under <paramref name="root"/> (the UI document's root; a bare element in the tests).</summary>
        internal bool Build(VisualElement? root)
        {
            if (root == null) return false;
            _layer = new VisualElement { name = "launcher-layer", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            if (Resources.Load<StyleSheet>("pc-menu") is { } style) _layer.styleSheets.Add(style);
            UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
            // the operations menu's shell, at the lower left like a start menu, so the world stays in view
            var box = _box = Ui.Panel(_layer, "debug-launcher");
            box.AddToClassList("pc-shell");
            box.pickingMode = PickingMode.Position;
            var s = box.style;
            s.left = Length.Percent(2.5f); s.right = StyleKeyword.Auto; s.top = StyleKeyword.Auto; s.bottom = Length.Percent(6);
            s.width = Length.Percent(36); s.minWidth = 420; s.maxHeight = Length.Percent(88);
            var content = new VisualElement { pickingMode = PickingMode.Ignore };
            content.AddToClassList("pc-content");
            content.style.flexBasis = StyleKeyword.Auto;
            content.style.flexShrink = 1;
            box.Add(content);
            Ui.Label(content, "pc-heading", "Debug");
            _close = new Button(Close) { name = "launcher-close", text = "×", focusable = false };
            _close.AddToClassList("ops-close");
            _close.tooltip = "Close (~ or Esc)";
            box.Add(_close);
            // the rows scroll when the window is short (they never squash: each keeps its height), the cursor kept in view
            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "launcher-scroll" };
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.style.flexShrink = 1; _scroll.style.minHeight = 0;
            FfxuKeys.DisableFocusRecursive(_scroll);
            content.Add(_scroll);
            _rows = new VisualElement { name = "launcher-rows", pickingMode = PickingMode.Ignore };
            _scroll.Add(_rows);
            _status = Ui.Label(content, "ui-copy");
            _status.style.flexShrink = 0;
            _status.style.color = (Color)new Color32(0xac, 0xe0, 0xd4, 255);
            var help = Ui.Label(box, "pc-help", "[↑↓] Select    [Enter] Open\n[~] or [Esc] Close");
            help.style.whiteSpace = WhiteSpace.Normal;
            Ui.Show(_layer, false);
            _built = true;
            return true;
        }

        private void ReadOpen(Keyboard? keys, Gamepad? pad)
        {
            bool close = keys != null && (keys.escapeKey.wasPressedThisFrame || keys.backspaceKey.wasPressedThisFrame)
                || pad != null && (pad.buttonEast.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame)
                || PcMenuRouting.MouseBack;
            if (close) { Close(); return; }
            int rows = LauncherEntries.Entries.Count;
            double now = Time.realtimeSinceStartupAsDouble;
            if (rows > 0)
            {
                bool up = keys != null && (keys.upArrowKey.isPressed || keys.wKey.isPressed) || pad != null && (pad.dpad.up.isPressed || pad.leftStick.ReadValue().y > .6f);
                bool down = keys != null && (keys.downArrowKey.isPressed || keys.sKey.isPressed) || pad != null && (pad.dpad.down.isPressed || pad.leftStick.ReadValue().y < -.6f);
                int dir = up ? 1 : down ? 2 : 0;
                bool fire = false;
                if (dir != _repeatDir) { _repeatDir = dir; _repeatAt = now + RepeatDelay; fire = dir != 0; }
                else if (dir != 0 && now >= _repeatAt) { _repeatAt = now + RepeatEvery; fire = true; }
                if (fire) { _cursor = dir == 1 ? (_cursor - 1 + rows) % rows : (_cursor + 1) % rows; Present(); }
                bool choose = keys != null && (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame)
                    || pad != null && pad.buttonSouth.wasPressedThisFrame;
                if (choose) { Choose(_cursor); return; }
            }
            if (_version != LauncherEntries.Version || now >= _nextRefresh) Present();
        }

        /// <summary>
        /// Opens entry <paramref name="row"/> (Enter, a click and the self-check): the launcher closes and the entry runs on
        /// the next frame. An entry whose check says it can't open here leaves the launcher open with the reason.
        /// </summary>
        internal void Choose(int row)
        {
            var entries = LauncherEntries.Entries;
            if ((uint)row >= (uint)entries.Count) return;
            _cursor = row;
            var entry = entries[row];
            string? refused;
            try { refused = entry.CanOpen?.Invoke(); }
            catch (Exception e) { refused = e.Message; Debug.LogException(e); }
            if (!string.IsNullOrEmpty(refused))
            {
                _said = entry.Name + ": " + refused;
                Debug.Log("ffx launcher: " + _said);
                Present();
                return;
            }
            if (entry.StaysOpen)
            {
                // a toggle (the FPS HUD, F9's frame times): it runs now and the launcher shows its new state
                try { entry.Open(); }
                catch (Exception e) { _said = entry.Name + ": " + e.Message; Debug.LogException(e); }
                Present();
                return;
            }
            Debug.Log($"ffx launcher: open {entry.Id}");
            _pending = entry.Open;
            Close();
        }

        /// <summary>Chooses the entry with <paramref name="id"/> (the self-check); false when there is none.</summary>
        internal bool Choose(string id)
        {
            var entries = LauncherEntries.Entries;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Id == id) { Choose(i); return true; }
            return false;
        }

        private void Present()
        {
            if (!_open || _rows == null) return;
            _nextRefresh = Time.realtimeSinceStartupAsDouble + .25;
            var entries = LauncherEntries.Entries;
            _version = LauncherEntries.Version;
            if (_cursor >= entries.Count) _cursor = Math.Max(0, entries.Count - 1);
            while (_views.Count < entries.Count) _views.Add(NewRow(_views.Count));
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                bool shown = i < entries.Count;
                Ui.Show(v.Element, shown);
                if (!shown) continue;
                Ui.Text(v.Name, LauncherEntries.Line(entries[i]));
                Ui.Text(v.Line, entries[i].Description);
                Ui.Text(v.Mark, i == _cursor ? "▸" : "");
                v.Element.EnableInClassList("ui-row-selected", i == _cursor);
            }
            if (_scroll?.panel != null && _cursor != _shownCursor && _cursor < entries.Count)
            {
                _shownCursor = _cursor;
                _scroll.ScrollTo(_views[_cursor].Element);
            }
            if (_status != null)
            {
                Ui.Text(_status, _said);
                Ui.Show(_status, _said.Length > 0);
            }
        }

        private RowView NewRow(int index)
        {
            var v = new RowView { Element = new VisualElement { name = "launcher-row-" + index } };
            v.Element.AddToClassList("ui-row");
            v.Element.style.paddingTop = 5; v.Element.style.paddingBottom = 5;
            _rows!.Add(v.Element);
            v.Mark = Ui.Label(v.Element, "ui-cursor");
            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.style.flexGrow = 1; text.style.flexShrink = 1; text.style.minWidth = 0;
            v.Element.Add(text);
            v.Name = Ui.Label(text, "ui-copy");
            v.Name.style.marginTop = 0; v.Name.style.marginBottom = 0;
            v.Line = Ui.Label(text, "ui-copy");
            v.Line.style.fontSize = 15; v.Line.style.marginTop = 1; v.Line.style.marginBottom = 0;
            v.Line.style.color = (Color)new Color32(0xac, 0xe0, 0xd4, 255);
            // a click opens the row; the pointer moving over a row moves the cursor there
            v.Element.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerType != UnityEngine.UIElements.PointerType.mouse || _cursor == index) return;
                _cursor = index;
                Present();
            });
            v.Element.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                Choose(index);
            });
            return v;
        }
    }
}
