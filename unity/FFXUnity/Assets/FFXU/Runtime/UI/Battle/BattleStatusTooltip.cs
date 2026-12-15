// FFXU (lane B424, battle-ui-small): floating battle status chip hover tooltip with its bottom-left corner
// anchored at the mouse pointer so the cursor overlaps ~0% of the tooltip.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Shared hover tooltip for battle status chips (both individual status chips showing full names and overflow
    /// <c>"+N"</c> chips showing all hidden statuses). Hosted on the battle UI root under modal overlays.
    /// </summary>
    internal sealed class BattleStatusTooltip
    {
        public const float AvoidClearance = 4f;

        private readonly VisualElement _host;
        private readonly VisualElement _root;
        private readonly Label _label;
        private VisualElement? _owner;
        private VisualElement? _avoidContainer;
        private Vector2 _pointerLocal;
        private Rect _avoidLocal;
        private bool _shown;

        internal VisualElement Root => _root;
        internal bool IsShown => _shown;
        internal string CurrentText => _shown ? _label.text : "";
        internal Rect CurrentAvoidLocal => _avoidLocal;
        internal Vector2 CurrentPosition => new Vector2(
            _root.style.left.keyword == StyleKeyword.Undefined ? _root.style.left.value.value : 0f,
            _root.style.top.keyword == StyleKeyword.Undefined ? _root.style.top.value.value : 0f);

        internal BattleStatusTooltip(VisualElement host, bool classic)
        {
            _host = host;
            _root = new VisualElement { name = "battle-status-tooltip", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("battle-status-tooltip");
            _root.EnableInClassList("battle-status-tooltip-classic", classic);
            _label = Ui.Label(_root, "battle-status-tooltip-text");
            _label.pickingMode = PickingMode.Ignore;
            Ui.Show(_root, false);
            UiOrder.AddUnderBattleModal(host, _root);
            _root.RegisterCallback<GeometryChangedEvent>(_ => { if (_shown) Reposition(); });
        }

        internal void SetClassic(bool classic) => _root.EnableInClassList("battle-status-tooltip-classic", classic);

        internal void Show(VisualElement owner, string text, Vector2 pointerWorldPos, Rect avoidWorldRect = default, VisualElement? avoidContainer = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                Hide(owner);
                return;
            }
            _owner = owner;
            _avoidContainer = avoidContainer;
            _pointerLocal = ToHostLocal(pointerWorldPos);
            _avoidLocal = ToHostLocalRect(avoidWorldRect);
            _shown = true;
            Ui.Text(_label, text);
            Ui.Show(_root, true);
            Reposition();
        }

        internal void ShowAtLocal(VisualElement owner, string text, Vector2 pointerLocal, Rect avoidLocalRect = default, VisualElement? avoidContainer = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                Hide(owner);
                return;
            }
            _owner = owner;
            _avoidContainer = avoidContainer;
            _pointerLocal = pointerLocal;
            _avoidLocal = avoidLocalRect;
            _shown = true;
            Ui.Text(_label, text);
            Ui.Show(_root, true);
            Reposition();
        }

        internal void Move(VisualElement owner, Vector2 pointerWorldPos, Rect avoidWorldRect = default, VisualElement? avoidContainer = null)
        {
            if (!_shown || !ReferenceEquals(_owner, owner)) return;
            if (avoidContainer != null) _avoidContainer = avoidContainer;
            _pointerLocal = ToHostLocal(pointerWorldPos);
            if (avoidWorldRect.width > 0.5f && avoidWorldRect.height > 0.5f)
                _avoidLocal = ToHostLocalRect(avoidWorldRect);
            Reposition();
        }

        internal void RefreshText(VisualElement owner, string text)
        {
            if (!_shown || !ReferenceEquals(_owner, owner)) return;
            if (string.IsNullOrEmpty(text)) { Hide(owner); return; }
            Ui.Text(_label, text);
            Reposition();
        }

        internal bool IsOwnedBy(VisualElement owner) => _shown && ReferenceEquals(_owner, owner);
        internal bool IsOwnedByContainer(VisualElement container) => _shown && ReferenceEquals(_avoidContainer, container);

        internal void Hide(VisualElement? owner = null)
        {
            if (owner != null && !ReferenceEquals(_owner, owner)) return;
            _owner = null;
            _avoidContainer = null;
            _avoidLocal = default;
            if (!_shown) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        internal void Dispose()
        {
            Hide();
            _root.RemoveFromHierarchy();
        }

        internal Vector2 ToHostLocal(Vector2 pointerWorldPos)
        {
            if (_host.panel != null)
            {
                Vector2 local = _host.WorldToLocal(pointerWorldPos);
                if (float.IsFinite(local.x) && float.IsFinite(local.y)) return local;
            }
            return pointerWorldPos;
        }

        internal Rect ToHostLocalRect(Rect worldRect)
        {
            if (!float.IsFinite(worldRect.xMin) || !float.IsFinite(worldRect.yMin)
                || worldRect.width <= 0.5f || worldRect.height <= 0.5f)
                return default;
            Vector2 min = ToHostLocal(new Vector2(worldRect.xMin, worldRect.yMin));
            Vector2 max = ToHostLocal(new Vector2(worldRect.xMax, worldRect.yMax));
            return Rect.MinMaxRect(Math.Min(min.x, max.x), Math.Min(min.y, max.y), Math.Max(min.x, max.x), Math.Max(min.y, max.y));
        }

        private void RefreshAvoidFromContainer()
        {
            if (_avoidContainer == null) return;
            bool any = false;
            float xMin = 0f, yMin = 0f, xMax = 0f, yMax = 0f;
            int n = _avoidContainer.childCount;
            for (int i = 0; i < n; i++)
            {
                var child = _avoidContainer[i];
                if (child.style.display.value == DisplayStyle.None) continue;
                Rect r = child.worldBound;
                if (!float.IsFinite(r.xMin) || !float.IsFinite(r.yMin) || r.width <= 0.5f || r.height <= 0.5f) continue;
                if (!any) { xMin = r.xMin; yMin = r.yMin; xMax = r.xMax; yMax = r.yMax; any = true; }
                else
                {
                    if (r.xMin < xMin) xMin = r.xMin;
                    if (r.yMin < yMin) yMin = r.yMin;
                    if (r.xMax > xMax) xMax = r.xMax;
                    if (r.yMax > yMax) yMax = r.yMax;
                }
            }
            if (any)
            {
                _avoidLocal = ToHostLocalRect(Rect.MinMaxRect(xMin, yMin, xMax, yMax));
                return;
            }
            Rect cr = _avoidContainer.worldBound;
            if (float.IsFinite(cr.xMin) && float.IsFinite(cr.yMin) && cr.width > 0.5f && cr.height > 0.5f)
                _avoidLocal = ToHostLocalRect(cr);
        }

        internal void Reposition()
        {
            if (!_shown) return;
            RefreshAvoidFromContainer();
            Vector2 size = _root.layout.size;
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y) || size.x <= 1f || size.y <= 1f)
            {
                // Estimate before first Yoga pass so the tooltip never flashes at (0, 0).
                string t = _label.text ?? "";
                int lines = 1, longest = 0, run = 0;
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i] == '\n') { lines++; if (run > longest) longest = run; run = 0; }
                    else run++;
                }
                if (run > longest) longest = run;
                size = new Vector2(Mathf.Clamp(longest * 7.5f + 20f, 48f, 240f), lines * 18f + 12f);
            }
            Vector2 container = _host.contentRect.size;
            if (!float.IsFinite(container.x) || container.x <= 1f) container = Vector2.zero;
            Vector2 pos = PlaceBottomLeftAtPointer(_pointerLocal, size, container, _avoidLocal);
            _root.style.left = pos.x;
            _root.style.top = pos.y;
        }

        /// <summary>
        /// Places a tooltip of <paramref name="tooltipSize"/> so its bottom-left corner sits at
        /// <paramref name="pointer"/> (zero overlap with a standard down-right mouse cursor), clamped inside
        /// <paramref name="containerSize"/> when known.
        /// </summary>
        public static Vector2 PlaceBottomLeftAtPointer(Vector2 pointer, Vector2 tooltipSize, Vector2 containerSize, float edgePad = 6f) =>
            PlaceBottomLeftAtPointer(pointer, tooltipSize, containerSize, default, edgePad);

        /// <summary>
        /// Places a tooltip of <paramref name="tooltipSize"/> with its bottom-left corner aligned at
        /// <paramref name="pointer"/> and lifted above <paramref name="avoidRect"/> when set so neither the mouse
        /// cursor nor the hovered chip (or rows above it in the same strip) is covered.
        /// </summary>
        public static Vector2 PlaceBottomLeftAtPointer(Vector2 pointer, Vector2 tooltipSize, Vector2 containerSize, Rect avoidRect, float edgePad = 6f)
        {
            float w = Math.Max(0f, tooltipSize.x);
            float h = Math.Max(0f, tooltipSize.y);
            float x = pointer.x;
            float bottom = pointer.y;
            bool hasAvoid = avoidRect.width > 0.5f && avoidRect.height > 0.5f;
            if (hasAvoid)
                bottom = Math.Min(bottom, avoidRect.yMin - AvoidClearance);
            float y = bottom - h;
            if (containerSize.y > 1f && y < edgePad)
            {
                y = edgePad;
                if (hasAvoid && y + h > avoidRect.yMin && containerSize.x > 1f
                    && avoidRect.xMax + AvoidClearance + w <= containerSize.x - edgePad)
                {
                    x = Math.Max(x, avoidRect.xMax + AvoidClearance);
                }
            }
            if (containerSize.x > 1f)
                x = Mathf.Clamp(x, edgePad, Math.Max(edgePad, containerSize.x - w - edgePad));
            if (containerSize.y > 1f)
                y = Mathf.Clamp(y, edgePad, Math.Max(edgePad, containerSize.y - h - edgePad));
            return new Vector2(x, y);
        }
    }
}
