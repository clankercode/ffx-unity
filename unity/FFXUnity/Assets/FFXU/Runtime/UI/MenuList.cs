using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class CursorIntent
    {
        private int _target = -1;
        private bool _confirm;
        public void Set(int row, bool confirm) { _target = row; _confirm = confirm; }
        public void Clear() => _target = -1;
        internal bool ConfirmPending => _target >= 0 && _confirm;
        internal int Target => _target;
        public int Next(int current, bool horizontal = false)
        {
            if (_target < 0 || current < 0) return 0;
            if (current > _target) return horizontal ? 0xcb : 0xc8;
            if (current < _target) return horizontal ? 0xcd : 0xd0;
            _target = -1;
            return _confirm ? 0x1c : 0;
        }

        /// <summary>Shortest-path step on a wrapping 1D ring of <paramref name="wrapCount"/> items.</summary>
        public int NextWrap(int current, int wrapCount, bool horizontal = false)
        {
            if (_target < 0 || current < 0) return 0;
            if (current == _target) { _target = -1; return _confirm ? 0x1c : 0; }
            if (wrapCount <= 1 || current >= wrapCount || _target >= wrapCount) return Next(current, horizontal);
            int fwd = (_target - current + wrapCount) % wrapCount;
            int bwd = (current - _target + wrapCount) % wrapCount;
            return fwd <= bwd ? (horizontal ? 0xcd : 0xd0) : (horizontal ? 0xcb : 0xc8);
        }

        /// <summary>Shortest ring distance between <paramref name="current"/> and target on a ring of <paramref name="wrapCount"/> items.</summary>
        public int WrapDistance(int current, int wrapCount)
        {
            if (_target < 0 || current < 0) return 0;
            if (wrapCount <= 1 || current >= wrapCount || _target >= wrapCount) return Math.Abs(_target - current);
            int fwd = (_target - current + wrapCount) % wrapCount;
            int bwd = (current - _target + wrapCount) % wrapCount;
            return Math.Min(fwd, bwd);
        }

        /// <summary>
        /// The next tap toward the target in a list the game lays out in <paramref name="columns"/> columns (lane
        /// B21): Down moves the game's cursor a whole row of entries and Right one, so the column is reached with
        /// Left/Right and the row with Up/Down (<see cref="CommandList.Step"/>).
        /// </summary>
        public int Next(int current, int columns, int count = int.MaxValue)
        {
            if (_target < 0 || current < 0) return 0;
            int step = CommandList.Step(current, _target, columns, count);
            if (step != 0) return step;
            _target = -1;
            return _confirm ? 0x1c : 0;
        }

        /// <summary>Taps still needed from <paramref name="current"/> in a grid of <paramref name="columns"/> (0 there).</summary>
        public int Distance(int current, int columns)
        {
            return _target < 0 ? 0 : CommandList.Distance(current, _target, columns);
        }
    }

    internal sealed class MenuList
    {
        private readonly List<Row> _rows = new();
        private readonly CursorIntent _intent = new();
        private readonly bool _horizontal;
        private int _cursor = -1, _scope, _attempts, _shownRows, _columns, _hovered = -1, _pointerRow = -1, _distance = -1, _stalls;
        private double _lastRequest, _lastProgress;
        private uint _sentAt;
        private bool _waiting;
        private Action<int, bool> _local;
        internal VisualElement Root { get; }
        internal int Cursor => _cursor;
        internal bool RichText { get; set; }
        /// <summary>
        /// Lane B424: when true, rows reserve the full width of counts/icons/marks and progressively shrink/squeeze
        /// or wrap long labels onto 2 compact lines before any ellipsis truncation. Enabled on battle command lists.
        /// </summary>
        internal bool FitLongLabels { get; set; }
        /// <summary>
        /// Lane B441: with <see cref="FitLongLabels"/>, for a list whose rows wrap (the stylesheet sends what has no room
        /// beside the name under it): the name is fitted to the row beside its cursor alone, not to what is left of a
        /// single line. Enabled on the battle Target list.
        /// </summary>
        internal bool WrapUnderName { get; set; }
        /// <summary>
        /// The label every name of a list that fits long labels (<see cref="FitLongLabels"/>) is measured with
        /// (<see cref="BaseWidth"/>): the rows' font at the full size and no letter-spacing, among the rows but out
        /// of their flow, never shown or picked, and never given a text (lane B441's review).
        /// </summary>
        private Label _measure;

        /// <summary>
        /// On a wrapping row's body while its name is shown on two lines (a tier of <see cref="BattleListRowFit"/> that
        /// no name of the game's needs): the stylesheet gives it the height of those lines and of the HP's (lane B441).
        /// </summary>
        internal const string BodyTallClass = "ui-row-body-tall";
        /// <summary>
        /// When true (default), moving the mouse over a row selects it immediately. Set false (lanes B70/B85/B102)
        /// for views where hover highlights visually via CSS only and clicks select/confirm.
        /// </summary>
        internal bool HoverSelects { get; set; } = true;
        /// <summary>
        /// Lane B350: optional purely visual hover callback (local row index, or -1 on leave) for views where
        /// <see cref="HoverSelects"/> is false and hovering previews descriptions/details without sending game taps.
        /// </summary>
        internal Action<int> HoverChanged { get; set; }
        /// <summary>
        /// The game's index of the first row shown (a list shown a window at a time), so the walk counts in the
        /// game's own entries. Set before <see cref="Present"/>.
        /// </summary>
        internal int Base { get; set; }
        /// <summary>
        /// Optional absolute game cursor when a list is visually scrolled so the cursor is outside the shown window
        /// (-1 uses <see cref="Base"/> + visual cursor). Set before <see cref="Present"/>.
        /// </summary>
        internal int AbsoluteCursor { get; set; } = -1;

        /// <summary>
        /// Lane B180: each shown row's index in the game's list (-1 a line only shown), when the rows drawn are not the
        /// game's one for one; null when they are. A pick walks the game's cursor to the row's game index.
        /// </summary>
        internal int[] GameRows { get; set; }

        private float _rowHeight = float.NaN;
        /// <summary>
        /// Lane B167: every row this tall (UI points), NaN for the style's own height. A game window laid out at the
        /// game's line pitch (MessageView's blitzball windows) keeps its rows on the game's rows.
        /// </summary>
        internal float RowHeight
        {
            get => _rowHeight;
            set
            {
                bool same = float.IsNaN(value) ? float.IsNaN(_rowHeight) : UnityEngine.Mathf.Abs(value - _rowHeight) < 0.01f;
                if (same) return;
                _rowHeight = value;
                for (int i = 0; i < _rows.Count; i++) { Height(_rows[i]); if (_cells != null) Cell(_rows[i], i); }
            }
        }

        /// <summary>Tests: the fixed height set on row <paramref name="i"/> (NaN none).</summary>
        internal float RowHeightForTest(int i) =>
            (uint)i < (uint)_rows.Count && _rows[i].Element.style.height.keyword == StyleKeyword.Undefined
                ? _rows[i].Element.style.height.value.value : float.NaN;

        private void Height(Row row)
        {
            if (float.IsNaN(_rowHeight)) { row.Element.style.height = StyleKeyword.Null; row.Element.style.minHeight = StyleKeyword.Null; }
            else { row.Element.style.height = _rowHeight; row.Element.style.minHeight = _rowHeight; }
        }
        /// <summary>
        /// Whether the game's own menu this list drives is open (lane B29): set by a list that sends the game taps. While
        /// it says no, the list plans no walk and sends nothing, whether or not its view is still drawn: a tap meant for a
        /// menu the game has closed walks the player instead (the owner, 2026-12-04: hovering a save list left up after
        /// the Al Bhed compilation sphere moved Tidus). Null: the view being shown is enough (local lists).
        /// </summary>
        internal Func<bool> GameMenuOpen { get; set; }

        /// <summary>
        /// Lane menu-instant-select-lists: the game's menu this list shows, for one whose rows are the game's: a click then
        /// puts the game's cursor on the row in one step (<see cref="ClickJump"/>). None: a click walks with the keys, as a
        /// hover does in any list.
        /// </summary>
        internal FFXU.Interop.GameMenuKind GameMenu { get; set; }
        internal readonly ClickJump Jump = new ClickJump();

        /// <summary>Whether this list may drive the game now: its game menu open, or none named.</summary>
        internal bool Drives => GameMenuOpen == null || GameMenuOpen();

        /// <summary>The game's entries in the list (its last line may be short).</summary>
        internal int Total { get; set; } = int.MaxValue;
        /// <summary>Whether the game's 1D list wraps 0 &lt;-&gt; Total-1 so mouse walks take the shorter ring path.</summary>
        internal bool RingWrap { get; set; }
        /// <summary>Whether an in-progress mouse walk has timed out.</summary>
        internal static bool WalkTimedOut(double now, double lastRequest, double lastProgress, bool ringWrap) =>
            ringWrap ? (now - lastProgress > 2.0 || now - lastRequest > 8.0) : (now - lastRequest > 2.0);
        /// <summary>The columns the game lays the list out in (0: a plain list walked one row a tap).</summary>
        internal int Columns => _columns;
        /// <summary>The walks that gave up because a tap took the game's cursor away from the row asked for.</summary>
        internal int WrongWays { get; private set; }
        /// <summary>The confirms this list has sent the game (lane B154: a window's rows take one pick per opening).</summary>
        internal int Confirms { get; private set; }
        /// <summary>The row asked for in the game's entries, -1 none (for the checks).</summary>
        internal int Pending => _intent.Target;
        /// <summary>Cancels any in-progress mouse-click walk (for example when the player takes over with keys or pad).</summary>
        internal void ClearIntent() => _intent.Clear();
        /// <summary>For the checks: a shown row's box, text and whether it can be picked.</summary>
        internal int ShownRows => _shownRows;
        internal UnityEngine.Rect RowBound(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Element.worldBound : default;
        /// <summary>
        /// The box the shown rows are drawn in (world). It reaches past <see cref="Root"/>'s own box when the rows do:
        /// in a full column flex shrinks the list while its rows are still drawn below it, so anything laid out under
        /// that box (lane B107's 3D spoils tray) must be placed and checked against this, not against the box.
        /// </summary>
        internal UnityEngine.Rect ShownBound
        {
            get
            {
                var box = Root.worldBound;
                for (int i = 0; i < _shownRows && i < _rows.Count; i++)
                {
                    var r = _rows[i].Element.worldBound;
                    if (r.width <= 0f || r.height <= 0f) continue;
                    box = UnityEngine.Rect.MinMaxRect(
                        UnityEngine.Mathf.Min(box.xMin, r.xMin), UnityEngine.Mathf.Min(box.yMin, r.yMin),
                        UnityEngine.Mathf.Max(box.xMax, r.xMax), UnityEngine.Mathf.Max(box.yMax, r.yMax));
                }
                return box;
            }
        }
        /// <summary>
        /// Where the shown rows end, in the parent's coordinates (<see cref="ShownBound"/> before the world matrix).
        /// </summary>
        internal float ContentBottom
        {
            get
            {
                float bottom = Root.layout.yMax;
                for (int i = 0; i < _shownRows && i < _rows.Count; i++)
                    bottom = UnityEngine.Mathf.Max(bottom, Root.layout.y + _rows[i].Element.layout.yMax);
                return bottom;
            }
        }
        /// <summary>Lane B180: row <paramref name="i"/>'s element (classes the list's owner adds), null past the rows.</summary>
        internal VisualElement RowElement(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Element : null;
        /// <summary>Lane B180: row <paramref name="i"/>'s text (after its cursor cell), null past the rows.</summary>
        internal VisualElement RowTextElement(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Text : null;
        /// <summary>Lane B360: row <paramref name="i"/>'s count/owner label (null if never created or past the rows).</summary>
        internal Label RowCountElement(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Count : null;
        /// <summary>Lane B360: row <paramref name="i"/>'s cursor mark, null past the rows.</summary>
        internal VisualElement RowMarkElement(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Mark : null;

        private UnityEngine.Rect[] _cells;
        /// <summary>
        /// Lane B180: each row at its own box in the list (UI points from its top left), as the game draws a list in
        /// columns that its cursor still walks one row a tap (bltz0200's Set Techs); null for the plain list. Unlike
        /// <see cref="SetColumns"/> the walk is unchanged.
        /// </summary>
        internal void SetCells(UnityEngine.Rect[] cells)
        {
            if (cells == null && _cells == null) return;
            _cells = cells;
            float w = 0f, h = 0f;
            if (cells != null)
                foreach (var c in cells) { w = UnityEngine.Mathf.Max(w, c.xMax); h = UnityEngine.Mathf.Max(h, c.yMax); }
            Root.style.position = cells != null ? Position.Relative : StyleKeyword.Null;
            Root.style.width = cells != null ? w : StyleKeyword.Null;
            Root.style.height = cells != null ? h : StyleKeyword.Null;
            for (int i = 0; i < _rows.Count; i++) Cell(_rows[i], i);
        }

        /// <summary>For the checks: whether the rows are placed in cells.</summary>
        internal bool HasCells => _cells != null;

        private void Cell(Row row, int i)
        {
            var e = row.Element.style;
            if (_cells != null && i < _cells.Length)
            {
                var c = _cells[i];
                e.position = Position.Absolute;
                e.left = c.x; e.top = c.y; e.width = c.width; e.height = c.height;
            }
            else
            {
                e.position = StyleKeyword.Null;
                e.left = StyleKeyword.Null; e.top = StyleKeyword.Null;
                Width(row);
                if (float.IsNaN(_rowHeight)) e.height = StyleKeyword.Null; else e.height = _rowHeight;
            }
        }

        /// <summary>
        /// The element a row's parts (its name, cursor, count and whatever is added to it) are children of: for a list
        /// that wraps (<see cref="WrapUnderName"/>) the row's body, where they wrap; else the row.
        /// </summary>
        internal VisualElement RowHost(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Host : null;

        internal string RowText(int i) => (uint)i < (uint)_rows.Count ? _rows[i].Text.text : "";
        internal string RowCount(int i) => (uint)i < (uint)_rows.Count && _rows[i].Count != null && i < _shownRows ? _rows[i].Count.text : "";
        internal int RowIcon(int i) => (uint)i < (uint)_rows.Count && _rows[i].Icon != null && i < _shownRows ? _rows[i].Icon.IconIndex : -1;
        internal bool RowIconShown(int i) => (uint)i < (uint)_rows.Count && _rows[i].Icon != null && i < _shownRows && _rows[i].Icon.Shown;
        internal string RowGearMarkText(int i) => (uint)i < (uint)_rows.Count && _rows[i].GearMark != null && i < _shownRows && _rows[i].GearMark.style.display != DisplayStyle.None ? _rows[i].GearMark.text : "";
        internal bool RowActive(int i) => (uint)i < (uint)_rows.Count && i < _shownRows && _rows[i].Active;
        internal bool RowGreyed(int i) => (uint)i < (uint)_rows.Count && i < _shownRows && _rows[i].Greyed;

        internal MenuList(VisualElement parent, string name, bool horizontal)
        {
            Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            _horizontal = horizontal;
            if (horizontal) Root.style.flexDirection = FlexDirection.Row;
            parent.Add(Root);
        }

        internal void Present(IReadOnlyList<string> text, int cursor, int scope = 0, IReadOnlyList<bool> enabled = null, Action<int, bool> local = null)
            => Present(text, cursor, scope, enabled, local, null, null);

        /// <summary>
        /// As above, with <paramref name="counts"/>: a number right-aligned in each row (an item's count), "" none;
        /// <paramref name="greyed"/>: rows drawn as the game greys them (a locked command); and optional
        /// <paramref name="icons"/>: 2D item icon indices from <see cref="ItemIcons"/> (<c>-1</c> none, lane B121).
        /// </summary>
        internal void Present(IReadOnlyList<string> text, int cursor, int scope, IReadOnlyList<bool> enabled, Action<int, bool> local,
            IReadOnlyList<string> counts, IReadOnlyList<bool> greyed, IReadOnlyList<int> icons = null,
            IReadOnlyList<EquipmentMarks.EquipmentMark> gearMarks = null)
        {
            if (_scope != scope)
            {
                _hovered = -1;
                if (_pointerRow >= 0) { _pointerRow = -1; HoverChanged?.Invoke(-1); }
            }
            if (_scope != scope || (cursor < 0 && AbsoluteCursor < 0)) _intent.Clear();
            _scope = scope;
            _cursor = cursor;
            _local = local;
            _shownRows = text.Count;
            while (_rows.Count < text.Count)
            {
                int i = _rows.Count;
                var row = new Row(Root, i, WrapUnderName);
                row.Text.enableRichText = RichText;
                // A hover picks only when the pointer itself moves (lane B21): rows that move or change under a still
                // pointer (a list opening, a help line growing) send it an enter but no move, so they don't pick.
                row.Element.RegisterCallback<PointerEnterEvent>(e =>
                {
                    if (e.pointerType != PointerType.mouse) return;
                    _pointerRow = i;
                    HoverChanged?.Invoke(i);
                });
                row.Element.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (!HoverSelects || e.pointerType != PointerType.mouse) return;
                    // the same row again picks only when keys moved the game's cursor off it and no walk is under way
                    if (_hovered == i && (_cursor == i || _intent.Target >= 0)) return;
                    _hovered = i;
                    Select(i, false);
                });
                row.Element.RegisterCallback<PointerLeaveEvent>(e =>
                {
                    if (e.pointerType == PointerType.mouse)
                    {
                        if (_hovered == i) _hovered = -1;
                        if (_pointerRow == i) { _pointerRow = -1; HoverChanged?.Invoke(-1); }
                    }
                });
                row.Element.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.pointerType == PointerType.touch && row.Touch < 0) row.Touch = e.pointerId;
                });
                row.Element.RegisterCallback<PointerCancelEvent>(_ => row.Touch = -1);
                row.Element.RegisterCallback<PointerLeaveEvent>(e => { if (row.Touch == e.pointerId) row.Touch = -1; });
                row.Element.RegisterCallback<PointerUpEvent>(e =>
                {
                    if (row.Touch < 0 || e.pointerId != row.Touch) return;
                    row.Touch = -1;
                    Select(i, true);
                    e.StopPropagation();
                });
                row.Element.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.pointerType == PointerType.mouse && e.button == 0) { Select(i, true); e.StopPropagation(); }
                });
                row.Element.RegisterCallback<GeometryChangedEvent>(_ => { if (FitLongLabels) UpdateRowLabelFit(row); });
                row.Text.RegisterCallback<GeometryChangedEvent>(_ => { if (FitLongLabels) VerifyRowLabelFitAfterLayout(row); });
                Width(row);
                if (!float.IsNaN(_rowHeight)) Height(row);
                if (_cells != null) Cell(row, i);
                _rows.Add(row);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                bool shown = i < text.Count;
                Ui.Show(row.Element, shown);
                if (!shown) { row.Active = false; continue; }
                row.Active = enabled == null || enabled[i];
                row.Greyed = greyed != null && i < greyed.Count && greyed[i];
                Ui.Text(row.Text, text[i]);
                int icon = icons != null && i < icons.Count ? icons[i] : -1;
                if (icon >= 0 && row.Icon == null)
                {
                    row.Icon = new ItemIconElement();
                    int textIndex = row.Host.IndexOf(row.Text);
                    if (textIndex >= 0) row.Host.Insert(textIndex, row.Icon);
                    else row.Host.Add(row.Icon);
                }
                if (row.Icon != null) row.Icon.SetIcon(icon);
                var gearMark = gearMarks != null && i < gearMarks.Count ? gearMarks[i] : EquipmentMarks.EquipmentMark.None;
                if (gearMark != EquipmentMarks.EquipmentMark.None && row.GearMark == null)
                {
                    row.GearMark = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                    row.GearMark.AddToClassList("ui-gear-mark");
                    int textIndex = row.Host.IndexOf(row.Text);
                    if (textIndex >= 0) row.Host.Insert(textIndex, row.GearMark);
                    else row.Host.Add(row.GearMark);
                }
                if (row.GearMark != null)
                {
                    bool showMark = gearMark != EquipmentMarks.EquipmentMark.None;
                    Ui.Show(row.GearMark, showMark);
                    if (showMark)
                    {
                        Ui.Text(row.GearMark, EquipmentMarks.EquipmentMarkText.Glyph(gearMark));
                        row.GearMark.EnableInClassList("ui-gear-mark-sale", gearMark == EquipmentMarks.EquipmentMark.ForSale);
                        row.GearMark.EnableInClassList("ui-gear-mark-fav", gearMark == EquipmentMarks.EquipmentMark.Favourite);
                    }
                }
                string count = counts != null && i < counts.Count ? counts[i] : "";
                if (count.Length > 0 && row.Count == null) { row.Count = Ui.Label(row.Host, "ui-count"); }
                if (row.Count != null) { Ui.Text(row.Count, count); Ui.Show(row.Count, count.Length > 0); }
                Ui.Text(row.Mark, i == cursor ? "▸" : "");
                row.Element.EnableInClassList("ui-row-selected", i == cursor);
                row.Element.EnableInClassList("ui-row-disabled", !row.Active || row.Greyed);
                if (FitLongLabels)
                {
                    bool hasIcon = icon >= 0;
                    bool hasGear = gearMark != EquipmentMarks.EquipmentMark.None;
                    if (row.FitText != text[i] || row.FitCount != count || row.FitIcon != hasIcon || row.FitGear != hasGear)
                    {
                        // another name: no size has been found too wide for it
                        if (row.FitText != text[i]) row.FitFloor = LabelFitTier.Normal;
                        row.FitText = text[i];
                        row.FitCount = count;
                        row.FitIcon = hasIcon;
                        row.FitGear = hasGear;
                        UpdateRowLabelFit(row);
                    }
                }
            }
        }

        private static float SiblingOuterWidth(VisualElement el, float minFallback)
        {
            if (el == null || el.style.display.value == DisplayStyle.None) return 0f;
            float w = el.layout.width;
            if (!float.IsFinite(w) || w <= 0.1f) w = minFallback;
            float ml = el.resolvedStyle.marginLeft;
            float mr = el.resolvedStyle.marginRight;
            if (float.IsFinite(ml)) w += ml;
            if (float.IsFinite(mr)) w += mr;
            return w;
        }

        private void UpdateRowLabelFit(Row row) => UpdateRowLabelFit(row, out _);

        /// <summary>As above; <paramref name="room"/>: the room the name has beside its cursor (NaN: none found).</summary>
        private void UpdateRowLabelFit(Row row, out float room)
        {
            room = float.NaN;
            string labelText = row.Text.text;
            if (string.IsNullOrEmpty(labelText))
            {
                if (row.FitTier != LabelFitTier.Normal) ApplyFit(row, LabelFitTier.Normal);
                return;
            }
            float avail = NameRoom(row);
            if (float.IsNaN(avail)) return;
            room = avail;

            float baseW = BaseWidth(row, labelText);
            // nothing to measure with yet (no label of the list has its style): the name's next layout asks again
            if (!(baseW > 0f)) return;
            var want = BattleListRowFit.ChooseTier(avail, baseW, BattleListRowFit.BaseFontSize, labelText.Length);
            // a size the layout found too wide for this name in this room is not given to it again while the
            // room is the same (Row.FitFloor)
            if (want < row.FitFloor && FoundInTheSameRoom(row, avail)) want = row.FitFloor;
            if (want != row.FitTier) ApplyFit(row, want);
        }

        /// <summary>
        /// A name's width at the full size and no letter-spacing, as <see cref="BattleListRowFit.ChooseTier"/> sizes
        /// the sizes from: one number for a name in a list, whatever size its row shows it at. Every name is
        /// measured on <see cref="_measure"/>. Measured on the row's own label, at whatever size it showed its
        /// name, a name did not scale alike from size to size (one of 28 letters: 330 px wide at 22 px, 331 at
        /// 18, 344 at 13.5), so the fit's answer changed with the size it was asked from; and a row's shape
        /// changes with its size, which asks the fit again. A name whose two answers differed took its row from
        /// its short shape to its tall one and back on every layout pass for good (lane B441's review: names no
        /// game data has, at UI 85 % and 150 %). Where the measuring label has no style yet (a list's first
        /// layout), the row's own label stands in, as before; where neither has a width there is none, and no
        /// size is chosen: measured as nothing there, every row of a new list was first set to the two-line
        /// size, and set right one layout later (the lane's review).
        /// </summary>
        private float BaseWidth(Row row, string text)
        {
            if (_measure == null) MakeMeasure();
            else HomeMeasure();
            float size = _measure.resolvedStyle.fontSize;
            // its style is not computed yet: it was made in this very update, at a list's first layout
            bool unstyled = _measure.panel == null || !float.IsFinite(size)
                || System.Math.Abs(size - BattleListRowFit.BaseFontSize) > .01f;
            if (!unstyled)
                return _measure.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined).x;
            float own = row.Text.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).x;
            // a new list's rows show their names at the full size, so their own labels give the same number;
            // where neither label has a width yet there is none (0)
            return own > 0f ? BattleListRowFit.NormalizeWidthToBase(row.Text, row.FitTier, own, text.Length) : 0f;
        }

        /// <summary>Makes <see cref="_measure"/>: a row's name label as to its font, and nothing else.</summary>
        private void MakeMeasure()
        {
            var label = new Label
            {
                name = "label-measure", pickingMode = PickingMode.Ignore, enableRichText = RichText,
            };
            label.AddToClassList("ui-copy");
            label.AddToClassList("ui-row-label");
            label.style.position = Position.Absolute;
            label.style.visibility = Visibility.Hidden;
            label.style.fontSize = BattleListRowFit.BaseFontSize;
            label.style.letterSpacing = 0f;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            _measure = label;
            HomeMeasure();
        }

        /// <summary>
        /// Keeps <see cref="_measure"/> beside <see cref="Root"/>, never inside it (lane B486, build 220: the owner's
        /// battle grids drew every row as tall as the whole grid). A child of a list's <see cref="Root"/> takes part in
        /// its layout even when it is absolutely placed: in a wrapping grid (<see cref="SetColumns"/>) it made every
        /// row as tall as the grid, 98 px against 48 px at 631x1343 and UI 75 %, and hiding or removing it gave the
        /// rows back their height. The label only needs the rows' font, which a sibling of <see cref="Root"/> inherits
        /// alike. A list that is not in a parent yet keeps it in its own box until it is.
        /// </summary>
        private void HomeMeasure()
        {
            var home = Root.parent ?? Root;
            if (_measure.parent != home) home.Add(_measure);
        }

        /// <summary>
        /// The room a row's name has beside its cursor, as the fit takes it: the row's inner width less what its
        /// shown parts take on the name's line and the name's own margins and padding. NaN where the row has none
        /// (not laid out, or nothing to spare).
        /// </summary>
        private float NameRoom(Row row)
        {
            string labelText = row.Text.text;
            float rowInner = row.Element.contentRect.width;
            if (string.IsNullOrEmpty(labelText) || !float.IsFinite(rowInner) || rowInner <= 1f
                || row.Text.panel == null)
                return float.NaN;

            float used = SiblingOuterWidth(row.Mark, 22f);
            // a wrapping row (<see cref="WrapUnderName"/>) sends these under the name when they have no room beside it
            if (!WrapUnderName && row.Icon != null && row.Icon.style.display.value != DisplayStyle.None)
                used += SiblingOuterWidth(row.Icon, 24f);
            if (!WrapUnderName && row.GearMark != null && row.GearMark.style.display.value != DisplayStyle.None)
                used += SiblingOuterWidth(row.GearMark, 25f);
            if (!WrapUnderName && row.Count != null && row.Count.style.display.value != DisplayStyle.None)
            {
                float cw = row.Count.layout.width;
                if (!float.IsFinite(cw) || cw <= 0.1f) cw = 0f;
                string ct = row.Count.text;
                if (!string.IsNullOrEmpty(ct))
                {
                    float measuredC = row.Count.MeasureTextSize(ct, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                    float pl = row.Count.resolvedStyle.paddingLeft, pr = row.Count.resolvedStyle.paddingRight;
                    if (float.IsFinite(pl)) measuredC += pl;
                    if (float.IsFinite(pr)) measuredC += pr;
                    if (measuredC > cw) cw = measuredC;
                }
                float mr = row.Count.resolvedStyle.marginRight;
                if (float.IsFinite(mr)) cw += mr;
                used += cw + 4f; // small breathing gap between name and count
            }

            float textExtra = 0f;
            float tml = row.Text.resolvedStyle.marginLeft, tmr = row.Text.resolvedStyle.marginRight;
            float tpl = row.Text.resolvedStyle.paddingLeft, tpr = row.Text.resolvedStyle.paddingRight;
            if (float.IsFinite(tml)) textExtra += tml;
            if (float.IsFinite(tmr)) textExtra += tmr;
            if (float.IsFinite(tpl)) textExtra += tpl;
            if (float.IsFinite(tpr)) textExtra += tpr;

            float avail = rowInner - used - textExtra;
            return avail <= 1f ? float.NaN : avail;
        }

        /// <summary>
        /// Whether a row's name has the room a step down was found at (<see cref="Row.FitFloor"/>): there the size that
        /// was too wide for it is too wide still.
        /// </summary>
        private static bool FoundInTheSameRoom(Row row, float room) =>
            UnityEngine.Mathf.Abs(room - row.FitFloorRoom) <= .5f;

        /// <summary>
        /// Shows <paramref name="tier"/> on a row's name. The layout keeps the row's old size until the styles are computed
        /// again (the next layout), so <see cref="FitIsStale"/> holds until then.
        /// </summary>
        private static void ApplyFit(Row row, LabelFitTier tier)
        {
            row.FitTier = tier;
            BattleListRowFit.ApplyTier(row.Text, tier);
            row.Body?.EnableInClassList(BodyTallClass, tier == LabelFitTier.TwoLine);
        }

        /// <summary>
        /// Whether a tier was applied since the styles were last computed: the name still measures at its old size, and a
        /// decision taken from that would step down once more for the same lack of room (lane B441). Told by the size the
        /// label shows against its tier's own. Told by the size at the last applying (as the lane told it), a row whose
        /// size was applied twice over with the same size showing (a present that sets one text and at once the same text
        /// again) passed as still waiting for its styles for good, and its check after the layout never came: at UI
        /// 100 % the game's longest Japanese name stayed at 20 px in a room 2 px narrower (lane B441's review).
        /// </summary>
        private static bool FitIsStale(Row row)
        {
            float size = row.Text.resolvedStyle.fontSize;
            return !float.IsFinite(size) || System.Math.Abs(size - BattleListRowFit.FontSizeOf(row.FitTier)) > .01f;
        }

        /// <summary>
        /// After a layout: a name the fit finds room for but the layout cuts all the same (its sizes are an estimate
        /// of the font's) steps down one tier, and keeps that tier (<see cref="StepDown"/>).
        /// </summary>
        private void VerifyRowLabelFitAfterLayout(Row row)
        {
            if (row.FitTier >= LabelFitTier.TwoLine || row.Text.panel == null) return;
            string labelText = row.Text.text;
            if (string.IsNullOrEmpty(labelText)) return;
            float cw = row.Text.contentRect.width;
            float room = float.NaN;
            // lane B441: in a row that wraps (<see cref="WrapUnderName"/>) the name has a whole line to itself: whether it
            // is cut is told by its own width against the room the fit takes (beside its cursor alone), not by the width
            // the layout last gave its label. The fit is asked first, by that room, with the layout as laid out.
            if (WrapUnderName)
            {
                var shown = row.FitTier;
                UpdateRowLabelFit(row, out room);
                if (row.FitTier != shown || FitIsStale(row)) return;
                cw = room;
            }
            if (!float.IsFinite(cw) || cw <= 1f) return;
            float needed = row.Text.MeasureTextSize(labelText, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).x;
            if (needed > cw + 0.5f) StepDown(row, room);
        }

        /// <summary>
        /// Steps a row's name down one size and notes it as the least size the fit gives this name in this room
        /// (<see cref="Row.FitFloor"/>). Without the note the fit, asked again once the row's shape had changed,
        /// named the size the layout just found too wide, and the row changed shape on every layout pass for
        /// good (lane B441's review). <paramref name="room"/>: the room the size was found too wide for (NaN:
        /// the room as the fit takes it now).
        /// </summary>
        private void StepDown(Row row, float room)
        {
            row.FitFloor = (LabelFitTier)((int)row.FitTier + 1);
            row.FitFloorRoom = float.IsFinite(room) ? room : NameRoom(row);
            ApplyFit(row, row.FitFloor);
        }

        /// <summary>Walks the game cursor directly to <paramref name="gameRow"/> (used by favourites-first layout navigation).</summary>
        internal void SelectGameRow(int gameRow, bool confirm)
        {
            SelectGameRow(gameRow, confirm, UnityEngine.Time.realtimeSinceStartupAsDouble);
        }

        internal void SelectGameRow(int gameRow, bool confirm, double now)
        {
            if (gameRow < 0 || !Drives) return;
            if (!confirm && _intent.ConfirmPending) return;
            _attempts = 0; _stalls = 0; _distance = -1;
            _lastRequest = _lastProgress = now;
            _walk.Begin(); // lane B476: one move of the player's
            Jump.Begin(false);
            _intent.Set(gameRow, confirm);
        }

        internal void Select(int row, bool confirm)
        {
            if ((uint)row >= _rows.Count || !_rows[row].Active) return;
            if (confirm && _rows[row].Greyed) confirm = false;
            if (_local != null) { _local(row, confirm); return; }
            int current = AbsoluteCursor >= 0 ? AbsoluteCursor : (_cursor < 0 ? -1 : Base + _cursor);
            if (current < 0 || !confirm && _intent.ConfirmPending || !Drives) return;
            _attempts = 0; _stalls = 0; _distance = -1;
            _lastRequest = _lastProgress = UnityEngine.Time.realtimeSinceStartupAsDouble;
            int target = GameRows != null ? (row < GameRows.Length ? GameRows[row] : -1) : row;
            if (target < 0) return;
            _walk.Begin(); // lane B476: one move of the player's
            Jump.Begin(confirm); // a click; the pointer passing over the rows walks and sounds as it did
            _intent.Set(Base + target, confirm);
        }

        /// <summary>
        /// Lays the rows out as the game's grid: <paramref name="columns"/> cells a line, wrapping, so the keys move
        /// over them as they move the game's cursor (1: one row a line, walked a row a tap, a tap that goes the wrong
        /// way ends the walk). 0: a plain list.
        /// </summary>
        internal void SetColumns(int columns)
        {
            if (columns < 1) columns = 0;
            if (columns == _columns || _horizontal) return;
            _columns = columns;
            bool grid = columns > 1;
            Root.style.flexDirection = grid ? FlexDirection.Row : StyleKeyword.Null;
            Root.style.flexWrap = grid ? Wrap.Wrap : StyleKeyword.Null;
            Root.EnableInClassList("ui-grid", grid);
            foreach (var row in _rows) Width(row);
        }

        private void Width(Row row) =>
            row.Element.style.width = _columns > 1 ? new Length(100f / _columns, LengthUnit.Percent) : StyleKeyword.Null;

        /// <summary>Whether the list is on screen with a row to click (the cursor shows while one is: <see cref="CursorPolicy"/>).</summary>
        internal bool Shown
        {
            get
            {
                if (_shownRows == 0 || !Root.visible || Root.panel == null) return false;
                for (var ancestor = Root; ancestor != null; ancestor = ancestor.parent)
                    if (ancestor.style.display.value == DisplayStyle.None || !ancestor.visible) return false;
                // The Esc menu hides by moving its layer off screen (PauseView.Shown), not by display: a list whose box
                // is outside the panel isn't shown either (the test-box UX check, 2026-12-04).
                return OnScreen(Root.worldBound, Root.panel.visualTree.worldBound);
            }
        }

        /// <summary>Whether a list's box overlaps the panel's (a box moved off screen, or an empty one, doesn't).</summary>
        internal static bool OnScreen(UnityEngine.Rect box, UnityEngine.Rect panel) =>
            box.width > 0 && box.height > 0 && box.Overlaps(panel);

        internal void Pump(GameHost host, double now, bool blocked)
        {
            if (!Root.visible || Root.panel == null) { _intent.Clear(); return; }
            for (var ancestor = Root; ancestor != null; ancestor = ancestor.parent)
                if (ancestor.style.display.value == DisplayStyle.None) { _intent.Clear(); return; }
            if (host.View.Current is not { } state) return;
            int scan = NextPumpScan(state.Update, now, blocked, out bool quiet);
            if (scan != 0) host.TapUpdates(scan, 2, quiet);
        }

        /// <summary>Computes the next scan code for an active walk (progress-based timeout so long gear lists never time out mid-walk).</summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        internal int NextPumpScan(uint update, double now, bool blocked) =>
            NextPumpScan(update, now, blocked, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        internal int NextPumpScan(uint update, double now, bool blocked, out bool quiet)
        {
            quiet = false;
            int rowCap = Total > 0 && Total < 1000 ? Math.Max(_shownRows, Total) : _shownRows;
            if (blocked || (RingWrap ? WalkTimedOut(now, _lastRequest, _lastProgress, true) : now - _lastRequest > 4)
                || _attempts > Math.Max(16, 2 * rowCap) || !Drives)
            { _intent.Clear(); return 0; }
            // Wait for the press and its release to be sampled before calculating another
            // step from the authoritative cursor. Do not enqueue duplicate moves on a slow frame.
            if (_waiting && unchecked(update - _sentAt) < 5) return 0;
            _waiting = false;
            if (Jump.Answering(update)) return 0;
            int current = AbsoluteCursor >= 0 ? AbsoluteCursor : (_cursor < 0 ? -1 : Base + _cursor);
            _walk.Observe(current); // lane B476
            if (_intent.Target >= 0 && current >= 0 && Jump.Carries(GameMenu, _intent.Target, current)) return 0;
            if (_columns > 0 && _intent.Target >= 0 && current >= 0)
            {
                // Each tap is planned again from the game's cursor. One that took the cursor further from the row
                // asked for means the layout isn't the game's: give up rather than swing (re-asked by the next pick).
                int distance = _intent.Distance(current, _columns);
                if (_distance >= 0 && distance > _distance) { WrongWays++; _intent.Clear(); _distance = -1; return 0; }
                // Progress toward target refreshes the stall clock so walking 30+ rows in a reordered gear list succeeds.
                if (_distance >= 0 && distance < _distance) { _stalls = 0; _lastRequest = now; }
                // a tap the game didn't take (a window still opening) is sent again a few times
                if (_distance >= 0 && distance == _distance && distance > 0 && ++_stalls > 6) { _intent.Clear(); _distance = -1; return 0; }
                _distance = distance;
            }
            else if (RingWrap && _intent.Target >= 0 && current >= 0)
            {
                int wrapCount = Total < int.MaxValue ? Total : _shownRows;
                int distance = _intent.WrapDistance(current, wrapCount);
                if (_distance >= 0 && distance < _distance) { _lastProgress = now; _stalls = 0; }
                if (_distance >= 0 && distance > _distance) { WrongWays++; _intent.Clear(); _distance = -1; return 0; }
                if (_distance >= 0 && distance == _distance && distance > 0 && ++_stalls > 6) { _intent.Clear(); _distance = -1; return 0; }
                _distance = distance;
            }
            int scan = _columns > 0
                ? _intent.Next(current, _columns, Total)
                : RingWrap
                    ? _intent.NextWrap(current, Total < int.MaxValue ? Total : _shownRows, _horizontal)
                    : _intent.Next(current, _horizontal);
            if (scan == 0) { _distance = -1; return 0; }
            if (scan == 0x1c) Confirms++;
            _attempts++;
            _sentAt = update;
            _waiting = true;
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        private sealed class Row
        {
            internal readonly VisualElement Element;
            /// <summary>
            /// Where the row's parts lie when the list wraps (<see cref="WrapUnderName"/>): a body that wraps, holding the
            /// height of a row of one line whatever its lines add up to (the stylesheet sizes it; lane B441). The layout
            /// counts a wrapping element's min-height on every line of it (a two-line row came out twice as tall), so the
            /// height is the body's own, not a min-height.
            /// </summary>
            internal readonly VisualElement? Body;
            /// <summary>The element the row's parts are children of: <see cref="Body"/> where there is one, else the row.</summary>
            internal VisualElement Host => Body ?? Element;
            internal readonly Label Mark, Text;
            internal ItemIconElement Icon;
            internal Label GearMark;
            internal Label Count;
            internal bool Active, Greyed;
            internal int Touch = -1;
            internal string FitText = "", FitCount = "";
            internal bool FitIcon, FitGear;
            internal LabelFitTier FitTier;
            /// <summary>
            /// The size a step down after the layout (<see cref="VerifyRowLabelFitAfterLayout"/>) took this row's name
            /// to, with the room it was found at: the fit gives the name no larger size while the room is the same
            /// (<see cref="FoundInTheSameRoom"/>). Another name starts with none.
            /// </summary>
            internal LabelFitTier FitFloor;
            internal float FitFloorRoom;
            internal Row(VisualElement parent, int index, bool wrapped)
            {
                Element = new VisualElement { name = "row-" + index };
                Element.AddToClassList("ui-row");
                parent.Add(Element);
                if (wrapped)
                {
                    Body = new VisualElement { name = "row-body", pickingMode = PickingMode.Ignore };
                    Body.AddToClassList("ui-row-body");
                    Element.Add(Body);
                }
                Mark = Ui.Label(Host, "ui-cursor");
                Text = Ui.Label(Host);
                Text.AddToClassList("ui-row-label");
            }
        }
    }
}
