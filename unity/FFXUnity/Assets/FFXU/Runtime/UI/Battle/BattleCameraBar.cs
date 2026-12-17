#nullable enable
using System;
using System.Globalization;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B52 (<c>BattleCameras.md</c>): the battle camera toolbar. With "Battle camera controls" on
    /// (<see cref="Enabled"/>), a small indicator hangs from the top middle of a battle: the camera's number of the
    /// list, or "auto". Hovering it, or clicking it, opens a slim bar with previous, next, the camera's name, Free (lane
    /// B528: what F does, key-capped) and Auto;
    /// the pointer's leaving closes it again unless a click pinned it. The key ("." by default, on Settings ›
    /// Controls, shown on the next button as a key cap) and the pad's L3 step forward, round the list and back to
    /// auto; the bar's first button steps back.
    /// It hides while a message window or the status line is on, one of the game's menus, the battle's end, or an
    /// action's own camera. It never sends a key to the game: the step key is FFXU's own (the game binds nothing to
    /// it), and the buttons only ask the native side for a camera. With the setting off nothing is drawn, and nothing
    /// of the battle's cameras is read.
    /// </summary>
    internal sealed class BattleCameraBar
    {
        /// <summary>Auto: the game's own camera (no pick).</summary>
        internal const int Auto = -1;
        /// <summary>
        /// The game's menus outside a battle's own windows, as bits of <c>Menus.MainMask</c> (a bit a menu slot): the
        /// field menu, the config menu, the shops, name entry, the save and load menus, the results, the sphere grid's
        /// board and slot 0x16 (<c>tk_menu_main_open_mode</c>).
        /// </summary>
        internal const uint GameMenus = 0x2 | 0x400 | 0x1000 | 0x2000 | 0x4000 | 0x8000 | 0x10000 | 0x20000 | 0x80000 | 0x400000;
        /// <summary>How long after the pointer leaves the bar closes (a click on the indicator keeps it open).</summary>
        internal const double LeaveSeconds = 0.6;
        /// <summary>How long an ask that the native side has not confirmed is shown before the state's pick counts again.</summary>
        internal const double AskSeconds = 2.0;

        /// <summary>
        /// This run's <c>--battle-cameras=on|off</c>, or the self-test's, over the saved setting; null: the saved one
        /// counts. Command line only: the player's settings.json is never written by it.
        /// </summary>
        internal static readonly bool? Forced = ForcedSetting(GameSettings.Arg("battle-cameras"),
            GameSettings.Arg("selftest-battle-cameras") != null || GameSettings.Flag("selftest-battle-cameras")
            || GameSettings.Flag("selftest-battle-free-camera")); // lane B497: its check needs the bar too

        /// <summary>
        /// Whether the toolbar is on: this run's override, else the saved setting. Read every update, so a change on
        /// Settings › Game shows at once (a camera held is given back by the native side when nobody reads any more).
        /// </summary>
        internal static bool Enabled => Forced ?? UserSettings.Current.BattleCameras;

        internal static bool? ForcedSetting(string? arg, bool selftest) =>
            arg == null ? selftest ? true : null : UserSettings.Switch(arg, false);

        /// <summary>
        /// Lane B252: where the toolbar is drawn, in panel space (empty while it is hidden). Windows that follow a battler
        /// (<c>FFXU.Modding.ModWindows</c>) keep clear of it, so a label pinned to the top edge never lies over its text
        /// (the owner's "Camera3053ato3600": "Camera · auto" under "Iron Giant 3053 / 3600").
        /// </summary>
        internal static Rect DrawnBound { get; private set; }
        private static BattleCameraBar? _boundOwner;
        /// <summary>Review B257: the bar's last on-screen bound, kept while the HUD is covered so an uncover publishes it at once.</summary>
        private Rect _bound;
        private bool _covered;

        internal void SetDrawnBound(Rect bound)
        {
            // Review B257: while covered the bar sits 100000 px off screen (BattleHudView.Cover); that bound is not where
            // it will be drawn again, so the last uncovered one is kept.
            if (_covered) return;
            if (bound.width > 0f && bound.height > 0f && float.IsFinite(bound.x + bound.y))
            {
                _bound = bound;
                DrawnBound = bound;
                _boundOwner = this;
            }
            else ClearDrawnBound();
        }

        /// <summary>The bar is no longer drawn: nothing to keep clear of, now or after an uncover.</summary>
        internal void ClearDrawnBound()
        {
            _bound = default;
            Unpublish();
        }

        /// <summary>
        /// Review B257: the HUD is covered (the Esc menu): nothing is kept clear while it is; on the uncover the last bound is
        /// published at once, not at the next game update (Render runs only on a new update, so mod windows could otherwise lie
        /// over the visible bar for a frame or more).
        /// </summary>
        internal void Cover(bool covered)
        {
            if (covered == _covered) return;
            _covered = covered;
            if (covered) Unpublish();
            else if (_bound.width > 0f)
            {
                DrawnBound = _bound;
                _boundOwner = this;
            }
        }

        private void Unpublish()
        {
            if (ReferenceEquals(_boundOwner, this))
            {
                DrawnBound = default;
                _boundOwner = null;
            }
        }

        internal void Dispose()
        {
            _drawn = false;
            _game = null;
            ClearDrawnBound();
        }

        internal static void ResetForTest()
        {
            DrawnBound = default;
            _boundOwner = null;
        }

        private readonly BattleCameras _cameras;
        private readonly VisualElement _tool, _bar;
        private readonly Label _indicator, _name, _keyCap, _padCap;
        private readonly Button _prev, _next, _auto, _free;
        private readonly Label _freeKeyCap, _freeLabel;
        /// <summary>Lane B528: how many times the Free button was clicked (for the checks).</summary>
        internal int FreeClicks { get; private set; }
        private Key _shownFreeKey = (Key)(-1);
        private bool _drawn, _open, _pinned, _wasEnabled;
        private double _leftAt = -1;
        /// <summary>The ask of a moment ago (the native side confirms it within an update or two), and when it was made.</summary>
        private int? _asked;
        private double _askedAt;
        /// <summary>What is written (pick, pending, the game's shot, the battle), as last drawn.</summary>
        private long _shown = long.MinValue;
        private Key _shownKey;
        /// <summary>The game of the last update (a click's ask goes through it).</summary>
        private FfxGame? _game;
        /// <summary>The look revision the classic class was set for (lane B67: F7 switches it while playing).</summary>
        private int _lookRevision;

        internal BattleCameraBar(VisualElement safe, BattleCameras cameras)
        {
            _cameras = cameras;
            _tool = new VisualElement { name = "battle-cameras" };
            _tool.AddToClassList("cam-tool");
            _tool.EnableInClassList("cam-classic", Looks.LiveLook.Classic);
            _lookRevision = Looks.LiveLook.Revision;
            safe.Add(_tool);
            _indicator = new Label { name = "battle-cameras-indicator", pickingMode = PickingMode.Position };
            _indicator.AddToClassList("cam-indicator");
            _tool.Add(_indicator);
            _indicator.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                // a click keeps the bar open until the next click; the pointer's leaving no longer closes it
                _pinned = !_pinned;
                SetOpen(true);
                e.StopPropagation();
            });
            _tool.RegisterCallback<MouseEnterEvent>(e => { _leftAt = -1; SetOpen(true); });
            _tool.RegisterCallback<MouseLeaveEvent>(e => _leftAt = Time.realtimeSinceStartupAsDouble);
            _bar = new VisualElement { name = "battle-cameras-bar", pickingMode = PickingMode.Ignore };
            _bar.AddToClassList("cam-bar");
            _tool.Add(_bar);
            _prev = ArrowButton("cam-prev", "◀", -1);
            _name = Ui.Label(_bar, "cam-name");
            _next = ArrowButton("cam-next", "▶", 1);
            // the key and the pad's L3 step forward too (as Settings › Controls lists them), each as a key cap
            _keyCap = Cap(_next, "battle-cameras-key");
            _padCap = Cap(_next, "battle-cameras-pad");
            // Lane B528 item 3: the Free button, doing exactly what F does; lit while the battle's free camera is on.
            // Not focusable, like the bar's other buttons: the bar never takes UI Toolkit's focus (the command window
            // keeps its keys, and a focused button is clicked again by the confirm key's submit). Its keyboard and pad
            // way is the key on its cap, as the next button's is for stepping.
            _free = new Button { focusable = false, usageHints = UsageHints.DynamicColor, name = "battle-cameras-free" };
            _free.AddToClassList("cam-button");
            _free.AddToClassList("cam-free");
            // Fix (lead 2): a label child beside the cap, like ArrowButton's glyph beside the next button's
            // caps. Button.text would lay the cap over the built-in text ("F[F]e" at 1280x720).
            _freeLabel = new Label { pickingMode = PickingMode.Ignore, name = "battle-cameras-free-label", text = "Free" };
            _free.Add(_freeLabel);
            _freeKeyCap = Cap(_free, "battle-cameras-free-key");
            _shownFreeKey = FfxuKeys.KeyOf(FfxuAction.FreeCamera);
            Ui.Text(_freeKeyCap, FfxuKeys.KeyName(_shownFreeKey));
            _free.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; FreeClicks++; ToggleFree(); e.StopPropagation(); });
            _bar.Add(_free);
            _auto = new Button { focusable = false, usageHints = UsageHints.DynamicColor, name = "battle-cameras-auto" };
            _auto.AddToClassList("cam-button");
            _auto.AddToClassList("cam-auto");
            _auto.text = "Auto";
            _auto.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; Step(_game, 0); e.StopPropagation(); });
            _bar.Add(_auto);
            Ui.Show(_bar, false);
            Ui.Show(_tool, false);
        }

        /// <summary>Lane B497: what the indicator and the bar's name say while the battle's camera is the player's.</summary>
        // Lane B528 fix round 2: short enough that the lit bar clears the turn order's name tag at 1280x720
        // (the long form ran over the "now" row's tag; the bar's own Free button says what is on).
        internal const string FreeIndicator = "Camera · free", FreeName = "Free · Auto to go back";

        /// <summary>The bar's tool (indicator and bar), for the checks.</summary>
        internal VisualElement Tool => _tool;
        internal bool Drawn => _drawn;
        internal bool Open => _open;
        internal string Indicator => _indicator.text;
        internal string Name => _name.text;
        /// <summary>Lane B528: the Free button's text ("Free" plus the bound key, as drawn).</summary>
        internal string FreeText => _freeLabel.text + " " + _freeKeyCap.text;
        /// <summary>The Free button, for the checks.</summary>
        internal Button FreeButton => _free;

        /// <summary>A step button: its arrow; a click asks for the camera <paramref name="d"/> steps away.</summary>
        private Button ArrowButton(string style, string glyph, int d)
        {
            var button = new Button { focusable = false, usageHints = UsageHints.DynamicColor };
            button.AddToClassList("cam-button");
            button.AddToClassList(style);
            button.Add(new Label { pickingMode = PickingMode.Ignore, text = glyph });
            button.RegisterCallback<ClickEvent>(e => { if (e.button != 0) return; Step(_game, d); e.StopPropagation(); });
            _bar.Add(button);
            return button;
        }

        /// <summary>A key cap in the next button: the key's name, or the pad button's.</summary>
        private static Label Cap(Button button, string name)
        {
            var cap = new Label { pickingMode = PickingMode.Ignore, name = name };
            cap.AddToClassList("cam-cap");
            button.Add(cap);
            return cap;
        }

        /// <summary>
        /// The pick after a step of <paramref name="d"/> (-1 previous, +1 next) from <paramref name="pick"/>
        /// (<see cref="Auto"/> -1) in a list of <paramref name="count"/> cameras: round the list, and past its end
        /// back to auto.
        /// </summary>
        internal static int Stepped(int pick, int count, int d)
        {
            if (count < 1) return Auto;
            d = Math.Sign(d);
            if (pick < 0 || pick >= count) return d > 0 ? 0 : count - 1;
            int next = pick + d;
            return next < 0 || next >= count ? Auto : next;
        }

        /// <summary>One of the game's menus outside the battle's own windows is open.</summary>
        internal static bool GameMenuOpen(Snapshot s) => (s.Menus.MainMask & GameMenus) != 0;

        /// <summary>
        /// Lane B497: whether the bar's Auto button is lit: only while the game's own camera is picked (Auto) and the
        /// battle's free camera has not taken it (<paramref name="free"/>: "Camera · free" is not Auto).
        /// </summary>
        internal static bool AutoOn(bool free, int pick) => pick < 0 && !free;

        /// <summary>
        /// Whether anything is drawn: the setting is on, a battle runs with its list read, nothing of the game's own is
        /// over it (a message window, the status line, one of its menus, the PC menu, the battle's end), and a camera of
        /// the list shows or one is picked. An action's own camera (no shot showing, nothing picked) hides it, as a
        /// cutscene does.
        /// </summary>
        internal static bool Shown(bool enabled, Snapshot s, bool hasList, int showing, int pick, bool pending, bool statusLine) =>
            enabled && hasList && s.World.Battle && !s.Menus.BattleEnd.Open && !s.Menus.EscMenu && !GameMenuOpen(s)
                && s.Messages.Count == 0 && !statusLine && (showing >= 0 || pick >= 0 || pending);

        /// <summary>Once per decoded update: whether anything is drawn, and what it says.</summary>
        internal void Render(Snapshot s, FfxGame? game, bool statusLine)
        {
            var c = _cameras;
            _game = game;
            if (s.World.Battle && _lookRevision != Looks.LiveLook.Revision)
            {
                _lookRevision = Looks.LiveLook.Revision;
                _tool.EnableInClassList("cam-classic", Looks.LiveLook.Classic);
            }
            bool enabled = Enabled;
            // the setting switched off with a camera held: auto at once (the native side would otherwise keep the pick
            // until it has gone four seconds without a reader)
            if (!enabled && _wasEnabled && c.Pick >= 0) c.PickShot(game, Auto);
            _wasEnabled = enabled;
            // lane B497: the battle's free camera counts as a pick (the bar is the way back to the battle's cameras)
            bool free = Cameras.CameraModes.BattleFreeNow;
            bool show = Shown(enabled, s, c.HasList, c.Showing, c.Pick, c.Pending || free, statusLine);
            _drawn = show;
            if (!show)
            {
                if (_open || _pinned) SetOpen(false);
                _pinned = false;
                Ui.Show(_tool, false);
                _shown = long.MinValue;
                ClearDrawnBound();
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (_asked is { } asked && (c.Pick == asked || now - _askedAt > AskSeconds)) _asked = null;
            int pick = _asked ?? c.Pick;
            int n = c.Shots.Count;
            // what is drawn: the ask (so a second step in the same update starts from it), the wait, the game's shot
            long shown = ((((long)(uint)c.Serial * 17 + (pick + 2)) * 2 + (c.Pending ? 1 : 0)) * (n + 1) + Math.Min(Math.Max(c.GameShot, 0), n)) * 2
                + (free ? 1 : 0);
            if (shown != _shown)
            {
                _shown = shown;
                string count = (pick + 1).ToString(CultureInfo.InvariantCulture) + " / " + n.ToString(CultureInfo.InvariantCulture);
                Ui.Text(_indicator, free ? FreeIndicator : pick >= 0 ? "Camera " + count + (c.Pending ? " …" : "") : "Camera · auto");
                Ui.Text(_name, free ? FreeName : pick >= 0 && pick < n ? count + "   " + c.Shots[pick].Name
                    : "Auto   ·   " + c.Shots[Math.Min(Math.Max(c.GameShot, 0), n - 1)].Name);
                _tool.EnableInClassList("cam-pick", pick >= 0 || free);
                _tool.EnableInClassList("cam-wait", c.Pending);
                _auto.EnableInClassList("cam-on", AutoOn(free, pick));
                _free.EnableInClassList("cam-on", free);
            }
            // Lane B528: the Free button's key cap follows a rebind at once, as the next button's does.
            Key freeKey = FfxuKeys.KeyOf(FfxuAction.FreeCamera);
            if (freeKey != _shownFreeKey)
            {
                _shownFreeKey = freeKey;
                Ui.Text(_freeKeyCap, FfxuKeys.KeyName(freeKey));
            }
            // this run's key (a rebind on Settings › Controls, or --bind, shows here at once)
            Key key = FfxuKeys.KeyOf(FfxuAction.CameraNext);
            if (key != _shownKey)
            {
                _shownKey = key;
                string? pad = FfxuKeys.Info(FfxuAction.CameraNext).Pad;
                Ui.Text(_keyCap, FfxuKeys.KeyName(key));
                Ui.Text(_padCap, pad ?? "");
                Ui.Show(_padCap, pad != null);
            }
            Ui.Show(_tool, true);
            SetDrawnBound(_tool.worldBound);
        }

        /// <summary>
        /// Asks for the camera a step of <paramref name="d"/> away (-1 previous, +1 next, 0 auto). The native side
        /// shows it at its next frame boundary, when the game waits for a command.
        /// </summary>
        internal void Step(FfxGame? game, int d)
        {
            var c = _cameras;
            if (!c.HasList) return;
            // lane B497: a camera of the battle's (or Auto) after the free camera: back to the battle's cameras, at the
            // pick asked (the step key starts from the pick the free camera left)
            if (Cameras.CameraModes.BattleFreeNow)
            {
                Cameras.CameraModes.DropBattleFree();
                _shown = long.MinValue;
            }
            int now = _asked ?? c.Pick;
            int next = d == 0 ? Auto : Stepped(now, c.Shots.Count, d);
            if (next == now && c.Pick == next) return;
            if (!c.PickShot(game, next)) return;
            _asked = next;
            _askedAt = Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>
        /// Lane B528 item 3: the Free button (mouse or the bar's cursor): exactly what F does in a battle --
        /// the same step, the same refusal toast, and the battle's hold (or not) comes from it. With nothing
        /// drawn there is nothing to do; the refusal names the setting.
        /// </summary>
        internal void ToggleFree()
        {
            if (!_drawn) return;
            if (Cameras.CameraModes.Instance is not { } modes) { _shown = long.MinValue; return; }
            modes.ToggleBattleFree();
            _shown = long.MinValue; // redraw the lit state at once
        }

        /// <summary>Every frame: the bar closes once the pointer has left it, and the key and the pad's L3 step forward.</summary>
        internal void Place(GameHost? host)
        {
            if (_open && !_pinned && _leftAt >= 0 && Time.realtimeSinceStartupAsDouble - _leftAt >= LeaveSeconds) SetOpen(false);
            if (!_drawn || host == null || !_cameras.HasList || !FfxuKeys.HotkeysFree(host)) return;
            bool pad = FfxuKeys.PadPressedFree(host, Gamepad.current, FfxuKeys.PadLeftStick);
            if (pad || FfxuKeys.PressedFree(host, FfxuAction.CameraNext)) Step(host.Game, 1);
        }

        /// <summary>For the checks and the pictures: the bar open, as a click on the indicator leaves it, or closed.</summary>
        internal void OpenBar(bool open)
        {
            _pinned = open;
            SetOpen(open);
        }

        private void SetOpen(bool open)
        {
            if (_open == open) return;
            _open = open;
            Ui.Show(_bar, open);
            if (open) _leftAt = -1;
            else _pinned = false;
        }
    }
}
