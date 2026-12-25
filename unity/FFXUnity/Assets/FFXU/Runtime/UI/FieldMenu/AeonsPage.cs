// FFXU (lane B211, aeon-pages; lane B392, aeons-page-ux): Triangle › Aeons as a styled page.
#nullable enable
using System;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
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
    /// aeon can't grow greyed (the record's <c>GrowMask</c>). Models are preloaded at startup in <see cref="AeonModelCache"/>
    /// so scrolling shows zero placeholder-letter frames (the letter appears only if a load failed). One Back leaves
    /// from the Status/Roster overview, Yojimbo and the Magus Sisters' Abilities tab is reachable with a clear message,
    /// and every action works by gamepad-only, keyboard-only, or mouse-only.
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
        private readonly Button _prevAeon, _nextAeon;
        private readonly Label[] _statNames = new Label[ExtraMenusState.Stats], _statValues = new Label[ExtraMenusState.Stats];
        private readonly Label _commandsTitle, _commands, _overdrivesTitle, _overdrives;
        private readonly ExtraRowList _list;
        private readonly VisualElement _cost;
        private readonly Label _costTitle, _costLine, _costHave;
        private EnemyModelPreview? _preview;
        private ushort _modelId;
        private readonly StringBuilder _sb = new();

        // Lane B392: local view state for Yojimbo / Magus Sisters' reachable Abilities tab and pad/keyboard nav.
        private bool _refusedAbilitiesView;
        private byte _pendingRefusedAeon = 0xff;
        private int _syncConsumedFrame = -1;
        private MenuNavDirection _lastHoriz = MenuNavDirection.None;
        private readonly byte[] _navBuffer = new byte[ExtraMenusState.WireBytes];
        private readonly ExtraMenusState _navState = new();

        internal AeonsModel Model => _model;
        internal ExtraRowList List => _list;
        internal Button TabButton(int i) => _tabs[i];
        internal Button PrevAeonButton => _prevAeon;
        internal Button NextAeonButton => _nextAeon;
        internal bool RefusedAbilitiesShown => _model.RefusedAbilitiesView;
        /// <summary>For the checks: "model", "loading", "initial" or "" (none), what the tile shows.</summary>
        internal string TileKind { get; private set; } = "";
        internal EnemyModelPreview? Preview => _preview;

        internal AeonsPage(VisualElement safe, Ui? ui) : base(safe, "aeons")
        {
            Panel.AddToClassList("xm-aeons");
            // left: the aeon (model, name, prev/next switcher, gauge, stats, commands, Overdrive)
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
            var nameRow = Box(who, "xm-aeon-name-row");
            _name = Ui.Label(nameRow, "equip-member-name", "");
            var navBtns = Box(nameRow, "xm-aeon-nav");
            _prevAeon = new Button(() => OnStepAeon(-1)) { name = "aeons-prev", text = "‹", focusable = false };
            _prevAeon.AddToClassList("xm-aeon-nav-btn");
            _nextAeon = new Button(() => OnStepAeon(1)) { name = "aeons-next", text = "›", focusable = false };
            _nextAeon.AddToClassList("xm-aeon-nav-btn");
            navBtns.Add(_prevAeon);
            navBtns.Add(_nextAeon);
            Ui.Show(_prevAeon, false);
            Ui.Show(_nextAeon, false);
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
        protected override int ExtraRebuildKey => (_refusedAbilitiesView ? 1 : 0) | ((_pendingRefusedAeon & 0xff) << 1);
        protected override bool SuppressPlayerActed => Time.frameCount == _syncConsumedFrame;

        // lane B373: TkMenuCtrlSummon between two places (a view closing, the list reopening) keeps the last frame,
        // once a frame from a place it waits in is on screen (the open's first states draw as they come)
        private bool _settledDrawn;

        protected override bool HoldFrame => _settledDrawn && State.Open && !State.Tutorial && !State.DialogPresent
            && (Driver.Leaving || !ExtraSituation.AeonSettled(State.Ctrl));

        protected override void Apply(Snapshot s, IExtraMenusText text, string help)
        {
            var st = State;
            if (ExtraSituation.AeonSettled(st.Ctrl)) _settledDrawn = true;
            if (_pendingRefusedAeon != 0xff && st.Aeon == _pendingRefusedAeon
                && st.Focus is not (ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats))
            {
                _refusedAbilitiesView = ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, st.Aeon);
                _pendingRefusedAeon = 0xff;
            }
            if (st.Tutorial || st.DialogPresent
                || st.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats
                || !ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, st.Aeon))
            {
                if (_refusedAbilitiesView && !Driver.Busy) _refusedAbilitiesView = false;
                if (!Driver.Busy && st.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats) _pendingRefusedAeon = 0xff;
            }
            _model.Build(st, s, text, Hover, help, st.Tutorial, _refusedAbilitiesView);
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
            bool multiAeon = m.Visible && st.AeonCount > 1 && !st.Tutorial;
            Ui.Show(_prevAeon, multiAeon);
            Ui.Show(_nextAeon, multiAeon);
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
            bool view = m.RefusedAbilitiesView || m.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats;
            if (view) _list.Apply(m.ListTitle, m.Rows, m.EmptyMessage.Length > 0 ? m.EmptyMessage : "—");
            else _list.Apply(st.AeonCount > 0 ? $"Aeons · {st.AeonCount}" : "Aeons", m.Roster, "No aeons");
            bool cost = !m.RefusedAbilitiesView && view && m.CostTitle.Length > 0;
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
            bool view = m.RefusedAbilitiesView || m.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats;
            var rows = view ? m.Rows : m.Roster;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) _sb.Append(" ; ");
                _sb.Append(rows[i].Name);
                if (rows[i].Detail.Length > 0) _sb.Append(' ').Append(rows[i].Detail);
            }
            if (m.RefusedAbilitiesView && m.EmptyMessage.Length > 0) _sb.Append(m.EmptyMessage);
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
            bool failed = _modelId == 0 || (_preview != null && _preview.Failed);
            if (model) LivePicture.Show(_image, _preview!.Texture); // lane B471: through the one door
            Ui.Show(_image, model);
            // Lane B392: never draw the placeholder letter while a model is loading or loaded; only if the load failed.
            Ui.Show(_initial, !model && failed);
            bool missing = _modelId != 0 && _preview != null && _preview.Failed;
            Ui.Show(_missing, missing);
            TileKind = model ? "model" : failed ? (_modelId != 0 || _initial.text.Length > 0 ? "initial" : "") : "loading";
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
            _refusedAbilitiesView = false;
            _pendingRefusedAeon = 0xff;
            _lastHoriz = MenuNavDirection.None;
            _modelId = 0;
            _preview?.Release();
            LivePicture.Show(_image, null); // lane B471: through the one door
            _list.Reset();
        }

        public override void Dispose()
        {
            base.Dispose();
            _preview?.Dispose();
            _preview = null;
        }

        // ---- pad & keyboard nav (called right before GameInput.Poll) ----

        internal void ResetNav()
        {
            _lastHoriz = MenuNavDirection.None;
        }

        /// <summary>
        /// Lane B392: called right before <see cref="GameInput.Poll"/> (via <see cref="FieldMenuView.SyncHorizontalNav"/>)
        /// so pad and keyboard get full parity with mouse: Left/Right switches tabs from any view, L1/R1 flips aeons
        /// inside Abilities/Attributes/refused-Abilities, Confirm never enters the dead Status (0xf) state, and one
        /// Back leaves from the Status/Roster overview.
        /// </summary>
        internal void SyncNav(Snapshot s, FfxGame game, bool blocked, double now, out bool suppressDirectional)
        {
            suppressDirectional = false;
            if (blocked || !Open || (s.Menus.MainMask & (1u << Bit)) == 0)
            {
                _lastHoriz = MenuNavDirection.None;
                return;
            }
            int n = game.ExtraMenusState(_navBuffer);
            if (n <= 0 || !_navState.Parse(_navBuffer, n) || !_navState.Open
                || _navState.Slot != ExtraMenusState.SlotAeons || _navState.Tutorial || _navState.DialogPresent)
            {
                _lastHoriz = MenuNavDirection.None;
                return;
            }
            Driver.TabKindsFrom(_navState);
            var sit = ExtraSituation.From(_navState);
            bool onOverview = _navState.Focus is ExtraMenusState.FocusAeonList
                or ExtraMenusState.FocusAeonCommands or ExtraMenusState.FocusAeonStatus;

            if (GameInput.CancelPressedThisFrame())
            {
                if (_refusedAbilitiesView || onOverview)
                {
                    GameInput.WithholdCancelPress();
                    _syncConsumedFrame = Time.frameCount;
                    HandleBack(_navState, sit, now);
                    suppressDirectional = _refusedAbilitiesView || _navState.Focus is ExtraMenusState.FocusAeonCommands or ExtraMenusState.FocusAeonStatus;
                    return;
                }
            }

            if (GameInput.ConfirmPressedThisFrame() && (_refusedAbilitiesView || onOverview))
                GameInput.WithholdConfirmPress();

            int tabCount = Math.Max(1, Math.Min((int)_navState.CommandCount, AeonsModel.Tabs));
            var held = GameInput.ReadHeldDirection();
            var horiz = held is MenuNavDirection.Left or MenuNavDirection.Right ? held : MenuNavDirection.None;
            bool steppedTab = false;
            if (tabCount > 1 && horiz != MenuNavDirection.None && horiz != _lastHoriz)
            {
                GameInput.WithholdHorizontalPress();
                _syncConsumedFrame = Time.frameCount;
                StepTab(_navState, sit, horiz == MenuNavDirection.Right ? 1 : -1, now);
                steppedTab = true;
            }
            _lastHoriz = horiz;

            if (!steppedTab && _navState.AeonCount > 1 && (_refusedAbilitiesView
                || _navState.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats))
            {
                int shoulder = GameInput.ReadShoulderPress(withhold: true);
                if (shoulder != 0)
                {
                    _syncConsumedFrame = Time.frameCount;
                    StepAeon(_navState, sit, shoulder, now);
                }
            }

            suppressDirectional = _refusedAbilitiesView
                || _navState.Focus is ExtraMenusState.FocusAeonCommands or ExtraMenusState.FocusAeonStatus;
        }

        // ---- actions (shared by mouse clicks, pad/keyboard SyncNav, and tests) ----

        private int ActiveTabIndex(ExtraMenusState st)
        {
            int tabCount = Math.Max(1, Math.Min((int)st.CommandCount, AeonsModel.Tabs));
            byte wantKind = _refusedAbilitiesView || st.Focus == ExtraMenusState.FocusAeonGrowth
                ? ExtraMenusState.CommandGrowth
                : st.Focus == ExtraMenusState.FocusAeonStats
                    ? ExtraMenusState.CommandStats
                    : ExtraMenusState.CommandStatus;
            for (int k = 0; k < tabCount; k++)
                if (st.CommandKinds[k] == wantKind) return k;
            return 0;
        }

        private void SelectTab(ExtraMenusState st, in ExtraSituation sit, int row, double now, bool click)
        {
            int tabCount = Math.Max(1, Math.Min((int)st.CommandCount, AeonsModel.Tabs));
            if ((uint)row >= (uint)tabCount) return;
            ClearPendingNavTaps();
            Driver.TabKindsFrom(st);
            byte kind = row < st.CommandCount ? st.CommandKinds[row] : (byte)row;
            if (ExtraMenusState.CommandRefused(kind, st.Aeon))
            {
                _pendingRefusedAeon = 0xff;
                if (!_refusedAbilitiesView)
                {
                    _refusedAbilitiesView = true;
                    Invalidate();
                }
                Driver.ReturnToRoster(sit, now);
                return;
            }
            if (_refusedAbilitiesView || _pendingRefusedAeon != 0xff)
            {
                _refusedAbilitiesView = false;
                _pendingRefusedAeon = 0xff;
                Invalidate();
            }
            Driver.ClickTab(row, sit, now, jump: click);
        }

        private void StepTab(ExtraMenusState st, in ExtraSituation sit, int delta, double now)
        {
            int tabCount = Math.Max(1, Math.Min((int)st.CommandCount, AeonsModel.Tabs));
            if (tabCount <= 1) return;
            int cur = ActiveTabIndex(st);
            int next = ((cur + delta) % tabCount + tabCount) % tabCount;
            SelectTab(st, sit, next, now, click: false);
        }

        private void StepAeon(ExtraMenusState st, in ExtraSituation sit, int delta, double now)
        {
            if (st.AeonCount <= 1) return;
            ClearPendingNavTaps();
            Driver.TabKindsFrom(st);
            int nextPos = ((st.AeonPos + delta) % st.AeonCount + st.AeonCount) % st.AeonCount;
            int activeTab = ActiveTabIndex(st);
            byte activeKind = activeTab < st.CommandCount ? st.CommandKinds[activeTab] : ExtraMenusState.CommandStatus;
            bool inSubView = _refusedAbilitiesView
                || st.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats;
            int returnTab = inSubView && activeKind != ExtraMenusState.CommandStatus ? activeTab : -1;
            byte nextAeon = nextPos < st.Roster.Length ? st.Roster[nextPos] : (byte)0xff;
            if (inSubView && activeKind == ExtraMenusState.CommandGrowth
                && ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, nextAeon))
            {
                _pendingRefusedAeon = nextAeon;
                if (!_refusedAbilitiesView && sit.Where == ExtraWhere.AeonList) _refusedAbilitiesView = true;
                Invalidate();
            }
            else if (_refusedAbilitiesView || _pendingRefusedAeon != 0xff)
            {
                _refusedAbilitiesView = false;
                _pendingRefusedAeon = 0xff;
                Invalidate();
            }
            Driver.ClickAeon(nextPos, sit, now, returnTab);
        }

        private void HandleBack(ExtraMenusState st, in ExtraSituation sit, double now)
        {
            ClearPendingNavTaps();
            if (_refusedAbilitiesView)
            {
                _refusedAbilitiesView = false;
                _pendingRefusedAeon = 0xff;
                Invalidate();
                if (sit.Where != ExtraWhere.AeonList) Driver.ReturnToRoster(sit, now);
                else Driver.Clear();
                return;
            }
            _pendingRefusedAeon = 0xff;
            Driver.Back(sit, now);
        }

        // ---- clicks ----

        protected override void OnBack()
        {
            if (!Open || !State.Open) return;
            HandleBack(State, Situation, Now);
        }

        private void OnTab(int row)
        {
            if (!Open || !State.Open) return;
            SelectTab(State, Situation, row, Now, click: true);
        }

        private void OnStepAeon(int delta)
        {
            if (!Open || !State.Open) return;
            StepAeon(State, Situation, delta, Now);
        }

        private void OnRow(int gameIndex)
        {
            if (!Open || !State.Open) return;
            ClearPendingNavTaps();
            var s = Situation;
            if (s.Where is ExtraWhere.Growth or ExtraWhere.Stats) Driver.ClickRow(gameIndex, s, Now);
            else Driver.ClickAeon(gameIndex, s, Now);
        }

        /// <summary>For the self-test: clicks as the pointer would (a tab, a roster row, a list row).</summary>
        internal void ClickTabForTest(int row) => OnTab(row);
        /// <summary>For the self-test: shows aeon <paramref name="pos"/> from any view (the game's Cancel, then L1/R1).</summary>
        internal void ClickAeonForTest(int pos)
        {
            if (!Open || !State.Open) return;
            _refusedAbilitiesView = false;
            _pendingRefusedAeon = 0xff;
            Invalidate();
            Driver.ClickAeon(pos, Situation, Now);
        }
        internal void ClickRowForTest(int gameIndex) => OnRow(gameIndex);
        internal void StepTabForTest(int delta) { if (Open && State.Open) StepTab(State, Situation, delta, Now); }
        internal void StepAeonForTest(int delta) { if (Open && State.Open) StepAeon(State, Situation, delta, Now); }
    }
}
