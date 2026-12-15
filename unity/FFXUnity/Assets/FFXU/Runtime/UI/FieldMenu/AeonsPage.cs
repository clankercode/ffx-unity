// FFXU (lane B211, aeon-pages): Triangle › Aeons as a styled page (lane B196 drew it as a plain list).
#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Aeons (<c>MainMask</c> bit 7, <c>TkMenuCtrlSummon</c>): the aeon shown as its posed 3D model, large,
    /// beside its stats, commands and Overdrive; the game's three views (Status, Abilities, Attributes) as tabs; the
    /// aeon roster, or the open view's list with the highlighted row's sphere, count and what the party has; rows the
    /// aeon can't grow greyed (the record's <c>GrowMask</c>). The model falls back to the aeon's initial when its export
    /// is missing. Clicks go through the game's own taps (<see cref="ExtraMenusDriver"/>); the aeon-skill tutorial after
    /// Belgemine runs this section under slot 0x16 and the page draws it the same way.
    /// </summary>
    internal sealed class AeonsPage : ExtraStyledPage
    {
        internal const int ModelSize = 256;

        public override int Bit => ExtraMenusState.SlotAeons;
        public override string Title => "Aeons";

        private readonly AeonsModel _model = new();
        private readonly Button[] _tabs = new Button[AeonsModel.Tabs];
        private VisualElement _tabBar = null!;
        private readonly VisualElement _tile;
        private readonly Image _image;
        private readonly Label _initial, _missing, _name, _gauge;
        private readonly Label[] _statNames = new Label[ExtraMenusState.Stats], _statValues = new Label[ExtraMenusState.Stats];
        private readonly Label _commandsTitle, _commands, _overdrivesTitle, _overdrives;
        private readonly ExtraRowList _list;
        private readonly VisualElement _cost;
        private readonly Label _costTitle, _costLine, _costHave;
        private EnemyModelPreview? _preview;
        private ushort _modelId;
        private readonly StringBuilder _sb = new();

        internal AeonsModel Model => _model;
        internal ExtraRowList List => _list;
        internal Button TabButton(int i) => _tabs[i];
        /// <summary>For the checks: "model", "initial" or "" (none), what the tile shows.</summary>
        internal string TileKind { get; private set; } = "";
        internal EnemyModelPreview? Preview => _preview;

        internal AeonsPage(VisualElement safe, Ui? ui) : base(safe, "aeons")
        {
            Panel.AddToClassList("xm-aeons");
            // left: the aeon (model, name, gauge, stats, commands, Overdrive)
            var card = Box(LeftColumn, "equip-card");
            card.AddToClassList("xm-aeon-card");
            var top = Box(card, "xm-aeon-top");
            _tile = Box(top, "xm-model");
            _initial = Ui.Label(_tile, "xm-initial", "");
            _image = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _image.AddToClassList("xm-model-image");
            _tile.Add(_image);
            _missing = Ui.Label(_tile, "xm-model-missing", "No model");
            Ui.Show(_missing, false);
            var who = Box(top, "xm-aeon-who");
            _name = Ui.Label(who, "equip-member-name", "");
            _gauge = Ui.Label(who, "xm-gauge", "");
            var grid = Box(card, "equip-stats-grid");
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                var cell = Box(grid, "equip-stat-cell");
                _statNames[k] = Ui.Label(cell, "equip-stat-label", "");
                _statValues[k] = Ui.Label(cell, "equip-stat-value", "");
            }
            var lists = Box(LeftColumn, "equip-card");
            lists.AddToClassList("xm-command-card");
            _commandsTitle = Ui.Label(lists, "equip-slot-kind", "");
            _commands = Ui.Label(lists, "xm-command-list", "");
            _overdrivesTitle = Ui.Label(lists, "equip-slot-kind", "");
            _overdrives = Ui.Label(lists, "xm-command-list", "");

            // right: the roster or the open view, and the highlighted row's cost
            _list = new ExtraRowList(RightColumn, "aeons-list", OnRow, SetHover, ClearHover, Invalidate);
            _cost = Box(RightColumn, "equip-card");
            _cost.AddToClassList("xm-cost");
            _costTitle = Ui.Label(_cost, "equip-slot-name", "");
            _costLine = Ui.Label(_cost, "xm-cost-line", "");
            _costHave = Ui.Label(_cost, "xm-cost-have", "");
            Ui.Show(_cost, false);
        }

        protected override void HeaderExtras(VisualElement header)
        {
            _tabBar = Box(header, "equip-member-strip");
            for (int i = 0; i < AeonsModel.Tabs; i++)
            {
                int row = i;
                var b = new Button(() => OnTab(row)) { name = "aeons-tab-" + i, text = "", focusable = false };
                b.AddToClassList("equip-member-pill");
                Ui.Show(b, false);
                _tabBar.Add(b);
                _tabs[i] = b;
            }
        }

        protected override int ScrollKey => _list.Scroll;

        // lane B373: TkMenuCtrlSummon between two places (a view closing, the list reopening) keeps the last frame,
        // once a frame from a place it waits in is on screen (the open's first states draw as they come)
        private bool _settledDrawn;

        protected override bool HoldFrame => _settledDrawn && State.Open && !State.Tutorial && !State.DialogPresent
            && !ExtraSituation.AeonSettled(State.Ctrl);

        protected override void Apply(Snapshot s, IExtraMenusText text, string help)
        {
            var st = State;
            if (ExtraSituation.AeonSettled(st.Ctrl)) _settledDrawn = true;
            _model.Build(st, s, text, Hover, help, st.Tutorial);
            var m = _model;
            Ui.Text(TitleLabel, m.AeonName.Length > 0 ? $"{Title} / {m.AeonName}" : Title);
            for (int i = 0; i < AeonsModel.Tabs; i++)
            {
                var b = _tabs[i];
                bool shown = m.Visible && i < m.TabCount && m.TabCount > 1;
                Ui.Show(b, shown);
                if (!shown) continue;
                if (b.text != m.TabLabels[i]) b.text = m.TabLabels[i];
                b.EnableInClassList("equip-member-pill-active", i == m.TabCursor);
                b.EnableInClassList("xm-tab-focused", i == m.TabCursor && m.TabFocused);
                b.EnableInClassList("xm-tab-refused", m.TabRefused[i]);
            }
            Ui.Text(_name, m.AeonName.Length > 0 ? m.AeonName : "…");
            Ui.Text(_gauge, m.OverdriveGauge.Length > 0 ? "Overdrive " + m.OverdriveGauge : "");
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                Ui.Text(_statNames[k], m.StatNames[k] ?? "");
                Ui.Text(_statValues[k], m.StatValues[k] ?? "");
                // greyed: a stat the aeon can't grow (the game's GrowMask), shown on the Attributes view
                _statValues[k].EnableInClassList("xm-stat-fixed",
                    m.Focus == ExtraMenusState.FocusAeonStats && (st.GrowMask & (1u << k)) == 0);
            }
            Ui.Text(_commandsTitle, m.CommandsTitle.ToUpperInvariant());
            Ui.Text(_commands, Join(m.Commands));
            Ui.Text(_overdrivesTitle, m.OverdrivesTitle.ToUpperInvariant());
            Ui.Text(_overdrives, Join(m.Overdrives));
            bool view = m.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats;
            if (view) _list.Apply(m.ListTitle, m.Rows, "—");
            else _list.Apply(st.AeonCount > 0 ? $"Aeons · {st.AeonCount}" : "Aeons", m.Roster, "No aeons");
            bool cost = view && m.CostTitle.Length > 0;
            Ui.Show(_cost, cost);
            if (cost)
            {
                Ui.Text(_costTitle, m.CostTitle);
                Ui.Text(_costLine, m.CostLine);
                Ui.Text(_costHave, m.CostHave);
                _costHave.EnableInClassList("equip-stat-down", m.CostShort);
                _costHave.EnableInClassList("equip-stat-up", !m.CostShort && m.CostLine.Length > 0 && m.CostHave.StartsWith("Have"));
            }
            SetFooter(m.Help, m.Hint);
            ShowModel(m.AeonModel, m.AeonName);
        }

        private string Join(System.Collections.Generic.List<string> items)
        {
            _sb.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) _sb.Append(" · ");
                _sb.Append(items[i]);
            }
            return _sb.Length > 0 ? _sb.ToString() : "—";
        }

        protected override string Describe()
        {
            var m = _model;
            _sb.Clear();
            _sb.Append(TitleLabel.text).Append(" | ").Append(m.Help.Replace("\n", " / ")).Append(" | ");
            bool view = m.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats;
            var rows = view ? m.Rows : m.Roster;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) _sb.Append(" ; ");
                _sb.Append(rows[i].Name);
                if (rows[i].Detail.Length > 0) _sb.Append(' ').Append(rows[i].Detail);
            }
            if (m.CostLine.Length > 0) _sb.Append(" | cost ").Append(m.CostLine).Append(' ').Append(m.CostHave);
            return _sb.ToString();
        }

        // ---- the model tile ----

        private void ShowModel(ushort id, string name)
        {
            Ui.Text(_initial, name.Length > 0 ? name.Substring(0, 1) : "");
            if (id != _modelId)
            {
                _modelId = id;
                if (id != 0)
                {
                    _preview ??= new EnemyModelPreview(ModelSize, idle: true);
                    _preview.SetModel(PartyPickerState.ModelName(id));
                }
                else _preview?.Release();
            }
            SyncTile();
        }

        private void SyncTile()
        {
            bool model = _modelId != 0 && _preview != null && _preview.Ready && _preview.Texture != null;
            if (model && !ReferenceEquals(_image.image, _preview!.Texture)) _image.image = _preview.Texture;
            Ui.Show(_image, model);
            Ui.Show(_initial, !model);
            bool missing = _modelId != 0 && _preview != null && _preview.Failed;
            Ui.Show(_missing, missing);
            TileKind = model ? "model" : _modelId != 0 || _initial.text.Length > 0 ? "initial" : "";
        }

        protected override void Tick(bool live)
        {
            if (_preview == null || _modelId == 0) return;
            if (live)
            {
                _preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
                SyncTile();
            }
        }

        protected override void OnHidden()
        {
            _settledDrawn = false;
            _modelId = 0;
            _preview?.Release();
            _image.image = null;
            _list.Reset();
        }

        public override void Dispose()
        {
            base.Dispose();
            _preview?.Dispose();
            _preview = null;
        }

        // ---- clicks ----

        private void OnTab(int row)
        {
            if (!Open || !State.Open) return;
            Driver.ClickTab(row, Situation, Now);
        }

        private void OnRow(int gameIndex)
        {
            if (!Open || !State.Open) return;
            var s = Situation;
            if (s.Where is ExtraWhere.Growth or ExtraWhere.Stats) Driver.ClickRow(gameIndex, s, Now);
            else Driver.ClickAeon(gameIndex, s, Now);
        }

        /// <summary>For the self-test: clicks as the pointer would (a tab, a roster row, a list row).</summary>
        internal void ClickTabForTest(int row) => OnTab(row);
        /// <summary>For the self-test: shows aeon <paramref name="pos"/> from any view (the game's Cancel, then L1/R1).</summary>
        internal void ClickAeonForTest(int pos) { if (Open && State.Open) Driver.ClickAeon(pos, Situation, Now); }
        internal void ClickRowForTest(int gameIndex) => OnRow(gameIndex);
    }
}
