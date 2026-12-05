// FFXU (lane B29, message-text): Al Bhed lines as the game draws them, on a developer save.
#nullable enable
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-albhed --devsave=N --language=en --assume-focus [--albhed-shots=DIR] [--albhed-lines=K]
    /// [--albhed-seconds=S] [--albhed-watch]</c>: plays
    /// the save's scene, confirming each message the game waits on, and logs every window the game marks Al Bhed
    /// (<c>ffxu_message_windows</c>) with the letters known, the text FFXU draws and the text as stored (English). It
    /// passes after K Al Bhed lines (default 2) whose drawn text differs from the stored one where letters are unknown,
    /// with a picture of each; it fails when a line is drawn as stored with letters unknown, when the game stops
    /// updating for 5 s, and after 150 s of the scene.
    /// </summary>
    internal sealed class AlBhedTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private readonly MessageWindows _windows = new();
        private readonly HashSet<string> _seen = new();
        private double _progress, _nextTap, _deadline;
        private uint _lastUpdate;
        private int _lines, _want;
        private string _dir = "";
        private bool _done, _watch, _trace;
        private readonly Dictionary<int, string> _traced = new();
        private double _nextTraceShot;
        private int _traceShots;
        private double _seconds;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-albhed")) new GameObject("Al Bhed check").AddComponent<AlBhedTest>();
        }

        private void Start()
        {
            _want = GameSettings.Int("albhed-lines", 2);
            // --albhed-watch: only look (another check drives the scene, e.g. --selftest-pose --pose-tap --pose-fight)
            _watch = GameSettings.Flag("albhed-watch");
            _seconds = GameSettings.Int("albhed-seconds", 150);
            // --albhed-trace: every change of a window's game state, its TO window and what FFXU draws (a stale line)
            _trace = GameSettings.Flag("albhed-trace");
            string arg = GameSettings.Arg("albhed-shots") ?? "albhed";
            _dir = Path.GetFullPath(Path.IsPathRooted(arg) ? arg : Path.Combine(Paths.Data, arg));
            Directory.CreateDirectory(_dir);
            _progress = Time.realtimeSinceStartupAsDouble + 150; // the boot and the developer save
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _progress > StallSeconds) { Finish(false, $"stuck {StallSeconds:F0} s after {_lines} Al Bhed line(s)"); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.StartupPackPending || host.View.Current is not { } s) return;
            // the game running is progress (a frozen game is not); the scene gets 150 s in all
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progress = now; }
            if (_deadline == 0) _deadline = now + _seconds;
            if (now > _deadline) { Finish(false, $"only {_lines} Al Bhed line(s) in {_seconds:F0} s"); return; }
            if (_trace) Trace(ui, s, game, now);
            if (s.World.MapLoading || s.Messages.Count == 0) return;
            if (!game.ReadMessageWindows(s.Update, _windows)) return;
            foreach (var m in s.Messages)
            {
                if (m.Window >= MessageWindows.Count || m.State != 2) continue;
                var frame = _windows.Frames[m.Window];
                string raw = ui.GameText.Message(s, m);
                string drawn = MessageView.Clean(raw);
                string stored = MessageView.Clean(ui.GameText.Decoded(m.Text));
                string key = $"{m.Window}:{stored}";
                if (!_seen.Add(key)) continue;
                Debug.Log($"ffx: albhed: window {m.Window} al-bhed {frame.AlBhed} letters 0x{_windows.AlBhedLetters:x7}"
                    + $"{(_windows.AlBhedForced ? " (forced)" : "")}: drawn \"{drawn.Replace('\n', ' ')}\" raw \"{raw.Replace('\n', ' ')}\" stored \"{stored.Replace('\n', ' ')}\"");
                if (!frame.AlBhed) continue;
                bool allKnown = _windows.AlBhedLetters == 0x03ff_ffff;
                if (!allKnown && drawn == stored && HasLetters(stored))
                { Finish(false, $"an Al Bhed line is drawn as stored with letters unknown: \"{stored}\""); return; }
                _lines++;
                ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"albhed-{_lines}.png"));
                if (_lines >= _want) { Finish(true, $"{_lines} Al Bhed line(s) translated as the game draws them"); return; }
            }
            // confirm a waiting message, as a player does, so the scene goes on
            if (!_watch && now >= _nextTap && s.Messages.Exists(m => m.State == 2 && (m.Mode & 0x10) != 0))
            {
                host.TapUpdates(0x1c);
                _nextTap = now + 0.8;
            }
        }

        /// <summary>
        /// <c>--albhed-trace</c>: a line for each window whose game state, TO window or drawn text changed (the drawn
        /// one is FFXU's: <see cref="MessageView.DrawnForTest"/>), and in battle a picture every 5 s.
        /// </summary>
        private void Trace(Ui ui, FFXU.Api.Snapshot s, FfxGame game, double now)
        {
            game.ReadMessageWindows(s.Update, _windows);
            var present = new HashSet<int>();
            foreach (var m in s.Messages)
            {
                present.Add(m.Window);
                var f = m.Window < MessageWindows.Count ? _windows.Frames[m.Window] : default;
                string text = MessageView.Clean(ui.GameText.Message(s, m)).Replace('\n', ' ');
                if (text.Length > 60) text = text.Substring(0, 60);
                string key = $"state {m.State} mode {m.Mode:x} to {(f.Known ? $"{f.State}/{f.Openness:F2}" : "-")} text \"{text}\" drawn {ui.Messages.DrawnForTest(m.Window)}";
                if (_traced.TryGetValue(m.Window, out var was) && was == key) continue;
                _traced[m.Window] = key;
                Debug.Log($"ffx: albhed-trace: update {s.Update} battle {s.World.Battle} window {m.Window}: {key}");
            }
            foreach (int w in new List<int>(_traced.Keys))
                if (!present.Contains(w))
                {
                    _traced.Remove(w);
                    Debug.Log($"ffx: albhed-trace: update {s.Update} window {w} gone from the game, drawn {ui.Messages.DrawnForTest(w)}");
                }
            if (s.World.Battle && now >= _nextTraceShot && _traceShots < 40)
            {
                _nextTraceShot = now + 5;
                ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"trace-{++_traceShots:D2}-u{s.Update}.png"));
            }
        }

        private static bool HasLetters(string text)
        {
            foreach (char c in text) if (char.IsLetter(c)) return true;
            return false;
        }

        private void Finish(bool ok, string detail)
        {
            _done = true;
            string line = $"ffx selftest: albhed {(ok ? "PASS" : "FAIL")}: {detail} (pictures in {_dir})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Quit(ok));
        }

        private static System.Collections.IEnumerator Quit(bool ok)
        {
            yield return new WaitForSecondsRealtime(1f); // the last picture is written at the frame's end
            Application.Quit(ok ? 0 : 1);
        }
    }
}
