using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    [DefaultExecutionOrder(200)]
    internal sealed class UiSelfTest : MonoBehaviour
    {
        private enum Check { None, Menu, Battle, Ux, Title, Speed }
        private Check _check;
        private int _phase, _frame;
        private double _entered, _started, _readySince = -1, _nextBattleInput, _hideWaitFrom = -1;
        private string _shotDir;
        private readonly HashSet<string> _shots = new();
        private bool _picked, _finish;
        private uint _gil, _eventFrame;
        private byte _encounters;
        private int _settingsPage;
        private bool _cursorSetting, _savesChecked;
        private double _speed;
        private int _speedStep = 1; // lane B318: down from the top speed (x16), else up
        private int _gamePageStep; // lane B318: the Game page's speed buttons (GamePage), a sub-step a frame
        private bool _gamePageDone;
        private float _gamePageScale;
        private double _clickedSpeed = -1;
        private uint _rateFrom; // lane B318: 3 s of the run's own speed, for the log's update rate
        private double _rateAt, _rateTicks;
        private int _rateFrames;
        private UnityEngine.InputSystem.Keyboard _uxKeyboard;
        private UnityEngine.InputSystem.LowLevel.KeyboardState _keysNone, _keysEscape, _keysB;
        private int _parameterStep;
        private bool _pageShot;
        // UX state (the old bespoke stall fields are gone: the step tuple and what it waits for go to SelfTestProgress).
        private (int Phase, int Page, int Parameter) _step = (-1, 0, 0);
        private double _stepSince, _wrongMapSince = -1;
        private readonly SelfTestProgress _stall = new("UiSelfTest");
        private readonly SelfTestInput.ScanTapRetry _tapRetry = new();

        private void Awake()
        {
            _shotDir = GameSettings.Arg("ux-shots") ?? GameSettings.Arg("shot-dir");
            // ScreenCapture resolves a relative path under the player's data folder, not the working directory
            if (_shotDir != null) _shotDir = Path.GetFullPath(_shotDir);
            _check = GameSettings.Flag("selftest-menu") ? Check.Menu : GameSettings.Flag("selftest-battle") ? Check.Battle
                : GameSettings.Flag("selftest-ux") ? Check.Ux : GameSettings.Flag("selftest-title") ? Check.Title
                : GameSettings.Flag("selftest-speed") ? Check.Speed : Check.None;
            _started = Time.realtimeSinceStartupAsDouble;
            enabled = _check != Check.None || _shotDir != null;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (_check != Check.None && now - _started > GameSettings.Int("selftest-timeout", 100))
            {
                var s = host.View.Current;
                if (_check == Check.Title && s != null)
                    foreach (var message in s.Messages)
                        Debug.Log($"ffx selftest: title window {message.Window}: state {message.State}, mode {message.Mode:x}, flags {message.Flags:x}, cursor {message.Choice}, bytes {message.Text.Length}");
                Finish(false, $"{_check} timed out in phase {_phase} on map {s?.World.Map:x}, menu mask {s?.Menus.MainMask:x}, choice {ui.Messages.Choices?.Cursor}, focus {Application.isFocused}, main cursor {s?.Menus.MainCursor}, battle cursor {s?.Menus.BattleCursor}");
                return;
            }
            if (host.StartupPackPending || host.Game == null || host.View.Current is not { } snap) return;
            _frame++;
            if (_check == Check.None) { Passive(ui, snap, now); return; }
            switch (_check)
            {
                case Check.Menu: Menu(ui, host, snap, now); break;
                case Check.Battle: Battle(ui, host, snap, now); break;
                case Check.Ux: Ux(ui, host, snap, now); break;
                case Check.Title: Title(ui, snap, now); break;
                case Check.Speed: Speed(ui, host, snap, now); break;
            }
            if (_finish) return;
            WatchProgress(ui, snap, now);
            Passive(ui, snap, now);
        }

        private void Title(Ui ui, Snapshot s, double now)
        {
            var menu = ui.Messages.TitleChoices;
            switch (_phase)
            {
                case 0 when menu.Cursor >= 0 && StateView3D.Instance?.MapLevel == s.World.Level && !s.World.Fading:
                    Shot("title"); Next(now); break;
                case 1 when menu.Cursor >= 0 && now - _entered > 0.5:
                    Pointer(menu, 0, true, UnityEngine.UIElements.PointerType.touch); Next(now); break;
                case 2 when menu.Cursor < 0 && ui.Messages.Choices?.Cursor >= 0
                    && s.Messages.Exists(m => m.Window == 1 && m.Choice >= 0 && m.Text.Length > 0):
                    Shot("title-new-game"); Finish(true, "title drew its native cursor and touch opened the new-game choice"); break;
            }
        }

        private void Passive(Ui ui, Snapshot s, double now)
        {
            if (_shotDir == null) return;
            if (s.SphereGrid.Open) Shot("sphere-grid");
            if (s.Menus.BattleEnd.Open) Shot("battle-end");
            if (now < ui.Flash.AutosaveUntil && (ui.Autosave == null || ui.Autosave.FullyVisible)) Shot("autosave");
            if (s.Menus.SaveState is 0 or 0xa || ui.Flash.Shown == 0) return;
            bool load = s.Menus.SaveState is >= 0xb and <= 0x11;
            string root = load ? "load" : "save";
            string round = ui.Flash.Shown > 1 ? "-2" : "-1";
            if (ui.Flash.Question.HasValue) Shot(root + "-question" + (load ? "" : round));
            else if (ui.Flash.Message != null) Shot(root + "-saving");
            else if (ui.Flash.Items.Count > 0) Shot(root + "-list" + (load ? "" : round));
        }

        private void Menu(Ui ui, GameHost host, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 30:
                    Next(now); break;
                case 1 when (s.Menus.MainMask & 2) != 0 && ui.Field.Choices.Cursor >= 0:
                    Shot("field-menu"); Next(now); break;
                case 1:
                    _tapRetry.TryTap(host, 1, 0x2f, s.Update, now, 3); break;
                case 2 when ui.Field.Choices.Cursor == 1:
                    Next(now); break;
                case 2 when (s.Menus.MainMask & 2) != 0:
                    // TkMenuCtrlMain ignores input during its ~28-tick fade-in; retry until state 5 acts on Down.
                    _tapRetry.TryTap(host, 2, 0xd0, s.Update, now, 3); break;
                case 3 when (s.Menus.MainMask & 8) != 0 && s.Save.Items.Count > 0 && now - _entered > 0.35:
                    Shot("items"); Finish(true, $"the menu and the party; the item screen: {s.Save.Items.Count} item(s)"); break;
                case 3 when (s.Menus.MainMask & 8) == 0 && ui.Field.Choices.Cursor == 1:
                    _tapRetry.TryTap(host, 3, 0x1c, s.Update, now, 3); break;
            }
        }

        private void Battle(Ui ui, GameHost host, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 30:
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue battle"); break; }
                    Debug.Log($"ffx: battle {field},{group},{formation} asked"); Next(now); break;
                case 1 when s.World.Battle && WorldReady(s) && s.Menus.BattleIds.Length >= 2 && ui.Battle.Commands.Cursor >= 0 && now - _entered > 0.5:
                    Shot("battle"); TapBattle(host, now); Next(now); break;
                case 2 when s.Menus.BattleTarget.Open && ui.Battle.TargetOpen:
                    Debug.Log($"ffx selftest: ok   the target selection: {ui.Battle.Target}");
                    Shot("battle-target"); Next(now); break;
                case 2 when s.World.Battle && now >= _nextBattleInput:
                    TapBattle(host, now); break;
                case 3 when !s.Menus.BattleTarget.Open && ui.DamageNumbers > 0:
                    Shot("battle-damage"); Finish(true, $"battle {s.World.Level}: the command menu, HUD, target selection, and {ui.DamageNumbers} damage number(s)"); break;
                case 3 when s.World.Battle && now >= _nextBattleInput:
                    TapBattle(host, now); break;
            }
        }

        private void TapBattle(GameHost host, double now)
        {
            Tap(host, 0x1c);
            _nextBattleInput = now + 0.58;
        }

        private void WatchProgress(Ui ui, Snapshot s, double now)
        {
            string step;
            string waiting;
            double limit = 0; // 0 = the configured default (5 s unless --selftest-stall=S)
            long motion = 0;
            bool ux = _check == Check.Ux;

            if (ux)
            {
                if (_phase == 0 && !(s.World.PlayerControl && s.World.Map != 70))
                {
                    step = "Ux: developer save / field ready";
                    waiting = "developer save 7 on Besaid beach with player control (use --devsave=7)";
                    limit = SelfTestProgress.BootStallSeconds; // a developer save and its room load are the documented long wait
                }
                else if (_phase == 0)
                {
                    step = "Ux: wrong map";
                    waiting = $"Besaid's beach (70), not map {s.World.Map}: use --devsave=7";
                }
                else
                {
                    step = $"Ux phase {_phase}, settings page {_settingsPage}, parameter step {_parameterStep}";
                    waiting = "the UX step condition";
                    // Steps with their own explicit 5 s timeout get a little longer here so their more specific
                    // failure is the one reported first.
                    if (_phase is 4 or 13 or 14) limit = 6;
                }

                bool stalled = limit > 0
                    ? _stall.Check(now, step, motion, limit, () => UxWaiting(ui, s))
                    : _stall.Check(now, step, motion, () => UxWaiting(ui, s));
                if (stalled) Finish(false, _stall.Message);
                return;
            }

            switch (_check)
            {
                case Check.Menu:
                    step = $"menu phase {_phase}";
                    waiting = _phase switch
                    {
                        0 => "the field with player control on Besaid beach (use --devsave=7)",
                        1 => "the field menu to open",
                        2 => "the Items row to be selected",
                        _ => "the item screen and its items",
                    };
                    if (_phase == 0) limit = SelfTestProgress.BootStallSeconds;
                    else limit = 15; // the field menu's first open and the item screen can hitch on a cold run
                    break;
                case Check.Battle:
                    step = $"battle phase {_phase}";
                    waiting = _phase switch
                    {
                        0 => "the field with player control on Besaid beach (use --devsave=7)",
                        1 => "the battle, its command menu and two enemies",
                        2 => "the target selection",
                        _ => "damage numbers after the battle command",
                    };
                    if (_phase == 0) limit = SelfTestProgress.BootStallSeconds;
                    else if (_phase == 1) limit = 30;
                    else limit = 20; // battle animations
                    break;
                case Check.Title:
                    step = $"title phase {_phase}";
                    waiting = _phase switch
                    {
                        0 => "the title's native cursor",
                        1 => "the new-game choice to open by touch",
                        _ => "the new-game choice and its text",
                    };
                    if (_phase == 0) limit = SelfTestProgress.BootStallSeconds;
                    break;
                case Check.Speed:
                    step = $"speed phase {_phase}";
                    waiting = _phase switch
                    {
                        0 => "the field and a warm PC menu",
                        20 => "the speed step to apply, save and show its notice",
                        21 => "the speed setting to be saved",
                        23 => "3 s of the run's own speed, for the log's update rate",
                        _ => "the speed to return and the notice to hide",
                    };
                    if (_phase < 20) limit = SelfTestProgress.BootStallSeconds;
                    break;
                default:
                    return;
            }

            bool stalledNow = limit > 0
                ? _stall.Check(now, step, motion, limit, waiting)
                : _stall.Check(now, step, motion, waiting);
            if (stalledNow) Finish(false, _stall.Message);
        }

        /// <summary>The conditions the UX check's steps wait on, as they stand (for a stall's report).</summary>
        private string UxWaiting(Ui ui, Snapshot s)
        {
            var open = new System.Text.StringBuilder();
            foreach (var m in s.Messages)
                if (m.State != 0)
                    open.Append($" [window {m.Window}: state {m.State}, mode {m.Mode:x}, options {m.Flags >> 8}, cursor {m.Choice}, picked {m.Picked}]");
            return $"choice cursor {(ui.Messages.Choices is { } c ? c.Cursor.ToString() : "none")}, picked seen {_picked}, " +
                $"player control {s.World.PlayerControl}, PC menu warm {ui.Pause.Warm}, screen {ui.Pause.Screen}, blocking {ui.Pause.Blocking}, " +
                $"settings page {_settingsPage}, parameter step {_parameterStep}, paused {s.World.Paused}, map {s.World.Map}, " +
                $"update {s.Update}, menu mask {s.Menus.MainMask:x}, focus {Application.isFocused}; windows:{(open.Length == 0 ? " none" : open.ToString())}";
        }

        private void Ux(Ui ui, GameHost host, Snapshot s, double now)
        {
            var choice = ui.Messages.Choices;
            foreach (var m in s.Messages) if (_phase == 4 && m.Picked == 1) _picked = true;
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 45:
                    Next(now); break;
                case 1 when choice != null && choice.Drives && choice.Cursor == 0:
                    Shot("choice-0"); Next(now); break;
                case 1 when choice == null:
                    _tapRetry.TryTap(host, 1, 0x1c, s.Update, now, 3); break;
                case 2 when choice != null && choice.Drives && choice.Cursor == 1 && now - _entered > 0.22:
                    Shot("choice-1"); Next(now); break;
                case 2 when choice != null && choice.Drives && choice.Cursor != 1 && choice.Pending < 0:
                    if (_tapRetry.ShouldFire(2, 1, s.Update, now))
                        Pointer(choice, 1, false, UnityEngine.UIElements.PointerType.mouse);
                    break;
                case 3 when choice != null && choice.Drives && choice.Cursor == 0 && now - _entered > 0.22:
                    Next(now); break;
                case 3 when choice != null && choice.Drives && choice.Cursor != 0 && choice.Pending < 0:
                    if (_tapRetry.ShouldFire(3, 0, s.Update, now))
                        Pointer(choice, 0, false, UnityEngine.UIElements.PointerType.mouse);
                    break;
                // ---- The PC menu (lane B7's steps 4-16) ----
                case 4 when choice != null && choice.Drives && choice.Pending < 0:
                    if (_tapRetry.ShouldFire(4, 1, s.Update, now))
                        Pointer(choice, 1, true, UnityEngine.UIElements.PointerType.touch);
                    break;
                case 4 when choice == null && s.World.PlayerControl && ui.Pause.Warm && now - _entered > 0.5
                    && UserSettings.Current.AutoHideCursor && UnityEngine.Cursor.visible:
                    // Escape waits for the idle hide, so phase 5 sees the menu show the cursor again (not one never hidden).
                    if (_hideWaitFrom < 0) _hideWaitFrom = now;
                    if (now - _hideWaitFrom > CursorPolicy.HideAfter + 2.5)
                    { Finish(false, $"the cursor still shows {now - _hideWaitFrom:0.0} s into play with the mouse idle ({ui.MenuUpReasonForTest()})"); break; }
                    break;
                case 4 when choice == null && s.World.PlayerControl && ui.Pause.Warm && now - _entered > 0.5:
                    if (!_picked) { Finish(false, "the touch click did not pick option 1"); break; }
                    if (UserSettings.Current.AutoHideCursor) Debug.Log("ffx selftest: ok   the cursor hid in play before Escape");
                    Debug.Log("ffx selftest: ok   the confirm picks option 1 (picked seen: True); the choice closed");
                    UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
                    _uxKeyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
                    _uxKeyboard.MakeCurrent();
                    _keysNone = new UnityEngine.InputSystem.LowLevel.KeyboardState();
                    _keysEscape = new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape);
                    _keysB = new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.B);
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysEscape);
                    _eventFrame = (uint)Time.frameCount;
                    Next(now); break;
                case 5:
                    if (ui.Pause.Screen != "Home" || s.Menus.EscMenu || Time.frameCount - _eventFrame > 1)
                    { Finish(false, "Escape did not open the Unity menu on the next frame without the game's menu"); break; }
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysNone);
                    Debug.Log($"ffx selftest: PC menu display requested after {Time.frameCount - _eventFrame} frame(s)");
                    if (!UnityEngine.Cursor.visible || !ui.MenuUpForTest) { Finish(false, "the cursor is hidden over the Esc menu"); break; }
                    Debug.Log("ffx selftest: ok   the cursor shows over the Esc menu");
                    Shot("esc-menu"); Next(now); break;
                case 6 when now - _entered > 0.5:
                    if (s.Menus.EscMenu) { Finish(false, "the game's menu opened under Unity's menu"); break; }
                    _eventFrame = s.Update;
                    Debug.Log($"ffx selftest: PC menu held at update {_eventFrame}");
                    ui.Pause.SelectHome(PauseView.HomeRow.Settings); Next(now); break;
                case 7 when ui.Pause.Screen == "Options" && now - _entered > 0.12:
                    if (s.Update != _eventFrame) { Finish(false, $"game advanced from {_eventFrame} to {s.Update} while held"); break; }
                    // Lane B318 (speed-16x): the Game page's speed buttons first (three UI scales, a click), one sub-step a frame.
                    if (_settingsPage == OptionsPanel.GamePage && !_gamePageDone && GamePage(ui, host, s, now)) break;
                    // CaptureScreenshot writes this frame's end: shoot, and change the category on a later frame.
                    if (PageShot("settings-" + OptionsPanel.Categories[_settingsPage].ToLowerInvariant())) break;
                    if (++_settingsPage < OptionsPanel.Categories.Length)
                    {
                        ui.Pause.SetCategoryForTest(_settingsPage); _entered = now; break;
                    }
                    ui.Pause.BackForTest(); Next(now); break;
                case 8 when ui.Pause.Screen == "Home":
                    // Change a setting, close the menu, reopen it with Escape, and see the change kept.
                    _cursorSetting = UserSettings.Current.AutoHideCursor;
                    ui.Pause.SelectHome(PauseView.HomeRow.Settings); ui.Pause.SetCategoryForTest(OptionsPanel.InterfacePage);
                    ui.Pause.ToggleCursorForTest();
                    ui.Pause.BackForTest(); ui.Pause.BackForTest(); ui.Pause.Resume();
                    if (ui.Pause.Blocking) { Finish(false, "the PC menu did not close"); break; }
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysEscape);
                    Next(now); break;
                case 9 when ui.Pause.Screen == "Home":
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysNone);
                    if (UserSettings.Current.AutoHideCursor == _cursorSetting ||
                        UserSettings.Load(Paths.Data).AutoHideCursor == _cursorSetting)
                    { Finish(false, "PC menu setting was not persisted across closing and reopening"); break; }
                    Debug.Log("ffx selftest: ok   a setting changed, the menu closed and reopened, the setting kept");
                    // Put it back (an isolated data folder holds it anyway).
                    ui.Pause.SelectHome(PauseView.HomeRow.Settings); ui.Pause.SetCategoryForTest(OptionsPanel.InterfacePage);
                    ui.Pause.ToggleCursorForTest(); ui.Pause.BackForTest(); // Settings -> Home (a second Back would resume)
                    _eventFrame = s.Update;
                    ui.Pause.SelectHome(PauseView.HomeRow.Features); Next(now); break;
                case 10 when ui.Pause.Screen == "Features" && now - _entered > 0.2:
                    if (PageShot("features")) break;
                    ui.Pause.BackForTest(); ui.Pause.SelectHome(PauseView.HomeRow.Quit); Next(now); break;
                case 11 when ui.Pause.Screen == "Quit" && now - _entered > 0.2:
                    if (PageShot("quit")) break;
                    ui.Pause.SelectRow(0); Next(now); break; // "Keep playing"
                case 12 when ui.Pause.Screen == "Home" && now - _entered > 0.25:
                    _gil = s.Save.Gil; ui.Pause.SelectHome(PauseView.HomeRow.Parameters); _entered = now; _phase = 13; break;
                case 12 when now - _entered > 3:
                    Finish(false, "Quit's Keep playing did not return Home"); break;
                case 13 when ui.Pause.Screen == "Parameters" && now - _entered > 0.3:
                    if (_parameterStep == 0) { if (PageShot("parameters")) break; ui.Pause.SelectRow(2); _parameterStep = 1; _entered = now; break; }
                    if (_parameterStep == 2)
                    {
                        if (s.Save.Gil != _gil) { Finish(false, "No changed gil"); break; }
                        ui.Pause.SelectRow(2); _parameterStep = 3; _entered = now; break;
                    }
                    break;
                case 13 when ui.Pause.Screen == "Confirm" && now - _entered > 0.35:
                    if (_parameterStep == 1) { if (PageShot("parameters-confirm")) break; ui.Pause.SelectRow(1); _parameterStep = 2; _entered = now; break; }
                    if (_parameterStep == 3) { ui.Pause.SelectRow(0); Next(now); }
                    break;
                case 13 when now - _entered > 5:
                    Finish(false, $"Change parameters stalled at step {_parameterStep} on {ui.Pause.Screen}"); break;
                case 14 when ui.Pause.Screen == "Parameters" && ui.Pause.AppliedGil == 999999999:
                    if (_gil == ui.Pause.AppliedGil || unchecked(s.Update - _eventFrame) > 1)
                    { Finish(false, "gil did not change in one boundary job"); break; }
                    Debug.Log($"ffx selftest: gil changed from {_gil} to {ui.Pause.AppliedGil} in the boundary job");
                    ui.Pause.BackForTest(); Next(now); break;
                case 14 when now - _entered > 5:
                    Finish(false, $"the gil request did not resolve within 5 s (applied {ui.Pause.AppliedGil})"); break;
                case 15 when ui.Pause.Screen == "Home" && now - _entered > 0.25 && !_savesChecked:
                    // The owner's bug (2026-12-04): the load screen took clicks with no cursor. Open the Saves page
                    // with the cursor hidden (the Esc menu kept it shown), and see the page show it again.
                    UnityEngine.Cursor.visible = false;
                    ui.Pause.SelectHome(PauseView.HomeRow.Saves); _savesChecked = true; _entered = now; break;
                case 15 when ui.SavesPageOpen && now - _entered > 0.3:
                    if (!UnityEngine.Cursor.visible || !ui.MenuUpForTest) { Finish(false, "the cursor is hidden on the Saves page"); break; }
                    Debug.Log("ffx selftest: ok   the cursor shows on the Saves page");
                    ui.Pause.CloseSaves(); _entered = now; break;
                case 15 when ui.Pause.Screen == "Home" && now - _entered > 0.25:
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysB);
                    Next(now); break;
                case 16 when ui.Pause.Blocking && now - _entered > 0.05:
                    ui.Pause.SelectHome(PauseView.HomeRow.Resume); break;
                case 16 when !s.Menus.EscMenu && !ui.Pause.Blocking && now - _entered > 0.5:
                    if (s.Update == _eventFrame || s.World.Paused || s.Save.Gil != 999999999)
                    { Finish(false, "resume did not advance cleanly, B leaked, or gil did not persist"); break; }
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(_uxKeyboard, _keysNone);
                    UnityEngine.InputSystem.InputSystem.RemoveDevice(_uxKeyboard); _uxKeyboard = null;
                    _phase = 24; _entered = now; break;
                case 24 when now - _entered > CursorPolicy.HideAfter + 0.5:
                    // In play, with the mouse idle, the cursor goes after the idle time (the setting is on by default).
                    if (ui.MenuUpForTest) { Finish(false, $"a menu still counts as up in play after the Esc menu closed ({ui.MenuUpReasonForTest()})"); break; }
                    if (UserSettings.Current.AutoHideCursor && UnityEngine.Cursor.visible)
                    { Finish(false, $"the cursor still shows after {CursorPolicy.HideAfter + 0.5:0.0} s idle in play"); break; }
                    Debug.Log("ffx selftest: ok   the cursor hides after the idle time in play");
                    _speed = -1; _phase = 20; _entered = now; break;
                case >= 20 and < 23:
                    if (SpeedStep(ui, host, now)) { _encounters = s.Boosters.Encounters; _phase = 17; _entered = now; _tapRetry.Reset(); }
                    break;
                case 17 when s.Boosters.Encounters != _encounters && now - _entered > 0.35:
                    Shot("booster"); Next(now); break;
                case 17 when s.Boosters.Encounters == _encounters:
                    _tapRetry.TryTap(host, 17, 0x3d, s.Update, now, 3); break;
                case 18 when s.World.Paused && now - _entered > 0.5:
                    Shot("pause"); Next(now); break;
                case 18 when !s.World.Paused:
                    _tapRetry.TryTap(host, 18, 0x30, s.Update, now, 3); break;
                case 19 when !s.World.Paused:
                    Finish(true, "mouse hover and touch pick through the game's cursor, ESC menu and options, parameter confirmations, booster and pause"); break;
                case 19:
                    // Pause_Update only accepts a fresh Start edge after its fade-in.
                    _tapRetry.TryTap(host, 19, 0x30, s.Update, now, 3); break;
            }
        }

        private static void Pointer(MenuList list, int row, bool click, string pointerType)
        {
            var element = list.Root.Q("row-" + row);
            if (element != null) SelfTestInput.SendPointer(element, click, pointerType);
        }

        /// <summary>
        /// Lane B318 (speed-16x): a mouse's click on a UI Toolkit <see cref="Button"/>: the press and the release its
        /// Clickable acts on. (<see cref="SelfTestInput.SendPointer"/>'s mouse click is a bare ClickEvent, which the game's
        /// MenuList rows take and a Button does not.)
        /// </summary>
        private static void MouseClick(Button button)
        {
            var at = button.worldBound.center;
            using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = UnityEngine.EventType.MouseDown, button = 0, mousePosition = at }))
            {
                down.target = button;
                button.SendEvent(down);
            }
            using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = UnityEngine.EventType.MouseUp, button = 0, mousePosition = at }))
            {
                up.target = button;
                button.SendEvent(up);
            }
        }

        private bool FieldReady(Snapshot s, double now)
        {
            if (s.World.Map != 70 || !s.World.PlayerControl || !WorldReady(s)) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }
        private static void Tap(GameHost host, int scan) => host.TapUpdates(scan, 3);
        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private void Next(double now) { _phase++; _entered = now; _tapRetry.Reset(); }
        /// <summary>
        /// The speed hotkeys' step (the keys are off in self-ending runs, so it calls the hotkeys' own step): one step
        /// from the live speed (up; down from the top one, x16), applied, saved and shown (the speed-notice picture), then
        /// one back, and the notice gone after 1.5 s. Phases 20-22; true when done.
        /// </summary>
        private bool SpeedStep(Ui ui, GameHost host, double now)
        {
            switch (_phase)
            {
                case 20 when _speed < 0:
                    _speed = host.Game.Speed;
                    _speedStep = Math.Abs(_speed - UserSettings.MaxSpeed) < 1e-9 ? -1 : 1;
                    ui.Pause.StepSpeedForTest(host.Game, _speedStep); _entered = now; break;
                case 20 when now - _entered > 0.2:
                    // Checked on the frame the picture is taken: a capture frame can outlast the notice's 1.5 s on llvmpipe.
                    int next = UserSettings.StepSpeed(_speed, _speedStep);
                    if (!_pageShot && (Math.Abs(host.Game.Speed - UserSettings.Speeds[next]) > 1e-9 || UserSettings.Current.Speed != UserSettings.Speeds[next]
                        || !ui.Pause.SpeedNoticeShown || ui.Pause.SpeedNotice != UserSettings.SpeedNotices[next]))
                    { Finish(false, $"the speed step from x{_speed} gave x{host.Game.Speed} (stored x{UserSettings.Current.Speed}, notice '{ui.Pause.SpeedNotice}', shown {ui.Pause.SpeedNoticeShown})"); break; }
                    if (PageShot("speed-notice")) break;
                    _phase = 21; _entered = now; break;
                case 21 when now - _entered > 1.0:
                    // Saved like the Game page's row (written 0.5 s after the change).
                    if (UserSettings.Load(Paths.Data).Speed != UserSettings.Speeds[UserSettings.StepSpeed(_speed, _speedStep)])
                    { Finish(false, "the speed step was not saved"); break; }
                    ui.Pause.StepSpeedForTest(host.Game, -_speedStep);
                    _phase = 22; _entered = now; break;
                case 22 when now - _entered > 1.7:
                    if (ui.Pause.SpeedNoticeShown || Math.Abs(host.Game.Speed - _speed) > 1e-9)
                    { Finish(false, "the speed notice did not hide after 1.5 s, or the step back did not restore the speed"); break; }
                    Debug.Log($"ffx selftest: ok   the speed step: x{UserSettings.Speeds[UserSettings.StepSpeed(_speed, _speedStep)]} applied, saved and shown, back to x{_speed}, the notice hid");
                    return true;
            }
            return false;
        }

        /// <summary><c>--selftest-speed --devsave=7</c>: the speed step alone, in the field once the PC menu is warm.</summary>
        private void Speed(Ui ui, GameHost host, Snapshot s, double now)
        {
            if (_phase < 20)
            {
                if (!FieldReady(s, now) || !ui.Pause.Warm) return;
                _speed = -1; _phase = 20; _entered = now;
            }
            if (_phase < 23)
            {
                // Lane B318 (speed-16x): then 3 s of the run's own speed for the log (x1, x3 and x16 compared: --speed=)
                if (SpeedStep(ui, host, now))
                {
                    _phase = 23; _rateFrom = s.Update; _rateAt = now; _rateFrames = Time.frameCount; _rateTicks = LastTicks(host, s);
                    host.Game?.Timing(); // opens the host's timing window for the same 3 s
                }
                return;
            }
            if (now - _rateAt < 3) return;
            double seconds = now - _rateAt;
            // above x1 an update (FFXApplication_animate) runs several of the game's ticks: the rate is in ticks
            double updates = (s.Update - _rateFrom) / seconds;
            double ticks = (LastTicks(host, s) - _rateTicks) / seconds;
            double frames = (Time.frameCount - _rateFrames) / seconds;
            Debug.Log($"ffx selftest: game update rate {ticks:F1} ticks a second at x{UserSettings.SpeedNumber(host.Game.Speed)} "
                + $"({ticks / 30:0.00}x of the 30 at x1), {updates:F1} updates a second with {ticks / Math.Max(0.001, updates):0.0} ticks each, "
                + $"{frames:F0} frames a second drawn, in {s.World.Level}");
            // the host's own split of the window: what the game thread spent per update (its work, its waits, the limiter's sleep)
            if (host.Game?.Timing() is { Length: > 0 } timing) Debug.Log($"ffx selftest: host timing over the window: {timing}");
            Finish(true, $"the speed step applied, saved, named and hid its notice; {ticks:F1} ticks a second at x{UserSettings.SpeedNumber(host.Game.Speed)}");
        }

        /// <summary>The game's logic ticks (<c>Sg_MainLoop</c> calls) so far: the native record's at its newest snapshot, else the clock's.</summary>
        private static double LastTicks(GameHost host, Snapshot s)
        {
            var t = host.Game?.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : s.GameTime * 30;
        }

        /// <summary>
        /// Lane B318 (speed-16x): the Game page's speed buttons, as laid out now. At the UI scales 75% and 125% (the user's
        /// own is put back) and at the user's own the row is read back: every label whole in its button, every button in its
        /// row, the row in its page (a picture at 75% and 125% when pictures are taken). Then a mouse click on the button of
        /// the speed after the saved one picks it, and the saved speed is put back. One sub-step a frame; true when this
        /// frame was one. A picture is taken in a frame of its own (CaptureScreenshot writes the frame's end).
        /// </summary>
        private bool GamePage(Ui ui, GameHost host, Snapshot s, double now)
        {
            var row = ui.Pause.Options.SpeedRowForTest;
            // The steps that wait for their time stay where they are (the step after the switch must not move past them).
            if (_gamePageStep == 6 && now - _entered <= 0.3 || _gamePageStep == 7 && now - _entered <= 0.8) return true;
            switch (_gamePageStep)
            {
                case 0:
                    _gamePageScale = UserSettings.Current.UiScale; ui.SetScale(0.75f); break;
                case 1:
                    if (!SpeedButtonsFit(ui, 0.75f)) return true;
                    break;
                case 2:
                    Shot("settings-game-75"); ui.SetScale(1.25f); break;
                case 3:
                    if (!SpeedButtonsFit(ui, 1.25f)) return true;
                    break;
                case 4:
                    Shot("settings-game-125"); ui.SetScale(_gamePageScale); break;
                case 5:
                {
                    if (!SpeedButtonsFit(ui, _gamePageScale)) return true;
                    // a click picks: the button of the speed after the saved one
                    int next = UserSettings.StepSpeed(UserSettings.Current.Speed, 1);
                    if (next != UserSettings.SpeedIndex(UserSettings.Current.Speed))
                    {
                        _clickedSpeed = UserSettings.Current.Speed;
                        MouseClick(row.Buttons[next]);
                    }
                    _entered = now;
                    break;
                }
                case 6:
                {
                    if (_clickedSpeed >= 0)
                    {
                        double picked = UserSettings.Speeds[UserSettings.StepSpeed(_clickedSpeed, 1)];
                        double stored = UserSettings.Load(Paths.Data).Speed;
                        bool clicked = Math.Abs(UserSettings.Current.Speed - picked) < 1e-9 && Math.Abs(host.Game.Speed - picked) < 1e-9
                            && row.Chosen == UserSettings.SpeedIndex(picked) && Math.Abs(stored - picked) < 1e-9;
                        Debug.Log($"ffx selftest: {(clicked ? "ok   " : "")}a mouse click on the {UserSettings.SpeedLabels[UserSettings.SpeedIndex(picked)]} button picks "
                            + $"x{UserSettings.SpeedNumber(picked)} (stored x{UserSettings.SpeedNumber(UserSettings.Current.Speed)}, applied x{UserSettings.SpeedNumber(host.Game.Speed)}, "
                            + $"saved x{UserSettings.SpeedNumber(stored)}, button {row.Chosen} marked)");
                        if (!clicked) { Finish(false, "a mouse click on a Game speed button did not pick it"); return true; }
                        ui.Pause.Options.SetSpeed(_clickedSpeed); // stored again, as the speed keys' step leaves it, and shown
                        host.Game.SetSpeed(_clickedSpeed);
                        _clickedSpeed = -1;
                    }
                    _entered = now;
                    break;
                }
                case 7: // 0.8 s: the restored speed is written 0.5 s after, before the page's picture
                    _gamePageDone = true; _gamePageStep = 0; return false;
            }
            _gamePageStep++;
            return true;
        }

        private bool SpeedButtonsFit(Ui ui, float scale)
        {
            string report = ui.Pause.Options.SpeedRowLayout(out bool fits);
            string at = $"at UI {InterfaceScale.Percent(scale)} ({InterfaceScale.Percent(InterfaceScale.Shown(scale))} shown), {Screen.width}x{Screen.height}: {report}";
            if (fits) Debug.Log($"ffx selftest: ok   the Game speed buttons fit {at}");
            else Finish(false, $"the Game speed buttons do not fit {at}");
            return fits;
        }

        /// <summary>
        /// A PC menu page's picture. CaptureScreenshot writes the end of this frame, so the step that shoots must not
        /// change the page in the same frame: true on the frame it shoots (the caller returns), false on the next.
        /// Without --ux-shots it never holds a step.
        /// </summary>
        private bool PageShot(string name)
        {
            if (_shotDir == null || _pageShot) { _pageShot = false; return false; }
            Shot(name); _pageShot = true; return true;
        }

        private void Shot(string name)
        {
            if (_shotDir == null || !_shots.Add(name)) return;
            Directory.CreateDirectory(_shotDir);
            string file = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: picture {file}");
        }
        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }
        private static System.Collections.IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
