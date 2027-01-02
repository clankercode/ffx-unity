#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Abilities (<c>MainMask</c> bit 2, <c>TkMenuCtrlAbility</c>, lane B152), drawn in both looks from the
    /// game's own page state (<see cref="AbilitiesState"/>, read natively once per update): the member and their MP,
    /// category tabs, the two-column list with MP costs and the game's greying, a description panel with the game's
    /// help text for the row under the cursor, and the target window for field spells (Cure, Esuna, Life ...).
    /// Lane B150's party picker draws the "use on whom" cards and the L1/R1 member strip (<see cref="StripHost"/>);
    /// the page's own target list and member buttons show only where the picker shows nothing (aeon targets).
    /// Mouse and touch walk the game's own cursor with taps, then Confirm (<see cref="AbilitiesDriver"/>); keyboard and
    /// pad go straight to the game. Hover only highlights.
    /// </summary>
    internal sealed class AbilitiesPage : IFieldMenuPage
    {
        private const float StickDeadzone = 0.55f;

        private readonly Ui? _ui;
        private readonly VisualElement _layer, _panel, _stripHost;
        private readonly Label _title, _member, _memberPos, _mpText, _prompt;
        private readonly VisualElement _mpFill;
        private readonly Button _prevMember, _nextMember;
        private readonly VisualElement _tabRow;
        private readonly Button[] _tabButtons = new Button[5];
        private readonly int[] _tabCategory = new int[5];
        private readonly VisualElement _listPane, _grid;
        private readonly MenuScrollBar _listScrollBar;
        private readonly Label _scrollLabel, _emptyLabel;
        private readonly Cell[] _cells = new Cell[AbilitiesModel.MaxVisibleLines * AbilitiesModel.Columns];
        private readonly Label _detailName, _detailMeta, _detailUse, _description;
        private readonly VisualElement _targetPane, _targetContent, _targetList;
        private readonly MenuScrollBar _targetScrollBar;
        private readonly Label _targetHeader, _targetScrollLabel, _targetSub;
        private readonly TargetSlot[] _targets = new TargetSlot[AbilitiesModel.MaxTargets];
        private readonly Label _hint;
        private readonly Button _back;
        /// <summary>Lane B431: the mods' Triangle › Abilities action (<see cref="AbilityPageActions"/>), with a confirm.</summary>
        private readonly Button _action;
        private int _actionVersion = -1, _actionChr = -1, _actionCmd = -1;
        private AbilityPageAction? _actionFor;
        private AbilityPageSelection _actionSel;
        private bool _actionArmed, _actionShown, _actionEnabled;
        private double _actionArmedAt;
        private string _actionNote = "", _actionNoteFor = "";
        // What the button text and hint were last built from: a still page builds no strings (review of B431).
        private int _actionSelStamp, _actionBuiltStamp = -1;
        private bool _actionBuiltArmed, _actionBuiltCheatsOff;
        private string? _actionBuiltNote, _actionBuiltModelHint;
        private Key _actionBuiltKey = Key.None, _actionKeyFor = Key.None;
        private string _actionText = "", _actionHint = "";
        /// <summary>A first press arms the action; a second within this many seconds runs it.</summary>
        internal const double ActionConfirmSeconds = 4.0;

        private readonly AbilitiesState _state = new();
        private readonly AbilitiesModel _model = new();
        private readonly AbilitiesDriver _driver = new();
        private readonly TextAdapter _text = new();
        private readonly byte[] _buffer = new byte[AbilitiesState.WireBytes];
        private readonly OwnedTaps _taps = new();

        private bool _sectionOpen, _visible, _logged, _hasKey, _pickerCards, _pickerStrip;
        private readonly VisualElement _listRow;
        /// <summary>One list line: a cell's height plus its bottom margin (ffxu-abilities.uss).</summary>
        private const float LinePixels = 35f;
        /// <summary>The unseen tab that keeps the tab row's height when a member has no abilities (lane B182).</summary>
        private const string TabPlaceholder = "Ability  0";
        /// <summary>One target row height plus bottom margin (ffxu-abilities.uss).</summary>
        private const float TargetLinePixels = 52f;
        private ulong _key;
        private double _lastWheelAt;
        private int _listScrollOverride = -1;
        private int _targetScrollOverride = -1;
        private int _hoveredIndex = -1;
        private int _lastCursor = -1;
        private byte _lastChr = 0xff;
        private int _lastTargetCursor = -1;
        private bool _lastTargetOpen;
        private Snapshot? _lastSnap;
        private IAbilitiesText? _lastText;
        private bool _lastClassic;
        private string? _lastLanguage;
        private int _lastGlyphVersion;

        /// <summary>Main-thread cost hooks for the self-test (stopwatch ticks per Render / Pump).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        public int Bit => 2;
        public string Title => "Abilities";
        public bool Open => _visible;
        /// <summary>A left press inside the open abilities layer, including the margin, is this page's.</summary>
        internal bool ClaimsPress(Vector2 screenPos) => GameInput.ClaimsOverlayPress(_visible, _layer, screenPos);
        public MenuList? Rows => null;
        /// <summary>Lane B150's member strip goes atop the panel (a click switches member with the game's L1/R1).</summary>
        public VisualElement? StripHost => _stripHost;
        public bool HasOwnBackButton => true;
        /// <summary>The picker's "use on whom" cards are drawn over the page (the page's own target list is hidden).</summary>
        internal bool PickerCards => _pickerCards;
        /// <summary>The picker's member strip is attached (the page's own member buttons are hidden).</summary>
        internal bool PickerStrip => _pickerStrip;
        internal bool OwnTargetsShown => _visible && _targetPane.style.display.value != DisplayStyle.None && _model.TargetOpen;

        internal AbilitiesState State => _state;
        internal AbilitiesModel Model => _model;
        internal AbilitiesDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains("abilities-classic");
        internal VisualElement CellElement(int slot) => _cells[slot].Root;
        internal int CellIndex(int slot) => _cells[slot].Index;
        internal VisualElement TargetElement(int slot) => _targets[slot].Root;
        internal Button TabButton(int slot) => _tabButtons[slot];
        internal Button BackButton => _back;
        internal Label DescriptionLabelForTest => _description;
        internal Label DetailNameLabelForTest => _detailName;
        internal int HoveredIndexForTest => _hoveredIndex;
        internal void SetHoverAbilityForTest(int index) => SetHoverAbility(index);
        internal void ClearHoverAbilityForTest() => ClearHoverAbility();

        internal bool ClickCellForTest(int index)
        {
            if (!_visible) return false;
            ClearHoverAbility();
            return _driver.ClickCell(index, _state, Now);
        }
        internal bool ClickTabForTest(int tab)
        {
            if (!_visible) return false;
            ClearHoverAbility();
            return _driver.ClickTab(tab, _state, Now);
        }
        internal bool ClickTargetForTest(int row) => _visible && _driver.ClickTarget(row, _state, Now);
        internal bool ClickMemberForTest(int pos)
        {
            if (!_visible) return false;
            ClearHoverAbility();
            return _driver.ClickMember(pos, _state, Now);
        }
        internal bool ClickBackForTest()
        {
            if (!_visible) return false;
            ClearHoverAbility();
            return _driver.RequestCancel(_state, Now);
        }
        internal bool WheelForTest(int scan) => _visible && _driver.Tap(scan, _state, Now);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        internal AbilitiesPage(VisualElement safe, Ui? ui)
        {
            _ui = ui;
            _layer = new VisualElement { name = "abilities-layer", pickingMode = PickingMode.Position };
            _layer.AddToClassList("abilities-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-abilities");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);
            // the game reads keys and pad itself: keep UI Toolkit's own focus navigation out of the way
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "abilities-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("abilities-panel");
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());

            // ---- lane B150's member strip (attached by the picker while the game shows this page) ----
            _stripHost = Box(_panel, "abilities-strip-host");
            _stripHost.pickingMode = PickingMode.Ignore;

            // ---- header: title, member (with prev/next), MP ----
            var header = Box(_panel, "abilities-header");
            var titleGroup = Box(header, "abilities-title-group");
            _title = Ui.Label(titleGroup, "abilities-title", "Abilities");
            _prompt = Ui.Label(titleGroup, "abilities-prompt", "");
            var memberBox = Box(header, "abilities-member");
            _prevMember = SmallButton(memberBox, "abilities-member-prev", "◀", () => StepMember(-1));
            var memberText = Box(memberBox, "abilities-member-text");
            _member = Ui.Label(memberText, "abilities-member-name", "");
            _memberPos = Ui.Label(memberText, "abilities-member-pos", "");
            _nextMember = SmallButton(memberBox, "abilities-member-next", "▶", () => StepMember(1));
            var mpBox = Box(header, "abilities-mp");
            _mpText = Ui.Label(mpBox, "abilities-mp-text", "");
            var mpTrack = Box(mpBox, "abilities-mp-track");
            _mpFill = Box(mpTrack, "abilities-mp-fill");

            // ---- tabs ----
            _tabRow = Box(_panel, "abilities-tabs");
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                int slot = i;
                var b = new Button(() => OnTab(slot)) { name = "abilities-tab-" + i, focusable = false };
                b.AddToClassList("abilities-tab");
                _tabRow.Add(b);
                _tabButtons[i] = b;
            }

            // ---- body: list | description (or target select) ----
            var body = Box(_panel, "abilities-body");
            _listPane = Box(body, "abilities-list-pane");
            _listPane.RegisterCallback<WheelEvent>(OnWheel);
            var listHead = Box(_listPane, "abilities-list-head");
            Ui.Label(listHead, "abilities-list-heading", "ABILITY");
            Ui.Label(listHead, "abilities-list-mp-heading", "MP");
            _scrollLabel = Ui.Label(listHead, "abilities-scroll-label", "");
            var listRow = _listRow = Box(_listPane, "abilities-list-content");
            // lane B182: the "no abilities" line lies over the list's area (absolute), so an empty list keeps the size a
            // full one has (it was a line of its own above the grid, and the panel grew by its height).
            _emptyLabel = Ui.Label(listRow, "abilities-empty", "");
            _grid = Box(listRow, "abilities-grid");
            _grid.RegisterCallback<PointerLeaveEvent>(_ => ClearHoverAbility());
            for (int i = 0; i < _cells.Length; i++)
            {
                var c = new Cell(_grid, i);
                RegisterPointer(c.Root, () => OnCell(c.Index), c);
                c.Root.RegisterCallback<PointerEnterEvent>(_ => { if (c.Index >= 0) SetHoverAbility(c.Index); });
                c.Root.RegisterCallback<PointerLeaveEvent>(_ => { if (c.Index >= 0 && _hoveredIndex == c.Index) ClearHoverAbility(); });
                _cells[i] = c;
            }
            _listScrollBar = new MenuScrollBar(listRow, "abilities-scroll-track", "abilities-scroll-track",
                "abilities-scroll-thumb", SeekListLine);

            var side = Box(body, "abilities-side");
            var detail = Box(side, "abilities-detail");
            _detailName = Ui.Label(detail, "abilities-detail-name", "");
            _detailMeta = Ui.Label(detail, "abilities-detail-meta", "");
            _description = Ui.Label(detail, "abilities-description", "");
            _detailUse = Ui.Label(detail, "abilities-detail-use", "");

            _targetPane = Box(side, "abilities-target-pane");
            _targetPane.RegisterCallback<WheelEvent>(OnTargetWheel);
            var targetHead = Box(_targetPane, "abilities-target-head");
            _targetHeader = Ui.Label(targetHead, "abilities-target-header", "");
            _targetScrollLabel = Ui.Label(targetHead, "abilities-scroll-label", "");
            _targetSub = Ui.Label(_targetPane, "abilities-target-sub", "");
            _targetContent = Box(_targetPane, "abilities-target-content");
            _targetList = Box(_targetContent, "abilities-target-list");
            for (int i = 0; i < _targets.Length; i++)
            {
                var t = new TargetSlot(_targetList, i);
                RegisterPointer(t.Root, () => OnTarget(t.Row), t);
                _targets[i] = t;
            }
            _targetScrollBar = new MenuScrollBar(_targetContent, "abilities-target-scroll-track", "abilities-scroll-track",
                "abilities-scroll-thumb", SeekTargetLine);
            Ui.Show(_targetPane, false);

            // ---- footer ----
            var footer = Box(_panel, "abilities-footer");
            _hint = Ui.Label(footer, "abilities-hint", "");
            _action = new Button(PressAction) { name = "abilities-action", text = "", focusable = false };
            _action.AddToClassList("abilities-action");
            footer.Add(_action);
            Ui.Show(_action, false);
            _back = new Button(OnBack) { name = "abilities-back", text = "Back", focusable = false };
            _back.AddToClassList("abilities-back");
            footer.Add(_back);

            // the list draws as many lines as the panel has room for (4:3 with B150's strip on top has fewer)
            _panel.RegisterCallback<GeometryChangedEvent>(_ => FitList());
            _layer.RegisterCallback<GeometryChangedEvent>(_ => FitList());
            _targetContent.RegisterCallback<GeometryChangedEvent>(_ => FitTargetList());

            SyncLook();
            Ui.Show(_layer, false);
        }

        /// <summary>
        /// Lines the list has room for: the panel's tallest size (its max-height share of the layer) less everything
        /// but the list. Measured against the tallest size, not the current one, so a shorter list can grow back.
        /// </summary>
        private void FitList()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, list = _listRow.layout.height;
            if (!(layer > 1f) || !(panel > 1f) || float.IsNaN(list)) return;
            float tallest = Math.Min(640f, layer * 0.92f);
            int fit = ListWindow.FitLines(tallest - (panel - list) + 1f, LinePixels, 1, AbilitiesModel.MaxVisibleLines);
            if (fit != _model.FitLines)
            {
                _model.FitLines = fit;
                _hasKey = false; // redraw with the new count on the next update
            }
            FitTargetList();
        }

        private void FitTargetList()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, content = _targetContent.layout.height;
            float avail;
            if (layer > 1f && panel > 1f && !float.IsNaN(content))
                avail = Math.Max(content, Math.Min(640f, layer * 0.92f) - (panel - content));
            else
                avail = _targetContent.contentRect.height;
            if (!(avail > 1f)) return;
            int fit = ListWindow.FitLines(avail, TargetLinePixels, 1, AbilitiesModel.MaxTargets);
            if (fit == _model.TargetFitLines) return;
            _model.TargetFitLines = fit;
            _hasKey = false;
        }

        private void SeekListLine(int line)
        {
            if (!_visible || !_model.ListWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _model.ListWindow.TotalLines, _model.ListWindow.VisibleLines);
            if (clamped == _listScrollOverride) return;
            _listScrollOverride = clamped;
            _hoveredIndex = -1;
            RefreshHover();
        }

        private void SeekTargetLine(int line)
        {
            if (!_visible || !_model.TargetOpen || !_model.TargetWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _model.TargetWindow.TotalLines, _model.TargetWindow.VisibleLines);
            if (clamped == _targetScrollOverride) return;
            _targetScrollOverride = clamped;
            _hasKey = false;
        }

        /// <summary>For the checks: the list's lines at the current size.</summary>
        internal int FitLinesForTest => _model.FitLines;
        internal int TargetFitLinesForTest => _model.TargetFitLines;
        internal void SeekTargetForTest(int line) => SeekTargetLine(line);

        private static VisualElement Box(VisualElement parent, string cls)
        {
            var e = new VisualElement { name = cls };
            e.AddToClassList(cls);
            parent.Add(e);
            return e;
        }

        private static Button SmallButton(VisualElement parent, string cls, string text, Action click)
        {
            var b = new Button(click) { name = cls, text = text, focusable = false };
            b.AddToClassList("abilities-member-step");
            b.AddToClassList(cls);
            parent.Add(b);
            return b;
        }

        public void Show(bool show)
        {
            _sectionOpen = show;
            if (!show && (_visible || _driver.Busy || _taps.Any)) Hide();
        }

        public void SyncLook() => _layer.EnableInClassList("abilities-classic", Looks.LiveLook.Classic);

        public void Render(Snapshot s, UiText text) => Render(s, text?.Game, text!);

        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen && !_visible) return;
            if (RenderCost == null) { RenderCore(s, game, text); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void RenderCore(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen || s.World.MapLoading || s.World.MapChange || s.World.SceneLoading)
            {
                if (_visible) Hide();
                return;
            }
            int n = game != null ? game.AbilitiesState(_buffer) : 0;
            bool parsed = n > 0 && _state.Parse(_buffer, n) && _state.Open;
            if (!parsed)
            {
                Fallback(s, _state);
                if (_driver.Busy) _driver.Clear();
            }
            _driver.Observe(_state);
            if (_visible) SyncAction(Now);

            if (_state.Cursor != _lastCursor || _state.Chr != _lastChr)
            {
                _hoveredIndex = -1;
                _lastCursor = _state.Cursor;
                _lastChr = _state.Chr;
                _listScrollOverride = -1;
            }
            if (_state.TargetCursor != _lastTargetCursor || _state.TargetOpen != _lastTargetOpen)
            {
                if (_state.TargetOpen) _hoveredIndex = -1;
                _lastTargetCursor = _state.TargetCursor;
                _lastTargetOpen = _state.TargetOpen;
                _targetScrollOverride = -1;
            }

            bool classic = Looks.LiveLook.Classic;
            _layer.EnableInClassList("abilities-classic", classic);
            ulong key = AbilitiesModel.ChangeKey(_state, s, classic, text.Language, Text.ButtonGlyphs.Version,
                _listScrollOverride, _targetScrollOverride, _hoveredIndex);
            // the picker renders first each update: what it shows decides the page's own target list and buttons
            var picker = _ui?.Field?.Picker;
            bool cards = picker is { CardsOpen: true }, strip = picker is { StripOpen: true };
            bool pickerChanged = cards != _pickerCards || strip != _pickerStrip;
            _pickerCards = cards; _pickerStrip = strip;
            if (_visible && _hasKey && key == _key && !pickerChanged) return;
            _hasKey = true; _key = key;
            _text.Bind(text, s);
            _lastSnap = s;
            _lastText = _text;
            _lastClassic = classic;
            _lastLanguage = text.Language;
            _lastGlyphVersion = Text.ButtonGlyphs.Version;
            _model.Build(_state, s, _text, _listScrollOverride, _targetScrollOverride, _hoveredIndex);
            if (!_model.Visible) { Hide(); return; }
            Apply(log: true);
        }

        /// <summary>EditMode / self-test hook: draws a staged state without a live game.</summary>
        internal void RenderStagedForTest(AbilitiesState state, Snapshot? snapshot, IAbilitiesText text, bool classic)
        {
            _layer.EnableInClassList("abilities-classic", classic);
            _state.CopyFrom(state);
            _hoveredIndex = -1;
            _lastSnap = snapshot;
            _lastText = text;
            _lastClassic = classic;
            _lastLanguage = null;
            _lastGlyphVersion = 0;
            _model.Build(_state, snapshot, text, _listScrollOverride, _targetScrollOverride, _hoveredIndex);
            if (!_model.Visible)
            {
                _visible = false; _hasKey = false;
                Ui.Show(_layer, false);
                return;
            }
            Apply(log: false);
        }

        private void SetHoverAbility(int index)
        {
            if (!_visible || _state.TargetOpen) return;
            if (index < 0 || index >= _state.RowCount) index = -1;
            if (index == _hoveredIndex) return;
            _hoveredIndex = index;
            RefreshHover();
        }

        private void ClearHoverAbility()
        {
            if (_hoveredIndex < 0) return;
            _hoveredIndex = -1;
            RefreshHover();
        }

        private void RefreshHover()
        {
            if (!_visible || _lastText == null) { _hasKey = false; return; }
            _key = AbilitiesModel.ChangeKey(_state, _lastSnap, _lastClassic, _lastLanguage, _lastGlyphVersion,
                _listScrollOverride, _targetScrollOverride, _hoveredIndex);
            _hasKey = true;
            _model.Build(_state, _lastSnap, _lastText, _listScrollOverride, _targetScrollOverride, _hoveredIndex);
            if (_model.Visible) Apply(log: false);
        }

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_visible && !_driver.Busy && !_taps.Any) return;
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            bool menuOpen = _visible && _sectionOpen && s.Save.Valid && !s.World.Battle && !s.World.MapLoading
                && !s.World.MapChange && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & (1u << Bit)) != 0 && _state.Open;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            bool acted = !effectiveBlocked && (_driver.Busy || _taps.Any) && PlayerActedThisFrame();
            if (!menuOpen || effectiveBlocked) _taps.ClearAll(host);
            else if (acted) _taps.ClearAll(host);

            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, acted, now, out bool quiet);
            if (scan != 0)
            {
                _taps.Record(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        private void Apply(bool log)
        {
            _visible = true;
            Ui.Show(_layer, true);
            if (log)
            {
                _logged = true;
                Debug.Log($"ffx: abilities: {AbilitiesModel.Describe(_state)}");
            }

            Ui.Text(_title, _model.Title);
            Ui.Text(_prompt, _model.Prompt);
            _prompt.EnableInClassList("abilities-prompt-target", _model.TargetOpen);
            Ui.Text(_member, _model.MemberName);
            Ui.Text(_memberPos, _model.MemberPosition);
            Ui.Show(_prevMember, _model.CanSwitchMember && !_pickerStrip);
            Ui.Show(_nextMember, _model.CanSwitchMember && !_pickerStrip);
            _prevMember.SetEnabled(!_model.TargetOpen);
            _nextMember.SetEnabled(!_model.TargetOpen);
            Ui.Text(_mpText, _model.MemberMp);
            _mpFill.style.width = Length.Percent(_model.MemberMpFill * 100f);

            for (int i = 0; i < _tabButtons.Length; i++)
            {
                var b = _tabButtons[i];
                bool shown = i < _model.Tabs.Count;
                // lane B182: with no tabs (nothing learnt) the first stays as an unseen placeholder, so the row keeps
                // its height and the page its size
                Ui.Show(b, shown || i == 0);
                if (!shown)
                {
                    _tabCategory[i] = -1;
                    if (i == 0 && b.text != TabPlaceholder) b.text = TabPlaceholder;
                    continue;
                }
                var t = _model.Tabs[i];
                _tabCategory[i] = t.Category;
                string label = $"{t.Label}  {t.Count}";
                if (b.text != label) b.text = label;
                b.EnableInClassList("abilities-tab-active", t.Active);
                b.SetEnabled(!_model.TargetOpen);
            }
            var tabsSeen = _model.Tabs.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            if (_tabRow.style.visibility.value != tabsSeen) _tabRow.style.visibility = tabsSeen;

            _listPane.EnableInClassList("abilities-list-focused", _model.ListFocused);
            Ui.Text(_scrollLabel, _model.ScrollText);
            bool empty = _model.EmptyMessage.Length > 0;
            Ui.Show(_emptyLabel, empty);
            Ui.Text(_emptyLabel, _model.EmptyMessage);
            for (int i = 0; i < _cells.Length; i++)
            {
                var c = _cells[i];
                if (i < _model.Cells.Count) c.Bind(_model.Cells[i]);
                else c.Hide();
            }
            // a wrapped grid reports one line's height to the layout: give it its lines' height so the panel sizes to it
            float gridHeight = Math.Max(1, _model.VisibleLines) * LinePixels;
            if (!Mathf.Approximately(_grid.style.height.value.value, gridHeight)) _grid.style.height = gridHeight;
            _listScrollBar.Apply(_model.ListWindow);

            Ui.Text(_detailName, _model.DetailName);
            Ui.Text(_detailMeta, _model.DetailMeta);
            Ui.Text(_description, _model.Description);
            Ui.Text(_detailUse, _model.DetailUse);
            _detailUse.EnableInClassList("abilities-detail-use-warn", _model.DetailNotEnoughMp);

            bool ownTargets = _model.TargetOpen && !_pickerCards;
            Ui.Show(_targetPane, ownTargets);
            if (ownTargets)
            {
                Ui.Text(_targetHeader, _model.TargetHeader);
                Ui.Text(_targetScrollLabel, _model.TargetScrollText);
                Ui.Text(_targetSub, _model.TargetSubPrompt);
                for (int i = 0; i < _targets.Length; i++)
                {
                    if (i < _model.Targets.Count) _targets[i].Bind(_model.Targets[i]);
                    else _targets[i].Hide();
                }
                _targetScrollBar.Apply(_model.TargetWindow);
            }

            if (_back.text != _model.BackLabel) _back.text = _model.BackLabel;
            SyncAction(Now);
        }

        // ---- lane B431: the mods' action (Unlearn) ------------------------------------------------------------------

        internal Button ActionButtonForTest => _action;
        internal bool ActionArmedForTest => _actionArmed;
        /// <summary>The hint as shown (lane B509: the text a hint with badges names its keys in).</summary>
        internal string HintTextForTest => FFXU.Runtime.UI.Text.KeyRunLabel.ActiveForTest(_hint, out string source)
            ? source : _hint.text;
        internal void PressActionForTest() => PressAction();
        internal void SyncActionForTest(double now) => SyncAction(now);

        /// <summary>
        /// Shows the first mod action for the row under the game's cursor: its label and the ability's name, greyed with
        /// the rules' reason when refused (asked again only when the row, the member or <see cref="AbilityPageActions.Version"/>
        /// moves). A confirm that waits past <see cref="ActionConfirmSeconds"/> or a move to another row lapses.
        /// </summary>
        private void SyncAction(double now)
        {
            var a = AbilityPageActions.Current;
            int cursor = _state.Cursor;
            bool can = a != null && _visible && _state.Open && !_state.TargetOpen && cursor >= 0 && cursor < _state.RowCount
                && _state.Chr < 7;
            int chr = can ? _state.Chr : -1, cmd = can ? _state.Rows[cursor].Id : -1;
            if (_actionArmed && (chr != _actionChr || cmd != _actionCmd || now - _actionArmedAt > ActionConfirmSeconds))
                _actionArmed = false;
            bool changed = a != _actionFor || chr != _actionChr || cmd != _actionCmd
                || AbilityPageActions.Version != _actionVersion;
            if (changed)
            {
                _actionFor = a; _actionChr = chr; _actionCmd = cmd; _actionVersion = AbilityPageActions.Version;
                _actionSel = can && a!.Check != null ? a.Check(chr, cmd)
                    : new AbilityPageSelection(chr, cmd, "", can, can ? "" : "no ability under the cursor");
                if (_actionNoteFor != chr + ":" + cmd) _actionNote = "";
                _actionSelStamp++;
            }
            if (!can)
            {
                if (_actionShown) { Ui.Show(_action, false); _actionShown = false; }
                _actionArmed = false;
                Ui.Hint(_hint, _model.Hint);
                return;
            }
            bool cheatsOff = a!.Cheats && !AbilityPageActions.CheatsAllowed;
            _actionEnabled = _actionSel.Allowed && !cheatsOff;
            Key bound = FfxuKeys.KeyOf(FfxuAction.AbilityAction);
            if (bound != _actionKeyFor) _actionKeyFor = bound;
            // _actionSelStamp covers the action, member, row and Version (a new selection); the rest is read here
            if (_actionBuiltStamp != _actionSelStamp || _actionBuiltArmed != _actionArmed
                || _actionBuiltCheatsOff != cheatsOff || _actionBuiltNote != _actionNote
                || _actionBuiltModelHint != _model.Hint || _actionBuiltKey != bound)
            {
                _actionBuiltStamp = _actionSelStamp; _actionBuiltArmed = _actionArmed; _actionBuiltCheatsOff = cheatsOff;
                _actionBuiltNote = _actionNote; _actionBuiltModelHint = _model.Hint; _actionBuiltKey = bound;
                string name = _actionSel.Name.Length > 0 ? _actionSel.Name : "ability";
                _actionText = _actionArmed ? $"Confirm: {a.Label} {name}?" : $"{a.Label} {name}";
                _actionHint = _actionNote.Length > 0 ? _actionNote
                    : _actionArmed ? $"[ModAction] again (or click) to {a.Label.ToLowerInvariant()} {name}; Back keeps it"
                    : cheatsOff ? $"{a.Label}: cheat mods are off (Settings › Mods › Allow cheat mods)"
                    : !_actionSel.Allowed ? $"{a.Label} {name}: {_actionSel.Refused}"
                    : _model.Hint + " · [ModAction] " + a.Label.ToLowerInvariant();
            }
            if (!ReferenceEquals(_action.text, _actionText) && _action.text != _actionText) _action.text = _actionText;
            _action.SetEnabled(_actionEnabled);
            _action.EnableInClassList("abilities-action-armed", _actionArmed);
            if (!_actionShown) { Ui.Show(_action, true); _actionShown = true; }
            Ui.Hint(_hint, _actionHint);
        }

        /// <summary>The action's press (button, key or pad): the first arms it, the second within the confirm window runs it.</summary>
        private void PressAction()
        {
            double now = Now;
            SyncAction(now);
            var a = _actionFor;
            if (a == null || !_actionShown) return;
            ClearHoverAbility();
            if (!_actionEnabled)
            {
                _actionArmed = false;
                SyncAction(now);
                return;
            }
            if (!_actionArmed)
            {
                _actionArmed = true;
                _actionArmedAt = now;
                _actionNote = "";
                SyncAction(now);
                return;
            }
            _actionArmed = false;
            string? why = a.Run(_actionSel);
            string name = _actionSel.Name.Length > 0 ? _actionSel.Name : "ability";
            _actionNote = why == null ? $"{a.Label} {name}: asked the game" : $"{a.Label} {name}: {why}";
            _actionNoteFor = _actionChr + ":" + _actionCmd;
            _actionVersion = -1; // ask the rules again
            SyncAction(now);
        }

        /// <summary>
        /// Called right before <see cref="GameInput.Poll"/> (via <see cref="FieldMenuView.SyncHorizontalNav"/>): the action's
        /// key (default Z) or pad West presses the action without reaching the game; Back while it waits for its confirm
        /// lapses it and does not leave the page.
        /// </summary>
        internal void ReadActionInput(Snapshot s, bool blocked)
        {
            if (blocked || !_visible || !_state.Open || _state.TargetOpen || s == null
                || (s.Menus.MainMask & (1u << Bit)) == 0 || FfxuKeys.TextFieldFocused() || AbilityPageActions.Current == null)
                return;
            if (_actionArmed && GameInput.CancelPressedThisFrame())
            {
                GameInput.WithholdCancelPress();
                _actionArmed = false;
                SyncAction(Now);
                return;
            }
            bool keyPressed = FfxuKeys.Pressed(FfxuAction.AbilityAction);
            var pad = FfxuKeys.ScreenPad();
            bool padPressed = pad != null && pad.buttonWest.wasPressedThisFrame;
            if (!keyPressed && !padPressed) return;
            if (keyPressed)
            {
                int scan = FfxuKeys.ScanOf(FfxuAction.AbilityAction);
                if (scan > 0) GameInput.WithholdUntilReleased(scan);
            }
            if (padPressed) GameInput.WithholdPadButtonUntilReleased(0x4000);
            PressAction();
        }

        private void Hide()
        {
            _visible = false; _hasKey = false; _pickerCards = false; _pickerStrip = false;
            _listScrollOverride = -1; _targetScrollOverride = -1; _hoveredIndex = -1;
            _lastSnap = null; _lastText = null;
            _lastCursor = -1; _lastChr = 0xff; _lastTargetCursor = -1; _lastTargetOpen = false;
            _actionArmed = false; _actionNote = ""; _actionFor = null; _actionVersion = -1;
            if (_actionShown) { Ui.Show(_action, false); _actionShown = false; }
            _driver.Reset();
            _taps.ClearAll(null);
            Ui.Show(_layer, false);
            if (_logged) { _logged = false; Debug.Log("ffx: abilities: closed"); }
        }

        private void OnCell(int index) { if (_visible && index >= 0) { ClearHoverAbility(); _driver.ClickCell(index, _state, Now); } }
        private void OnTarget(int row) { if (_visible && row >= 0) _driver.ClickTarget(row, _state, Now); }
        private void OnBack() { if (_visible) { ClearHoverAbility(); _driver.RequestCancel(_state, Now); } }

        private void OnTab(int slot)
        {
            if (!_visible || _tabCategory[slot] < 0) return;
            ClearHoverAbility();
            _driver.ClickTab(_tabCategory[slot], _state, Now);
        }

        private void StepMember(int dir)
        {
            if (!_visible || _state.Members <= 1) return;
            ClearHoverAbility();
            int pos = (_state.PlayerPos + dir + _state.Members) % _state.Members;
            _driver.ClickMember(pos, _state, Now);
        }

        private void OnWheel(WheelEvent e)
        {
            if (!_visible) return;
            if (_model.TargetOpen) { OnTargetWheel(e); return; }
            double now = Now;
            e.StopPropagation();
            if (now - _lastWheelAt < 0.06) return;
            _lastWheelAt = now;
            _listScrollOverride = -1;
            ClearHoverAbility();
            if (e.delta.y > 0.01f) _driver.Tap(AbilitiesDriver.ScanDown, _state, now);
            else if (e.delta.y < -0.01f) _driver.Tap(AbilitiesDriver.ScanUp, _state, now);
        }

        private void OnTargetWheel(WheelEvent e)
        {
            if (!_visible || !_model.TargetOpen) return;
            e.StopPropagation();
            if (!_model.TargetSingle)
            {
                if (_model.TargetWindow.CanScroll && Math.Abs(e.delta.y) > 0.01f)
                {
                    int cur = _targetScrollOverride >= 0 ? _targetScrollOverride : _model.TargetWindow.FirstLine;
                    SeekTargetLine(ListWindow.Step(cur, e.delta.y > 0f ? 1 : -1, _model.TargetWindow.TotalLines, _model.TargetWindow.VisibleLines));
                }
                return;
            }
            double now = Now;
            if (now - _lastWheelAt < 0.06) return;
            _lastWheelAt = now;
            _targetScrollOverride = -1;
            if (e.delta.y > 0.01f) _driver.Tap(AbilitiesDriver.ScanDown, _state, now);
            else if (e.delta.y < -0.01f) _driver.Tap(AbilitiesDriver.ScanUp, _state, now);
        }

        private interface ITouchSlot { int TouchId { get; set; } }

        private static void RegisterPointer(VisualElement root, Action click, ITouchSlot slot)
        {
            root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType != UnityEngine.UIElements.PointerType.mouse || e.button != 0) return;
                if (e.clickCount <= 1) click();
                e.StopPropagation();
            });
            root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            root.RegisterCallback<PointerLeaveEvent>(e => { if (slot.TouchId == e.pointerId) slot.TouchId = -1; });
            root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                click();
                e.StopPropagation();
            });
        }

        // Held, not only pressed this frame (review of lane B152): the driver sends no tap while the player holds a key.
        private static bool PlayerActedThisFrame()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed
                || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed
                || kb.wKey.isPressed || kb.aKey.isPressed
                || kb.sKey.isPressed || kb.dKey.isPressed
                || kb.enterKey.isPressed || kb.numpadEnterKey.isPressed
                || kb.cKey.isPressed || kb.xKey.isPressed
                || kb.escapeKey.isPressed))
                return true;
            var pad = FfxuKeys.ScreenPad();
            return pad != null && (pad.dpad.up.isPressed || pad.dpad.down.isPressed
                || pad.dpad.left.isPressed || pad.dpad.right.isPressed
                || pad.buttonSouth.isPressed || pad.buttonEast.isPressed
                || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
                || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone);
        }

        /// <summary>Without the native record (an older plug-in): the shown member's MP and nothing to walk.</summary>
        private static void Fallback(Snapshot s, AbilitiesState dst)
        {
            dst.Clear();
            dst.Update = s.Update;
            dst.Flags = AbilitiesState.FlagOpen;
            byte id = s.Menus.CurrentPlayer;
            dst.Chr = id;
            if (id < s.Save.Members.Count)
            {
                var m = s.Save.Members[id];
                dst.Mp = (ushort)Math.Min(m.Mp, ushort.MaxValue);
                dst.MaxMp = (ushort)Math.Min(m.MaxMp, ushort.MaxValue);
            }
        }

        /// <summary>The taps this page sent, so they can be taken back when the player acts or the page shuts.</summary>
        private sealed class OwnedTaps
        {
            private static readonly int[] Scans =
            {
                AbilitiesDriver.ScanUp, AbilitiesDriver.ScanDown, AbilitiesDriver.ScanLeft, AbilitiesDriver.ScanRight,
                AbilitiesDriver.ScanConfirm, AbilitiesDriver.ScanCancel, AbilitiesDriver.ScanL1, AbilitiesDriver.ScanR1,
            };
            private int _mask;
            private GameHost? _host;
            internal bool Any => _mask != 0;

            internal void Record(GameHost host, int scan)
            {
                _host = host;
                int i = Array.IndexOf(Scans, scan);
                if (i >= 0) _mask |= 1 << i;
            }

            internal void ClearAll(GameHost? host)
            {
                if (_mask == 0) return;
                var h = host ?? _host;
                if (h != null)
                    for (int i = 0; i < Scans.Length; i++)
                        if ((_mask & (1 << i)) != 0) h.ClearTap(Scans[i]);
                _mask = 0;
            }
        }

        private sealed class Cell : ITouchSlot
        {
            internal readonly VisualElement Root;
            private readonly Label _mark, _name, _mp, _field;
            internal int Index = -1;
            public int TouchId { get; set; } = -1;

            internal Cell(VisualElement parent, int i)
            {
                Root = new VisualElement { name = "abilities-cell-" + i };
                Root.AddToClassList("abilities-cell");
                parent.Add(Root);
                _mark = Ui.Label(Root, "abilities-cell-mark", "");
                _name = Ui.Label(Root, "abilities-cell-name", "");
                _field = Ui.Label(Root, "abilities-cell-field", "✚");
                _mp = Ui.Label(Root, "abilities-cell-mp", "");
            }

            internal void Bind(in AbilitiesCell c)
            {
                Index = c.Index;
                Ui.Show(Root, true);
                Root.EnableInClassList("abilities-cell-selected", c.Selected);
                Root.EnableInClassList("abilities-cell-greyed", c.Greyed);
                Ui.Text(_mark, c.Selected ? "▸" : "");
                Ui.Text(_name, c.Name);
                Ui.Text(_mp, c.MpText);
                Ui.Show(_field, c.FieldUse);
            }

            internal void Hide()
            {
                Index = -1;
                Ui.Show(Root, false);
            }
        }

        private sealed class TargetSlot : ITouchSlot
        {
            internal readonly VisualElement Root;
            private readonly Label _mark, _name, _ko, _hp, _mp;
            private readonly VisualElement _hpFill, _mpFill;
            internal int Row = -1;
            public int TouchId { get; set; } = -1;

            internal TargetSlot(VisualElement parent, int i)
            {
                Root = new VisualElement { name = "abilities-target-" + i };
                Root.AddToClassList("abilities-target-row");
                parent.Add(Root);
                var top = Box(Root, "abilities-target-top");
                _mark = Ui.Label(top, "abilities-target-mark", "");
                _name = Ui.Label(top, "abilities-target-name", "");
                _ko = Ui.Label(top, "abilities-target-ko", "KO");
                var bars = Box(Root, "abilities-target-bars");
                var hp = Box(bars, "abilities-target-stat");
                _hp = Ui.Label(hp, "abilities-target-stat-text", "");
                _hpFill = Box(Box(hp, "abilities-target-track"), "abilities-target-hp-fill");
                var mp = Box(bars, "abilities-target-stat");
                _mp = Ui.Label(mp, "abilities-target-stat-text", "");
                _mpFill = Box(Box(mp, "abilities-target-track"), "abilities-target-mp-fill");
            }

            internal void Bind(in AbilitiesTarget t)
            {
                Row = t.Row;
                Ui.Show(Root, true);
                Root.EnableInClassList("abilities-target-selected", t.Selected);
                Root.EnableInClassList("abilities-target-invalid", !t.Valid);
                Ui.Text(_mark, t.Selected ? "▸" : "");
                Ui.Text(_name, t.Name);
                Ui.Show(_ko, t.Ko);
                Ui.Text(_hp, $"HP {t.Hp}/{t.MaxHp}");
                _hpFill.style.width = Length.Percent(t.HpFill * 100f);
                Ui.Text(_mp, $"MP {t.Mp}/{t.MaxMp}");
                _mpFill.style.width = Length.Percent(t.MpFill * 100f);
            }

            internal void Hide()
            {
                Row = -1;
                Ui.Show(Root, false);
            }
        }

        private sealed class TextAdapter : IAbilitiesText
        {
            private UiText? _text;
            private Snapshot? _snapshot;
            private byte[] _help = Array.Empty<byte>();

            internal void Bind(UiText text, Snapshot snapshot) { _text = text; _snapshot = snapshot; }

            public string Kernel(int id, string fallback)
            {
                if (_text == null) return fallback;
                string name = _text.Kernel(id, false);
                return name.Length > 0 ? name : fallback;
            }

            public string KernelHelp(int id) => _text != null ? _text.KernelHelp(id) : "";

            public string Raw(byte[] bytes, int length)
            {
                if (_text == null || length <= 0) return "";
                if (_help.Length != length) _help = new byte[length];
                Buffer.BlockCopy(bytes, 0, _help, 0, length);
                return _text.Raw(_help);
            }

            public string Member(int chr) => _text != null && _snapshot != null ? _text.Member(_snapshot, chr) : $"#{chr}";
        }
    }
}
