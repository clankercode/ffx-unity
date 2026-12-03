using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class PauseView : IDisposable
    {
        private enum Page { Home, Options, Features, Parameters, Confirm, Quit }
        private static readonly string[] Home = { "Resume", "Settings", "Special features", "Change parameters", "Quit to desktop" };
        private static readonly string[] Parameters = { "Get all items", "Unlock all skills", "Maximum gil" };
        private static readonly int[] ParamIds = { 0x2b6, 0x2bd, 0x2c4 };
        private static readonly string[] ResumeLabel = { "Resume" };
        private static readonly string[] KeyboardHelp = { "[Esc] Close    [↑↓] Select    [Enter] Confirm", "[Esc] Back    [↑↓] Select    [←→] Change    [Enter] Confirm" };
        private static readonly string[] PadHelp = { "[View] Close    [D-pad] Select    [A] Confirm", "[B] Back    [D-pad] Select or change    [A] Confirm" };
        private readonly VisualElement _dim, _box, _rail, _pause;
        private readonly Label _title, _help, _noteLabel;
        private readonly MenuList _menu, _categories;
        private readonly OptionsPanel _options;
        private readonly PcMenuBackdrop _background;
        private readonly PcMenuMeasurements _measurements;
        private readonly string[][] _rows = { Home, null, new string[4], new string[3], new string[2], new[] { "Keep playing", "Quit to desktop" } };
        private readonly bool[] _homeEnabled = { true, true, true, false, true };
        private readonly Action<int, bool> _select, _category;
        private Page _page;
        private int _cursor, _param;
        private GameHost _host;
        private FfxGame _game;
        private UiText _text;
        private bool _open, _dirty, _pad, _warnedIggy, _direct;
        private int _openedAt;
        private double _deadline;
        private long _pending;
        private string _note = "";
        internal bool Blocking => _open;
        internal string Screen => _open ? _page.ToString() : _pause.style.display.value == DisplayStyle.Flex ? "Pause" : "";
        internal int Cursor => _cursor;
        internal long AppliedGil { get; private set; }
        internal int SettingsCategory => _options.Category;
        internal void SelectRow(int row) => Select(row, true);
        internal void BackForTest() => Back();
        internal void SetCategoryForTest(int index) => SetCategory(index, true);
        internal void ToggleCursorForTest() => _options.ToggleCursorForTest();

        internal PauseView(VisualElement root, Ui ui)
        {
            if (GameSettings.Flag("selftest-ux") || GameSettings.Flag("pc-menu-metrics"))
                _measurements = new PcMenuMeasurements(() => _open);
            _select = Select;
            _category = SetCategory;
            var style = Resources.Load<StyleSheet>("pc-menu");
            _dim = new VisualElement { name = "pause-layer", pickingMode = PickingMode.Ignore };
            if (style != null) _dim.styleSheets.Add(style);
            _dim.AddToClassList("ui-dimmer"); root.Add(_dim);
            _dim.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_open && e.target == _dim && e.button == 0) { Resume(); e.StopPropagation(); }
            });
            _background = new PcMenuBackdrop(_dim);
            _box = Ui.Panel(_dim, "pc-menu"); _box.AddToClassList("pc-shell"); _box.pickingMode = PickingMode.Position;
            var body = new VisualElement(); body.AddToClassList("pc-body"); _box.Add(body);
            _rail = new VisualElement(); _rail.AddToClassList("pc-rail"); body.Add(_rail);
            Ui.Label(_rail, "pc-wordmark", "FFX Unity");
            _categories = ui.Menu(_rail, "pc-categories");
            _categories.Present(OptionsPanel.Categories, 0, local: _category);
            var content = new VisualElement(); content.AddToClassList("pc-content"); body.Add(content);
            _title = Ui.Label(content, "pc-heading", "Paused");
            _menu = ui.Menu(content, "pc-rows");
            _menu.Present(Home, 0, local: _select);
            _options = new OptionsPanel(content, ui);
            _noteLabel = Ui.Label(content, "ui-copy");
            _help = Ui.Label(_box, "pc-help", KeyboardHelp[0]);
            _pause = Ui.Panel(_dim, "pause", 320); Ui.Center(_pause); _pause.style.top = Length.Percent(38);
            Ui.Label(_pause, "pc-heading", "Cutscene paused");
            ui.Menu(_pause, "resume").Present(ResumeLabel, 0, local: (_, click) => { if (click) _host?.Tap(0x30, 0.22); });
            Ui.Show(_dim, false); Ui.Show(_pause, false);
        }

        // GameHost calls before forwarding physical input. A native freeze never gates drawing the UI.
        internal void ReadOpenInput(GameHost host, FfxGame game)
        {
            if (!host.Focused) return;
            var k = Keyboard.current;
            var p = Gamepad.current;
            bool escape = k?.escapeKey.wasPressedThisFrame == true;
            bool view = p?.selectButton.wasPressedThisFrame == true;
            bool settings = k?.f10Key.wasPressedThisFrame == true;
            if (!_open)
            {
                if (!(escape || view || settings)) return;
                _host = host; _game = game; _open = true; _dirty = true; _direct = settings; _pad = view;
                _openedAt = Time.frameCount; _cursor = 0; _note = ""; AppliedGil = 0;
                host.CapturePcMenu(true);
                AudioListener.pause = true;
                PcMenuCore.Pause(game, true);
                _background.Start();
                _measurements?.Opened();
                if (settings) { _page = Page.Options; _options.Show(game); }
                else _page = Page.Home;
                _dim.pickingMode = PickingMode.Position;
                Ui.Show(_dim, true); Ui.Show(_box, true); Ui.Show(_pause, false);
                return;
            }
            if (_openedAt == Time.frameCount) return;
            if (_options.Editing)
            {
                int scan = 0;
                if (k != null)
                    foreach (var key in k.allKeys)
                        if (key.wasPressedThisFrame && !GameInput.OwnKey(key.keyCode) && ScanCode.Of(key.keyCode) is int code)
                        { scan = code; break; }
                _options.CaptureBinding(escape || view, scan, GameInput.PressedPad(p));
                return;
            }
            int pad = GameInput.PressedPad(p);
            bool wasPad = _pad;
            if (view || pad != 0) _pad = true;
            else if (escape || settings || k?.anyKey.wasPressedThisFrame == true) _pad = false;
            _dirty |= _pad != wasPad;
            if (view || settings && _page == Page.Options) { Resume(); return; }
            if (settings) { ShowOptions(); return; }
            if (escape || pad == 8192 || k?.xKey.wasPressedThisFrame == true || k?.backspaceKey.wasPressedThisFrame == true) { Back(); return; }
            bool up = pad == 1 || k?.upArrowKey.wasPressedThisFrame == true;
            bool down = pad == 2 || k?.downArrowKey.wasPressedThisFrame == true;
            bool left = pad == 4 || k?.leftArrowKey.wasPressedThisFrame == true;
            bool right = pad == 8 || k?.rightArrowKey.wasPressedThisFrame == true;
            bool confirm = pad == 4096 || k?.enterKey.wasPressedThisFrame == true || k?.spaceKey.wasPressedThisFrame == true || k?.cKey.wasPressedThisFrame == true;
            if (_page == Page.Options) { _options.Navigate(up, down, left, right, confirm); _dirty |= up || down; return; }
            if (up || down)
            {
                int n = _rows[(int)_page].Length;
                _cursor = (_cursor + (up ? n - 1 : 1)) % n; _dirty = true;
            }
            if (confirm) Select(_cursor, true);
        }

        internal void Tick(GameHost host, FfxGame game, Snapshot s, UiText text)
        {
            _host = host; _game = game; _text = text;
            double now = Time.realtimeSinceStartupAsDouble;
            if (s.Menus.EscMenu && !_warnedIggy)
            {
                _warnedIggy = true;
                Debug.LogWarning("ffx: the game's PC menu opened unexpectedly; closing it");
                PcMenuCore.CloseUnexpected(game);
            }
            else if (!s.Menus.EscMenu) _warnedIggy = false;
            _options.Tick(_open, now);
            if (!_open)
            {
                Ui.Show(_dim, s.World.Paused || s.Menus.EscMenu);
                Ui.Show(_pause, s.World.Paused && !s.Menus.EscMenu);
                return;
            }
            _background.Tick(_page == Page.Options && _options.Preview);
            bool available = game.IsPaused && PcMenuCore.ParametersEnabled(game);
            if (_homeEnabled[3] != available) { _homeEnabled[3] = available; _dirty = true; }
            if (_pending != 0)
            {
                long result = PcMenuCore.Result(game, _pending);
                if (result != 0 || now >= _deadline)
                {
                    _pending = 0;
                    if (_param == 2 && result > 0) AppliedGil = result - 1;
                    _note = result > 0 ? "Applied." : "Could not apply the change."; _dirty = true;
                }
            }
            if (!_dirty) return;
            _dirty = false;
            bool options = _page == Page.Options;
            _box.EnableInClassList("pc-shell-compact", !options);
            Ui.Show(_menu.Root, !options);
            Ui.Show(_categories.Root, options);
            Ui.Text(_help, (_pad ? PadHelp : KeyboardHelp)[_page == Page.Home ? 0 : 1]);
            Ui.Text(_noteLabel, _note); Ui.Show(_noteLabel, _note.Length != 0);
            if (options)
            {
                Ui.Text(_title, OptionsPanel.Categories[_options.Category]);
                _categories.Present(OptionsPanel.Categories, _options.Category, local: _category);
                return;
            }
            var rows = _rows[(int)_page];
            string title = "Paused";
            switch (_page)
            {
                case Page.Features:
                    title = "Special features";
                    var b = s.Boosters;
                    rows[0] = b.SpeedLevel == 0 ? "Speed    Normal" : b.SpeedLevel == 1 ? "Speed    ×2" : "Speed    ×4";
                    rows[1] = b.Powerup ? "Supercharge    On" : "Supercharge    Off";
                    rows[2] = b.Encounters == 0 ? "Encounters    None" : b.Encounters == 2 ? "Encounters    Frequent" : "Encounters    Normal";
                    rows[3] = b.AutoBattle ? "Auto battle    On" : "Auto battle    Off";
                    break;
                case Page.Parameters:
                    title = "Change parameters";
                    for (int i = 0; i < Parameters.Length; i++) rows[i] = _text.Loc(ParamIds[i], Parameters[i]);
                    break;
                case Page.Confirm:
                    title = _text.Loc(0x2c9, "This can't be undone. Continue?");
                    rows[0] = _text.Loc(0x2ca, "Yes"); rows[1] = _text.Loc(0x2cb, "No"); break;
                case Page.Quit: title = "Unsaved progress will be lost."; break;
            }
            Ui.Text(_title, title);
            _menu.Present(rows, _cursor, (int)_page, _page == Page.Home ? _homeEnabled : null, _select);
        }

        private void SetCategory(int row, bool confirm) { if (confirm) { _options.SetCategory(row); _dirty = true; } }
        private void ShowOptions() { _options.Show(_game); _page = Page.Options; _note = ""; _dirty = true; }
        private void Back()
        {
            _dirty = true; _note = "";
            switch (_page)
            {
                case Page.Home: Resume(); break;
                case Page.Options:
                    if (_options.Back()) return;
                    _options.Hide();
                    if (_direct) { Resume(); break; }
                    _page = Page.Home; _cursor = 1; break;
                case Page.Confirm: _page = Page.Parameters; _cursor = _param; break;
                default: _page = Page.Home; _cursor = 0; break;
            }
        }
        private void Select(int row, bool confirm)
        {
            _cursor = row; _dirty = true;
            if (!confirm || !_open || _pending != 0) return;
            _note = "";
            switch (_page)
            {
                case Page.Home:
                    if (row == 0) Resume();
                    else if (row == 1) ShowOptions();
                    else if (row == 2) { _page = Page.Features; _cursor = 0; }
                    else if (row == 3 && _homeEnabled[3]) { _page = Page.Parameters; _cursor = 0; }
                    else if (row == 4) { _page = Page.Quit; _cursor = 0; }
                    break;
                case Page.Features: Resume(); _host.TapUpdates(0x3b + row); break;
                case Page.Parameters: _param = row; _page = Page.Confirm; _cursor = 1; break;
                case Page.Confirm:
                    _page = Page.Parameters; _cursor = _param;
                    if (row == 0)
                    {
                        _pending = PcMenuCore.Request(_game, _param);
                        _deadline = Time.realtimeSinceStartupAsDouble + 2;
                        _note = _pending == 0 ? "Not available now." : "Applying…";
                    }
                    break;
                case Page.Quit: if (row == 1) Application.Quit(); else Back(); break;
            }
        }
        private void Resume()
        {
            if (!_open) return;
            _measurements?.Report();
            _open = false; _options.Hide(); _background.Stop(); _dim.pickingMode = PickingMode.Ignore;
            Ui.Show(_box, false); Ui.Show(_dim, false);
            _host.CapturePcMenu(false);
            AudioListener.pause = false;
            PcMenuCore.Pause(_game, false);
        }
        public void Dispose() { Resume(); _background.Dispose(); _measurements?.Dispose(); }
    }
}
