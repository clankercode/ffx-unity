using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B16 (pickup-toasts): <c>--selftest-pickup --devsave=6 [--pickup-worker=16] [--pickups=toast|classic]
    /// [--pickup-shots=DIR]</c>. Waits for field control on Besaid's beach, then asks the chest (worker 16 of
    /// <c>bsil0000</c>: treasure 9, two Antidotes, item 0x200a) for its talk entry, as a confirm press next to it does. Logs
    /// the update the pickup window opened in, the update its window closed and the update the player has control
    /// again; on Classic it presses confirm the moment the window is fully shown, as a player who presses at once.
    /// Checks the inventory gained what the treasure gives, then asks again: an opened chest gives nothing. With
    /// <c>--pickup-shots</c> it then adds two more toasts and takes the one-row and three-row pictures. With
    /// <c>--pickup-bench --pc-menu-metrics</c> (a GPU run) it ends with four 2.4 s windows, the feed empty and with three
    /// rows alternately, and logs each window's frame, UI panel and GPU time ("ffx pickup bench:").
    /// </summary>
    internal sealed class PickupSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x2e; // the game's confirm key (C)
        private readonly SelfTestProgress _stall = new("Pickup");
        private double _started, _settled, _askedAt, _stage;
        private int _phase, _worker, _beforeCount, _windowUpdate = -1, _closedUpdate = -1, _controlUpdate = -1, _askUpdate;
        private uint _beforeGil;
        private bool _done, _toast, _shot1, _added;
        private uint _pressedAt;
        private string _firstName = "", _keyName = "";
        private int _beforeCount2 = -1;
        private string _shots;
        private readonly StringBuilder _log = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-pickup")) new GameObject("Pickup check").AddComponent<PickupSelfTest>();
        }

        private void Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _worker = GameSettings.Int("pickup-worker", 16);
            _shots = GameSettings.Arg("pickup-shots");
            // a relative folder is under the run's data folder (where tools/test-box.sh (not published) fetch finds it)
            if (!string.IsNullOrEmpty(_shots) && !Path.IsPathRooted(_shots)) _shots = Path.Combine(Paths.Data, _shots);
            _toast = PickupToasts.Active;
            if (GameSettings.Arg("devsave") == null) Finish(false, "pass --devsave=N (save 6: Besaid's beach, its chests still closed)");
        }

        private static int Count(Snapshot s, ushort id)
        {
            foreach (var it in s.Save.Items) if (it.Id == id) return it.Count;
            return 0;
        }

        private static bool Free(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && s.Menus.MainMask == 0;

        private static int Open(Snapshot s)
        {
            int n = 0;
            foreach (var m in s.Messages) if (m.State != 0) n++;
            return n;
        }

        private void Update()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 120)) { Finish(false, $"timed out in phase {_phase}; {_log}"); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s || Ui.Instance is not { } ui)
                return;
            // Phase 0 is the developer save/load (a long wait); later phases must keep the game's update moving.
            double limit = _phase == 0 ? SelfTestProgress.BootStallSeconds : 0;
            long motion = _phase == 0 ? 0 : s.Update;
            bool stalled = limit > 0
                ? _stall.Check(now, _phase, motion, limit, "the field with player control (use --devsave=6)")
                : _stall.Check(now, _phase, motion, "the pickup step to advance with the game update");
            if (stalled) { Finish(false, _stall.Message); return; }
            switch (_phase)
            {
                case 0: // free control in the field for 3 s
                    if (Free(s) && s.World.Map != 70)
                    {
                        if (_wrongMap == 0) _wrongMap = now;
                        else if (now - _wrongMap > 5) { Finish(false, $"free in map {s.World.Map}, not Besaid's beach (70): use --devsave=6"); return; }
                    }
                    else _wrongMap = 0;
                    if (!Free(s) || s.World.Map != 70) { _settled = 0; return; }
                    if (_settled == 0) _settled = now;
                    if (now - _settled < 3) return;
                    _beforeCount = Count(s, 0x200a);
                    _beforeGil = s.Save.Gil;
                    _askUpdate = (int)s.Update;
                    if (!game.PickupTestTalk(_worker)) { Finish(false, "the talk request was refused: " + game.LastError); return; }
                    _log.Append($"asked worker {_worker} at update {s.Update} ({(_toast ? "toast" : "classic")}; antidotes {_beforeCount}, gil {_beforeGil}); ");
                    _askedAt = now; _phase = 1;
                    return;
                case 1: // the window opens (Classic: shown; Toast: claimed and never drawn)
                    if (_windowUpdate < 0 && Open(s) > 0) _windowUpdate = (int)s.Update;
                    if (_toast && s.Update != _checkedUpdate)
                    {
                        // never drawn: every open field window of every snapshot is one the core hides
                        _checkedUpdate = s.Update;
                        uint hidden = game.PickupHidden(s.Update);
                        foreach (var m in s.Messages)
                            if (m.State != 0 && (m.Window >= 32 || (hidden & (1u << m.Window)) == 0))
                            {
                                Finish(false, $"window {m.Window} (state {m.State}) drawn in snapshot {s.Update}: " + _log);
                                return;
                            }
                    }
                    if (_windowUpdate < 0) { if (now - _askedAt > 5) Finish(false, "no message window opened in 5 s (the chest already opened?): " + _log); return; }
                    if (now - _askedAt > 8) { Finish(false, $"no control 8 s after the request (window {_windowUpdate}, closed {_closedUpdate}, open now {Open(s)}): " + _log); return; }
                    if (!_toast)
                    {
                        // Press confirm the moment the text is fully shown (state 2), and again every 10 updates while
                        // the window stays (a first press can only finish the typing).
                        foreach (var m in s.Messages)
                            if (m.State == 2 && (_pressedAt == 0 || s.Update >= _pressedAt + 10))
                            {
                                _pressedAt = s.Update;
                                host.TapUpdates(Confirm, 2);
                                _log.Append($"confirm at update {s.Update}; ");
                                break;
                            }
                    }
                    if (_closedUpdate < 0 && Open(s) == 0) _closedUpdate = (int)s.Update;
                    if (_closedUpdate >= 0 && Free(s))
                    {
                        _controlUpdate = (int)s.Update;
                        _phase = 2; _stage = now;
                    }
                    return;
                case 2: // the one-row picture while the toast shows, then the inventory has what the treasure gives
                    if (_toast && !string.IsNullOrEmpty(_shots) && !_shot1 && now - _stage > 0.3)
                    {
                        Directory.CreateDirectory(_shots);
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shots, "toast-1-row.png"));
                        _shot1 = true;
                    }
                    if (now - _stage < 1) return;
                    int got = Count(s, 0x200a) - _beforeCount;
                    string timing = $"window opened in snapshot {_windowUpdate}, closed in {_closedUpdate}, control in {_controlUpdate} " +
                        $"({_controlUpdate - _windowUpdate} updates after the window; asked at {_askUpdate})";
                    _log.Append(timing).Append($"; antidotes +{got}, gil {(long)s.Save.Gil - _beforeGil:+0;-0}; feed rows {ui.Pickups.Count}");
                    if (ui.Pickups.Count > 0)
                    {
                        _firstName = ui.Pickups[ui.Pickups.Count - 1].Name;
                        _log.Append($" \"{ui.Pickups.RowText(ui.Pickups.Count - 1)}\"");
                    }
                    _log.Append("; ");
                    Debug.Log("ffx pickup check: " + timing);
                    if (got != 2) { Finish(false, "the inventory did not gain two antidotes: " + _log); return; }
                    // The game's own tail after the close (the native's poll, the chest script's last steps) is about
                    // four updates; the toast must add nothing to it (Classic: the read and the press besides).
                    if (_toast && _controlUpdate - _windowUpdate > 8) { Finish(false, "control came back late: " + _log); return; }
                    if (_toast && ui.Pickups.Count == 0) { Finish(false, "no toast: " + _log); return; }
                    if (_toast && !string.IsNullOrEmpty(_shots))
                    {
                        // the beach's other chest (worker 15, a key item) for a second real row
                        if (!game.PickupTestTalk(GameSettings.Int("pickup-second-worker", 15))) { Finish(false, "the second chest's request was refused"); return; }
                        _phase = 3; _stage = now;
                        return;
                    }
                    _phase = 5; _stage = now;
                    return;
                case 3: // the second chest's toast, a gil row, the three-row picture
                    if (!_added)
                    {
                        // the second chest's own toast (a key item row), as soon as it shows
                        int key = -1;
                        for (int i = 0; i < ui.Pickups.Count; i++) if (ui.Pickups[i].Kind == 10) key = i;
                        if (key < 0)
                        {
                            if (now - _stage > 5) Finish(false, "the second chest gave no toast in 5 s: " + _log);
                            return;
                        }
                        if (_keyName.Length == 0)
                        {
                            _keyName = ui.Pickups[key].Name;
                            _log.Append($"second chest: \"{ui.Pickups.RowText(key)}\"; ");
                        }
                        // Wait for the first chest's row to run out (it has under a second left; the key row stays
                        // 5 s), then put the antidotes back fresh with their real name and a staged gil row (no gil
                        // chest on the beach): three rows of three kinds, none about to go.
                        for (int i = 0; i < ui.Pickups.Count; i++)
                            if (ui.Pickups[i].Kind == 2)
                            {
                                if (now - _stage > 8) Finish(false, "the first toast never ran out: " + _log);
                                return;
                            }
                        _added = true;
                        ui.Pickups.Add(2, 0x200a, 2, _firstName, now);
                        ui.Pickups.Add(0, 0, 1000, "", now);
                        _stage = now;
                        return;
                    }
                    if (now - _stage < 0.4) return;
                    if (ui.Pickups.Count < 3) { Finish(false, $"the three-row picture had {ui.Pickups.Count} rows: " + _log); return; }
                    ScreenCapture.CaptureScreenshot(Path.Combine(_shots, "toast-3-rows.png"));
                    _phase = 4; _stage = now;
                    return;
                case 4:
                    if (now - _stage < 0.5) return;
                    _phase = 5; _stage = now;
                    return;
                case 5: // an opened chest gives nothing
                    if (_beforeCount2 < 0)
                    {
                        if (!Free(s)) { if (now - _stage > 5) Finish(false, "no free control 5 s after the second chest: " + _log); return; }
                        _beforeCount2 = Count(s, 0x200a);
                        if (!game.PickupTestTalk(_worker)) { Finish(false, "the repeat talk request was refused"); return; }
                        _stage = now;
                        return;
                    }
                    if (Open(s) > 0) { Finish(false, "the opened chest opened a window again: " + _log); return; }
                    if (now - _stage < 4) return;
                    if (Count(s, 0x200a) != _beforeCount2) { Finish(false, "the opened chest gave again: " + _log); return; }
                    _log.Append("repeat request: nothing given, no window");
                    if (_toast && GameSettings.Flag("pickup-bench") && ui.Pause.Measurements is { } metrics)
                    {
                        // the feed's cost: frame, UI panel and GPU time with it empty and with three rows, alternated
                        QualitySettings.vSyncCount = 0;
                        Application.targetFrameRate = -1;
                        _metrics = metrics;
                        _phase = 6; _stage = now; _bench = 0;
                        return;
                    }
                    Finish(true, _log + (string.IsNullOrEmpty(_shots) || !_toast ? "" : "; pictures in " + _shots));
                    return;
                case 6: // four 2.4 s windows: empty, three rows, empty, three rows
                    if (!_benchOpen)
                    {
                        if (now - _stage < 0.6 || ui.Pickups.Count != 0 && _bench % 2 == 0) return;
                        if (_bench % 2 == 1)
                        {
                            ui.Pickups.Add(2, 0x200a, 2, _firstName, now);
                            ui.Pickups.Add(10, 0xa025, 1, _keyName, now);
                            ui.Pickups.Add(0, 0, 1000, "", now);
                        }
                        _metrics.BeginWindow();
                        _benchOpen = true; _stage = now;
                        return;
                    }
                    if (now - _stage < 2.4) return;
                    string name = _bench % 2 == 0 ? "feed_empty" : "feed_three_rows";
                    var w = _metrics.EndWindow();
                    Debug.Log(w.Format(name).Replace("ffx pc-menu window:", "ffx pickup bench:") + $" rows={ui.Pickups.Count}");
                    _benchOpen = false; _stage = now;
                    if (++_bench < 4) return;
                    Finish(true, _log + "; bench logged" + (string.IsNullOrEmpty(_shots) ? "" : "; pictures in " + _shots));
                    return;
            }
        }

        private int _bench;
        private bool _benchOpen;
        private uint _checkedUpdate;
        private double _wrongMap;
        private PcMenuMeasurements _metrics;

        private void Finish(bool ok, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (pickup: {why})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
