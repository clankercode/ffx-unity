using System;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-display --no-game --data-dir=DIR</c>: logs the window after it settles
    /// (<c>ffx: display: window WxH</c>). <c>--display-choose=1600x900</c> saves that size the way Settings does, then
    /// quits, so the next run of the same data folder can show it was kept. <c>--display-shot</c> saves a picture of
    /// the load confirmation with Load selected.
    /// </summary>
    internal sealed class DisplaySelfTest : MonoBehaviour
    {
        private enum Phase { Settle, Shot, ShotWait, Done }

        private Phase _phase = Phase.Settle;
        private double _changedAt;
        private int _shotFrames, _wantW, _wantH, _seenW = -1, _seenH = -1;
        private bool _want, _resize;
        // A slow frame on a shared GPU is not a failure. Fail only once the size has stopped changing.
        private const double QuietSeconds = 5;
        private string _shot = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-display") && GameSettings.Arg("selftest-display") == null) return;
            new GameObject("Display check").AddComponent<DisplaySelfTest>();
        }

        private void Start()
        {
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit --data-dir is required"); return; }
            OptionsPanel.ReleasePrefsOnQuit = true;
            var resize = GameSettings.Arg("display-resize");
            if (resize != null)
            {
                if (!SizeOf(resize, out _wantW, out _wantH)) { Finish(false, "--display-resize=WIDTHxHEIGHT"); return; }
                _resize = true;
                // The size already on screen is the opening size, not the resize. Mark it so the keeper saves the new one.
                OptionsPanel.Sizes.HoldCurrent(Screen.width, Screen.height);
                OptionsPanel.RequestWindowed(_wantW, _wantH);
                return;
            }
            var choose = GameSettings.Arg("display-choose");
            if (choose != null && !Choose(choose)) return;
            if (GameSettings.Flag("display-shot")) _shot = Path.Combine(Paths.Data, "load-prompt.png");
        }

        private static bool SizeOf(string text, out int w, out int h)
        {
            w = h = 0;
            int x = text.IndexOf('x');
            return x > 0 && int.TryParse(text.Substring(0, x), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)
                && int.TryParse(text.Substring(x + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out h);
        }

        private bool Choose(string text)
        {
            if (!SizeOf(text, out int w, out int h))
            { Finish(false, "--display-choose=WIDTHxHEIGHT"); return false; }
            _want = true; _wantW = w; _wantH = h;
            // The Resolution row's save: the saved choice, applied now unless this run's command line owns the size.
            OptionsPanel.SaveDisplaySize(w, h);
            return true;
        }

        private void Update()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (Screen.width != _seenW || Screen.height != _seenH)
            { _seenW = Screen.width; _seenH = Screen.height; _changedAt = now; }
            bool quiet = now - _changedAt >= QuietSeconds;
            if (_phase == Phase.Settle && _resize)
            {
                bool window = Screen.width == _wantW && Screen.height == _wantH;
                if (!window && !quiet) return;
                var saved = UserSettings.Load(Paths.Data);
                bool held = window && saved.Width == _wantW && saved.Height == _wantH;
                if (window && !held && !quiet) return;
                Debug.Log($"ffx: display: window {Screen.width}x{Screen.height}; saved file {saved.Width}x{saved.Height}");
                Finish(held, held ? "resize saved" : $"wanted {_wantW}x{_wantH} saved, file {saved.Width}x{saved.Height}");
                return;
            }
            if (_phase == Phase.Settle)
            {
                var choice = OptionsPanel.RunDisplay;
                // A command-line size wins even if this run also saved one. Otherwise the saved or just-chosen size.
                int wantW = choice.SizeFromCommandLine ? choice.Width : _want ? _wantW : choice.Width;
                int wantH = choice.SizeFromCommandLine ? choice.Height : _want ? _wantH : choice.Height;
                bool must = choice.SizeFromCommandLine || _want || choice.ForcesSize;
                bool matched = !must || Screen.width == wantW && Screen.height == wantH;
                if (!matched && !quiet) return;
                var saved = UserSettings.Load(Paths.Data);
                Debug.Log($"ffx: display: window {Screen.width}x{Screen.height} {Screen.fullScreenMode}; "
                    + $"saved file {saved.Width}x{saved.Height} mode {saved.WindowMode} monitor {saved.Monitor}");
                if (must && (Screen.width != wantW || Screen.height != wantH))
                { Finish(false, $"window {Screen.width}x{Screen.height}, wanted {wantW}x{wantH}"); return; }
                if (_shot.Length == 0) { Finish(true, "window logged"); return; }
                ShowPrompt();
                _phase = Phase.Shot;
                _shotFrames = 0;
                return;
            }
            if (_phase == Phase.Shot && ++_shotFrames == 3)
            {
                ScreenCapture.CaptureScreenshot(_shot);
                Debug.Log($"ffx: display: load prompt shot {_shot}");
                _phase = Phase.ShotWait;
                _shotFrames = 0;
            }
            else if (_phase == Phase.ShotWait && ++_shotFrames > 8)
                Finish(File.Exists(_shot), File.Exists(_shot) ? "window logged, load prompt shot" : "the shot was not written");
        }

        private void ShowPrompt()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = settings;
            var root = doc.rootVisualElement;
            root.style.flexGrow = 1;
            var theme = Resources.Load<StyleSheet>("ffxu");
            if (theme != null) root.styleSheets.Add(theme);
            var page = new AnywhereLoadView();
            root.Add(page);
            page.Present(new[] { new SaveEntry { id = "1", label = "Besaid" } });
            page.Submit();
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done) return;
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: display {(ok ? "PASS" : "FAIL")}: {detail}");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
