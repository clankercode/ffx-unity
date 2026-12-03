using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>Display-frame wall times once the classic world and visible models are resident.</summary>
    internal sealed class ClassicFrameTimes : MonoBehaviour
    {
        private readonly float[] _ring = new float[240], _sorted = new float[240];
        private int _next, _count;
        private double _last, _ready = -1, _report = -1;
        private string _text = "Waiting for the world…";
        private bool _visible, _timed;

        private void Awake() => _timed = _visible = GameSettings.Flag("world-frame-times");

        private void LateUpdate()
        {
            if (Keyboard.current?.f3Key.wasPressedThisFrame == true) _visible = !_visible;
            double now = Time.realtimeSinceStartupAsDouble;
            float ms = (float)((now - _last) * 1000);
            _last = now;
            var world = StateView3D.Instance;
            if (world == null || world.MapLevel.Length == 0 || world.Posed.Models == 0 || world.ModelsPending != 0)
            {
                _ready = -1;
                _next = _count = 0;
                return;
            }
            if (_ready < 0) _ready = now;
            if (now < _ready + 3) return;
            _ring[_next] = ms;
            _next = (_next + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
            if ((!_visible && !_timed) || now < _report) return;
            _report = now + .25;
            Array.Copy(_ring, _sorted, _count);
            Array.Sort(_sorted, 0, _count);
            double sum = 0;
            for (int i = 0; i < _count; i++) sum += _sorted[i];
            _text = $"Classic {Screen.width}x{Screen.height}: {sum / _count:F2} mean / {_sorted[Mathf.CeilToInt(.99f * _count) - 1]:F2} p99 ms ({_count} frames)";
            if (_timed && now >= _ready + 18)
            {
                Debug.Log($"ffx: {_text} [{SystemInfo.graphicsDeviceName}]");
                Application.Quit();
            }
        }

        private void OnGUI()
        {
            if (_visible && Event.current.type == EventType.Repaint)
                GUI.Box(new Rect(8, 8, 410, 28), _text);
        }
    }
}
