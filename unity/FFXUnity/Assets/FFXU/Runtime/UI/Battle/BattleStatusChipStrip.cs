// FFXU (lane B424, battle-ui-small): shared 2-saturated-rows battle status chip strip with hover tooltips on
// every chip and on the "+N" overflow chip. Used by both BattleMenuView target rows and SensorView aiming pills.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    internal sealed class BattleStatusChipStrip
    {
        public const int MaxRows = 2;

        private readonly VisualElement _root;
        private readonly string _chipClass;
        private readonly bool _shortLabels;
        private readonly float _gap;
        private readonly float _hPad;
        private readonly float _charWidth;
        private readonly float _fallbackWidth;
        private readonly BattleStatusTooltip? _tooltip;

        private readonly List<Label> _chips = new(8);
        private readonly List<BattleStatusDef> _active = new(16);
        private readonly List<float> _widths = new(16);
        private readonly StringBuilder _moreSb = new(64);

        private ulong _mask = ulong.MaxValue;
        private bool _classic;
        private int _doom = -1;
        private bool _shown;
        private float _measuredWidth = -1f;
        private int _rowLimit = MaxRows;
        private int _shownCount;
        private string _moreTooltip = "";
        private bool _moreTooltipDirty = true;
        private Rect _lastValidWorldBound;

        internal VisualElement Root => _root;
        internal ulong ShownMask => _shown ? _mask : 0UL;
        internal int ShownChipCount => _shown ? _shownCount : 0;
        internal int HiddenCount => _shown ? Math.Max(0, _active.Count - _shownCount) : 0;
        /// <summary>The width the chips were last packed for (the strip's as last laid out); for a self-test's message.</summary>
        internal float PackedWidth => _measuredWidth;

        /// <summary>
        /// The rows the strip fills before it hides chips behind "+N": <see cref="MaxRows"/>, or one where its row has
        /// no room for a second line of chips (lane B441: a target row whose HP lies under its name).
        /// </summary>
        internal int RowLimit
        {
            get => _rowLimit;
            set
            {
                int limit = Math.Max(1, Math.Min(MaxRows, value));
                if (limit == _rowLimit) return;
                _rowLimit = limit;
                if (_shown && _active.Count > 0) ApplyLayout();
            }
        }

        internal BattleStatusChipStrip(
            VisualElement root,
            string chipClass,
            bool shortLabels,
            float gap,
            float hPad,
            float charWidth,
            float fallbackWidth,
            BattleStatusTooltip? tooltip)
        {
            _root = root;
            _chipClass = chipClass;
            _shortLabels = shortLabels;
            _gap = gap;
            _hPad = hPad;
            _charWidth = charWidth;
            _fallbackWidth = fallbackWidth;
            _tooltip = tooltip;

            _root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        private void OnGeometryChanged(GeometryChangedEvent e)
        {
            float w = e.newRect.width;
            if (!float.IsFinite(w) || w <= 1f) return;
            if (Mathf.Abs(w - _measuredWidth) > 0.5f)
            {
                _measuredWidth = w;
                if (_shown && _active.Count > 0) ApplyLayout();
            }
            else if (_shown && _active.Count > 0)
            {
                VerifyPackedGeometry();
            }
            if (_tooltip != null && _tooltip.IsOwnedByContainer(_root))
                _tooltip.Reposition();
        }

        internal void Hide()
        {
            if (!_shown) return;
            _shown = false;
            ClearOwnedTooltip();
            Ui.Show(_root, false);
        }

        internal void Render(ulong mask, int doomCount, bool classic)
        {
            if (_shown == (mask != 0) && _mask == mask && _classic == classic && _doom == doomCount) return;
            _mask = mask;
            _classic = classic;
            _doom = doomCount;
            _shown = mask != 0;
            _root.EnableInClassList("status-classic", classic);
            Ui.Show(_root, _shown);
            if (!_shown)
            {
                _active.Clear();
                _shownCount = 0;
                ClearOwnedTooltip();
                return;
            }
            BattleStatuses.Collect(mask, _active);
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            int count = _active.Count;
            if (count == 0)
            {
                _shownCount = 0;
                for (int i = 0; i < _chips.Count; i++) Ui.Show(_chips[i], false);
                ClearOwnedTooltip();
                return;
            }

            float avail = _measuredWidth > 1f ? _measuredWidth : _fallbackWidth;
            // Small conservative margin so fractional panel scaling never spills "+N" onto a 3rd row.
            float budget = Math.Max(1f, avail - 2f);

            // Ensure at least one chip exists for MeasureTextSize when attached to a live panel.
            Label sample = EnsureChip(0);
            _widths.Clear();
            for (int i = 0; i < count; i++)
            {
                var def = _active[i];
                string text = BattleStatuses.ChipText(def, _shortLabels ? def.ShortLabel : def.Label, _doom);
                _widths.Add(MeasureChipWidth(sample, text));
            }
            float moreWidth = MeasureChipWidth(sample, count >= 10 ? "+10" : "+9");
            int shown = PackRows(_widths, count, budget, _gap, moreWidth, _rowLimit);
            ApplyLayoutWithCount(shown);
        }

        private void ApplyLayoutWithCount(int shown)
        {
            int count = _active.Count;
            shown = Math.Max(0, Math.Min(shown, count));
            _shownCount = shown;
            _moreTooltipDirty = true;

            for (int i = 0; i < shown; i++)
            {
                var def = _active[i];
                var chip = EnsureChip(i);
                Ui.Show(chip, true);
                Ui.Text(chip, BattleStatuses.ChipText(def, _shortLabels ? def.ShortLabel : def.Label, _doom));
                string wantCss = def.CssClass;
                for (int c = 0; c < BattleStatuses.AllCssClasses.Length; c++)
                    chip.EnableInClassList(BattleStatuses.AllCssClasses[c], BattleStatuses.AllCssClasses[c] == wantCss);
                chip.EnableInClassList("status-pill-more", false);
            }

            int used = shown;
            if (count > shown)
            {
                var more = EnsureChip(used++);
                Ui.Show(more, true);
                Ui.Text(more, MoreLabel(count - shown));
                for (int c = 0; c < BattleStatuses.AllCssClasses.Length; c++)
                    more.EnableInClassList(BattleStatuses.AllCssClasses[c], false);
                more.EnableInClassList("status-pill-more", true);
            }

            for (int i = used; i < _chips.Count; i++)
            {
                Ui.Show(_chips[i], false);
                _tooltip?.Hide(_chips[i]);
            }

            // If the user is currently hovering one of our visible chips, keep its tooltip text in sync (e.g. Doom tick).
            if (_tooltip != null && _tooltip.IsShown)
            {
                for (int i = 0; i < used; i++)
                {
                    if (_tooltip.IsOwnedBy(_chips[i]))
                    {
                        _tooltip.RefreshText(_chips[i], TooltipTextForChipIndex(i));
                        break;
                    }
                }
            }
        }

        private void VerifyPackedGeometry()
        {
            if (!_shown || _shownCount <= 0 || _active.Count == 0 || _root.panel == null) return;
            float avail = _root.contentRect.width;
            if (!float.IsFinite(avail) || avail <= 1f) return;
            int totalVisible = _shownCount + (_active.Count > _shownCount ? 1 : 0);
            if (totalVisible <= 0 || totalVisible > _chips.Count) return;

            int rows = 1;
            float rowY = float.NaN;
            float rowH = 0f;
            bool overflow = false;
            for (int i = 0; i < totalVisible; i++)
            {
                Rect r = _chips[i].layout;
                if (!float.IsFinite(r.xMax) || !float.IsFinite(r.y) || r.width <= 0.1f || r.height <= 0.1f)
                    return; // Yoga has not laid out this chip yet
                if (r.xMax > avail + 0.5f) { overflow = true; break; }
                if (float.IsNaN(rowY)) { rowY = r.y; rowH = r.height; }
                else if (r.y - rowY > Math.Max(4f, rowH * 0.5f))
                {
                    rows++;
                    rowY = r.y;
                    rowH = r.height;
                    if (rows > _rowLimit) { overflow = true; break; }
                }
            }
            if (overflow) ApplyLayoutWithCount(_shownCount - 1);
        }

        private float MeasureChipWidth(Label sample, string text)
        {
            if (sample.panel != null)
            {
                float w = sample.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                if (float.IsFinite(w) && w > 0.1f)
                {
                    float pad = sample.resolvedStyle.paddingLeft + sample.resolvedStyle.paddingRight
                        + sample.resolvedStyle.borderLeftWidth + sample.resolvedStyle.borderRightWidth;
                    if (!float.IsFinite(pad) || pad < _hPad) pad = _hPad;
                    return w + pad;
                }
            }
            return text.Length * _charWidth + _hPad;
        }

        private Label EnsureChip(int index)
        {
            while (_chips.Count <= index)
            {
                int slot = _chips.Count;
                var chip = Ui.Label(_root, _chipClass);
                chip.pickingMode = PickingMode.Position;
                chip.userData = slot;
                chip.RegisterCallback<PointerEnterEvent>(OnChipEnter);
                chip.RegisterCallback<PointerMoveEvent>(OnChipMove);
                chip.RegisterCallback<PointerLeaveEvent>(OnChipLeave);
                chip.RegisterCallback<GeometryChangedEvent>(OnChipGeometryChanged);
                Ui.Show(chip, false);
                _chips.Add(chip);
            }
            return _chips[index];
        }

        private void OnChipGeometryChanged(GeometryChangedEvent e)
        {
            if (_shown && _active.Count > 0) VerifyPackedGeometry();
            if (_tooltip != null && _tooltip.IsOwnedByContainer(_root))
                _tooltip.Reposition();
        }

        private Rect VisibleChipsWorldBound(Label fallback)
        {
            int total = _shownCount + (_active.Count > _shownCount ? 1 : 0);
            bool any = false;
            float xMin = 0f, yMin = 0f, xMax = 0f, yMax = 0f;
            for (int i = 0; i < total && i < _chips.Count; i++)
            {
                Rect r = _chips[i].worldBound;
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
                _lastValidWorldBound = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
                return _lastValidWorldBound;
            }
            Rect rr = _root.worldBound;
            if (float.IsFinite(rr.xMin) && float.IsFinite(rr.yMin) && rr.width > 0.5f && rr.height > 0.5f)
                return rr;
            Rect fr = fallback.worldBound;
            if (float.IsFinite(fr.xMin) && float.IsFinite(fr.yMin) && fr.width > 0.5f && fr.height > 0.5f)
                return fr;
            return _lastValidWorldBound;
        }

        private void OnChipEnter(PointerEnterEvent e)
        {
            if (_tooltip == null || e.currentTarget is not Label chip || chip.userData is not int idx) return;
            string tip = TooltipTextForChipIndex(idx);
            if (tip.Length > 0) _tooltip.Show(chip, tip, e.position, VisibleChipsWorldBound(chip), _root);
        }

        private void OnChipMove(PointerMoveEvent e)
        {
            if (_tooltip == null || e.currentTarget is not Label chip || chip.userData is not int idx) return;
            Rect avoid = VisibleChipsWorldBound(chip);
            if (_tooltip.IsOwnedBy(chip))
            {
                _tooltip.Move(chip, e.position, avoid, _root);
            }
            else
            {
                string tip = TooltipTextForChipIndex(idx);
                if (tip.Length > 0) _tooltip.Show(chip, tip, e.position, avoid, _root);
            }
        }

        private void OnChipLeave(PointerLeaveEvent e)
        {
            if (_tooltip == null || e.currentTarget is not Label chip) return;
            _tooltip.Hide(chip);
        }

        internal string TooltipTextForChipIndex(int index)
        {
            if (!_shown || _active.Count == 0) return "";
            if ((uint)index < (uint)_shownCount)
                return BattleStatuses.TooltipName(_active[index], _doom);
            if (index == _shownCount && _active.Count > _shownCount)
                return BuildMoreTooltip();
            return "";
        }

        /// <summary>For EditMode and live self-tests: triggers hover tooltip on visible chip <paramref name="index"/> at local pointer <paramref name="pointerLocal"/>.</summary>
        internal bool HoverChipForTest(int index, Vector2 pointerLocal)
        {
            if (_tooltip == null || !_shown) return false;
            int totalVisible = _shownCount + (_active.Count > _shownCount ? 1 : 0);
            if ((uint)index >= (uint)totalVisible || index >= _chips.Count) return false;
            string tip = TooltipTextForChipIndex(index);
            if (tip.Length == 0) return false;
            Rect avoidLocal = _tooltip.ToHostLocalRect(VisibleChipsWorldBound(_chips[index]));
            _tooltip.ShowAtLocal(_chips[index], tip, pointerLocal, avoidLocal, _root);
            return true;
        }

        private string BuildMoreTooltip()
        {
            if (!_moreTooltipDirty) return _moreTooltip;
            _moreTooltipDirty = false;
            _moreSb.Clear();
            for (int i = _shownCount; i < _active.Count; i++)
            {
                if (_moreSb.Length > 0) _moreSb.Append('\n');
                _moreSb.Append(BattleStatuses.TooltipName(_active[i], _doom));
            }
            _moreTooltip = _moreSb.ToString();
            return _moreTooltip;
        }

        private void ClearOwnedTooltip()
        {
            if (_tooltip == null || !_tooltip.IsShown) return;
            for (int i = 0; i < _chips.Count; i++)
                _tooltip.Hide(_chips[i]);
        }

        /// <summary>
        /// Pure 2-row greedy packer: fits all <paramref name="count"/> chips within <paramref name="maxRows"/> rows
        /// when possible (no "+N" chip), otherwise returns the largest prefix K such that chips [0..K) plus the "+N"
        /// chip (of width <paramref name="moreWidth"/>) saturate up to <paramref name="maxRows"/> rows.
        /// </summary>
        public static int PackRows(
            IReadOnlyList<float> chipWidths,
            int count,
            float availableWidth,
            float gap,
            float moreWidth,
            int maxRows = MaxRows)
        {
            if (count <= 0) return 0;
            if (availableWidth <= 1f || maxRows <= 0) return count;
            if (FitsInRows(chipWidths, count, false, availableWidth, gap, moreWidth, maxRows))
                return count;
            for (int k = count - 1; k >= 0; k--)
            {
                if (FitsInRows(chipWidths, k, true, availableWidth, gap, moreWidth, maxRows))
                    return k;
            }
            return 0;
        }

        private static bool FitsInRows(
            IReadOnlyList<float> chipWidths,
            int take,
            bool addMore,
            float availableWidth,
            float gap,
            float moreWidth,
            int maxRows)
        {
            int row = 0;
            float x = 0f;
            for (int i = 0; i < take; i++)
            {
                // Yoga flex-wrap counts margin-right (gap) on every item on the line, including the last.
                float w = chipWidths[i];
                float step = w + gap;
                if (x > 0f && x + step > availableWidth)
                {
                    row++;
                    if (row >= maxRows) return false;
                    if (w > availableWidth) return false;
                    x = step;
                }
                else
                {
                    if (x == 0f && w > availableWidth) return false;
                    x += step;
                }
            }
            if (addMore)
            {
                float step = moreWidth + gap;
                if (x > 0f && x + step > availableWidth)
                {
                    row++;
                    if (row >= maxRows) return false;
                }
            }
            return true;
        }

        private static readonly string[] MoreLabels = MakeMore();
        private static string[] MakeMore()
        {
            var a = new string[40];
            for (int i = 0; i < a.Length; i++) a[i] = "+" + i;
            return a;
        }
        private static string MoreLabel(int extra) =>
            (uint)extra < (uint)MoreLabels.Length ? MoreLabels[extra] : "+";
    }
}
