using System.Collections;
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
        private double _started, _at;
        private int _frames;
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
            if (GameSettings.Arg("data-dir") == null) Finish(false, "an explicit --data-dir is required");
            else _dir = Paths.Data;
        }

        private void LateUpdate()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > 100) { Finish(false, $"timed out in {_phase}"); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.View.Current is not { } s) return;
            bool choice = s.Messages.Exists(m => m.Window == 1 && m.Choice >= 0 && m.Text.Length > 0);
            if (_phase == Phase.Boot)
            {
                if (_battle)
                {
                    if (!s.World.Battle || s.Messages.Count == 0 || ui.Messages.Body.Length == 0) return;
                    Debug.Log($"ffx: menu-over: battle line: {ui.Messages.Body.Replace('\n', ' ')}");
                    Open(host, game, ui);
                    return;
                }
                if (ui.Messages.TitleChoices.Cursor >= 0 && StateView3D.Instance?.MapLevel == s.World.Level && !s.World.Fading
                    && now - _at > 1)
                {
                    host.TapUpdates(0x1c, 3); // New Game, the highlighted title row
                    _phase = Phase.Choice;
                    _at = now;
                }
                return;
            }
            if (_phase == Phase.Choice && choice && now - _at > 0.5)
            {
                Debug.Log("ffx: menu-over: new-game choice is up");
                Open(host, game, ui);
                return;
            }
            if (_phase == Phase.Menu && now - _at > 0.6 && ui.Pause.Blocking)
            {
                if (!Covered(ui)) { Finish(false, "a message window painted after the Esc menu"); return; }
                Shot("menu-over-choice");
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                _phase = Phase.Saves;
                _at = now;
                return;
            }
            if (_phase == Phase.Saves && ui.SavesPageOpen && now - _at > 0.5)
            {
                if (!Covered(ui, ui.OwnedSaves)) { Finish(false, "a message window painted after the Saves page"); return; }
                Shot("menu-over-saves");
                ui.ShowNoticeForTest("Saved here.");
                _phase = Phase.Toast;
                _frames = 0;
                return;
            }
            if (_phase == Phase.Toast && ++_frames == 3)
            {
                var root = ui.Pause.Layer.parent;
                var toast = root?.Q("save-notice");
                if (!Covered(ui, toast)) { Finish(false, "a message window painted after the save toast"); return; }
                Shot("menu-over-toast");
                _phase = Phase.Done;
                StartCoroutine(Quit());
            }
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

        private IEnumerator Quit()
        {
            yield return null;
            yield return null;
            bool shots = File.Exists(Path.Combine(_dir, "menu-over-choice.png"))
                && File.Exists(Path.Combine(_dir, "menu-over-saves.png"))
                && File.Exists(Path.Combine(_dir, "menu-over-toast.png"));
            Finish(shots, shots ? "menu, Saves page and toast over the choice" : "a shot was not written");
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done && !ok) return;
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: menu-over {(ok ? "PASS" : "FAIL")}: {detail}");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
