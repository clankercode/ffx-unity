// FFXU (lane B506, arena-helper): small, reusable UI Toolkit window resize helper, the twin of WindowDrag.
// A grip at a window's lower right corner grows or shrinks it by dragging; the pure math is testable without a
// panel, and the controller is the drag's pointer capture with sizes in place of positions.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Reusable resize helper for UI Toolkit floating windows:
    /// <list type="bullet">
    /// <item>Pure math (<see cref="ClampSize"/>, <see cref="Step"/>) testable without a panel. The minimum and the
    /// maximum come from the window's spec; <paramref name="avail"/> is the room the window still has in its layer
    /// (the layer minus its kept top-left corner), so a resize can never push a window off its screen.</item>
    /// <item>A lightweight <see cref="Controller"/> attached to a resize grip with left-button pointer capture and the
    /// drag's click-vs-drag threshold. Keyboard and pad players have no grip: resizing stays a mouse tool.</item>
    /// </list>
    /// </summary>
    public static class WindowResize
    {
        /// <summary>A resizable window's own minimum, when its spec says none.</summary>
        public const float DefaultMinWidth = 96f, DefaultMinHeight = 64f;
        /// <summary>A resizable window's own maximum, when its spec says none (the spec parser's hard caps too).</summary>
        public const float DefaultMaxWidth = 1600f, DefaultMaxHeight = 1200f;

        /// <summary>
        /// Clamps a wanted size into the window's minimum and maximum, then into <paramref name="avail"/>, the room
        /// its top-left corner has left in its layer: the whole window stays on the screen at any size, UI scale and
        /// aspect. When the screen is too small for even the minimum, the screen wins over the minimum.
        /// </summary>
        public static Vector2 ClampSize(Vector2 size, Vector2 min, Vector2 max, Vector2 avail)
        {
            if (float.IsNaN(size.x) || float.IsInfinity(size.x)) size.x = min.x;
            if (float.IsNaN(size.y) || float.IsInfinity(size.y)) size.y = min.y;
            size.x = Mathf.Clamp(size.x, min.x, Mathf.Max(min.x, max.x));
            size.y = Mathf.Clamp(size.y, min.y, Mathf.Max(min.y, max.y));
            size.x = Mathf.Clamp(size.x, 0f, Mathf.Max(0f, avail.x));
            size.y = Mathf.Clamp(size.y, 0f, Mathf.Max(0f, avail.y));
            return size;
        }

        /// <summary>Computes the clamped size for a grip drag moving from <paramref name="pointerStart"/> to <paramref name="pointerNow"/>.</summary>
        public static Vector2 Step(
            Vector2 startSize,
            Vector2 pointerStart,
            Vector2 pointerNow,
            Vector2 min,
            Vector2 max,
            Vector2 avail)
        {
            return ClampSize(startSize + (pointerNow - pointerStart), min, max, avail);
        }

        /// <summary>
        /// Lane B610: how much a window's size changes for each unit the pointer moves, so its free edge goes with the
        /// pointer. <paramref name="column"/> and <paramref name="row"/> say what of the window is pinned: 0 its left (top)
        /// edge, 1 its middle, 2 its right (bottom) edge. Pinned at the far edge it grows as the pointer moves back; pinned
        /// at the middle both edges move, so it grows by twice the pointer's way.
        /// </summary>
        public static Vector2 Grow(int column, int row) => new Vector2(Grow(column), Grow(row));
        private static float Grow(int pin) => pin == 2 ? -1f : pin == 1 ? 2f : 1f;

        /// <summary><see cref="Step(Vector2, Vector2, Vector2, Vector2, Vector2, Vector2)"/> for a window that is not pinned by
        /// its top-left corner: <paramref name="grow"/> is its <see cref="Grow(int, int)"/>.</summary>
        public static Vector2 Step(
            Vector2 startSize,
            Vector2 pointerStart,
            Vector2 pointerNow,
            Vector2 min,
            Vector2 max,
            Vector2 avail,
            Vector2 grow)
        {
            return ClampSize(startSize + Vector2.Scale(pointerNow - pointerStart, grow), min, max, avail);
        }

        /// <summary>The room a window has in its layer: the layer minus the window's top-left and the drag's margin,
        /// so a resize keeps the window whole where it sits (anchored, dragged or over a battler).</summary>
        public static Vector2 Available(Vector2 layerSize, Vector2 topLeft, float margin)
        {
            float m = Mathf.Max(0f, margin);
            if (float.IsNaN(topLeft.x) || float.IsInfinity(topLeft.x)) topLeft.x = m;
            if (float.IsNaN(topLeft.y) || float.IsInfinity(topLeft.y)) topLeft.y = m;
            return new Vector2(
                Mathf.Max(0f, layerSize.x - Mathf.Max(0f, topLeft.x) - m),
                Mathf.Max(0f, layerSize.y - Mathf.Max(0f, topLeft.y) - m));
        }

        /// <summary>Attaches a reusable resize controller to <paramref name="handle"/> resizing <paramref name="target"/>.</summary>
        public static Controller Attach(
            VisualElement handle,
            VisualElement target,
            Func<VisualElement?> boundsProvider,
            Func<bool> canResize,
            Func<Vector2> minSize,
            Func<Vector2> maxSize,
            Func<Vector2> available,
            Action<Vector2> onMove,
            Action<Vector2>? onDrop = null,
            float threshold = WindowDrag.DefaultThreshold,
            Func<Vector2>? grow = null)
        {
            return new Controller(handle, target, boundsProvider, canResize, minSize, maxSize, available, onMove, onDrop, threshold, grow);
        }

        /// <summary>Live pointer-event controller attached to one resize grip. Zero allocations while idle.</summary>
        public sealed class Controller : IDisposable
        {
            private readonly VisualElement _handle, _target;
            private readonly Func<VisualElement?> _boundsProvider;
            private readonly Func<bool> _canResize;
            private readonly Func<Vector2> _minSize, _maxSize, _available;
            private readonly Action<Vector2> _onMove;
            private readonly Action<Vector2>? _onDrop;
            private readonly float _threshold;
            private readonly Func<Vector2>? _grow;

            private bool _pressed, _dragging, _detached, _hasPointer;
            private int _pointerId;
            private Vector2 _startSize, _pointerStart, _lastSize, _lastPointer, _growNow = Vector2.one;

            /// <summary>True while an active resize is in progress (pointer moved past threshold).</summary>
            public bool IsResizing => _dragging;

            internal Controller(
                VisualElement handle,
                VisualElement target,
                Func<VisualElement?> boundsProvider,
                Func<bool> canResize,
                Func<Vector2> minSize,
                Func<Vector2> maxSize,
                Func<Vector2> available,
                Action<Vector2> onMove,
                Action<Vector2>? onDrop,
                float threshold,
                Func<Vector2>? grow)
            {
                _handle = handle;
                _grow = grow;
                _target = target;
                _boundsProvider = boundsProvider;
                _canResize = canResize;
                _minSize = minSize;
                _maxSize = maxSize;
                _available = available;
                _onMove = onMove;
                _onDrop = onDrop;
                _threshold = threshold;

                _handle.RegisterCallback<PointerDownEvent>(OnPointerDown);
                _handle.RegisterCallback<PointerMoveEvent>(OnPointerMove);
                _handle.RegisterCallback<PointerUpEvent>(OnPointerUp);
                _handle.RegisterCallback<PointerCancelEvent>(OnPointerCancel);
                _handle.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            }

            private Vector2 LocalPointer(VisualElement bounds, Vector3 worldPos) =>
                bounds.WorldToLocal(new Vector2(worldPos.x, worldPos.y));

            private Vector2 CurrentSize()
            {
                var ly = _target.layout;
                if (!float.IsNaN(ly.width) && ly.width > 1f && !float.IsNaN(ly.height) && ly.height > 1f)
                    return new Vector2(ly.width, ly.height);
                var wb = _target.worldBound;
                return new Vector2(float.IsNaN(wb.width) ? _minSize().x : wb.width, float.IsNaN(wb.height) ? _minSize().y : wb.height);
            }

            private void OnPointerDown(PointerDownEvent e)
            {
                if (_detached || _pressed || e.button != 0) return;
                if (!_canResize()) return;
                var bounds = _boundsProvider();
                if (bounds == null) return;

                e.StopPropagation();
                _pressed = true;
                _dragging = false;
                _hasPointer = true;
                _pointerId = e.pointerId;
                _startSize = CurrentSize();
                _growNow = _grow?.Invoke() ?? Vector2.one; // the pinned edges stay the same ones for the whole drag
                _lastSize = _startSize;
                _pointerStart = LocalPointer(bounds, e.position);
                _lastPointer = _pointerStart;
                _handle.CapturePointer(e.pointerId);
            }

            private void OnPointerMove(PointerMoveEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId || !_canResize()) return;
                var bounds = _boundsProvider();
                if (bounds == null) return;

                Vector2 now = LocalPointer(bounds, e.position);
                _lastPointer = now;
                if (!_dragging)
                {
                    if (!WindowDrag.MovedPastThreshold(_pointerStart, now, _threshold)) return;
                    _dragging = true;
                }
                e.StopPropagation();
                Vector2 next = Step(_startSize, _pointerStart, now, _minSize(), _maxSize(), _available(), _growNow);
                _lastSize = next;
                _onMove(next);
            }

            /// <summary>
            /// Lane B538: goes on with the active resize from <paramref name="height"/>, the height the target had before
            /// something changed its size under the drag (a folded window that unfolds: its bar is not the window's
            /// height). The pointer's travel so far still counts, so the size is that height plus the drag, never the
            /// smaller box the drag started on. Does nothing without a press.
            /// </summary>
            public void RebaseHeight(float height)
            {
                if (!_pressed || !_hasPointer) return;
                _startSize.y = height;
                _lastSize = Step(_startSize, _pointerStart, _lastPointer, _minSize(), _maxSize(), _available(), _growNow);
            }

            private void OnPointerUp(PointerUpEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                e.StopPropagation();
                bool wasDrag = _dragging;
                Vector2 finalSize = _lastSize;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (_handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);

                if (wasDrag) _onDrop?.Invoke(finalSize);
            }

            private void OnPointerCancel(PointerCancelEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                e.StopPropagation();
                bool wasDrag = _dragging;
                Vector2 finalSize = _lastSize;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (_handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);

                if (wasDrag) _onDrop?.Invoke(finalSize);
            }

            private void OnCaptureOut(PointerCaptureOutEvent e)
            {
                if (!_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                bool wasDrag = _dragging;
                Vector2 finalSize = _lastSize;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (wasDrag) _onDrop?.Invoke(finalSize);
            }

            /// <summary>Aborts any active press or resize and releases pointer capture (e.g. when hiding the window mid-resize).</summary>
            public void Cancel()
            {
                if (!_pressed && !_hasPointer && !_dragging) return;
                bool hadPointer = _hasPointer;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (hadPointer && _handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);
            }

            public void Dispose()
            {
                if (_detached) return;
                _detached = true;
                bool hadPointer = _hasPointer;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                _handle.UnregisterCallback<PointerDownEvent>(OnPointerDown);
                _handle.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
                _handle.UnregisterCallback<PointerUpEvent>(OnPointerUp);
                _handle.UnregisterCallback<PointerCancelEvent>(OnPointerCancel);
                _handle.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
                if (hadPointer && _handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);
            }
        }
    }
}
