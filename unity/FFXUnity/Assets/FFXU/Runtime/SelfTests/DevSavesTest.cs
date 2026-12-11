#nullable enable
using System;
using System.IO;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-dev-saves</c> with <c>--devsave=N</c>: the F12 panel's "Save now" (<see cref="Ui.SaveNow"/>) in
    /// the field writes one new numbered save of the game's size, in the active book, through the native pack. The run
    /// needs a fresh <c>--data-dir</c>; it never touches any other save folder.
    ///
    /// <c>--selftest-dev-panel</c> with <c>--devsave=N</c>: the F12 panel open on Snapshot › Actors stays cheap: over
    /// <see cref="PanelSeconds"/> s in the field, the median frame is under 8 ms more than without the panel and no
    /// frame takes over 50 ms (the owner, 2026-12-04: it took about a second a frame).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class DevSavesTest : MonoBehaviour
    {
        private const double Limit = 180, SettleSeconds = 3, SaveSeconds = 20, PanelSeconds = 6;
        private readonly SelfTestProgress _stall = new("DevSaves");
        private bool _panel;
        private int _panelStage;
        private double _stageAt;
        private readonly System.Collections.Generic.List<float> _closed = new(), _open = new();
        private double _started, _controlSince, _requestedAt;
        private bool _done, _requested;
        private string _folder = "";
        private int _before;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-dev-saves") && !GameSettings.Flag("selftest-dev-panel")) return;
            new GameObject("Developer save check").AddComponent<DevSavesTest>();
        }

        private void Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _panel = GameSettings.Flag("selftest-dev-panel");
            if (GameSettings.Arg("data-dir") == null) Finish(false, "an explicit fresh --data-dir is required");
            else if (GameSettings.Arg("devsave") == null) Finish(false, "pass --devsave=N (a save that starts in the field)");
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > Limit) { Finish(false, _requested ? "no new save appeared" : "never reached free control in the field"); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s
                || Ui.Instance is not { } ui) return;
            string stallStep;
            double stallLimit;
            string stallWait;
            if (_requested)
            {
                stallStep = "dev-save write";
                stallLimit = SaveSeconds + 1; // the specific 20 s check below reports first
                stallWait = "the new numbered save to appear";
            }
            else if (_panel)
            {
                stallStep = $"dev-panel stage {_panelStage}";
                stallLimit = PanelSeconds + 2;
                stallWait = "the panel frame-time measurement to advance";
            }
            else
            {
                stallStep = "dev-save field";
                stallLimit = SettleSeconds + 7;
                stallWait = "free field control before Save now";
            }
            if (_stall.Check(now, stallStep, 0, stallLimit, stallWait))
            { Finish(false, _stall.Message); return; }
            if (!_requested)
            {
                bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused;
                if (!field) { _controlSince = 0; return; }
                if (_controlSince == 0) _controlSince = now;
                if (now - _controlSince < SettleSeconds) return;
                if (_panel) { TickPanel(host, s.Actors.Count, now); return; }
                _folder = game.AnywhereActive ? Path.Combine(Paths.Data, "anywhere")
                    : Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
                _before = Numbered(_folder);
                string reply = ui.SaveNow(game);
                Debug.Log($"ffx selftest: dev saves: Save now -> {reply} (map {s.World.Map}, {_before} numbered saves before)");
                if (reply != "Saving…") { Finish(false, $"Save now refused: {reply}"); return; }
                _requested = true;
                _requestedAt = now;
                return;
            }
            int after = Numbered(_folder);
            if (after == _before + 1)
            {
                var newest = Path.Combine(_folder, $"ffx_{after:D3}");
                long size = File.Exists(newest) ? new FileInfo(newest).Length : -1;
                Finish(size == SaveLibrary.SaveSize, $"Save now wrote {Path.GetFileName(newest)} ({size} bytes); notice: {ui.SaveNotice}");
            }
            else if (after > _before + 1) Finish(false, $"Save now wrote {after - _before} saves");
            else if (now - _requestedAt > SaveSeconds) Finish(false, $"no new save after {SaveSeconds} s; notice: {ui.SaveNotice}");
        }

        /// <summary>Frame times with the panel closed, then open on Snapshot › Actors, <see cref="PanelSeconds"/> s each.</summary>
        private void TickPanel(GameHost host, int actors, double now)
        {
            var overlay = host.GetComponent<StateOverlay>();
            if (overlay == null) { Finish(false, "no F12 panel on the game host"); return; }
            if (_panelStage == 0) { _panelStage = 1; _stageAt = now; return; }
            float ms = Time.unscaledDeltaTime * 1000;
            if (_panelStage == 1)
            {
                _closed.Add(ms);
                if (now - _stageAt < PanelSeconds) return;
                overlay.ShowSnapshot("Actors");
                _panelStage = 2; _stageAt = now;
                return;
            }
            if (now - _stageAt < .5) return; // the panel's first build
            _open.Add(ms);
            if (now - _stageAt < PanelSeconds + .5) return;
            _closed.Sort(); _open.Sort();
            float closed = _closed[_closed.Count / 2], open = _open[_open.Count / 2], worst = _open[_open.Count - 1];
            string note = $"{actors} actors; median frame {closed:F1} ms closed, {open:F1} ms open, worst open {worst:F1} ms; page {overlay.ShownLength} chars";
            Finish(open - closed < 8 && worst < 50 && overlay.ShownLength > 0, note);
        }

        /// <summary>The numbered saves (ffx_001 and up) in a book's folder.</summary>
        private static int Numbered(string folder)
        {
            if (!Directory.Exists(folder)) return 0;
            int count = 0;
            foreach (var path in Directory.EnumerateFiles(folder, "ffx_*"))
            {
                var name = Path.GetFileName(path);
                if (name.Length == 7 && int.TryParse(name.AsSpan(4), out int slot) && slot > 0) count++;
            }
            return count;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} ({(_panel ? "dev panel" : "dev saves")}: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
