using System.Collections;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-menu-over --loadpack=FILE --loadpack-book=classic --data-dir=DIR</c>: once a game message is
    /// showing, opens the Saves page and saves a picture. Fails if a message window paints after the menu.
    /// </summary>
    internal sealed class MenuOverTest : MonoBehaviour
    {
        private enum Phase { Wait, Open, Shot, Done }
        private Phase _phase = Phase.Wait;
        private double _started, _at;
        private int _frames;
        private string _shot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-menu-over")) return;
            new GameObject("Menu over check").AddComponent<MenuOverTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Arg("data-dir") == null) Finish(false, "an explicit --data-dir is required");
            else if (GameSettings.Arg("loadpack") == null) Finish(false, "pass --loadpack=FILE (read only)");
            else _shot = Path.Combine(Paths.Data, "menu-over-message.png");
        }

        private void LateUpdate()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > 90) { Finish(false, "timed out waiting for a message and the Saves page"); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.View.Current == null) return;
            var body = ui.Messages.Body ?? "";
            if (_phase == Phase.Wait)
            {
                if (body.Length == 0) return;
                Debug.Log($"ffx: menu-over: message up: {body.Replace('\n', ' ')}");
                ui.Pause.Open(host, game, false);
                _phase = Phase.Open;
                _at = now;
                return;
            }
            if (_phase == Phase.Open && now - _at > 0.4)
            {
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                if (ui.Pause.Screen != "Saves") { Finish(false, $"Saves did not open ({ui.Pause.Screen})"); return; }
                _phase = Phase.Shot;
                _frames = 0;
                return;
            }
            if (_phase == Phase.Shot && ++_frames == 3)
            {
                var root = ui.Pause.Layer.parent;
                int menuAt = root.IndexOf(ui.Pause.Layer);
                bool covered = menuAt >= 0;
                root.Query<VisualElement>(className: "ui-panel").ForEach(panel =>
                {
                    if (panel.name != null && panel.name.StartsWith("message-") && root.IndexOf(panel) > menuAt)
                        covered = false;
                });
                ScreenCapture.CaptureScreenshot(_shot);
                Debug.Log($"ffx: menu-over: shot {_shot}; menu above messages {covered}");
                _phase = Phase.Done;
                StartCoroutine(FinishNext(covered, body));
            }
        }

        private IEnumerator FinishNext(bool covered, string body)
        {
            yield return null;
            yield return null;
            _phase = Phase.Wait; // Finish refuses a second call only after it has logged
            Finish(covered && File.Exists(_shot), covered ? $"menu over '{body.Replace('\n', ' ')}'" : "a message window painted after the menu");
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done) return;
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: menu-over {(ok ? "PASS" : "FAIL")}: {detail}");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
