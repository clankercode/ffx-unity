// FFXU (lane B26, ops-cameras): the operations menu, opened and closed with a double tap of the backslash key.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Operations
{
    /// <summary>
    /// The operations menu (the owner, 2026-12-05: "debug menu for operations: toggle with double <c>\</c> tap"): in every
    /// build, the home of operations (the camera mode, the game speed, pause and step, saves, overlays), apart from F12's
    /// view of the game's state. Two taps of <c>\</c> within <see cref="DoubleTap.DefaultWindow"/> open it and two more
    /// close it; Escape (or pad B), the mouse's back button and the X at the panel's top right close it too.
    /// <list type="bullet">
    /// <item>One tap still reaches the game. Only the press that completes a double tap is kept from it, until released.
    /// The game's default key table binds nothing to <c>\</c> (DIK 0x2b; <c>ffxKeyBinding</c> at 0x00c8a538 binds DIK 1,
    /// 14, 16, 28, 30-32, 44-49, 59-63 and 199-209), so the first tap does nothing in the game unless the player bound
    /// <c>\</c> to an action in Settings › Controls, and then that action still works.</item>
    /// <item>While it is open the player's keys, mouse and pads are the menu's (a capture, as F12's panel): the game sees
    /// none of them, the arrows and Enter included, and the keys still held when it closes stay away from the game until
    /// they are let go. The cursor shows while it is open (it holds the input: <see cref="CursorPolicy"/>).</item>
    /// <item>It does not hold the game: its Pause row does.</item>
    /// </list>
    /// Rows come from <see cref="OperationRows"/>.
    /// </summary>
    [DefaultExecutionOrder(-1100)] // before GameHost polls the input, so the completing press is withheld that frame
    public sealed class OperationsMenu : MonoBehaviour
    {
        public static OperationsMenu? Instance { get; private set; }
        /// <summary>The menu is open (or its closing keys are still held).</summary>
        public static bool Open => Instance != null && Instance._open;
        internal const int BackslashScan = 0x2b;
        /// <summary>For the tests: <c>\</c> is not one of FFXU's own keys (so one tap reaches the game), and it is DIK 0x2b.</summary>
        internal static bool BackslashGoesToTheGame => !GameInput.OwnKey(Key.Backslash) && ScanCode.Of(Key.Backslash) == BackslashScan;
        private const double RepeatDelay = .4, RepeatEvery = .11;

        private readonly DoubleTap _tap = new DoubleTap();
        private bool _open, _captured, _built;
        private VisualElement? _layer;
        private VisualElement? _box; // lane B280: sized with the Interface scale (ScaledBox.FitCorner)
        private MenuList? _list;
        private Label? _status, _help;
        private Button? _close;
        private ScrollView? _scroll;
        private int _cursor, _version = -1, _saidSeq = -1, _shownCursor = -1;
        private double _nextRefresh, _repeatAt;
        private int _repeatDir;
        private readonly List<string> _names = new List<string>(), _values = new List<string>();
        private Action<int, bool>? _local;
        private Func<bool>? _previousClaim, _claim;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            // the camera modes first: their row leads the menu
            if (host.GetComponent<Cameras.CameraModes>() == null) host.gameObject.AddComponent<Cameras.CameraModes>();
            if (host.GetComponent<OperationsMenu>() == null) host.gameObject.AddComponent<OperationsMenu>();
        }

        private void Awake()
        {
            Instance = this;
            _local = (row, confirm) => { _cursor = row; if (confirm) Change(row, 1); else Present(); };
            BuiltInRows.Register();
            // lane B44: the operations menu in the debug launcher (~)
            DebugTools.LauncherEntries.Add("operations", "Operations menu (\\ \\)", "Camera modes, game speed, pause and step, save and load.",
                () => { if (GameHost.Instance is { } host) Show(host); });
            _previousClaim = PcMenuRouting.EscapeClaimed;
            // F10 opens Settings over anything but a screen that claimed Escape: this menu is one while it is open
            _claim = () => Open || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
            BuiltInRows.Forget();
        }

        /// <summary>
        /// Whether a press of <c>\</c> counts towards the double tap. Always while this menu is open or still holds the
        /// input (<paramref name="mine"/>: it closes on the double tap); otherwise not while another screen owns the input:
        /// another captor holds the host, name entry is open, a screen claimed Escape, the Esc menu blocks, or the room
        /// map is up. Pure, for the tests.
        /// </summary>
        internal static bool TapCounts(bool mine, bool captured, bool nameEntry, bool claimed, bool pauseBlocking, bool mapActive) =>
            mine || !(captured || nameEntry || claimed || pauseBlocking || mapActive);

        private void Update()
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game == null) return;
            if (BugReports.Active) return; // lane B183: the bug report box owns all input while open
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            // a focus flap (a window manager handing the focus away) forgets a half tap; an open menu stays open
            if (!host.Focused) _tap.Reset();
            else if (FfxuKeys.Pressed(keys, FfxuAction.OperationsMenu))
            {
                // another screen owns the input (name entry, the Esc menu, the save screens, the room map, a captor): its
                // \ is its own (a \ typed into a name still types), so no tap counts and the menu does not open over it
                if (!TapCounts(_open || _captured, host.Captured, Ui.Instance?.NameEntry?.Open == true, PcMenuRouting.Claimed,
                    Ui.Instance?.Pause?.Blocking == true, RoomMap.MapView.Active)
                    || (!(_open || _captured) && !FfxuKeys.PressedFree(host, keys, FfxuAction.OperationsMenu))) _tap.Reset();
                else if (_tap.Press(Time.realtimeSinceStartupAsDouble))
                {
                    // the press that makes the double tap is the menu's; the first one went to the game as a single tap would
                    GameInput.WithholdUntilReleased(BackslashScan);
                    if (_open) Close(host);
                    else Show(host);
                    return;
                }
            }
            if (_open) ReadOpen(host, keys, pad);
            else if (_captured)
            {
                // the closing keys are still held: keep them (and Escape's PC menu) from the game until they are let go
                // (the X's click included: its button stays the menu's until it is let go)
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.OperationsMenu) || keys.enterKey.isPressed || keys.backspaceKey.isPressed)
                    || pad != null && (pad.buttonEast.isPressed || pad.buttonSouth.isPressed)
                    || mouse != null && mouse.leftButton.isPressed;
                if (!held) { _captured = false; host.Capture(this, false); GameInput.BlockHeldInput(); }
            }
        }

        /// <summary>Opens the menu (the self-check and the double tap).</summary>
        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui || ui.Pause.Blocking) return;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement, ui)) return;
            _open = true;
            if (!_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!); // over another panel opened since; nothing when already on top
            Ui.Show(_layer, true);
            // lane B280: the box follows the Interface scale
            if (_box != null) UI.ScaledBox.FitCorner(_box, 0.36f, 0.84f);
            _version = -1; _saidSeq = -1; _repeatDir = 0;
            Present();
            Debug.Log("ffx operations: menu opened");
        }

        /// <summary>Closes it; the input stays the menu's until the closing keys (or the X's mouse button) are let go.</summary>
        internal void Close(GameHost? host)
        {
            if (!_open) return;
            _open = false;
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx operations: menu closed");
        }

        /// <summary>The menu is open (this instance; the tests have no <see cref="Instance"/>).</summary>
        internal bool IsOpen => _open;
        /// <summary>The X at the panel's top right (the tests).</summary>
        internal Button? CloseButton => _close;

        /// <summary>Opens a built menu without a game (the tests): no capture, no rows read.</summary>
        internal void OpenForTest() { _open = true; if (_layer != null) Ui.Show(_layer, true); }

        /// <summary>
        /// Builds the menu's tree under <paramref name="root"/> (the UI document's root; a bare element in the tests, with no
        /// <paramref name="ui"/>: its rows' list is then not pumped by the UI).
        /// </summary>
        internal bool Build(VisualElement? root, Ui? ui)
        {
            if (root == null) return false;
            _layer = new VisualElement { name = "operations-layer", pickingMode = PickingMode.Ignore };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            if (Resources.Load<StyleSheet>("pc-menu") is { } style) _layer.styleSheets.Add(style);
            UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
            // the PC menu's shell, narrower and to the left, so the world (and a camera mode picked here) stays in view
            var box = _box = Ui.Panel(_layer, "operations-menu");
            box.AddToClassList("pc-shell");
            box.pickingMode = PickingMode.Position;
            var s = box.style;
            s.left = Length.Percent(2.5f); s.right = StyleKeyword.Auto; s.top = Length.Percent(8); s.bottom = StyleKeyword.Auto;
            s.width = Length.Percent(36); s.minWidth = 420; s.maxHeight = Length.Percent(84);
            var content = new VisualElement { pickingMode = PickingMode.Ignore };
            content.AddToClassList("pc-content");
            // pc-content's basis is 0 (the PC menu's shell has a fixed height); this box grows with its rows instead,
            // so the content must keep its own height or the help line draws over the heading
            content.style.flexBasis = StyleKeyword.Auto;
            content.style.flexShrink = 1;
            box.Add(content);
            Ui.Label(content, "pc-heading", "Operations");
            // the X, top right in line with the heading (the owner, 2026-12-05): a left click closes the menu as Esc does,
            // and the click's button stays the menu's until it is let go (Update's held check), so none reaches the game
            _close = new Button(() => Close(GameHost.Instance)) { name = "operations-close", text = "×", focusable = false };
            _close.AddToClassList("ops-close");
            _close.tooltip = "Close (Esc)";
            box.Add(_close);
            // the rows scroll when the box can't hold them (the owner, 2026-12-06: the line under them drew over the last
            // rows), the cursor's row kept in view; the line below keeps a fixed area of its own outside the scroll, so
            // it never covers a row and nothing moves when it changes
            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "operations-scroll" };
            _scroll.AddToClassList("ops-scroll");
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.RegisterCallback<GeometryChangedEvent>(_ => _shownCursor = -1);
            FfxuKeys.DisableFocusRecursive(_scroll);
            content.Add(_scroll);
            _list = ui != null ? ui.Menu(_scroll, "operations-rows") : new MenuList(_scroll, "operations-rows", false);
            _status = Ui.Label(content, "ops-said");
            _status.name = "operations-said";
            // two lines: the panel is narrow, and one line clipped its last hint
            _help = Ui.Label(box, "pc-help", "[↑↓] Select    [←→] Change    [Enter] Apply\n[\\ \\] or [Esc] Close");
            _help.style.whiteSpace = WhiteSpace.Normal;
            _help.style.flexShrink = 0;
            Ui.Show(_layer, false);
            _built = true;
            return true;
        }

        private void ReadOpen(GameHost host, Keyboard? keys, Gamepad? pad)
        {
            int rows = OperationRows.Rows.Count;
            bool close = keys != null && (keys.escapeKey.wasPressedThisFrame || keys.backspaceKey.wasPressedThisFrame)
                || pad != null && (pad.buttonEast.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame)
                || UI.PcMenuRouting.MouseBack;
            if (close) { Close(host); return; }
            if (rows == 0) return;
            bool up = keys != null && (keys.upArrowKey.isPressed || keys.wKey.isPressed) || pad != null && (pad.dpad.up.isPressed || pad.leftStick.ReadValue().y > .6f);
            bool down = keys != null && (keys.downArrowKey.isPressed || keys.sKey.isPressed) || pad != null && (pad.dpad.down.isPressed || pad.leftStick.ReadValue().y < -.6f);
            bool left = keys != null && (keys.leftArrowKey.isPressed || keys.aKey.isPressed) || pad != null && (pad.dpad.left.isPressed || pad.leftStick.ReadValue().x < -.6f);
            bool right = keys != null && (keys.rightArrowKey.isPressed || keys.dKey.isPressed) || pad != null && (pad.dpad.right.isPressed || pad.leftStick.ReadValue().x > .6f);
            int dir = up ? 1 : down ? 2 : left ? 3 : right ? 4 : 0;
            double now = Time.realtimeSinceStartupAsDouble;
            bool fire = false;
            if (dir != _repeatDir) { _repeatDir = dir; _repeatAt = now + RepeatDelay; fire = dir != 0; }
            else if (dir != 0 && now >= _repeatAt) { _repeatAt = now + RepeatEvery; fire = true; }
            if (fire)
                switch (dir)
                {
                    case 1: _cursor = (_cursor - 1 + rows) % rows; break;
                    case 2: _cursor = (_cursor + 1) % rows; break;
                    case 3: Change(_cursor, -1); break;
                    case 4: Change(_cursor, 1); break;
                }
            bool apply = keys != null && (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame)
                || pad != null && pad.buttonSouth.wasPressedThisFrame;
            if (apply) Change(_cursor, 1);
            if (fire || apply || _version != OperationRows.Version || _saidSeq != OperationRows.SaidSeq || now >= _nextRefresh) Present();
        }

        /// <summary>One step of row <paramref name="row"/> (the self-check drives the menu through this too).</summary>
        internal void Change(int row, int direction)
        {
            var rows = OperationRows.Rows;
            if ((uint)row >= (uint)rows.Count) return;
            _cursor = row;
            try { rows[row].Change(direction); }
            catch (Exception e) { OperationRows.Say($"{rows[row].Name}: {e.Message}"); Debug.LogException(e); }
            Present();
        }

        /// <summary>The cursor's row (the self-check).</summary>
        internal int Cursor => _cursor;

        private void Present()
        {
            if (!_open || _list == null || _local == null) return;
            _nextRefresh = Time.realtimeSinceStartupAsDouble + .2;
            var rows = OperationRows.Rows;
            _version = OperationRows.Version;
            _saidSeq = OperationRows.SaidSeq;
            if (_cursor >= rows.Count) _cursor = Math.Max(0, rows.Count - 1);
            _names.Clear(); _values.Clear();
            string section = "";
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                // the section named on its first row
                _names.Add(row.Section != section ? row.Section + " · " + row.Name : row.Name);
                section = row.Section;
                string value;
                try { value = row.Read(); }
                catch (Exception e) { value = "error"; Debug.LogException(e); }
                _values.Add(value);
            }
            _list.Present(_names, _cursor, 0, null, _local, _values, null);
            if (_status != null) Ui.Text(_status, OperationRows.Said);
            // the cursor's row in view (again after a layout change: the first one after opening, a window resized)
            if (_scroll?.panel != null && _cursor != _shownCursor && _cursor < _list.Root.childCount)
            {
                _shownCursor = _cursor;
                _scroll.ScrollTo(_list.Root[_cursor]);
            }
        }

        /// <summary>Moves the cursor to <paramref name="row"/> without changing it (the layout self-check).</summary>
        internal void Select(int row)
        {
            if ((uint)row >= (uint)OperationRows.Rows.Count) return;
            _cursor = row;
            Present();
        }

        /// <summary>The parts of the box, for the layout check: the rows' scroll view, the line under it, the hints.</summary>
        internal ScrollView? RowsScroll => _scroll;
        internal Label? SaidLine => _status;
        internal Label? HelpLine => _help;
        internal VisualElement? RowsRoot => _list?.Root;
    }
}
