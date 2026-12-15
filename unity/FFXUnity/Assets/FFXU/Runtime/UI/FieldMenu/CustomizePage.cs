// FFXU (lane B211, aeon-pages): Triangle › Customize as a styled page (lane B196 drew it as a plain list).
#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Customize (<c>MainMask</c> bit 9, <c>TkMenuCtrlKaizou</c>): the gear list with each piece's name, its
    /// abilities as dots (● an ability, ○ an empty slot) and who wears it; the selected piece as a card of its slots
    /// (a line a slot, "· empty slot" for a free one, then how many are free or why the game won't customize it), which
    /// fills the right column beside the gear list and the left column while the piece's abilities are open on the
    /// right, each with the item and count it costs, how many the party has and whether that is enough; and lane B80's
    /// comparison (the piece now against the piece with the highlighted ability). Clicks go through the game's own taps;
    /// the Customize tutorial (Guadosalam) runs this section under slot 0x16 and the page draws it the same way.
    /// </summary>
    internal sealed class CustomizePage : ExtraStyledPage
    {
        public override int Bit => ExtraMenusState.SlotCustomize;
        public override string Title => "Customize";

        private readonly CustomizeModel _model = new();
        private readonly Label _pieceKind, _pieceMark, _pieceCelestial, _pieceEquipped, _pieceName, _piecePrice, _pieceWearer, _pieceStatus;
        private readonly VisualElement _piece;
        private readonly VisualElement[] _slotRows = new VisualElement[4];
        private readonly Label[] _cells = new Label[4];
        private readonly VisualElement _costCard;
        private readonly Label _costTitle, _costLine, _costHave;
        private readonly ExtraRowList _gear, _abilities;
        private readonly VisualElement _lower, _compare, _compareNames;
        private readonly Label _compareWornName, _compareSelName;
        private readonly Label[] _compareWorn = new Label[GearCompareModel.Rows], _compareSel = new Label[GearCompareModel.Rows];
        private readonly StringBuilder _sb = new();
        /// <summary>The least height given to the slots card (<see cref="FitBoard"/>); -1 until it is laid out.</summary>
        private float _boardFloor = -1f;

        internal CustomizeModel Model => _model;
        internal ExtraRowList GearList => _gear;
        internal ExtraRowList AbilityList => _abilities;
        internal bool CompareShown => _compare.style.display != DisplayStyle.None;
        /// <summary>The compare's row of the two names (for the checks).</summary>
        internal VisualElement CompareNames => _compareNames;
        /// <summary>The piece's slots, for the checks: the card, and how many slot lines it shows.</summary>
        internal VisualElement Board => _piece;
        internal int SlotRowsShown
        {
            get { int n = 0; foreach (var row in _slotRows) if (row.style.display != DisplayStyle.None) n++; return n; }
        }

        internal CustomizePage(VisualElement safe, Ui? ui) : base(safe, "customize")
        {
            Panel.AddToClassList("xm-customize");
            // left: the gear list while it has the input
            _gear = new ExtraRowList(LeftColumn, "customize-gear", OnRow, SetHover, ClearHover, Invalidate);

            // the piece's slots: one card the height of its column. It starts in the right column, beside the gear list
            // (the hovered row's piece, else the game's cursor's); Apply moves it to the left column while the piece's
            // abilities are open on the right
            _piece = Box(RightColumn, "equip-card");
            _piece.AddToClassList("equip-slot-card");
            _piece.AddToClassList("xm-board");
            var head = Box(_piece, "equip-slot-head");
            _pieceKind = Ui.Label(head, "equip-slot-kind", "");
            _pieceMark = Ui.Label(head, "ui-gear-mark", "");
            Ui.Show(_pieceMark, false);
            _pieceCelestial = Ui.Label(head, "equip-slot-celestial", "CELESTIAL");
            Ui.Show(_pieceCelestial, false);
            _pieceEquipped = Ui.Label(head, "equip-row-badge", "Equipped");
            _pieceEquipped.AddToClassList("equip-badge-equipped");
            _pieceEquipped.AddToClassList("xm-slot-equipped");
            Ui.Show(_pieceEquipped, false);
            _pieceWearer = Ui.Label(head, "equip-slot-count", "");
            _pieceName = Ui.Label(_piece, "equip-slot-name", "");
            _piecePrice = Ui.Label(_piece, "xm-board-price", "");
            Ui.Show(_piecePrice, false);
            var slots = Box(_piece, "xm-slots");
            for (int i = 0; i < 4; i++)
            {
                _slotRows[i] = Box(slots, "xm-slot");
                Ui.Label(_slotRows[i], "xm-slot-mark", (i + 1).ToString());
                _cells[i] = Ui.Label(_slotRows[i], "xm-slot-text", "");
            }
            Box(_piece, "xm-board-space");
            _pieceStatus = Ui.Label(_piece, "xm-board-status", "");
            // the card is as tall as the lists' column once either is laid out
            _piece.RegisterCallback<GeometryChangedEvent>(FitBoard);
            LeftColumn.RegisterCallback<GeometryChangedEvent>(FitBoard);
            RightColumn.RegisterCallback<GeometryChangedEvent>(FitBoard);

            // right: the abilities the piece can take, the cost and the comparison
            _abilities = new ExtraRowList(RightColumn, "customize-abilities", OnRow, SetHover, ClearHover, Invalidate);
            _lower = Box(RightColumn, "equip-lower");
            _costCard = Box(_lower, "equip-card");
            _costCard.AddToClassList("xm-cost");
            _costTitle = Ui.Label(_costCard, "equip-slot-name", "");
            _costLine = Ui.Label(_costCard, "xm-cost-line", "");
            _costHave = Ui.Label(_costCard, "xm-cost-have", "");
            _compare = Box(_lower, "equip-card");
            _compare.AddToClassList("equip-compare");
            var cmpHead = Box(_compare, "equip-compare-head");
            Ui.Label(cmpHead, "equip-compare-title", "COMPARE");
            // three rows of two columns: the heads, the names, the ability cells. The names share a row, so each is as
            // tall as the longer one wrapped ("Serum Ring + Fire Strike") and the cells below stay level
            const string worn = "equip-cmp-col-worn", selected = "equip-cmp-col-sel";
            var heads = Box(_compare, "equip-compare-cols");
            Ui.Label(CmpCell(heads, worn), "equip-cmp-head", "Now");
            Ui.Label(CmpCell(heads, selected), "equip-cmp-head", "After");
            _compareNames = Box(_compare, "equip-compare-cols");
            _compareNames.AddToClassList("xm-cmp-names");
            _compareWornName = Ui.Label(CmpCell(_compareNames, worn), "equip-cmp-name", "");
            _compareSelName = Ui.Label(CmpCell(_compareNames, selected), "equip-cmp-name", "");
            var cellRows = Box(_compare, "equip-compare-cols");
            var wornCells = CmpCell(cellRows, worn);
            var selectedCells = CmpCell(cellRows, selected);
            for (int i = 0; i < GearCompareModel.Rows; i++)
            {
                _compareWorn[i] = Ui.Label(wornCells, "equip-cmp-row", "");
                _compareSel[i] = Ui.Label(selectedCells, "equip-cmp-row", "");
            }
            Ui.Show(_compare, false);
            Ui.Show(_costCard, false);
        }

        /// <summary>
        /// The slots card is at least as tall as the column the lists are in. That column sets the row's height and
        /// the card's own column is only stretched to it afterwards, so a card that grows keeps the height of its own
        /// lines; whenever the card or either column is laid out, the card takes the lists' height as its least height.
        /// <see cref="Apply"/> clears it when the card changes column.
        /// </summary>
        private void FitBoard(GeometryChangedEvent _)
        {
            VisualElement lists = _piece.parent == LeftColumn ? RightColumn : LeftColumn;
            float h = lists.layout.height;
            if (!(h > 1f) || System.Math.Abs(h - _boardFloor) < 0.5f) return;
            _boardFloor = h;
            _piece.style.minHeight = h;
        }

        /// <summary>One of the compare's two columns (half the width; the left one has the divider on its right).</summary>
        private static VisualElement CmpCell(VisualElement row, string side)
        {
            var col = Box(row, "equip-cmp-col");
            col.AddToClassList(side);
            return col;
        }

        protected override int ScrollKey => _gear.Scroll * 1024 + _abilities.Scroll;
        protected override int ExtraRebuildKey => (MarksOverride ?? EquipmentMarksStore.Current).Version;

        /// <summary>EditMode override: draws with an isolated mark store instead of <see cref="EquipmentMarksStore.Current"/>.</summary>
        internal EquipmentMarksStore? MarksOverride;

        protected override void Apply(Snapshot s, IExtraMenusText text, string help)
        {
            var st = State;
            _model.Build(st, s, text, Hover, help, st.Tutorial, MarksOverride);
            var m = _model;
            bool list = m.Focus == ExtraMenusState.FocusCustomizeList;
            Panel.EnableInClassList("xm-customize-gear", !list);
            Ui.Text(TitleLabel, m.PieceName.Length > 0 && list ? $"{Title} / {m.PieceName}" : Title);
            // the gear list: the game's rows while it has the input; the piece alone while its abilities are open
            Ui.Show(_gear.Root, !list);
            if (!list) _gear.Apply("Gear", m.Gear, "No gear to customize");
            // the piece's slots fill the column the list isn't in
            VisualElement column = list ? LeftColumn : RightColumn;
            if (_piece.parent != column)
            {
                if (list) LeftColumn.Add(_piece);
                else RightColumn.Insert(0, _piece);
                // the other page's least height would hold the row open: the card is measured afresh (FitBoard follows)
                _piece.style.minHeight = StyleKeyword.Undefined;
                _boardFloor = -1f;
            }
            Ui.Text(_pieceKind, m.PieceKind);
            Ui.Show(_pieceKind, m.PieceKind.Length > 0);
            bool hasPieceMark = m.PieceMark != EquipmentMark.None;
            Ui.Show(_pieceMark, hasPieceMark);
            if (hasPieceMark)
            {
                Ui.Text(_pieceMark, EquipmentMarkText.Glyph(m.PieceMark));
                _pieceMark.EnableInClassList("ui-gear-mark-sale", m.PieceMark == EquipmentMark.ForSale);
                _pieceMark.EnableInClassList("ui-gear-mark-fav", m.PieceMark == EquipmentMark.Favourite);
            }
            Ui.Show(_pieceCelestial, m.PieceCelestial);
            Ui.Show(_pieceEquipped, m.PieceEquipped);
            Ui.Text(_pieceName, m.PieceName.Length > 0 ? m.PieceName : "—");
            Ui.Text(_piecePrice, m.PiecePrice);
            Ui.Show(_piecePrice, m.PiecePrice.Length > 0);
            Ui.Text(_pieceWearer, m.PieceWearer);
            Ui.Show(_pieceWearer, m.PieceWearer.Length > 0);
            for (int i = 0; i < 4; i++)
            {
                string c = m.PieceCells[i] ?? "";
                Ui.Show(_slotRows[i], c.Length > 0);
                if (c.Length == 0) continue;
                Ui.Text(_cells[i], c == "—" ? "· empty slot" : c);
                _cells[i].EnableInClassList("equip-slot-ab-empty", c == "—");
            }
            Ui.Text(_pieceStatus, m.PieceStatus);
            Ui.Show(_pieceStatus, m.PieceStatus.Length > 0);
            Ui.Show(_abilities.Root, list);
            // the cost and the compare sit under the abilities. An empty lower box keeps a least height of 150 px,
            // which would hold the row open under the slots card
            Ui.Show(_lower, list);
            if (list) _abilities.Apply("Abilities", m.Abilities, "Nothing to add");
            bool cost = list && m.CostTitle.Length > 0;
            Ui.Show(_costCard, cost);
            if (cost)
            {
                Ui.Text(_costTitle, m.CostTitle);
                Ui.Text(_costLine, m.CostLine);
                Ui.Text(_costHave, m.CostHave);
                _costHave.EnableInClassList("equip-stat-down", m.CostShort);
                _costHave.EnableInClassList("equip-stat-up", !m.CostShort && m.CostLine.Length > 0);
            }
            bool compare = list && m.CompareShown;
            Ui.Show(_compare, compare);
            if (compare)
            {
                Ui.Text(_compareWornName, m.CompareWornName);
                Ui.Text(_compareSelName, m.CompareSelectedName);
                for (int i = 0; i < GearCompareModel.Rows; i++)
                {
                    Cell(_compareWorn[i], m.CompareWorn[i], m.CompareModel.Worn[i].Mark);
                    Cell(_compareSel[i], m.CompareSelected[i], m.CompareModel.Selected[i].Mark);
                }
            }
            SetFooter(m.Help, m.Hint);
        }

        private static void Cell(Label label, string text, GearCompareModel.Mark mark)
        {
            Ui.Text(label, text.Length > 0 ? text : " ");
            label.EnableInClassList("equip-cmp-added", mark == GearCompareModel.Mark.Added);
            label.EnableInClassList("equip-cmp-dropped", mark == GearCompareModel.Mark.Dropped);
            label.EnableInClassList("equip-cmp-empty", mark == GearCompareModel.Mark.EmptySlot);
        }

        protected override string Describe()
        {
            var m = _model;
            _sb.Clear();
            _sb.Append(TitleLabel.text).Append(" | ").Append(m.Help.Replace("\n", " / ")).Append(" | ");
            var rows = m.Focus == ExtraMenusState.FocusCustomizeList ? m.Abilities : m.Gear;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) _sb.Append(" ; ");
                _sb.Append(rows[i].Name);
                if (!string.IsNullOrEmpty(rows[i].Detail)) _sb.Append(' ').Append(rows[i].Detail);
                if (!string.IsNullOrEmpty(rows[i].Price)) _sb.Append(' ').Append(rows[i].Price);
                if (rows[i].Equipped) _sb.Append(" [E]");
                if (!string.IsNullOrEmpty(rows[i].Badge)) _sb.Append(' ').Append(rows[i].Badge);
            }
            if (m.CostLine.Length > 0) _sb.Append(" | cost ").Append(m.CostLine).Append(' ').Append(m.CostHave);
            return _sb.ToString();
        }

        protected override void OnHidden()
        {
            _gear.Reset();
            _abilities.Reset();
        }

        private void OnRow(int gameIndex)
        {
            if (!Open || !State.Open) return;
            Driver.ClickRow(gameIndex, Situation, Now);
        }

        /// <summary>For the self-test: a click on a row as the pointer would.</summary>
        internal void ClickRowForTest(int gameIndex) => OnRow(gameIndex);
    }
}
