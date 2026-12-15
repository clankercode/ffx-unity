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
        private readonly VisualElement _host;
        private readonly VisualElement _root;
        private readonly Label _label;
        private VisualElement? _owner;
        private Vector2 _pointerLocal;
        private bool _shown;

        internal VisualElement Root => _root;
        internal bool IsShown => _shown;
        internal string CurrentText => _shown ? _label.text : "";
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

        internal void Show(VisualElement owner, string text, Vector2 pointerWorldPos)
        {
            if (string.IsNullOrEmpty(text))
            {
                Hide(owner);
                return;
            }
            _owner = owner;
            _pointerLocal = ToHostLocal(pointerWorldPos);
            _shown = true;
            Ui.Text(_label, text);
            Ui.Show(_root, true);
            Reposition();
        }

        internal void ShowAtLocal(VisualElement owner, string text, Vector2 pointerLocal)
        {
            if (string.IsNullOrEmpty(text))
            {
                Hide(owner);
                return;
            }
            _owner = owner;
            _pointerLocal = pointerLocal;
            _shown = true;
            Ui.Text(_label, text);
            Ui.Show(_root, true);
            Reposition();
        }

        internal void Move(VisualElement owner, Vector2 pointerWorldPos)
        {
            if (!_shown || !ReferenceEquals(_owner, owner)) return;
            _pointerLocal = ToHostLocal(pointerWorldPos);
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

        internal void Hide(VisualElement? owner = null)
        {
            if (owner != null && !ReferenceEquals(_owner, owner)) return;
            _owner = null;
            if (!_shown) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        internal void Dispose()
        {
            Hide();
            _root.RemoveFromHierarchy();
        }

        private Vector2 ToHostLocal(Vector2 pointerWorldPos)
        {
            if (_host.panel != null)
            {
                Vector2 local = _host.WorldToLocal(pointerWorldPos);
                if (float.IsFinite(local.x) && float.IsFinite(local.y)) return local;
            }
            return pointerWorldPos;
        }

        private void Reposition()
        {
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
            Vector2 pos = PlaceBottomLeftAtPointer(_pointerLocal, size, container);
            _root.style.left = pos.x;
            _root.style.top = pos.y;
        }

        /// <summary>
        /// Places a tooltip of <paramref name="tooltipSize"/> so its bottom-left corner sits at
        /// <paramref name="pointer"/> (zero overlap with a standard down-right mouse cursor), clamped inside
        /// <paramref name="containerSize"/> when known.
        /// </summary>
        public static Vector2 PlaceBottomLeftAtPointer(Vector2 pointer, Vector2 tooltipSize, Vector2 containerSize, float edgePad = 6f)
        {
            float w = Math.Max(0f, tooltipSize.x);
            float h = Math.Max(0f, tooltipSize.y);
            float x = pointer.x;
            float y = pointer.y - h;
            if (containerSize.x > 1f)
                x = Mathf.Clamp(x, edgePad, Math.Max(edgePad, containerSize.x - w - edgePad));
            if (containerSize.y > 1f)
                y = Mathf.Clamp(y, edgePad, Math.Max(edgePad, containerSize.y - h - edgePad));
            return new Vector2(x, y);
        }
    }
}
