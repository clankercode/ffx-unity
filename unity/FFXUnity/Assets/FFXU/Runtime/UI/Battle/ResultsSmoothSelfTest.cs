#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B314's live smoothness check: <c>--selftest-results-smooth --devsave=7 --battle=8,0,4</c>.
    /// Samples every rendered frame's panel, section and row rects during a real battle end and staged party/item/
    /// exchange transitions, failing if any rect jumps more than <see cref="BaseStepLimit"/> (1/8 of a 46 px row)
    /// outside a deliberate animation's curve.
    /// <list type="bullet">
    /// <item><c>--results-smooth-observe</c>: logs every jump without failing (for baseline before-fix audits).</item>
    /// <item><c>--results-smooth-clip=DIR</c>: captures 60 fps frames of the live battle end.</item>
    /// <item><c>--results-smooth-staged-clip=DIR</c>: captures 60 fps frames of the staged transitions.</item>
    /// <item><c>--results-smooth-log=FILE</c>: writes per-frame rect CSV under the data folder (or absolute path).</item>
    /// <item><c>--results-smooth-cost</c>: measures uncapped main-thread time of <see cref="BattleEndView"/> and the
    /// full frame while animating and once settled (mean, p95, p99) plus managed allocations.</item>
    /// <item><c>--results-smooth-live-only</c>: runs only the real battle end (skips staged transitions).</item>
    /// </list>
    /// </summary>
    internal sealed class ResultsSmoothSelfTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c;
        /// <summary>1/8 of a standard 46 px member row height: max single-frame move/resize outside an animation curve.</summary>
        internal const float BaseStepLimit = 46f / 8f;

        private readonly struct Tracked
        {
            public readonly string Name;
            public readonly Func<BattleEndView, VisualElement?> Get;
            public readonly bool IsRow;

            public Tracked(string name, Func<BattleEndView, VisualElement?> get, bool isRow = false)
            {
                Name = name;
                Get = get;
                IsRow = isRow;
            }
        }

        private static readonly Tracked[] Elements = BuildTracked();

        private static Tracked[] BuildTracked()
        {
            var list = new List<Tracked>
            {
                new("panel", v => v.PanelElement),
                new("ap", v => v.ApSectionElement),
                new("spoils", v => v.SpoilsElement),
                new("gil", v => v.GilSectionElement),
                new("items", v => v.ItemsColumn),
                new("gear", v => v.GearColumn),
                new("held", v => v.HeldColumnElement),
                new("tray", v => v.ModelsTrayElement),
                new("full", v => v.FullBannerElement),
                new("hint", v => v.HintElement),
            };
            for (int i = 0; i < ResultsModel.MaxMembers; i++)
            {
                int idx = i;
                list.Add(new Tracked("row" + idx, v => v.MemberRowElement(idx), true));
            }
            for (int i = 0; i < 8; i++)
            {
                int idx = i;
                list.Add(new Tracked("item" + idx, v => v.ItemRowElement(idx), true));
            }
            return list.ToArray();
        }

        private struct PrevState
        {
            public bool Valid;
            public bool Shown;
            public float Opacity;
            public Rect Bound;
        }

        private readonly PrevState[] _prev = new PrevState[Elements.Length];
        private bool _samplingOpen;
        private bool _hasBaselineFrame;
        private int _openFrameIndex;
        private int _totalSampledFrames;
        private int _liveFrames, _stagedFrames, _settledFrames;
        private int _jumpCount, _liveJumps, _stagedJumps;
        private float _maxStepOverall, _maxStepOutsideAnim, _maxStepLive, _maxStepStaged, _maxStepSettled;
        private string _worstOverall = "none", _worstOutside = "none";
        private string _stageLabel = "live";
        private double _lastSampleTime;

        private int _phase, _frame;
        private double _started, _entered, _readySince = -1, _battleCleanSince = -1, _nextTap, _progressAt;
        private double _stateSince;
        private uint _lastUpdate, _lastEndState = uint.MaxValue;
        private bool _finish, _observe, _cost, _costStarted, _liveOnly, _clipActive, _clipDone, _stagedClipActive;
        private string? _clipDir, _stagedClipDir, _logPath;
        private FrameClip? _clip, _stagedClip;
        private StreamWriter? _csv;
        private Coroutine? _sampler;
        private readonly List<string> _jumpSamples = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-results-smooth")) return;
            new GameObject("Results smooth check").AddComponent<ResultsSmoothSelfTest>();
        }

        private void Awake()
        {
            _started = _entered = _progressAt = _stateSince = Time.realtimeSinceStartupAsDouble;
            _observe = GameSettings.Flag("results-smooth-observe");
            _cost = GameSettings.Flag("results-smooth-cost");
            _liveOnly = GameSettings.Flag("results-smooth-live-only");
            if (GameSettings.Arg("results-smooth-clip") is { } cdir)
            {
                _clipDir = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
            }
            if (GameSettings.Arg("results-smooth-staged-clip") is { } scdir)
            {
                _stagedClipDir = Path.IsPathRooted(scdir) ? scdir : Path.Combine(Paths.Data, scdir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
            }
            if (GameSettings.Arg("results-smooth-log") is { } lpath)
            {
                _logPath = Path.IsPathRooted(lpath) ? lpath : Path.Combine(Paths.Data, lpath);
                if (Path.GetDirectoryName(_logPath) is { } parent && parent.Length > 0)
                    Directory.CreateDirectory(parent);
                _csv = new StreamWriter(_logPath) { AutoFlush = false };
                _csv.WriteLine("frame,clip_frame,stage,update,state,members,exchange,animating,dt_ms,element,shown,x,y,w,h,dx,dy,dw,dh,max_delta,allowed,pop");
            }
            _sampler = StartCoroutine(SampleEndOfFrame());
        }

        private void OnDestroy()
        {
            BattleEndView.CountAllocations = false;
            _clip?.Close();
            _stagedClip?.Close();
            _csv?.Dispose();
        }

        private void ResetPrev()
        {
            Array.Clear(_prev, 0, _prev.Length);
            _hasBaselineFrame = false;
            _openFrameIndex = 0;
            _lastSampleTime = Time.realtimeSinceStartupAsDouble;
        }

        private IEnumerator SampleEndOfFrame()
        {
            var eof = new WaitForEndOfFrame();
            while (!_finish)
            {
                yield return eof;
                if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) continue;
                var s = host.View.Current;
                var view = ui.Battle.End;
                uint update = s?.Update ?? 0;

                if (_clipActive && _clip != null)
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 60;
                    _clip.Frame(update);
                }
                if (_stagedClipActive && _stagedClip != null)
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = 60;
                    _stagedClip.Frame(update);
                }

                if (_costStarted) continue;
                if (!view.Open)
                {
                    if (_samplingOpen)
                    {
                        _samplingOpen = false;
                        ResetPrev();
                    }
                    continue;
                }

                if (!_samplingOpen)
                {
                    _samplingOpen = true;
                    ResetPrev();
                }

                SampleFrame(view, s, _clipActive && _clip != null ? _clip.Frames - 1 : (_stagedClipActive && _stagedClip != null ? _stagedClip.Frames - 1 : -1));
            }
        }

        private void SampleFrame(BattleEndView view, Snapshot? s, int clipFrame)
        {
            var panelEl = view.PanelElement;
            if (panelEl == null) return;
            var pb = panelEl.worldBound;
            if (pb.width < 1f || pb.height < 1f || float.IsNaN(pb.width) || float.IsNaN(pb.height))
                return;
            // Wait until the panel's opening fade actually becomes visible (> 0.02 opacity) to capture the baseline frame.
            if (!_hasBaselineFrame && panelEl.parent != null && panelEl.parent.resolvedStyle.opacity <= 0.02f)
                return;

            double now = Time.realtimeSinceStartupAsDouble;
            float dt = _hasBaselineFrame ? Mathf.Clamp((float)(now - _lastSampleTime), 0.0001f, 0.1f) : (1f / 60f);
            _lastSampleTime = now;

            var end = view.Staged ?? s?.Menus.BattleEnd;
            uint state = end?.State ?? 0;
            if (view.Staged == null && ResultsBackdropCapture.IsClosingState(state))
                return;
            uint update = s?.Update ?? 0;
            int members = view.ActiveMemberCount;
            bool exchange = view.ExchangeOpen;
            bool animating = view.IsAnimatingForTest;
            float curveAllowance = animating ? view.CurveMaxStepForTest(dt) : 0f;
            float allowed = Math.Max(BaseStepLimit, curveAllowance);

            _openFrameIndex++;
            if (!_hasBaselineFrame)
            {
                for (int i = 0; i < Elements.Length; i++)
                {
                    var el = Elements[i].Get(view);
                    if (el == null) continue;
                    bool shown = IsElementShown(el, out var r, out float op);
                    _prev[i] = new PrevState { Valid = true, Shown = shown, Opacity = op, Bound = r };
                    WriteCsvRow(clipFrame, update, state, members, exchange, animating, dt, Elements[i].Name, shown, r, 0, 0, 0, 0, 0, allowed, false);
                }
                _hasBaselineFrame = true;
                return;
            }

            _totalSampledFrames++;
            bool isStaged = view.Staged != null;
            if (isStaged) _stagedFrames++; else _liveFrames++;
            if (!animating) _settledFrames++;

            for (int i = 0; i < Elements.Length; i++)
            {
                var el = Elements[i].Get(view);
                if (el == null) continue;
                bool shown = IsElementShown(el, out var r, out float op);
                var prev = _prev[i];

                float dx = 0f, dy = 0f, dw = 0f, dh = 0f, maxDelta = 0f;
                view.CurveMaxStepForElement(Elements[i].Name, out float posAllowed, out float sizeAllowed);
                float elAllowed = Math.Max(posAllowed, sizeAllowed);
                bool pop = false;
                string kind = "";
                if (prev.Valid)
                {
                    if (shown && prev.Shown)
                    {
                        dx = r.x - prev.Bound.x;
                        dy = r.y - prev.Bound.y;
                        dw = r.width - prev.Bound.width;
                        dh = r.height - prev.Bound.height;
                        float posDelta = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        float sizeDelta = Math.Max(Math.Abs(dw), Math.Abs(dh));
                        maxDelta = Math.Max(posDelta, sizeDelta);
                        pop = posDelta > posAllowed || sizeDelta > sizeAllowed;
                        elAllowed = sizeDelta > sizeAllowed ? sizeAllowed : posAllowed;
                        kind = "move/resize";
                    }
                    else if (shown && !prev.Shown)
                    {
                        // Appeared from hidden: if smoothly fading in during a deliberate cross-fade (opacity <= 0.25),
                        // use the smaller dimension weighted by opacity; an abrupt pop (opacity > 0.25 or not animating)
                        // is checked at full height/min-dimension.
                        dw = r.width;
                        dh = r.height;
                        float dim = Math.Min(r.width, r.height);
                        maxDelta = (animating && op <= 0.25f) ? dim * op : dim;
                        pop = maxDelta > sizeAllowed;
                        elAllowed = sizeAllowed;
                        kind = "appear";
                    }
                    else if (!shown && prev.Shown)
                    {
                        // Disappeared: if smoothly faded out (prev.Opacity <= 0.25 during animation), weight by prev.Opacity.
                        dw = -prev.Bound.width;
                        dh = -prev.Bound.height;
                        float dim = Math.Min(prev.Bound.width, prev.Bound.height);
                        maxDelta = (animating && prev.Opacity <= 0.25f) ? dim * prev.Opacity : dim;
                        pop = maxDelta > sizeAllowed;
                        elAllowed = sizeAllowed;
                        kind = "disappear";
                    }
                }

                if (maxDelta > _maxStepOverall)
                {
                    _maxStepOverall = maxDelta;
                    _worstOverall = $"{_stageLabel} f{_openFrameIndex} {Elements[i].Name} {kind} {maxDelta:F1}px";
                }
                if (isStaged && maxDelta > _maxStepStaged) _maxStepStaged = maxDelta;
                if (!isStaged && maxDelta > _maxStepLive) _maxStepLive = maxDelta;
                if (!animating)
                {
                    if (maxDelta > _maxStepSettled) _maxStepSettled = maxDelta;
                    if (maxDelta > _maxStepOutsideAnim)
                    {
                        _maxStepOutsideAnim = maxDelta;
                        _worstOutside = $"{_stageLabel} f{_openFrameIndex} {Elements[i].Name} {kind} {maxDelta:F1}px";
                    }
                }

                if (pop)
                {
                    _jumpCount++;
                    if (isStaged) _stagedJumps++; else _liveJumps++;
                    string msg = $"stage={_stageLabel} f={_openFrameIndex} clip={clipFrame} upd={update} st=0x{state:x} m={members} ex={(exchange ? 1 : 0)} anim={(animating ? 1 : 0)} "
                        + $"el={Elements[i].Name} {kind} delta={maxDelta:F1}px (allowed {elAllowed:F1}, op={prev.Opacity:F2}->{op:F2}) "
                        + $"dx={dx:F1} dy={dy:F1} dw={dw:F1} dh={dh:F1} "
                        + $"prev=({prev.Bound.x:F1},{prev.Bound.y:F1},{prev.Bound.width:F1},{prev.Bound.height:F1})->now=({r.x:F1},{r.y:F1},{r.width:F1},{r.height:F1})";
                    if (_jumpSamples.Count < 80) _jumpSamples.Add(msg);
                    Debug.Log("ffx results-smooth POP: " + msg);
                }

                if (maxDelta > 0.25f || pop)
                    WriteCsvRow(clipFrame, update, state, members, exchange, animating, dt, Elements[i].Name, shown, r, dx, dy, dw, dh, maxDelta, elAllowed, pop);

                _prev[i] = new PrevState { Valid = true, Shown = shown, Opacity = op, Bound = r };
            }
        }

        private void WriteCsvRow(int clipFrame, uint update, uint state, int members, bool exchange, bool animating,
            float dt, string name, bool shown, Rect r, float dx, float dy, float dw, float dh, float maxDelta, float allowed, bool pop)
        {
            if (_csv == null) return;
            _csv.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},0x{4:x},{5},{6},{7},{8:F2},{9},{10},{11:F2},{12:F2},{13:F2},{14:F2},{15:F2},{16:F2},{17:F2},{18:F2},{19:F2},{20:F2},{21}",
                _openFrameIndex, clipFrame, _stageLabel, update, state, members, exchange ? 1 : 0, animating ? 1 : 0,
                dt * 1000f, name, shown ? 1 : 0, r.x, r.y, r.width, r.height, dx, dy, dw, dh, maxDelta, allowed, pop ? 1 : 0));
        }

        private static bool IsElementShown(VisualElement el, out Rect bound, out float effectiveOpacity)
        {
            bound = el.worldBound;
            effectiveOpacity = 1f;
            for (var p = el; p != null; p = p.parent)
            {
                if (p.resolvedStyle.display != DisplayStyle.Flex || p.resolvedStyle.visibility != Visibility.Visible)
                {
                    effectiveOpacity = 0f;
                    return false;
                }
                effectiveOpacity *= p.resolvedStyle.opacity;
                if (effectiveOpacity <= 0.005f) return false;
            }
            if (float.IsNaN(bound.width) || float.IsNaN(bound.height)) return false;
            return bound.width > 0.5f && bound.height > 0.5f;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                Finish(false, $"timed out in phase {_phase}");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (!_costStarted && now - _progressAt > 8.0)
            {
                Finish(false, $"game update stalled at {s.Update} in phase {_phase}");
                return;
            }

            var end = s.Menus.BattleEnd;
            var view = ui.Battle.End;

            // Start 60 fps clip recording as soon as the battle-end fade or results opening begins.
            bool fadeOut = ResultsBackdropCapture.HasFadeOut(s, Effects.EffectsRuntime.Instance?.Fade.Visible == true);
            if (_phase == 1 && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && ResultsBackdropCapture.IsBattleMap(s.World.Level) && !fadeOut)
            {
                if (_battleCleanSince < 0) _battleCleanSince = now;
            }
            if (_clipDir != null && _clip == null && !_clipDone && _phase == 1
                && ((_battleCleanSince >= 0 && fadeOut) || (end.Open && view.Open)))
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _clip = new FrameClip(_clipDir, 1200);
                _clipActive = true;
                Debug.Log($"ffx results-smooth: live clip recording started at update {s.Update}");
            }

            switch (_phase)
            {
                // Phase 0: wait for clean field, then start battle.
                case 0 when FieldReady(s, now) && _frame > 30:
                {
                    string[] parts = (GameSettings.Arg("battle") ?? "17,0,1").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field)
                        || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue battle"); break; }
                    Next(now);
                    break;
                }

                // Phase 1: fight through battle until BattleEnd opens.
                case 1 when end.Open && view.Open:
                    _stageLabel = "live";
                    _lastEndState = end.State;
                    _stateSince = now;
                    Debug.Log($"ffx results-smooth: live results opened at update {s.Update}, state=0x{end.State:x}, members={view.ActiveMemberCount}");
                    Next(now);
                    break;
                case 1 when s.World.Battle && now >= _nextTap:
                    Tap(host, now, 0.25);
                    break;

                // Phase 2: let AP rows join, AP count, gil count, and spoils settle naturally; only tap Confirm when the game waits.
                case 2:
                {
                    if (!end.Open && !s.World.Battle) { Finish(false, "results closed before inspection"); break; }
                    if (end.State != _lastEndState) { _lastEndState = end.State; _stateSince = now; }
                    var r = BattleData.Shared.Results;
                    bool countingNow = (end.State >= 0xa && end.State <= 0xd) || (end.State >= 0x14 && end.State <= 0x18);
                    if (r.Done && end.State >= 0x1a && now - _stateSince > 1.2)
                    {
                        if (_cost) { _phase = 10; _entered = now; break; }
                        Tap(host, now, 0.5);
                        Next(now);
                        break;
                    }
                    if (!countingNow && end.State < 0x1a && now - _stateSince > 0.9 && now >= _nextTap)
                        Tap(host, now, 0.9);
                    break;
                }

                // Phase 3: wait for live results to close cleanly.
                case 3 when !end.Open && !view.Open:
                    _clipActive = false;
                    _clipDone = true;
                    if (_liveOnly)
                    {
                        _phase = 90;
                        StartCoroutine(DrainClipsAndFinish());
                    }
                    else
                    {
                        _phase = 5;
                        _entered = now;
                        StartCoroutine(RunStagedTransitions(s, view));
                    }
                    break;
                case 3 when end.Open && now - _entered > 2.5 && now >= _nextTap:
                    Tap(host, now, 0.6);
                    break;

                // Phase 10: cost benchmark (settled + animating).
                case 10 when !_costStarted:
                    _costStarted = true;
                    _clipActive = false;
                    StartCoroutine(RunCost(s, view));
                    break;
            }
        }

        private IEnumerator RunStagedTransitions(Snapshot s, BattleEndView view)
        {
            if (_stagedClipDir != null)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _stagedClip = new FrameClip(_stagedClipDir, 1500);
                _stagedClipActive = true;
            }

            // Wait a couple of frames cleanly closed before opening staged sequence.
            yield return new WaitForSecondsRealtime(0.15f);

            var data = BattleData.Shared;
            var e = new BattleEnd();
            var v = new BattleView();

            void Apply(string label, int[] memberIds, int items, int gear, bool full, uint state, bool picked, uint gilLeft = 0)
            {
                _stageLabel = label;
                PopulateStaged(s, data, e, v, memberIds, items, gear, full, state, picked, gilLeft);
                view.Staged = e;
                view.StagedView = v;
                view.StagedAllowLeave = true;
                _progressAt = Time.realtimeSinceStartupAsDouble;
                Debug.Log($"ffx results-smooth: staged '{label}' (m={memberIds.Length}, items={items}, gear={gear}, full={full}, st=0x{state:x}, picked={picked}, gilLeft={gilLeft})");
            }

            // 1-member party open, then smooth joins up to 7 members and mid-animation retargeting.
            Apply("staged-open-1m", new[] { 0 }, 1, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-open-2m", new[] { 0, 1 }, 1, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-join-3m", new[] { 0, 1, 2 }, 1, 1, false, 0x1a, false);
            // Retarget mid-animation (after 0.10s, while row 2 is still growing): member 3 joins while member 1 leaves.
            yield return new WaitForSecondsRealtime(0.10f);
            Apply("staged-retarget-join-leave", new[] { 0, 2, 3 }, 1, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-join-4m", new[] { 0, 1, 2, 3 }, 1, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-join-5m-dense", new[] { 0, 1, 2, 3, 4 }, 2, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-join-7m-max", new[] { 0, 1, 2, 3, 4, 5, 6 }, 8, 2, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.60f);
            if (!_observe && !view.SpoilsFit) { Finish(false, "staged-join-7m-max: SpoilsFit failed with 7 members and 8 items"); yield break; }

            // Middle member (1) leaves: rows below slide up smoothly.
            Apply("staged-leave-mid-5m", new[] { 0, 2, 3, 4, 5 }, 2, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-leave-4m-undense", new[] { 0, 2, 3, 4 }, 2, 1, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-gil-counting", new[] { 0, 2, 3, 4 }, 2, 1, false, 0x18, false, gilLeft: 620);
            yield return new WaitForSecondsRealtime(0.50f);

            Apply("staged-gil-done", new[] { 0, 2, 3, 4 }, 2, 1, false, 0x1a, false, gilLeft: 0);
            yield return new WaitForSecondsRealtime(0.50f);

            Apply("staged-many-spoils", new[] { 0, 2, 3, 4 }, 6, 4, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.60f);

            Apply("staged-max-spoils", new[] { 0, 2, 3, 4 }, 8, 6, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.60f);

            Apply("staged-full-warn", new[] { 0, 2, 3, 4 }, 4, 3, true, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.55f);
            if (!_observe && view.FullBannerElement.worldBound.height < 24f)
            { Finish(false, $"staged-full-warn: gear-full banner crushed to {view.FullBannerElement.worldBound.height:F1}px"); yield break; }

            // Enter exchange while a member row (5) is still growing in (0.08s after join).
            Apply("staged-join-before-exchange", new[] { 0, 2, 3, 4, 5 }, 4, 3, true, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.08f);
            Apply("staged-exchange-enter", new[] { 0, 2, 3, 4 }, 4, 3, true, 0x20, false);
            yield return new WaitForSecondsRealtime(0.75f);
            if (!_observe && view.FullBannerElement.worldBound.height < 24f)
            { Finish(false, $"staged-exchange-enter: gear-full banner crushed to {view.FullBannerElement.worldBound.height:F1}px"); yield break; }
            if (!_observe && (!view.SpoilsFit || !view.SpoilTilesClearText))
            { Finish(false, $"staged-exchange-enter: layout check failed (SpoilsFit={view.SpoilsFit}, ClearText={view.SpoilTilesClearText})"); yield break; }

            Apply("staged-exchange-pick", new[] { 0, 2, 3, 4 }, 4, 3, true, 0x25, true);
            yield return new WaitForSecondsRealtime(0.55f);

            Apply("staged-exchange-7m", new[] { 0, 1, 2, 3, 4, 5, 6 }, 4, 3, true, 0x22, false);
            yield return new WaitForSecondsRealtime(0.60f);
            if (!_observe && (!view.SpoilsFit || view.FullBannerElement.worldBound.height < 24f))
            { Finish(false, $"staged-exchange-7m: SpoilsFit={view.SpoilsFit}, fullH={view.FullBannerElement.worldBound.height:F1}px"); yield break; }

            Apply("staged-exchange-exit", new[] { 0, 1, 2 }, 2, 2, false, 0x1a, false);
            yield return new WaitForSecondsRealtime(0.70f);

            view.Staged = null;
            view.StagedView = null;
            view.StagedAllowLeave = false;
            yield return new WaitForSecondsRealtime(0.25f);

            _stagedClipActive = false;
            yield return StartCoroutine(DrainClipsAndFinish());
        }

        private static readonly int[] CostMembers2 = { 0, 1 };
        private static readonly int[] CostMembers3 = { 0, 1, 2 };
        private static readonly int[] CostMembers4 = { 0, 1, 2, 3 };
        private static readonly int[] CostMembers6 = { 0, 1, 2, 3, 4, 5 };

        private static void PopulateStaged(Snapshot s, BattleData data, BattleEnd e, BattleView v,
            int[] memberIds, int items, int gear, bool full, uint state, bool picked, uint gilLeft = 0)
        {
            e.Open = true;
            e.State = state;
            e.GearFull = full;
            e.GilWon = 1250;
            e.GilLeft = gilLeft;
            e.GilStep = 25;
            e.Side = 0;
            e.Cursor = 1;
            e.CursorWon = 0;
            e.Picked = picked;
            if (e.Ap == null || e.Ap.Length != 4 * BattleView.MaxCharacters)
                e.Ap = new byte[4 * BattleView.MaxCharacters];
            else
                Array.Clear(e.Ap, 0, e.Ap.Length);
            e.Rows.Clear();
            e.Items.Clear();
            e.GearSpoils.Clear();

            v.CharacterCount = BattleView.MaxCharacters;
            v.GearCount = 0;
            v.GearKana = false;
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);

            var sampleWeapons = new List<(ushort NameId, byte Char)>();
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || !m.WeaponGear.Used || m.Index >= 8) continue;
                sampleWeapons.Add((m.WeaponGear.NameId, m.WeaponGear.Character));
                for (int copy = 0; copy < 5 && v.GearCount < 24; copy++)
                    v.Gear[v.GearCount++] = new GearInfo
                    {
                        Id = 0x5000 + v.GearCount,
                        NameRecord = m.WeaponGear.NameId,
                        Character = m.WeaponGear.Character,
                        InUse = copy != 3,
                        WornBy = copy == 0 ? m.Index : 0xff,
                    };
            }
            if (sampleWeapons.Count == 0)
                sampleWeapons.Add((0x5001, 0));

            for (int i = 0; i < memberIds.Length && i < 7; i++)
            {
                e.Rows.Add(new BattleEndRow { Character = (short)memberIds[i], Kind = 2, InParty = i < 3 });
            }

            ushort[] itemIds = { 0x2000, 0x2001, 0x2004, 0x2006, 0x2046, 0x2047, 0x2048, 0x2049 };
            for (int i = 0; i < items && i < itemIds.Length; i++)
                e.Items.Add(new ItemStack { Slot = (byte)i, Id = itemIds[i], Count = (byte)(1 + (i % 3)) });

            for (int g = 0; g < gear && g < 6; g++)
            {
                var sw = sampleWeapons[g % sampleWeapons.Count];
                e.GearSpoils.Add(new GearSpoil
                {
                    Id = (ushort)(0xb000 + g),
                    Used = true,
                    NameId = sw.NameId,
                    Character = sw.Char,
                });
            }

            e.GearList = v.GearCount;
            e.Top = Math.Max(0, Math.Min(3, v.GearCount - 6));
        }

        private IEnumerator RunCost(Snapshot s, BattleEndView view)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            BattleEndView.CountAllocations = true;
            yield return new WaitForSecondsRealtime(0.8f);

            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var main = Recorder(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            var render = Recorder(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            var presentWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var targetWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");

            const int rounds = 3;
            const double seconds = 4.0;
            const int cap = 16384;
            var viewMs = new[] { new List<double>(cap), new List<double>(cap) };
            var mainWork = new[] { new List<double>(cap), new List<double>(cap) };
            var renderWork = new[] { new List<double>(cap), new List<double>(cap) };
            var gpuWork = new[] { new List<double>(cap), new List<double>(cap) };
            var frameGap = new[] { new List<double>(cap), new List<double>(cap) };
            var ownBytes = new long[2];
            var ownFrames = new int[2];
            double tickToMs = 1000.0 / Stopwatch.Frequency;

            var data = BattleData.Shared;
            var e = new BattleEnd();
            var v = new BattleView();

            for (int round = 0; round < rounds; round++)
            {
                for (int p = 0; p < 2; p++)
                {
                    // p == 0: settled (real settled results screen)
                    // p == 1: animating (rapidly retargeting staged member counts + spoils + exchange every 0.25s)
                    if (p == 0)
                    {
                        view.Staged = null;
                        view.StagedView = null;
                    }
                    else
                    {
                        PopulateStaged(s, data, e, v, CostMembers2, 1, 1, false, 0x1a, false);
                        view.Staged = e;
                        view.StagedView = v;
                        view.StagedAllowLeave = true;
                    }
                    yield return new WaitForSecondsRealtime(0.6f);

                    long lastTicks = view.RenderTicks + view.TickTicks;
                    long lastOwnAlloc = view.OwnAllocated;
                    double until = Time.realtimeSinceStartupAsDouble + seconds;
                    double nextStep = Time.realtimeSinceStartupAsDouble + 0.22;
                    int animPhase = 0;
                    while (Time.realtimeSinceStartupAsDouble < until)
                    {
                        yield return null;
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (p == 1 && now >= nextStep)
                        {
                            nextStep = now + 0.22;
                            animPhase = (animPhase + 1) % 6;
                            switch (animPhase)
                            {
                                case 0: PopulateStaged(s, data, e, v, CostMembers2, 1, 1, false, 0x1a, false); break;
                                case 1: PopulateStaged(s, data, e, v, CostMembers4, 4, 2, false, 0x1a, false); break;
                                case 2: PopulateStaged(s, data, e, v, CostMembers6, 6, 4, false, 0x1a, false); break;
                                case 3: PopulateStaged(s, data, e, v, CostMembers4, 3, 3, true, 0x20, false); break;
                                case 4: PopulateStaged(s, data, e, v, CostMembers4, 3, 3, true, 0x25, true); break;
                                case 5: PopulateStaged(s, data, e, v, CostMembers3, 2, 1, false, 0x1a, false); break;
                            }
                            view.Staged = e;
                            view.StagedView = v;
                            view.StagedAllowLeave = true;
                        }
                        long curTicks = view.RenderTicks + view.TickTicks;
                        long curOwn = view.OwnAllocated;
                        viewMs[p].Add(Math.Max(0, curTicks - lastTicks) * tickToMs);
                        ownBytes[p] += Math.Max(0, curOwn - lastOwnAlloc);
                        ownFrames[p]++;
                        lastTicks = curTicks;
                        lastOwnAlloc = curOwn;

                        frameGap[p].Add(Time.unscaledDeltaTime * 1000.0);
                        if (main.Valid && main.Count > 0 && main.LastValue > 0)
                        {
                            double m = main.LastValue * 1e-6;
                            double w1 = presentWait.Valid && presentWait.Count > 0 ? Math.Max(0.0, presentWait.LastValue * 1e-6) : 0.0;
                            double w2 = targetWait.Valid && targetWait.Count > 0 ? Math.Max(0.0, targetWait.LastValue * 1e-6) : 0.0;
                            mainWork[p].Add(Math.Max(0.0, m - w1 - w2));
                        }
                        if (render.Valid && render.Count > 0 && render.LastValue > 0)
                            renderWork[p].Add(render.LastValue * 1e-6);
                        if (gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0)
                            gpuWork[p].Add(gpu.LastValue * 1e-6);
                    }
                }
            }

            view.Staged = null;
            view.StagedView = null;
            view.StagedAllowLeave = false;
            BattleEndView.CountAllocations = false;
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (presentWait.Valid) presentWait.Dispose();
            if (targetWait.Valid) targetWait.Dispose();

            string[] labels = { "settled", "animating" };
            var vStats = new (double Mean, double P95, double P99)[2];
            var mStats = new (double Mean, double P95, double P99)[2];
            var rStats = new (double Mean, double P95, double P99)[2];
            var gStats = new (double Mean, double P95, double P99)[2];
            var fStats = new (double Mean, double P95, double P99)[2];
            for (int p = 0; p < 2; p++)
            {
                vStats[p] = Stats(viewMs[p]);
                mStats[p] = Stats(mainWork[p]);
                rStats[p] = Stats(renderWork[p]);
                gStats[p] = Stats(gpuWork[p]);
                fStats[p] = Stats(frameGap[p]);
                double bPerFrame = ownBytes[p] / (double)Math.Max(1, ownFrames[p]);
                Debug.Log($"ffx results-smooth: cost {labels[p]} ({Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}): "
                    + $"view-own {Fmt(vStats[p])} ms, main-work {Fmt(mStats[p])} ms, render {Fmt(rStats[p])} ms, gpu {Fmt(gStats[p])} ms, "
                    + $"frame-gap {Fmt(fStats[p])} ms ({ownFrames[p]} frames), own-alloc {F(bPerFrame)} B/frame");
            }
            string summary = $"cost {Screen.width}x{Screen.height}: settled view {Fmt(vStats[0])} ms / main {Fmt(mStats[0])} ms ({F(ownBytes[0] / (double)Math.Max(1, ownFrames[0]))} B/f), "
                + $"animating view {Fmt(vStats[1])} ms / main {Fmt(mStats[1])} ms ({F(ownBytes[1] / (double)Math.Max(1, ownFrames[1]))} B/f)";
            Finish(true, summary);
        }

        private IEnumerator DrainClipsAndFinish()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 20.0;
            while (((_clip != null && _clip.Pending > 0) || (_stagedClip != null && _stagedClip.Pending > 0))
                && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;

            int lf = _clip?.Frames ?? 0, ls = _clip?.Skipped ?? 0;
            int sf = _stagedClip?.Frames ?? 0, ss = _stagedClip?.Skipped ?? 0;
            _clip?.Close(); _clip = null;
            _stagedClip?.Close(); _stagedClip = null;
            _csv?.Flush();

            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            string summary = $"results-smooth ({look}, frames={_totalSampledFrames} [live={_liveFrames}, staged={_stagedFrames}, settled={_settledFrames}], "
                + $"pops={_jumpCount} [live={_liveJumps}, staged={_stagedJumps}], "
                + $"maxStep={_maxStepOverall:F2}px [live={_maxStepLive:F2}px, staged={_maxStepStaged:F2}px, outsideAnim={_maxStepOutsideAnim:F2}px, settled={_maxStepSettled:F2}px], "
                + $"worst='{_worstOverall}', worstOutside='{_worstOutside}', "
                + $"liveClip={lf}f/{ls}skip, stagedClip={sf}f/{ss}skip)";
            bool pass = _observe || _jumpCount == 0;
            Finish(pass, summary);
        }

        private static (double Mean, double P95, double P99) Stats(List<double> samples)
        {
            if (samples.Count == 0) return (0, 0, 0);
            double sum = 0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            samples.Sort();
            int n = samples.Count;
            double p95 = samples[Math.Min(n - 1, (int)(n * 0.95))];
            double p99 = samples[Math.Min(n - 1, (int)(n * 0.99))];
            return (sum / n, p95, p99);
        }

        private static ProfilerRecorder Recorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch { return default; }
        }

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        private static string Fmt((double Mean, double P95, double P99) s) => $"mean {F(s.Mean)} / p95 {F(s.P95)} / p99 {F(s.P99)}";

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 0.6;
        }

        private void Next(double now) { _phase++; _entered = now; _progressAt = now; }

        private void Tap(GameHost host, double now, double gap) { host.TapUpdates(ConfirmKey); _nextTap = now + gap; }

        private void Finish(bool pass, string reason)
        {
            if (_finish) return;
            _finish = true;
            BattleEndView.CountAllocations = false;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
