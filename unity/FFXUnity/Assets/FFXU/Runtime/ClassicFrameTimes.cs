using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>Display-frame wall times once the classic world and visible models are resident.</summary>
    internal sealed class ClassicFrameTimes : MonoBehaviour
    {
        private readonly FrameStats _stats = new();
        private double _ready = -1, _report = -1;
        private string _log;
        private int _seconds;
        private string _text = "Waiting for the world…";
        private bool _visible, _timed;

        private void Awake()
        {
            _log = GameSettings.Arg("bench-log");
            _seconds = Mathf.Max(1, GameSettings.Int("bench-seconds", 15));
            _timed = _visible = GameSettings.Flag("world-frame-times") || _log != null;
            // Off when there is nothing to show or time: an enabled OnGUI runs the IMGUI loop (and allocates) each frame.
            enabled = _visible || _timed;
        }

        private void LateUpdate()
        {
            // No key toggle: F1-F4 are the game's boosters (design section 10); the live view is B5's F9.
            double now = Time.realtimeSinceStartupAsDouble;
            var world = StateView3D.Instance;
            if (world == null || world.MapLevel.Length == 0 || world.Posed.Models == 0 || world.ModelsPending != 0)
            {
                _ready = -1;
                _stats.Clear();
                return;
            }
            if (_ready < 0) _ready = now;
            const float settle = 4;
            if (now < _ready + settle) return;
            _stats.Add(Time.unscaledDeltaTime);
            if ((!_visible && !_timed) || now < _report) return;
            _report = now + .25;
            _text = $"Classic {Screen.width}x{Screen.height}: {_stats.Mean:F2} mean / {_stats.P50:F2} p50 / {_stats.P99:F2} p99 / {_stats.Max:F2} max ms ({_stats.Count} frames, {_stats.Fps:F1} FPS)";
            if (_timed && now >= _ready + settle + _seconds)
            {
                var result = $"ffx: {_text} [{SystemInfo.graphicsDeviceName}]";
                Debug.Log(result);
                if (_log != null)
                {
                    try
                    {
                        var path = Path.GetFullPath(_log);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllText(path, result + System.Environment.NewLine);
                    }
                    catch (System.Exception e) { Debug.LogError(e.Message); SelfTestExit.Quit(1); return; }
                }
                SelfTestExit.Quit();
            }
        }

        private void OnGUI()
        {
            if (_visible && Event.current.type == EventType.Repaint)
                GUI.Box(new Rect(8, 8, 410, 28), _text);
        }
    }
}
