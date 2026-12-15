// FFXU (lane B421, mix-tracker): small, reusable UI Toolkit window drag and viewport-clamp helper.
// Shared so ModWindows and later lanes (e.g. B409 bug report box drag) can reuse the same pointer capture,
// click-vs-drag threshold, coordinate-space conversion, and screen-edge clamping logic.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Reusable drag helper for UI Toolkit floating windows:
    /// <list type="bullet">
    /// <item>Pure math (<see cref="Clamp"/>, <see cref="Step"/>, <see cref="MovedPastThreshold"/>) testable without a panel.</item>
    /// <item>A lightweight <see cref="Controller"/> attached to a drag handle (e.g. a window title bar) with left-button
    /// pointer capture, click-vs-drag threshold so the same title bar can also collapse on click, and automatic clamping
    /// inside its parent bounds at any aspect ratio or UI scale.</item>
    /// </list>
    /// </summary>
    public static class WindowDrag
    {
        public const float DefaultMargin = 8f;
        public const float DefaultThreshold = 4f;
        public const float DefaultMinVisible = 48f;

        /// <summary>
        /// Clamps a window's top-left position <paramref name="pos"/> inside <paramref name="boundsSize"/> with
        /// <paramref name="margin"/> inset. When the window is larger than the available bounds, keeps its top-left
        /// corner visible (never lets the title bar drift off-screen).
        /// </summary>
        public static Vector2 Clamp(
            Vector2 pos,
            Vector2 windowSize,
            Vector2 boundsSize,
            float margin = DefaultMargin,
            float minVisible = DefaultMinVisible)
        {
            if (float.IsNaN(pos.x) || float.IsInfinity(pos.x)) pos.x = margin;
            if (float.IsNaN(pos.y) || float.IsInfinity(pos.y)) pos.y = margin;
            if (boundsSize.x <= 1f || boundsSize.y <= 1f) return new Vector2(Mathf.Max(0f, pos.x), Mathf.Max(0f, pos.y));

            float w = float.IsNaN(windowSize.x) || windowSize.x < 0f ? 0f : windowSize.x;
            float h = float.IsNaN(windowSize.y) || windowSize.y < 0f ? 0f : windowSize.y;
            float m = Mathf.Max(0f, margin);

            float minX = m;
            float maxX = boundsSize.x - w - m;
            if (maxX < minX)
            {
                // Window is wider than the viewport: allow dragging within [m - overflow, m] while keeping at least minVisible on screen.
                float keep = Mathf.Min(minVisible, Mathf.Max(16f, boundsSize.x - 2f * m));
                minX = Mathf.Min(m, boundsSize.x - keep - w);
                maxX = m;
            }

            float minY = m;
            float maxY = boundsSize.y - h - m;
            if (maxY < minY)
            {
                // Window is taller than the viewport: pin top within [m, max(m, boundsSize.y - minVisible)] so the title bar stays reachable.
                minY = m;
                maxY = Mathf.Max(m, boundsSize.y - minVisible);
            }

            return new Vector2(Mathf.Clamp(pos.x, minX, maxX), Mathf.Clamp(pos.y, minY, maxY));
        }

        /// <summary>Computes the clamped top-left position for a drag moving from <paramref name="pointerStart"/> to <paramref name="pointerNow"/>.</summary>
        public static Vector2 Step(
            Vector2 startPos,
            Vector2 pointerStart,
            Vector2 pointerNow,
            Vector2 windowSize,
            Vector2 boundsSize,
            float margin = DefaultMargin,
            float minVisible = DefaultMinVisible)
        {
            return Clamp(startPos + (pointerNow - pointerStart), windowSize, boundsSize, margin, minVisible);
        }

        /// <summary>True once the pointer has moved at least <paramref name="threshold"/> panel pixels from its press point.</summary>
        public static bool MovedPastThreshold(Vector2 pointerStart, Vector2 pointerNow, float threshold = DefaultThreshold)
        {
            Vector2 d = pointerNow - pointerStart;
            float t = Mathf.Max(0f, threshold);
            return d.x * d.x + d.y * d.y >= t * t;
        }

        /// <summary>Applies <paramref name="pos"/> as top-left absolute coordinates on <paramref name="target"/> (clearing right/bottom/translate).</summary>
        public static void ApplyTopLeft(VisualElement target, Vector2 pos)
        {
            var st = target.style;
            var auto = new StyleLength(StyleKeyword.Auto);
            if (st.right.keyword != StyleKeyword.Auto) st.right = auto;
            if (st.bottom.keyword != StyleKeyword.Auto) st.bottom = auto;
            if (st.marginLeft.value.value != 0f) st.marginLeft = 0f;
            if (st.marginTop.value.value != 0f) st.marginTop = 0f;
            var tr = st.translate.value;
            if (st.translate.keyword != StyleKeyword.Undefined || tr.x.value != 0f || tr.y.value != 0f)
                st.translate = new Translate(0f, 0f);
            if (st.left.keyword != StyleKeyword.Undefined || st.left.value.unit != LengthUnit.Pixel || Mathf.Abs(st.left.value.value - pos.x) > 0.01f) st.left = pos.x;
            if (st.top.keyword != StyleKeyword.Undefined || st.top.value.unit != LengthUnit.Pixel || Mathf.Abs(st.top.value.value - pos.y) > 0.01f) st.top = pos.y;
        }

        /// <summary>Attaches a reusable drag controller to <paramref name="handle"/> moving <paramref name="target"/>.</summary>
        public static Controller Attach(
            VisualElement handle,
            VisualElement target,
            Func<VisualElement?> boundsProvider,
            Func<bool> canDrag,
            Action<Vector2> onMove,
            Action<Vector2>? onDrop = null,
            Action? onClick = null,
            float margin = DefaultMargin,
            float threshold = DefaultThreshold)
        {
            return new Controller(handle, target, boundsProvider, canDrag, onMove, onDrop, onClick, margin, threshold);
        }

        /// <summary>Live pointer-event controller attached to one drag handle. Zero allocations during drag.</summary>
        public sealed class Controller : IDisposable
        {
            private readonly VisualElement _handle, _target;
            private readonly Func<VisualElement?> _boundsProvider;
            private readonly Func<bool> _canDrag;
            private readonly Action<Vector2> _onMove;
            private readonly Action<Vector2>? _onDrop;
            private readonly Action? _onClick;
            private readonly float _margin, _threshold;

            private bool _pressed, _dragging, _detached, _hasPointer;
            private int _pointerId;
            private Vector2 _startPos, _pointerStart, _lastPos;

            /// <summary>True while an active drag is in progress (pointer moved past threshold).</summary>
            public bool IsDragging => _dragging;

            internal Controller(
                VisualElement handle,
                VisualElement target,
                Func<VisualElement?> boundsProvider,
                Func<bool> canDrag,
                Action<Vector2> onMove,
                Action<Vector2>? onDrop,
                Action? onClick,
                float margin,
                float threshold)
            {
                _handle = handle;
                _target = target;
                _boundsProvider = boundsProvider;
                _canDrag = canDrag;
                _onMove = onMove;
                _onDrop = onDrop;
                _onClick = onClick;
                _margin = margin;
                _threshold = threshold;

                _handle.RegisterCallback<PointerDownEvent>(OnPointerDown);
                _handle.RegisterCallback<PointerMoveEvent>(OnPointerMove);
                _handle.RegisterCallback<PointerUpEvent>(OnPointerUp);
                _handle.RegisterCallback<PointerCancelEvent>(OnPointerCancel);
                _handle.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            }

            private Vector2 LocalPointer(VisualElement bounds, Vector3 worldPos) =>
                bounds.WorldToLocal(new Vector2(worldPos.x, worldPos.y));

            private Vector2 CurrentTopLeft(VisualElement bounds)
            {
                // Convert target's live worldBound top-left into bounds-local space so anchored/translated windows
                // pick up seamlessly without jumping on the first frame of a drag.
                var wb = _target.worldBound;
                if (!float.IsNaN(wb.x) && !float.IsNaN(wb.y) && wb.width > 1f)
                    return bounds.WorldToLocal(new Vector2(wb.x, wb.y));
                var ly = _target.layout;
                return new Vector2(float.IsNaN(ly.x) ? _margin : ly.x, float.IsNaN(ly.y) ? _margin : ly.y);
            }

            private Vector2 WindowSize()
            {
                var ly = _target.layout;
                if (!float.IsNaN(ly.width) && ly.width > 1f && !float.IsNaN(ly.height) && ly.height > 1f)
                    return new Vector2(ly.width, ly.height);
                var wb = _target.worldBound;
                return new Vector2(float.IsNaN(wb.width) ? 0f : wb.width, float.IsNaN(wb.height) ? 0f : wb.height);
            }

            private void OnPointerDown(PointerDownEvent e)
            {
                if (_detached || _pressed || e.button != 0) return;
                if (!_canDrag()) return;
                var bounds = _boundsProvider();
                if (bounds == null) return;

                e.StopPropagation();
                _pressed = true;
                _dragging = false;
                _hasPointer = true;
                _pointerId = e.pointerId;
                _startPos = CurrentTopLeft(bounds);
                _lastPos = _startPos;
                _pointerStart = LocalPointer(bounds, e.position);
                _handle.CapturePointer(e.pointerId);
            }

            private void OnPointerMove(PointerMoveEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId || !_canDrag()) return;
                var bounds = _boundsProvider();
                if (bounds == null) return;

                Vector2 now = LocalPointer(bounds, e.position);
                if (!_dragging)
                {
                    if (!MovedPastThreshold(_pointerStart, now, _threshold)) return;
                    _dragging = true;
                }
                e.StopPropagation();
                Vector2 next = Step(_startPos, _pointerStart, now, WindowSize(), bounds.layout.size, _margin);
                _lastPos = next;
                _onMove(next);
            }

            private void OnPointerUp(PointerUpEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                e.StopPropagation();
                bool wasDrag = _dragging;
                Vector2 finalPos = _lastPos;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (_handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);

                if (wasDrag) _onDrop?.Invoke(finalPos);
                else _onClick?.Invoke();
            }

            private void OnPointerCancel(PointerCancelEvent e)
            {
                if (_detached || !_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                e.StopPropagation();
                bool wasDrag = _dragging;
                Vector2 finalPos = _lastPos;
                int pid = _pointerId;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (_handle.HasPointerCapture(pid)) _handle.ReleasePointer(pid);

                if (wasDrag) _onDrop?.Invoke(finalPos);
            }

            private void OnCaptureOut(PointerCaptureOutEvent e)
            {
                if (!_pressed || !_hasPointer || e.pointerId != _pointerId) return;
                bool wasDrag = _dragging;
                Vector2 finalPos = _lastPos;
                _pressed = false;
                _dragging = false;
                _hasPointer = false;
                if (wasDrag) _onDrop?.Invoke(finalPos);
            }

            /// <summary>Aborts any active press or drag and releases pointer capture (e.g. when hiding the window mid-drag).</summary>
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
