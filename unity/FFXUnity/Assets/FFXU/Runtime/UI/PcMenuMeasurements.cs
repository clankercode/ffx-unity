using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Profiling;
using UnityEngine.Scripting;
using FFXU.Runtime.Allocation;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Opt-in instrumentation for the PC menu (<c>--pc-menu-metrics</c>, the UX check and the PC-menu bench).
    /// It brackets player-loop phases with a timestamp and the Mono heap's used size, so it times the UI Toolkit
    /// panel phase itself (layout, text and repaint, not only the menu's scripts) and attributes heap growth to a
    /// phase. Nothing here allocates per frame: the arrays are made once, and strings are built only at report time.
    /// </summary>
    /// <remarks>
    /// Allocation comes from the one shared counter (B133): Boehm's running total in players, the editor's own in
    /// the editor. The collector-off window stays for <c>HeapGrowth</c>, which is a different number the counter
    /// cannot give: the live managed heap's size (allocations minus what the collector reclaimed), the quantity
    /// PcMenuBench's idle gate uses. With no collection the heap only grows, so it is a clean measure of retained
    /// growth; the cumulative counter cannot say what was reclaimed.
    /// </remarks>
    internal sealed class PcMenuMeasurements : IDisposable
    {
        /// <summary>The phases bracketed, in the order they run in a frame.</summary>
        internal static readonly string[] PhaseNames =
            { "Update scripts", "LateUpdate scripts", "UI Toolkit panels", "Render", "Present" };
        private static readonly Type[] PhaseTypes =
        {
            typeof(Update.ScriptRunBehaviourUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate),
            typeof(PreLateUpdate.UIElementsUpdatePanels), typeof(PostLateUpdate.FinishFrameRendering),
            typeof(PostLateUpdate.PresentAfterDraw),
        };
        internal const int UiPhase = 2;

        private readonly long[] _phaseStart = new long[PhaseNames.Length];
        private readonly long[] _phaseHeapStart = new long[PhaseNames.Length];
        private readonly long[] _phaseTicks = new long[PhaseNames.Length];
        private readonly long[] _phaseGrowth = new long[PhaseNames.Length];
        private PlayerLoopSystem _original;
        private ProfilerRecorder _gpu;
        private bool _installed;

        // The frame: its start (the first PlayerLoop step) and the previous frame's CPU span.
        private long _frameStart, _lastFrameTicks, _frameHeapStart, _betweenGrowth;
        private int _frame = -1;

        // A window: a run of frames measured together (idle, navigating, ...).
        private bool _window, _gcWasDisabled;
        private GarbageCollector.Mode _gcMode;
        private int _windowFrames, _gcAtStart, _gpuSamples;
        private long _heapAtStart, _uiTicks, _uiMax, _gpuNs, _frameTicks, _frameMax;

        // The shared cumulative counter (B133): exact in players and the editor; -1 where a build has no source.
        private long _allocatedAtStart;

        internal static PcMenuMeasurements Current { get; private set; }
        /// <summary>
        /// Lane B140: called at each frame's start (the first step of the player loop; null and free when nobody listens),
        /// after the frame's reading of the box was taken (<see cref="NowHold"/>). With the trace on, a bug report's
        /// per-frame lines take their counters there (<see cref="ReportTrace"/>): they need the frame's own bounds, not a
        /// script's place in it.
        /// </summary>
        internal static Action? FrameStarted;
        internal bool Installed => _installed;
        /// <summary>
        /// The last whole frame's time (PlayerLoop start to start) in ms: not counting what this frame's own start did before
        /// its clock (the listeners, the reading), and lane B140 without the box's hold on it (<see cref="LastHoldMs"/>).
        /// </summary>
        internal double LastFrameMs => _lastFrameTicks * 1000d / Stopwatch.Frequency;
        // Lane B140: the kernel's readings of the box (<see cref="BoxHold"/>), one at each frame's start, taken once for
        // everything that asks: this frame's and the last frame's, and the hold that was taken out of the last frame
        private BoxHold.Reading _hold, _lastHold;
        private long _lastHoldTicks;
        /// <summary>Lane B140: the reading at this frame's start (<see cref="BoxHold.Reading"/>).</summary>
        internal BoxHold.Reading NowHold => _hold;
        /// <summary>Lane B140: the reading at the last frame's start.</summary>
        internal BoxHold.Reading LastHold => _lastHold;
        /// <summary>
        /// Lane B140: the box's hold on the last whole frame in ms (<see cref="BoxHold"/>): the time the player's threads were
        /// kept off the processors, by the kernel's CPU quota on the run's control group or by the box's load. It is out of
        /// <see cref="LastFrameMs"/>: that is the frame's own time, as RULES asks (work, not the gap). A hold under
        /// <see cref="BoxHold.LeastMs"/> is noise and is left in.
        /// </summary>
        internal double LastHoldMs => _lastHoldTicks * 1000d / Stopwatch.Frequency;
        /// <summary>The last UI Toolkit panel phase, in ms.</summary>
        internal double LastPanelMs => _phaseTicks[UiPhase] * 1000d / Stopwatch.Frequency;
        /// <summary>
        /// Lane B567: the last whole frame's time in loop phase <paramref name="phase"/> (<see cref="PhaseNames"/>), in ms:
        /// the five phases as the frame that just ended ran them, for a line about that frame written later (a bug
        /// report's longest). <see cref="LastPanelMs"/> is the panel phase as the current frame runs it.
        /// </summary>
        internal double LastPhaseMs(int phase) => phase >= 0 && phase < PhaseNames.Length ? _phaseLastFrame[phase] * 1000d / Stopwatch.Frequency : 0;
        internal bool GpuAvailable => _gpu.Valid;

        internal PcMenuMeasurements()
        {
            _original = PlayerLoop.GetCurrentPlayerLoop();
            var loop = _original;
            if (!Instrument(ref loop)) return;
            _gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            if (_trace)
            {
                _beginContext = BeginContext; _endContext = EndContext;
                UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += _beginContext;
                UnityEngine.Rendering.RenderPipelineManager.endContextRendering += _endContext;
            }
            PlayerLoop.SetPlayerLoop(loop);
            _installed = true;
            Current = this;
        }

        private bool Instrument(ref PlayerLoopSystem root)
        {
            var systems = root.subSystemList;
            if (systems == null) return false;
            int found = 0;
            for (int i = 0; i < systems.Length; i++)
                for (int p = 0; p < PhaseTypes.Length; p++)
                    if (Contains(systems[i], PhaseTypes[p])) found++;
            if (found == 0) return false;
            var top = new PlayerLoopSystem[systems.Length];
            for (int i = 0; i < systems.Length; i++)
            {
                var system = systems[i];
                Wrap(ref system);
                top[i] = system;
            }
            // The frame starts at the first top-level step (Initialization).
            var first = new PlayerLoopSystem[top.Length + 1];
            first[0] = new PlayerLoopSystem { type = typeof(PcMenuMeasurements), updateDelegate = FrameStart };
            Array.Copy(top, 0, first, 1, top.Length);
            root.subSystemList = first;
            return true;
        }

        private static bool Contains(PlayerLoopSystem system, Type type)
        {
            if (system.type == type) return true;
            if (system.subSystemList == null) return false;
            foreach (var child in system.subSystemList) if (Contains(child, type)) return true;
            return false;
        }

        private void Wrap(ref PlayerLoopSystem system)
        {
            var children = system.subSystemList;
            if (children == null) return;
            int extra = 0;
            foreach (var child in children) if (Array.IndexOf(PhaseTypes, child.type) >= 0 || _trace) extra += 2;
            var result = new PlayerLoopSystem[children.Length + extra];
            int at = 0;
            foreach (var raw in children)
            {
                var child = raw;
                int phase = Array.IndexOf(PhaseTypes, child.type);
                int slot = phase < 0 && _trace ? TraceSlot(child.type) : -1;
                Wrap(ref child);
                if (phase >= 0) result[at++] = new PlayerLoopSystem { type = typeof(PcMenuMeasurements), updateDelegate = Begin(phase) };
                else if (slot >= 0) result[at++] = new PlayerLoopSystem { type = typeof(PcMenuMeasurements), updateDelegate = TraceBegin(slot) };
                result[at++] = child;
                if (phase >= 0) result[at++] = new PlayerLoopSystem { type = typeof(PcMenuMeasurements), updateDelegate = End(phase) };
                else if (slot >= 0) result[at++] = new PlayerLoopSystem { type = typeof(PcMenuMeasurements), updateDelegate = TraceEnd(slot) };
            }
            system.subSystemList = result;
        }

        // --pc-menu-alloc-trace: every other loop system bracketed too, its heap growth summed per window and logged
        // by name (a diagnostic for finding allocators; off by default, and nothing here allocates per frame).
        private readonly bool _trace = GameSettings.Flag("pc-menu-alloc-trace");
        private readonly System.Collections.Generic.List<string> _traceNames = new System.Collections.Generic.List<string>();
        private long[] _traceGrowth = Array.Empty<long>(), _traceHeapStart = Array.Empty<long>();
        private long[] _traceStart = Array.Empty<long>(), _traceTicks = Array.Empty<long>();
        private Action<UnityEngine.Rendering.ScriptableRenderContext, System.Collections.Generic.List<Camera>> _beginContext, _endContext;
        private int TraceSlot(Type type)
        {
            _traceNames.Add(type == null ? "?" : type.DeclaringType != null ? type.DeclaringType.Name + "." + type.Name : type.Name);
            Array.Resize(ref _traceGrowth, _traceNames.Count);
            Array.Resize(ref _traceHeapStart, _traceNames.Count);
            Array.Resize(ref _traceStart, _traceNames.Count);
            Array.Resize(ref _traceTicks, _traceNames.Count);
            return _traceNames.Count - 1;
        }
        private PlayerLoopSystem.UpdateFunction TraceBegin(int slot) => () =>
        {
            _traceHeapStart[slot] = Profiler.GetMonoUsedSizeLong();
            _traceStart[slot] = Stopwatch.GetTimestamp();
        };
        private PlayerLoopSystem.UpdateFunction TraceEnd(int slot) => () =>
        {
            _traceTicks[slot] = Stopwatch.GetTimestamp() - _traceStart[slot];
            long growth = Profiler.GetMonoUsedSizeLong() - _traceHeapStart[slot];
            if (_window && growth > 0) _traceGrowth[slot] += growth;
        };
        /// <summary>With the trace on: the loop systems that took over 0.5 ms in the latest run of each (report time only).</summary>
        internal void LogSlowSystems(string name) { if (SlowSystems(name) is { } line) Debug.Log(line); }
        /// <summary>
        /// The same line, not logged: taken inside a measured frame and logged after it. <paramref name="minMs"/>: the threshold
        /// (lane B140: a bug report's heavy frames list more of the frame than the menu's 0.5 ms).
        /// </summary>
        internal string SlowSystems(string name, double minMs = 0.5)
        {
            if (!_trace) return null;
            var line = new System.Text.StringBuilder("ffx pc-menu slow: ").Append(name);
            double tick = 1000d / Stopwatch.Frequency;
            double systems = 0;
            for (int i = 0; i < _traceLastFrame.Length; i++)
            {
                if (_traceLastFrame[i] * tick <= minMs) continue;
                systems += _traceLastFrame[i] * tick;
                line.Append(' ').Append(_traceNames[i]).Append('=').Append((_traceLastFrame[i] * tick).ToString("F2", CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < _phaseLastFrame.Length; i++)
                if (_phaseLastFrame[i] * tick > minMs)
                    line.Append(" [").Append(PhaseNames[i].Replace(' ', '_')).Append("]=").Append((_phaseLastFrame[i] * tick).ToString("F2", CultureInfo.InvariantCulture));
            if (_renderLastFrame * tick > minMs) line.Append(" (srp_render)=").Append((_renderLastFrame * tick).ToString("F2", CultureInfo.InvariantCulture));
            // what the bracketed systems add up to, to compare with the frame: the rest was between them or not the thread's own
            return line.Append(" (sum ").Append(systems.ToString("F2", CultureInfo.InvariantCulture)).Append(")").ToString();
        }
        /// <summary>Review of B270: with the trace on, the loop systems bracketed (for an A/B that names which system grew).</summary>
        internal int TraceCount => _trace ? _traceNames.Count : 0;
        internal string TraceName(int i) => _traceNames[i];
        /// <summary>The previous whole frame's time in loop system <paramref name="i"/>, in ticks (0 before the first frame).</summary>
        internal long TraceLastFrameTicks(int i) => i < _traceLastFrame.Length ? _traceLastFrame[i] : 0;
        /// <summary>The previous whole frame's render-pipeline time (URP's Render for every camera), in ticks.</summary>
        internal long RenderLastFrameTicks => _renderLastFrame;
        // The previous whole frame's per-system and per-phase times, copied at each frame start.
        private long[] _traceLastFrame = Array.Empty<long>();
        private readonly long[] _phaseLastFrame = new long[PhaseNames.Length];
        private long _renderLastFrame, _renderTicks, _renderStart, _renderHeapStart, _renderGrowth;
        // The render pipeline's own managed work (URP's Render for every camera), inside the Render phase.
        private void BeginContext(UnityEngine.Rendering.ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            _renderHeapStart = Profiler.GetMonoUsedSizeLong();
            _renderStart = Stopwatch.GetTimestamp();
        }
        private void EndContext(UnityEngine.Rendering.ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            _renderTicks += Stopwatch.GetTimestamp() - _renderStart;
            long growth = Profiler.GetMonoUsedSizeLong() - _renderHeapStart;
            if (_window && growth > 0) _renderGrowth += growth;
        }
        private void LogTrace(string name)
        {
            if (!_trace) return;
            var line = new System.Text.StringBuilder("ffx pc-menu trace: ").Append(name);
            for (int i = 0; i < _traceGrowth.Length; i++)
                if (_traceGrowth[i] > 0) line.Append(' ').Append(_traceNames[i]).Append('=').Append(_traceGrowth[i]);
            if (_renderGrowth > 0) line.Append(" (srp_render)=").Append(_renderGrowth);
            Debug.Log(line.ToString());
        }

        // One delegate per phase, made once at install.
        private PlayerLoopSystem.UpdateFunction Begin(int phase) => () =>
        {
            _phaseHeapStart[phase] = Profiler.GetMonoUsedSizeLong();
            _phaseStart[phase] = Stopwatch.GetTimestamp();
        };
        private PlayerLoopSystem.UpdateFunction End(int phase) => () =>
        {
            long ticks = Stopwatch.GetTimestamp() - _phaseStart[phase];
            _phaseTicks[phase] = ticks;
            long growth = Profiler.GetMonoUsedSizeLong() - _phaseHeapStart[phase];
            if (!_window) return;
            if (growth > 0) _phaseGrowth[phase] += growth;
            if (phase == UiPhase) { _uiTicks += ticks; if (ticks > _uiMax) _uiMax = ticks; }
        };

        private void FrameStart()
        {
            long before = Stopwatch.GetTimestamp();
            // Lane B140: the kernel's figures, read once here for everything that asks about the box (the reading opens
            // its files the first time, in no measured frame)
            _lastHold = _hold;
            _hold = BoxHold.Take();
            FrameStarted?.Invoke();
            long now = Stopwatch.GetTimestamp();
            // review of B140: all of this frame's start before its clock (the reading, the listeners) is in no frame's span
            _hold.OutsideMs = (now - before) * 1000d / Stopwatch.Frequency;
            long heap = Profiler.GetMonoUsedSizeLong();
            if (_frame >= 0)
            {
                // what this frame did before its own clock (the reading, the listeners) is not the last frame's time
                double span = (now - _frameStart - (now - before)) * 1000d / Stopwatch.Frequency;
                double held = BoxHold.HoldMs(_lastHold, _hold, span);
                _lastHoldTicks = held < BoxHold.LeastMs ? 0 : (long)(held * Stopwatch.Frequency / 1000d);
                _lastFrameTicks = now - _frameStart - (now - before) - _lastHoldTicks;
            }
            if (_window && _frame >= 0)
            {
                // Heap growth outside the bracketed phases (input, the native frame, other loop steps).
                long phases = 0;
                for (int i = 0; i < _phaseGrowth.Length; i++) phases += _phaseGrowth[i];
                _betweenGrowth = Math.Max(0, heap - _heapAtStart - phases);
                ++_windowFrames;
                _frameTicks += _lastFrameTicks;
                if (_lastFrameTicks > _frameMax) _frameMax = _lastFrameTicks;
                if (_gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0) { ++_gpuSamples; _gpuNs += _gpu.LastValue; }
            }
            _frameStart = now;
            _frameHeapStart = heap;
            ++_frame;
            // the phases as the frame that just ended ran them (lane B567: read for a line about that frame, with or
            // without the trace)
            Array.Copy(_phaseTicks, _phaseLastFrame, _phaseTicks.Length);
            if (_trace)
            {
                if (_traceLastFrame.Length != _traceTicks.Length) _traceLastFrame = new long[_traceTicks.Length];
                Array.Copy(_traceTicks, _traceLastFrame, _traceTicks.Length);
                Array.Clear(_traceTicks, 0, _traceTicks.Length);
                _renderLastFrame = _renderTicks; _renderTicks = 0;
            }
        }

        /// <summary>Starts a window: the collector off (when the platform allows it), the heap and GC count noted.</summary>
        internal void BeginWindow()
        {
            if (_window) return;
            _gcMode = GarbageCollector.GCMode;
            _gcWasDisabled = _gcMode == GarbageCollector.Mode.Disabled;
            // Collect first so the window starts with headroom; then nothing may collect inside it.
            GC.Collect();
            try { GarbageCollector.GCMode = GarbageCollector.Mode.Disabled; }
            catch (NotSupportedException) { }
            _window = true;
            _windowFrames = _gpuSamples = 0;
            _uiTicks = _uiMax = _gpuNs = _frameTicks = _frameMax = _betweenGrowth = 0;
            Array.Clear(_phaseGrowth, 0, _phaseGrowth.Length);
            Array.Clear(_traceGrowth, 0, _traceGrowth.Length);
            _renderGrowth = 0;
            _gcAtStart = GC.CollectionCount(0);
            _allocatedAtStart = AllocCounter.TotalBytes();
            _heapAtStart = Profiler.GetMonoUsedSizeLong();
        }

        /// <summary>The window's numbers. Restores the collector's mode.</summary>
        internal Window EndWindow(string traceName = null)
        {
            var w = new Window();
            if (!_window) return w;
            if (traceName != null) LogTrace(traceName);
            w.Frames = _windowFrames;
            w.HeapGrowth = Profiler.GetMonoUsedSizeLong() - _heapAtStart;
            w.Allocated = AllocCounter.Since(_allocatedAtStart);
            w.Collections = GC.CollectionCount(0) - _gcAtStart;
            w.GcDisabled = GarbageCollector.GCMode == GarbageCollector.Mode.Disabled;
            double tick = 1000d / Stopwatch.Frequency;
            w.UiMeanMs = _windowFrames == 0 ? 0 : _uiTicks * tick / _windowFrames;
            w.UiMaxMs = _uiMax * tick;
            w.FrameMeanMs = _windowFrames == 0 ? 0 : _frameTicks * tick / _windowFrames;
            w.FrameMaxMs = _frameMax * tick;
            w.GpuMs = _gpuSamples == 0 ? -1 : _gpuNs / (1e6 * _gpuSamples);
            w.PhaseGrowth = (long[])_phaseGrowth.Clone();
            w.OtherGrowth = _betweenGrowth;
            _window = false;
            if (!_gcWasDisabled)
                try { GarbageCollector.GCMode = _gcMode; }
                catch (NotSupportedException) { }
            return w;
        }

        internal struct Window
        {
            internal int Frames, Collections;
            internal long HeapGrowth, OtherGrowth, Allocated;
            internal long[] PhaseGrowth;
            internal bool GcDisabled;
            internal double UiMeanMs, UiMaxMs, FrameMeanMs, FrameMaxMs, GpuMs;

            internal string Format(string name)
            {
                var c = CultureInfo.InvariantCulture;
                var phases = "";
                if (PhaseGrowth != null)
                    for (int i = 0; i < PhaseGrowth.Length; i++)
                        if (PhaseGrowth[i] != 0) phases += string.Format(c, " {0}={1}", PhaseNames[i].Replace(' ', '_'), PhaseGrowth[i]);
                if (OtherGrowth != 0) phases += string.Format(c, " other={0}", OtherGrowth);
                return string.Format(c,
                    "ffx pc-menu window: {0} frames={1} heap_growth_B={2} heap_B_per_frame={3:F2} gc_collections={4} gc_disabled={5} " +
                    "boehm_allocated_B={12} ui_ms_mean={6:F3} ui_ms_max={7:F3} frame_ms_mean={8:F3} frame_ms_max={9:F3} gpu_ms={10}{11}",
                    name, Frames, HeapGrowth, Frames == 0 ? 0 : HeapGrowth / (double)Frames, Collections, GcDisabled ? 1 : 0,
                    UiMeanMs, UiMaxMs, FrameMeanMs, FrameMaxMs,
                    GpuMs < 0 ? "unavailable" : GpuMs.ToString("F3", c), phases.Length == 0 ? "" : " growth_by_phase:" + phases,
                    Allocated < 0 ? "not measurable in this build" : Allocated.ToString(c));
            }
        }

        public void Dispose()
        {
            if (!_installed) return;
            if (_window) EndWindow();
            PlayerLoop.SetPlayerLoop(_original);
            if (_beginContext != null) UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= _beginContext;
            if (_endContext != null) UnityEngine.Rendering.RenderPipelineManager.endContextRendering -= _endContext;
            _gpu.Dispose();
            _installed = false;
            if (Current == this) Current = null;
        }
    }
}
