using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class PauseView
    {
        private enum Page { Home, Options, Features, Parameters, Confirm, Quit }
        private static readonly string[] Home = { "Resume", "System setting", "Special features", "Change parameters", "Quit" };
        private static readonly int[] HomeIds = { 0x217, 0x219, 0x21b, 0x21d, 0x21f };
        private static readonly string[] Parameters = { "Get all items", "Unlock all skills", "MAX gil" };
        private static readonly int[] ParamIds = { 0x2b6, 0x2bd, 0x2c4 };
        private readonly VisualElement _dim, _box, _pause;
        private readonly Label _title, _help;
        private readonly MenuList _menu;
        private readonly OptionsPanel _options;
        private readonly string[][] _rows = { new string[5], null, new string[4], new string[3], new string[2], new string[2] };
        private readonly bool[] _homeEnabled = { true, true, true, true, true };
        private Page _page;
        private int _cursor, _param, _booster;
        private double _polled, _deadline;
        private long _pending = -1;
        private EscMenuState _esc;
        private GameHost _host;
        private FfxGame _game;
        private bool _open, _leaving, _wantOptions, _optionsOnly;
        private double _wantOptionsUntil;
        private string _note = "";
        private readonly string[] _resume = { "Resume" };
        internal bool Blocking => _open || _optionsOnly;
        internal string Screen => _open ? _page.ToString() : _pause.style.display.value == DisplayStyle.Flex ? "Pause" : "";
        internal int Cursor => _cursor;
        internal void SelectRow(int row) => Select(row, true);
        internal void BackForTest() => Back();

        internal PauseView(VisualElement root, Ui ui)
        {
            _dim = new VisualElement { name = "pause-layer", pickingMode = PickingMode.Ignore };
            _dim.AddToClassList("ui-dimmer"); root.Add(_dim);
            _box = Ui.Panel(_dim, "pc-menu", 560); Ui.Center(_box);
            _title = Ui.Label(_box, "ui-title"); _menu = ui.Menu(_box, "pc-rows"); _help = Ui.Label(_box);
            _pause = Ui.Panel(_dim, "pause", 290); Ui.Center(_pause); _pause.style.top = Length.Percent(38);
            Ui.Label(_pause, "ui-title", "Pause");
            ui.Menu(_pause, "resume").Present(_resume, 0, local: (_, click) => { if (click) _host.TapUpdates(0x30); });
            _options = new OptionsPanel(_dim, ui);
            Ui.Show(_dim, false); Ui.Show(_pause, false);
        }

        internal void Tick(GameHost host, FfxGame game, Snapshot s, UiText text, FlashScreens flash, double now)
        {
            _host = host; _game = game;
            bool wasOpen = _open;
            _open = s.Menus.EscMenu;
            var k = Keyboard.current;
            bool hotkey = k?.f10Key.wasPressedThisFrame == true;
            if (hotkey && !_open && !_optionsOnly)
            {
                _wantOptions = true; _wantOptionsUntil = now + 0.75;
                host.TapUpdates(0x01);
            }
            if (!wasOpen && _open)
            {
                _page = _wantOptions || _optionsOnly ? Page.Options : Page.Home;
                _wantOptions = _optionsOnly = false;
                _cursor = 0; _leaving = false; _pending = -1; _polled = 0;
            }
            if (_wantOptions && now > _wantOptionsUntil)
            {
                _wantOptions = false; _optionsOnly = true; _page = Page.Options;
            }
            if (wasOpen && !_open)
            {
                host.Capture(this, false); _leaving = false;
                if (_booster != 0) { host.TapUpdates(_booster); _booster = 0; }
            }
            bool paused = !_open && !_optionsOnly && s.World.Paused;
            Ui.Show(_dim, Blocking || paused); Ui.Show(_pause, paused);
            Ui.Show(_box, _open && _page != Page.Options);
            if (!Blocking) { _options.Tick(false, game, null, false, false, false, false, false); return; }
            if (!_leaving) host.Capture(this, true);
            if (now >= _polled)
            {
                _esc = game.EscState(); _polled = now + (_pending < 0 ? 0.12 : 0.04);
                if (_pending >= 0 && (_esc.Done >= _pending || now > _deadline))
                {
                    bool answered = _esc.Done >= _pending && !_esc.Failed;
                    _pending = -1;
                    if (_page == Page.Parameters && answered && _esc.PopUp && _esc.Row == _param) { _page = Page.Confirm; _cursor = 1; }
                    else if (_page == Page.Confirm) { _page = Page.Parameters; _cursor = _param; }
                    else _note = answered ? flash.EscMessage ?? "Not available now." : "The game did not accept the request.";
                }
            }
            var p = Gamepad.current;
            bool up = k?.upArrowKey.wasPressedThisFrame == true || p?.dpad.up.wasPressedThisFrame == true;
            bool down = k?.downArrowKey.wasPressedThisFrame == true || p?.dpad.down.wasPressedThisFrame == true;
            bool left = k?.leftArrowKey.wasPressedThisFrame == true || p?.dpad.left.wasPressedThisFrame == true;
            bool right = k?.rightArrowKey.wasPressedThisFrame == true || p?.dpad.right.wasPressedThisFrame == true;
            bool confirm = k?.enterKey.wasPressedThisFrame == true || k?.cKey.wasPressedThisFrame == true || k?.spaceKey.wasPressedThisFrame == true || p?.buttonSouth.wasPressedThisFrame == true;
            bool back = k?.escapeKey.wasPressedThisFrame == true || k?.xKey.wasPressedThisFrame == true || p?.buttonEast.wasPressedThisFrame == true;
            if (!wasOpen) back = false;
            bool wasOptions = _page == Page.Options;
            if (hotkey && _open && !wasOptions) _page = Page.Options;
            if (_page == Page.Options)
            {
                if (back || hotkey && wasOptions) Back();
                _options.Tick(Blocking && _page == Page.Options, game, Back, up, down, left, right, confirm);
                return;
            }
            _options.Tick(false, game, null, false, false, false, false, false);
            if (_leaving) return;
            if (back) Back();
            else
            {
                int n = _rows[(int)_page].Length;
                if (up || left) _cursor = (_cursor + n - 1) % n;
                if (down || right) _cursor = (_cursor + 1) % n;
                if (confirm) Select(_cursor, true);
            }
            if (_page == Page.Options) return;
            Render(s, text);
        }

        private void Render(Snapshot s, UiText t)
        {
            var rows = _rows[(int)_page];
            string title = "PC menu", help = "";
            switch (_page)
            {
                case Page.Home:
                    for (int i = 0; i < Home.Length; i++) rows[i] = t.Loc(HomeIds[i], Home[i]);
                    _homeEnabled[3] = _esc?.Parameters == true;
                    break;
                case Page.Features:
                    title = "Special features";
                    var b = s.Boosters;
                    rows[0] = "F1 Turbo    " + (b.SpeedLevel == 0 ? "Normal" : b.SpeedLevel == 1 ? "×2" : "×4");
                    rows[1] = "F2 Supercharge    " + (b.Powerup ? "On" : "Off");
                    rows[2] = "F3 Enemy encounters    " + (b.Encounters == 0 ? "None" : b.Encounters == 2 ? "Frequent" : "Normal");
                    rows[3] = "F4 Auto battle    " + (b.AutoBattle ? "On" : "Off");
                    help = "Confirm to resume with the next mode."; break;
                case Page.Parameters:
                    title = t.Loc(0x21d, "Change parameters");
                    for (int i = 0; i < Parameters.Length; i++) rows[i] = t.Loc(ParamIds[i], Parameters[i]) + "    " + t.Loc(0x2c8, "Get");
                    help = _note.Length != 0 ? _note : t.Loc(ParamIds[_cursor] + 1, ""); break;
                case Page.Confirm:
                    title = t.Loc(0x2c9, "This operation is irreversible.\nDo you want to use this function?");
                    rows[0] = t.Loc(0x2ca, "Yes"); rows[1] = t.Loc(0x2cb, "No"); break;
                case Page.Quit:
                    title = "Quit the game?"; help = "Unsaved progress will be lost.";
                    rows[0] = t.Loc(0x215, "Cancel"); rows[1] = t.Loc(0x21f, "Quit"); break;
            }
            Ui.Text(_title, title); Ui.Text(_help, help); Ui.Show(_help, help.Length > 0);
            _menu.Present(rows, _cursor, (int)_page, _page == Page.Home ? _homeEnabled : null, Select);
        }

        private void Back()
        {
            switch (_page)
            {
                case Page.Home: Resume(); break;
                case Page.Options:
                    _page = Page.Home; _cursor = 1;
                    if (_optionsOnly) { _optionsOnly = false; _host.Capture(this, false); }
                    break;
                case Page.Confirm: Select(1, true); break;
                default: _page = Page.Home; _cursor = 0; break;
            }
        }

        private void Select(int row, bool confirm)
        {
            _cursor = row;
            if (!confirm || _pending >= 0 || _leaving) return;
            switch (_page)
            {
                case Page.Home:
                    if (row == 0) Resume();
                    else if (row == 1) { _page = Page.Options; _cursor = 0; }
                    else if (row == 2) { _page = Page.Features; _cursor = 0; }
                    else if (row == 3 && _esc?.Parameters == true) { _page = Page.Parameters; _cursor = 0; _note = ""; }
                    else if (row == 4) { _page = Page.Quit; _cursor = 0; }
                    break;
                case Page.Features: _booster = 0x3b + row; Resume(); break;
                case Page.Parameters:
                    _param = row; _note = "";
                    if (_game.EscButton(13, row)) { WaitForGame(); Debug.Log($"ffx: ESC menu: Change parameters row {row} (EscMenuButtonClick [13, {row}])"); }
                    break;
                case Page.Confirm:
                    if (_game.EscPopUpAnswer(row == 0)) { WaitForGame(); Debug.Log($"ffx: ESC menu: Change parameters row {_param}: {(row == 0 ? "yes" : "no")} (EscMenuPopUpConfirmed {(row == 0 ? 1 : 0)})"); }
                    break;
                case Page.Quit: if (row == 1) Application.Quit(); else Back(); break;
            }
        }

        private void WaitForGame() { _pending = (_esc?.Done ?? 0) + 1; _deadline = Time.realtimeSinceStartupAsDouble + 2; }
        private void Resume()
        {
            _leaving = true;
            _host.Capture(this, false);
            _host.TapUpdates(0x01);
        }
    }
}
