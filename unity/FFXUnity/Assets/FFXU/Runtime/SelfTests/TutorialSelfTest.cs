// FFXU (lane B196, aeon-tutorial): the story tutorial check. Reaches a tutorial from a developer save (by default the
// aeon tutorial after Belgemine's duel on the Moonflow's south bank), then plays it through, skips it with the
// "Skip tutorial" control, or lets the default-on auto-skip end it, and logs one state line to compare the three.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-tutorial=play|skip|auto --devsave=47 --battle-win [--tutorial-map=0x4b] [--tutorial-entrance=0]
    /// [--tutorial-worker=11] [--tutorial-shots=DIR] [--tutorial-cost=S]</c>. Jumps to the map (unless the save is
    /// there), talks to the worker until the game's tutorial controller (menu slot 0x16) opens, answering dialogue with
    /// Confirm (the duel's offer picks its first answer, the duel itself is won by <c>--battle-win</c>), then:
    /// <c>play</c> answers the tutorial's own steps (Confirm, Cancel when a step waits on it); <c>skip</c> presses
    /// "Skip tutorial"; <c>auto</c> presses nothing (run it with <c>--tutorial-skip=on</c>, the Settings row's switch).
    /// While the tutorial runs it counts frames where nothing of FFXU's draws the step (a blank tutorial), takes a
    /// picture at each step, and at the end logs <c>ffx selftest tutorial: STATE ...</c> (story, map, gil, items, key
    /// items, members' AP and commands) to diff between modes.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class TutorialSelfTest : MonoBehaviour
    {
        private const int Confirm = CutsceneSkip.ConfirmScan;
        private const int Cancel = PcMenuRouting.CancelScan;
        private const double BlankGraceSeconds = 0.5;
        private const double BlankLimitSeconds = 1.0;
        private const int MaxShots = 60;

        private enum Phase { Arrive, Jump, Approach, Tutorial, After, Done }

        private string _mode = "play";
        private string? _shots;
        private int _map, _entrance, _worker;
        private double _costSeconds, _skipAfterSeconds;
        private float _uiScale;
        private bool _uiScaleApplied;
        private Phase _phase;
        private double _started, _phaseAt, _nextTap, _nextTalk, _tutorialAt, _probeAt, _stableAt, _skipRetryAt, _readyAt, _idleSince, _nextStatus;
        private ulong _probe;
        private int _talks, _taps, _cancels, _shotsTaken, _steps, _jumpTries;
        private int _blankFrames;
        private double _blankSeconds, _blankLongest, _blankRun;
        private bool _finish, _skipStarted, _fieldCostDone, _pageCostDone, _measuring;
        private CutsceneSkip.TriggerResult _skipResult = CutsceneSkip.TriggerResult.Ignored;
        private string _lastLine = "", _lastPage = "";
        private readonly SelfTestProgress _stall = new("Tutorial");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-tutorial") || GameSettings.Arg("selftest-tutorial") != null)
                new GameObject("Tutorial check").AddComponent<TutorialSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-tutorial") ?? "play").ToLowerInvariant();
            if (_mode is not ("play" or "skip" or "auto")) _mode = "play";
            _map = Number(GameSettings.Arg("tutorial-map"), 0x4b);
            _entrance = Number(GameSettings.Arg("tutorial-entrance"), 0);
            _worker = Number(GameSettings.Arg("tutorial-worker"), 11);
            _costSeconds = Math.Min(20, Math.Max(0, GameSettings.Int("tutorial-cost", 0)));
            _skipAfterSeconds = Math.Min(60, Math.Max(0, GameSettings.Int("tutorial-skip-after", 0)));
            int uiScalePct = GameSettings.Int("tutorial-ui-scale", 0);
            if (uiScalePct >= 80 && uiScalePct <= 130) _uiScale = uiScalePct / 100f;
            string? shots = GameSettings.Arg("tutorial-shots");
            _shots = shots == null ? null : Path.IsPathRooted(shots) ? Path.GetFullPath(shots) : Path.Combine(Paths.Data, shots);
            _started = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"ffx selftest tutorial: mode {_mode} map 0x{_map:x} entrance {_entrance} worker {_worker} " +
                $"shots {_shots ?? "(none)"} cost {_costSeconds}s skipAfter {_skipAfterSeconds}s look {GameSettings.Arg("look") ?? "(saved)"}");
        }

        private static int Number(string? text, int fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            if (text!.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(text.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out int h) ? h : fallback;
            return int.TryParse(text, out int d) ? d : fallback;
        }

        private void LateUpdate()
        {
            if (_finish || _measuring || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (_uiScale > 0 && !_uiScaleApplied)
            {
                _uiScaleApplied = true;
                UserSettings.Current.UiScale = _uiScale;
                ui.SetScale(_uiScale);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 300)) { Finish(false, $"timeout in {_phase}"); return; }
            var s = host.View.Current;
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;
            if (_stall.Check(now, (int)_phase, s.Update, "the game to run (game update)")) { Finish(false, _stall.Message); return; }

            bool tutorial = CutsceneSkip.TutorialActive(s) || CutsceneSkip.TutorialGridOpen(s);
            if (tutorial) CountBlank(ui, s, now);
            LogLine(s, ui, tutorial);

            switch (_phase)
            {
                case Phase.Arrive:
                    if (!FieldReady(s)) { _stableAt = 0; return; }
                    if (s.World.Map == _map) { Enter(Phase.Approach, now); return; }
                    // the room's opening fade and effects refuse a jump: wait for 2 s of field control, retry a refusal
                    if (_stableAt == 0) { _stableAt = now; return; }
                    if (now - _stableAt < 2 + _jumpTries) return;
                    _stableAt = 0;
                    if (!game.RequestMapJump(_map, _entrance))
                    {
                        string why = game.LastError;
                        if (++_jumpTries < 6) { Debug.Log($"ffx selftest tutorial: jump refused ({why}), retrying"); return; }
                        Finish(false, $"the game refused the jump to map 0x{_map:x}: {why}");
                        return;
                    }
                    Debug.Log($"ffx selftest tutorial: jump from map 0x{s.World.Map:x} story {s.World.Story} to 0x{_map:x},{_entrance}");
                    Enter(Phase.Jump, now);
                    return;
                case Phase.Jump:
                    if (s.World.Map == _map) { Enter(Phase.Approach, now); return; }
                    foreach (string r in game.RequestResults())
                    {
                        Debug.Log("ffx selftest tutorial: request result: " + r);
                        // the game thread refused (a fade, an effect): ask again once the field settles
                        if (r.StartsWith("err ", StringComparison.Ordinal) && ++_jumpTries < 6) Enter(Phase.Arrive, now);
                    }
                    if (now - _phaseAt > 30) Finish(false, $"the jump to map 0x{_map:x} did not arrive");
                    return;
                case Phase.Approach:
                    if (tutorial) { StartTutorial(s, ui, now); return; }
                    if (_costSeconds > 0 && !_fieldCostDone && FieldReady(s) && now - _phaseAt > 3)
                    {
                        _fieldCostDone = true;
                        StartCoroutine(MeasureCost("field", ui));
                        return;
                    }
                    Advance(host, game, s, now);
                    if (now >= _nextStatus)
                    {
                        _nextStatus = now + 5;
                        var st = new StringBuilder();
                        st.Append($"ffx selftest tutorial: approach control={s.World.PlayerControl} battle={s.World.Battle}");
                        st.Append($" mapChange={s.World.MapChange} loading={s.World.SceneLoading} mask=0x{s.Menus.MainMask:x}");
                        foreach (var m in s.Messages)
                            if (m.State != 0) st.Append($" [w{m.Window} st{m.State} len{m.Text.Length}]");
                        st.Append(" workers ").Append(WorkersLine(game));
                        Debug.Log(st.ToString());
                    }
                    // The event's duel, room loads and dialogue are progress: only time with the field idle counts.
                    if (!FieldReady(s) || AnyWaiting(s) || (s.Menus.MainMask & ResultsBit) != 0) _idleSince = now;
                    else if (_idleSince == 0) _idleSince = now;
                    if (now - _idleSince > 60 || now - _phaseAt > 600)
                        Finish(false, $"no tutorial after {_talks} talks and {_taps} taps (story {s.World.Story})");
                    return;
                case Phase.Tutorial:
                    TutorialTick(host, ui, s, now, tutorial);
                    return;
                case Phase.After:
                    if (tutorial) { _stableAt = 0; if (_mode == "play") TutorialTick(host, ui, s, now, true); return; }
                    if (AnyWaiting(s))
                    {
                        _stableAt = 0;
                        if (now >= _nextTap) { host.TapUpdates(Confirm, 2); _taps++; _nextTap = now + 0.6; }
                        return;
                    }
                    if (!FieldReady(s)) { _stableAt = 0; return; }
                    if (_stableAt == 0) { _stableAt = now; return; }
                    if (now - _stableAt < 2) return;
                    Enter(Phase.Done, now);
                    FinishRun(ui, s);
                    return;
            }
        }

        private void Enter(Phase phase, double now)
        {
            _phase = phase;
            _phaseAt = now;
            _nextTap = now + 0.5;
            Debug.Log($"ffx selftest tutorial: phase {phase}");
        }

        /// <summary>Before the tutorial: answer dialogue, and talk to the worker whenever the player has control.</summary>
        private void Advance(GameHost host, FFXU.Interop.FfxGame game, Snapshot s, double now)
        {
            if (s.World.Battle || s.World.MapChange || s.World.SceneLoading) return;
            bool results = (s.Menus.MainMask & ResultsBit) != 0; // the duel's results screen waits on Confirm
            if (AnyWaiting(s) || results)
            {
                if (now < _nextTap) return;
                if (CutsceneSkip.HasChoice(s)) Debug.Log("ffx selftest tutorial: answering a choice with its first answer");
                host.TapUpdates(Confirm, 2);
                _taps++;
                _nextTap = now + 0.6;
                return;
            }
            if (!FieldReady(s)) { _readyAt = 0; return; }
            if (_readyAt == 0) _readyAt = now;
            if (now - _readyAt < 3 || now < _nextTalk) return; // the room's first frames: a talk then can start nothing
            _nextTalk = now + 8;
            _talks++;
            if (!game.PickupTestTalk(_worker)) Debug.Log($"ffx selftest tutorial: talk to worker {_worker} refused: {game.LastError}");
            else Debug.Log($"ffx selftest tutorial: talk {_talks} to worker {_worker} (story {s.World.Story})");
            Debug.Log("ffx selftest tutorial: workers " + WorkersLine(game));
            if (_talks <= 2)
            {
                var sb = new StringBuilder("ffx selftest tutorial: actors");
                foreach (var a in s.Actors)
                    sb.Append($" [{a.Slot} 0x{a.Id:x} {a.Model} ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F0}) h{a.Hidden}]");
                Debug.Log(sb.ToString());
            }
        }

        private byte[] _workers = new byte[4096];

        /// <summary>Where the talk worker and the event worker it calls stand (ATLW records, for a stuck approach).</summary>
        private string WorkersLine(FFXU.Interop.FfxGame game)
        {
            int n = game.AtelWorkersInto(ref _workers);
            if (n < 16) return "(none)";
            int count = BitConverter.ToInt32(_workers, 12);
            var sb = new StringBuilder();
            for (int i = 0; i < count && 16 + i * 24 + 24 <= n; i++)
            {
                int o = 16 + i * 24;
                int index = BitConverter.ToUInt16(_workers, o + 4);
                if (_workers[o] != 0 || (index != _worker && index != 16 && index != 0 && index != 15)) continue;
                if (BitConverter.ToUInt16(_workers, o + 6) <= 1 && index != _worker) continue; // idle (init or wait forever)
                sb.Append($"w{index} lv{_workers[o + 1]} e{BitConverter.ToUInt16(_workers, o + 6)} wait{_workers[o + 2]}"
                    + $" f{_workers[o + 3]:x} off{BitConverter.ToUInt32(_workers, o + 12):x}; ");
            }
            return sb.Length == 0 ? $"(no match in {count})" : sb.ToString();
        }

        private void StartTutorial(Snapshot s, Ui ui, double now)
        {
            _tutorialAt = now;
            _probeAt = now;
            _probe = Probe(s, ui);
            Debug.Log($"ffx selftest tutorial: tutorial open, mainMask=0x{s.Menus.MainMask:x} story {s.World.Story} map 0x{s.World.Map:x}");
            Enter(Phase.Tutorial, now);
            _nextTap = now + 1.5; // let the first step draw before anything is pressed
            Shot(ui, "tutorial-open");
        }

        private void TutorialTick(GameHost host, Ui ui, Snapshot s, double now, bool tutorial)
        {
            ulong probe = Probe(s, ui);
            if (probe != _probe)
            {
                _probe = probe;
                _probeAt = now;
                _steps++;
                Shot(ui, $"step-{_steps:D2}");
            }
            if (!tutorial)
            {
                Debug.Log($"ffx selftest tutorial: tutorial closed after {now - _tutorialAt:F1}s, {_steps} steps, {_taps} taps, {_cancels} cancels, skipping={ui.Pause.Skipping}, lastStop={ui.Pause.LastSkipStop}");
                if (_phase == Phase.Tutorial) Enter(Phase.After, now);
                return;
            }
            if (_costSeconds > 0 && !_pageCostDone && now - _tutorialAt > 1 && ui.Field.AnyPageOpen)
            {
                _pageCostDone = true;
                StartCoroutine(MeasureCost("tutorial", ui));
                return;
            }
            if (now - _tutorialAt > 150) { Finish(false, $"the tutorial ran {now - _tutorialAt:F0}s ({_mode})"); return; }
            switch (_mode)
            {
                case "skip":
                    if (_skipStarted) break;
                    if (_skipAfterSeconds > 0 && now - _tutorialAt < _skipAfterSeconds)
                    {
                        // advance the tutorial until the requested mid-tutorial moment before skipping
                        if (now >= _nextTap && AnyWaiting(s))
                        {
                            host.TapUpdates(Confirm, 2);
                            _taps++;
                            _nextTap = now + 0.8;
                        }
                        break;
                    }
                    if (now < _nextTap) break;
                    if (now >= _skipRetryAt)
                    {
                        _skipRetryAt = now + 1;
                        var button = SkipTutorialButton.Instance;
                        if (button == null) { Finish(false, "no Skip tutorial button"); return; }
                        Debug.Log($"ffx selftest tutorial: button visible={button.IsVisible} before the press (elapsed={now - _tutorialAt:F1}s)");
                        _skipResult = button.Skip();
                        Debug.Log($"ffx selftest tutorial: Skip tutorial pressed: {_skipResult}");
                        if (_skipResult == CutsceneSkip.TriggerResult.Started) _skipStarted = true;
                        else if (now - _tutorialAt > _skipAfterSeconds + 20) { Finish(false, $"Skip tutorial never started ({_skipResult})"); return; }
                    }
                    break;
                case "auto":
                    if (ui.Pause.Skipping && !_skipStarted) { _skipStarted = true; Debug.Log("ffx selftest tutorial: auto-skip started"); }
                    if (!_skipStarted && now - _tutorialAt > SkipTutorialButton.AutoRetrySeconds + 5)
                    { Finish(false, "the auto-skip never started (run with --tutorial-skip=on)"); return; }
                    break;
                default:
                    if (now < _nextTap) break;
                    _nextTap = now + 0.8;
                    if (now - _probeAt > 6 && !AnyWaiting(s))
                    {
                        host.TapUpdates(Cancel, 2);
                        _cancels++;
                        _probeAt = now; // one Cancel per quiet spell
                        Debug.Log("ffx selftest tutorial: step quiet for 6 s, tapping Cancel");
                    }
                    else
                    {
                        host.TapUpdates(Confirm, 2);
                        _taps++;
                    }
                    break;
            }
            if (now - _probeAt > 30) Finish(false, $"no tutorial progress for 30 s ({_mode})");
        }

        /// <summary>A blank tutorial frame: the controller runs, the game is in the field, and no FFXU page draws.</summary>
        private void CountBlank(Ui ui, Snapshot s, double now)
        {
            bool drawn = ui.Field.AnyPageOpen || ui.Field.SphereGridOpen || ui.Pause.Skipping;
            bool field = !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading && !s.Menus.EscMenu;
            if (drawn || !field || now - _tutorialAt < BlankGraceSeconds || _tutorialAt == 0)
            {
                _blankRun = 0;
                return;
            }
            _blankFrames++;
            _blankSeconds += Time.unscaledDeltaTime;
            _blankRun += Time.unscaledDeltaTime;
            if (_blankRun > _blankLongest) _blankLongest = _blankRun;
            if (_blankFrames == 1) { Debug.Log($"ffx selftest tutorial: BLANK tutorial frame, mainMask=0x{s.Menus.MainMask:x}"); Shot(ui, "blank"); }
        }

        private ulong Probe(Snapshot s, Ui ui)
        {
            ulong h = 14695981039346656037UL;
            void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }
            Mix(s.Menus.MainMask); Mix(s.SphereGrid.Open ? 1UL : 0UL);
            foreach (var m in s.Messages) { Mix(m.Window); Mix(m.State); Mix((ulong)m.Text.Length); }
            if (Extra(ui) is { } st)
            {
                Mix(st.Slot); Mix(st.Focus); Mix((ulong)(st.Cursor + 1)); Mix((ulong)st.RowCount); Mix((ulong)st.HelpLength);
                Mix((ulong)(st.TutoChoice + 1));
            }
            return h;
        }

        /// <summary>The newest native extra-menus record as the open page read it (null when none of those is open).</summary>
        private static ExtraMenusState? Extra(Ui ui)
        {
            foreach (var p in ui.Field.Pages)
                if (p is ExtraMenuPage e && e.Open) return e.State;
                else if (p is ExtraStyledPage x && x.Open) return x.State;
            return null;
        }

        private void LogLine(Snapshot s, Ui ui, bool tutorial)
        {
            if (!tutorial && _phase != Phase.Tutorial) return;
            var sb = new StringBuilder();
            sb.Append($"mainMask=0x{s.Menus.MainMask:x} control={s.World.PlayerControl} skipping={ui.Pause.Skipping}");
            foreach (var p in ui.Field.Pages)
                if (p.Open) sb.Append($" page={p.Title}");
            if (Extra(ui) is { } st)
                sb.Append($" slot={st.Slot} focus={st.Focus} cursor={st.Cursor} rows={st.RowCount} tutoChoice={st.TutoChoice} tutorial={st.Tutorial}");
            foreach (var m in s.Messages)
                if (m.State != 0) sb.Append($" [w{m.Window} st{m.State} mode=0x{m.Mode:x} ch{m.Choice} len{m.Text.Length}]");
            string line = sb.ToString();
            if (line == _lastLine) return;
            _lastLine = line;
            Debug.Log($"ffx selftest tutorial: update={s.Update} {line}");
            string page = "";
            foreach (var p in ui.Field.Pages)
                if (p.Open && p is FieldMenuPage fp) page = $"{fp.Built.Title} | {fp.Built.Text.Replace("\n", " / ")} | {string.Join(" ; ", fp.Built.Values)}";
                else if (p.Open && p is ExtraStyledPage x) page = x.Summary;
            if (page.Length != 0 && page != _lastPage)
            {
                _lastPage = page;
                Debug.Log("ffx selftest tutorial: page " + page);
            }
        }

        /// <summary>The battle results screen's menu slot (0x11).</summary>
        private const uint ResultsBit = 1u << 0x11;

        private static bool AnyWaiting(Snapshot s)
        {
            foreach (var m in s.Messages)
                if (m.State == 2 && m.Text.Length > 0) return true;
            return false;
        }

        private static bool FieldReady(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        /// <summary>The state a tutorial must leave alone: compare these lines between play, skip and auto.</summary>
        internal static string StateLine(Snapshot s)
        {
            var sb = new StringBuilder();
            sb.Append($"story={s.World.Story} map=0x{s.World.Map:x} gil={s.Save.Gil} mainCursor={s.Menus.MainCursor} party=");
            foreach (byte b in s.Save.Frontline) sb.Append(b.ToString("x2"));
            sb.Append('/');
            foreach (byte b in s.Save.Backline) sb.Append(b.ToString("x2"));
            sb.Append(" items=");
            foreach (var i in s.Save.Items) if (i.Id != 0xff && i.Count != 0) sb.Append($"{i.Id:x}x{i.Count},");
            sb.Append(" key=");
            foreach (byte b in s.Save.KeyItems) sb.Append(b.ToString("x2"));
            sb.Append(" shared=");
            foreach (byte b in s.Save.SharedCommands) sb.Append(b.ToString("x2"));
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined) continue;
                sb.Append($" m{m.Index}:hp{m.MaxHp}/mp{m.MaxMp}/ap{m.Ap}/{m.TotalAp}/w{m.Weapon:x2}a{m.Armour:x2}g{m.WeaponGear.Id:x4}:{m.WeaponGear.NameId:x4}/od{m.OverdriveMode:x2}:{m.OverdriveModes:x}/st");
                foreach (byte b in m.Stats) sb.Append(b.ToString("x2"));
                sb.Append("/cmd");
                foreach (byte b in m.Commands) sb.Append(b.ToString("x2"));
            }
            return sb.ToString();
        }

        private void FinishRun(Ui ui, Snapshot s)
        {
            Debug.Log("ffx selftest tutorial: STATE " + StateLine(s));
            Debug.Log($"ffx selftest tutorial: blank frames={_blankFrames} seconds={_blankSeconds:F3} longest={_blankLongest:F3}; " +
                $"steps={_steps} taps={_taps} cancels={_cancels} skip={_skipResult} skipStarted={_skipStarted}; " +
                $"page renders={ExtraMenuPage.Renders} mean={(ExtraMenuPage.Renders == 0 ? 0 : ExtraMenuPage.RenderMs / ExtraMenuPage.Renders):F4}ms");
            Shot(ui, "after");
            if (_tutorialAt == 0) { Finish(false, "the tutorial never opened"); return; }
            if (_blankLongest > BlankLimitSeconds) { Finish(false, $"a tutorial step was blank for {_blankLongest:F2}s"); return; }
            if (_mode == "skip" && !_skipStarted) { Finish(false, "the skip never started"); return; }
            if (_mode == "auto" && !_skipStarted) { Finish(false, "the auto-skip never started"); return; }
            if ((_mode == "skip" || _mode == "auto") && ui.Pause.Skipping) { Finish(false, "the tutorial skip did not stop after the tutorial closed"); return; }
            if (_mode == "play" && _skipStarted) { Finish(false, "a skip started in a played run"); return; }
            Finish(true, $"tutorial {_mode} complete");
        }

        private IEnumerator MeasureCost(string label, Ui ui)
        {
            _measuring = true;
            QualitySettings.vSyncCount = 0;
            int savedRate = Application.targetFrameRate;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            var gc = Recorder(ProfilerCategory.Memory, "GC Allocated In Frame");
            var timings = new FrameTiming[1];
            var mainMs = new List<double>(4096);
            var renderMs = new List<double>(4096);
            var gpuMs = new List<double>(4096);
            var gapMs = new List<double>(4096);
            var gcBytes = new List<double>(4096);
            long ticks0 = ExtraMenuPage.RenderTicks;
            int renders0 = ExtraMenuPage.Renders;
            try
            {
                double warm = Time.realtimeSinceStartupAsDouble + 1;
                while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    gapMs.Add(Time.unscaledDeltaTime * 1000.0);
                    double m = Last(main), w = Math.Max(Math.Max(Last(wait), Last(gfxWait)), 0);
                    if (m > 0) mainMs.Add(Math.Max(0, m - w));
                    double r = Last(render);
                    if (r > 0) renderMs.Add(r);
                    double g = Last(gpu);
                    if (g <= 0)
                    {
                        FrameTimingManager.CaptureFrameTimings();
                        if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                    }
                    if (g > 0) gpuMs.Add(g);
                    if (gc.Valid && gc.Count > 0) gcBytes.Add(gc.LastValue);
                }
                int renders = ExtraMenuPage.Renders - renders0;
                double pageMs = (ExtraMenuPage.RenderTicks - ticks0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                double pageMean = renders == 0 ? 0 : pageMs / renders;
                Debug.Log($"ffx selftest tutorial: cost {label} frames={gapMs.Count} pageOpen={ui.Field.AnyPageOpen}: " +
                    $"mainWork {Stat(mainMs)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, gap {Stat(gapMs)}, gc {StatBytes(gcBytes)}; page renders={renders} " +
                    FormattableString.Invariant($"mean={pageMean:F4}ms") +
                    $" ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
            }
            finally
            {
                main.Dispose(); wait.Dispose(); gfxWait.Dispose(); render.Dispose(); gpu.Dispose(); gc.Dispose();
                Application.targetFrameRate = savedRate;
                _measuring = false;
            }
        }

        private static ProfilerRecorder Recorder(string name) => Recorder(ProfilerCategory.Render, name);

        private static ProfilerRecorder Recorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name, 1); }
            catch (ArgumentException) { return default; }
        }

        private static double Last(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private static string StatBytes(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            double sum = 0;
            foreach (double v in values) sum += v;
            values.Sort();
            double p95 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(0.95 * values.Count) - 1)];
            return FormattableString.Invariant($"mean {sum / values.Count:F0} p95 {p95:F0} B");
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            double sum = 0;
            foreach (double v in values) sum += v;
            values.Sort();
            double p95 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(0.95 * values.Count) - 1)];
            return FormattableString.Invariant($"mean {sum / values.Count:F3} p95 {p95:F3} ms");
        }

        private void Shot(Ui ui, string name)
        {
            if (_shots == null || _shotsTaken >= MaxShots) return;
            _shotsTaken++;
            string look = FFXU.Runtime.Looks.LiveLook.Label.ToLowerInvariant();
            StartCoroutine(Capture(Path.Combine(_shots, $"{_mode}-{look}-{_shotsTaken:D2}-{name}.png")));
        }

        private static IEnumerator Capture(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log("ffx selftest tutorial: picture " + path);
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest tutorial: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
