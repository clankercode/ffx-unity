using System.IO;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-menu-over --language=en --data-dir=DIR</c>: New Game's choice window (always up), then the Esc
    /// menu, the Saves page and the save toast over it. <c>--selftest-menu-over=battle --devsave=7 --battle=3,0,0</c>
    /// does the same over the tutorial battle's first line.
    /// </summary>
    internal sealed class MenuOverTest : MonoBehaviour
    {
        private enum Phase { Boot, Choice, Menu, Saves, Toast, Done }
        private Phase _phase = Phase.Boot;
        private double _started, _at, _nextPress, _choiceAt;
        private readonly SelfTestProgress _stall = new("MenuOver");
        private int _frames, _presses;
        private bool _battle;
        private string _dir = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-menu-over") && GameSettings.Arg("selftest-menu-over") == null) return;
            new GameObject("Menu over check").AddComponent<MenuOverTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            _battle = GameSettings.Arg("selftest-menu-over") == "battle";
            // A picture run must not leave the shared box on the size the window manager gave it.
            OptionsPanel.ReleasePrefsOnQuit = true;
            if (GameSettings.Arg("data-dir") == null) Finish(false, "an explicit --data-dir is required");
            else _dir = Paths.Data;
        }

        private void LateUpdate()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > 100)
            {
                if (GameHost.Instance is { View: { Current: { } stuck } } && Ui.Instance is { } stuckUi)
                    Debug.Log($"ffx: menu-over: still map {stuck.World.Map:x}, messages {stuck.Messages.Count}, "
                        + $"title {stuckUi.Messages.TitleChoices.Cursor}, choice {stuckUi.Messages.Choices?.Cursor}");
                Finish(false, $"timed out in {_phase}");
                return;
            }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.View.Current is not { } s) return;
            double stallLimit = _phase switch { Phase.Boot => SelfTestProgress.BootStallSeconds, Phase.Choice => 30, Phase.Menu => 10, Phase.Toast => 10, Phase.Saves => 15, _ => 0 };
            if (stallLimit > 0 && _stall.Check(now, (int)_phase, 0, stallLimit, $"the menu-over {_phase} step to finish"))
            { Finish(false, _stall.Message); return; }
            bool choice = s.Messages.Exists(m => m.Window == 1 && m.Choice >= 0 && m.Text.Length > 0);
            if (_phase == Phase.Boot || _phase == Phase.Choice)
            {
                if (_battle)
                {
                    if (!s.World.Battle || s.Messages.Count == 0 || ui.Messages.Body.Length == 0) return;
                    Debug.Log($"ffx: menu-over: battle line: {ui.Messages.Body.Replace('\n', ' ')}");
                    Open(host, game, ui);
                    return;
                }
                if (_phase == Phase.Choice && choice) { /* fall through to the wait below */ }
                else if (ui.Messages.TitleChoices.Cursor >= 0 && StateView3D.Instance?.MapLevel == s.World.Level && !s.World.Fading
                    && now >= _nextPress && now - _at > 1)
                {
                    // A single confirm scan does not start New Game (the title check's touch click does, and it retries).
                    if (!PressNewGame(ui.Messages.TitleChoices)) return;
                    _presses++;
                    _nextPress = now + 1.5;
                    _phase = Phase.Choice;
                    Debug.Log($"ffx: menu-over: New Game press {_presses}, map {s.World.Map:x}");
                }
                if (_phase != Phase.Choice || !choice) return;
                if (_choiceAt == 0) _choiceAt = now;
            }
            if (_phase == Phase.Choice && choice && now - _choiceAt > 0.5)
            {
                Debug.Log("ffx: menu-over: new-game choice is up");
                Open(host, game, ui);
                return;
            }
            // CaptureScreenshot is the end of this frame, so a shot frame must not also change the page.
            // The Saves page hides a toast that is not its own (Ui.LateUpdate), so the toast is pictured on Home.
            if (_phase == Phase.Menu && now - _at > 0.35 && ui.Pause.Blocking)
            {
                if (!Covered(ui)) { Finish(false, "a message window painted after the Esc menu"); return; }
                if (_frames == 0) { Shot("menu-over-choice"); _frames = 1; return; }
                ui.ShowNoticeForTest("Saved here.");
                _phase = Phase.Toast;
                _frames = 0;
                return;
            }
            if (_phase == Phase.Toast && ui.SaveNoticeShown && ++_frames == 2)
            {
                var toast = ui.Pause.Layer.parent?.Q("save-notice");
                if (!Covered(ui, toast)) { Finish(false, "a message window painted after the save toast"); return; }
                Shot("menu-over-toast");
                _phase = Phase.Saves;
                _frames = 0;
                _at = now;
                return;
            }
            if (_phase == Phase.Saves && _frames == 0)
            {
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                _frames = 1;
                return;
            }
            if (_phase == Phase.Saves && ui.SavesPageOpen && now - _at > 0.35)
            {
                if (!Covered(ui, ui.OwnedSaves)) { Finish(false, "a message window painted after the Saves page"); return; }
                Shot("menu-over-saves");
                _phase = Phase.Done;
                // Quit on this frame. The next game update, after these shots, sits in animate until the run is killed.
                Finish(true, "menu, Saves page and toast over the choice");
            }
        }

        /// <summary>The title check's touch click: MenuList turns it into confirms and retries them.</summary>
        private static bool PressNewGame(MenuList list)
        {
            var element = list.Root.Q("row-0");
            if (element == null || element.worldBound.width < 1) return false;
            var at = element.worldBound.center;
            var touch = new Touch { fingerId = 0, phase = TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
            using (var down = PointerDownEvent.GetPooled(touch, default))
            {
                down.target = element;
                element.SendEvent(down);
            }
            touch.phase = TouchPhase.Ended;
            using (var up = PointerUpEvent.GetPooled(touch, default))
            {
                up.target = element;
                element.SendEvent(up);
            }
            return true;
        }

        private void Open(GameHost host, FfxGame game, Ui ui)
        {
            ui.Pause.Open(host, game, false);
            _phase = Phase.Menu;
            _at = Time.realtimeSinceStartupAsDouble;
        }

        private static bool Covered(Ui ui, VisualElement extra = null)
        {
            var root = ui.Pause.Layer.parent;
            if (root == null || root.IndexOf(ui.Pause.Layer) < 0) return false;
            int limit = root.IndexOf(extra != null && extra.parent == root ? extra : ui.Pause.Layer);
            if (extra != null && extra.parent == root && root.IndexOf(ui.OwnedSaves) > limit) limit = root.IndexOf(ui.OwnedSaves);
            bool ok = limit >= 0;
            root.Query<VisualElement>(className: "ui-panel").ForEach(panel =>
            {
                if (panel.name != null && panel.name.StartsWith("message-") && root.IndexOf(panel) > limit) ok = false;
            });
            return ok;
        }

        private void Shot(string name)
        {
            string file = Path.Combine(_dir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx: menu-over: shot {file}");
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done && !ok) return;
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: menu-over {(ok ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
