using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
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
    ///
    /// Lane B360 (owner report 2026-12-14 10:08): each row of the gear won shows the piece's slot dots (the field
    /// menu's, <see cref="EquipmentModel.SlotDots"/>) and its sell value (<see cref="SellValue"/>, the game's own
    /// price from the native record); the card under the pointer says the exact price.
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
        private const float PanelIn = 0.26f, PipPop = 0.2f, PipStagger = 0.07f;
        private const float FlashTime = 0.45f, LandPop = 0.22f;
        private const float NormalMemberH = 46f, DenseMemberH = 32f;
        private const float NormalItemH = 36f, TightItemH = 28f, ExchangeTightRowH = 32f;
        private const float EmptyLineH = 24f, CountedLineH = 38f, ExchangeGearTop = 24f;
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private const string Active = "br-section-active", TitleActive = "br-col-title-active";
        private static readonly CultureInfo Numbers = CultureInfo.InvariantCulture;
        private static readonly string[] Plus = Series("+", 100), Times = Series("×", 256), SphereLevels = Series("S.Lv ", 100);

        private readonly Backdrop _root;
        private readonly VisualElement _backdropLayer, _panel, _head, _apSection, _apRows, _spoils, _leftPane, _normalCols, _gilSection, _countedBox, _itemsColumn, _gearColumn, _gearBox, _heldColumn, _fullBox, _hintRow;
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
        // Lane B360 (owner report 2026-12-14 10:08): each piece's slot dots (the field menu's) and its sell value in
        // its row. A row that cannot hold name, dots, value and owner on one line runs on two (GearRowParts); the
        // rows' texts are written again only when their record changes, as the rest of this screen.
        private readonly GearRowParts _gearParts;
        private readonly List<string> _gearDots = new(), _gearValues = new(), _dotsShown = new(), _valuesShown = new();
        private readonly List<bool> _partsValid = new();
        private readonly List<WonGearCard.Record> _partsRecord = new();
        /// <summary>For the checks with staged results (<see cref="Staged"/>): the native records the rows read.</summary>
        internal byte[] StagedGearRecords;
        private readonly VisualElement _card;
        private readonly Label _cardName, _cardKind, _cardStats, _cardFormula, _cardSell;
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
        private float _fadeOut = 1;
        // Lane B314: smooth single-curve animators (all structs, zero per-frame garbage, zero layout writes once settled).
        private ResultsSizeAnimator _appearAnim, _headMarginAnim;
        private ResultsSizeAnimator _apHeightAnim;
        private float _apFadeT = 1f;
        private bool _apFadeActive;
        private ResultsSizeAnimator _countedHeightAnim, _countedMarginAnim, _countedOpacityAnim;
        private ResultsSizeAnimator _noItemsHeightAnim, _noItemsOpacityAnim;
        private ResultsSizeAnimator _gearRowHeightAnim, _gearBoxHeightAnim, _gearTopAnim;
        private ResultsSizeAnimator _noGearHeightAnim, _noGearOpacityAnim;
        private ResultsSizeAnimator _heldRowHeightAnim;
        private ResultsSizeAnimator _trayHeightAnim, _trayMarginAnim, _trayOpacityAnim;
        private ResultsSizeAnimator _exchangeAnim, _spoilsHeightAnim;
        private ResultsSizeAnimator _fullHeightAnim, _fullMarginAnim, _fullOpacityAnim;
        private ResultsSizeAnimator _doneOpacityAnim, _backOpacityAnim;
        private bool _firstOpenRender, _apHeightLocked, _spoilsHeightLocked;
        private int _apColsTarget = 1, _apColsShown = 1;
        private bool _apCompactSwapped, _apWaitingSync, _lastExchangeForAnim, _lastHeldForAnim, _lastGearFull, _trayWantEmpty = true;
        private bool _lastFrameAnimating;
        private float _lastFrameCurveStep;
        private float _lastPanelStep, _lastApStep, _lastSpoilsStep, _lastItemsStep, _lastGilStep, _lastGearStep, _lastExchangeWStep, _lastExchangeFadeStep, _lastTrayStep, _lastFullStep;
        private bool _lastApLockedForTest;
        private readonly float[] _lastRowHStep = new float[ResultsModel.MaxMembers];
        private readonly float[] _lastRowSlideStep = new float[ResultsModel.MaxMembers];
        private readonly float[] _lastItemHStep = new float[MaxItems];
        private int _lastTrayKey = int.MinValue, _lastGearCount, _lastHeldCount, _lastItemCount;
        private string _fullTextKey = "";
        private float _appliedAppear = -1f, _appliedHeadMargin = -1f, _appliedApHeight = -1f, _appliedApOpacity = -1f;
        private float _appliedCountedH = -1f, _appliedCountedM = -1f, _appliedCountedO = -1f;
        private float _appliedNoItemsH = -1f, _appliedNoItemsO = -1f;
        private float _appliedGearRowH = -1f, _appliedGearBoxH = -1f, _appliedGearTop = -1f;
        private float _appliedNoGearH = -1f, _appliedNoGearO = -1f, _appliedHeldRowH = -1f;
        private float _appliedTrayH = -1f, _appliedTrayM = -1f, _appliedTrayO = -1f, _appliedGridScale = -1f, _lastGridMaxW;
        private float _appliedExchange = -1f, _appliedSpoilsH = -1f;
        private float _appliedFullH = -1f, _appliedFullM = -1f, _appliedFullO = -1f, _appliedFullTextO = -1f;
        private float _appliedDoneO = -1f, _appliedBackO = -1f;
        private readonly bool[] _rowSeen = new bool[ResultsModel.MaxMembers];
        private readonly int[] _memberSlotOrder = new int[ResultsModel.MaxMembers];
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
        internal VisualElement FullBannerElement => _fullBox;
        internal int MemberRowCount => _rows.Length;
        internal VisualElement MemberRowElement(int i) => (uint)i < (uint)_rows.Length ? _rows[i].Root : null;
        internal int ItemRowCount => _items.Length;
        internal VisualElement ItemRowElement(int i) => (uint)i < (uint)_items.Length ? _items[i].Root : null;
        internal int ActiveMemberCount => _count;
        internal bool IsAnimatingForTest => _lastFrameAnimating || AnyAnimatorActive;
        internal float CurveMaxStepForTest(float dt) => _lastFrameCurveStep;

        /// <summary>
        /// Per-element curve allowance for <see cref="ResultsSmoothSelfTest"/>: separates position shift (from parent
        /// panel/section growth) from the element's own size change so a snapped row height cannot hide behind an
        /// unrelated spoils or exchange curve.
        /// </summary>
        internal void CurveMaxStepForElement(string name, out float posAllowed, out float sizeAllowed)
        {
            const float pad = 1.5f;
            const float margin = 1.15f;
            float baseLim = ResultsSmoothSelfTest.BaseStepLimit;
            if (!IsAnimatingForTest) { posAllowed = baseLim; sizeAllowed = baseLim; return; }

            if (name.StartsWith("row", StringComparison.Ordinal) && int.TryParse(name.AsSpan(3), out int ri) && (uint)ri < (uint)_lastRowHStep.Length)
            {
                float ownSize = _lastApLockedForTest ? Math.Max(_lastRowHStep[ri], _lastApStep) : _lastRowHStep[ri];
                float ownPos = _lastPanelStep * 0.65f + _lastApStep + _lastRowSlideStep[ri];
                sizeAllowed = Math.Max(baseLim, ownSize * margin + pad);
                posAllowed = Math.Max(baseLim, ownPos * margin + pad);
                return;
            }
            if (name.StartsWith("item", StringComparison.Ordinal) && int.TryParse(name.AsSpan(4), out int ii) && (uint)ii < (uint)_lastItemHStep.Length)
            {
                float ownSize = Math.Max(_lastItemHStep[ii], _lastExchangeWStep * 0.55f);
                float ownPos = _lastPanelStep + _lastItemsStep + _lastExchangeWStep;
                sizeAllowed = Math.Max(baseLim, ownSize * margin + pad);
                posAllowed = Math.Max(baseLim, ownPos * margin + pad);
                return;
            }
            switch (name)
            {
                case "full":
                    sizeAllowed = Math.Max(baseLim, _lastFullStep * margin + pad);
                    posAllowed = Math.Max(baseLim, _lastPanelStep * margin + pad);
                    return;
                case "tray":
                    sizeAllowed = Math.Max(baseLim, Math.Max(_lastTrayStep, _lastExchangeWStep) * margin + pad);
                    posAllowed = Math.Max(baseLim, (_lastPanelStep + _lastGearStep + _lastExchangeWStep) * margin + pad);
                    return;
                case "ap":
                    sizeAllowed = Math.Max(baseLim, _lastApStep * margin + pad);
                    posAllowed = Math.Max(baseLim, _lastPanelStep * margin + pad);
                    return;
                case "hint":
                    sizeAllowed = baseLim;
                    posAllowed = Math.Max(baseLim, _lastPanelStep * margin + pad);
                    return;
                case "gil":
                case "items":
                case "held":
                    sizeAllowed = Math.Max(baseLim, Math.Max(_lastSpoilsStep, Math.Max(_lastExchangeWStep, _lastExchangeFadeStep)) * margin + pad);
                    posAllowed = Math.Max(baseLim, Math.Max(_lastPanelStep, _lastExchangeWStep) * margin + pad);
                    return;
                case "gear":
                    sizeAllowed = Math.Max(baseLim, Math.Max(_lastSpoilsStep, _lastExchangeWStep) * margin + pad);
                    posAllowed = Math.Max(baseLim, Math.Max(_lastPanelStep, _lastExchangeWStep) * margin + pad);
                    return;
                default:
                    float g = Math.Max(baseLim, _lastFrameCurveStep);
                    posAllowed = g;
                    sizeAllowed = g;
                    return;
            }
        }

        private bool AnyAnimatorActive
        {
            get
            {
                if (_appearAnim.Active || _headMarginAnim.Active || _apHeightAnim.Active || _apFadeActive
                    || _countedHeightAnim.Active || _countedMarginAnim.Active || _countedOpacityAnim.Active
                    || _noItemsHeightAnim.Active || _noItemsOpacityAnim.Active
                    || _gearRowHeightAnim.Active || _gearBoxHeightAnim.Active || _gearTopAnim.Active
                    || _noGearHeightAnim.Active || _noGearOpacityAnim.Active || _heldRowHeightAnim.Active
                    || _trayHeightAnim.Active || _trayMarginAnim.Active || _trayOpacityAnim.Active
                    || _exchangeAnim.Active || _spoilsHeightAnim.Active
                    || _fullHeightAnim.Active || _fullMarginAnim.Active || _fullOpacityAnim.Active
                    || _doneOpacityAnim.Active || _backOpacityAnim.Active)
                    return true;
                for (int i = 0; i < _rows.Length; i++) if (_rows[i].IsAnimating) return true;
                for (int i = 0; i < _items.Length; i++) if (_items[i].IsAnimating) return true;
                return false;
            }
        }

        private float ComputeFrameCurveBound(float stepDt)
        {
            _lastApLockedForTest = _apHeightLocked;
            if (!AnyAnimatorActive)
            {
                _lastPanelStep = _lastApStep = _lastSpoilsStep = _lastItemsStep = _lastGilStep = _lastGearStep = _lastExchangeWStep = _lastExchangeFadeStep = _lastTrayStep = _lastFullStep = 0f;
                Array.Clear(_lastRowHStep, 0, _lastRowHStep.Length);
                Array.Clear(_lastRowSlideStep, 0, _lastRowSlideStep.Length);
                Array.Clear(_lastItemHStep, 0, _lastItemHStep.Length);
                return 0f;
            }
            float apStep = _apHeightLocked ? _apHeightAnim.MaxCurveStep(stepDt) : 0f;
            float maxRowSlide = 0f;
            for (int i = 0; i < _rows.Length; i++)
            {
                float rh = _rows[i].HeightCurveStep(stepDt);
                float rs = _rows[i].SlideCurveStep(stepDt);
                _lastRowHStep[i] = rh;
                _lastRowSlideStep[i] = rs;
                if (!_apHeightLocked) apStep += rh;
                if (rs > maxRowSlide) maxRowSlide = rs;
            }
            float itemsStep = _noItemsHeightAnim.MaxCurveStep(stepDt);
            for (int i = 0; i < _items.Length; i++)
            {
                float ih = _items[i].HeightCurveStep(stepDt);
                _lastItemHStep[i] = ih;
                itemsStep += ih;
            }
            float gilStep = _countedHeightAnim.MaxCurveStep(stepDt) + _countedMarginAnim.MaxCurveStep(stepDt);
            float trayStep = _trayHeightAnim.MaxCurveStep(stepDt) + _trayMarginAnim.MaxCurveStep(stepDt);
            float gearStep = _gearBoxHeightAnim.MaxCurveStep(stepDt) + _gearTopAnim.MaxCurveStep(stepDt)
                + _noGearHeightAnim.MaxCurveStep(stepDt) + trayStep;
            float spoilsStep = Math.Max(_spoilsHeightAnim.MaxCurveStep(stepDt), Math.Max(gilStep, Math.Max(itemsStep, gearStep)));
            float fullStep = _fullHeightAnim.MaxCurveStep(stepDt) + _fullMarginAnim.MaxCurveStep(stepDt);
            float panelStep = _appearAnim.MaxCurveStep(stepDt) * 16f + _headMarginAnim.MaxCurveStep(stepDt)
                + apStep + spoilsStep + fullStep;
            float spoilsW = _spoils.layout.width > 1f ? _spoils.layout.width : 1046f;
            float spoilsH = _spoils.layout.height > 1f ? _spoils.layout.height : 320f;
            // Under the _leftPane swap, _gearColumn shifts by 1/6 of spoilsW while _normalCols/_heldColumn cross-fade
            // linearly across the 0.50 midpoint (analytical fade step = 2 * exStep * min(colW, spoilsH)).
            float exStep = _exchangeAnim.Active ? _exchangeAnim.MaxCurveStep(stepDt) : 0f;
            float colWidthStep = exStep * (spoilsW * 0.25f);
            float colFadeStep = exStep * 2f * Math.Min(spoilsW * 0.35f, spoilsH);
            _lastApStep = apStep;
            _lastItemsStep = itemsStep;
            _lastGilStep = gilStep;
            _lastGearStep = gearStep;
            _lastTrayStep = trayStep;
            _lastFullStep = fullStep;
            _lastSpoilsStep = spoilsStep;
            _lastPanelStep = panelStep;
            _lastExchangeWStep = colWidthStep;
            _lastExchangeFadeStep = colFadeStep;
            float bound = Math.Max(Math.Max(panelStep, Math.Max(colWidthStep, colFadeStep)), maxRowSlide);
            return bound * 1.15f + 1.5f;
        }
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
            _panel.usageHints = UsageHints.DynamicTransform;
            _panel.style.position = Position.Relative;
            _panel.pickingMode = PickingMode.Position;
            // trickle-down: the gear rows stop their clicks, and the panel must still see the ones they don't use
            _panel.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            _head = Box(_panel, "br-head");
            Ui.Label(_head, "ui-title", "Battle results");
            _phase = Ui.Label(_head, "br-phase");

            _apSection = Box(_panel, "br-members");
            _apSection.AddToClassList("br-section");
            var apHead = Box(_apSection, "br-section-head");
            Ui.Label(apHead, "br-label", "AP earned");
            _bonus = Ui.Label(apHead, "br-bonus");
            _apRows = Box(_apSection, "br-ap-rows");
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new MemberRow(_apRows);

            _spoils = Box(_panel, "br-spoils");
            // Left pane glides 2/3 <-> 1/2 while [Gil | Items] and [Equipment held] cross-fade cleanly inside it
            // without ever squeezing all four columns side-by-side into narrow slivers.
            _leftPane = Box(_spoils, "br-spoils-left");
            _normalCols = Box(_leftPane, "br-spoils-normal");
            _normalCols.usageHints = UsageHints.DynamicTransform;
            _gilSection = Column(_normalCols, "Gil", out _);
            _gilSection.AddToClassList("br-col-gil");
            _gil = new Amount(_gilSection, "br-gil");
            var party = Box(_gilSection, "br-party");
            Ui.Label(party, "br-party-label", "Party gil");
            _party = Ui.Label(party, "br-party-value");
            _countedBox = Box(_gilSection, "br-counted-box");
            _counted = Ui.Label(_countedBox, "br-counted");
            Ui.Show(_countedBox, false);

            _itemsColumn = Column(_normalCols, "Items", out _);
            _itemsColumn.AddToClassList("br-col-items");
            for (int i = 0; i < _items.Length; i++) _items[i] = new ItemRow(_itemsColumn);
            _noItems = Ui.Label(_itemsColumn, "br-empty", "No items");

            // the exchange replaces the gil and item pages, as the game's does (the AP rows stay)
            _heldColumn = Column(_leftPane, "Equipment held", out _heldTitle);
            _heldColumn.AddToClassList("br-col-held");
            _heldColumn.usageHints = UsageHints.DynamicTransform;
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
            _gearBox = Box(_gearColumn, "br-gear-box");
            _gear = ui.Menu(_gearBox, "spoils-gear");
            _gearParts = new GearRowParts(_gear);
            _noGear = Ui.Label(_gearColumn, "br-empty", "No equipment");
            // the pointer over a row of the gear won shows its card (the rows' own hover only moves the game's cursor)
            _gear.Root.RegisterCallback<PointerMoveEvent>(e => _hoverRow = GearRowAt(e.position));
            _gear.Root.RegisterCallback<PointerLeaveEvent>(_ => _hoverRow = -1);

            // Lane B107: 3D spoil preview tray strictly below the equipment text rows.
            _weaponModelLookup = LookupWeaponModel;
            _spoilLabelOf = g => _lastText != null ? _lastText.Gear(g) : "";
            _modelsTray = Box(_gearColumn, "br-models");
            _modelsGrid = Box(_modelsTray, "br-spoil-grid");
            _modelsGrid.usageHints = UsageHints.DynamicTransform;
            for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i] = new SpoilTile(_modelsGrid, _modelsStage);
            _modelsMore = Ui.Label(_modelsTray, "br-spoil-more");
            Ui.Show(_modelsTray, false);
            _root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (!_open) return;
                _lastTrayKey = int.MinValue;
                float fullH = _lastGearFull ? _fullHeightAnim.Target : 0f;
                ApplySpoilModelsLayout(_appearAnim.Value < 0.05f, _lastGearFull, fullH);
                if (_spoilsHeightLocked)
                {
                    float tgtSpoilsH = ComputeSpoilsTargetHeight(_lastExchangeForAnim, _count > 4, _lastItemCount,
                        _lastGearCount, _lastHeldCount, _countedOpacityAnim.Target > 0.5f, fullH);
                    _spoilsHeightAnim.SetTarget(tgtSpoilsH);
                }
            });

            _fullBox = Box(_panel, "br-full-box");
            _full = Ui.Label(_fullBox, "br-full");
            Ui.Show(_fullBox, false);

            _abilityName = id => _lastText != null ? _lastText.Kernel(id) : "";
            _card = Box(_root, "br-gear-card");
            _card.style.position = Position.Absolute;
            _cardName = Ui.Label(_card, "br-card-name");
            _cardKind = Ui.Label(_card, "br-card-kind");
            _cardStats = Ui.Label(_card, "br-card-stats");
            _cardSell = Ui.Label(_card, "br-card-sell");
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
            if (Staged == null && ResultsBackdropCapture.IsClosingState(e.State))
            {
                if (!_closing)
                {
                    _closing = true;
                    _fadeOut = CloseFadeStart(_appearAnim.Value, _fadeOut);
                }
            }
            var r = BattleData.Shared.Results;
            bool growth = BattleData.Shared.Available;
            if (Staged != null) { _stagedResults.Update(Staged, view, StagedAllowLeave); r = _stagedResults; growth = true; }

            _count = Math.Min(r.Count, _rows.Length);
            bool snapInitial = _firstOpenRender;
            bool tight = _count > 4;
            // The exchange needs the panel's height for its lists, and the AP is counted by then: the characters'
            // rows fold into columns of name and AP. With many characters every row is lower.
            bool compact = e.GearFull && e.State >= 0x1c && e.State <= 0x29;
            int apCols = compact ? (tight ? 3 : 2) : 1;
            _panel.EnableInClassList("br-tight", tight);

            SetAnim(ref _headMarginAnim, tight ? 0f : 6f, snapInitial);
            if (snapInitial)
            {
                _apColsShown = _apColsTarget = apCols;
                _apSection.EnableInClassList("br-compact", _apColsShown > 1);
                _apSection.EnableInClassList("br-dense", _apColsShown > 1 ? _apColsShown == 3 : tight);
                _apHeightLocked = false;
                _apCompactSwapped = true;
                _apWaitingSync = false;
                _apHeightAnim.Snap(ComputeApTargetHeight(compact, _count));
                _apFadeT = 1f;
                _apFadeActive = false;
                _apRows.style.height = StyleKeyword.Null;
                _appliedApHeight = -1f;
                ApplyOpacity(_apRows, 1f, ref _appliedApOpacity);
            }
            else if (apCols != _apColsTarget)
            {
                _apColsTarget = apCols;
                float tgtApH = ComputeApTargetHeight(compact, _count);
                if (_apHeightLocked)
                {
                    // Mid-transition reversal: keep C1 height velocity and exact opacity continuity with zero jump.
                    _apHeightAnim.SetTarget(tgtApH);
                    bool alreadyShowingTarget = _apColsShown == _apColsTarget;
                    _apFadeT = ReverseApFadePhase(_apFadeT, _apCompactSwapped);
                    _apCompactSwapped = alreadyShowingTarget;
                    _apWaitingSync = false;
                    _apFadeActive = true;
                }
                else
                {
                    float curApH = _apRows.layout.height > 1f ? _apRows.layout.height : ComputeApTargetHeight(_apColsShown > 1, _count);
                    _apHeightAnim.Snap(curApH);
                    _apHeightAnim.SetTarget(tgtApH);
                    _apHeightLocked = true;
                    _apCompactSwapped = false;
                    _apWaitingSync = false;
                    _apFadeT = 0f;
                    _apFadeActive = true;
                }
            }
            else if (_apHeightLocked)
            {
                _apHeightAnim.SetTarget(ComputeApTargetHeight(_apColsTarget > 1, _count));
            }
            if (_apColsShown == 1) _apSection.EnableInClassList("br-dense", tight);

            // While _apRows is fading out before a column-count midpoint swap, hold member row joins/leaves
            // steady so wrapping in 2/3-column mode cannot teleport an existing row across columns before opacity hits 0.
            bool holdMemberStructure = _apHeightLocked && !_apCompactSwapped;
            bool compactShown = _apColsShown > 1;
            float memberRowH = (compactShown || tight) ? DenseMemberH : NormalMemberH;
            if (!holdMemberStructure)
            {
                bool swapJustHappened = _apHeightLocked && _apCompactSwapped && (_apWaitingSync || _apFadeT <= 0.42f);
                _apWaitingSync = false;
                Array.Clear(_rowSeen, 0, _rowSeen.Length);
                for (int i = 0; i < _count; i++)
                {
                    int ch = r.Members[i].Character;
                    int slot = FindMemberSlot(ch);
                    bool joining = slot < 0;
                    if (joining) slot = PickFreeMemberSlot();
                    _rowSeen[slot] = true;
                    _memberSlotOrder[i] = slot;
                    if (joining)
                    {
                        int targetAt = i == 0 ? 0 : _apRows.IndexOf(_rows[_memberSlotOrder[i - 1]].Root) + 1;
                        int curAt = _apRows.IndexOf(_rows[slot].Root);
                        int insertAt = ComputeInsertIndex(curAt, targetAt, _apRows.childCount);
                        if (insertAt >= 0) _apRows.Insert(insertAt, _rows[slot].Root);
                        if (snapInitial || swapJustHappened) _rows[slot].SnapJoin(memberRowH);
                        else _rows[slot].BeginJoin(memberRowH);
                    }
                    else if (_rows[slot].IsLeaving)
                    {
                        _rows[slot].CancelLeave(memberRowH);
                    }
                    _rows[slot].Render(s, text, in r.Members[i], growth, compactShown, memberRowH, snapInitial || swapJustHappened);
                }
                for (int k = 0; k < _rows.Length; k++)
                {
                    if (_rows[k].IsShown && !_rowSeen[k] && !_rows[k].IsLeaving)
                    {
                        if (snapInitial || swapJustHappened) _rows[k].HideImmediate();
                        else _rows[k].BeginLeave();
                    }
                }
            }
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
            long counted = (long)r.GilCounted << 32 | r.GilStep;
            if (gilCounting && counted != _countedKey)
            {
                _countedKey = counted;
                _counted.text = r.GilCounted.ToString("N0", Numbers) + " of " + r.GilWon.ToString("N0", Numbers)
                    + " counted, +" + r.GilStep.ToString("N0", Numbers) + " per step";
            }
            SetAnim(ref _countedHeightAnim, gilCounting ? CountedLineH : 0f, snapInitial);
            SetAnim(ref _countedMarginAnim, gilCounting ? 4f : 0f, snapInitial);
            SetAnim(ref _countedOpacityAnim, gilCounting ? 1f : 0f, snapInitial);

            int items = Math.Min(e.Items.Count, MaxItems);
            _itemCountShown = items;
            _lastItemCount = items;
            _itemIconAtlasVersion = ItemIcons.AtlasVersion;
            float itemH = tight ? TightItemH : NormalItemH;
            for (int i = 0; i < _items.Length; i++)
                if (i < items) _items[i].Render(text, e.Items[i], SurveyItemOption, itemH, snapInitial);
                else _items[i].Hide(snapInitial);
            SetAnim(ref _noItemsHeightAnim, items == 0 ? EmptyLineH : 0f, snapInitial);
            SetAnim(ref _noItemsOpacityAnim, items == 0 ? 1f : 0f, snapInitial);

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
            float gearRowH = GearRowHeight(_exchange, tight);
            float heldRowH = tight ? ExchangeTightRowH : NormalItemH;
            SetAnim(ref _gearRowHeightAnim, gearRowH, snapInitial || _gearNames.Count == 0);
            SetAnim(ref _gearBoxHeightAnim, _gearNames.Count * gearRowH, snapInitial);
            SetAnim(ref _gearTopAnim, _exchange ? ExchangeGearTop : 0f, snapInitial);
            SetAnim(ref _noGearHeightAnim, _gearNames.Count == 0 ? EmptyLineH : 0f, snapInitial);
            SetAnim(ref _noGearOpacityAnim, _gearNames.Count == 0 ? 1f : 0f, snapInitial);
            SetAnim(ref _heldRowHeightAnim, heldRowH, snapInitial || !Shown(_heldColumn));

            _gear.Present(_gearNames, _exchange && (_side == 1 || _picked) ? e.CursorWon : -1, scope, null,
                !_exchange || wonActive ? null : _otherSide, _gearOwners, null);
            _gearRecordCount = _gearNames.Count == 0 ? 0 : Staged != null ? ReadStagedGear()
                : (GameHost.Instance?.Game?.BattleEndGear(_gearRecords) ?? 0);
            ShowGearParts();
            _cursorRow = wonActive && e.CursorWon >= 0 ? e.CursorWon : -1;
            _lastGearCount = _gearNames.Count;
            _lastText = text;

            // the gear held: the six rows the game shows from its list's top (keep last names while fading out)
            _top = Math.Max(0, e.Top);
            int total = view.GearCount;
            _lastTop = Math.Max(0, total - HeldRows);
            bool held = false;
            if (_exchange)
            {
                _heldNames.Clear(); _heldEnabled.Clear();
                for (int i = 0; i < HeldRows && _top + i < total; i++)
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
                held = _heldNames.Count > 0;
                _lastHeldCount = _heldNames.Count;
                _held.Present(_heldNames, (_side == 0 || _picked) ? e.Cursor : -1, scope, _heldEnabled,
                    _heldActive ? null : _otherSide);
                int above = held ? _top : 0, below = held ? Math.Max(0, total - _top - HeldRows) : 0;
                // hidden, they keep their height: the rows do not jump when the list reaches its end
                Visible(_above, above > 0); Visible(_below, below > 0);
                if (above != _aboveKey) { _aboveKey = above; _above.text = "↑  " + above.ToString(Numbers) + " more"; }
                if (below != _belowKey) { _belowKey = below; _below.text = "↓  " + below.ToString(Numbers) + " more"; }
            }
            Pump(s, state);

            // Gear full banner (smooth height + opacity; keep last text while collapsing out).
            _lastGearFull = e.GearFull;
            string fullText = !_exchange ? "Your equipment is full: next, choose what to keep."
                : state is 0x22 or 0x23 or 0x28 or 0x29 ? "The spoils include a weapon that cannot be left behind. Make room for it."
                : _picked ? "Now choose the piece to swap it with."
                : "Your equipment is full. Pick a piece you hold and a piece you won to swap them; what stays in the list on the right is left behind.";
            if (e.GearFull && !ReferenceEquals(fullText, _fullTextKey))
            {
                _fullTextKey = fullText;
                Ui.Text(_full, fullText);
            }
            float fullTargetH = e.GearFull ? EstimateFullHeight(fullText) : 0f;
            SetAnim(ref _fullHeightAnim, fullTargetH, snapInitial);
            SetAnim(ref _fullMarginAnim, e.GearFull ? 8f : 0f, snapInitial);
            SetAnim(ref _fullOpacityAnim, e.GearFull ? 1f : 0f, snapInitial);

            // Sync 3D spoils tray after target counts/exchange/full are known so it computes from final target bounds.
            long spoilsStart = openingStart != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            SyncSpoilModels(e.GearSpoils, snapInitial, e.GearFull, fullTargetH);
            if (spoilsStart != 0)
                FirstOpenSpoilsMs = (System.Diagnostics.Stopwatch.GetTimestamp() - spoilsStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            // Smooth exchange column transition (Gil+Items <-> Held, while Gear Won smoothly widens 1/3 <-> 1/2).
            bool wantExchangeCols = _exchange && held;
            if (snapInitial)
            {
                _lastExchangeForAnim = wantExchangeCols;
                _lastHeldForAnim = held;
                _exchangeAnim.Snap(wantExchangeCols ? 1f : 0f);
                _spoilsHeightLocked = false;
                _spoils.style.height = StyleKeyword.Null;
                _appliedSpoilsH = -1f;
                _spoilsHeightAnim.Snap(ComputeSpoilsTargetHeight(wantExchangeCols, tight, items, _gearNames.Count, _lastHeldCount, gilCounting, fullTargetH));
            }
            else if (wantExchangeCols != _lastExchangeForAnim)
            {
                _lastExchangeForAnim = wantExchangeCols;
                _lastHeldForAnim = held;
                _exchangeAnim.SetTarget(wantExchangeCols ? 1f : 0f);
                float curSpoilsH = _spoils.layout.height > 1f
                    ? _spoils.layout.height
                    : _spoilsHeightAnim.Value;
                float tgtSpoilsH = ComputeSpoilsTargetHeight(wantExchangeCols, tight, items, _gearNames.Count, _lastHeldCount, gilCounting, fullTargetH);
                _spoilsHeightAnim.Snap(curSpoilsH);
                _spoilsHeightAnim.SetTarget(tgtSpoilsH);
                _spoilsHeightLocked = true;
            }
            else if (_spoilsHeightLocked)
            {
                float tgtSpoilsH = ComputeSpoilsTargetHeight(wantExchangeCols, tight, items, _gearNames.Count, _lastHeldCount, gilCounting, fullTargetH);
                _spoilsHeightAnim.SetTarget(tgtSpoilsH);
            }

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

            SetAnim(ref _doneOpacityAnim, _exchange && !_picked ? 1f : 0f, snapInitial);
            SetAnim(ref _backOpacityAnim, _picked ? 1f : 0f, snapInitial);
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

            if (snapInitial)
            {
                _firstOpenRender = false;
                ApplyAnimatedStyles();
            }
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
        /// <summary>Lane B360, for the checks: gear row <paramref name="row"/>'s slot dots and sell value as shown ("" none).</summary>
        internal string GearDotsText(int row) => (uint)row < (uint)_gearDots.Count ? _gearDots[row] : "";
        internal string GearValueText(int row) => (uint)row < (uint)_gearValues.Count ? _gearValues[row] : "";
        /// <summary>For the checks: whether gear row <paramref name="row"/> runs on two lines, and its card's price line.</summary>
        internal bool GearRowTwoLine(int row) => _gearParts.IsTwoLine(row);
        internal string CardSellText => _cardSell.text;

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
                // Lane B360: what the piece sells for, exact (the row's value is abbreviated)
                string sell = SellValue.CardText(in r);
                Ui.Text(_cardSell, sell); Ui.Show(_cardSell, sell.Length > 0);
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

        /// <summary>Lane B360: the records the staged results' rows read (the checks), as the game's call would fill them.</summary>
        private int ReadStagedGear()
        {
            byte[] staged = StagedGearRecords;
            if (staged == null || staged.Length < WonGearCard.RecordBytes) return 0;
            int count = Math.Min(staged.Length, _gearRecords.Length) / WonGearCard.RecordBytes;
            Array.Clear(_gearRecords, 0, _gearRecords.Length);
            Array.Copy(staged, _gearRecords, count * WonGearCard.RecordBytes);
            return count;
        }

        /// <summary>
        /// Lane B360: each gear row's slot dots and sell value from its record, both kept from the update before unless
        /// the record changed (the rows' text is only written on a change, as the rest of this screen).
        /// </summary>
        private void ShowGearParts()
        {
            int rows = _gearNames.Count;
            while (_dotsShown.Count < rows)
            {
                _dotsShown.Add("");
                _valuesShown.Add("");
                _partsValid.Add(false);
                _partsRecord.Add(default);
            }
            _gearDots.Clear();
            _gearValues.Clear();
            for (int row = 0; row < rows; row++)
            {
                int index = WonGearCard.Find(_gearRecords, _gearRecordCount, _gearIds[row]);
                var r = index >= 0 ? WonGearCard.Read(_gearRecords, index) : default;
                var shown = _partsRecord[row];
                bool same = (index >= 0) == _partsValid[row] && (index < 0 || WonGearCard.Same(in r, in shown));
                if (!same)
                {
                    _partsValid[row] = index >= 0;
                    _partsRecord[row] = r;
                    _dotsShown[row] = index >= 0 ? WonGearCard.SlotDots(in r) : "";
                    _valuesShown[row] = index >= 0 ? SellValue.RowText(in r) : "";
                }
                _gearDots.Add(_dotsShown[row]);
                _gearValues.Add(_valuesShown[row]);
            }
            _gearParts.Sync(_gearDots, _gearValues);
        }

        /// <summary>A gear row's height for the mode: its one-line height, or the two-line height while any row runs on two.</summary>
        private float GearRowHeight(bool exchange, bool tight) => GearRowHeightOf(_gearParts, exchange, tight);

        /// <summary>As above for a list's parts (the checks lay the rows out the same way).</summary>
        internal static float GearRowHeightOf(GearRowParts parts, bool exchange, bool tight) =>
            parts.RowHeight(exchange ? (tight ? ExchangeTightRowH : NormalItemH) : tight ? TightItemH : NormalItemH);

        private int LookupWeaponModel(long key)
        {
            if (_weaponModelIds.TryGetValue(key, out int id)) return id;
            if (StateView3D.Instance?.Library is not { Open: true }) return 0;
            id = GameHost.Instance?.Game?.WeaponModel(key) ?? 0;
            _weaponModelIds[key] = id;
            return id;
        }

        private void SyncSpoilModels(IReadOnlyList<GearSpoil> spoils, bool snap, bool gearFull, float fullTargetH)
        {
            SpoilsModelResolver.Collect(spoils, _weaponModelLookup, _spoilLabelOf, _spoilModels, BattleView.MaxSpoilModels);
            ApplySpoilModelsLayout(snap, gearFull, fullTargetH);
        }

        private void ApplySpoilModelsLayout(bool snap = false, bool gearFull = false, float fullTargetH = 0f)
        {
            bool active = _open && SpoilsModelRules.Active() && !SpoilsModelStage.SuppressRender;
            _modelsEnabledLast = active;

            float rootW = _root.contentRect.width;
            float rootH = _root.contentRect.height;
            int hash = HashCode.Combine(active, _spoilModels.Count, _count, _exchange, _lastGearCount, gearFull,
                (int)Math.Round(rootW), (int)Math.Round(rootH));
            for (int i = 0; i < _spoilModels.Count; i++)
                hash = HashCode.Combine(hash, _spoilModels[i].ModelId, _spoilModels[i].SpoilIndex);
            if (!snap && hash == _lastTrayKey) return;
            _lastTrayKey = hash;

            if (!active || _spoilModels.Count == 0)
            {
                _lastPlan = default;
                _trayWantEmpty = true;
                SetAnim(ref _trayHeightAnim, 0f, snap);
                SetAnim(ref _trayMarginAnim, 0f, snap);
                SetAnim(ref _trayOpacityAnim, 0f, snap);
                if (snap || !Shown(_modelsTray))
                {
                    Ui.Show(_modelsTray, false);
                    for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
                    _modelsStage.Sync(_spoilModels, 0, StateView3D.Instance?.Library, false);
                }
                return;
            }

            // Compute target column width & available height from the TARGET layout dimensions (not mid-animation
            // heights), so the 3D spoils plan stays rock-steady while rows or exchange columns animate.
            float availPanelW = rootW > 1f ? Math.Min(1080f, rootW * 0.9f) : 1080f;
            float innerW = Math.Max(100f, availPanelW - 44f);
            int cols = _exchange ? 2 : 3;
            float availW = (innerW + 12f) / cols - 12f - 20f;

            bool tight = _count > 4;
            float headH = (tight ? 0f : 6f) + 30f;
            float apHeadH = 24f;
            float targetApH = ComputeApTargetHeight(_exchange, _count);
            float fullBlockH = gearFull ? (8f + (fullTargetH > 1f ? fullTargetH : 34f)) : 0f;
            float hintH = 54f;
            float availPanelH = rootH > 1f ? rootH : 900f;
            float spoilsH = availPanelH - 26f - headH - apHeadH - targetApH - 10f - fullBlockH - hintH;
            float colInnerH = spoilsH - 17f;
            float titleH = _wonTitle.layout.height > 1f ? _wonTitle.layout.height + 6f : 36.8f;
            float gearRowH = GearRowHeight(_exchange, tight);
            float textRowsBottom = titleH + (_exchange ? ExchangeGearTop : 0f) + _lastGearCount * gearRowH;
            float availH = colInnerH - textRowsBottom;

            var plan = SpoilsModelLayout.Compute(_spoilModels.Count, Math.Max(0f, availW - 1f), availH);
            _lastPlan = plan;
            if (plan.Empty)
            {
                _trayWantEmpty = true;
                SetAnim(ref _trayHeightAnim, 0f, snap);
                SetAnim(ref _trayMarginAnim, 0f, snap);
                SetAnim(ref _trayOpacityAnim, 0f, snap);
                if (snap || !Shown(_modelsTray))
                {
                    Ui.Show(_modelsTray, false);
                    for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
                    _modelsStage.Sync(_spoilModels, 0, StateView3D.Instance?.Library, false);
                }
                return;
            }

            _trayWantEmpty = false;
            Ui.Show(_modelsTray, true);
            float trayContentH = Math.Max(0f, plan.TotalHeight - SpoilsModelLayout.TopMargin);
            SetAnim(ref _trayHeightAnim, trayContentH, snap);
            SetAnim(ref _trayMarginAnim, SpoilsModelLayout.TopMargin, snap);
            SetAnim(ref _trayOpacityAnim, 1f, snap);

            // Cap grid width to plan.Columns so a 2x2 grid in a wide column (e.g. gear exchange) never wraps 3-across.
            float gridMaxW = plan.Columns * plan.TileSize + (plan.Columns - 1) * SpoilsModelLayout.Gap + 0.5f;
            _lastGridMaxW = gridMaxW;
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
            _lastTrayKey = int.MinValue;
            _trayWantEmpty = true;
            _modelsEnabledLast = false;
            _modelsExtraShown = -1;
            _trayHeightAnim.Snap(0f);
            _trayMarginAnim.Snap(0f);
            _trayOpacityAnim.Snap(0f);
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
            // Real-time dt clamped so a frame-rate drop never leaps across an animation curve.
            float rawDt = Mathf.Clamp(dt, 0f, 0.1f);
            float stepDt = ResultsSizeAnimator.ClampDt(dt);

            // Snapshot the active curve bound BEFORE stepping so a frame on which an animator finishes still reports
            // the legitimate curve step it took on this frame (with zero EndOfFrame dt skew).
            _lastFrameAnimating = AnyAnimatorActive;
            _lastFrameCurveStep = ComputeFrameCurveBound(stepDt);

            // (the panel fades out with the glass behind it; over the gradient, as in Classic, it stays as it was)
            if (FadesPanelOnClose(_closing, _hadBackdropThisOpen))
            {
                if (_fadeOut > 0f)
                {
                    _fadeOut = Mathf.MoveTowards(_fadeOut, 0f, rawDt / PcMenuBackdrop.FadeSeconds);
                    _root.style.opacity = PcMenuBackdrop.Ease(_fadeOut);
                }
            }
            else if (_appearAnim.Step(stepDt))
            {
                float e = _appearAnim.Value;
                _appliedAppear = e;
                _root.style.opacity = e;
                _panel.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(16f * (1f - e))));
            }

            // Refine _full banner target height once UI Toolkit measures its unconstrained wrapped text height.
            // Guard >= 24px (padding 11 + >=1 line) so a pre-text empty-label measurement (~11px) never crushes the banner.
            if (_fullOpacityAnim.Target > 0.5f && _full.layout.height >= 24f)
            {
                float measuredFull = _full.layout.height;
                if (Math.Abs(measuredFull - _fullHeightAnim.Target) > 1.0f)
                {
                    _fullHeightAnim.SetTarget(measuredFull);
                    _lastTrayKey = int.MinValue;
                    ApplySpoilModelsLayout(false, _lastGearFull, measuredFull);
                }
            }

            // Step all layout/size animators (returns false immediately once settled: zero style writes when idle).
            bool layoutChanged = false;

            // Lane B360: a gear row that does not fit on one line runs on two; the row and box heights follow. The
            // first reading after the screen opens is the rows' own shape while the panel is still fading in: a snap
            bool snap = !_gearParts.LaidOut;
            if (_gearParts.RefreshLayout())
            {
                float gearRowH = GearRowHeight(_exchange, _count > 4);
                SetAnim(ref _gearRowHeightAnim, gearRowH, snap);
                SetAnim(ref _gearBoxHeightAnim, _lastGearCount * gearRowH, snap);
                _lastTrayKey = int.MinValue;
                float fullH = _lastGearFull ? _fullHeightAnim.Target : 0f;
                ApplySpoilModelsLayout(snap, _lastGearFull, fullH);
                if (_spoilsHeightLocked)
                {
                    float tgtSpoilsH = ComputeSpoilsTargetHeight(_lastExchangeForAnim, _count > 4, _lastItemCount,
                        _lastGearCount, _lastHeldCount, _countedOpacityAnim.Target > 0.5f, fullH);
                    _spoilsHeightAnim.SetTarget(tgtSpoilsH);
                }
                layoutChanged = true;
            }
            layoutChanged |= _headMarginAnim.Step(stepDt);
            layoutChanged |= _apHeightAnim.Step(stepDt);
            if (_apFadeActive && !_apWaitingSync)
            {
                float nextT = Mathf.Min(1f, _apFadeT + stepDt / ResultsSizeAnimator.DefaultDuration);
                // Hold at exactly 0.40 (opacity 0) for one Render pass when crossing the midpoint so member
                // joins/leaves/reordering finish while completely invisible before fading back in.
                if (_apHeightLocked && !_apCompactSwapped && nextT >= 0.4f)
                {
                    _apFadeT = 0.4f;
                    _apCompactSwapped = true;
                    _apWaitingSync = true;
                    _apColsShown = _apColsTarget;
                    bool compactShown = _apColsShown > 1;
                    _apSection.EnableInClassList("br-compact", compactShown);
                    _apSection.EnableInClassList("br-dense", compactShown ? _apColsShown == 3 : _count > 4);
                    float newRowH = (compactShown || _count > 4) ? DenseMemberH : NormalMemberH;
                    for (int i = 0; i < _rows.Length; i++)
                    {
                        if (!_rows[i].IsShown) continue;
                        if (_rows[i].IsLeaving) _rows[i].HideImmediate();
                        else _rows[i].SwapCompact(compactShown, newRowH);
                    }
                }
                else
                {
                    _apFadeT = nextT;
                    if (_apFadeT >= 1f) _apFadeActive = false;
                }
                layoutChanged = true;
            }
            layoutChanged |= _countedHeightAnim.Step(stepDt);
            layoutChanged |= _countedMarginAnim.Step(stepDt);
            layoutChanged |= _countedOpacityAnim.Step(stepDt);
            layoutChanged |= _noItemsHeightAnim.Step(stepDt);
            layoutChanged |= _noItemsOpacityAnim.Step(stepDt);
            layoutChanged |= _gearRowHeightAnim.Step(stepDt);
            layoutChanged |= _gearBoxHeightAnim.Step(stepDt);
            layoutChanged |= _gearTopAnim.Step(stepDt);
            layoutChanged |= _noGearHeightAnim.Step(stepDt);
            layoutChanged |= _noGearOpacityAnim.Step(stepDt);
            layoutChanged |= _heldRowHeightAnim.Step(stepDt);
            layoutChanged |= _trayHeightAnim.Step(stepDt);
            layoutChanged |= _trayMarginAnim.Step(stepDt);
            layoutChanged |= _trayOpacityAnim.Step(stepDt);
            layoutChanged |= _exchangeAnim.Step(stepDt);
            layoutChanged |= _spoilsHeightAnim.Step(stepDt);
            layoutChanged |= _fullHeightAnim.Step(stepDt);
            layoutChanged |= _fullMarginAnim.Step(stepDt);
            layoutChanged |= _fullOpacityAnim.Step(stepDt);
            layoutChanged |= _doneOpacityAnim.Step(stepDt);
            layoutChanged |= _backOpacityAnim.Step(stepDt);

            if (layoutChanged) ApplyAnimatedStyles();

            // Lane B182: the counts move at their own speed every frame (CountFollow); rows also step smooth join/leave.
            double motion = 0; bool behind = false;
            for (int i = 0; i < _rows.Length; i++)
                if (_rows[i].IsShown) _rows[i].Tick(rawDt, stepDt, ref motion, ref behind);
            for (int i = 0; i < _items.Length; i++)
                if (_items[i].IsShown) _items[i].Tick(stepDt);
            _gil.Tick(rawDt, ref motion, ref behind);
            LastMotion = motion; LastBehind = behind;

            SyncCard();
            bool wantModels = SpoilsModelRules.Active() && !SpoilsModelStage.SuppressRender;
            if (wantModels != _modelsEnabledLast)
            {
                _lastTrayKey = int.MinValue;
                ApplySpoilModelsLayout(false, _fullOpacityAnim.Target > 0.5f, _fullHeightAnim.Target);
            }
            if (_itemCountShown > 0 && _itemIconAtlasVersion != ItemIcons.AtlasVersion)
            {
                _itemIconAtlasVersion = ItemIcons.AtlasVersion;
                for (int i = 0; i < _itemCountShown; i++) _items[i].RefreshIcon(SurveyItemOption);
            }
            if (_modelsEnabledLast && _lastPlan.VisibleCount > 0 && Shown(_modelsTray))
            {
                _modelsStage.Tick(rawDt, StateView3D.Instance?.Library, true);
                for (int i = 0; i < _lastPlan.VisibleCount; i++) _modelTiles[i].Sync(i);
            }
        }

        private static float QuantizeLayout(float value, bool active) => active ? MathF.Round(value * 2f) * 0.5f : value;

        private void ApplyAnimatedStyles()
        {
            // Head margin (quantize active Yoga layout writes to 0.5 UI pt so uncapped high-FPS frames skip no-op
            // sub-pixel Yoga + UIR rebuilds while settling on the exact float target when done).
            float hm = QuantizeLayout(_headMarginAnim.Value, _headMarginAnim.Active);
            if (Math.Abs(hm - _appliedHeadMargin) > 0.01f) { _appliedHeadMargin = hm; _head.style.marginBottom = hm; }

            // AP rows height lock & cross-fade opacity
            if (_apHeightLocked)
            {
                float ah = QuantizeLayout(_apHeightAnim.Value, _apHeightAnim.Active);
                if (Math.Abs(ah - _appliedApHeight) > 0.01f) { _appliedApHeight = ah; _apRows.style.height = ah; }
                ApplyOpacity(_apRows, ComputeApFadeOpacity(_apFadeT), ref _appliedApOpacity);
                if (!_apHeightAnim.Active && !_apFadeActive)
                {
                    _apHeightLocked = false;
                    _apRows.style.height = StyleKeyword.Null;
                    _appliedApHeight = -1f;
                    ApplyOpacity(_apRows, 1f, ref _appliedApOpacity);
                }
            }

            // Gil counted box
            ApplyCollapsibleBox(_countedBox,
                QuantizeLayout(_countedHeightAnim.Value, _countedHeightAnim.Active),
                QuantizeLayout(_countedMarginAnim.Value, _countedMarginAnim.Active),
                _countedOpacityAnim.Value,
                !_countedHeightAnim.Active && _countedHeightAnim.Target <= 0.01f,
                ref _appliedCountedH, ref _appliedCountedM, ref _appliedCountedO);

            // Empty labels
            ApplyCollapsibleLabel(_noItems, QuantizeLayout(_noItemsHeightAnim.Value, _noItemsHeightAnim.Active), _noItemsOpacityAnim.Value,
                !_noItemsHeightAnim.Active && _noItemsHeightAnim.Target <= 0.01f,
                ref _appliedNoItemsH, ref _appliedNoItemsO);
            ApplyCollapsibleLabel(_noGear, QuantizeLayout(_noGearHeightAnim.Value, _noGearHeightAnim.Active), _noGearOpacityAnim.Value,
                !_noGearHeightAnim.Active && _noGearHeightAnim.Target <= 0.01f,
                ref _appliedNoGearH, ref _appliedNoGearO);

            // Gear & held row heights and box height
            float grh = QuantizeLayout(_gearRowHeightAnim.Value, _gearRowHeightAnim.Active);
            if (Math.Abs(grh - _appliedGearRowH) > 0.01f) { _appliedGearRowH = grh; _gear.RowHeight = grh; }
            float gbh = QuantizeLayout(_gearBoxHeightAnim.Value, _gearBoxHeightAnim.Active);
            if (Math.Abs(gbh - _appliedGearBoxH) > 0.01f) { _appliedGearBoxH = gbh; _gearBox.style.height = gbh; }
            float gt = QuantizeLayout(_gearTopAnim.Value, _gearTopAnim.Active);
            if (Math.Abs(gt - _appliedGearTop) > 0.01f) { _appliedGearTop = gt; _gearBox.style.marginTop = gt; }
            float hrh = QuantizeLayout(_heldRowHeightAnim.Value, _heldRowHeightAnim.Active);
            if (Math.Abs(hrh - _appliedHeldRowH) > 0.01f) { _appliedHeldRowH = hrh; _held.RowHeight = hrh; }

            // 3D spoils tray
            float th = QuantizeLayout(_trayHeightAnim.Value, _trayHeightAnim.Active);
            float tm = QuantizeLayout(_trayMarginAnim.Value, _trayMarginAnim.Active);
            float to = _trayOpacityAnim.Value;
            bool trayHide = _trayWantEmpty && !_trayHeightAnim.Active && _trayHeightAnim.Value <= 0.01f;
            if (trayHide)
            {
                if (Shown(_modelsTray))
                {
                    Ui.Show(_modelsTray, false);
                    for (int i = 0; i < _modelTiles.Length; i++) _modelTiles[i].Sync(-1);
                    _modelsStage.Sync(_spoilModels, 0, StateView3D.Instance?.Library, false);
                }
                _appliedTrayH = 0f; _appliedTrayM = 0f; _appliedTrayO = 0f;
            }
            else if (Shown(_modelsTray) || th > 0.01f)
            {
                if (!Shown(_modelsTray)) Ui.Show(_modelsTray, true);
                if (Math.Abs(th - _appliedTrayH) > 0.01f) { _appliedTrayH = th; _modelsTray.style.height = th; }
                if (Math.Abs(tm - _appliedTrayM) > 0.01f) { _appliedTrayM = tm; _modelsTray.style.marginTop = tm; }
                ApplyOpacity(_modelsTray, to, ref _appliedTrayO);
            }

            // Exchange columns cross-fade/slide: _leftPane glides 2/3 <-> 1/2 while [Gil|Items] and [Held] cross-fade
            // linearly in ex across 0.50 (single-eased because _exchangeAnim.Value is already Hermite-eased).
            float ex = _exchangeAnim.Value;
            float exLayout = _exchangeAnim.Active ? MathF.Round(ex * 200f) * 0.005f : ex;
            if (Math.Abs(exLayout - _appliedExchange) > 0.0005f)
            {
                _appliedExchange = exLayout;
                _leftPane.style.flexGrow = 2f - exLayout;
                if (exLayout < 0.5f)
                {
                    float fade = exLayout * 2f;
                    Ui.Show(_normalCols, true);
                    _normalCols.style.opacity = 1f - fade;
                    _normalCols.style.translate = new StyleTranslate(new Translate(new Length(-10f * fade), new Length(0f)));
                    Ui.Show(_heldColumn, false);
                    _heldColumn.style.opacity = 0f;
                }
                else
                {
                    float fade = (exLayout - 0.5f) * 2f;
                    Ui.Show(_normalCols, false);
                    _normalCols.style.opacity = 0f;
                    Ui.Show(_heldColumn, true);
                    _heldColumn.style.opacity = fade;
                    _heldColumn.style.translate = new StyleTranslate(new Translate(new Length(10f * (1f - fade)), new Length(0f)));
                }
            }

            // Keep 3D spoils grid scaled to fit while _gearColumn widens from 1/3 -> 1/2 so tiles never wrap or clip.
            float gridScale = 1f;
            if (_exchangeAnim.Active && _lastGridMaxW > 1f && Shown(_modelsTray))
            {
                float rootW = _root.contentRect.width;
                float availPanelW = rootW > 1f ? Math.Min(1080f, rootW * 0.9f) : 1080f;
                float innerW = Math.Max(100f, availPanelW - 44f);
                float curColInnerW = (innerW + 12f) / (3f - exLayout) - 12f - 20f;
                if (curColInnerW > 1f && curColInnerW < _lastGridMaxW)
                    gridScale = Mathf.Clamp(curColInnerW / _lastGridMaxW, 0.5f, 1f);
            }
            if (Math.Abs(gridScale - _appliedGridScale) > 0.005f)
            {
                _appliedGridScale = gridScale;
                _modelsGrid.style.scale = new StyleScale(new Scale(new Vector3(gridScale, gridScale, 1f)));
            }

            // Spoils height envelope during exchange transitions
            if (_spoilsHeightLocked)
            {
                float sh = QuantizeLayout(_spoilsHeightAnim.Value, _spoilsHeightAnim.Active);
                if (Math.Abs(sh - _appliedSpoilsH) > 0.01f) { _appliedSpoilsH = sh; _spoils.style.height = sh; }
                if (!_spoilsHeightAnim.Active && !_exchangeAnim.Active)
                {
                    _spoilsHeightLocked = false;
                    _spoils.style.height = StyleKeyword.Null;
                    _appliedSpoilsH = -1f;
                }
            }

            // Full banner (unclipped text opacity gated on box openness)
            float fh = QuantizeLayout(_fullHeightAnim.Value, _fullHeightAnim.Active);
            ApplyCollapsibleBox(_fullBox, fh, QuantizeLayout(_fullMarginAnim.Value, _fullMarginAnim.Active), _fullOpacityAnim.Value,
                !_fullHeightAnim.Active && _fullHeightAnim.Target <= 0.01f,
                ref _appliedFullH, ref _appliedFullM, ref _appliedFullO);
            ApplyOpacity(_full, ResultsSizeAnimator.RowContentOpacity(fh, 12f, 24f), ref _appliedFullTextO);

            // Done / Back buttons
            ApplyFadingButton(_done, _doneOpacityAnim.Value, !_doneOpacityAnim.Active && _doneOpacityAnim.Target <= 0.01f, ref _appliedDoneO);
            ApplyFadingButton(_back, _backOpacityAnim.Value, !_backOpacityAnim.Active && _backOpacityAnim.Target <= 0.01f, ref _appliedBackO);
        }

        private static void ApplyCollapsibleBox(VisualElement box, float h, float marginTop, float opacity, bool hide,
            ref float appliedH, ref float appliedM, ref float appliedO)
        {
            if (hide)
            {
                Ui.Show(box, false);
                appliedH = 0f; appliedM = 0f; appliedO = 0f;
                return;
            }
            Ui.Show(box, true);
            if (Math.Abs(h - appliedH) > 0.01f) { appliedH = h; box.style.height = h; }
            if (Math.Abs(marginTop - appliedM) > 0.01f) { appliedM = marginTop; box.style.marginTop = marginTop; }
            ApplyOpacity(box, opacity, ref appliedO);
        }

        private static void ApplyCollapsibleLabel(VisualElement lbl, float h, float opacity, bool hide,
            ref float appliedH, ref float appliedO)
        {
            if (hide)
            {
                Ui.Show(lbl, false);
                appliedH = 0f; appliedO = 0f;
                return;
            }
            Ui.Show(lbl, true);
            if (Math.Abs(h - appliedH) > 0.01f) { appliedH = h; lbl.style.height = h; }
            ApplyOpacity(lbl, opacity, ref appliedO);
        }

        private static void ApplyFadingButton(VisualElement btn, float opacity, bool hide, ref float appliedO)
        {
            if (hide)
            {
                Ui.Show(btn, false);
                appliedO = 0f;
                return;
            }
            Ui.Show(btn, true);
            ApplyOpacity(btn, opacity, ref appliedO);
        }

        private static void ApplyOpacity(VisualElement el, float opacity, ref float applied)
        {
            if (Math.Abs(opacity - applied) > 0.002f) { applied = opacity; el.style.opacity = opacity; }
        }

        private static void SetAnim(ref ResultsSizeAnimator anim, float target, bool snap, float duration = ResultsSizeAnimator.DefaultDuration)
        {
            if (snap) anim.Snap(target, duration);
            else anim.SetTarget(target, duration);
        }

        /// <summary>Starting linear fade-out progress whose eased opacity matches <paramref name="appearOpacity"/> so closing mid-open never flashes brighter.</summary>
        internal static float CloseFadeStart(float appearOpacity, float currentFadeOut)
        {
            float targetOp = Mathf.Clamp01(appearOpacity);
            float curOp = PcMenuBackdrop.Ease(Mathf.Clamp01(currentFadeOut));
            if (targetOp >= curOp) return Mathf.Clamp01(currentFadeOut);
            if (targetOp <= 0f) return 0f;
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 12; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (PcMenuBackdrop.Ease(mid) < targetOp) lo = mid;
                else hi = mid;
            }
            return 0.5f * (lo + hi);
        }

        /// <summary>Single-eased opacity curve for the AP normal &lt;-&gt; compact cross-fade (0..0.4 out, 0.4..1.0 in).</summary>
        internal static float ComputeApFadeOpacity(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.4f
                ? 1f - ResultsSizeAnimator.EvalCurve(t / 0.4f)
                : ResultsSizeAnimator.EvalCurve((t - 0.4f) / 0.6f);
        }

        /// <summary>Maps phase <paramref name="t"/> across the 0.4 midpoint when reversing a compact transition mid-flight, preserving exact opacity.</summary>
        internal static float ReverseApFadePhase(float t, bool alreadySwapped)
        {
            t = Mathf.Clamp01(t);
            if (!alreadySwapped)
            {
                float u = Mathf.Clamp01(t / 0.4f);
                return 0.4f + 0.6f * (1f - u);
            }
            float v = Mathf.Clamp01((t - 0.4f) / 0.6f);
            return 0.4f * (1f - v);
        }

        /// <summary>Target index for <see cref="VisualElement.Insert"/> when reordering an existing child (returns -1 when already in place).</summary>
        internal static int ComputeInsertIndex(int curIndex, int targetIndex, int childCount)
        {
            if (childCount <= 0) return -1;
            int idx = curIndex >= 0 && curIndex < targetIndex ? targetIndex - 1 : targetIndex;
            if (idx < 0) idx = 0;
            else if (idx >= childCount) idx = childCount - 1;
            return idx == curIndex ? -1 : idx;
        }

        private int FindMemberSlot(int character)
        {
            for (int i = 0; i < _rows.Length; i++)
                if (_rows[i].IsShown && _rows[i].Character == character) return i;
            return -1;
        }

        private int PickFreeMemberSlot()
        {
            for (int i = 0; i < _rows.Length; i++)
                if (!_rows[i].IsShown) return i;
            int best = -1;
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rowSeen[i] || !_rows[i].IsLeaving) continue;
                if (best < 0 || _rows[i].CurrentHeight < _rows[best].CurrentHeight) best = i;
            }
            if (best >= 0) return best;
            for (int i = 0; i < _rows.Length; i++)
            {
                if (_rowSeen[i]) continue;
                if (best < 0 || _rows[i].CurrentHeight < _rows[best].CurrentHeight) best = i;
            }
            return best >= 0 ? best : 0;
        }

        private static float ComputeApTargetHeight(bool compact, int count)
        {
            if (count <= 0) return 0f;
            if (!compact) return count * (count > 4 ? DenseMemberH : NormalMemberH);
            int cols = count > 4 ? 3 : 2;
            int lines = (count + cols - 1) / cols;
            return lines * DenseMemberH;
        }

        private float ComputeSpoilsTargetHeight(bool exchangeCols, bool tight, int items, int gearCount, int heldCount, bool gilCounting, float fullTargetH)
        {
            float rootH = _root.contentRect.height > 1f ? _root.contentRect.height : 900f;
            float headH = (tight ? 0f : 6f) + 30f;
            float apHeadH = 24f;
            float apH = ComputeApTargetHeight(exchangeCols, _count);
            float fullBlockH = fullTargetH > 1f ? 8f + fullTargetH : 0f;
            float hintH = 54f;
            float maxSpoils = Math.Max(80f, rootH - 26f - headH - apHeadH - apH - 10f - fullBlockH - hintH);

            // Measure the actual rendered column title height (font + bottom padding + border + 6px margin-bottom ≈ 36.8px)
            // so releasing _spoils.style.height to auto after the exchange transition moves by 0 px.
            float titleH = _wonTitle.layout.height > 1f ? _wonTitle.layout.height + 6f : 36.8f;
            float gearRowH = GearRowHeight(exchangeCols, tight);
            float trayH = _trayWantEmpty ? 0f : (_trayHeightAnim.Target + _trayMarginAnim.Target);
            float gearColH = 17f + titleH + (exchangeCols ? ExchangeGearTop : 0f)
                + (gearCount > 0 ? gearCount * gearRowH : EmptyLineH) + trayH;

            float want;
            if (exchangeCols)
            {
                float heldRowH = tight ? ExchangeTightRowH : NormalItemH;
                int hRows = heldCount > 0 ? heldCount : HeldRows;
                float heldColH = 17f + titleH + 24f + hRows * heldRowH + 24f;
                want = Math.Max(heldColH, gearColH);
            }
            else
            {
                float itemRowH = tight ? TightItemH : NormalItemH;
                float itemsColH = 17f + titleH + (items > 0 ? items * itemRowH : EmptyLineH);
                float gilColH = 17f + titleH + 46f + 36f + (gilCounting ? CountedLineH + 4f : 0f);
                want = Math.Max(gilColH, Math.Max(itemsColH, gearColH));
            }
            return Math.Min(want, maxSpoils);
        }

        private float EstimateFullHeight(string text)
        {
            if (_full.layout.height >= 24f && ReferenceEquals(text, _fullTextKey))
                return _full.layout.height;
            float availW = _panel.contentRect.width > 1f ? _panel.contentRect.width - 23f : 1000f;
            float estCharsPerLine = Math.Max(30f, availW / 8.5f);
            int lines = Math.Max(1, (int)Math.Ceiling(text.Length / estCharsPerLine));
            return 11f + lines * 20f;
        }

        private void Restart()
        {
            _firstOpenRender = true;
            _appearAnim.Snap(0f, PanelIn);
            _appearAnim.SetTarget(1f, PanelIn);
            _appliedAppear = 0f;
            _fadeOut = 1f;
            _closing = false;
            _hadBackdropThisOpen = false;
            _hoverRow = _cursorRow = _cardRow = -1;
            _cardValid = false;
            _ownerNamesVersion = -1;
            _lastTrayKey = int.MinValue;
            _trayWantEmpty = true;
            _fullTextKey = "";
            _apColsTarget = _apColsShown = 1;
            _apHeightLocked = _spoilsHeightLocked = false;
            _apCompactSwapped = true;
            _apWaitingSync = false;
            _lastExchangeForAnim = _lastHeldForAnim = _lastGearFull = false;
            _lastFrameAnimating = false;
            _lastFrameCurveStep = 0f;
            _lastHeldCount = _lastGearCount = _lastItemCount = 0;
            _gearParts.Reset();
            _appliedHeadMargin = _appliedApHeight = _appliedApOpacity = -1f;
            _appliedCountedH = _appliedCountedM = _appliedCountedO = -1f;
            _appliedNoItemsH = _appliedNoItemsO = -1f;
            _appliedGearRowH = _appliedGearBoxH = _appliedGearTop = -1f;
            _appliedNoGearH = _appliedNoGearO = _appliedHeldRowH = -1f;
            _appliedTrayH = _appliedTrayM = _appliedTrayO = _appliedGridScale = -1f;
            _lastGridMaxW = 0f;
            _appliedExchange = _appliedSpoilsH = -1f;
            _appliedFullH = _appliedFullM = _appliedFullO = _appliedFullTextO = -1f;
            _appliedDoneO = _appliedBackO = -1f;

            _headMarginAnim.Reset();
            _apHeightAnim.Reset();
            _apFadeT = 1f;
            _apFadeActive = false;
            _countedHeightAnim.Reset(); _countedMarginAnim.Reset(); _countedOpacityAnim.Reset();
            _noItemsHeightAnim.Reset(); _noItemsOpacityAnim.Reset();
            _gearRowHeightAnim.Reset(); _gearBoxHeightAnim.Reset(); _gearTopAnim.Reset();
            _noGearHeightAnim.Reset(); _noGearOpacityAnim.Reset(); _heldRowHeightAnim.Reset();
            _trayHeightAnim.Reset(); _trayMarginAnim.Reset(); _trayOpacityAnim.Reset();
            _exchangeAnim.Reset(); _spoilsHeightAnim.Reset();
            _fullHeightAnim.Reset(); _fullMarginAnim.Reset(); _fullOpacityAnim.Reset();
            _doneOpacityAnim.Reset(); _backOpacityAnim.Reset();

            Ui.Show(_card, false);
            _root.style.opacity = 0f;
            _panel.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(16f)));
            _apRows.style.height = StyleKeyword.Null;
            _apRows.style.opacity = 1f;
            _spoils.style.height = StyleKeyword.Null;
            for (int i = 0; i < _rows.Length; i++) _rows[i].Restart();
            for (int i = 0; i < _items.Length; i++) _items[i].Restart();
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
                Root.usageHints = UsageHints.DynamicTransform;
                _dim = Ui.Label(Root, "br-amount-dim");
                _clip = Box(Root, "br-amount-clip");
                _clip.usageHints = UsageHints.DynamicTransform;
                _lit = Ui.Label(_clip, "br-amount-lit");
                _lit.usageHints = UsageHints.DynamicTransform;
                _edge = Box(_clip, "br-amount-edge");
                // The bright copy and its clip keep the text's own width (a share of the element's would sweep past
                // the text wherever the element is laid out wider than it); only their translates move per frame.
                _dim.RegisterCallback<GeometryChangedEvent>(e =>
                {
                    if (Math.Abs(e.newRect.width - _width) <= 0.01f) return;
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
            private readonly VisualElement _body, _growth, _fill, _flash;
            private readonly VisualElement[] _pips = new VisualElement[MaxPips];
            private readonly float[] _pipAge = new float[MaxPips];
            private readonly Label _name, _level, _more, _next;
            private readonly Amount _ap;
            private readonly CountFollow _bar = new();
            private ResultsSizeAnimator _heightAnim, _slideAnim;
            private string _language;
            private int _character = -1, _names = -1, _levels = -1, _gained, _shownPips;
            private long _nextValue = long.MinValue;
            private float _setFill = -1f, _flashAge = FlashTime;
            private float _bodyTargetH = NormalMemberH;
            private float _appliedH = -1f, _appliedBodyH = -1f, _appliedBodyO = -1f;
            private float _appliedSlideX = float.NaN, _appliedBodyY = float.NaN;
            private bool _front, _levelUp, _visible, _leaving, _growthAllowed, _appliedClip;
            private int _appliedBorder = -1;

            internal int Character => _character;
            internal bool IsShown => _visible;
            internal bool IsLeaving => _leaving;
            internal float CurrentHeight => _heightAnim.Value;
            internal bool IsAnimating => _visible && (_heightAnim.Active || _slideAnim.Active);
            internal float HeightCurveStep(float dt) => _visible ? _heightAnim.MaxCurveStep(dt) : 0f;
            internal float SlideCurveStep(float dt) => _visible ? _slideAnim.MaxCurveStep(dt) : 0f;

            internal MemberRow(VisualElement parent)
            {
                Root = Box(parent, "ui-row", PickingMode.Position);
                Root.AddToClassList("br-member");
                _flash = Box(Root, "br-flash");
                _body = Box(Root, "br-member-body");
                _body.usageHints = UsageHints.DynamicTransform;
                _name = Ui.Label(_body, "br-name");
                _growth = Box(_body, "br-growth");
                _level = Ui.Label(_growth, "br-level");
                var bar = Box(_growth, "br-bar");
                _fill = Box(bar, "br-bar-fill");
                _fill.usageHints = UsageHints.DynamicTransform;
                var pips = Box(_growth, "br-pips");
                for (int i = 0; i < MaxPips; i++) { _pips[i] = Box(pips, "br-pip"); _pips[i].usageHints = UsageHints.DynamicTransform; }
                _more = Ui.Label(pips, "br-more");
                _next = Ui.Label(_growth, "br-next");
                _ap = new Amount(Box(_body, "br-ap-cell"), "br-ap");
                Restart();
            }

            internal void Restart()
            {
                // Keep _levels and _nextValue synced with the label text so rejoining with the same values allocates 0 B.
                _character = -1; _names = -1;
                _setFill = -1f; _flashAge = FlashTime;
                _levelUp = false; _shownPips = 0; _gained = 0;
                _visible = false; _leaving = false; _growthAllowed = false;
                _bodyTargetH = NormalMemberH;
                _appliedH = -1f; _appliedBodyH = -1f; _appliedBodyO = -1f;
                _appliedSlideX = float.NaN; _appliedBodyY = float.NaN;
                _appliedBorder = -1; _appliedClip = false;
                _heightAnim.Reset(); _slideAnim.Reset();
                _bar.Reset();
                _ap.Reset();
                for (int i = 0; i < MaxPips; i++) { Ui.Show(_pips[i], false); _pipAge[i] = PipPop; }
                Ui.Show(_more, false);
                _flash.style.opacity = 0f;
                Root.style.opacity = 1f;
                Root.style.height = 0f;
                Root.style.overflow = Overflow.Visible;
                _body.style.opacity = 0f;
                _body.style.height = NormalMemberH;
                _body.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(0f)));
                Ui.Show(Root, false);
            }

            internal void SnapJoin(float targetHeight)
            {
                _visible = true;
                _leaving = false;
                _bodyTargetH = targetHeight;
                Ui.Show(Root, true);
                _heightAnim.Snap(targetHeight);
                _slideAnim.Snap(0f);
                ApplyRowStyle();
            }

            internal void BeginJoin(float targetHeight)
            {
                _visible = true;
                _leaving = false;
                _bodyTargetH = targetHeight;
                Ui.Show(Root, true);
                _heightAnim.Snap(0f);
                _heightAnim.SetTarget(targetHeight);
                _slideAnim.Snap(-10f);
                _slideAnim.SetTarget(0f);
                ApplyRowStyle();
            }

            internal void CancelLeave(float targetHeight)
            {
                _leaving = false;
                _bodyTargetH = targetHeight;
                _heightAnim.SetTarget(targetHeight);
                _slideAnim.SetTarget(0f);
            }

            internal void BeginLeave()
            {
                _leaving = true;
                _heightAnim.SetTarget(0f);
            }

            internal void HideImmediate() => Restart();

            internal void SwapCompact(bool compact, float rowHeight)
            {
                _bodyTargetH = rowHeight;
                Ui.Show(_growth, _growthAllowed && !compact);
                _heightAnim.Snap(rowHeight);
                _slideAnim.Snap(0f);
                ApplyRowStyle();
            }

            internal void Render(Snapshot s, UiText text, in ResultsModel.Member m, bool growth, bool compact, float targetHeight, bool snap)
            {
                _growthAllowed = growth;
                int names = BattleData.Shared.NamesVersion;
                if (m.Character != _character || names != _names || !ReferenceEquals(text.Language, _language))
                {
                    if (_character >= 0 && m.Character != _character)
                    {
                        _setFill = -1f; _flashAge = FlashTime;
                        _levelUp = false; _shownPips = 0; _gained = 0;
                        _bar.Reset(); _ap.Reset();
                        for (int i = 0; i < MaxPips; i++) { Ui.Show(_pips[i], false); _pipAge[i] = PipPop; }
                        Ui.Show(_more, false);
                        _flash.style.opacity = 0f;
                    }
                    _character = m.Character; _names = names; _language = text.Language;
                    Ui.Text(_name, BattleHudView.Name(s, text, m.Character));
                }
                if (m.InParty != _front) { _front = m.InParty; Root.EnableInClassList("br-front", _front); }
                Ui.Show(_growth, growth && !compact);
                if (m.Levels != _levels)
                {
                    _levels = m.Levels;
                    _level.text = (uint)m.Levels < (uint)SphereLevels.Length
                        ? SphereLevels[m.Levels]
                        : "S.Lv " + m.Levels.ToString(Numbers);
                }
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

                if (!_leaving)
                {
                    _bodyTargetH = targetHeight;
                    if (snap) _heightAnim.Snap(targetHeight);
                    else _heightAnim.SetTarget(targetHeight);
                    if (snap) ApplyRowStyle();
                }
            }

            internal void Tick(float rawDt, float stepDt, ref double motion, ref bool behind)
            {
                bool geom = false;
                geom |= _heightAnim.Step(stepDt);
                geom |= _slideAnim.Step(stepDt);
                if (geom) ApplyRowStyle();

                if (_leaving)
                {
                    if (!_heightAnim.Active && _heightAnim.Value <= 0.01f)
                        Restart();
                    return;
                }

                _ap.Tick(rawDt, ref motion, ref behind);
                if (_flashAge < FlashTime)
                {
                    _flashAge = Mathf.Min(FlashTime, _flashAge + rawDt);
                    _flash.style.opacity = 0.38f * (1f - _flashAge / FlashTime);
                }
                if (_bar.Fresh) return;
                float was = _bar.Shown;
                if (was != _bar.Target) behind = true;
                _bar.Step(rawDt);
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
                    _pipAge[i] = Mathf.Min(PipPop, _pipAge[i] + rawDt);
                    float scale = BackOut(Mathf.Clamp01(_pipAge[i] / PipPop));
                    _pips[i].style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
                }
            }

            private void ApplyRowStyle()
            {
                float h = QuantizeLayout(_heightAnim.Value, _heightAnim.Active);
                if (Math.Abs(h - _appliedH) > 0.01f) { _appliedH = h; Root.style.height = h; }
                bool clip = h < _bodyTargetH - 0.1f;
                if (clip != _appliedClip) { _appliedClip = clip; Root.style.overflow = clip ? Overflow.Hidden : Overflow.Visible; }
                int border = h >= 1f ? 1 : 0;
                if (border != _appliedBorder) { _appliedBorder = border; Root.style.borderBottomWidth = border; }
                if (Math.Abs(_bodyTargetH - _appliedBodyH) > 0.01f) { _appliedBodyH = _bodyTargetH; _body.style.height = _bodyTargetH; }
                float o = ResultsSizeAnimator.RowContentOpacity(h, 22f, DenseMemberH);
                if (Math.Abs(o - _appliedBodyO) > 0.005f) { _appliedBodyO = o; _body.style.opacity = o; }
                float sx = _slideAnim.Value;
                float bodyY = (h - _bodyTargetH) * 0.5f;
                if (float.IsNaN(_appliedSlideX) || Math.Abs(sx - _appliedSlideX) > 0.1f || Math.Abs(bodyY - _appliedBodyY) > 0.1f)
                {
                    _appliedSlideX = sx;
                    _appliedBodyY = bodyY;
                    _body.style.translate = new StyleTranslate(new Translate(new Length(sx), new Length(bodyY)));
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

        /// <summary>An item won: its 2D game icon, name and count, with smooth height/opacity transitions.</summary>
        private sealed class ItemRow
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _body, _iconSlot;
            private readonly ItemIconElement _icon;
            private readonly Label _badge, _name, _count;
            private ResultsSizeAnimator _heightAnim;
            private string _language;
            private int _id = -1;
            private float _bodyTargetH = NormalItemH;
            private float _appliedH = -1f, _appliedBodyH = -1f, _appliedBodyO = -1f, _appliedBodyY = float.NaN;
            private int _appliedBorder = -1;
            private bool _visible, _leaving, _appliedClip;

            internal bool IsShown => _visible;
            internal bool IsAnimating => _visible && _heightAnim.Active;
            internal float HeightCurveStep(float dt) => _visible ? _heightAnim.MaxCurveStep(dt) : 0f;

            internal ItemRow(VisualElement parent)
            {
                Root = Box(parent, "br-item", PickingMode.Position);
                _body = Box(Root, "br-item-body");
                _body.usageHints = UsageHints.DynamicTransform;
                _iconSlot = Box(_body, "br-item-icon-slot");
                _icon = new ItemIconElement();
                _icon.AddToClassList("br-item-icon");
                _iconSlot.Add(_icon);
                _badge = Ui.Label(_body, "br-item-badge");
                Ui.Show(_badge, false);
                _name = Ui.Label(_body, "br-item-name");
                _count = Ui.Label(_body, "br-item-count");
                Restart();
            }

            internal void Restart()
            {
                _id = -1; _visible = false; _leaving = false;
                _bodyTargetH = NormalItemH;
                _appliedH = -1f; _appliedBodyH = -1f; _appliedBodyO = -1f; _appliedBodyY = float.NaN;
                _appliedBorder = -1; _appliedClip = false;
                _heightAnim.Reset();
                Root.style.height = 0f;
                Root.style.opacity = 1f;
                Root.style.overflow = Overflow.Visible;
                _body.style.opacity = 0f;
                _body.style.height = NormalItemH;
                _body.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(0f)));
                Ui.Show(Root, false);
            }

            internal void RefreshIcon(int surveyOption)
            {
                int iconIdx = surveyOption == 1 || _id < 0 ? -1 : ItemIcons.IconOf(_id);
                Ui.Show(_iconSlot, iconIdx >= 0);
                _icon.SetIcon(iconIdx);
            }

            internal void Render(UiText text, ItemStack item, int surveyOption, float targetHeight, bool snap)
            {
                bool wasShown = _visible;
                _visible = true;
                _leaving = false;
                _bodyTargetH = targetHeight;
                Ui.Show(Root, true);
                if (item.Id != _id || !ReferenceEquals(text.Language, _language))
                {
                    _id = item.Id; _language = text.Language;
                    Ui.Text(_name, text.Kernel(item.Id));
                }
                bool badge = surveyOption == 1;
                Ui.Show(_badge, badge);
                int iconIdx = badge ? -1 : ItemIcons.IconOf(item.Id);
                Ui.Show(_iconSlot, iconIdx >= 0);
                _icon.SetIcon(iconIdx);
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

                if (snap)
                {
                    _heightAnim.Snap(targetHeight);
                    ApplyStyle();
                }
                else if (!wasShown)
                {
                    _heightAnim.Snap(0f);
                    _heightAnim.SetTarget(targetHeight);
                    ApplyStyle();
                }
                else
                {
                    _heightAnim.SetTarget(targetHeight);
                }
            }

            internal void Hide(bool snap)
            {
                if (!_visible) return;
                if (snap) { Restart(); return; }
                if (_leaving) return;
                _leaving = true;
                _heightAnim.SetTarget(0f);
            }

            internal void Tick(float stepDt)
            {
                if (_heightAnim.Step(stepDt)) ApplyStyle();
                if (_leaving && !_heightAnim.Active && _heightAnim.Value <= 0.01f)
                    Restart();
            }

            private void ApplyStyle()
            {
                float h = QuantizeLayout(_heightAnim.Value, _heightAnim.Active);
                if (Math.Abs(h - _appliedH) > 0.01f) { _appliedH = h; Root.style.height = h; }
                bool clip = h < _bodyTargetH - 0.1f;
                if (clip != _appliedClip) { _appliedClip = clip; Root.style.overflow = clip ? Overflow.Hidden : Overflow.Visible; }
                int border = h >= 1f ? 1 : 0;
                if (border != _appliedBorder) { _appliedBorder = border; Root.style.borderBottomWidth = border; }
                if (Math.Abs(_bodyTargetH - _appliedBodyH) > 0.01f) { _appliedBodyH = _bodyTargetH; _body.style.height = _bodyTargetH; }
                float o = ResultsSizeAnimator.RowContentOpacity(h, 18f, TightItemH);
                if (Math.Abs(o - _appliedBodyO) > 0.005f) { _appliedBodyO = o; _body.style.opacity = o; }
                float bodyY = (h - _bodyTargetH) * 0.5f;
                if (float.IsNaN(_appliedBodyY) || Math.Abs(bodyY - _appliedBodyY) > 0.1f)
                {
                    _appliedBodyY = bodyY;
                    _body.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(bodyY)));
                }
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

    /// <summary>
    /// Lane B360 (owner report 2026-12-14 10:08): what each gear row of the results screen shows beside its name: the
    /// piece's slot dots (the field menu's, <see cref="EquipmentModel.SlotDots"/>) and its sell value
    /// (<see cref="SellValue"/>). A row keeps one line while its name, dots, value and owner fit; one that does not fit
    /// runs on two lines (class <c>br-gear-two-line</c>): the name and its owner at the top, the dots and the value in
    /// one box (<c>br-gear-facts</c>) at the bottom right. The row neither wraps nor sorts its children: a wrapped row
    /// with <c>order</c> and <c>align-content: center</c> got its lines laid above the row (measured in EditMode in
    /// this lane), so the second line is positioned instead.
    /// The widths come from UI Toolkit's last layout pass, so the view asks <see cref="RefreshLayout"/> each Tick and
    /// gives the rows their height when it says the lines changed. Nothing is written while the rows keep their lines.
    /// </summary>
    internal sealed class GearRowParts
    {
        internal const string DotsClass = "equip-row-dots", ValueClass = "br-gear-value", FactsClass = "br-gear-facts",
            ProbeClass = "br-gear-probe", TwoLineClass = "br-gear-two-line";
        /// <summary>A row on two lines: a line of 18 px text (22), one of the 13-15 px parts (19), 3 around each, and its border.</summary>
        internal const float TwoLineRowH = 48f;
        /// <summary>
        /// The room the dots and the owner take besides their own width: their margins in <c>ffxu-battle-results.uss</c>
        /// (14 before the dots on one line, 8 before the owner; the dots' own 8 after them, and the cursor mark with
        /// its margins, are read from the style). The others are not read back: on two lines the owner's left margin
        /// is auto.
        /// </summary>
        internal const float DotsGap = 14f, OwnerGap = 8f;
        /// <summary>A row keeps one line only with this much room to spare (a layout lands on whole points).</summary>
        private const float Slack = 0.5f;

        private sealed class Part
        {
            internal readonly VisualElement Row;
            internal readonly Label Name, Probe, Dots, Value;
            /// <summary>The dots and the value together: one item after the name, or the second line's box.</summary>
            internal readonly VisualElement Facts;
            internal string DotsText = "", ValueText = "";
            internal bool TwoLine;

            internal Part(VisualElement row, VisualElement name)
            {
                Row = row;
                // a hidden twin of the name's text in the name's own classes: the width the shown name needs when whole
                Name = name as Label ?? new Label();
                Probe = new Label(Name.text) { name = "gear-name-probe", enableRichText = false, pickingMode = PickingMode.Ignore };
                foreach (string c in Name.GetClasses()) Probe.AddToClassList(c);
                Probe.AddToClassList(ProbeClass);
                Dots = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                Dots.AddToClassList(DotsClass);
                Value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                Value.AddToClassList(ValueClass);
                Facts = new VisualElement { pickingMode = PickingMode.Ignore };
                Facts.AddToClassList(FactsClass);
                Facts.Add(Dots);
                Facts.Add(Value);
                int at = row.IndexOf(name) + 1;
                row.Insert(at, Probe);
                row.Insert(at + 1, Facts);
                Ui.Show(Dots, false);
                Ui.Show(Value, false);
            }
        }

        private readonly MenuList _list;
        private readonly List<Part> _parts = new();
        private bool _laidOut;

        /// <summary>True once a layout pass has been read since the last <see cref="Reset"/> (the screen opened).</summary>
        internal bool LaidOut => _laidOut;

        /// <summary>The screen opened again: clear prior two-line classes so the next reading is the rows' own shape.</summary>
        internal void Reset()
        {
            _laidOut = false;
            AnyTwoLine = false;
            for (int i = 0; i < _parts.Count; i++)
            {
                var p = _parts[i];
                if (p.TwoLine)
                {
                    p.TwoLine = false;
                    p.Row.RemoveFromClassList(TwoLineClass);
                }
            }
        }

        /// <summary>True while any shown row runs on two lines (the rows' height follows).</summary>
        internal bool AnyTwoLine { get; private set; }

        internal GearRowParts(MenuList list) => _list = list;

        internal bool IsTwoLine(int row) => (uint)row < (uint)_parts.Count && _parts[row].TwoLine;

        /// <summary>A gear row's height: <paramref name="oneLine"/> on one line, <see cref="TwoLineRowH"/> while a row runs on two.</summary>
        internal float RowHeight(float oneLine) => AnyTwoLine && oneLine < TwoLineRowH ? TwoLineRowH : oneLine;

        /// <summary>Writes each row's dots and value ("" shows nothing) and makes the parts of new rows.</summary>
        internal void Sync(IReadOnlyList<string> dots, IReadOnlyList<string> values)
        {
            int count = Math.Min(dots.Count, values.Count);
            while (_parts.Count < count && _list.RowElement(_parts.Count) is { } row && _list.RowTextElement(_parts.Count) is { } name)
                _parts.Add(new Part(row, name));
            for (int i = 0; i < count && i < _parts.Count; i++)
            {
                var p = _parts[i];
                string name = _list.RowText(i);
                if (p.Probe.text != name) p.Probe.text = name;
                if (p.DotsText != dots[i])
                {
                    p.DotsText = dots[i];
                    Ui.Text(p.Dots, dots[i]);
                    Ui.Show(p.Dots, dots[i].Length > 0);
                    Ui.Show(p.Facts, p.DotsText.Length > 0 || p.ValueText.Length > 0);
                }
                if (p.ValueText != values[i])
                {
                    p.ValueText = values[i];
                    Ui.Text(p.Value, values[i]);
                    Ui.Show(p.Value, values[i].Length > 0);
                    Ui.Show(p.Facts, p.DotsText.Length > 0 || p.ValueText.Length > 0);
                }
            }
        }

        /// <summary>
        /// Reads the last layout pass and puts each shown row on the line, or the two lines, it needs. True when a row
        /// changed (the view then gives the rows their height); nothing is written while the rows keep their lines.
        /// </summary>
        internal bool RefreshLayout()
        {
            bool changed = false, any = false, read = false;
            int shown = _list.ShownRows;
            for (int i = 0; i < _parts.Count && i < shown; i++)
            {
                var p = _parts[i];
                float have = p.Row.contentRect.width, name = p.Probe.layout.width;
                if (have <= 0f || name <= 0f) continue;       // not laid out yet
                read = true;
                var owner = _list.RowCountElement(i);
                var mark = _list.RowMarkElement(i);
                float facts = (Width(p.Dots) > 0f ? Width(p.Dots) + p.Dots.resolvedStyle.marginRight : 0f) + Width(p.Value);
                float need = (Shown(mark) ? mark.layout.width + mark.resolvedStyle.marginLeft + mark.resolvedStyle.marginRight : 0f)
                    + name + NameMargins(p.Name) + (facts > 0f ? facts + DotsGap : 0f)
                    + (Shown(owner) ? owner.layout.width + OwnerGap : 0f);
                bool twoLine = facts > 0f && need > have - Slack;
                any |= twoLine;
                if (twoLine == p.TwoLine) continue;
                p.TwoLine = twoLine;
                p.Row.EnableInClassList(TwoLineClass, twoLine);
                changed = true;
            }
            bool anyChanged = any != AnyTwoLine;
            if (anyChanged) AnyTwoLine = any;
            if (read) _laidOut = true;
            return changed || anyChanged;
        }

        private static bool Shown(VisualElement e) => e != null && e.resolvedStyle.display != DisplayStyle.None;

        private static float Width(VisualElement e) => Shown(e) ? e.layout.width : 0f;

        /// <summary>The room the name's classes put around it (its twin, laid out on its own, does not take it).</summary>
        private static float NameMargins(VisualElement name)
        {
            var s = name.resolvedStyle;
            return s.marginLeft + s.marginRight;
        }
    }
}
