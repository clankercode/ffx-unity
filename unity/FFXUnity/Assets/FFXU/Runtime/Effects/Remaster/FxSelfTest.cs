// FFXU (lane R1, fx-remaster; R1b pyreflies): the recreated effects' self-tests on the real game.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// <c>--selftest-fx-footsteps --devsave=7</c>: walks Tidus up Besaid's beach and checks that each step's classic
    /// effect is replaced. <c>--selftest-fx-pyreflies --devsave=7</c>: starts a battle, wins it with the game's own
    /// boosters (F2, F4) and checks that a fiend's death effect is replaced. Both write pictures to
    /// <c>--shot-dir=</c> (<c>--shots=N</c>, <c>--shot-every-ms=</c> of effect time, <c>--shot-tag=</c>),
    /// cap the frame rate with <c>--fx-fps=N</c> (0: uncapped), and with <c>--fx-expect-classic</c> check the
    /// opposite: the switches are off and the game's own effect is drawn. <c>--fx-list-frame</c> logs, at each
    /// picture, what the game lays over the frame (its fade, filter and large effect draws).
    /// <c>--fx-actor-trace</c> logs each monster's <c>Drawn</c>, hide, alpha and motion transitions, for boss deaths.
    /// <c>--fx-clip</c>: the pictures are a clip's frames, one per 60th of a second of effect time: the game runs
    /// at a quarter speed while they are taken and they are written off the main thread, so none comes late.
    /// <c>--fx-cost=N</c> (pyreflies): after the checks, the GPU time and the allocations of N bursts at their
    /// fullest in front of the camera, frames with them against frames without, in turns, at 60 fps; the cost is
    /// the difference of the two kinds' median segment. <c>--fx-cost-segments=M</c>: M counted segments (default 10),
    /// after one that only settles. Each segment's line has the box's load, CPU share, GPU busy share and shader
    /// clock, so a reading taken while something else used the box shows. <c>--fx-cost-radius=R</c> sets the death
    /// body's radius (default 10.5, a small fiend's), so one big death can be measured against the old fixed dozen.
    /// The cost line reports main-thread work less the frame-limit/present waits, render-thread work and GPU time,
    /// each with mean/p95/p99.
    /// Lane B428: a fallback death (no game effect part: a boss's own end, an enemy aeon, a Magus Sister) owns no
    /// game draw to hide, so it passes by when it went off (<see cref="ReleaseOk"/>): at the game's dissolve, or our
    /// fade only once the game stopped drawing the body. <c>--fx-plant-hold-cap=N</c> plants the old N-update wait cap,
    /// which must fail the check (a dead sister faded while the game still draws her).
    /// </summary>
    internal sealed partial class FxSelfTest { }

    /// <summary>
    /// <c>--fx-trace</c>: the native side prints every draw's key, unit, effect and owner, and every event
    /// (the same as <c>FFXU_FX_TRACE=1</c> in the environment, for a run whose environment cannot be set).
    /// <c>--fx-death-trace</c> prints only the death-effect calls (<c>FFXU_FX_DEATH_TRACE=1</c>).
    internal static class FxTrace
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Apply()
        {
            // before the game is started: the native side reads it once, at its first event or draw
            if (GameSettings.Flag("fx-trace")) Environment.SetEnvironmentVariable("FFXU_FX_TRACE", "1");
            if (GameSettings.Flag("fx-death-trace")) Environment.SetEnvironmentVariable("FFXU_FX_DEATH_TRACE", "1");
        }
    }

    internal sealed partial class FxSelfTest
    {
        private const int Up = 0xc8, Enter = 0x1c, F2 = 0x3c, F4 = 0x3e;
        private readonly RemasterRuntime _runtime;
        private readonly bool _pyreflies = GameSettings.Flag("selftest-fx-pyreflies"), _expectClassic = GameSettings.Flag("fx-expect-classic");
        private readonly string _dir = GameSettings.Arg("shot-dir"), _tag = GameSettings.Arg("shot-tag");
        private readonly int _shots = Mathf.Clamp(GameSettings.Int("shots", 8), 0, 1200);
        private readonly bool _clip = GameSettings.Flag("fx-clip");
        private readonly int _cost = Mathf.Clamp(GameSettings.Int("fx-cost", 0), 0, PyreSmoke.Bursts);
        // the segments of the cost check (with and without in turns); the cost is the median of each kind's
        private readonly int _costSegments = Mathf.Clamp(GameSettings.Int("fx-cost-segments", 10) / 2 * 2, 4, 80);
        private int _writing;
        private bool _slowed;
        private readonly float _every;
        private readonly int _wanted;
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
        // lane B202: --fx-jobs-ab, PyreSmoke's managed and Burst builds of the held frame
        private readonly bool _jobsAb = GameSettings.Flag("fx-jobs-ab");
        private bool _abStarted, _abDone, _abOk;
        private string _abLine = "";
        // lane B207 review: --fx-pause-check, paused death burst across resize, x2 speed and F7 look switches
        private readonly bool _pauseCheck = GameSettings.Flag("fx-pause-check");
        private bool _pauseCheckStarted, _pauseCheckDone, _pauseCheckOk;
        private string _pauseCheckLine = "";
        private int _phase, _captured, _events, _fired, _frames, _pausedFrames;
        private bool _battleParsed;
        private (int field, int group, int formation) _battle;
        private bool _done, _busy;
        private double _first = -1, _lastInput, _pauseAt = -1, _pausedNow, _pauseDrift, _minDt = double.MaxValue, _maxDt;
        private string Name => _pyreflies ? "fx-pyreflies" : "fx-footsteps";
        // --fx-kill-times: the frames as the game plays them (no pictures, no slowing, no fps cap) from the fight's
        // start to 4 s after the first death, each frame's wall and GPU time, before and after the death apart
        private readonly bool _killTimes = GameSettings.Flag("fx-kill-times");
        private readonly bool _actorTrace = GameSettings.Flag("fx-actor-trace");
        private readonly Dictionary<int, (bool drawn, byte hidden, int alpha, uint motion)> _actorStates = new();
        private readonly Dictionary<int, (bool exists, bool dead, int hp, int max)> _battlerStates = new();
        private readonly List<double> _wallBefore = new List<double>(), _wallAfter = new List<double>(), _gpuBefore = new List<double>(), _gpuAfter = new List<double>();
        private readonly List<double> _workBefore = new List<double>(), _workAfter = new List<double>(), _renderBefore = new List<double>(), _renderAfter = new List<double>();
        private ProfilerRecorder _killGpu, _killMain, _killRender, _killGc, _killPresent, _killGfxWait, _killFpsWait;
        private long _killAllocLast, _killGcFrame;
        private bool _killGcKnown;
        private readonly List<string> _spikes = new List<string>();
        private double _killAt = -1;
        private string Key => _pyreflies ? EffectReplacements.DeathKey : EffectReplacements.FootstepKey(FootSurfaces.Sand);

        private FxSelfTest(RemasterRuntime runtime)
        {
            _runtime = runtime;
            _every = _clip ? 1 / 60f : Mathf.Max(GameSettings.Int("shot-every-ms", _pyreflies ? 600 : 450), 20) / 1000f;
            _wanted = Mathf.Max(GameSettings.Int("fx-events", _pyreflies ? 1 : 8), 1);
            if (_killTimes) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; _killGpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
                _killGcKnown = AllocCounter.Available; _killAllocLast = AllocCounter.TotalBytes();
                _killMain = Recorder(ProfilerCategory.Internal, "Main Thread"); _killRender = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time"); _killGc = Recorder(ProfilerCategory.Scripts, "GC.Collect");
                _killPresent = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time"); _killGfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread"); _killFpsWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS"); }
            if (int.TryParse(GameSettings.Arg("fx-fps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps))
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps > 0 ? fps : -1;
            }
        }
        internal static FxSelfTest Create(RemasterRuntime runtime) =>
            GameSettings.Flag("selftest-fx-pyreflies") || GameSettings.Flag("selftest-fx-footsteps") ? new FxSelfTest(runtime) : null;

        private bool Mine(in FxEvent e) => e.Kind == (_pyreflies ? FxEvent.Death : FxEvent.Footstep);
        internal void Saw(in FxEvent e, Snapshot s)
        {
            if (!Mine(e)) return;
            // under the Classic look nothing is shown by a replacement: the pictures count from the game's first event
            if (_expectClassic && _first < 0) _first = _runtime.Now;
            if (_events++ < 3)
                Debug.Log($"ffx selftest {Name}: event kind {e.Kind} update {e.Update} slot {e.Slot} a {e.A:x} b {e.B:x} c {e.C:x} d {e.D:x} serial {e.Serial} key {EffectReplacements.KeyOf(e, s.World.Level)}");
        }
        // The game made an event and nothing took it. For the event this test is about that is its failure, told
        // at once with the reason (no handler, a switch off, or the handler's own refusal), not at the timeout.
        internal void Left(in FxEvent e, Snapshot s)
        {
            if (_done || _expectClassic || !Mine(e)) return;
            // not this test's: a step on a surface without a name, a party member's death
            if (EffectReplacements.KeyOf(e, s.World.Level) is not string key || key != Key || _pyreflies && !PyreSmoke.IsFiendDeath(e)) return;
            var handler = EffectReplacements.Find(key);
            Finish(false, $"the game's {key} event (update {e.Update}) was left to the game's own effect: "
                + (EffectReplacements.WhyOff(key) ?? $"its replacement refused it [{handler?.Describe()}]") + "; " + Summary());
        }
        // Lane B428: the deaths taken, a native one (the game's effect part, whose draws are skipped) apart from a
        // fallback one (no part: a boss's own end, an enemy aeon, a Magus Sister), and how each fallback one went off
        private int _nativeTaken, _fallbackTaken, _fallbackReleased, _badReleases;
        private string _badRelease;
        internal void Took(in FxEvent e)
        {
            if (!Mine(e)) return;
            if (RemasterRuntime.IsFallbackDeath(e)) _fallbackTaken++;
            else _nativeTaken++;
        }
        internal void Released(in FxEvent e, RemasterRuntime.FallbackRelease release, bool bodyDrawn, bool gameDissolves)
        {
            if (!Mine(e)) return;
            // review (B428): a death the game took back is not one: it counts neither taken nor released, so a run
            // whose every death was undone has none and fails (it never fired)
            if (release == RemasterRuntime.FallbackRelease.Undone) _fallbackTaken--;
            else _fallbackReleased++;
            Debug.Log($"ffx selftest {Name}: fallback death slot {e.Slot} (update {e.Update}) went off as {release} "
                + $"(body drawn {bodyDrawn}, the game dissolves it {gameDissolves})");
            if (ReleaseOk(release, bodyDrawn, gameDissolves)) return;
            _badReleases++;
            _badRelease ??= $"slot {e.Slot} {release} with body drawn {bodyDrawn}, game dissolving {gameDissolves}";
        }

        /// <summary>
        /// Lane B428: a fallback death goes off right when the game ends the body: <see cref="RemasterRuntime.FallbackRelease.Fire"/>
        /// only at the game's own dissolve, <see cref="RemasterRuntime.FallbackRelease.FireAndFade"/> only for a body the game
        /// no longer draws (so our fade never hides one the game still shows: no early fade, no forced end of a kept
        /// body). A dropped death made no pyreflies; an undone one (the game revived the monster) rightly made none.
        /// </summary>
        internal static bool ReleaseOk(RemasterRuntime.FallbackRelease release, bool bodyDrawn, bool gameDissolves) => release switch
        {
            RemasterRuntime.FallbackRelease.Fire => gameDissolves,
            RemasterRuntime.FallbackRelease.FireAndFade => !bodyDrawn && !gameDissolves,
            // review (B428): the game revived the monster; no pyreflies is right
            RemasterRuntime.FallbackRelease.Undone => true,
            _ => false,
        };

        /// <summary>
        /// Lane B428: the deaths' part of the pass. A native death is judged by the game's death draws it hid (they
        /// carry its owner). A fallback death has no game part, so no draw of it to hide: it is judged by when it went
        /// off instead: every one taken went off, each by <see cref="ReleaseOk"/>.
        /// </summary>
        internal static bool DeathsOk(int nativeTaken, long skippedDraws, int fallbackTaken, int fallbackReleased, int badReleases) =>
            nativeTaken + fallbackTaken > 0 && (nativeTaken == 0 || skippedDraws > 0)
            && fallbackReleased >= fallbackTaken && badReleases == 0;

        internal void Fired(in FxEvent e)
        {
            if (!Mine(e)) return;
            _fired++;
            if (_first < 0) _first = _runtime.Now;
            if (_pyreflies && EffectReplacements.Find(Key) is PyreSmoke p)
                Debug.Log($"ffx selftest {Name}: death slot {e.Slot} kind {e.B} body radius {p.LastBodyRadius:F2} flies {p.LastFlyCount}");
        }

        internal void Tick(GameHost host, StateView3D world, Snapshot s, float dt)
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > _deadline) { Finish(false, "timed out: " + Summary()); return; }
            if (_actorTrace && (s.World.Battle || _actorStates.Count > 0)) { TraceActors(s); TraceBattlers(s); }
            if (_phase == 0)
            {
                if (!s.World.PlayerControl || world.ModelsPending != 0 || world.Posed.Models == 0) return;
                foreach (var overlay in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var overlay in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                // nothing to wait for when the effect has no replacement switched on
                if (!_expectClassic && EffectReplacements.WhyOff(Key) is string off) { Finish(false, $"nothing replaces {Key}: {off}"); return; }
                if (_pyreflies && !RequestBattle(host)) return;
                _phase = 1;
                return;
            }
            if (_phase == 1)
            {
                _frames++;
                if (dt > 0) { _minDt = Math.Min(_minDt, dt); _maxDt = Math.Max(_maxDt, dt); }
                if (_killTimes && KillTimes(host, world, s, now)) return;
                if (_pyreflies) Fight(host, world, s, now);
                else host.Tap(Up, 0.25);
                bool wanted = _expectClassic ? _events >= _wanted : _fired >= _wanted;
                if (_dir != null && _first >= 0 && _captured < _shots)
                {
                    // a clip's frames: the game at its slowest, so a frame's picture is read back before the next is due
                    if (_clip && !_slowed) { _slowed = true; host.Game.SetSpeed(0.25); }
                    if (!_busy && _runtime.Now >= _first + (_captured + 0.5) * _every)
                    {
                        _busy = true;
                        EffectsRuntime.Instance.StartCoroutine(Capture(s.Update));
                    }
                    return;
                }
                if (!wanted || _busy || Volatile.Read(ref _writing) > 0) return;
                if (_slowed) { _slowed = false; host.Game.SetSpeed(1); }
                if (_expectClassic)
                {
                    // this test's own effect is the game's: nothing of it taken or skipped, its switch off (another
                    // recreated effect may still be on, e.g. the sand footsteps under --pyreflies=classic)
                    var mine = EffectReplacements.Find(Key);
                    bool classic = _runtime.Taken == 0 && EffectReplacements.SkippedDraws == 0 && EffectReplacements.WhyOff(Key) != null
                        && (mine == null || mine.Started == 0 && mine.Showing == 0)
                        // under --look=classic every recreated effect is off, not only this one (design 7.1)
                        && (!Looks.LiveLook.Classic || !EffectReplacements.AnyOn);
                    Finish(classic, $"the game's own effect, effects={EffectReplacements.Describe()}: " + Summary());
                    return;
                }
                // then the game's pause: the effects' clock must stop with it
                if (!host.Game.SetPaused(true)) { Finish(false, "the game did not pause: " + Summary()); return; }
                _phase = 2; _pauseAt = now;
                return;
            }
            if (_phase == 2)
            {
                // the frames first run up to the last update made, then nothing moves
                if (now < _pauseAt + 0.6) { _pausedNow = _runtime.Now; return; }
                _pausedFrames++;
                _pauseDrift = Math.Max(_pauseDrift, Math.Abs(_runtime.Now - _pausedNow));
                // long enough to see the clock held over several frames, however slowly the frames come
                if (now < _pauseAt + 1.4 || _pausedFrames < 6 && now < _pauseAt + 12) return;
                var handler = EffectReplacements.Find(Key);
                // a capture shown without its owners may have shown the game's own effect for a frame
                // every fiend's model was there before the fight, so every burst must have come from its body
                // and every burst is drawn by the pyreflies' own pass (in the renderer's own it is under the map's sheets)
                bool bodies = !(handler is PyreSmoke p) || p.FromBody == p.Started && p.PassFrames > 0;
                bool deaths = _pyreflies
                    ? DeathsOk(_nativeTaken, EffectReplacements.SkippedDraws, _fallbackTaken, _fallbackReleased, _badReleases)
                    : EffectReplacements.SkippedDraws > 0;
                bool ok = _runtime.Taken >= _wanted && deaths && handler != null && handler.Started >= _wanted && bodies
                    && _pausedFrames > 3 && _pauseDrift == 0 && EffectsRuntime.Instance.Draw.FxOwnerMisses == 0
                    && EffectsRuntime.Instance.Draw.FxEarlyDraws == 0;
                // lane B202 (--fx-jobs-ab with --shot-dir): the held frame drawn by PyreSmoke's managed and Burst builds
                if (ok && _jobsAb && _dir != null && handler is PyreSmoke && !_abStarted)
                {
                    _abStarted = true; _phase = 4;
                    EffectsRuntime.Instance.StartCoroutine(PyreSmoke.JobsAb(Path.Combine(Path.GetFullPath(_dir), $"{Name}{(_tag == null ? "" : "-" + _tag)}-ab"),
                        (abOk, line) => { _abOk = abOk; _abLine = line; _abDone = true; }));
                    return;
                }
                // lane B207 review (--fx-pause-check): verify paused skip, resize rebuild, x2 speed hold, and F7 toggle
                if (ok && _pauseCheck && handler is PyreSmoke pauseSmoke && !_pauseCheckStarted)
                {
                    _pauseCheckStarted = true; _phase = 5;
                    EffectsRuntime.Instance.StartCoroutine(RunPauseCheck(host, pauseSmoke));
                    return;
                }
                // the cost is taken with the game still paused: nothing else in the frame changes meanwhile
                if (ok && _cost > 0 && handler is PyreSmoke) { _summary = Summary(); _phase = 3; StartCost(); return; }
                host.Game.SetPaused(false);
                Finish(ok, Summary());
                return;
            }
            if (_phase == 5)
            {
                if (!_pauseCheckDone) return;
                Debug.Log($"ffx selftest {Name}: pause check {_pauseCheckLine}");
                if (!_pauseCheckOk) { host.Game.SetPaused(false); Finish(false, "pause check: " + _pauseCheckLine); return; }
                _phase = 2;
                return;
            }
            if (_phase == 4)
            {
                if (!_abDone) return;
                Debug.Log($"ffx selftest {Name}: jobs A/B {_abLine}");
                if (!_abOk) { host.Game.SetPaused(false); Finish(false, "jobs A/B: " + _abLine); return; }
                _phase = 2;
                return;
            }
            if (_phase == 3 && Cost((PyreSmoke)EffectReplacements.Find(Key), now))
            {
                host.Game.SetPaused(false);
                Finish(_costOk, _summary);
            }
        }

        // ---- the frames of a kill as the game plays it (--fx-kill-times) ----

        // true while it is timing (the test's own pictures and checks wait)
        private bool KillTimes(GameHost host, StateView3D world, Snapshot s, double now)
        {
            if (_done) return true;
            double wall = Time.unscaledDeltaTime * 1000;
            double gpu = MsValue(_killGpu);
            double main = MsValue(_killMain);
            double waits = Math.Max(MsValue(_killPresent), MsValue(_killGfxWait)) + MsValue(_killFpsWait);
            double work = main > 0 ? Math.Max(0, main - waits) : 0;
            double render = MsValue(_killRender);
            long killNow = AllocCounter.TotalBytes();
            if (_killGcKnown && killNow >= _killAllocLast) _killGcFrame = killNow - _killAllocLast;
            else { _killGcFrame = -1; _killGcKnown = false; }
            _killAllocLast = killNow;
            int fiends = 0;
            // a frame over 20 ms: what was going on in it (only the slow ones, so nothing is allocated for the rest)
            if (wall > 20 && _spikes.Count < 40)
            {
                // the project's frame timing stats are off: the profiler's own counters instead
                static string Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? $"{r.LastValue * 1e-6:F2} ms" : "?";
                string timing = $"main thread {Ms(_killMain)}, render thread {Ms(_killRender)}, GC collect {Ms(_killGc)}, GPU {gpu:F2} ms";
                _spikes.Add($"{wall:F1} ms at update {s.Update} ({(_first < 0 && !(_expectClassic && _events > 0) ? "before" : $"{now - _killAt:F2} s after")} the death): {timing}; "
                    + (_killGcFrame >= 0 ? $"GC allocated {_killGcFrame} B" : AllocCounter.NotMeasurable)
                    + $", GC collections so far {GC.CollectionCount(0)}; models pending {world.ModelsPending}, models {world.Posed.Models}");
            }
            if (_first < 0 && !(_expectClassic && _events > 0))
            {
                // before the death: the fight as it is, the last 4 s kept
                _wallBefore.Add(wall); _gpuBefore.Add(gpu);
                if (work > 0) _workBefore.Add(work);
                if (render > 0) _renderBefore.Add(render);
                if (_wallBefore.Count > 1200) { _wallBefore.RemoveAt(0); _gpuBefore.RemoveAt(0); }
                if (_workBefore.Count > 1200) _workBefore.RemoveAt(0);
                if (_renderBefore.Count > 1200) _renderBefore.RemoveAt(0);
                if (_pyreflies) Fight(host, world, s, now);
                return true;
            }
            if (_killAt < 0) _killAt = now;
            if (now < _killAt + 4)
            {
                _wallAfter.Add(wall); _gpuAfter.Add(gpu);
                if (work > 0) _workAfter.Add(work);
                if (render > 0) _renderAfter.Add(render);
                if (_pyreflies) Fight(host, world, s, now);
                if (EffectReplacements.Find(Key) is PyreSmoke p) fiends = Math.Max(fiends, p.Showing);
                _mostShowing = Math.Max(_mostShowing, fiends);
                return true;
            }
            _killGpu.Dispose(); _killMain.Dispose(); _killRender.Dispose(); _killGc.Dispose(); _killPresent.Dispose(); _killGfxWait.Dispose(); _killFpsWait.Dispose();
            foreach (var spike in _spikes) Debug.Log($"ffx selftest {Name}: KILL TIMES spike {spike}");
            string Stats(List<double> v) => v.Count == 0 ? "none" : $"mean {v.Average():F2}, p95 {Percentile(v, 0.95):F2}, p99 {Percentile(v, 0.99):F2}, max {v.Max():F2} ms";
            // the kill's own load: the GPU's mean in the 4 s from the death against the fight's before it, and the
            // game's frame rate there (the brief: above 100 fps)
            var gpuBefore = _gpuBefore.Where(g => g > 0).ToList(); var gpuAfter = _gpuAfter.Where(g => g > 0).ToList();
            double delta = gpuAfter.Count > 0 && gpuBefore.Count > 0 ? gpuAfter.Average() - gpuBefore.Average() : double.NaN;
            double fps = _wallAfter.Count > 0 ? 1000 / _wallAfter.Average() : 0;
            bool killOk = !double.IsNaN(delta) && delta < KillBudget && fps > 100;
            Debug.Log($"ffx selftest {Name}: KILL TIMES at {Screen.width}x{Screen.height}, effects={EffectReplacements.Describe()}, no fps cap, "
                + $"{SystemInfo.graphicsDeviceName}: before the death {_wallBefore.Count} frames, wall {Stats(_wallBefore)}, main work {Stats(_workBefore)}, render thread {Stats(_renderBefore)}, GPU {Stats(gpuBefore)}; "
                + $"4 s from the death {_wallAfter.Count} frames, wall {Stats(_wallAfter)}, main work {Stats(_workAfter)}, render thread {Stats(_renderAfter)}, GPU {Stats(gpuAfter)}; "
                + $"{_wallAfter.Count(w => w > 10)} frame(s) over 10 ms after the death ({_wallBefore.Count(w => w > 10)} before); most bursts at once {_mostShowing}; box {Box()}; "
                + $"the kill's GPU {delta:+0.00;-0.00} ms over the fight's, {fps:F0} fps from the death: budget {KillBudget} ms and 100 fps: {(killOk ? "within" : "NOT within")}");
            Finish(killOk, Summary());
            return true;
        }
        private int _mostShowing;

        private static double MsValue(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0;

        private static double Percentile(List<double> values, double q)
        {
            var sorted = new List<double>(values); sorted.Sort();
            return sorted[Math.Min(sorted.Count - 1, (int)Math.Floor(q * sorted.Count))];
        }

        // --battle=F,G,N (default 3,0,0), so the same death check reaches any developer-save formation
        private bool RequestBattle(GameHost host)
        {
            if (!_battleParsed)
            {
                string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                if (parts.Length != 3
                    || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int field)
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group)
                    || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int formation))
                {
                    Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                    return false;
                }
                _battle = (field, group, formation);
                _battleParsed = true;
            }
            return host.Game.RequestBattle(_battle.field, _battle.group, _battle.formation);
        }

        // ---- the cost of the bursts: frames with them against frames without, in turns (as the battle bar's) ----

        // one fiend's size for every design and run (the fight's own kills differ: 5.7 to 10.8 seen), so costs compare
        private const double Segment = 3, CostTime = 2.5, CostDepth = 60, CostRadius = 10.5;
        private readonly float _costRadius = FloatArg("fx-cost-radius", (float)CostRadius, 0.5f, 200f);
        /// <summary>
        /// The GPU budgets (ms a frame, test-box's Radeon at 1080p). A burst at its fullest, in front of the camera and
        /// filling much of the screen, may cost <see cref="BurstBudget"/> (eight at once 4 ms); a real kill, the 4 s
        /// after the death against the fight before it, <see cref="KillBudget"/>.
        /// </summary>
        internal const double BurstBudget = 0.5, KillBudget = 1.0;
        private string _summary;
        private bool _costOk, _costPicture;
        private int _segment = -1, _n;
        private double _segmentAt, _gpuSum, _frameSum;
        private long _allocSum, _allocLast;
        private bool _allocKnown;
        private readonly double[] _gpu = new double[2], _frameMs = new double[2], _alloc = new double[2];
        private readonly int[] _segments = new int[2];
        private readonly List<double>[] _gpuOf = { new List<double>(), new List<double>() };
        private readonly List<double>[] _gpuMeasured = { new List<double>(), new List<double>() };
        private readonly List<double> _workSamples = new List<double>(4096), _renderSamples = new List<double>(4096);
        private readonly List<double>[] _workMeasured = { new List<double>(), new List<double>() }, _renderMeasured = { new List<double>(), new List<double>() };
        private readonly List<double> _paired = new List<double>();
        private long _cpuBusy, _cpuAll;
        // the GPU's memory clock (amdgpu drops it at light load, and every frame slows): every segment is kept with the
        // clock it ended at, and the figure is taken at the clock most segments had (the first one's alone could be
        // the odd one out: test-box went from 625 to 500 MHz after the first segment and stayed there)
        private string _memoryClock, _firstMemoryClock;
        private int _leftOut;
        private readonly List<(int on, double gpu, double frame, double alloc, string clock, List<double> work, List<double> render)> _segs = new();
        private bool _anyClock;
        private ProfilerRecorder _gpuRecorder, _mainRecorder, _renderRecorder, _presentRecorder, _gfxWaitRecorder, _fpsWaitRecorder;

        private void StartCost()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            _gpuMeasured[0].Clear(); _gpuMeasured[1].Clear();
            _gpuRecorder = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _mainRecorder = Recorder(ProfilerCategory.Internal, "Main Thread");
            _allocKnown = AllocCounter.Available;
            _allocLast = AllocCounter.TotalBytes();
            _renderRecorder = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _presentRecorder = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            _gfxWaitRecorder = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fpsWaitRecorder = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            Debug.Log($"ffx selftest {Name}: cost on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {Screen.width}x{Screen.height}, {_costSegments} segments, radius {_costRadius:F1}; box {Box()}");
        }
        private static double Median(List<double> values)
        {
            if (values.Count == 0) return 0;
            var sorted = new List<double>(values); sorted.Sort();
            int m = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[m] : 0.5 * (sorted[m - 1] + sorted[m]);
        }
        private static double MeanMs(List<double> values)
        {
            if (values.Count == 0) return 0;
            double sum = 0;
            foreach (double v in values) sum += v;
            return sum / values.Count;
        }
        private static string WorkStats(List<double> values) => values.Count == 0 ? "none"
            : $"mean {MeanMs(values):F3}, p95 {Percentile(values, 0.95):F3}, p99 {Percentile(values, 0.99):F3} ms";
        private static string Spread(List<double> values)
        {
            if (values.Count == 0) return "none";
            var sorted = new List<double>(values); sorted.Sort();
            return $"{sorted.Count} pairs from {sorted[0]:F3} to {sorted[sorted.Count - 1]:F3}";
        }

        // the box's state, read at segment ends only (it allocates; the frames measured do not): load average, the
        // CPU's busy share since the last reading, and the Radeon's busy share and shader clock (amdgpu's sysfs)
        private string Box()
        {
            var text = new System.Text.StringBuilder();
            try
            {
                var load = File.ReadAllText("/proc/loadavg").Split(' ');
                text.Append($"load {load[0]} {load[1]}");
                var cpu = File.ReadAllLines("/proc/stat")[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                long all = 0, idle = long.Parse(cpu[4], CultureInfo.InvariantCulture) + long.Parse(cpu[5], CultureInfo.InvariantCulture);
                for (int i = 1; i < cpu.Length && i <= 8; i++) all += long.Parse(cpu[i], CultureInfo.InvariantCulture);
                if (_cpuAll > 0 && all > _cpuAll) text.Append($", CPU busy {100.0 * ((all - idle) - _cpuBusy) / (all - _cpuAll):F0} % of {Environment.ProcessorCount} cores");
                _cpuAll = all; _cpuBusy = all - idle;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is IndexOutOfRangeException) { text.Append("load unknown"); }
            try
            {
                foreach (var card in Directory.GetDirectories("/sys/class/drm", "card?"))
                {
                    string busy = Path.Combine(card, "device", "gpu_busy_percent"), clock = Path.Combine(card, "device", "pp_dpm_sclk"),
                        memory = Path.Combine(card, "device", "pp_dpm_mclk"), heat = Path.Combine(card, "device", "hwmon");
                    if (!File.Exists(busy)) continue;
                    text.Append($", {Path.GetFileName(card)} busy {File.ReadAllText(busy).Trim()} %");
                    if (File.Exists(clock))
                        foreach (var line in File.ReadAllLines(clock))
                            if (line.EndsWith("*", StringComparison.Ordinal)) text.Append($", shader clock {line.Split(':')[1].Trim().TrimEnd('*').Trim()}");
                    if (File.Exists(memory))
                        foreach (var line in File.ReadAllLines(memory))
                            if (line.EndsWith("*", StringComparison.Ordinal)) text.Append($", memory clock {_memoryClock = line.Split(':')[1].Trim().TrimEnd('*').Trim()}");
                    if (Directory.Exists(heat))
                        foreach (var sensor in Directory.GetDirectories(heat))
                            if (File.Exists(Path.Combine(sensor, "temp1_input")))
                                text.Append($", {int.Parse(File.ReadAllText(Path.Combine(sensor, "temp1_input")).Trim(), CultureInfo.InvariantCulture) / 1000} C");
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException) { text.Append(", GPU state unknown"); }
            return text.ToString();
        }

        // the segments at the memory clock most of them had: the sums, the medians' lists, and each with-segment against
        // the two without on either side of it (at that clock too)
        private void Tally()
        {
            var counts = new Dictionary<string, int>();
            foreach (var g in _segs) counts[g.clock] = counts.TryGetValue(g.clock, out int c) ? c + 1 : 1;
            // the clock most segments had, among those with at least one segment of each kind; none such: every
            // segment, whatever its clock (the medians still hold up against a few slow ones)
            int most = -1;
            _firstMemoryClock = null;
            foreach (var kv in counts)
            {
                bool with = false, without = false;
                foreach (var g in _segs) if (g.clock == kv.Key) { if (g.on == 1) with = true; else without = true; }
                if (with && without && kv.Value > most) { most = kv.Value; _firstMemoryClock = kv.Key; }
            }
            _anyClock = _firstMemoryClock == null;
            _workMeasured[0].Clear(); _workMeasured[1].Clear(); _renderMeasured[0].Clear(); _renderMeasured[1].Clear();
            for (int i = 0; i < _segs.Count; i++)
            {
                var g = _segs[i];
                if (!_anyClock && g.clock != _firstMemoryClock) { _leftOut++; continue; }
                _gpu[g.on] += g.gpu; _frameMs[g.on] += g.frame; _alloc[g.on] += g.alloc;
                _segments[g.on]++;
                _gpuOf[g.on].Add(g.gpu);
                _workMeasured[g.on].AddRange(g.work);
                _renderMeasured[g.on].AddRange(g.render);
                if (g.on == 1 && i > 0 && i + 1 < _segs.Count && (_anyClock || _segs[i - 1].clock == g.clock && _segs[i + 1].clock == g.clock))
                    _paired.Add(g.gpu - 0.5 * (_segs[i - 1].gpu + _segs[i + 1].gpu));
            }
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static float FloatArg(string name, float fallback, float min, float max) =>
            float.TryParse(GameSettings.Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && value > 0
                ? Mathf.Clamp(value, min, max) : fallback;

        // true when done
        private bool Cost(PyreSmoke pyreflies, double now)
        {
            if (_segment < 0 || now - _segmentAt >= Segment)
            {
                if (_segment > 0 && _n > 0)
                {
                    int on = _segment % 2 == 1 ? 1 : 0;
                    string box = Box();
                    var workSeries = new List<double>(_workSamples);
                    var renderSeries = new List<double>(_renderSamples);
                    _segs.Add((on, _gpuSum / _n, _frameSum / _n, (double)_allocSum / _n, _memoryClock ?? "", workSeries, renderSeries));
                    Debug.Log($"ffx selftest {Name}: cost segment {_segment} ({(on == 1 ? _cost + " burst(s)" : "none")}), memory clock {_memoryClock}: {_n} frames, GPU {_gpuSum / _n:F3} ms, main work {MeanMs(workSeries):F3} ms, render thread {MeanMs(renderSeries):F3} ms, frame {_frameSum / _n:F2} ms, "
                        + (_allocKnown ? $"{(double)_allocSum / _n:F1} B allocated a frame" : AllocCounter.NotMeasurable) + $"; box {box} [{pyreflies.Describe()}]");
                }
                _segment++;
                if (_segment == _costSegments + 1)
                {
                    pyreflies.Kill();
                    _gpuRecorder.Dispose(); _mainRecorder.Dispose(); _renderRecorder.Dispose(); _presentRecorder.Dispose(); _gfxWaitRecorder.Dispose(); _fpsWaitRecorder.Dispose();
                    Tally();
                    int a = Math.Max(1, _segments[1]), b = Math.Max(1, _segments[0]);
                    double withMedian = Median(_gpuOf[1]), withoutMedian = Median(_gpuOf[0]);
                    double gpu = withMedian - withoutMedian, alloc = _alloc[1] / a - _alloc[0] / b;
                    // under the budget, and no garbage of the bursts' own (the frame's other allocations are in both);
                    // one segment of each kind is enough for a figure (test-box's memory clock moves between them)
                    double budget = BurstBudget * _cost;
                    bool enough = _gpuOf[1].Count >= 1 && _gpuOf[0].Count >= 1;
                    _costOk = enough && _gpu[1] > 0 && gpu < budget && (!_allocKnown || alloc < 1);
                    Debug.Log($"ffx selftest {Name}: COST of {_cost} burst(s) per frame at 60 fps, {Screen.width}x{Screen.height}: GPU {gpu:F3} ms "
                        + $"(medians of {_gpuOf[1].Count} segments with, {withMedian:F3}, and {_gpuOf[0].Count} without, {withoutMedian:F3}; the means' difference {_gpu[1] / a - _gpu[0] / b:F3}; "
                        + $"each with-segment against its neighbours: median {Median(_paired):F3}, {Spread(_paired)}; {_leftOut} segment(s) left out, memory clock {(_anyClock ? "any (no clock had both kinds)" : _firstMemoryClock)}{(enough ? "" : ", NO SEGMENT OF ONE KIND")}); box at the end {Box()}; "
                        + $"main work with {WorkStats(_workMeasured[1])}, without {WorkStats(_workMeasured[0])}; render thread with {WorkStats(_renderMeasured[1])}, without {WorkStats(_renderMeasured[0])}; "
                        + $"GPU with {WorkStats(_gpuMeasured[1])}, without {WorkStats(_gpuMeasured[0])}; "
                        + (_allocKnown
                            ? $"allocations {_alloc[1] / a:F1} B a frame with, {_alloc[0] / b:F1} B without"
                            : AllocCounter.NotMeasurable)
                        + $"; budget {budget:F1} ms ({BurstBudget} a burst): {(_costOk ? "within" : "NOT within")}");
                    Application.targetFrameRate = -1;
                    return true;
                }
                // bursts at their fullest, standing still (the game is paused); none in the frames between; the first
                // segment (none) only settles the box after the pause checks and is not counted
                if (_segment == 0) { pyreflies.Kill(); _segmentAt = now; _n = -30; _gpuSum = _frameSum = 0; _allocSum = 0; _allocLast = AllocCounter.TotalBytes(); return false; }
                if (_segment % 2 == 1 && !pyreflies.Show(_cost, (float)CostTime, (float)CostDepth, _costRadius))
                {
                    // no camera or no shader: no figure; put the frame rate and the recorders back as at the end
                    _costOk = false;
                    _gpuRecorder.Dispose(); _mainRecorder.Dispose(); _renderRecorder.Dispose(); _presentRecorder.Dispose(); _gfxWaitRecorder.Dispose(); _fpsWaitRecorder.Dispose();
                    Application.targetFrameRate = -1;
                    Debug.Log($"ffx selftest {Name}: COST not taken: the bursts could not be shown [{pyreflies.Describe()}]");
                    return true;
                }
                if (_segment % 2 == 0) pyreflies.Kill();
                _segmentAt = now; _n = -30; _gpuSum = _frameSum = 0; _allocSum = 0; _allocLast = AllocCounter.TotalBytes();
                return false;
            }
            // the first half second of a segment settles
            if (++_n <= 0)
            {
                if (_n == 0)
                {
                    _gpuSum = _frameSum = 0; _allocSum = 0; _allocLast = AllocCounter.TotalBytes();
                    _workSamples.Clear(); _renderSamples.Clear();
                    // one picture of what is measured
                    if (_segment == 1 && _dir != null && !_costPicture) { _costPicture = true; _segmentAt += 1; _n = -60; EffectsRuntime.Instance.StartCoroutine(Capture(0, "cost")); }
                }
                return false;
            }
            double ms = MsValue(_gpuRecorder), renderMs = MsValue(_renderRecorder);
            double main = MsValue(_mainRecorder);
            double waits = Math.Max(MsValue(_presentRecorder), MsValue(_gfxWaitRecorder)) + MsValue(_fpsWaitRecorder);
            if (ms > 0 && _segment > 0) _gpuMeasured[_segment % 2 == 1 ? 1 : 0].Add(ms);
            if (main > 0) _workSamples.Add(Math.Max(0, main - waits));
            if (renderMs > 0) _renderSamples.Add(renderMs);
            _gpuSum += ms;
            if (_allocKnown)
            {
                long allocNow = AllocCounter.TotalBytes();
                if (allocNow >= _allocLast) _allocSum += allocNow - _allocLast;
                else _allocKnown = false;
                _allocLast = allocNow;
            }
            _frameSum += Time.unscaledDeltaTime * 1000;
            return false;
        }

        private void TraceActors(Snapshot s)
        {
            foreach (var a in s.Actors)
            {
                if (a.Kind != 1) continue; // the monsters; party members and their weapons are not this effect
                int alpha = (int)Math.Round(a.Alpha * 100);
                if (_actorStates.TryGetValue(a.Slot, out var was) && was.drawn == a.Drawn && was.hidden == a.Hidden
                    && was.alpha == alpha && was.motion == a.Motion) continue;
                _actorStates[a.Slot] = (a.Drawn, a.Hidden, alpha, a.Motion);
                Debug.Log($"ffx selftest {Name}: actor update {s.Update} slot {a.Slot} id 0x{a.Id:x} model {a.Model} drawn {(a.Drawn ? 1 : 0)} hidden 0x{a.Hidden:x2} alpha {a.Alpha:F2} motion 0x{a.Motion:x} frame {a.MotionFrame:F1}");
            }
        }

        private void TraceBattlers(Snapshot s)
        {
            foreach (var b in s.Battlers)
            {
                if (b.Index < 20) continue; // the monsters
                var state = (b.Exists, b.Dead, b.Hp, b.MaxHp);
                if (_battlerStates.TryGetValue(b.Index, out var was) && was == state) continue;
                _battlerStates[b.Index] = state;
                Debug.Log($"ffx selftest {Name}: battler update {s.Update} index 0x{b.Index:x} exists {(b.Exists ? 1 : 0)} dead {(b.Dead ? 1 : 0)} hp {b.Hp}/{b.MaxHp}");
            }
        }

        private void Fight(GameHost host, StateView3D world, Snapshot s, double now)
        {
            if (!s.World.Battle || world.Posed.Models < 2) { Why(s, world, "waiting for the battle"); return; }
            // Every fighter's model first: on a machine that has not imported them yet a fiend can die before its
            // model is there, and its pyreflies then start from the event's place, not from its body.
            if (world.ModelsPending != 0) { Why(s, world, $"waiting for {world.ModelsPending} model(s)"); return; }
            if (now - _lastInput < 0.55) return;
            _lastInput = now;
            // the game's own boosters end the fight quickly and the same way every run; each press lasts three of
            // the game's updates (a frame here may span several updates, so a press timed by the clock can be missed)
            if (!s.Boosters.Powerup) { host.TapUpdates(F2, 3); Why(s, world, "F2"); }
            else if (!s.Boosters.AutoBattle && _autoRefused < AutoRefusedLimit) { _autoRefused++; host.TapUpdates(F4, 3); Why(s, world, "F4"); }
            else
            {
                // Lane B428: the game turns auto battle off for a summoned aeon (Belgemine's Magus Sisters fight) and
                // F4 does not bring it back. Enter takes the command menu's first command on its first target, so
                // the aeon still fights.
                if (s.Boosters.AutoBattle) _autoRefused = 0;
                // A row Enter cannot take (a fallen aeon at the top of Summon) leaves the menu as it was: after a few
                // such presses the cursor moves down a row.
                var m = s.Menus;
                var menu = (m.BattleWindow, m.BattleDepth, m.BattleCursor, m.BattleTarget.Open);
                _sameMenu = menu == _lastMenu && m.BattleWindow != 0 ? _sameMenu + 1 : 0;
                _lastMenu = menu;
                bool down = _sameMenu >= SameMenuLimit;
                if (down) _sameMenu = 0;
                host.TapUpdates(down ? Down : Enter, 3);
                Why(s, world, down ? "Down" : "Enter");
            }
        }

        private const int AutoRefusedLimit = 4, SameMenuLimit = 4, Down = 0xd0;
        private int _autoRefused, _sameMenu;
        private (uint, short, short, bool) _lastMenu;

        // what the fight is waiting for, each time it changes
        private string _why;
        private void Why(Snapshot s, StateView3D world, string what)
        {
            string line = $"{what}: battle {s.World.Battle}, level {world.MapLevel}, {world.Posed.Models} model(s), power-up {s.Boosters.Powerup}, auto-battle {s.Boosters.AutoBattle}, cursor {s.Menus.BattleCursor}, control {s.World.PlayerControl}"
                + $", window 0x{s.Menus.BattleWindow:x} depth {s.Menus.BattleDepth} target {s.Menus.BattleTarget.Open}";
            if (line == _why) return;
            _why = line;
            Debug.Log($"ffx selftest {Name}: {line} (update {s.Update})");
        }

        private string Summary()
        {
            var handler = EffectReplacements.Find(Key);
            var camera = StateView3D.ClassicCamera;
            return $"{_events} event(s) from the game, {_runtime.Taken} taken, {_fired} shown, {EffectReplacements.SkippedDraws} classic draw(s) skipped, "
                + (_pyreflies ? $"deaths {_nativeTaken} native + {_fallbackTaken} fallback, {_fallbackReleased} fallback went off, {_badReleases} wrongly{(_badRelease == null ? "" : $" (first: {_badRelease})")}, " : "")
                + (camera == null ? "" : $"camera at {camera.transform.position} depth mode {camera.depthTextureMode}, ")
                + $"replacement {(handler == null ? "none" : $"started {handler.Started}, showing {handler.Showing} [{handler.Describe()}]")}, "
                + $"{_captured} picture(s), {_frames} frame(s) with dt {(_maxDt > 0 ? _minDt * 1000 : 0):F2}..{_maxDt * 1000:F2} ms, "
                + $"paused {_pausedFrames} frame(s) with clock drift {_pauseDrift:G3}, "
                + $"{EffectsRuntime.Instance.Draw.FxOwnerRetakes} capture(s) exchanged for one with draw owners, {EffectsRuntime.Instance.Draw.FxOwnerMisses} shown without, {EffectsRuntime.Instance.Draw.FxEarlyDraws} draw(s) shown of an event not yet offered";
        }

        // --fx-list-quads: where the capture's quads are in the picture (pixels from the top left), each draw's
        // quads on their own, so a quad seen in a picture can be named
        private readonly bool _listQuads = GameSettings.Flag("fx-list-quads");
        private void ListQuads(int width, int height)
        {
            var draw = EffectsRuntime.Instance.Draw;
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            var text = new System.Text.StringBuilder($"ffx selftest {Name}: quads of capture {draw.Capture.Update}:");
            int lines = 0;
            for (int i = 0; i < draw.Capture.Draws.Count && lines < 120; i++)
            {
                var d = draw.Capture.Draws[i];
                int visible = d.VisibleVertices;
                if (visible < 4 || visible > 512 || visible % 4 != 0) continue;
                string texture = d.Texture ?? "";
                texture = texture.Substring(texture.LastIndexOf('/') + 1);
                for (int q = 0; q < visible / 4 && lines < 120; q++)
                {
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, depth = float.MaxValue;
                    for (int k = 0; k < 4; k++)
                    {
                        var p = camera.WorldToScreenPoint(draw.Capture.Positions[d.First + 4 * q + k]);
                        float x = p.x * width / camera.pixelWidth, y = height - p.y * height / camera.pixelHeight;
                        x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y); depth = Mathf.Min(depth, p.z);
                    }
                    // only what could be a small square in the picture
                    if (!(depth > 0) || x1 < 0 || y1 < 0 || x0 > width || y0 > height || x1 - x0 > 400 || y1 - y0 > 400 || x1 - x0 < 4) continue;
                    var c = draw.Capture.Colours[d.First + 4 * q];
                    text.Append($"\n  draw {i} quad {q} of {visible / 4} key {d.Key:x} id {draw.IdOf(i) ?? "-"} owner {draw.FxOwner(i):x} flags {d.Flags:x} pass {d.Pass} "
                        + $"x {x0:F0}..{x1:F0} y {y0:F0}..{y1:F0} depth {depth:F0} colour ({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2}) texture {texture}");
                    lines++;
                }
            }
            Debug.Log(text.ToString());
        }

        // --fx-list-death: under Classic, every draw of a fiend's death effect (owner word of kind 4) at a picture:
        // its form (lines or triangles), blend, texture, vertex count, size in the picture and colour range, so the
        // parts of the game's own effect (the points, their beams, the smoke) can be told apart and named
        private readonly bool _listDeath = GameSettings.Flag("fx-list-death");
        private readonly HashSet<string> _dumped = new HashSet<string>();
        private void ListDeath(int width, int height)
        {
            var draw = EffectsRuntime.Instance.Draw;
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            var text = new System.Text.StringBuilder($"ffx selftest {Name}: death draws of capture {draw.Capture.Update}:");
            int listed = 0, other = 0;
            for (int i = 0; i < draw.Capture.Draws.Count && listed < 200; i++)
            {
                var d = draw.Capture.Draws[i];
                int visible = d.VisibleVertices;
                uint owner = draw.FxOwner(i);
                if (owner >> 24 != 4u || visible == 0) { other++; continue; }
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, near = float.MaxValue;
                Color lo = new Color(9, 9, 9, 9), hi = new Color(-9, -9, -9, -9);
                for (int k = d.First; k < d.First + visible; k++)
                {
                    var c = draw.Capture.Colours[k];
                    lo = new Color(Mathf.Min(lo.r, c.r), Mathf.Min(lo.g, c.g), Mathf.Min(lo.b, c.b), Mathf.Min(lo.a, c.a));
                    hi = new Color(Mathf.Max(hi.r, c.r), Mathf.Max(hi.g, c.g), Mathf.Max(hi.b, c.b), Mathf.Max(hi.a, c.a));
                    var p = camera.WorldToScreenPoint(draw.Capture.Positions[k]);
                    if (!(p.z > 0)) continue;
                    float x = p.x * width / camera.pixelWidth, y = height - p.y * height / camera.pixelHeight;
                    x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y); near = Mathf.Min(near, p.z);
                }
                var look = EffectDrawView.LookOf(d, draw.Capture.Blends);
                string texture = d.Texture ?? "";
                texture = texture.Substring(texture.LastIndexOf('/') + 1);
                // the first primitive's own size: a quad's sides, or a line's length, in pixels
                string first = "";
                if (visible >= 2)
                {
                    Vector3 a = camera.WorldToScreenPoint(draw.Capture.Positions[d.First]), b = camera.WorldToScreenPoint(draw.Capture.Positions[d.First + 1]);
                    first = $" first edge {Vector2.Distance(a, b) * width / camera.pixelWidth:F1} px";
                    if (visible >= 3) first += $", second {Vector2.Distance(b, camera.WorldToScreenPoint(draw.Capture.Positions[d.First + 2])) * width / camera.pixelWidth:F1} px";
                    var uv0 = draw.Capture.Uvs[d.First]; var uv1 = draw.Capture.Uvs[d.First + 1];
                    first += $", uv {uv0.x:F2},{uv0.y:F2} -> {uv1.x:F2},{uv1.y:F2}";
                }
                text.Append($"\n  death draw {i} owner {owner:x} {(d.LineList ? "lines" : "triangles")} {visible} vertices {d.IndexCount} indices pass {d.Pass} flags {d.Flags:x} technique {d.Technique} "
                    + $"blend {look.Src}/{look.Dst} {look.Op} form {look.Form} test {look.Test} write {look.Write} texture {texture} "
                    + $"x {x0:F0}..{x1:F0} y {y0:F0}..{y1:F0} depth {near:F0}{first} colour ({lo.r:F2}..{hi.r:F2}, {lo.g:F2}..{hi.g:F2}, {lo.b:F2}..{hi.b:F2}, a {lo.a:F2}..{hi.a:F2})");
                listed++;
                // every vertex of the first draw of each kind (flags, technique, vertex count), once a run: the shape
                string kind = $"{d.Flags:x}/{d.Technique}/{visible}";
                if (_dumped.Add(kind) && _dumped.Count <= 24)
                {
                    text.Append($"\n    vertices of {kind} (screen x, y, depth; uv; colour), indices");
                    for (int k = d.First; k < d.First + visible; k++)
                    {
                        var p = camera.WorldToScreenPoint(draw.Capture.Positions[k]);
                        var c = draw.Capture.Colours[k]; var uv = draw.Capture.Uvs[k]; var w = draw.Capture.Positions[k];
                        text.Append($"\n    v{k - d.First} {p.x * width / camera.pixelWidth:F1} {height - p.y * height / camera.pixelHeight:F1} {p.z:F2} world ({w.x:F2}, {w.y:F2}, {w.z:F2}) uv {uv.x:F3} {uv.y:F3} colour {c.r:F2} {c.g:F2} {c.b:F2} {c.a:F3}");
                    }
                    text.Append("\n    indices");
                    for (int k = d.IndexFirst; k < d.IndexFirst + d.IndexCount && k < draw.Capture.Indices.Length; k++) text.Append($" {draw.Capture.Indices[k]}");
                }
            }
            text.Append($"\n  and {other} other draw(s)");
            Debug.Log(text.ToString());
        }

        // --fx-list-frame: what the game itself lays over the frame at a picture: its screen fade, filter and
        // distortion, and each of its effect draws that covers a good part of the view (pass, blend, mean colour),
        // in the order they are drawn. For telling what dims or tints a recreated effect drawn before them.
        private readonly bool _listFrame = GameSettings.Flag("fx-list-frame");
        private void ListFrame()
        {
            var fx = EffectsRuntime.Instance;
            var draw = fx.Draw;
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            var text = new System.Text.StringBuilder($"ffx selftest {Name}: frame of capture {draw.Capture.Update}: "
                + $"fade {fx.Fade.Visible} {fx.Fade.Colour} blend {fx.Fade.Blend}, distortion {fx.Distortion.Visible}, filter {fx.Filter.Visible}");
            foreach (var (colour, subtract) in fx.Filter.Shown)
                if (colour.a > 0) text.Append($" [{colour}{(subtract ? " subtract" : "")}]");
            text.Append($", glow {Shader.GetGlobalVector("_ffx_glow")} after main {draw.Capture.GlowAfterMain}, brightness {FFXU.Runtime.UI.OptionsPanel.Brightness}, "
                + $"{draw.Capture.Draws.Count} draw(s), shown {draw.Shown.Draws}");
            int lines = 0, small = 0;
            for (int i = 0; i < draw.Capture.Draws.Count; i++)
            {
                var d = draw.Capture.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassAfterPost || visible == 0) continue;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, near = float.MaxValue, far = float.MinValue;
                var sum = new Color(0, 0, 0, 0);
                int front = 0;
                for (int k = d.First; k < d.First + visible; k++)
                {
                    sum += draw.Capture.Colours[k];
                    var v = camera.WorldToViewportPoint(draw.Capture.Positions[k]);
                    if (!(v.z > 0)) continue;
                    front++;
                    x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
                    near = Mathf.Min(near, v.z); far = Mathf.Max(far, v.z);
                }
                // the part of the view its bounds cover (a draw with points behind the camera may cover more)
                float area = front == 0 ? 0 : Mathf.Max(0, Mathf.Min(x1, 1) - Mathf.Max(x0, 0)) * Mathf.Max(0, Mathf.Min(y1, 1) - Mathf.Max(y0, 0));
                if (area < 0.04f && front == visible || lines >= 60) { small++; continue; }
                var look = EffectDrawView.LookOf(d, draw.Capture.Blends);
                var mean = sum / visible;
                string texture = d.Texture ?? "";
                texture = texture.Substring(texture.LastIndexOf('/') + 1);
                text.Append($"\n  draw {i} pass {d.Pass} id {draw.IdOf(i) ?? "-"} owner {draw.FxOwner(i):x} flags {d.Flags:x} technique {d.Technique} {visible} vertices ({front} in front) "
                    + $"covers {area:F2} x {x0:F2}..{x1:F2} y {y0:F2}..{y1:F2} depth {near:F0}..{far:F0} mean colour ({mean.r:F2}, {mean.g:F2}, {mean.b:F2}, {mean.a:F2}) "
                    + $"blend {look.Src}/{look.Dst} {look.Op} alpha {look.SrcAlpha}/{look.DstAlpha} mask {look.Mask} test {look.Test} write {look.Write} form {look.Form} texture {texture}");
                lines++;
            }
            text.Append($"\n  and {small} smaller draw(s)");
            Debug.Log(text.ToString());
        }

        private IEnumerator Capture(uint update, string named = null)
        {
            // the moment the picture is of (the frame's, not the later one the file is written at)
            double at = _runtime.Now - _first;
            yield return new WaitForEndOfFrame();
            Texture2D rgba = null, rgb = null;
            try
            {
                string dir = Path.GetFullPath(_dir);
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"{Name}{(_tag == null ? "" : "-" + _tag)}-{(named ?? _captured.ToString(_clip ? "000" : "00", CultureInfo.InvariantCulture))}.png");
                rgba = ScreenCapture.CaptureScreenshotAsTexture();
                if (_clip && named == null)
                {
                    // a clip's frame: only the read-back here; the PNG is made and written by a worker
                    var pixels = rgba.GetPixels32();
                    int width = rgba.width, height = rgba.height;
                    Interlocked.Increment(ref _writing);
                    Task.Run(() =>
                    {
                        try
                        {
                            var bytes = new byte[pixels.Length * 3];
                            for (int i = 0, o = 0; i < pixels.Length; i++) { bytes[o++] = pixels[i].r; bytes[o++] = pixels[i].g; bytes[o++] = pixels[i].b; }
                            File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(bytes, GraphicsFormat.R8G8B8_SRGB, (uint)width, (uint)height));
                        }
                        catch (Exception e) { Debug.LogError($"ffx selftest {Name}: picture {path} not written: {e.Message}"); }
                        finally { Interlocked.Decrement(ref _writing); }
                    });
                    Debug.Log($"ffx selftest {Name}: picture {path} at update {update}, effect time {at:F3} s{Where(width, height)} [{EffectReplacements.Find(Key)?.Describe()}]");
                    _captured++; _busy = false;
                    yield break;
                }
                // the classic target's alpha is a blend channel, not the picture's transparency
                rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest {Name}: picture {path} at update {update}, effect time {at:F3} s [{EffectReplacements.Find(Key)?.Describe()}]");
                if (named != null) yield break;
                if (_listQuads) ListQuads(rgba.width, rgba.height);
                if (_listFrame) ListFrame();
                if (_listDeath) ListDeath(rgba.width, rgba.height);
            }
            finally
            {
                if (rgba != null) UnityEngine.Object.Destroy(rgba);
                if (rgb != null) UnityEngine.Object.Destroy(rgb);
            }
            if (named == null) { _captured++; _busy = false; }
        }

        // a clip's picture: where the first death's burst is in it (pixels from the top left), for a crop that follows it
        private string Where(int width, int height)
        {
            var camera = StateView3D.ClassicCamera;
            if (!(EffectReplacements.Find(Key) is PyreSmoke smoke) || camera == null || !smoke.Centre(0, out var centre)) return "";
            var p = camera.WorldToViewportPoint(centre);
            return p.z > 0 ? FormattableString.Invariant($", burst at {p.x * width:F0} {(1 - p.y) * height:F0}") : "";
        }

        private IEnumerator RunPauseCheck(GameHost host, PyreSmoke smoke)
        {
            int w0 = Screen.width, h0 = Screen.height;
            double speed0 = host.Game.Speed;
            bool ok = true;
            var notes = new System.Text.StringBuilder();
            try
            {
                // 1. Steady paused frames skip rebuilds while keeping the live death burst.
                long b0 = smoke.Builds, s0 = smoke.PausedBuildsSkipped;
                for (int i = 0; i < 10; i++) yield return null;
                long bHeld = smoke.Builds - b0, sHeld = smoke.PausedBuildsSkipped - s0;
                bool heldOk = smoke.Showing > 0 && smoke.Indices > 0 && bHeld == 0 && sHeld >= 8;
                ok &= heldOk;
                notes.Append($"held(showing={smoke.Showing},idx={smoke.Indices},builds=+{bHeld},skips=+{sHeld})");
                if (_dir != null) yield return Capture(0, "pause-0-held");

                // 2. Window resize while paused rebuilds, then resumes skipping.
                long bBeforeResize = smoke.Builds;
                int targetW = w0 == 1024 ? 1280 : 1024, targetH = h0 == 576 ? 720 : 576;
                Screen.SetResolution(targetW, targetH, FullScreenMode.Windowed);
                for (int i = 0; i < 30 && Screen.width == w0 && Screen.height == h0; i++) yield return null;
                for (int i = 0; i < 4; i++) yield return null;
                long bAfterResize = smoke.Builds;
                long sBeforeResizeHold = smoke.PausedBuildsSkipped;
                for (int i = 0; i < 8; i++) yield return null;
                long bResizeHold = smoke.Builds - bAfterResize;
                long sResizeHold = smoke.PausedBuildsSkipped - sBeforeResizeHold;
                bool resizeOk = smoke.Showing > 0 && smoke.Indices > 0 && bAfterResize > bBeforeResize && bResizeHold == 0 && sResizeHold >= 6;
                ok &= resizeOk;
                notes.Append($" resize({w0}x{h0}->{Screen.width}x{Screen.height},builds=+{bAfterResize - bBeforeResize},holdBuilds=+{bResizeHold},holdSkips=+{sResizeHold})");
                if (_dir != null) yield return Capture(0, "pause-1-resized");

                // 3. Speed x2 while paused keeps the burst frozen (no drift, no spurious rebuild).
                long bBeforeSpeed = smoke.Builds, sBeforeSpeed = smoke.PausedBuildsSkipped;
                double clockBeforeSpeed = _runtime.Now;
                host.Game.SetSpeed(2.0);
                for (int i = 0; i < 8; i++) yield return null;
                long bSpeed = smoke.Builds - bBeforeSpeed, sSpeed = smoke.PausedBuildsSkipped - sBeforeSpeed;
                double driftSpeed = Math.Abs(_runtime.Now - clockBeforeSpeed);
                bool speedOk = smoke.Showing > 0 && smoke.Indices > 0 && bSpeed == 0 && sSpeed >= 6 && driftSpeed == 0;
                ok &= speedOk;
                notes.Append($" x2(builds=+{bSpeed},skips=+{sSpeed},drift={driftSpeed:G3})");
                if (_dir != null) yield return Capture(0, "pause-2-speed2x");

                // 4. F7 while paused switches to Classic (clears Remastered bursts) and back to Remastered.
                Looks.LiveLook.Toggle("FxPauseCheck");
                for (int i = 0; i < 4; i++) yield return null;
                bool classicOk = Looks.LiveLook.Classic && smoke.Showing == 0 && smoke.Indices == 0;
                ok &= classicOk;
                notes.Append($" f7Classic(classic={Looks.LiveLook.Classic},showing={smoke.Showing})");
                if (_dir != null) yield return Capture(0, "pause-3-f7-classic");

                Looks.LiveLook.Toggle("FxPauseCheck");
                for (int i = 0; i < 4; i++) yield return null;
                long bBeforeShow = smoke.Builds;
                bool shown = smoke.Show(2, 1.5f, 35f, 9f);
                yield return null;
                yield return null;
                long bAfterShow = smoke.Builds;
                long sBeforePostF7 = smoke.PausedBuildsSkipped;
                for (int i = 0; i < 6; i++) yield return null;
                long bPostF7Hold = smoke.Builds - bAfterShow, sPostF7Hold = smoke.PausedBuildsSkipped - sBeforePostF7;
                bool backOk = !Looks.LiveLook.Classic && shown && smoke.Showing > 0 && smoke.Indices > 0
                    && bAfterShow > bBeforeShow && bPostF7Hold == 0 && sPostF7Hold >= 4;
                ok &= backOk;
                notes.Append($" f7Back(classic={Looks.LiveLook.Classic},builds=+{bAfterShow - bBeforeShow},holdBuilds=+{bPostF7Hold},holdSkips=+{sPostF7Hold})");
                if (_dir != null) yield return Capture(0, "pause-4-f7-remastered");
            }
            finally
            {
                host.Game.SetSpeed(speed0);
                Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
                _pauseCheckOk = ok;
                _pauseCheckLine = (ok ? "OK " : "FAIL ") + notes.ToString();
                _pauseCheckDone = true;
            }
        }

        private void Finish(bool success, string note)
        {
            _done = true;
            Debug.Log($"ffx selftest {Name}: {(success ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
