using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The battle results screen, drawn over the game's own. It follows the game's count (the shared
    /// <see cref="ResultsModel"/>, refreshed per snapshot) and eases between snapshots: each character's bar fills
    /// toward the next sphere level and pops a pip per level gained, and "+N AP" and "+N gil" stay on screen with a
    /// bright fill sweeping across them as they are counted in. A skip (Confirm, a click or a tap) shows the end at
    /// once, as the game does.
    ///
    /// When the gear won does not fit, the game's exchange runs (<c>TkBtlEndCtrl</c> states 0x1c to 0x29): the gear
    /// held (the native battle view's rows, six shown as in the game) beside the gear won, each with the game's own
    /// cursor. A piece is picked on one side and swapped with one chosen on the other; the game's Select leaves.
    ///
    /// Lane B50: in the Remastered look, the results screen uses the Esc menu's <see cref="PcMenuBackdrop"/>
    /// (Glass, Blur or Dim by Settings › Interface › "Menu background", with the same 0.2 s fade in and out) over a
    /// pre-fade frame captured by <see cref="ResultsBackdropCapture"/> (the overworld camera before the battle, or the
    /// battle's last unfaded frame). Classic and the no-capture fallback keep the sea-glass gradient
    /// (<see cref="Backdrop"/>). The panel, its rows, the gear exchange and all text stay sharp on top.
    /// </summary>
    internal sealed class BattleEndView : IDisposable
    {
        private const uint BattleEndMask = 0x20000;
        /// <summary>
        /// What the views send the game: Confirm (Enter), the arrows, and the scan codes of the game's own default
        /// keys for Cancel and Select, which is how FFXU names those two actions (the exchange's Select leaves it).
        /// </summary>
        private const int ConfirmKey = 0x1c, UpKey = 0xc8, DownKey = 0xd0, LeftKey = 0xcb, RightKey = 0xcd;
        private const int CancelAction = 0x2d, SelectAction = 0x31;
        private const int MaxItems = 8, MaxPips = 4, HeldRows = 6, ScrollStep = 5;
        private const float PanelIn = 0.22f, RowIn = 0.26f, RowStagger = 0.06f, PipPop = 0.2f, PipStagger = 0.07f;
        private const float FlashTime = 0.45f, LandPop = 0.22f;
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private const string Active = "br-section-active", TitleActive = "br-col-title-active";
        private static readonly CultureInfo Numbers = CultureInfo.InvariantCulture;
        private static readonly string[] Plus = Series("+", 100), Times = Series("×", 256);

        private readonly Backdrop _root;
        private readonly VisualElement _backdropLayer, _panel, _apSection, _spoils, _gilSection, _itemsColumn, _gearColumn, _heldColumn, _hintRow;
        private readonly PcMenuBackdrop _backdrop;
        private readonly ResultsBackdropCapture _capture;
        private readonly Label _phase, _bonus, _party, _counted, _noItems, _noGear, _wonTitle, _heldTitle, _full;
        private readonly Label _hint, _pointer, _done, _back, _above, _below;
        private string _doneKey, _backKey;
        private readonly Amount _gil;
        private readonly MemberRow[] _rows = new MemberRow[ResultsModel.MaxMembers];
        private readonly ItemRow[] _items = new ItemRow[MaxItems];
        private readonly MenuList _gear, _held;
        private readonly List<string> _gearNames = new(), _heldNames = new();
        // Lane B182 (owner report 2026-12-09 22:00): whom each piece won is for, right-aligned in its row, and a card
        // with the hovered piece's kind, stats and abilities from the native records (ffxu_battle_end_gear).
        private readonly List<string> _gearOwners = new();
        private readonly List<ushort> _gearIds = new();
        private readonly byte[] _gearRecords = new byte[WonGearCard.RecordBytes * 6];
        private int _gearRecordCount;
        private readonly VisualElement _card;
        private readonly Label _cardName, _cardKind, _cardStats, _cardFormula;
        private readonly Label[] _cardRows = new Label[WonGearCard.Rows];
        private readonly List<string> _cardLines = new();
        private readonly Func<int, string> _abilityName;
        private int _hoverRow = -1, _cardRow = -1;
        private bool _cardValid;
        private WonGearCard.Record _cardRecord;
        private string _cardLanguage, _cardNameKey, _cardOwnerKey;
        private readonly List<bool> _heldEnabled = new();
        private readonly GearSpoil _named = new() { Used = true };
        private readonly string[] _wornName = new string[HeldRows], _wornBy = new string[HeldRows], _wornText = new string[HeldRows];
        private readonly Action<int, bool> _otherSide;
        // Lane B107: slowly turning 3D models for dropped equipment (weapons and armour) inside Equipment won.
        private readonly SpoilsModelStage _modelsStage = new();
        private readonly VisualElement _modelsTray, _modelsGrid;
        private readonly SpoilTile[] _modelTiles = new SpoilTile[SpoilsModelLayout.MaxSlots];
        private readonly Label _modelsMore;
        private readonly List<SpoilModelEntry> _spoilModels = new();
        private readonly Dictionary<long, int> _weaponModelIds = new();
        private readonly Func<long, int> _weaponModelLookup;
        private readonly Func<GearSpoil, string> _spoilLabelOf;
        private UiText _lastText;
        private SpoilsModelLayout.Plan _lastPlan;
        private bool _modelsEnabledLast;
        private int _modelsExtraShown = -1;
        private int _itemIconAtlasVersion = -1;
        private int _itemCountShown;
        private bool _open, _closing, _backdropOpen, _hadBackdropThisOpen, _exchange, _picked, _heldActive;
        private int _count, _side, _top, _lastTop, _aboveKey = -1, _belowKey = -1, _scrollTo = -1, _scrollTries;
        private uint _scrollSent;
        private long _bonusKey = -1, _partyGil = -1, _countedKey = -1;
        private float _appear = 1, _fadeOut = 1;
        /// <summary>The checks' switch: draw the fallback gradient instead of the glass backdrop (cost baseline).</summary>
        internal static bool SuppressBackdrop;
        /// <summary>For the checks: whether the glass/blur/dim backdrop is currently active behind the results.</summary>
        internal bool BackdropOpen => _backdropOpen;
        internal PcMenuBackdrop BackdropController => _backdrop;
        internal ResultsBackdropCapture CaptureController => _capture;
        internal VisualElement BackdropLayer => _backdropLayer;
        internal bool GradientShown => _root.ShowGradient;
        /// <summary>
        /// For the layout check: a made-up results state and gear list shown instead of the game's. The exchange
        /// only opens with 200 pieces of gear held, which no developer save has.
        /// </summary>
        internal BattleEnd Staged;
        internal BattleView StagedView;
        internal bool StagedAllowLeave;
        private readonly ResultsModel _stagedResults = new();
        /// <summary>For the checks: the exchange is shown, and the rows of the gear held.</summary>
        internal bool ExchangeOpen => _open && _exchange;
        /// <summary>The spoils screen is up (it takes clicks and the wheel: the cursor shows).</summary>
        internal bool Open => _open;
        /// <summary>True while the results screen or its closing backdrop fade covers the world.</summary>
        internal bool Covering => _open || _backdropOpen || _backdrop.GlassFade > 0f;
        internal IReadOnlyList<string> HeldNames => _heldNames;
        /// <summary>Lane B107 checks: 3D spoils stage, counts, opening-frame Render time, and survey preview hook.</summary>
        internal SpoilsModelStage ModelsStage => _modelsStage;
        internal int SpoilModelCount => _spoilModels.Count;
        internal int VisibleSpoilTiles => _lastPlan.VisibleCount;
        internal bool ModelsShown => Shown(_modelsTray);
        internal double FirstOpenMs { get; private set; }
        /// <summary>Lane B182: the Stopwatch ticks spent in <see cref="Render"/> and <see cref="Tick"/> since start
        /// (the fill check reads them each frame: what the screen's own work costs while it fills).</summary>
        internal long RenderTicks { get; private set; }
        internal long TickTicks { get; private set; }
        /// <summary>Lane B182: how far the counts moved in the last frame (summed, each in its own units) and whether any
        /// was still behind the game's at that frame's start: the fill check's measure of even motion.</summary>
        internal double LastMotion { get; private set; }
        internal bool LastBehind { get; private set; }
        /// <summary>Lane B182: with <see cref="CountAllocations"/> on, the managed bytes allocated inside Render and Tick.</summary>
        internal long OwnAllocated { get; private set; }
        internal static bool CountAllocations;
        internal double FirstOpenSpoilsMs { get; private set; }
        /// <summary>Survey-only mode (0 default/shipped; 1 shows 2D item category badges for the survey comparison shot).</summary>
        internal int SurveyItemOption;
        internal VisualElement ItemsColumn => _itemsColumn;
        internal VisualElement GearColumn => _gearColumn;
        internal VisualElement PanelElement => _panel;
        internal VisualElement ApSectionElement => _apSection;
        internal VisualElement SpoilsElement => _spoils;
        internal VisualElement GilSectionElement => _gilSection;
        internal VisualElement HeldColumnElement => _heldColumn;
        internal VisualElement ModelsTrayElement => _modelsTray;
        internal VisualElement HintElement => _hintRow;
        internal VisualElement FullBannerElement => _full;
        internal int MemberRowCount => _rows.Length;
        internal VisualElement MemberRowElement(int i) => (uint)i < (uint)_rows.Length ? _rows[i].Root : null;
        internal int ItemRowCount => _items.Length;
        internal VisualElement ItemRowElement(int i) => (uint)i < (uint)_items.Length ? _items[i].Root : null;
        internal int ActiveMemberCount => _count;
        internal bool IsAnimatingForTest => false;
        internal float CurveMaxStepForTest(float dt) => 0f;
        /// <summary>
        /// Lane B107: in Equipment won only the 3D tray gives way. The stylesheet gives every child of the column
        /// <c>flex-shrink: 0</c> for it: when the panel is full, flex shrank the equipment list to make room for the
        /// tray while its rows still drew below the list's box, and the tray was laid out over them (six members and
        /// eight rows at 1861x1024: the last three rows behind the tiles).
        /// </summary>
        internal const string GearColumnClass = "br-col-gear";
        /// <summary>
        /// For the checks: where the equipment rows end, where the tray starts and ends, and where the column ends
        /// (world y; the tray is 0 when it is not shown).
        /// </summary>
        internal (float Rows, float TrayTop, float TrayBottom, float Column) SpoilLayout
        {
            get
            {
                var tray = _modelsTray.worldBound;
                return (_gear.ShownBound.yMax, tray.yMin, tray.yMax, _gearColumn.worldBound.yMax);
            }
        }
        /// <summary>For the checks: every visible 3D spoil tile lies strictly inside Equipment won and clear of text rows.</summary>
        internal bool SpoilTilesClearText
        {
            get
            {
                if (!Shown(_modelsTray)) return true;
                var col = _gearColumn.worldBound;
                // the rows as drawn: the list's own box can end above them (see MenuList.ShownBound)
                var gearRows = _gear.ShownBound;
                var itemsCol = _itemsColumn.worldBound;
                var gilCol = _gilSection.worldBound;
                if (col.width < 1f || col.height < 1f) return false;
                if (_modelsTray.worldBound.yMax > col.yMax + 0.5f) return false;
                if (gearRows.height > 0f && _modelsTray.worldBound.yMin < gearRows.yMax - 0.5f) return false;
                for (int i = 0; i < _lastPlan.VisibleCount; i++)
                {
                    var r = _modelTiles[i].Root.worldBound;
                    if (r.xMin < col.xMin - 0.5f || r.xMax > col.xMax + 0.5f || r.yMax > col.yMax + 0.5f) return false;
                    if (gearRows.height > 0f && r.Overlaps(gearRows)) return false;
                    if (Shown(_itemsColumn) && itemsCol.width > 0f && r.Overlaps(itemsCol)) return false;
                    if (Shown(_gilSection) && gilCol.width > 0f && r.Overlaps(gilCol)) return false;
                }
                return true;
            }
        }
        /// <summary>For the checks: no row of the spoils reaches past its column (the columns clip what does not fit).</summary>
        internal bool SpoilsFit
        {
            get
            {
                foreach (var item in _items)
                    if (Shown(item.Root) && item.Root.worldBound.yMax > _itemsColumn.worldBound.yMax + .5f) return false;
                if (Shown(_heldColumn) && _below.worldBound.yMax > _heldColumn.worldBound.yMax + .5f) return false;
                if (Shown(_gearColumn) && _gear.Root.worldBound.yMax > _gearColumn.worldBound.yMax + .5f) return false;
                return !Shown(_modelsTray) || _modelsTray.worldBound.yMax <= _gearColumn.worldBound.yMax + .5f;
            }
        }

        private static bool Shown(VisualElement e) => e.resolvedStyle.display == DisplayStyle.Flex;

        internal BattleEndView(VisualElement root, Ui ui)
        {
            CountFollow.Legacy = GameSettings.Flag("results-legacy");
            var safe = BattleLayout.Container(root);
            // Lane B50: full-screen dimmer layer placed under battle-safe so the panel, rows, gear exchange and text
            // always paint sharp on top; PcMenuBackdrop inserts its still at root[0], behind this layer. Its dim is
            // only ever PcMenuBackdrop's inline one: not .ui-dimmer, whose stylesheet dim came back for a frame when
            // the closing fade cleared the inline colour (a flat dim flash between the results and the game's black).
            _backdropLayer = NewBackdropLayer();
            int safeIndex = root.IndexOf(safe.parent == root ? safe : safe.parent);
            root.Insert(safeIndex >= 0 ? safeIndex : 0, _backdropLayer);
            _backdrop = new PcMenuBackdrop(_backdropLayer);
            _capture = new ResultsBackdropCapture();
            ShowBackdropLayer(false);

            // a full-container layer that centres the panel: it holds at 4:3, 16:9 and 21:9 without screen positions
            _root = new Backdrop { name = "battle-results", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("br-root");
            _root.style.position = Position.Absolute;
            _root.style.left = _root.style.top = _root.style.right = _root.style.bottom = 0;
            _root.style.alignItems = Align.Center;
            _root.style.justifyContent = Justify.Center;
            _root.style.paddingLeft = _root.style.paddingRight = BattleLayout.Margin;
            _root.style.paddingTop = _root.style.paddingBottom = BattleLayout.Margin;
            if (Resources.Load<StyleSheet>("ffxu-battle-results") is { } sheet) _root.styleSheets.Add(sheet);
            safe.Add(_root);

            _panel = Ui.Panel(_root, "battle-end");
            _panel.AddToClassList("br-panel");
            _panel.style.position = Position.Relative;
            _panel.pickingMode = PickingMode.Position;
            // trickle-down: the gear rows stop their clicks, and the panel must still see the ones they don't use
            _panel.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            var head = Box(_panel, "br-head");
            Ui.Label(head, "ui-title", "Battle results");
            _phase = Ui.Label(head, "br-phase");

            _apSection = Box(_panel, "br-members");
            _apSection.AddToClassList("br-section");
            var apHead = Box(_apSection, "br-section-head");
            Ui.Label(apHead, "br-label", "AP earned");
            _bonus = Ui.Label(apHead, "br-bonus");
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new MemberRow(_apSection);

            _spoils = Box(_panel, "br-spoils");
            // the exchange replaces the gil and item pages, as the game's does (the AP rows stay)
            _gilSection = Column(_spoils, "Gil", out _);
            _gilSection.AddToClassList("br-col-gil");
            _gil = new Amount(_gilSection, "br-gil");
            var party = Box(_gilSection, "br-party");
            Ui.Label(party, "br-party-label", "Party gil");
            _party = Ui.Label(party, "br-party-value");
            _counted = Ui.Label(_gilSection, "br-counted");

            _itemsColumn = Column(_spoils, "Items", out _);
            _itemsColumn.AddToClassList("br-col-items");
            for (int i = 0; i < _items.Length; i++) _items[i] = new ItemRow(_itemsColumn);
            _noItems = Ui.Label(_itemsColumn, "br-empty", "No items");

            // as the game's exchange: the gear held on the left (side 0, Left), the gear won on the right (side 1, Right)
            _heldColumn = Column(_spoils, "Equipment held", out _heldTitle);
            _above = More(_heldColumn, -ScrollStep);
            _held = ui.Menu(_heldColumn, "spoils-held");
            _below = More(_heldColumn, ScrollStep);
            _heldColumn.RegisterCallback<WheelEvent>(e =>
            {
                if (_heldActive && e.delta.y != 0) { Scroll(e.delta.y > 0 ? 1 : -1); e.StopPropagation(); }
            });
            // a row of the side the game's cursor is not on does nothing by itself: the click on its column moves there
            _otherSide = (_, _) => { };

            _gearColumn = Column(_spoils, "Equipment won", out _wonTitle);
            _gearColumn.AddToClassList(GearColumnClass);
            _gear = ui.Menu(_gearColumn, "spoils-gear");
            _noGear = Ui.Label(_gearColumn, "br-empty", "No equipment");
            // the pointer over a row of the gear won shows its card (the rows' own hover only moves the game's cursor)
            _gear.Root.RegisterCallback<PointerMoveEvent>(e => _hoverRow = GearRowAt(e.position));
            _gear.Root.RegisterCallback<PointerLeaveEvent>(_ => _hoverRow = -1);

            // Lane B107: 3D spoil preview tray strictly below the equipment text rows.
            _weaponModelLookup = LookupWeaponModel;
            _spoilLabelOf = g => _lastText != null ? _lastText.Gear(g) : "";
            _modelsTray = Box(_gearColumn, "br-models");
            _modelsGrid = Box(_modelsTray, "br-spoil-grid");
            for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i] = new SpoilTile(_modelsGrid, _modelsStage);
            _modelsMore = Ui.Label(_modelsTray, "br-spoil-more");
            Ui.Show(_modelsTray, false);
            _gearColumn.RegisterCallback<GeometryChangedEvent>(_ => { if (_open) ApplySpoilModelsLayout(); });
            _gear.Root.RegisterCallback<GeometryChangedEvent>(_ => { if (_open) ApplySpoilModelsLayout(); });

            _full = Ui.Label(_panel, "br-full");

            _abilityName = id => _lastText != null ? _lastText.Kernel(id) : "";
            _card = Box(_root, "br-gear-card");
            _card.style.position = Position.Absolute;
            _cardName = Ui.Label(_card, "br-card-name");
            _cardKind = Ui.Label(_card, "br-card-kind");
            _cardStats = Ui.Label(_card, "br-card-stats");
            _cardFormula = Ui.Label(_card, "br-card-formula");
            for (int i = 0; i < _cardRows.Length; i++) _cardRows[i] = Ui.Label(_card, "br-card-ability");
            Ui.Show(_card, false);

            _hintRow = Box(_panel, "br-hint");
            _hint = Ui.Label(_hintRow, "br-hint-key");
            _pointer = Ui.Label(_hintRow, "br-hint-pointer");
            _back = Ui.Label(_hintRow, "br-done", "Back");
            _back.AddToClassList("br-back");
            _back.pickingMode = PickingMode.Position;
            // the game's Select leaves the exchange; the button is how a mouse or a finger sends it
            _done = Ui.Label(_hintRow, "br-done", "Done");
            _done.pickingMode = PickingMode.Position;
            Ui.Show(_root, false);
        }

        /// <summary>A row above or below the gear held saying how much more there is; a click scrolls that way.</summary>
        private Label More(VisualElement parent, int rows)
        {
            var more = Ui.Label(parent, "br-more-rows");
            more.pickingMode = PickingMode.Position;
            more.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0 || !_heldActive) return;
                Scroll(rows);
                e.StopPropagation();
            });
            return more;
        }

        /// <summary>Asks for the gear held to scroll by <paramref name="rows"/>; <see cref="Render"/> sends the game's Up and Down.</summary>
        private void Scroll(int rows)
        {
            int from = _scrollTo >= 0 ? _scrollTo : _top;
            _scrollTo = Math.Clamp(from + rows, 0, _lastTop);
            _scrollTries = 0;
        }

        internal void Render(Snapshot s, UiText text)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            long bytes = CountAllocations ? FFXU.Runtime.Allocation.AllocCounter.TotalBytes() : -1;
            try { RenderOpen(s, text); }
            finally
            {
                RenderTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
                if (bytes >= 0) OwnAllocated += Math.Max(0, FFXU.Runtime.Allocation.AllocCounter.TotalBytes() - bytes);
            }
        }

        private void RenderOpen(Snapshot s, UiText text)
        {
            var e = Staged ?? s.Menus.BattleEnd;
            var view = StagedView ?? BattleData.Shared.View;
            bool open = Staged != null || e.Open && (s.Menus.MainMask & BattleEndMask) != 0;
            long openingStart = 0;
            if (open != _open)
            {
                _open = open;
                Ui.Show(_root, open);
                if (open) { openingStart = System.Diagnostics.Stopwatch.GetTimestamp(); Restart(); }
                else
                {
                    _closing = false; _hadBackdropThisOpen = false; ReleaseSpoilModels();
                    _hoverRow = _cursorRow = _cardRow = -1; _cardValid = false; _gearRecordCount = 0; Ui.Show(_card, false);
                }
            }
            if (!open)
            {
                // Lane B107: pre-import pending dropped gear models during battle victory before results open.
                if (view.InBattle && view.SpoilModelCount > 0 && SpoilsModelRules.Active())
                    _modelsStage.Prefetch(StateView3D.Instance?.Library, view);
                return;
            }
            if (Staged == null && ResultsBackdropCapture.IsClosingState(e.State)) _closing = true;
            var r = BattleData.Shared.Results;
            bool growth = BattleData.Shared.Available;
            if (Staged != null) { _stagedResults.Update(Staged, view, StagedAllowLeave); r = _stagedResults; growth = true; }

            _count = Math.Min(r.Count, _rows.Length);
            // The exchange needs the panel's height for its lists, and the AP is counted by then: the characters'
            // rows fold into columns of name and AP. With many characters every row is lower.
            bool compact = e.GearFull && e.State >= 0x1c && e.State <= 0x29;
            _apSection.EnableInClassList("br-dense", _count > 4);
            _apSection.EnableInClassList("br-compact", compact);
            _panel.EnableInClassList("br-tight", _count > 4);
            for (int i = 0; i < _rows.Length; i++)
                if (i < _count) _rows[i].Render(s, text, in r.Members[i], growth, compact);
                else Ui.Show(_rows[i].Root, false);
            // overkills are the battle's, not a character's: said once, in the head, with what they were worth
            Ui.Show(_bonus, r.Overkills > 0);
            long bonus = (long)r.Overkills << 32 | r.OverkillAp;
            if (r.Overkills > 0 && bonus != _bonusKey)
            {
                _bonusKey = bonus;
                _bonus.text = "Overkill ×" + r.Overkills.ToString(Numbers)
                    + (r.OverkillAp > 0 ? "   bonus +" + r.OverkillAp.ToString("N0", Numbers) + " AP" : "");
            }

            _gil.Render(r.GilWon, " gil", r.GilProgress);
            if (s.Save.Gil != _partyGil) { _partyGil = s.Save.Gil; _party.text = s.Save.Gil.ToString("N0", Numbers); }
            bool gilCounting = r.GilLeft > 0 && r.GilLeft < r.GilWon;
            Ui.Show(_counted, gilCounting);
            long counted = (long)r.GilCounted << 32 | r.GilStep;
            if (gilCounting && counted != _countedKey)
            {
                _countedKey = counted;
                _counted.text = r.GilCounted.ToString("N0", Numbers) + " of " + r.GilWon.ToString("N0", Numbers)
                    + " counted, +" + r.GilStep.ToString("N0", Numbers) + " per step";
            }

            int items = Math.Min(e.Items.Count, MaxItems);
            _itemCountShown = items;
            _itemIconAtlasVersion = ItemIcons.AtlasVersion;
            for (int i = 0; i < _items.Length; i++)
                if (i < items) _items[i].Render(text, e.Items[i], SurveyItemOption);
                else Ui.Show(_items[i].Root, false);
            Ui.Show(_noItems, items == 0);

            // the phases run in the game's order: rows and level-ups, the AP count, the gil count, the spoils
            uint state = e.State;
            _exchange = e.GearFull && state >= 0x1c && state <= 0x29;
            _panel.EnableInClassList("br-exchange", _exchange);

            // The exchange (TkBtlEndCtrl 0x20 and 0x25): up and down move the list of the side the cursor is on; once
            // a piece is picked they move the other list instead, and both cursors show. A list the keys do not move
            // takes no clicks of its own.
            _side = (int)e.Side; _picked = _exchange && e.Picked;
            _heldActive = _exchange && (_picked ? _side == 1 : _side == 0);
            bool wonActive = _exchange && (_picked ? _side == 0 : _side == 1);
            int scope = (int)state << 2 | _side << 1 | (_picked ? 1 : 0);
            _gearNames.Clear(); _gearOwners.Clear(); _gearIds.Clear();
            foreach (var g in e.GearSpoils)
            {
                if (!g.Used) continue;
                _gearNames.Add(text.Gear(g));
                // (the battle's names are cached: this allocates nothing per update)
                _gearOwners.Add(OwnerName(s, text, g.Character));
                _gearIds.Add(g.Id);
            }
            _gear.Present(_gearNames, _exchange && (_side == 1 || _picked) ? e.CursorWon : -1, scope, null,
                !_exchange || wonActive ? null : _otherSide, _gearOwners, null);
            _gearRecordCount = _gearNames.Count == 0 || Staged != null ? 0
                : (GameHost.Instance?.Game?.BattleEndGear(_gearRecords) ?? 0);
            _cursorRow = wonActive && e.CursorWon >= 0 ? e.CursorWon : -1;
            Ui.Show(_noGear, _gearNames.Count == 0);
            _lastText = text;
            long spoilsStart = openingStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            SyncSpoilModels(e.GearSpoils);
            if (spoilsStart != 0)
                FirstOpenSpoilsMs = (System.Diagnostics.Stopwatch.GetTimestamp() - spoilsStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            // the gear held: the six rows the game shows from its list's top
            _top = Math.Max(0, e.Top);
            int total = view.GearCount;
            _lastTop = Math.Max(0, total - HeldRows);
            _heldNames.Clear(); _heldEnabled.Clear();
            for (int i = 0; _exchange && i < HeldRows && _top + i < total; i++)
            {
                var g = view.Gear[_top + i];
                if (!g.InUse) { _heldNames.Add("Empty slot"); _heldEnabled.Add(true); continue; }
                _named.NameId = (ushort)g.NameRecord; _named.Character = (byte)g.Character; _named.Kana = view.GearKana;
                string name = text.Gear(_named);
                // the game refuses to swap out what somebody wears
                if (g.Worn)
                {
                    string wearer = text.Member(s, g.WornBy);
                    if (!ReferenceEquals(name, _wornName[i]) || wearer != _wornBy[i])
                    {
                        _wornName[i] = name; _wornBy[i] = wearer;
                        _wornText[i] = name + "  (worn by " + wearer + ")";
                    }
                    name = _wornText[i];
                }
                _heldNames.Add(name);
                _heldEnabled.Add(!g.Worn);
            }
            bool held = _heldNames.Count > 0;
            _held.Present(_heldNames, _exchange && (_side == 0 || _picked) ? e.Cursor : -1, scope, _heldEnabled,
                _heldActive ? null : _otherSide);
            int above = held ? _top : 0, below = held ? Math.Max(0, total - _top - HeldRows) : 0;
            // hidden, they keep their height: the rows do not jump when the list reaches its end
            Visible(_above, above > 0); Visible(_below, below > 0);
            if (above != _aboveKey) { _aboveKey = above; _above.text = "↑  " + above.ToString(Numbers) + " more"; }
            if (below != _belowKey) { _belowKey = below; _below.text = "↓  " + below.ToString(Numbers) + " more"; }
            Pump(s, state);

            Ui.Show(_full, e.GearFull);
            Ui.Text(_full, !_exchange ? "Your equipment is full: next, choose what to keep."
                : state is 0x22 or 0x23 or 0x28 or 0x29 ? "The spoils include a weapon that cannot be left behind. Make room for it."
                : _picked ? "Now choose the piece to swap it with."
                : "Your equipment is full. Pick a piece you hold and a piece you won to swap them; what stays in the list on the right is left behind.");
            // TkBtlEndCtrl: 0xb..0xd count the AP, 0x14..0x18 the gil; Confirm finishes a count at once
            bool apCounting = !r.ApDone && state >= 0xb && state <= 0xd;
            bool counting = apCounting || r.GilLeft > 0 && state >= 0x14 && state <= 0x18;
            int active = _exchange ? 3 : !r.ApDone ? 0 : r.GilLeft > 0 ? 1 : 2;
            Ui.Text(_phase, _exchange ? "Gear exchange" : apCounting ? "Counting AP" : counting ? "Counting gil"
                : r.Done ? "All counted" : r.ApDone ? "AP counted" : "Results");
            _phase.EnableInClassList("br-phase-busy", counting);
            _apSection.EnableInClassList(Active, active == 0);
            _gilSection.EnableInClassList(Active, active == 1);
            _itemsColumn.EnableInClassList(Active, active == 2);
            _gearColumn.EnableInClassList(Active, active >= 2);
            _heldColumn.EnableInClassList(Active, active == 3);

            // the exchange's two sides: 0 the gear held (its list scrolls), 1 the gear won. Without the native rows
            // (an older library) the held side has nothing to show and stays out.
            Ui.Show(_heldColumn, _exchange && held);
            Ui.Show(_done, _exchange && !_picked);
            Ui.Show(_back, _picked);
            if (_exchange)
            {
                // the buttons name the keys bound to what they send (the names are cached by GameInput)
                string done = GameInput.BindingName(SelectAction, false), back = GameInput.BindingName(CancelAction, false);
                if (!ReferenceEquals(done, _doneKey)) { _doneKey = done; _done.text = done == "Unbound" ? "Done" : "Done (" + done + ")"; }
                if (!ReferenceEquals(back, _backKey)) { _backKey = back; _back.text = back == "Unbound" ? "Back" : "Back (" + back + ")"; }
            }
            _wonTitle.EnableInClassList(TitleActive, wonActive);
            _heldTitle.EnableInClassList(TitleActive, _heldActive);

            Ui.Text(_hint, !_exchange ? counting ? "Confirm: skip the count" : "Confirm: continue"
                : _picked ? "↑ ↓  choose     Confirm: swap     Cancel: back"
                : "← →  switch list     ↑ ↓  choose     Confirm: pick     Select: done");
            Ui.Text(_pointer, !_exchange ? counting ? "Click or tap to skip" : "Click or tap to continue"
                : _picked ? "Click the piece to swap it with" : "Click a list, then a piece of gear");
            if (openingStart != 0)
                FirstOpenMs = (System.Diagnostics.Stopwatch.GetTimestamp() - openingStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        private int _cursorRow = -1;
        private readonly string[] _ownerNames = new string[7];
        private int _ownerNamesVersion = -1;
        private string _ownerLanguage;

        /// <summary>Whom a piece is for, by the party's names (kept per character: the save's names decode once).</summary>
        private string OwnerName(Snapshot s, UiText text, int character)
        {
            if ((uint)character >= (uint)_ownerNames.Length) return "";
            int version = BattleData.Shared.NamesVersion;
            if (version != _ownerNamesVersion || !ReferenceEquals(text.Language, _ownerLanguage))
            {
                _ownerNamesVersion = version; _ownerLanguage = text.Language;
                Array.Clear(_ownerNames, 0, _ownerNames.Length);
            }
            return _ownerNames[character] ??= BattleHudView.Name(s, text, character);
        }

        private int GearRowAt(Vector2 position)
        {
            for (int i = 0; i < _gear.ShownRows; i++)
                if (_gear.RowBound(i).Contains(position)) return i;
            return -1;
        }

        /// <summary>For the checks: the row whose card shows (-1 none), and its lines.</summary>
        internal int CardRow => _card.style.display.value == DisplayStyle.Flex ? _cardRow : -1;
        internal string CardText => _cardName.text + "|" + _cardKind.text + "|" + _cardStats.text + "|" + _cardFormula.text
            + "|" + _cardRows[0].text + "|" + _cardRows[1].text + "|" + _cardRows[2].text + "|" + _cardRows[3].text;
        internal int GearRecordCount => _gearRecordCount;
        /// <summary>For the checks: as if the pointer were over gear row <paramref name="row"/> (-1 off).</summary>
        internal void HoverGearRowForTest(int row) => _hoverRow = row;
        internal string GearOwnerText(int row) => _gear.RowCount(row);

        /// <summary>
        /// Shows the card of the gear row under the pointer (or, in the exchange, under the game's cursor on the gear
        /// won) beside the column, its text rebuilt only when the row or its record changes.
        /// </summary>
        private void SyncCard()
        {
            int row = _hoverRow >= 0 && _hoverRow < _gearIds.Count ? _hoverRow
                : _cursorRow >= 0 && _cursorRow < _gearIds.Count ? _cursorRow : -1;
            int index = row >= 0 ? WonGearCard.Find(_gearRecords, _gearRecordCount, _gearIds[row]) : -1;
            if (index < 0) { Ui.Show(_card, false); _cardRow = -1; _cardValid = false; return; }
            var r = WonGearCard.Read(_gearRecords, index);
            string lang = _lastText?.Language;
            string name = _gearNames[row], owner = _gearOwners[row];
            bool same = _cardValid && row == _cardRow && WonGearCard.Same(in r, in _cardRecord)
                && ReferenceEquals(lang, _cardLanguage) && name == _cardNameKey && owner == _cardOwnerKey;
            if (!same)
            {
                _cardValid = true; _cardRow = row; _cardRecord = r;
                _cardLanguage = lang; _cardNameKey = name; _cardOwnerKey = owner;
                Ui.Text(_cardName, name);
                Ui.Text(_cardKind, WonGearCard.KindLine(in r, owner));
                string stats = WonGearCard.StatsLine(in r), formula = WonGearCard.FormulaLine(in r);
                Ui.Text(_cardStats, stats); Ui.Show(_cardStats, stats.Length > 0);
                Ui.Text(_cardFormula, formula); Ui.Show(_cardFormula, formula.Length > 0);
                WonGearCard.AbilityLines(in r, _abilityName, _cardLines);
                for (int i = 0; i < _cardRows.Length; i++)
                {
                    bool shown = i < _cardLines.Count;
                    Ui.Show(_cardRows[i], shown);
                    if (shown)
                    {
                        Ui.Text(_cardRows[i], _cardLines[i]);
                        _cardRows[i].EnableInClassList("br-card-empty", _cardLines[i].StartsWith("·", StringComparison.Ordinal));
                    }
                }
            }
            Ui.Show(_card, true);
            // beside the gear won, level with the row; inside the screen whatever the column's place
            var rowBox = _gear.RowBound(row);
            var col = _gearColumn.worldBound;
            float w = _card.layout.width > 1f ? _card.layout.width : 300f, h = _card.layout.height > 1f ? _card.layout.height : 160f;
            var screen = _root.worldBound;
            float x = col.xMin - w - 10f;
            if (x < screen.xMin + 4f) x = col.xMax + 10f;
            x = Mathf.Clamp(x, screen.xMin + 4f, Mathf.Max(screen.xMin + 4f, screen.xMax - w - 4f));
            float y = Mathf.Clamp(rowBox.yMin, screen.yMin + 4f, Mathf.Max(screen.yMin + 4f, screen.yMax - h - 4f));
            var local = _root.WorldToLocal(new Vector2(x, y));
            if (Math.Abs(_card.style.left.value.value - local.x) > 0.5f) _card.style.left = local.x;
            if (Math.Abs(_card.style.top.value.value - local.y) > 0.5f) _card.style.top = local.y;
        }

        private int LookupWeaponModel(long key)
        {
            if (_weaponModelIds.TryGetValue(key, out int id)) return id;
            if (StateView3D.Instance?.Library is not { Open: true }) return 0;
            id = GameHost.Instance?.Game?.WeaponModel(key) ?? 0;
            _weaponModelIds[key] = id;
            return id;
        }

        private void SyncSpoilModels(IReadOnlyList<GearSpoil> spoils)
        {
            SpoilsModelResolver.Collect(spoils, _weaponModelLookup, _spoilLabelOf, _spoilModels, BattleView.MaxSpoilModels);
            ApplySpoilModelsLayout();
        }

        private void ApplySpoilModelsLayout()
        {
            bool active = _open && SpoilsModelRules.Active() && !SpoilsModelStage.SuppressRender;
            _modelsEnabledLast = active;
            if (!active || _spoilModels.Count == 0)
            {
                _lastPlan = default;
                Ui.Show(_modelsTray, false);
                for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
                _modelsStage.Sync(_spoilModels, 0, StateView3D.Instance?.Library, false);
                return;
            }

            float availW = _gearColumn.contentRect.width;
            float colBottom = _gearColumn.contentRect.yMax;
            // where the rows end, not where the list's box does: a tray sized to a shrunken box covers the rows below it
            float rowsBottom = _gear.ContentBottom;
            // .br-panel is height: auto (max-height: 100%), so when _modelsTray is hidden _gearColumn shrinks to its
            // text rows. Add the panel's unused vertical room inside _root so re-enabling (F7, Settings, cost toggle)
            // sees the true vertical space the column can expand into.
            bool measured = availW > 1f && colBottom > 1f && !float.IsNaN(rowsBottom);
            float panelSlack = _root.contentRect.height > 1f && _panel.layout.height > 1f
                ? Math.Max(0f, _root.contentRect.height - _panel.layout.height) : 0f;
            float availH = measured ? (colBottom - rowsBottom) + panelSlack : (_exchange ? 110f : 180f);
            if (!measured) availW = _exchange ? 480f : 310f;

            var plan = SpoilsModelLayout.Compute(_spoilModels.Count, Math.Max(0f, availW - 1f), availH);
            _lastPlan = plan;
            if (plan.Empty)
            {
                Ui.Show(_modelsTray, false);
                for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
                _modelsStage.Sync(_spoilModels, 0, StateView3D.Instance?.Library, false);
                return;
            }

            Ui.Show(_modelsTray, true);
            // Cap grid width to plan.Columns so a 2x2 grid in a wide column (e.g. gear exchange) never wraps 3-across.
            float gridMaxW = plan.Columns * plan.TileSize + (plan.Columns - 1) * SpoilsModelLayout.Gap + 0.5f;
            if (Math.Abs(_modelsGrid.style.maxWidth.value.value - gridMaxW) > 0.25f)
                _modelsGrid.style.maxWidth = gridMaxW;
            for (int i = 0; i < _modelTiles.Length; i++)
            {
                if (i < plan.VisibleCount)
                {
                    bool lastInRow = (i % plan.Columns) == plan.Columns - 1;
                    bool lastRow = (i / plan.Columns) == plan.Rows - 1;
                    _modelTiles[i].Configure(_spoilModels[i].Label, plan.TileSize, plan.Caption,
                        lastInRow ? 0f : SpoilsModelLayout.Gap, lastRow ? 0f : SpoilsModelLayout.Gap);
                    _modelTiles[i].Sync(i);
                }
                else
                {
                    Ui.Show(_modelTiles[i].Root, false);
                    _modelTiles[i].Sync(-1);
                }
            }
            Ui.Show(_modelsMore, plan.ExtraCount > 0);
            // this runs on every game update while the results are open: build the string only when the count changes
            if (plan.ExtraCount > 0 && plan.ExtraCount != _modelsExtraShown)
                Ui.Text(_modelsMore, "+" + plan.ExtraCount.ToString(Numbers) + " more");
            _modelsExtraShown = plan.ExtraCount;

            _modelsStage.Sync(_spoilModels, plan.VisibleCount, StateView3D.Instance?.Library, true);
        }

        private void ReleaseSpoilModels()
        {
            _spoilModels.Clear();
            _lastPlan = default;
            _modelsEnabledLast = false;
            _modelsExtraShown = -1;
            Ui.Show(_modelsTray, false);
            for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
            _modelsStage.Release();
        }

        /// <summary>
        /// Scrolls the gear held toward the row asked for with the game's own Up and Down: at the window's edge they
        /// scroll the list one row. One press per answer from the game, and none while its scroll runs (0x21, 0x26).
        /// </summary>
        private void Pump(Snapshot s, uint state)
        {
            if (_scrollTo < 0) return;
            if (!_heldActive || _top == _scrollTo || _scrollTries > 6 * HeldRows) { _scrollTo = -1; return; }
            if (state != 0x20 && state != 0x25 || unchecked(s.Update - _scrollSent) < 5) return;
            if (GameHost.Instance is not { } host || Ui.Instance is { Pause: { Blocking: true } }) return;
            host.TapUpdates(_top < _scrollTo ? DownKey : UpKey);
            _scrollSent = s.Update;
            _scrollTries++;
        }

        /// <summary>The full-screen layer the results' <see cref="PcMenuBackdrop"/> dims (no stylesheet dim of its own).</summary>
        internal static VisualElement NewBackdropLayer()
        {
            var layer = new VisualElement
            {
                name = "battle-results-backdrop",
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicTransform,
            };
            layer.style.position = Position.Absolute;
            layer.style.left = layer.style.top = layer.style.right = layer.style.bottom = 0;
            return layer;
        }

        /// <summary>
        /// Whether the panel fades out as the results close: only with the glass, blur or dim behind it (that fades out
        /// with it). Over the gradient (Classic, or no capture) the panel stays until the screen closes, as before B50.
        /// </summary>
        internal static bool FadesPanelOnClose(bool closing, bool hadBackdrop) => closing && hadBackdrop;

        /// <summary>
        /// Whether the results screen should run <see cref="PcMenuBackdrop"/> instead of its sea-glass gradient
        /// fallback: Remastered look, warmed up, not closing, not covered by the Esc/Settings menu, not suppressed,
        /// and either backed by a pre-fade capture or staged over a live field.
        /// </summary>
        internal static bool UsesBackdrop(bool open, bool closing, bool warm, bool classic, bool overlayBlocking,
            bool suppressed, bool hasCapture, bool staged) =>
            open && !closing && warm && !classic && !overlayBlocking && !suppressed && (hasCapture || staged);

        /// <summary>
        /// Steps the pre-fade frame capture and the glass/blur/dim backdrop (called every frame from <see cref="Ui"/>,
        /// even while the Esc/Settings menu covers the screen so handover is immediate).
        /// </summary>
        internal void TickBackdrop(Snapshot s, bool warm, bool classic, bool overlayBlocking)
        {
            // (Classic never shows a capture: no pass, no blit, no render texture)
            if (s != null && !classic) _capture.Tick(s, overlayBlocking, Time.realtimeSinceStartupAsDouble);
            bool want = UsesBackdrop(_open, _closing, warm, classic, overlayBlocking, SuppressBackdrop,
                _capture.HasCapture, Staged != null);
            if (want != _backdropOpen)
            {
                _backdropOpen = want;
                if (!want)
                {
                    if (overlayBlocking || classic || SuppressBackdrop) { _backdrop.StopImmediate(); ShowBackdropLayer(false); }
                    else _backdrop.Stop();
                }
                else
                {
                    ShowBackdropLayer(true);
                    _backdrop.Start(_capture.Handle);
                    _backdrop.Tick(true, false);
                }
            }
            else if (_backdropOpen) _backdrop.Tick(true, false);

            ShowBackdropLayer(_backdropOpen || _backdrop.GlassFade > 0f);
            bool hasVisual = _backdropOpen && _backdrop.HasVisual;
            if (hasVisual) _hadBackdropThisOpen = true;
            _root.ShowGradient = _closing ? !_hadBackdropThisOpen : !hasVisual;
        }

        private void ShowBackdropLayer(bool show)
        {
            var at = show ? OnScreen : OffScreen;
            if (_backdropLayer.style.translate.value.x.value != at.x.value) _backdropLayer.style.translate = at;
        }

        public void Dispose()
        {
            _backdropOpen = false;
            _modelsStage.Dispose();
            _backdrop.Dispose();
            _capture.Dispose();
            _backdropLayer.RemoveFromHierarchy();
        }

        internal void Tick(float dt)
        {
            if (!_open) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            long bytes = CountAllocations ? FFXU.Runtime.Allocation.AllocCounter.TotalBytes() : -1;
            try { TickOpen(dt); }
            finally
            {
                TickTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
                if (bytes >= 0) OwnAllocated += Math.Max(0, FFXU.Runtime.Allocation.AllocCounter.TotalBytes() - bytes);
            }
        }

        private void TickOpen(float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.1f);
            // (the panel fades out with the glass behind it; over the gradient, as in Classic, it stays as it was)
            if (FadesPanelOnClose(_closing, _hadBackdropThisOpen))
            {
                if (_fadeOut > 0f)
                {
                    _fadeOut = Mathf.MoveTowards(_fadeOut, 0f, dt / PcMenuBackdrop.FadeSeconds);
                    _root.style.opacity = PcMenuBackdrop.Ease(_fadeOut);
                }
            }
            else if (_appear < 1f)
            {
                _appear = Mathf.Min(1f, _appear + dt / PanelIn);
                float e = EaseOut(_appear);
                _root.style.opacity = e;
                _panel.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(16f * (1f - e))));
            }
            // Lane B182: the counts move at their own speed every frame (CountFollow); the fill check reads how evenly
            double motion = 0; bool behind = false;
            for (int i = 0; i < _count; i++) _rows[i].Tick(dt, i, ref motion, ref behind);
            _gil.Tick(dt, ref motion, ref behind);
            LastMotion = motion; LastBehind = behind;

            SyncCard();
            bool wantModels = SpoilsModelRules.Active() && !SpoilsModelStage.SuppressRender;
            if (wantModels != _modelsEnabledLast) ApplySpoilModelsLayout();
            if (_itemCountShown > 0 && _itemIconAtlasVersion != ItemIcons.AtlasVersion)
            {
                _itemIconAtlasVersion = ItemIcons.AtlasVersion;
                for (int i = 0; i < _itemCountShown; i++) _items[i].RefreshIcon(SurveyItemOption);
            }
            if (_modelsEnabledLast && _lastPlan.VisibleCount > 0)
            {
                _modelsStage.Tick(dt, StateView3D.Instance?.Library, true);
                for (int i = 0; i < _lastPlan.VisibleCount; i++) _modelTiles[i].Sync(i);
            }
        }

        private void Restart()
        {
            _appear = 0f;
            _fadeOut = 1f;
            _closing = false;
            _hadBackdropThisOpen = false;
            _hoverRow = _cursorRow = _cardRow = -1;
            _cardValid = false;
            _ownerNamesVersion = -1;
            Ui.Show(_card, false);
            _root.style.opacity = 0f;
            for (int i = 0; i < _rows.Length; i++) _rows[i].Restart();
            _gil.Reset();
        }

        /// <summary>
        /// A click or tap on the panel sends the game's Confirm (it skips a count or goes on). In the exchange a click
        /// on a list moves the game to that side (while nothing is picked: then the game keeps the side), its gear
        /// rows then act themselves, Back drops the pick (Cancel) and Done leaves (Select).
        /// </summary>
        private void OnClick(ClickEvent evt)
        {
            if (!_open || GameHost.Instance is not { } host) return;
            if (evt.pointerType == UnityEngine.UIElements.PointerType.mouse && evt.button != 0) return;
            if (Ui.Instance is { Pause: { Blocking: true } }) return;
            if (!_exchange) { host.TapUpdates(ConfirmKey); return; }
            Vector2 at = evt.position;
            if (_picked) { if (_back.worldBound.Contains(at)) host.TapUpdates(CancelAction); return; }
            if (_done.worldBound.Contains(at)) host.TapUpdates(SelectAction);
            else if (_heldColumn.worldBound.Contains(at)) { if (_side != 0) host.TapUpdates(LeftKey); }
            else if (_gearColumn.worldBound.Contains(at) && _side != 1) host.TapUpdates(RightKey);
        }

        private static VisualElement Column(VisualElement parent, string title, out Label heading)
        {
            var column = Box(parent, "br-col", PickingMode.Position);
            column.AddToClassList("br-section");
            heading = Ui.Label(column, "br-col-title", title);
            return column;
        }

        private static VisualElement Box(VisualElement parent, string style, PickingMode picking = PickingMode.Ignore)
        {
            var e = new VisualElement { pickingMode = picking };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        private static void Visible(VisualElement e, bool visible)
        {
            var v = visible ? Visibility.Visible : Visibility.Hidden;
            if (e.style.visibility.value != v) e.style.visibility = v;
        }

        private static float EaseOut(float t) { float u = 1f - t; return 1f - u * u * u; }

        /// <summary>0 to 1 with about 10 % overshoot.</summary>
        private static float BackOut(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private static string[] Series(string prefix, int count)
        {
            var strings = new string[count];
            for (int i = 0; i < count; i++) strings[i] = prefix + i.ToString(CultureInfo.InvariantCulture);
            return strings;
        }

        /// <summary>
        /// Fallback backdrop behind the panel: a deep sea-glass wash, lighter toward the top left (one quad with a
        /// colour per corner). Shown in Classic and whenever no captured frame or glass/blur backdrop is active.
        /// </summary>
        private sealed class Backdrop : VisualElement
        {
            private static readonly Color32 TopLeft = new(22, 58, 68, 255), TopRight = new(11, 34, 44, 255);
            private static readonly Color32 BottomLeft = new(9, 30, 39, 255), BottomRight = new(4, 14, 20, 255);
            private bool _showGradient = true;

            internal bool ShowGradient
            {
                get => _showGradient;
                set { if (_showGradient != value) { _showGradient = value; MarkDirtyRepaint(); } }
            }

            internal Backdrop() => generateVisualContent += Generate;

            private void Generate(MeshGenerationContext context)
            {
                if (!_showGradient) return;
                var r = contentRect;
                if (r.width < 1 || r.height < 1) return;
                // The whole screen, whatever the container the layer sits in: a safe area narrower than the
                // screen must not leave the game's own picture showing at the sides.
                r = panel?.visualTree is { } tree ? this.WorldToLocal(tree.worldBound) : new Rect(0, 0, layout.width, layout.height);
                var mesh = context.Allocate(4, 6);
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = TopLeft });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = TopRight });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = BottomRight });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = BottomLeft });
                mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
            }
        }

        /// <summary>
        /// "+N unit" as masked text: a dim copy, and a bright copy in a clip that uncovers it as the count goes in, with
        /// a glint at the sweep's edge. It pops once when the count lands. Lane B182: the clip keeps the text's width
        /// and slides (a translate, its copy sliding back the other way), so the sweep needs no layout pass per frame;
        /// its progress follows the count at the count's own speed (<see cref="CountFollow"/>).
        /// </summary>
        private sealed class Amount
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _clip, _edge;
            private readonly Label _dim, _lit;
            private readonly CountFollow _sweep = new();
            private long _value = -1;
            private float _set = -1f, _pop = LandPop, _width;
            private bool _full;

            internal Amount(VisualElement parent, string style)
            {
                Root = Box(parent, "br-amount");
                Root.AddToClassList(style);
                _dim = Ui.Label(Root, "br-amount-dim");
                _clip = Box(Root, "br-amount-clip");
                _lit = Ui.Label(_clip, "br-amount-lit");
                _edge = Box(_clip, "br-amount-edge");
                // The bright copy and its clip keep the text's own width (a share of the element's would sweep past
                // the text wherever the element is laid out wider than it); only their translates move per frame.
                _dim.RegisterCallback<GeometryChangedEvent>(e =>
                {
                    _width = e.newRect.width;
                    _lit.style.width = _width;
                    if (!CountFollow.Legacy) _clip.style.width = _width;
                    _set = -1f;
                    Show();
                });
                Reset();
            }

            internal void Reset()
            {
                _sweep.Reset();
                _set = -1f;
                _pop = LandPop;
                Root.style.scale = new StyleScale(new Scale(Vector3.one));
                _clip.style.translate = new StyleTranslate(new Translate(new Length(-100000f), new Length(0f)));
            }

            internal void Render(long value, string unit, float progress)
            {
                if (value != _value)
                {
                    _value = value;
                    string t = "+" + value.ToString("N0", Numbers) + unit;
                    _dim.text = t; _lit.text = t;
                }
                bool fresh = _sweep.Fresh;
                _sweep.Aim(Mathf.Clamp01(progress));
                if (fresh) _full = _sweep.Shown >= 1f;
                // a count that was skipped shows its end in this frame, with the labels that say so
                Show();
            }

            /// <summary>Slides the bright copy's clip to the sweep and shows the glint while it is under way.</summary>
            private void Show()
            {
                float p = _sweep.Shown;
                if (p < 0f || _width <= 0f || Math.Abs(p - _set) <= 0.0005f) return;
                _set = p;
                if (CountFollow.Legacy)
                {
                    // (--results-legacy: the clip's width as before lane B182, a layout pass per frame)
                    _clip.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(0f)));
                    _clip.style.width = p * _width;
                }
                else
                {
                    float hidden = (1f - p) * _width;
                    _clip.style.translate = new StyleTranslate(new Translate(new Length(-hidden), new Length(0f)));
                    _lit.style.translate = new StyleTranslate(new Translate(new Length(hidden), new Length(0f)));
                }
                Visible(_edge, p > 0.002f && p < 0.998f);
            }

            internal void Tick(float dt, ref double motion, ref bool behind)
            {
                if (_sweep.Fresh) return;
                float was = _sweep.Shown;
                if (was != _sweep.Target) behind = true;
                _sweep.Step(dt);
                float p = _sweep.Shown;
                motion += Math.Abs(p - was);
                Show();
                if (p >= 1f && !_full) _pop = 0f;
                _full = p >= 1f;
                if (_pop >= LandPop) return;
                _pop = Mathf.Min(LandPop, _pop + dt);
                float scale = 1f + 0.12f * Mathf.Sin(_pop / LandPop * Mathf.PI);
                Root.style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
            }
        }

        /// <summary>A character's row: name, sphere level, the bar to the next level with its pips, and the AP.</summary>
        private sealed class MemberRow
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _growth, _fill, _flash;
            private readonly VisualElement[] _pips = new VisualElement[MaxPips];
            private readonly float[] _pipAge = new float[MaxPips];
            private readonly Label _name, _level, _more, _next;
            private readonly Amount _ap;
            private readonly CountFollow _bar = new();
            private string _language;
            private int _character = -1, _names = -1, _levels = -1, _gained, _shownPips;
            private long _nextValue = long.MinValue;
            private float _age, _in, _setFill = -1f, _flashAge = FlashTime;
            private bool _front, _levelUp;

            internal MemberRow(VisualElement parent)
            {
                Root = Box(parent, "ui-row", PickingMode.Position);
                Root.AddToClassList("br-member");
                _flash = Box(Root, "br-flash");
                _name = Ui.Label(Root, "br-name");
                _growth = Box(Root, "br-growth");
                _level = Ui.Label(_growth, "br-level");
                var bar = Box(_growth, "br-bar");
                _fill = Box(bar, "br-bar-fill");
                var pips = Box(_growth, "br-pips");
                for (int i = 0; i < MaxPips; i++) _pips[i] = Box(pips, "br-pip");
                _more = Ui.Label(pips, "br-more");
                _next = Ui.Label(_growth, "br-next");
                _ap = new Amount(Box(Root, "br-ap-cell"), "br-ap");
                Restart();
                Ui.Show(Root, false);
            }

            internal void Restart()
            {
                _character = -1; _age = 0f; _in = -1f; _setFill = -1f; _flashAge = FlashTime;
                _levelUp = false; _shownPips = 0; _gained = 0;
                _bar.Reset();
                _ap.Reset();
                for (int i = 0; i < MaxPips; i++) { Ui.Show(_pips[i], false); _pipAge[i] = PipPop; }
                Ui.Show(_more, false);
                _flash.style.opacity = 0f;
                Root.style.opacity = 0f;
            }

            internal void Render(Snapshot s, UiText text, in ResultsModel.Member m, bool growth, bool compact)
            {
                Ui.Show(Root, true);
                int names = BattleData.Shared.NamesVersion;
                if (m.Character != _character || names != _names || !ReferenceEquals(text.Language, _language))
                {
                    if (_character >= 0 && m.Character != _character) Restart();
                    _character = m.Character; _names = names; _language = text.Language;
                    Ui.Text(_name, BattleHudView.Name(s, text, m.Character));
                }
                if (m.InParty != _front) { _front = m.InParty; Root.EnableInClassList("br-front", _front); }
                Ui.Show(_growth, growth && !compact);
                if (m.Levels != _levels) { _levels = m.Levels; _level.text = "S.Lv " + m.Levels.ToString(Numbers); }
                long next = !growth ? -1 : m.NextAp <= 0 ? -2 : m.ToNext;
                if (next != _nextValue)
                {
                    _nextValue = next;
                    _next.text = next == -1 ? "" : next == -2 ? "to next: -----" : "to next: " + next.ToString("N0", Numbers);
                }
                _ap.Render(m.Earned, " AP", m.Progress);
                _ap.Root.EnableInClassList("br-zero", m.Earned == 0);
                // one continuous value across levels: the whole part is the levels gained, the rest the bar
                _gained = growth ? m.LevelsGained : 0;
                _bar.Aim(growth ? m.LevelsGained + m.Fill : 0f);
                if (m.LevelUp && !_levelUp) _flashAge = 0f;
                _levelUp = m.LevelUp;
            }

            internal void Tick(float dt, int index, ref double motion, ref bool behind)
            {
                if (_in < 1f)
                {
                    _age += dt;
                    float t = Mathf.Clamp01((_age - index * RowStagger) / RowIn);
                    if (t != _in)
                    {
                        _in = t;
                        float e = EaseOut(t);
                        Root.style.opacity = e;
                        Root.style.translate = new StyleTranslate(new Translate(new Length(-28f * (1f - e)), new Length(0f)));
                    }
                }
                _ap.Tick(dt, ref motion, ref behind);
                if (_flashAge < FlashTime)
                {
                    _flashAge = Mathf.Min(FlashTime, _flashAge + dt);
                    _flash.style.opacity = 0.38f * (1f - _flashAge / FlashTime);
                }
                if (_bar.Fresh) return;
                float was = _bar.Shown;
                if (was != _bar.Target) behind = true;
                _bar.Step(dt);
                float v = _bar.Shown;
                motion += Math.Abs(v - was);
                int whole = Math.Max(0, Math.Min((int)(v + 0.0001f), _gained));
                if (whole != _shownPips) Pips(whole);
                float width = Mathf.Clamp01(v - whole);
                if (Math.Abs(width - _setFill) > 0.0005f)
                {
                    _setFill = width;
                    // Lane B182: the fill keeps the bar's width and slides in from the left (a translate, clipped by
                    // the bar), so a rising bar needs no layout pass per frame
                    if (CountFollow.Legacy)
                    {
                        _fill.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(0f)));
                        _fill.style.width = Length.Percent(width * 100f);
                    }
                    else _fill.style.translate = new StyleTranslate(new Translate(Length.Percent((width - 1f) * 100f), new Length(0f)));
                }
                int popping = Math.Min(_shownPips, MaxPips);
                for (int i = 0; i < popping; i++)
                {
                    if (_pipAge[i] >= PipPop) continue;
                    _pipAge[i] = Mathf.Min(PipPop, _pipAge[i] + dt);
                    float scale = BackOut(Mathf.Clamp01(_pipAge[i] / PipPop));
                    _pips[i].style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
                }
            }

            /// <summary>Shows <paramref name="whole"/> level pips; new ones pop in one after another and flash the row.</summary>
            private void Pips(int whole)
            {
                for (int i = 0; i < MaxPips; i++)
                {
                    bool show = i < whole;
                    if (show && i >= _shownPips)
                    {
                        _pipAge[i] = -(i - _shownPips) * PipStagger;
                        _pips[i].style.scale = new StyleScale(new Scale(Vector3.zero));
                    }
                    Ui.Show(_pips[i], show);
                }
                if (whole > _shownPips) _flashAge = 0f;
                _shownPips = whole;
                Ui.Show(_more, whole > 0);
                Ui.Text(_more, Plus[Math.Min(whole, Plus.Length - 1)]);
            }
        }

        /// <summary>An item won: its 2D game icon, name and count.</summary>
        private sealed class ItemRow
        {
            internal readonly VisualElement Root;
            private readonly ItemIconElement _icon;
            private readonly Label _badge, _name, _count;
            private string _language;
            private int _id = -1;

            internal ItemRow(VisualElement parent)
            {
                Root = Box(parent, "br-item", PickingMode.Position);
                _icon = new ItemIconElement();
                _icon.AddToClassList("br-item-icon");
                Root.Add(_icon);
                _badge = Ui.Label(Root, "br-item-badge");
                Ui.Show(_badge, false);
                _name = Ui.Label(Root, "br-item-name");
                _count = Ui.Label(Root, "br-item-count");
                Ui.Show(Root, false);
            }

            internal void RefreshIcon(int surveyOption) =>
                _icon.SetIcon(surveyOption == 1 || _id < 0 ? -1 : ItemIcons.IconOf(_id));

            internal void Render(UiText text, ItemStack item, int surveyOption)
            {
                Ui.Show(Root, true);
                if (item.Id != _id || !ReferenceEquals(text.Language, _language))
                {
                    _id = item.Id; _language = text.Language;
                    Ui.Text(_name, text.Kernel(item.Id));
                }
                bool badge = surveyOption == 1;
                Ui.Show(_badge, badge);
                _icon.SetIcon(badge ? -1 : ItemIcons.IconOf(item.Id));
                if (badge)
                {
                    int raw = item.Id & 0x0fff;
                    bool sphere = raw >= 70 && raw <= 99;
                    bool heal = raw <= 9 || (raw >= 20 && raw <= 22);
                    Ui.Text(_badge, sphere ? "S" : heal ? "+" : "I");
                    _badge.style.backgroundColor = sphere
                        ? new Color(0.51f, 0.85f, 0.92f)
                        : heal ? new Color(0.49f, 0.86f, 0.63f) : new Color(0.95f, 0.78f, 0.53f);
                }
                Ui.Text(_count, Times[Math.Min((int)item.Count, Times.Length - 1)]);
            }
        }

        /// <summary>Lane B107: one small framed 3D equipment viewport tile inside Equipment won.</summary>
        private sealed class SpoilTile
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _frame;
            private readonly SpoilModelElement _viewport;
            private readonly Label _caption;
            private float _tileSize = -1f, _captionHeight = -1f, _marginRight = -1f, _marginBottom = -1f;

            internal SpoilTile(VisualElement parent, SpoilsModelStage stage)
            {
                Root = Box(parent, "br-spoil-card");
                _frame = Box(Root, "br-spoil-frame");
                _viewport = new SpoilModelElement(stage);
                _frame.Add(_viewport);
                _caption = Ui.Label(Root, "br-spoil-caption");
                Ui.Show(Root, false);
            }

            internal void Configure(string label, float tileSize, float captionHeight, float marginRight, float marginBottom)
            {
                Ui.Show(Root, true);
                if (tileSize != _tileSize || captionHeight != _captionHeight)
                {
                    _tileSize = tileSize; _captionHeight = captionHeight;
                    Root.style.width = tileSize;
                    Root.style.height = tileSize + captionHeight;
                    _frame.style.width = tileSize;
                    _frame.style.height = tileSize;
                    Ui.Show(_caption, captionHeight > 0f);
                }
                if (marginRight != _marginRight) { _marginRight = marginRight; Root.style.marginRight = marginRight; }
                if (marginBottom != _marginBottom) { _marginBottom = marginBottom; Root.style.marginBottom = marginBottom; }
                if (captionHeight > 0f) Ui.Text(_caption, label);
            }

            internal void Sync(int slot) => _viewport.Sync(slot);
        }
    }
}
