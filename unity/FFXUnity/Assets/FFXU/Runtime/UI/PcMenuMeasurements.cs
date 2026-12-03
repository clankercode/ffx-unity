using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI
{
    // Opt-in instrumentation only. Bracket the actual UI Toolkit panel update phase,
    // rather than timing just the menu's script (which excludes layout and repaint).
    internal sealed class PcMenuMeasurements : IDisposable
    {
        private readonly Func<bool> _open;
        private PlayerLoopSystem _original;
        private ProfilerRecorder _gc, _gpu;
        private long _begin, _ticks, _alloc, _maxAlloc, _gpuNs, _highestTicks;
        private int _openedAt = -1, _samples, _gpuSamples, _gcSamples;
        private bool _installed;
        internal PcMenuMeasurements(Func<bool> open)
        {
            _open = open;
            _original = PlayerLoop.GetCurrentPlayerLoop();
            var loop = _original;
            if (!Wrap(ref loop, typeof(PreLateUpdate.UIElementsUpdatePanels))) return;
            _gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            _gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            PlayerLoop.SetPlayerLoop(loop); _installed = true;
        }
        internal void Opened() { _openedAt = Time.frameCount; }
        private bool Wrap(ref PlayerLoopSystem loop, Type type)
        {
            var nodes = loop.subSystemList;
            if (nodes == null) return false;
            for (int i = 0; i < nodes.Length; ++i)
            {
                if (nodes[i].type == type)
                {
                    var result = new PlayerLoopSystem[nodes.Length + 2];
                    Array.Copy(nodes, 0, result, 0, i);
                    result[i] = new PlayerLoopSystem { type = GetType(), updateDelegate = Before };
                    result[i + 1] = nodes[i];
                    result[i + 2] = new PlayerLoopSystem { type = GetType(), updateDelegate = After };
                    Array.Copy(nodes, i + 1, result, i + 3, nodes.Length - i - 1);
                    loop.subSystemList = result;
                    return true;
                }
                var child = nodes[i];
                if (!Wrap(ref child, type)) continue;
                var copy = (PlayerLoopSystem[])nodes.Clone(); copy[i] = child; loop.subSystemList = copy;
                return true;
            }
            return false;
        }
        private void Before() => _begin = Stopwatch.GetTimestamp();
        private void After()
        {
            var ticks = Stopwatch.GetTimestamp() - _begin;
            if (!_open()) return;
            int elapsed = Time.frameCount - _openedAt;
            if (elapsed <= 1) Debug.Log($"ffx pc-menu: panel phase frame +{elapsed}, {ticks * 1000d / Stopwatch.Frequency:F3} ms");
            if (elapsed < 12) return;
            ++_samples; _ticks += ticks; _highestTicks = Math.Max(_highestTicks, ticks);
            if (_gc.Valid && _gc.Count > 0) { ++_gcSamples; _alloc += _gc.LastValue; _maxAlloc = Math.Max(_maxAlloc, _gc.LastValue); }
            if (_gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0) { ++_gpuSamples; _gpuNs += _gpu.LastValue; }
        }
        internal void Report()
        {
            if (_samples == 0) return;
            string gc = _gcSamples == 0 ? "unavailable" : $"{_alloc / (double)_gcSamples:F1} B mean / {_maxAlloc} B max";
            string gpu = _gpuSamples == 0 ? "unavailable" : $"{_gpuNs / (1e6 * _gpuSamples):F3} ms mean";
            Debug.Log($"ffx pc-menu: {Screen.width}x{Screen.height}, {_samples} frames, UI Toolkit {_ticks * 1000d / (Stopwatch.Frequency * _samples):F3} ms mean / {_highestTicks * 1000d / Stopwatch.Frequency:F3} ms max, GC {gc}, GPU {gpu}");
            _samples = _gcSamples = _gpuSamples = 0; _ticks = _alloc = _maxAlloc = _gpuNs = _highestTicks = 0;
        }
        public void Dispose()
        {
            if (!_installed) return;
            PlayerLoop.SetPlayerLoop(_original);
            _gc.Dispose(); _gpu.Dispose(); _installed = false;
        }
    }
}
