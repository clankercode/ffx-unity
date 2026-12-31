using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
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
        private const int L2Key = 0xc9, R2Key = 0xd1;
        private const int CancelAction = 0x2d, SelectAction = 0x31;
        private const int MaxItems = 8, MaxPips = 4, HeldRows = 6, MaxHeldGear = 200, InlineDetailMinRows = 3;
        private const float PanelIn = 0.26f, PipPop = 0.2f, PipStagger = 0.07f;
        private const float FlashTime = 0.45f, LandPop = 0.22f;
        private const float NormalMemberH = 46f, DenseMemberH = 32f;
        private const float NormalItemH = 36f, TightItemH = 28f, ExchangeTightRowH = 32f;
        private const float EmptyLineH = 24f, CountedLineH = 38f, ExchangeGearTop = 24f;
        private const float InlineDetailEstH = 126f, ShortViewportH = 580f;
        /// <summary>Lane B461 review: the margin above an inline detail (<c>.br-gear-detail</c>), counted with its reserved height.</summary>
        private const float DetailMargin = 6f;
        /// <summary>
        /// Lane B461 review: the cross-fade into the gear exchange. The old columns go in <see cref="ExchangeOut"/>; the
        /// view waits at the half until nothing changes the panel's height any more (at most <see cref="ExchangeHoldMax"/>);
        /// then the held column comes in over <see cref="ExchangeIn"/>: nothing of the panel moves once it is visible.
        /// </summary>
        private const float ExchangeOut = 0.30f, ExchangeIn = 0.15f, ExchangeHoldMax = 1.0f;
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private const string Active = "br-section-active", TitleActive = "br-col-title-active";
        private static readonly CultureInfo Numbers = CultureInfo.InvariantCulture;
        private static readonly string[] Plus = Series("+", 100), Times = Series("×", 256), SphereLevels = Series("S.Lv ", 100);

        private readonly Backdrop _root;
        private readonly VisualElement _backdropLayer, _panel, _head, _apSection, _apRows, _spoils, _leftPane, _normalCols, _gilSection, _countedBox, _itemsColumn, _gearColumn, _gearBox, _heldColumn, _heldListRow, _heldBox, _fullBox, _hintRow;
        private readonly PcMenuBackdrop _backdrop;
        private readonly ResultsBackdropCapture _capture;
        private readonly Label _phase, _bonus, _party, _counted, _noItems, _noGear, _wonTitle, _heldTitle, _full;
        private readonly Label _hint, _pointer, _done, _back, _above, _below;
        private string _doneKey, _backKey;
        private readonly Amount _gil;
        private readonly MemberRow[] _rows = new MemberRow[ResultsModel.MaxMembers];
        private readonly ItemRow[] _items = new ItemRow[MaxItems];
        private readonly MenuList _gear, _held;
        private readonly MenuScrollBar _heldScrollBar;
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
        /// <summary>Lane B386: staged held-gear records (same 24-byte layout as <see cref="StagedGearRecords"/>).</summary>
        internal byte[] StagedHeldGearRecords;
        // Lane B386: held-gear rows carry the same slot dots, sell price and character as Equipment won.
        private readonly List<string> _heldOwners = new(), _heldWornBy = new();
        private readonly List<ushort> _heldIds = new();
        private readonly byte[] _heldRecords = new byte[WonGearCard.RecordBytes * MaxHeldGear];
        private int _heldRecordCount;
        private readonly GearRowParts _heldParts;
        private readonly List<string> _heldDots = new(), _heldValues = new(), _heldDotsShown = new(), _heldValuesShown = new();
        private readonly List<EquipmentMark> _heldMarks = new();
        private readonly List<EquipmentMark> _gearMarks = new();
        private readonly List<bool> _heldPartsValid = new();
        private readonly List<WonGearCard.Record> _heldPartsRecord = new();
        private readonly string[] _wornOwnerKey = new string[7], _wornOwnerTag = new string[7];
        private readonly GearDetailPanel _card, _heldDetail, _wonDetail;
        private readonly List<string> _cardLines = new();
        private readonly Func<int, string> _abilityName;
        private int _hoverRow = -1, _heldHoverRow = -1, _cardRow = -1;
        private readonly List<bool> _heldEnabled = new();
        private readonly GearSpoil _named = new() { Used = true };
        private readonly Action<int, bool> _otherSide, _onHeldRowClick;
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
        private Snapshot _lastSnapshot;
        private BattleView _lastView;
        private BattleEnd _lastEnd;
        private SpoilsModelLayout.Plan _lastPlan;
        private bool _modelsEnabledLast;
        private int _modelsExtraShown = -1;
        private int _itemIconAtlasVersion = -1;
        private int _itemCountShown;
        private bool _open, _closing, _backdropOpen, _hadBackdropThisOpen, _exchange, _wasExchange, _picked, _heldActive;
        private bool _firstExchangeRender = true, _inlineDetails, _shortViewport, _classicLook;
        private int _count, _side, _top, _heldViewTop, _heldVisibleRows = HeldRows, _lastHeldTotal, _lastGameHeldAbs = -1;
        private int _heldCursorVis = -1, _wonCursorRow = -1, _lastCursorWon = -1, _lastScope;
        private int _aboveKey = -1, _belowKey = -1;
        private int _heldWalkTarget = -1, _heldWalkTries, _heldWalkStalls, _heldWalkLastDist = -1;
        private uint _heldWalkSent, _lastSnapshotUpdate;
        private bool _sentWalkTap;
        private CursorWalk _heldWalk = new(); // lane B476: one cursor sound per click (a struct: not readonly, or its state would be a copy)
        /// <summary>Test seams for verifying click/walk/key conflict rules in EditMode without a native GameHost.</summary>
        internal Func<int, bool> TapOverride;
        /// <summary>Lane B476: the same tap with whether it is fed quiet (an extra tap of the walk to a clicked row).</summary>
        internal Func<int, bool, bool>? TapQuietOverride;
        /// <summary>
        /// Lane B402: skips the results when they are fully empty (<see cref="EmptyResultsSkip"/>); the checks give the
        /// view its own.
        /// </summary>
        internal EmptyResultsSkip SkipEmpty = BattleData.Shared.EmptySkip;
        private readonly Func<int, bool> _skipTap;
        // Lane B536: the exchange skip's log namer, made once (a method group here would allocate every frame:
        // the results' frames in battle and in the results allocate nothing)
        private readonly Func<int, WonGearCard.Record, string?> _wonGearName;
        /// <summary>
        /// Lane B411 review: the tap the results' seam is given while a script page (a dialogue, a yes/no) is up: none.
        /// The game's message windows read Confirm themselves (a page turned, a choice taken), so neither skip's Confirm,
        /// B402's empty results' nor B411's auto battle's, may reach one. The page waits for the player; the skips go on
        /// once it is closing or gone.
        /// </summary>
        private static readonly Func<int, bool> NoTap = _ => false;
        /// <summary>
        /// Lane B411: with auto battle on and the row on, the game's own results go on by themselves (Confirm is tapped
        /// where the game waits for it). Results staged by the checks are left alone, and so is everything while a script
        /// page is up (<see cref="AutoBattleResultsSkip.PageOpen"/>, lane B411 review).
        /// </summary>
        internal static bool AutoSkipFor(Snapshot s, bool staged) =>
            AutoSkipFor(s, staged, AutoBattleResultsSkip.PageOpen(s.Messages));

        /// <summary>The rule above with the page looked up already: the seam asks for it once a frame, for both skips.</summary>
        private static bool AutoSkipFor(Snapshot s, bool staged, bool page) =>
            !staged && !page && AutoBattleResultsSkip.ActiveFor(s.Boosters.AutoBattle);
        /// <summary>
        /// True while the skip must hold FFXU's own input (<see cref="AutoInputHold"/>, as every other run of FFXU's own
        /// input does), so its taps reach the game in an unfocused window: while the game's results are open and the skip
        /// goes on, and not while the PC menu has the game paused.
        /// </summary>
        internal static bool AutoSkipHolds(bool autoSkip, bool gameOpen, bool pauseBlocking) => autoSkip && gameOpen && !pauseBlocking;
        /// <summary>Lane B411: the skip's hold on the host's own input, kept in step once per tick while the results are up.</summary>
        private readonly AutoInputHold _autoSkipInput = new("the auto-battle results skip");
        /// <summary>The game update the results opened at, for the lane B411 log line when they close.</summary>
        private uint _openedUpdate;
        internal Action<int> ClearTapOverride;
        internal Func<bool> PlayerActedOverride;
        private float _appliedHeldBoxH = -1f, _lastFitRootH = -1f, _lastFitHeldRowH = -1f, _lastFitFullH = -1f;
        private float _measuredInlineDetailH = InlineDetailEstH;
        // Lane B461 review: the height reserved for an inline detail from the exchange's first frame: the tallest detail there can be (a stats
        // line, a formula line, two ability rows), read once from a hidden twin of the panel; NaN until read
        private readonly VisualElement _heldSlot, _wonSlot;
        private readonly GearDetailPanel _detailProbe;
        private float _detailReserveH = float.NaN, _appliedHeldSlotH = -1f, _appliedWonSlotH = -1f;
        private bool _detailReserveWanted, _detailProbePending;
        private const string StagedClass = "br-staged";
        // Lane B461 review, B492: the last frames' panel height, the results' opacity, the held column's opacity and the
        // cross-fade's phase, for the live self-test's reading of the panel's motion: a fixed ring, nothing allocated,
        // and written only while <see cref="LogFrames"/> is on (a check turns it on; a game's results never do)
        private const int FrameLog = 2048;
        private readonly float[] _frameLog = new float[FrameLog * 5];
        private int _frameIndex;
        // Lane B461 review: the exchange's first frame waits for its layout before the cross-fade starts (the held column is
        // staged out of the row, unseen, meanwhile); 0 no cross-fade, 1 the old columns go, 2 the panel settles, 3 the held column comes
        private bool _exchangeStartPending, _heldStaged;
        private int _exchangePhase;
        private float _exchangeHoldT, _appliedStagedMinH = -1f;
        private bool _lastFitTight;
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
        private float _appliedAppear = -1f, _appliedContentO = -1f;
        private float _appliedHeadMargin = -1f, _appliedApHeight = -1f, _appliedApOpacity = -1f;
        private float _appliedCountedH = -1f, _appliedCountedM = -1f, _appliedCountedO = -1f;
        private float _appliedNoItemsH = -1f, _appliedNoItemsO = -1f;
        private float _appliedGearRowH = -1f, _appliedGearBoxH = -1f, _appliedGearTop = -1f;
        private float _appliedNoGearH = -1f, _appliedNoGearO = -1f, _appliedHeldRowH = -1f;
        private float _appliedTrayH = -1f, _appliedTrayM = -1f, _appliedTrayO = -1f, _appliedGridScale = -1f, _lastGridMaxW;
        private float _appliedExchange = -1f, _appliedSpoilsH = -1f;
        // Lane B536: the Stolen card's text as last painted, so its fade with the exchange columns repaints only on a change
        private int _appliedStolenKey = -1;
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
        /// <summary>Lane B536 review: the gil+items columns the exchange cross-fade fades (the gil card rides this).</summary>
        internal VisualElement NormalColumnsElement => _normalCols;
        internal VisualElement HeldColumnElement => _heldColumn;
        internal VisualElement ModelsTrayElement => _modelsTray;
        internal VisualElement HintElement => _hintRow;
        internal VisualElement FullBannerElement => _fullBox;
        internal int MemberRowCount => _rows.Length;
        internal VisualElement MemberRowElement(int i) => (uint)i < (uint)_rows.Length ? _rows[i].Root : null;
        internal int ItemRowCount => _items.Length;
        internal VisualElement ItemRowElement(int i) => (uint)i < (uint)_items.Length ? _items[i].Root : null;
        internal int ActiveMemberCount => _count;
        internal bool IsAnimatingForTest => _lastFrameAnimating || AnyAnimatorActive || _exchangePhase != 0;
        /// <summary>Lane B461 review: the held column's opacity (0 while it is staged or before the cross-fade's half).</summary>
        internal float HeldColumnOpacityForTest => _heldColumn.resolvedStyle.opacity;
        /// <summary>
        /// Lane B504 (owner report build 227): the fade drawn on the panel's glass — the panel's own opacity times
        /// its ancestors'. The panel's background keeps its steady stylesheet alpha (the dark sea-glass 0.96); this
        /// is what an opening animation applies over it. The brief's rule: the glass is fully there from the panel's
        /// first frame, and is never clearer (more faded) than its text while anything animates.
        /// </summary>
        internal float PanelGlassFadeForTest => DrawnOpacity(_panel);
        /// <summary>Lane B504: the fade drawn on the panel's content (its text and rows): what the opening animates.</summary>
        internal float ContentFadeForTest => DrawnOpacity(_head);
        /// <summary>Lane B504, the brief's rule as code: a panel's glass is never clearer than its text.</summary>
        internal static bool GlassHoldsText(float glassFade, float textFade) => glassFade + 0.002f >= textFade;
        /// <summary>Lane B504: an element's own opacity multiplied by every ancestor's, as it is drawn.</summary>
        private static float DrawnOpacity(VisualElement el)
        {
            float o = 1f;
            for (var e = el; e != null; e = e.parent) o *= e.resolvedStyle.opacity;
            return o;
        }
        /// <summary>
        /// Lane B461 review: the cross-fade's phase: 0 none, 1 the old columns go, 2 the panel stands still, 3 the held column comes.
        /// </summary>
        internal int ExchangePhaseForTest => _exchangePhase;
        /// <summary>Lane B461 review: the panel's height as laid out, in panel points.</summary>
        internal float PanelHeightForTest => _panel.layout.height;
        /// <summary>
        /// Lane B461 review, for the live self-test: how many frames since the screen opened <see cref="Tick"/> logged
        /// (the newest last, the oldest gone after <see cref="FrameLog"/>): only while <see cref="LogFrames"/> is on.
        /// </summary>
        internal int LoggedFrames => Math.Min(_frameIndex, FrameLog);
        /// <summary>
        /// Lane B461 review, B504: a logged frame, oldest first: the panel's height in panel points, the content's
        /// fade (the text and rows; the panel's glass itself is not faded any more), the held column's opacity (0
        /// while hidden) and the cross-fade's phase (0 none, 1 starting, 2 settling, 3 the held column coming in,
        /// 4 the exchange standing). <see cref="LoggedHeightMoving"/> says whether that frame still had something
        /// changing the panel's height.
        /// </summary>
        internal (float panel, float results, float held, float phase) LoggedFrame(int fromOldest)
        {
            int at = ((Math.Max(0, _frameIndex - FrameLog) + fromOldest) & (FrameLog - 1)) * 5;
            return (_frameLog[at], _frameLog[at + 1], _frameLog[at + 2], _frameLog[at + 3]);
        }
        /// <summary>Lane B504: whether the logged frame still had a row joining or a size animator moving the panel.</summary>
        internal bool LoggedHeightMoving(int fromOldest)
        {
            int at = ((Math.Max(0, _frameIndex - FrameLog) + fromOldest) & (FrameLog - 1)) * 5;
            return _frameLog[at + 4] > 0.5f;
        }
        /// <summary>
        /// Lane B492 (B461's follow-up 7): the checks' switch for the frame ring (<see cref="LoggedFrames"/>). Off, a
        /// results frame does nothing for it: only <see cref="GearExchangeSelfTest"/> reads the ring, so only it turns
        /// this on, and a game's results (every battle's) pay no stores. Static, like <see cref="CountAllocations"/>.
        /// </summary>
        internal static bool LogFrames { get; set; }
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

        /// <summary>
        /// For the checks: the lists, the tray and the STOLEN band are at rest, no size animation of the view running.
        /// </summary>
        internal bool LayoutSettled => !AnyAnimatorActive;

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
            float stolenStep = 0f; // lane B461: the stolen card is a column of the spoils; it has no curve of its own
            float panelStep = _appearAnim.MaxCurveStep(stepDt) * 16f + _headMarginAnim.MaxCurveStep(stepDt)
                + apStep + spoilsStep + fullStep + stolenStep;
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
                if (Shown(_wonDetail.Root) && _wonDetail.Root.worldBound.height > 0f
                    && _modelsTray.worldBound.yMin < _wonDetail.Root.worldBound.yMax - 0.5f) return false;
                for (int i = 0; i < _lastPlan.VisibleCount; i++)
                {
                    var r = _modelTiles[i].Root.worldBound;
                    if (r.xMin < col.xMin - 0.5f || r.xMax > col.xMax + 0.5f || r.yMax > col.yMax + 0.5f) return false;
                    if (gearRows.height > 0f && r.Overlaps(gearRows)) return false;
                    if (Shown(_wonDetail.Root) && _wonDetail.Root.worldBound.height > 0f && r.Overlaps(_wonDetail.Root.worldBound)) return false;
                    if (Shown(_itemsColumn) && itemsCol.width > 0f && r.Overlaps(itemsCol)) return false;
                    if (Shown(_gilSection) && gilCol.width > 0f && r.Overlaps(gilCol)) return false;
                }
                return true;
            }
        }
        /// <summary>For the checks: no row of the spoils reaches past its column (the columns clip what does not fit).</summary>
        internal bool SpoilsFit => !SpoilsMisfit(out _);

        /// <summary>
        /// For the checks: the part of <see cref="SpoilsFit"/> that does not hold, with its edges (empty when it holds),
        /// so a self-test that fails says which list is cut off and by how much.
        /// </summary>
        internal string SpoilsFitReport => SpoilsMisfit(out string why) ? why : "";

        private bool SpoilsMisfit(out string why)
        {
            why = "";
            foreach (var item in _items)
                if (Shown(item.Root) && item.Root.worldBound.yMax > _itemsColumn.worldBound.yMax + .5f)
                { why = $"an item row ends at {item.Root.worldBound.yMax:0}, past its column's {_itemsColumn.worldBound.yMax:0}"; return true; }
            if (Shown(_heldColumn))
            {
                var heldCol = _heldColumn.worldBound;
                if (_heldBox.worldBound.yMax > heldCol.yMax + .5f)
                { why = $"the held list ends at {_heldBox.worldBound.yMax:0}, past its column's {heldCol.yMax:0}"; return true; }
                if (_below.worldBound.yMin < _heldBox.worldBound.yMax - .5f)
                { why = $"the 'more' label starts at {_below.worldBound.yMin:0}, over the held list that ends at {_heldBox.worldBound.yMax:0}"; return true; }
                if (_below.worldBound.yMax > heldCol.yMax + .5f)
                { why = $"the held list's 'more' label ends at {_below.worldBound.yMax:0}, past its column's {heldCol.yMax:0}"; return true; }
                if (Shown(_heldDetail.Root) && _heldDetail.Root.worldBound.yMax > heldCol.yMax + .5f)
                { why = $"the held detail ends at {_heldDetail.Root.worldBound.yMax:0}, past its column's {heldCol.yMax:0}"; return true; }
            }
            if (Shown(_gearColumn))
            {
                var gearCol = _gearColumn.worldBound.yMax;
                if (_gear.Root.worldBound.yMax > gearCol + .5f)
                { why = $"the won list ends at {_gear.Root.worldBound.yMax:0}, past its column's {gearCol:0}"; return true; }
                if (Shown(_wonDetail.Root) && _wonDetail.Root.worldBound.yMax > gearCol + .5f)
                { why = $"the won detail ends at {_wonDetail.Root.worldBound.yMax:0}, past its column's {gearCol:0}"; return true; }
            }
            if (Shown(_modelsTray) && _modelsTray.worldBound.yMax > _gearColumn.worldBound.yMax + .5f)
            { why = $"the models tray ends at {_modelsTray.worldBound.yMax:0}, past its column's {_gearColumn.worldBound.yMax:0}"; return true; }
            return false;
        }

        private static bool Shown(VisualElement e) => e.resolvedStyle.display == DisplayStyle.Flex;

        internal BattleEndView(VisualElement root, Ui ui)
        {
            // Lane B402: the skip's Confirm goes the way a click's does, and never under the Esc/Settings menu
            _skipTap = scan => Ui.Instance is not { Pause: { Blocking: true } } && SendTap(scan);
            _wonGearName = WonGearName;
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
            _title = Ui.Label(_head, "ui-title", "Battle results");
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
            // Lane B536: Equipment held and Equipment won are the exchange's own cards (<see cref="ExchangeCards"/>)
            _heldColumn.AddToClassList(ExchangeCards.InExchangeClass);
            _heldColumn.usageHints = UsageHints.DynamicTransform;
            _above = More(_heldColumn, -1);
            _heldListRow = Box(_heldColumn, "br-held-list-row");
            _heldBox = Box(_heldListRow, "br-held-box");
            _held = ui.Menu(_heldBox, "spoils-held");
            // Lane B386: hover previews details only and never walks the game cursor (competing hover taps against
            // wheel scrolling caused rapid flicker between adjacent rows).
            _held.HoverSelects = false;
            _held.HoverChanged = row => _heldHoverRow = row;
            _held.Root.RegisterCallback<PointerLeaveEvent>(_ => _heldHoverRow = -1);
            _heldParts = new GearRowParts(_held);
            _heldScrollBar = new MenuScrollBar(_heldListRow, "spoils-held-scroll", "br-scroll-track", "br-scroll-thumb", SeekHeldTop);
            _below = More(_heldColumn, 1);
            // Lane B461 review: the inline detail keeps one height for a whole exchange, so which row the pointer is on never
            // resizes the column or the panel: the slot under it reserves the tallest detail's height, the detail hugs its lines
            _heldSlot = Box(_heldColumn, "br-detail-slot");
            _heldDetail = new GearDetailPanel(_heldSlot, inline: true);
            _heldColumn.RegisterCallback<WheelEvent>(e =>
            {
                if (_exchange && _lastHeldTotal > _heldVisibleRows && e.delta.y != 0)
                {
                    if (Ui.Instance is not { Pause: { Blocking: true } } && !_heldScrollBar.IsDragging)
                        StepHeldView(e.delta.y > 0 ? 1 : -1);
                    e.StopPropagation();
                }
            });
            // a row of the side the game's cursor is not on does nothing by itself: the click on its column moves there
            _otherSide = (_, _) => { };
            _onHeldRowClick = OnHeldRowClick;

            _gearColumn = Column(_spoils, "Equipment won", out _wonTitle);
            _gearColumn.AddToClassList(GearColumnClass);
            _gearColumn.AddToClassList(ExchangeCards.InExchangeClass);
            _gearBox = Box(_gearColumn, "br-gear-box");
            _gear = ui.Menu(_gearBox, "spoils-gear");
            _gear.HoverSelects = false;
            _gear.HoverChanged = row => _hoverRow = row;
            _gear.GameMenuOpen = () => _open && _exchange && (_picked ? _side == 0 : _side == 1);
            _gearParts = new GearRowParts(_gear);
            _noGear = Ui.Label(_gearColumn, "br-empty", "No equipment");
            // the pointer over a row of the gear won shows its card / details without sending game taps
            _gear.Root.RegisterCallback<PointerMoveEvent>(e => _hoverRow = GearRowAt(e.position));
            _gear.Root.RegisterCallback<PointerLeaveEvent>(_ => _hoverRow = -1);
            _wonSlot = Box(_gearColumn, "br-detail-slot");
            _wonDetail = new GearDetailPanel(_wonSlot, inline: true);
            _detailProbe = new GearDetailPanel(_heldColumn, inline: true);
            _detailProbe.Root.AddToClassList("br-detail-probe");

            // Lane B107: 3D spoil preview tray strictly below the equipment text rows (and inline won detail).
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
                RefreshHeldFitAndLayout(_appearAnim.Value < 0.05f, fullH);
                ApplySpoilModelsLayout(_appearAnim.Value < 0.05f, _lastGearFull, fullH);
                if (_spoilsHeightLocked)
                {
                    float tgtSpoilsH = ComputeSpoilsTargetHeight(_lastExchangeForAnim, _count > 4, _lastItemCount,
                        _lastGearCount, _lastHeldCount, _countedOpacityAnim.Target > 0.5f, fullH);
                    _spoilsHeightAnim.SetTarget(tgtSpoilsH);
                }
            });

            // Lane B430/B461: what the party stole in the battle, apart from the spoils (the game pays a steal into
            // the bag at once, so its own results never list it): a card of the spoils row, made like its other cards
            _stolenBox = Column(_spoils, "Stolen", out _stolenHead);
            _stolenBox.AddToClassList("br-stolen-box");
            _stolenHead.AddToClassList("br-stolen-head");
            var stolenAt = _gearColumn.parent;
            if (stolenAt != null) stolenAt.Insert(Math.Max(0, stolenAt.IndexOf(_gearColumn)), _stolenBox);
            _stolen = Box(_stolenBox, "br-stolen");
            _stolenHeadRow = Box(_stolen, "br-stolen-head-row");
            _stolenMore = Ui.Label(_stolenHeadRow, "br-stolen-more");
            _stolenRows = Box(_stolen, "br-stolen-rows");
            for (int i = 0; i < _stolenItems.Length; i++) _stolenItems[i] = new StolenRow(_stolenRows);
            Ui.Show(_stolenBox, false);

            _fullBox = Box(_panel, "br-full-box");
            _full = Ui.Label(_fullBox, "br-full");
            Ui.Show(_fullBox, false);

            _abilityName = id => _lastText != null ? _lastText.Kernel(id) : "";
            _card = new GearDetailPanel(_root, inline: false);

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

        /// <summary>A row above or below the gear held saying how much more there is; a click scrolls a page that way.</summary>
        private Label More(VisualElement parent, int direction)
        {
            var more = Ui.Label(parent, "br-more-rows");
            more.pickingMode = PickingMode.Position;
            more.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0 || !_exchange || _lastHeldTotal <= _heldVisibleRows) return;
                StepHeldView(direction * _heldVisibleRows);
                e.StopPropagation();
            });
            return more;
        }

        /// <summary>Steps the held list visual window by <paramref name="delta"/> rows without sending game taps.</summary>
        private void StepHeldView(int delta)
        {
            if (_lastHeldTotal <= 0 || delta == 0) return;
            _heldWalkTarget = -1;
            int next = FieldMenu.ListWindow.Step(_heldViewTop, delta, _lastHeldTotal, _heldVisibleRows);
            if (next != _heldViewTop)
            {
                _heldViewTop = next;
                RefreshHeldListIfReady();
            }
        }

        /// <summary>Lane B411: the states auto battle's skip tapped, as "0xc 0xe", for the log line at the close.</summary>
        private static string TappedStatesText(uint states)
        {
            var text = new System.Text.StringBuilder();
            for (int bit = 0; bit < 32; bit++)
                if ((states & (1u << bit)) != 0) text.Append(text.Length == 0 ? "0x" : " 0x").Append(bit.ToString("x"));
            return text.ToString();
        }

        /// <summary>Jumps the held list visual window to <paramref name="firstLine"/> (scrollbar click/drag).</summary>
        private void SeekHeldTop(int firstLine)
        {
            if (_lastHeldTotal <= 0) return;
            _heldWalkTarget = -1;
            int maxFirst = Math.Max(0, _lastHeldTotal - Math.Max(1, _heldVisibleRows));
            int next = Math.Clamp(firstLine, 0, maxFirst);
            if (next != _heldViewTop)
            {
                _heldViewTop = next;
                RefreshHeldListIfReady();
            }
        }

        /// <summary>Starts walking the game's held cursor to the clicked row and confirming it.</summary>
        private void OnHeldRowClick(int visibleRow, bool confirm)
        {
            if (!confirm || !_exchange || !_heldActive || PlayerActedThisFrame()) return;
            int abs = _heldViewTop + visibleRow;
            if ((uint)abs >= (uint)_lastHeldTotal) return;
            if (_lastView != null && _lastView.Gear[abs].Worn) return;
            if (_picked && _side == 0) return;
            _heldWalkTarget = abs;
            _heldWalk.Begin(); // lane B476: a new move of the player's
            _heldWalkTries = 0;
            _heldWalkStalls = 0;
            _heldWalkLastDist = -1;
        }

        /// <summary>
    /// Lane B461 review: whether results on screen are a battle's, by what they carry. A chest's gear exchange has no
    /// party rows, no gil won and no drops (its gear is a spoil for the exchange, never a drop), so any of the three
    /// makes the results a battle's. A battle with none of the three (an aeon's alone, a boss that gives nothing) is
    /// not told from a chest's by anything in the snapshot: a follow-up, the game's g_AtelMenuOtakaraFlag.
    /// </summary>
    internal static bool IsBattleResults(BattleEnd e)
    {
        return e.Rows.Count > 0 || e.GilWon > 0 || e.Items.Count > 0;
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
            bool gameOpen = e.Open && (s.Menus.MainMask & BattleEndMask) != 0;
            bool open = Staged != null || gameOpen;
            // Lane B411 review: a script page up (a dialogue, a yes/no) reads Confirm itself, so while one shows the results'
            // seam is given no tap at all (<see cref="NoTap"/>): neither skip's Confirm can turn that page or take its choice.
            bool page = AutoBattleResultsSkip.PageOpen(s.Messages);
            // Lane B411: with auto battle on and the row on, the game's own results go on by themselves. Their taps need
            // FFXU's own input held while the results are open, unless the PC menu has the game paused.
            bool autoSkip = AutoSkipFor(s, Staged != null, page);
            // Lane mp-duel-battle-ui: a duel's results are nobody's to read. They stay hidden and are gone through, in an
            // unfocused window too: the other player's game does not wait for this one's focus
            bool duel = Staged == null && BattleSides.ResultsAreADuels;
            _autoSkipInput.Sync(GameHost.Instance, AutoSkipHolds(autoSkip || duel && !page, gameOpen, Ui.Instance is { Pause: { Blocking: true } }));
            // Lane B402: fully empty results (most flees) stay hidden; the skip taps Confirm through the game's own waits
            var skipTap = page ? NoTap : _skipTap;
            // Lane B536: with the gear full, the skip reads the won gear's marks (the same records the spoils page
            // shows) so it can leave the exchange by Select when every won piece is for sale; refreshed here, ahead
            // of this frame's Render, or the decision would lag a frame behind the state it answers
            int wonCount = 0;
            if (autoSkip && e.GearFull)
            {
                // B536 review: only this frame's fresh read judges the skip — a count remembered from an earlier
                // read (the last results', say) over records it no longer holds would leave the exchange on stale gear
                wonCount = GameHost.Instance?.Game?.BattleEndGear(_gearRecords) ?? 0;
            }
            if (Staged == null && SkipEmpty.Step(e, gameOpen, s.Update, view.StolenCount, skipTap, autoSkip,
                    EquipmentMarksStore.Current, UserSettings.Current.AutoMarkGear, _gearRecords, wonCount, _wonGearName, duel)) open = false;
            long openingStart = 0;
            if (open != _open)
            {
                _open = open;
                Ui.Show(_root, open);
                if (open)
                {
                    openingStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    _openedUpdate = s.Update;
                    Restart();
                }
                else
                {
                    // Lane B411: one line per results that auto battle's skip went through, for the checks' logs
                    if (Staged == null && SkipEmpty.AutoTappedStates != 0)
                    {
                        UnityEngine.Debug.Log("ffx results: auto battle tapped Confirm at " + TappedStatesText(SkipEmpty.AutoTappedStates)
                            + "; open for " + unchecked(s.Update - _openedUpdate) + " game updates");
                        // Lane B536: one line when the exchange was left without a swap, naming the pieces left behind
                        if (SkipEmpty.ExchangeSkipped)
                            UnityEngine.Debug.Log(EmptyResultsSkip.ExchangeLeftLog(SkipEmpty.LeftBehindText));
                    }
                    _closing = false; _hadBackdropThisOpen = false; ReleaseSpoilModels();
                    _hoverRow = _heldHoverRow = _wonCursorRow = _lastCursorWon = _cardRow = -1;
                    _gearRecordCount = _heldRecordCount = 0;
                    _heldWalkTarget = -1;
                    ClearHeldWalkTaps();
                    _gear.ClearIntent();
                    _card.Hide(); _heldDetail.Hide(); _wonDetail.Hide();
                }
            }
            if (!open)
            {
                // Lane B107: pre-import pending dropped gear models during battle victory before results open.
                if (view.InBattle && view.SpoilModelCount > 0 && SpoilsModelRules.Active())
                    _modelsStage.Prefetch(StateView3D.Instance?.Library, view);
                return;
            }
            SyncLookClass(Looks.LiveLook.Classic);
            _lastSnapshot = s;
            _lastView = view;
            _lastEnd = e;
            _lastSnapshotUpdate = s.Update;
            if (Staged == null && ResultsBackdropCapture.IsClosingState(e.State)) StartCloseFade();
            var r = BattleData.Shared.Results;
            bool growth = BattleData.Shared.Available;
            if (Staged != null) { _stagedResults.Update(Staged, view, StagedAllowLeave); r = _stagedResults; growth = true; }
            // Lane B461: a battle's results carry the party's rows. A chest's gear exchange opens the same screen with
            // no battle behind it and none of a battle's own fields: no rows, so no steals, no AP heading, no overkills
            // (the game clears its own: gil, drops, AP; the steals stayed on the native side until the next battle)
            // Lane B461 review: the party's rows are not the only battle field. A battle no party member took a turn in
            // (an aeon's alone) has no rows, and passed for a chest's exchange: any of the battle's own lists decides
            // now (IsBattleResults). The snapshot has no surer word: its battle flag is already off while the results are
            // on screen (the live self-test logs it), and the game's own flag for a chest is not in the snapshot
            bool battle = IsBattleResults(e);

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
            Ui.Show(_bonus, battle && r.Overkills > 0);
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

            // Gear full banner text & target height computed before the STOLEN band and the exchange row-fit: the
            // band and the held list share one budget, so both count the banner's height in it (lane B430's review).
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

            RenderStolen(view, battle);
            if (_exchange && !_wasExchange)
            {
                _firstExchangeRender = true;
                _heldHoverRow = -1;
                _heldWalkTarget = -1;
                ClearHeldWalkTaps();
                _lastGameHeldAbs = -1;
                _lastCursorWon = -1;
                _measuredInlineDetailH = InlineDetailEstH;
            }
            else if (!_exchange && _wasExchange)
            {
                _heldHoverRow = -1;
                _heldWalkTarget = -1;
                ClearHeldWalkTaps();
                _gear.ClearIntent();
                _lastCursorWon = -1;
                _measuredInlineDetailH = InlineDetailEstH;
                _heldDetail.Hide();
                _wonDetail.Hide();
                SyncDetailSlots();
                // Lane B461 review: the next exchange reads the tallest detail again, and never starts from this one's cross-fade
                _detailReserveH = float.NaN;
                _detailProbePending = false;
                Ui.Show(_detailProbe.Root, false);
                _exchangeStartPending = false;
                _exchangePhase = 0;
                if (_heldStaged)
                {
                    StageHeldColumn(false);
                    Ui.Show(_heldColumn, false);
                }
            }
            if (!_exchange) SyncShortViewport(0f);
            _wasExchange = _exchange;
            _panel.EnableInClassList("br-exchange", _exchange);

            SetAnim(ref _fullHeightAnim, fullTargetH, snapInitial);
            SetAnim(ref _fullMarginAnim, e.GearFull ? (_shortViewport ? 4f : 8f) : 0f, snapInitial);
            SetAnim(ref _fullOpacityAnim, e.GearFull ? 1f : 0f, snapInitial);

            // The exchange (TkBtlEndCtrl 0x20 and 0x25): up and down move the list of the side the cursor is on; once
            // a piece is picked they move the other list instead, and both cursors show. A list the keys do not move
            // takes no clicks of its own.
            _side = (int)e.Side; _picked = _exchange && e.Picked;
            _heldActive = _exchange && (_picked ? _side == 1 : _side == 0);
            bool wonActive = _exchange && (_picked ? _side == 0 : _side == 1);
            int scope = (int)state << 2 | _side << 1 | (_picked ? 1 : 0);
            _lastScope = scope;
            _gearNames.Clear(); _gearOwners.Clear(); _gearIds.Clear();
            foreach (var g in e.GearSpoils)
            {
                if (!g.Used)
                {
                    if (_exchange)
                    {
                        _gearNames.Add("Empty slot");
                        _gearOwners.Add("");
                        _gearIds.Add(0);
                    }
                    continue;
                }
                _gearNames.Add(text.Gear(g));
                // (the battle's names are cached: this allocates nothing per update)
                _gearOwners.Add(OwnerName(s, text, g.Character));
                _gearIds.Add(g.Id);
            }
            if (_exchange)
            {
                if (_lastCursorWon >= 0 && e.CursorWon != _lastCursorWon) _hoverRow = -1;
                _lastCursorWon = e.CursorWon;
            }
            float gearRowH = GearRowHeight(_exchange, tight);
            SetAnim(ref _gearRowHeightAnim, gearRowH, snapInitial || _gearNames.Count == 0);
            SetAnim(ref _gearBoxHeightAnim, _gearNames.Count * gearRowH, snapInitial);
            SetAnim(ref _gearTopAnim, _exchange ? (_shortViewport ? 18f : ExchangeGearTop) : 0f, snapInitial);
            SetAnim(ref _noGearHeightAnim, _gearNames.Count == 0 ? EmptyLineH : 0f, snapInitial);
            SetAnim(ref _noGearOpacityAnim, _gearNames.Count == 0 ? 1f : 0f, snapInitial);

            _gear.Present(_gearNames, _exchange && (_side == 1 || _picked) ? e.CursorWon : -1, scope, null,
                !_exchange || wonActive ? null : _otherSide, _gearOwners, null);
            // Lane B526: stolen + gear drops (not the exchange) → three columns: Gil over Items, Stolen, Equipment won
            bool stacked = !_exchange && _stolenTotal > 0 && _gearNames.Count > 0;
            if (stacked != _spoilsStacked) { _spoilsStacked = stacked; _normalCols.EnableInClassList("br-spoils-stacked", stacked); _spoils.EnableInClassList("br-spoils-3col", stacked); }
            // Lane B526 review: stolen without gear → Stolen shares the width (it was a fixed 220 px card, and "Sleeping
            // Pow…" was cut while Items and Equipment won stood empty and wide)
            bool stolenOnly = !_exchange && _stolenTotal > 0 && _gearNames.Count == 0;
            if (stolenOnly != _spoilsStolenOnly) { _spoilsStolenOnly = stolenOnly; _spoils.EnableInClassList("br-spoils-stolen-only", stolenOnly); }
            _gearRecordCount = _gearNames.Count == 0 ? 0 : Staged != null ? ReadStagedGear()
                : (GameHost.Instance?.Game?.BattleEndGear(_gearRecords) ?? 0);
            ShowGearParts();
            _wonCursorRow = _exchange && e.CursorWon >= 0 ? e.CursorWon : (_gearNames.Count > 0 ? 0 : -1);
            _lastGearCount = _gearNames.Count;
            _lastText = text;

            // Lane B386: the gear held shows only whole rows that fit inside the column, with ↑/↓ N more on their own
            // lines, proportional scrollbar, matching slot dots / sell price / owner, and zero-flicker visual scrolling.
            _top = Math.Max(0, e.Top);
            int total = view.GearCount;
            _lastHeldTotal = total;
            bool held = false;
            if (_exchange)
            {
                _heldRecordCount = total == 0 ? 0 : Staged != null ? ReadStagedHeldGear()
                    : (GameHost.Instance?.Game?.BattleEndHeldGear(_heldRecords) ?? 0);
                RefreshHeldFit(tight, fullTargetH, snapInitial);
                int gameAbs = total > 0 ? Math.Clamp(_top + Math.Max(0, e.Cursor), 0, total - 1) : -1;
                if (_firstExchangeRender) _heldViewTop = _top;
                bool cursorMoved = gameAbs != _lastGameHeldAbs;
                if (cursorMoved && !_firstExchangeRender) _heldHoverRow = -1;
                _lastGameHeldAbs = gameAbs;
                // Lane B461: the first frame of an exchange (and the first of a reading the Tick asks for, once the
                // column has grown narrower than the rows were read at) presents the whole list for one reading,
                // which fixes its rows' one height
                // Lane B461 review: the exchange's first frame lays its list and its tallest detail out unseen (the held column
                // is staged out of the row); the Tick starts the cross-fade once that layout is final
                if (_firstExchangeRender || _detailReserveWanted) MeasureDetailReserve();
                if (_firstExchangeRender)
                {
                    _heldTwoLine = false; _heldParts.ForceLines = null; _heldMeasuring = true;
                    _exchangeStartPending = !snapInitial;
                    if (_exchangeStartPending)
                    {
                        StageHeldColumn(true);
                        Ui.Show(_heldColumn, true);
                        _heldColumn.style.opacity = 0f;
                    }
                }
                if (_heldMeasureWanted) { _heldMeasureWanted = false; _heldMeasuring = true; }
                if (_heldMeasuring) PresentHeldAll(s, text, view, scope);
                else PresentHeldWindow(s, text, e, view, scope, gameAbs, pinCursor: cursorMoved);
                _firstExchangeRender = false;
                held = _heldNames.Count > 0;
            }
            else
            {
                float heldRowH = HeldRowHeight(tight);
                SetAnim(ref _heldRowHeightAnim, heldRowH, snapInitial || !Shown(_heldColumn));
            }
            PumpHeldWalk(s, state, e, total);
            SyncDetails();

            // Sync 3D spoils tray after target counts/exchange/full/details are known so it computes from final target bounds.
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
            else if (wantExchangeCols != _lastExchangeForAnim && !_exchangeStartPending)
            {
                // Lane B461 review: the Tick starts the way into the exchange (BeginExchangeTransition) once its layout is
                // final; any other change of columns is the cross-fade's own, from wherever it is
                _exchangePhase = 0;
                _exchangeStartPending = false;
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

            // Lane B461: the stolen card takes its rows from the spoils' height (it may have asked for more above)
            LayoutStolen(s, text, ComputeSpoilsTargetHeight(wantExchangeCols, tight, items, _gearNames.Count, _lastHeldCount,
                gilCounting, fullTargetH));

            // TkBtlEndCtrl: 0xb..0xd count the AP, 0x14..0x18 the gil; Confirm finishes a count at once
            bool apCounting = !r.ApDone && state >= 0xb && state <= 0xd;
            bool counting = apCounting || r.GilLeft > 0 && state >= 0x14 && state <= 0x18;
            int active = _exchange ? 3 : !r.ApDone ? 0 : r.GilLeft > 0 ? 1 : 2;
            Ui.Text(_phase, _exchange ? "Gear exchange" : apCounting ? "Counting AP" : counting ? "Counting gil"
                : r.Done ? "All counted" : r.ApDone ? "AP counted" : "Results");
            // Lane B461: a chest's gear exchange is no battle's results: its title says what it is, alone, and nothing
            // of a battle's is on it
            Ui.Text(_title, battle ? "Battle results" : "Gear exchange");
            Ui.Show(_phase, battle);
            Ui.Show(_apSection, battle);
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

            // lane B509: a hint is a template (Ui.Hint names each key for the player's device and draws it as a badge):
            // Confirm, Back and the game's Select button are keys too, as the arrows are
            Ui.Hint(_hint, !_exchange ? counting ? "[Confirm]: skip the count" : "[Confirm]: continue"
                : _picked ? "[↑] [↓]  choose     [Confirm]: swap     [Back]: back"
                : "[←] [→]  switch list     [↑] [↓]  choose     [Confirm]: pick     [Select]: done");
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

        /// <summary>The most steal rows the STOLEN card lists (the rest are counted up in its heading).</summary>
        internal const int MaxStolenRows = 8;
        /// <summary>A stolen row is two lines: the item with its count, and under it the thief behind a mark.</summary>
        private const float StolenRowNormalH = 46f, StolenRowTightH = 42f, StolenRowShortH = 38f, StolenMoreH = 20f;
        private readonly VisualElement _stolenBox, _stolen, _stolenHeadRow, _stolenRows;
        private readonly Label _title, _stolenHead, _stolenMore;
        private readonly StolenRow[] _stolenItems = new StolenRow[MaxStolenRows];
        private List<StolenLine> _stolenLines = new(), _stolenOrder = new();
        private long _stolenKey = -1;
        private int _stolenRowsShown, _stolenTotal;
        private bool _spoilsStacked, _spoilsStolenOnly;
        private string _stolenLanguage;
        private readonly string[] _thiefNames = new string[BattleView.MaxBattlers];
        private int _thiefNamesVersion = -1;
        private string _thiefLanguage;
        private bool _heldMeasuring, _heldMeasureWanted, _heldTwoLine;

        /// <summary>
        /// Lane B461 review: the height a column counts for its inline detail: the reserved height with its margin, the
        /// same whichever record is detailed (the estimate only before the tallest detail was read).
        /// </summary>
        private float DetailBlockH(GearDetailPanel detail)
        {
            if (!_inlineDetails || !detail.IsShown) return 0f;
            return float.IsNaN(_detailReserveH) ? InlineDetailEstH : _detailReserveH + DetailMargin;
        }

        /// <summary>
        /// Lane B461 review: the slots under the inline details take the tallest detail's height (with its margin) while
        /// their detail is shown in the exchange, nothing otherwise; so a column keeps one height whichever record is
        /// detailed, and none is reserved outside the exchange or with the floating card.
        /// </summary>
        private void SyncDetailSlots()
        {
            float reserve = float.IsNaN(_detailReserveH) ? 0f : _detailReserveH + DetailMargin;
            float held = _inlineDetails && _heldDetail.IsShown ? reserve : 0f;
            float won = _inlineDetails && _wonDetail.IsShown ? reserve : 0f;
            if (Mathf.Abs(held - _appliedHeldSlotH) > 0.01f) { _appliedHeldSlotH = held; _heldSlot.style.minHeight = held; }
            if (Mathf.Abs(won - _appliedWonSlotH) > 0.01f) { _appliedWonSlotH = won; _wonSlot.style.minHeight = won; }
        }

        /// <summary>
        /// Lane B461 review: asks for the tallest detail's height: the hidden twin shows that case until the Tick reads it.
        /// The height read before stays until then, so nothing moves while the twin is laid out.
        /// </summary>
        private void MeasureDetailReserve()
        {
            _detailReserveWanted = false;
            _detailProbePending = true;
            _detailProbe.ShowTallest();
        }

        /// <summary>
        /// Lane B461 review: reads the tallest detail's height once the twin is laid out, gives it to the slots, and tells
        /// the list's fit, the spoils row's running curve and the tray. True once a height is known.
        /// </summary>
        private bool DetailReserveReady(float fullTargetH)
        {
            if (!_detailProbePending) return !float.IsNaN(_detailReserveH);
            if (!Shown(_detailProbe.Root) || !(_detailProbe.Height > 1f)) return !float.IsNaN(_detailReserveH);
            _detailProbePending = false;
            _detailReserveH = _detailProbe.Height;
            Ui.Show(_detailProbe.Root, false);
            SyncDetailSlots();
            if (RefreshHeldFit(_count > 4, fullTargetH, false)) RefreshHeldListIfReady();
            if (_spoilsHeightLocked)
                _spoilsHeightAnim.SetTarget(ComputeSpoilsTargetHeight(_lastExchangeForAnim, _count > 4, _lastItemCount,
                    _lastGearCount, _lastHeldCount, _countedOpacityAnim.Target > 0.5f, fullTargetH));
            _lastTrayKey = int.MinValue;
            ApplySpoilModelsLayout(false, _lastGearFull, fullTargetH);
            return true;
        }

        /// <summary>
        /// Lane B461 review: the width the held column has once the exchange has its two columns (the left pane's flexGrow is
        /// 1 there): both columns take flex-basis 0 and share what is left, so it follows from their widths now.
        /// </summary>
        private float FinalColumnWidth()
        {
            var gear = _gearColumn.resolvedStyle;
            float gearOuter = _gearColumn.layout.width + gear.marginLeft + gear.marginRight;
            float free = _leftPane.layout.width + gearOuter - gear.paddingLeft - gear.paddingRight;
            var held = _heldColumn.resolvedStyle;
            return free / (1f + gear.flexGrow) - held.marginLeft - held.marginRight;
        }

        /// <summary>Lane B461 review: a held row's room at the column's final width, read while the column is staged (wider).</summary>
        private float HeldRowWidthAtFinalColumn()
            => _heldParts.RowWidth - (_heldColumn.layout.width - FinalColumnWidth());

        /// <summary>
        /// Lane B461 review: the cross-fade into the exchange starts once its layout is final (the whole held list read at
        /// the column's final width, the tallest detail measured): the held box has its height, and the spoils row takes the
        /// exchange's height while the old columns go. The held column stays staged until the panel stands still
        /// (<see cref="StepExchangeTransition"/>).
        /// </summary>
        private void BeginExchangeTransition()
        {
            _exchangeStartPending = false;
            bool held = _heldNames.Count > 0;
            _lastExchangeForAnim = held;
            _lastHeldForAnim = held;
            _exchangePhase = 0;
            if (!held)
            {
                StageHeldColumn(false);
                Ui.Show(_heldColumn, false);
                return;
            }
            float fullH = _lastGearFull ? _fullHeightAnim.Target : 0f;
            _exchangeAnim.Snap(0f, ExchangeOut);
            _exchangeAnim.SetTarget(0.5f, ExchangeOut);
            float curSpoilsH = _spoils.layout.height > 1f ? _spoils.layout.height : _spoilsHeightAnim.Value;
            _spoilsHeightAnim.Snap(curSpoilsH);
            _spoilsHeightAnim.SetTarget(ComputeSpoilsTargetHeight(true, _count > 4, _lastItemCount, _lastGearCount, _lastHeldCount,
                _countedOpacityAnim.Target > 0.5f, fullH), ExchangeOut);
            _spoilsHeightLocked = true;
            _exchangePhase = 1;
        }

        /// <summary>
        /// Lane B461 review: the cross-fade's phases. At the half, the old columns are gone: the view waits there until no
        /// animator that can change the panel's height runs any more (at most <see cref="ExchangeHoldMax"/>), then the held
        /// column comes in. True when the frame is to draw its styles.
        /// </summary>
        private bool StepExchangeTransition(float dt)
        {
            switch (_exchangePhase)
            {
                case 1:
                    if (_exchangeAnim.Active) return false;
                    _exchangePhase = 2;
                    _exchangeHoldT = 0f;
                    return false;
                case 2:
                    _exchangeHoldT += dt;
                    if (_exchangeHoldT < ExchangeHoldMax && !ExchangeHeightSettled) return false;
                    _exchangePhase = 3;
                    _exchangeAnim.SetTarget(1f, ExchangeIn);
                    return true;
                default:
                    if (_exchangePhase == 3 && !_exchangeAnim.Active)
                    {
                        _exchangePhase = 0;
                        // the rows were read for this width: from here the column's own width is what they were read at
                        if (_heldColumn.layout.width > 0f) _heldHave = _heldColumn.layout.width;
                    }
                    return false;
            }
        }

        /// <summary>Lane B461 review: nothing runs that can change the panel's height (the cross-fade itself aside).</summary>
        private bool ExchangeHeightSettled =>
            !_spoilsHeightAnim.Active && !_fullHeightAnim.Active && !_fullMarginAnim.Active
            && !_apHeightAnim.Active && !_apFadeActive && !_apHeightLocked
            && !_gearRowHeightAnim.Active && !_gearBoxHeightAnim.Active && !_gearTopAnim.Active
            && !_heldRowHeightAnim.Active && !_trayHeightAnim.Active && !_trayMarginAnim.Active
            && !_headMarginAnim.Active && !_countedHeightAnim.Active && !_countedMarginAnim.Active
            && !_noGearHeightAnim.Active && !_noItemsHeightAnim.Active;

        /// <summary>
        /// Lane B461 review: something still changes the panel's height: a party member's row joining or leaving, or one
        /// of the size animators of <see cref="ExchangeHeightSettled"/>.
        /// </summary>
        private bool PanelHeightMoving
        {
            get
            {
                for (int i = 0; i < _rows.Length; i++)
                    if (_rows[i].IsShown && _rows[i].HeightMoving) return true;
                return !ExchangeHeightSettled;
            }
        }

        /// <summary>
        /// Lane B504 (owner report build 227): the opening fades the panel's content — its text and rows — while the
        /// panel's glass, background and the backdrop behind it are fully there from the panel's first frame. The
        /// brief: a short fade of the whole panel together would also be fine, but the glass must never be clearer
        /// than its text, so only the content fades; the rows may still grow in under it.
        /// </summary>
        private void ApplyContentOpacity(float o)
        {
            if (Math.Abs(o - _appliedContentO) <= 0.002f) return;
            _appliedContentO = o;
            _head.style.opacity = o;
            _apSection.style.opacity = o;
            _spoils.style.opacity = o;
            _fullBox.style.opacity = o;
            _hintRow.style.opacity = o;
        }

        /// <summary>
        /// Lane B461 review: staged, the held column lies unseen over the left pane at the size it has in the row, so the
        /// Tick can read its list before the cross-fade; the pane keeps at least its height for it. Un-staged, the pane's
        /// own children set its height again.
        /// </summary>
        private void StageHeldColumn(bool staged)
        {
            if (staged == _heldStaged) return;
            _heldStaged = staged;
            _heldColumn.EnableInClassList(StagedClass, staged);
            if (staged) return;
            _appliedStagedMinH = -1f;
            _leftPane.style.minHeight = StyleKeyword.Null;
        }
        private float _heldHave;
        private float _heldWidthSeen;
        private int _heldStill;
        /// <summary>Lane B461, for the checks: the title as shown ("Battle results", or a chest exchange's own).</summary>
        internal string TitleText => _title.text;
        /// <summary>Lane B461, for the checks: the held list's rows run on two lines for this open.</summary>
        internal bool HeldRowsTwoLine => _heldTwoLine;

        /// <summary>One steal of the card: a thief's item with its added-up count, or the thief's added-up gil.</summary>
        private struct StolenLine
        {
            internal int Actor, Item, Count, Gil;
        }

        /// <summary>For the checks: the STOLEN card's element.</summary>
        internal VisualElement StolenElement => _stolenBox;
        /// <summary>For the checks: how many rows the card shows.</summary>
        internal int StolenRowsShown => _stolenRowsShown;
        /// <summary>For the checks: the steals the card lists, <c>thief:0xITEM xN</c> or <c>thief:N gil</c>, joined by " | ".</summary>
        internal string StolenText
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < _stolenLines.Count; i++)
                {
                    var l = _stolenLines[i];
                    if (i > 0) sb.Append(" | ");
                    sb.Append(l.Actor).Append(':');
                    if (l.Item != 0) sb.Append("0x").Append(l.Item.ToString("X")).Append(" x").Append(l.Count);
                    else sb.Append(l.Gil).Append(" gil");
                }
                return sb.ToString();
            }
        }

        private float StolenRowHeight() => _shortViewport ? StolenRowShortH : _count > 4 ? StolenRowTightH : StolenRowNormalH;

        /// <summary>The card's padding and border, and its title with its rule.</summary>
        private float StolenCardChrome => (_shortViewport ? 13f : 17f) + WonTitleBlockHeight;

        /// <summary>
        /// Lane B461: the stolen card's height for <paramref name="rows"/> rows, its "+N more" line counted while
        /// rows are left out (0 while the card is closed).
        /// </summary>
        private float StolenCardHeight(int rows) => rows <= 0 ? 0f
            : StolenCardChrome + rows * StolenRowHeight() + (rows < _stolenTotal ? StolenMoreH : 0f);

        /// <summary>
        /// Lane B461: how many of <paramref name="total"/> steals fit a spoils row <paramref name="spoilsH"/> high:
        /// the card takes its rows from the spoils' height, and one row always fits.
        /// </summary>
        private int StolenRowsThatFit(float spoilsH, int total)
        {
            if (total <= 0) return 0;
            float room = spoilsH - StolenCardChrome;
            int rows = (int)Math.Floor(room / StolenRowHeight());
            if (rows < total) rows = (int)Math.Floor((room - StolenMoreH) / StolenRowHeight());
            return Math.Clamp(rows, 1, Math.Min(total, MaxStolenRows));
        }

        /// <summary>
        /// Lane B430: the battle's steals (<see cref="BattleView.Stolen"/>, read from the game's own hit records: a
        /// Steal's or Mug's item with its count, Mug's gil) as the STOLEN card of the spoils row (lane B461: a band
        /// across the panel before, the owner: "much too wide ... it should integrate nicely with the existing
        /// design"): one row per thief and item (counts added up), then each thief's gil. The game pays a steal into
        /// the bag at once, so the spoils' own lists never show it: the card feeds nothing to the 3D spoil tray.
        /// Lane B461: the steals belong to a battle's results (<paramref name="battle"/>): a chest's gear exchange
        /// lists none, though the native side still holds the last battle's.
        /// </summary>
        private void RenderStolen(BattleView view, bool battle)
        {
            _stolenLines.Clear();
            int n = battle ? Math.Min(view.StolenCount, view.Stolen.Length) : 0;
            for (int i = 0; i < n; i++)
            {
                var st = view.Stolen[i];
                int at = -1;
                for (int k = 0; k < _stolenLines.Count && at < 0; k++)
                    if (_stolenLines[k].Actor == st.Actor && _stolenLines[k].Item == st.Item) at = k;
                if (at < 0)
                {
                    _stolenLines.Add(new StolenLine { Actor = st.Actor, Item = st.Item });
                    at = _stolenLines.Count - 1;
                }
                var line = _stolenLines[at];
                if (st.Item != 0) line.Count += st.Count;
                else line.Gil += st.Gil;
                _stolenLines[at] = line;
            }
            // gil after the items, each in the order first stolen (a stable split through the spare list)
            _stolenOrder.Clear();
            for (int i = 0; i < _stolenLines.Count; i++) if (_stolenLines[i].Item != 0) _stolenOrder.Add(_stolenLines[i]);
            for (int i = 0; i < _stolenLines.Count; i++) if (_stolenLines[i].Item == 0) _stolenOrder.Add(_stolenLines[i]);
            (_stolenLines, _stolenOrder) = (_stolenOrder, _stolenLines);
            _stolenTotal = _stolenLines.Count;
            // Lane B536: the Stolen card is not part of the exchange (<see cref="ExchangeCards"/>): while the
            // lists are swapped it hides like gil and items (display here, faded with them in ApplyAnimatedStyles),
            // and it comes back when the page leaves the exchange
            Ui.Show(_stolenBox, _stolenTotal > 0 && ExchangeCards.Shows(_exchange, _stolenBox));
        }

        /// <summary>
        /// Lane B461: the card's rows in a spoils row <paramref name="spoilsH"/> high (read once the spoils' height
        /// is known). The labels change only when a steal, a name, the language or the count of rows does.
        /// </summary>
        private void LayoutStolen(Snapshot s, UiText text, float spoilsH)
        {
            int total = _stolenTotal;
            int shown = StolenRowsThatFit(spoilsH, total);
            _stolenRowsShown = shown;
            long key = shown;
            for (int i = 0; i < total; i++)
            {
                var l = _stolenLines[i];
                key = unchecked(key * 31 + l.Actor);
                key = unchecked(key * 31 + l.Item);
                key = unchecked(key * 31 + l.Count);
                key = unchecked(key * 31 + l.Gil);
            }
            key = unchecked(key * 31 + BattleData.Shared.NamesVersion);
            if (!ReferenceEquals(_stolenLanguage, text.Language)) { _stolenLanguage = text.Language; key ^= 0x5a5a_0000L; }
            if (key == _stolenKey) return;
            _stolenKey = key;
            for (int i = 0; i < _stolenItems.Length; i++)
            {
                bool on = i < shown;
                Ui.Show(_stolenItems[i].Root, on);
                if (!on) continue;
                var line = _stolenLines[i];
                _stolenItems[i].Set(in line, ThiefName(s, text, line.Actor), text);
            }
            Ui.Text(_stolenMore, total > shown ? "+" + (total - shown).ToString(Numbers) + " more" : "");
            Ui.Show(_stolenHeadRow, total > shown);
        }

        /// <summary>
        /// Lane B430: the thief's name by its battle actor (the record keeps the actor), as the battle HUD shows that
        /// battler: the actor's own name, so a renamed character reads right. Kept per actor, apart from the spoils'
        /// per-character names; no allocation once made.
        /// </summary>
        private string ThiefName(Snapshot s, UiText text, int actor)
        {
            if ((uint)actor >= (uint)_thiefNames.Length) return "";
            int version = BattleData.Shared.NamesVersion;
            if (version != _thiefNamesVersion || !ReferenceEquals(text.Language, _thiefLanguage))
            {
                _thiefNamesVersion = version; _thiefLanguage = text.Language;
                Array.Clear(_thiefNames, 0, _thiefNames.Length);
            }
            return _thiefNames[actor] ??= BattleHudView.Name(s, text, actor);
        }

        /// <summary>Lane B430: one line of the STOLEN band: who stole, then the item with its count or the gil.</summary>
        private sealed class StolenRow
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _iconSlot;
            private readonly ItemIconElement _icon;
            private readonly Label _thief, _name, _count;
            private int _id = -1;

            internal StolenRow(VisualElement parent)
            {
                Root = Box(parent, "br-stolen-row");
                // Lane B461: two lines in the card, the item on the first as the items column draws its rows
                var main = Box(Root, "br-stolen-main");
                _iconSlot = Box(main, "br-stolen-icon");
                _icon = new ItemIconElement();
                _iconSlot.Add(_icon);
                _name = Ui.Label(main, "br-stolen-name");
                _count = Ui.Label(main, "br-stolen-count");
                var who = Box(Root, "br-stolen-who");
                Box(who, "br-stolen-mark");
                _thief = Ui.Label(who, "br-stolen-thief");
                Ui.Show(Root, false);
            }

            internal void Set(in StolenLine line, string thief, UiText text)
            {
                Ui.Text(_thief, thief);
                bool item = line.Item != 0;
                _id = item ? line.Item : -1;
                RefreshIcon();
                if (item)
                {
                    Ui.Text(_name, text.Kernel(line.Item));
                    // the count is added up over the battle: past the x series' last string (255) it reads its own number
                    Ui.Text(_count, (uint)line.Count < (uint)Times.Length ? Times[line.Count] : "×" + line.Count.ToString("N0", Numbers));
                }
                else
                {
                    Ui.Text(_name, line.Gil.ToString("N0", Numbers) + " gil");
                    Ui.Text(_count, "");
                }
                Ui.Show(_count, item);
            }

            internal void RefreshIcon()
            {
                int icon = _id >= 0 ? ItemIcons.IconOf(_id) : -1;
                Ui.Show(_iconSlot, icon >= 0);
                _icon.SetIcon(icon);
            }
        }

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

        private void SyncLookClass(bool classic)
        {
            if (classic == _classicLook) return;
            _classicLook = classic;
            _measuredInlineDetailH = InlineDetailEstH;
            _root.EnableInClassList("br-classic", classic);
        }

        private void SyncShortViewport(float rootOuterH)
        {
            bool shortVp = rootOuterH > 1f && rootOuterH < ShortViewportH;
            if (shortVp == _shortViewport) return;
            _shortViewport = shortVp;
            _root.EnableInClassList("br-short", shortVp);
            float padV = shortVp ? 8f : BattleLayout.Margin;
            _root.style.paddingTop = padV;
            _root.style.paddingBottom = padV;
        }

        private string WornOwnerTag(Snapshot s, UiText text, int character, int wornBy)
        {
            string baseName = OwnerName(s, text, character);
            if (string.IsNullOrEmpty(baseName)) baseName = text.Member(s, wornBy);
            if ((uint)character < (uint)_wornOwnerKey.Length)
            {
                if (!ReferenceEquals(baseName, _wornOwnerKey[character]))
                {
                    _wornOwnerKey[character] = baseName;
                    _wornOwnerTag[character] = string.IsNullOrEmpty(baseName) ? "(E)" : baseName + " (E)";
                }
                return _wornOwnerTag[character];
            }
            return string.IsNullOrEmpty(baseName) ? "(E)" : baseName + " (E)";
        }

        private float HeldRowHeight(bool tight) =>
            _heldParts.RowHeight(tight ? ExchangeTightRowH : NormalItemH);

        private float ComputeHeldChromeHeight()
        {
            float colChrome = _heldColumn.layout.height > 1f
                ? _heldColumn.resolvedStyle.paddingTop + _heldColumn.resolvedStyle.paddingBottom
                  + _heldColumn.resolvedStyle.borderTopWidth + _heldColumn.resolvedStyle.borderBottomWidth
                : (_shortViewport ? 13f : 17f);
            float titleH = _heldTitle.layout.height > 1f
                ? _heldTitle.layout.height + _heldTitle.resolvedStyle.marginBottom
                : (_shortViewport ? 22f : 30f);
            float moreH = _shortViewport ? 18f : 24f;
            return colChrome + titleH + 2f * moreH + 2f;
        }

        /// <summary>
        /// Lane B386: how many whole held rows fit inside the exchange column without clipping or overlapping the
        /// ↑/↓ more labels, and whether there is also room for inline detail panels below both lists.
        /// </summary>
        internal static void ComputeHeldFit(float maxSpoilsH, float heldChromeH, float rowH, float detailH,
            int maxRows, out int visibleRows, out bool inlineDetails)
        {
            float avail = Math.Max(0f, maxSpoilsH - heldChromeH);
            float safeRowH = Math.Max(1f, rowH);
            int withDetail = (int)Math.Floor((avail - detailH + 0.5f) / safeRowH);
            if (withDetail >= InlineDetailMinRows)
            {
                inlineDetails = true;
                visibleRows = Math.Clamp(withDetail, 1, maxRows);
                return;
            }
            inlineDetails = false;
            int withoutDetail = (int)Math.Floor((avail + 0.5f) / safeRowH);
            visibleRows = Math.Clamp(withoutDetail, 1, maxRows);
        }

        private float ComputeAvailableSpoilsHeight(bool exchangeCols, bool tight, float fullTargetH) =>
            Math.Max(80f, SpoilsBudget(exchangeCols, tight, fullTargetH));

        /// <summary><see cref="ComputeAvailableSpoilsHeight"/> without its 80 px floor (lane B430's row fit).</summary>
        private float SpoilsBudget(bool exchangeCols, bool tight, float fullTargetH)
        {
            float rootOuterH = _root.layout.height > 1f ? _root.layout.height : 900f;
            float rootPadV = _shortViewport ? 16f : BattleLayout.Margin * 2f;
            float rootContentH = _root.contentRect.height > 1f
                ? _root.contentRect.height
                : Math.Max(80f, rootOuterH - rootPadV);
            float panelChromeV = _panel.layout.height > 1f
                ? _panel.resolvedStyle.paddingTop + _panel.resolvedStyle.paddingBottom
                  + _panel.resolvedStyle.borderTopWidth + _panel.resolvedStyle.borderBottomWidth
                : (_shortViewport ? 20f : 30f);
            float headH = _head.layout.height > 1f
                ? _head.layout.height + (tight ? 0f : 6f)
                : (tight ? 0f : 6f) + 30f;
            float apH = _apSection.layout.height > 1f && !_apHeightLocked
                ? _apSection.layout.height
                : 26f + ComputeApTargetHeight(exchangeCols, _count);
            float spoilsMargin = _shortViewport ? 6f : 10f;
            float fullBlockH = fullTargetH > 1f ? (_shortViewport ? 4f : 8f) + fullTargetH : 0f;
            float hintH = _hintRow.layout.height > 1f
                ? _hintRow.layout.height + _hintRow.resolvedStyle.marginTop
                : (_shortViewport ? 38f : 54f);
            return rootContentH - panelChromeV - headH - apH - spoilsMargin - fullBlockH - hintH - 2f;
        }

        private bool RefreshHeldFit(bool tight, float fullTargetH, bool snap)
        {
            float rootOuterH = _root.layout.height > 1f ? _root.layout.height : 900f;
            if (_lastFitRootH > 1f && Math.Abs(rootOuterH - _lastFitRootH) > 1f)
            {
                _measuredInlineDetailH = InlineDetailEstH;
                _detailReserveWanted = true; // lane B461 review: another size, another tallest detail (a short viewport's rows)
            }
            SyncShortViewport(rootOuterH);
            float heldRowH = HeldRowHeight(tight);
            SetAnim(ref _heldRowHeightAnim, heldRowH, snap || !Shown(_heldColumn));
            float maxSpoils = ComputeAvailableSpoilsHeight(true, tight, fullTargetH);
            float chromeH = ComputeHeldChromeHeight();
            if (!float.IsNaN(_detailReserveH))
                _measuredInlineDetailH = Math.Max(_measuredInlineDetailH, _detailReserveH + DetailMargin);
            float detailH = _measuredInlineDetailH;

            int prevRows = _heldVisibleRows;
            bool prevInline = _inlineDetails;
            ComputeHeldFit(maxSpoils, chromeH, heldRowH, detailH, HeldRows, out int visRows, out bool inline);
            _heldVisibleRows = visRows;
            _inlineDetails = inline;
            _lastFitRootH = rootOuterH;
            _lastFitHeldRowH = heldRowH;
            _lastFitFullH = fullTargetH;
            _lastFitTight = tight;

            float boxH = visRows * heldRowH;
            if (Math.Abs(boxH - _appliedHeldBoxH) > 0.01f)
            {
                _appliedHeldBoxH = boxH;
                _heldBox.style.height = boxH;
                _heldListRow.style.height = boxH;
            }
            return visRows != prevRows || inline != prevInline;
        }

        private void RefreshHeldFitAndLayout(bool snap, float fullTargetH)
        {
            if (!_exchange) return;
            bool changed = RefreshHeldFit(_count > 4, fullTargetH, snap);
            if (changed) RefreshHeldListIfReady();
        }

        private void RefreshHeldListIfReady()
        {
            if (!_exchange || _lastSnapshot == null || _lastText == null || _lastEnd == null || _lastView == null) return;
            // lane B461: while the whole list is out for its reading it stays out; the window would take its rows in
            // before they were laid out and read
            if (_heldMeasuring) { PresentHeldAll(_lastSnapshot, _lastText, _lastView, _lastScope); return; }
            int total = _lastView.GearCount;
            int gameAbs = total > 0 ? Math.Clamp(_top + Math.Max(0, _lastEnd.Cursor), 0, total - 1) : -1;
            PresentHeldWindow(_lastSnapshot, _lastText, _lastEnd, _lastView, _lastScope, gameAbs, pinCursor: false);
            SyncDetails();
        }

        private void PresentHeldWindow(Snapshot s, UiText text, BattleEnd e, BattleView view, int scope, int gameAbs, bool pinCursor)
        {
            int total = view.GearCount;
            int visRows = Math.Max(1, _heldVisibleRows);
            var win = FieldMenu.ListWindow.Compute(total, 1, visRows, _heldViewTop, gameAbs, pinCursor);
            _heldViewTop = win.FirstLine;

            _heldNames.Clear();
            _heldOwners.Clear();
            _heldWornBy.Clear();
            _heldIds.Clear();
            _heldEnabled.Clear();
            for (int i = 0; i < win.ItemCount && _heldViewTop + i < total; i++) AddHeldRow(s, text, view, _heldViewTop + i);
            _lastHeldCount = _heldNames.Count;
            int visCursor = (_side == 0 || _picked) && gameAbs >= _heldViewTop && gameAbs < _heldViewTop + _heldNames.Count
                ? gameAbs - _heldViewTop : -1;
            _heldCursorVis = visCursor;
            _held.Present(_heldNames, visCursor, scope, _heldEnabled, _heldActive ? _onHeldRowClick : _otherSide, _heldOwners, null);
            ShowHeldParts();

            bool held = _heldNames.Count > 0;
            int above = held ? win.AboveLines : 0;
            int below = held ? win.BelowLines : 0;
            // hidden, they keep their height: the rows do not jump when the list reaches its end
            Visible(_above, above > 0);
            Visible(_below, below > 0);
            if (above != _aboveKey) { _aboveKey = above; _above.text = "↑  " + above.ToString(Numbers) + " more"; }
            if (below != _belowKey) { _belowKey = below; _below.text = "↓  " + below.ToString(Numbers) + " more"; }
            _heldScrollBar.Apply(in win);
        }

        /// <summary>One held record's row: its name, owner, id, and whether the game lets it go.</summary>
        private void AddHeldRow(Snapshot s, UiText text, BattleView view, int index)
        {
            var g = view.Gear[index];
            if (!g.InUse)
            {
                _heldNames.Add("Empty slot");
                _heldOwners.Add("");
                _heldWornBy.Add("");
                _heldIds.Add(0);
                _heldEnabled.Add(true);
                return;
            }
            _named.NameId = (ushort)g.NameRecord;
            _named.Character = (byte)g.Character;
            _named.Kana = view.GearKana;
            _heldNames.Add(text.Gear(_named));
            _heldOwners.Add(g.Worn ? WornOwnerTag(s, text, g.Character, g.WornBy) : OwnerName(s, text, g.Character));
            _heldWornBy.Add(g.Worn ? text.Member(s, g.WornBy) : "");
            _heldIds.Add((ushort)g.Id);
            // the game refuses to swap out what somebody wears
            _heldEnabled.Add(!g.Worn);
        }

        /// <summary>
        /// Lane B461: the whole held list for one reading: every record a row (the box shows the first and clips the
        /// rest), so <see cref="GearRowParts.RefreshLayout"/> can tell whether any row of the list runs on two lines
        /// before the list is given its height. The next Tick reads it and presents the window again.
        /// </summary>
        private void PresentHeldAll(Snapshot s, UiText text, BattleView view, int scope)
        {
            _heldNames.Clear();
            _heldOwners.Clear();
            _heldWornBy.Clear();
            _heldIds.Clear();
            _heldEnabled.Clear();
            int total = view.GearCount;
            for (int i = 0; i < total; i++) AddHeldRow(s, text, view, i);
            _held.Present(_heldNames, -1, scope, _heldEnabled, _otherSide, _heldOwners, null);
            ShowHeldParts();
        }

        /// <summary>For the checks: the row whose floating card shows (-1 none), and its lines.</summary>
        internal int CardRow => _card.IsShown ? _cardRow : -1;
        internal string CardText => _card.SummaryText;
        internal int GearRecordCount => _gearRecordCount;
        /// <summary>Lane B449, for the checks: the gear-won rows on the page, and the mark row <paramref name="row"/> shows.</summary>
        internal int WonGearRowCount => _gearMarks.Count;
        internal EquipmentMark WonGearMarkAt(int row) => (uint)row < (uint)_gearMarks.Count ? _gearMarks[row] : EquipmentMark.None;
        internal ushort WonGearRowId(int row) => (uint)row < (uint)_gearIds.Count ? _gearIds[row] : (ushort)0;
        internal string WonGearRowName(int row) => (uint)row < (uint)_gearNames.Count ? _gearNames[row] : "";

        /// <summary>Lane B536, for the skip's log line: the name of the won record <paramref name="index"/> ("" before the spoils page has named it).</summary>
        private string WonGearName(int index, WonGearCard.Record record)
        {
            for (int row = 0; row < _gearIds.Count; row++)
            {
                if (_gearIds[row] == record.Id)
                {
                    string name = WonGearRowName(row);
                    if (name.Length > 0) return name;
                }
            }
            _ = index;
            return "";
        }
        internal int HeldRecordCount => _heldRecordCount;
        /// <summary>For the checks: as if the pointer were over gear row <paramref name="row"/> (-1 off).</summary>
        internal void HoverGearRowForTest(int row) { _hoverRow = row; SyncDetails(); }
        /// <summary>Lane B386, for the checks: as if the pointer were over visible held row <paramref name="row"/> (-1 off).</summary>
        internal void HoverHeldRowForTest(int row) { _heldHoverRow = row; SyncDetails(); }
        internal string GearOwnerText(int row) => _gear.RowCount(row);
        /// <summary>Lane B360, for the checks: gear row <paramref name="row"/>'s slot dots and sell value as shown ("" none).</summary>
        internal string GearDotsText(int row) => (uint)row < (uint)_gearDots.Count ? _gearDots[row] : "";
        internal string GearValueText(int row) => (uint)row < (uint)_gearValues.Count ? _gearValues[row] : "";
        /// <summary>For the checks: whether gear row <paramref name="row"/> runs on two lines, and its card's price line.</summary>
        internal bool GearRowTwoLine(int row) => _gearParts.IsTwoLine(row);
        internal string CardSellText => _card.SellText;
        /// <summary>Lane B386, for the checks: held row facts, inline detail panels, and visual scroll window.</summary>
        internal string HeldOwnerText(int row) => _held.RowCount(row);
        internal string HeldDotsText(int row) => (uint)row < (uint)_heldDots.Count ? _heldDots[row] : "";
        internal string HeldValueText(int row) => (uint)row < (uint)_heldValues.Count ? _heldValues[row] : "";
        internal bool HeldRowTwoLine(int row) => _heldParts.IsTwoLine(row);
        internal bool HeldDetailShown => _heldDetail.IsShown;
        internal string HeldDetailText => _heldDetail.SummaryText;
        internal string HeldDetailSellText => _heldDetail.SellText;
        internal bool WonDetailShown => _wonDetail.IsShown;
        internal string WonDetailText => _wonDetail.SummaryText;
        internal string WonDetailSellText => _wonDetail.SellText;
        internal int HeldViewTop => _heldViewTop;
        internal int HeldVisibleRows => _heldVisibleRows;
        internal bool InlineDetailsShown => _inlineDetails;
        internal bool ClassicLookActive => _classicLook;
        internal void SeekHeldTopForTest(int firstLine) => SeekHeldTop(firstLine);

        /// <summary>
        /// Lane B182 / B386: synchronizes the floating hover card (normal spoils and short-viewport exchange fallback)
        /// and the inline held/won detail panels (gear exchange). Rebuilds text only when the shown record changes.
        /// </summary>
        private void SyncDetails()
        {
            string lang = _lastText?.Language;
            if (!_exchange)
            {
                _heldDetail.Hide();
                _wonDetail.Hide();
                SyncDetailSlots();
                int row = _hoverRow >= 0 && _hoverRow < _gearIds.Count ? _hoverRow : -1;
                int index = row >= 0 ? WonGearCard.Find(_gearRecords, _gearRecordCount, _gearIds[row]) : -1;
                if (index < 0) { _card.Hide(); _cardRow = -1; return; }
                var r = WonGearCard.Read(_gearRecords, index);
                _cardRow = row;
                _card.Show(in r, _gearNames[row], _gearOwners[row], null, lang, _abilityName, _cardLines);
                PositionFloatingCard(_gear.RowBound(row), _gearColumn.worldBound, preferLeft: true);
                return;
            }

            bool hasHeld = ResolveHeldDetail(out var heldRec, out string heldName, out string heldOwner, out string heldWorn, out int heldVisRow);
            bool hasWon = ResolveWonDetail(out var wonRec, out string wonName, out string wonOwner, out int wonRow);

            if (_inlineDetails)
            {
                _card.Hide();
                _cardRow = -1;
                if (hasHeld) _heldDetail.Show(in heldRec, heldName, heldOwner, heldWorn, lang, _abilityName, _cardLines);
                else _heldDetail.Hide();
                if (hasWon) _wonDetail.Show(in wonRec, wonName, wonOwner, null, lang, _abilityName, _cardLines);
                else _wonDetail.Hide();
                SyncDetailSlots();
                return;
            }

            // Extreme short viewport (e.g. UI scale 162%-200%): hide inline detail boxes so the held list gets full
            // height for whole rows, and show the single floating card for the hovered (or active-side cursor) piece.
            _heldDetail.Hide();
            _wonDetail.Hide();
            SyncDetailSlots();
            bool preferHeld = _heldHoverRow >= 0 ? hasHeld
                : _hoverRow >= 0 ? !hasWon && hasHeld
                : _heldActive ? hasHeld : !hasWon && hasHeld;
            if (preferHeld && hasHeld)
            {
                _cardRow = -1;
                _card.Show(in heldRec, heldName, heldOwner, heldWorn, lang, _abilityName, _cardLines);
                var rowBox = heldVisRow >= 0 ? _held.RowBound(heldVisRow) : _heldBox.worldBound;
                PositionFloatingCard(rowBox, _heldColumn.worldBound, preferLeft: false);
            }
            else if (hasWon)
            {
                _cardRow = wonRow;
                _card.Show(in wonRec, wonName, wonOwner, null, lang, _abilityName, _cardLines);
                PositionFloatingCard(_gear.RowBound(wonRow), _gearColumn.worldBound, preferLeft: true);
            }
            else
            {
                _card.Hide();
                _cardRow = -1;
            }
        }

        private bool ResolveHeldDetail(out WonGearCard.Record rec, out string name, out string owner, out string wornBy, out int visRow)
        {
            rec = default; name = ""; owner = ""; wornBy = ""; visRow = -1;
            if (_heldRecordCount <= 0) return false;
            int row = _heldHoverRow >= 0 && _heldHoverRow < _heldIds.Count ? _heldHoverRow
                : _heldCursorVis >= 0 && _heldCursorVis < _heldIds.Count ? _heldCursorVis : -1;
            if (row >= 0)
            {
                ushort id = _heldIds[row];
                int idx = id != 0 ? WonGearCard.Find(_heldRecords, _heldRecordCount, id) : -1;
                if (idx >= 0)
                {
                    rec = WonGearCard.Read(_heldRecords, idx);
                    name = _heldNames[row];
                    owner = _heldOwners[row];
                    wornBy = _heldWornBy[row];
                    visRow = row;
                    return true;
                }
            }
            // If the game's held cursor was scrolled out of the visual window and nothing is hovered, still detail it.
            if (_lastView != null && _lastText != null && _lastSnapshot != null
                && _lastGameHeldAbs >= 0 && _lastGameHeldAbs < _lastView.GearCount)
            {
                var g = _lastView.Gear[_lastGameHeldAbs];
                if (g.InUse)
                {
                    int idx = WonGearCard.Find(_heldRecords, _heldRecordCount, (ushort)g.Id);
                    if (idx >= 0)
                    {
                        rec = WonGearCard.Read(_heldRecords, idx);
                        _named.NameId = (ushort)g.NameRecord;
                        _named.Character = (byte)g.Character;
                        _named.Kana = _lastView.GearKana;
                        name = _lastText.Gear(_named);
                        owner = OwnerName(_lastSnapshot, _lastText, g.Character);
                        wornBy = g.Worn ? _lastText.Member(_lastSnapshot, g.WornBy) : "";
                        return true;
                    }
                }
            }
            if (_heldIds.Count > 0 && _heldIds[0] != 0)
            {
                int idx = WonGearCard.Find(_heldRecords, _heldRecordCount, _heldIds[0]);
                if (idx >= 0)
                {
                    rec = WonGearCard.Read(_heldRecords, idx);
                    name = _heldNames[0];
                    owner = _heldOwners[0];
                    wornBy = _heldWornBy[0];
                    visRow = 0;
                    return true;
                }
            }
            return false;
        }

        private bool ResolveWonDetail(out WonGearCard.Record rec, out string name, out string owner, out int row)
        {
            rec = default; name = ""; owner = ""; row = -1;
            if (_gearRecordCount <= 0 || _gearIds.Count <= 0) return false;
            int r = _hoverRow >= 0 && _hoverRow < _gearIds.Count ? _hoverRow
                : _wonCursorRow >= 0 && _wonCursorRow < _gearIds.Count ? _wonCursorRow : 0;
            int idx = WonGearCard.Find(_gearRecords, _gearRecordCount, _gearIds[r]);
            if (idx < 0) return false;
            rec = WonGearCard.Read(_gearRecords, idx);
            name = _gearNames[r];
            owner = _gearOwners[r];
            row = r;
            return true;
        }

        private void PositionFloatingCard(Rect rowBox, Rect col, bool preferLeft)
        {
            float w = _card.Root.layout.width > 1f ? _card.Root.layout.width : 300f;
            float h = _card.Root.layout.height > 1f ? _card.Root.layout.height : 160f;
            var screen = _root.worldBound;
            float x = preferLeft ? col.xMin - w - 10f : col.xMax + 10f;
            if (preferLeft && x < screen.xMin + 4f) x = col.xMax + 10f;
            else if (!preferLeft && x + w > screen.xMax - 4f) x = col.xMin - w - 10f;
            x = Mathf.Clamp(x, screen.xMin + 4f, Mathf.Max(screen.xMin + 4f, screen.xMax - w - 4f));
            float y = Mathf.Clamp(rowBox.yMin, screen.yMin + 4f, Mathf.Max(screen.yMin + 4f, screen.yMax - h - 4f));
            var local = _root.WorldToLocal(new Vector2(x, y));
            if (Math.Abs(_card.Root.style.left.value.value - local.x) > 0.5f) _card.Root.style.left = local.x;
            if (Math.Abs(_card.Root.style.top.value.value - local.y) > 0.5f) _card.Root.style.top = local.y;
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

        /// <summary>Lane B386: staged held-gear records for tests and staged screenshots.</summary>
        private int ReadStagedHeldGear()
        {
            byte[] staged = StagedHeldGearRecords;
            if (staged == null || staged.Length < WonGearCard.RecordBytes) return 0;
            int count = Math.Min(staged.Length, _heldRecords.Length) / WonGearCard.RecordBytes;
            Array.Clear(_heldRecords, 0, _heldRecords.Length);
            Array.Copy(staged, _heldRecords, count * WonGearCard.RecordBytes);
            return count;
        }

        /// <summary>
        /// Lane B360: each gear row's slot dots and sell value from its record, both kept from the update before unless
        /// the record changed (the rows' text is only written on a change, as the rest of this screen).
        /// </summary>
        private void ShowGearParts()
        {
            // lane B449: the gear won shows its own mark, or for sale when the auto-sale setting will mark it as it
            // arrives (gear not yet in the inventory has no slot to be marked on): the glyph is there on the first frame.
            var marks = EquipmentMarksStore.Current;
            bool auto = UserSettings.Current.AutoMarkGear;
            _gearMarks.Clear();
            for (int row = 0; row < _gearNames.Count; row++)
            {
                ushort id = row < _gearIds.Count ? _gearIds[row] : (ushort)0;
                _gearMarks.Add(WonGearMark(marks, auto, _gearRecords, _gearRecordCount, id));
            }
            SyncRowParts(_gearNames.Count, _gearIds, _gearRecords, _gearRecordCount,
                _gearDots, _gearValues, _dotsShown, _valuesShown, _partsValid, _partsRecord, _gearParts, _gearMarks);
        }

        /// <summary>
        /// Lane B449: the mark a row of the gear won shows (the staged records and the live ones alike): the piece's
        /// own mark, or for sale while the auto-sale setting is on and the remembered list will mark the piece as it
        /// arrives. Gear not yet in the inventory has a <c>0x7000 + i</c> id, which is no slot and carries no mark,
        /// so its row would show nothing until it arrived.
        /// </summary>
        internal static EquipmentMark WonGearMark(EquipmentMarksStore marks, bool autoMark, byte[] records, int recordCount, ushort id)
        {
            int index = id != 0 ? WonGearCard.Find(records, recordCount, id) : -1;
            if (index < 0) return EquipmentMark.None;
            var r = WonGearCard.Read(records, index);
            var gear = GearIdentity.FromWonGear(in r);
            if (gear.Valid) return marks.GetMark(in gear);
            return autoMark && marks.IsRemembered(GearIdentity.FingerprintOfWonGear(in r)) ? EquipmentMark.ForSale : EquipmentMark.None;
        }

        /// <summary>Lane B386 / B391: slot dots, sell value, and equipment mark for the held equipment rows.</summary>
        private void ShowHeldParts()
        {
            var marks = EquipmentMarksStore.Current;
            marks.ReconcileHeldGear(_heldRecords, _heldRecordCount);
            _heldMarks.Clear();
            for (int row = 0; row < _heldNames.Count; row++)
            {
                ushort id = row < _heldIds.Count ? _heldIds[row] : (ushort)0;
                int index = id != 0 ? WonGearCard.Find(_heldRecords, _heldRecordCount, id) : -1;
                if (index >= 0)
                {
                    var r = WonGearCard.Read(_heldRecords, index);
                    _heldMarks.Add(marks.GetMark(GearIdentity.FromWonGear(in r)));
                }
                else
                {
                    _heldMarks.Add(EquipmentMark.None);
                }
            }
            SyncRowParts(_heldNames.Count, _heldIds, _heldRecords, _heldRecordCount,
                _heldDots, _heldValues, _heldDotsShown, _heldValuesShown, _heldPartsValid, _heldPartsRecord, _heldParts, _heldMarks);
        }

        private static void SyncRowParts(
            int rows,
            List<ushort> ids,
            byte[] records,
            int recordCount,
            List<string> dotsOut,
            List<string> valuesOut,
            List<string> dotsShown,
            List<string> valuesShown,
            List<bool> valid,
            List<WonGearCard.Record> cached,
            GearRowParts parts,
            IReadOnlyList<EquipmentMark> marks = null)
        {
            while (dotsShown.Count < rows)
            {
                dotsShown.Add("");
                valuesShown.Add("");
                valid.Add(false);
                cached.Add(default);
            }
            dotsOut.Clear();
            valuesOut.Clear();
            for (int row = 0; row < rows; row++)
            {
                ushort id = row < ids.Count ? ids[row] : (ushort)0;
                int index = id != 0 ? WonGearCard.Find(records, recordCount, id) : -1;
                var r = index >= 0 ? WonGearCard.Read(records, index) : default;
                var shown = cached[row];
                bool same = (index >= 0) == valid[row] && (index < 0 || WonGearCard.Same(in r, in shown));
                if (!same)
                {
                    valid[row] = index >= 0;
                    cached[row] = r;
                    dotsShown[row] = index >= 0 ? WonGearCard.SlotDots(in r) : "";
                    valuesShown[row] = index >= 0 ? SellValue.RowText(in r) : "";
                }
                dotsOut.Add(dotsShown[row]);
                valuesOut.Add(valuesShown[row]);
            }
            parts.Sync(dotsOut, valuesOut, marks);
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
            bool wonDetailActive = _exchange && _inlineDetails && _wonDetail.IsShown;
            int hash = HashCode.Combine(active, _spoilModels.Count, _count, _exchange, _lastGearCount, gearFull,
                (int)Math.Round(rootW), (int)Math.Round(rootH));
            hash = HashCode.Combine(hash, wonDetailActive);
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
            float spoilsH = ComputeAvailableSpoilsHeight(_exchange, tight, gearFull ? (fullTargetH > 1f ? fullTargetH : 34f) : 0f);
            float colInnerH = spoilsH - (_shortViewport ? 13f : 17f);
            float titleH = WonTitleBlockHeight;
            float gearRowH = GearRowHeight(_exchange, tight);
            float wonDetailH = wonDetailActive ? DetailBlockH(_wonDetail) : 0f;
            float textRowsBottom = titleH + (_exchange ? (_shortViewport ? 18f : ExchangeGearTop) : 0f)
                + _lastGearCount * gearRowH + wonDetailH;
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
        /// Lane B386: next tap to walk the game's held-gear cursor from <paramref name="current"/> to
        /// <paramref name="target"/> (uses L2/R2 6-row jumps supported by <c>tk_btl_end_ctrl</c> when faster,
        /// otherwise Up/Down; returns Confirm when on target).
        /// </summary>
        internal static int ExchangeHeldStep(int current, int target, int total, int top)
        {
            if (total <= 0 || (uint)current >= (uint)total || (uint)target >= (uint)total) return 0;
            if (current == target) return ConfirmKey;
            return EquipmentDriver.ListStep(current, target, total, top, HeldRows);
        }

        /// <summary>
        /// Walks the game's held-gear cursor to a row the player clicked (only on explicit clicks; wheel and scrollbar
        /// browsing never send game taps). Uses L2/R2 6-row jumps and Up/Down, paced to the game's idle states (0x20, 0x25).
        /// The walk is one move of the player's: its first tap keeps the game's cursor sound, the rest are fed quiet
        /// (lane B476).
        /// </summary>
        private void PumpHeldWalk(Snapshot s, uint state, BattleEnd e, int total)
        {
            if (PlayerActedThisFrame())
            {
                _heldWalkTarget = -1;
                ClearHeldWalkTaps();
                _gear.ClearIntent();
                return;
            }
            if (_heldWalkTarget < 0) return;
            if (!_exchange || total <= 0 || !_heldActive || (_picked && _side == 0) || _heldWalkTries > 240)
            {
                _heldWalkTarget = -1;
                ClearHeldWalkTaps();
                return;
            }
            if ((state != 0x20 && state != 0x25) || unchecked(s.Update - _heldWalkSent) < 5) return;
            if ((TapOverride == null && TapQuietOverride == null && GameHost.Instance == null) || Ui.Instance is { Pause: { Blocking: true } }) return;
            int current = Math.Clamp(_top + Math.Max(0, e.Cursor), 0, total - 1);
            _heldWalk.Observe(current); // lane B476
            int dist = Math.Abs(_heldWalkTarget - current);
            if (_heldWalkLastDist >= 0 && dist >= _heldWalkLastDist)
            {
                if (++_heldWalkStalls >= 6) { _heldWalkTarget = -1; ClearHeldWalkTaps(); return; }
            }
            else _heldWalkStalls = 0;
            _heldWalkLastDist = dist;

            int tap = ExchangeHeldStep(current, _heldWalkTarget, total, _top);
            if (tap == 0) { _heldWalkTarget = -1; return; }
            // Lane B476: L2 and R2 move the game's cursor too, so for the rule they are the walk's taps like Up and Down.
            bool moves = CursorWalk.MovesCursor(tap) || tap == L2Key || tap == R2Key;
            if (SendTap(tap, _heldWalk.Quiet(moves)))
            {
                _sentWalkTap = true;
                _heldWalkSent = s.Update;
                _heldWalkTries++;
                if (tap == ConfirmKey) _heldWalkTarget = -1;
            }
        }

        private bool PlayerActedThisFrame()
        {
            if (PlayerActedOverride != null) return PlayerActedOverride();
            if (EquipmentPage.PlayerActedThisFrame()) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && kb.nKey.wasPressedThisFrame) return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.selectButton.wasPressedThisFrame || Math.Abs(pad.leftStick.x.ReadValue()) > 0.55f)) return true;
            return false;
        }

        private bool SendTap(int scan) => SendTap(scan, quiet: false);

        /// <summary>
        /// Lane B476: <paramref name="quiet"/> is an extra tap of the walk to a clicked held row
        /// (<see cref="PumpHeldWalk"/>): the game's cursor sound is not started for it. False when nothing was queued.
        /// </summary>
        private bool SendTap(int scan, bool quiet)
        {
            if (TapQuietOverride != null) return TapQuietOverride(scan, quiet);
            if (TapOverride != null) return TapOverride(scan);
            return GameHost.Instance is { } host && host.TapUpdatesIfIdle(scan, 2, quiet);
        }

        private void ClearHeldWalkTaps()
        {
            if (!_sentWalkTap) return;
            _sentWalkTap = false;
            if (ClearTapOverride != null)
            {
                ClearTapOverride(UpKey); ClearTapOverride(DownKey);
                ClearTapOverride(L2Key); ClearTapOverride(R2Key);
                ClearTapOverride(LeftKey); ClearTapOverride(ConfirmKey);
                return;
            }
            if (GameHost.Instance is not { } host) return;
            host.ClearTap(UpKey); host.ClearTap(DownKey);
            host.ClearTap(L2Key); host.ClearTap(R2Key);
            host.ClearTap(LeftKey); host.ClearTap(ConfirmKey);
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
            SyncLookClass(classic);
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
            _autoSkipInput.Release();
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

        /// <summary>
        /// Lane B461 review, B492, B504: this frame's line in the ring (<see cref="LoggedFrame"/>): the panel's
        /// height, the content's fade (the text and rows; the glass itself is not faded), the held column's opacity,
        /// the cross-fade's phase (0 no exchange; 1 it starts, the old columns go; 2 the panel settles; 3 the held
        /// column comes; 4 it stands) and whether something still changes the panel's height. Called only while
        /// <see cref="LogFrames"/> is on: until lane B492 its stores were every battle's, for one live check.
        /// </summary>
        private void LogFrame()
        {
            int logAt = (_frameIndex & (FrameLog - 1)) * 5;
            _frameLog[logAt] = _panel.layout.height;
            _frameLog[logAt + 1] = DrawnOpacity(_head);
            _frameLog[logAt + 2] = _heldColumn.resolvedStyle.display == DisplayStyle.None ? 0f : _heldColumn.resolvedStyle.opacity;
            _frameLog[logAt + 3] = !_exchange ? 0f : _exchangePhase == 2 ? 2f : _exchangePhase == 3 ? 3f
                : _exchangePhase == 0 && !_exchangeStartPending ? 4f : 1f;
            _frameLog[logAt + 4] = PanelHeightMoving ? 1f : 0f;
            _frameIndex++;
        }

        private void TickOpen(float dt)
        {
            if (_exchange && PlayerActedThisFrame())
            {
                _heldWalkTarget = -1;
                ClearHeldWalkTaps();
                _gear.ClearIntent();
            }
            // Real-time dt clamped so a frame-rate drop never leaps across an animation curve.
            float rawDt = Mathf.Clamp(dt, 0f, 0.1f);
            float stepDt = ResultsSizeAnimator.ClampDt(dt);

            // Snapshot the active curve bound BEFORE stepping so a frame on which an animator finishes still reports
            // the legitimate curve step it took on this frame (with zero EndOfFrame dt skew).
            _lastFrameAnimating = AnyAnimatorActive;
            // Lane B492 (B461's follow-up 7): the ring is written only while a check reads it (LogFrames), so every
            // other battle's results pay one predicted branch here and no stores
            if (LogFrames) LogFrame();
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
                // Lane B504: the content fades in from the panel's first frame; the panel's glass and the gradient
                // (or backdrop) behind it never wait, and the glass is never clearer than the text it holds.
                ApplyContentOpacity(e);
                _panel.style.translate = new StyleTranslate(new Translate(new Length(0f), new Length(16f * (1f - e))));
            }

            // Refine _full banner target height once UI Toolkit measures its unconstrained wrapped text height.
            // Guard >= 20px so a pre-text empty-label measurement never crushes the banner.
            if (_fullOpacityAnim.Target > 0.5f && _full.layout.height >= FullMeasuredMinH)
            {
                float measuredFull = _full.layout.height;
                if (Math.Abs(measuredFull - _fullHeightAnim.Target) > 1.0f)
                {
                    _fullHeightAnim.SetTarget(measuredFull);
                    _lastTrayKey = int.MinValue;
                    RefreshHeldFitAndLayout(false, measuredFull);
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
            if (_exchange)
            {
                // the first reading of the rows (lane B461's reading of the whole list included) snaps: the panel is
                // still fading in
                bool heldSnap = !_heldParts.LaidOut || _exchangeStartPending;
                // Lane B461: one reading of every row of the held list (PresentHeldAll) fixes its height for this open:
                // a row that runs on two lines anywhere in the list makes every row two-line, so the list, its column and
                // the panel keep one height while it scrolls (the owner, 2026-12-16: the page "can change size")
                if (_heldMeasuring)
                {
                    // read once every row has been laid out whole: a row shown again this frame has no layout yet
                    // Lane B461 review: a staged column is wider than it will be: the rows are read at their final room
                    _heldParts.RefreshLayout(_exchangeStartPending ? HeldRowWidthAtFinalColumn() : float.NaN);
                    float measuredW = _heldColumn.layout.width;
                    if (_heldParts.ReadLast && _heldParts.ReadRows >= _heldParts.Rows && measuredW > 0f)
                    {
                        _heldMeasuring = false;
                        _heldTwoLine = _heldParts.AnyTwoLine;
                        _heldParts.ForceLines = _heldTwoLine;
                        // the column's width the rows were read at
                        _heldHave = _exchangeStartPending ? FinalColumnWidth() - 0.5f : measuredW;
                        _heldStill = 0;
                        RefreshHeldListIfReady();
                    }
                }
                else if (_heldColumn.layout.width > 0f && _heldParts.ForceLines.HasValue)
                {
                    // The reading holds while the column is as wide as it was read at, or wider. One-line rows do not
                    // fit a narrower column (the exchange's columns change width as the screen opens; a window is
                    // resized): there the rows take their own lines again until the column's width has stood still
                    // for three frames, and the list is read once more.
                    float heldWidth = _heldColumn.layout.width;
                    if (_heldParts.ForceLines == false && heldWidth < _heldHave - 0.5f) _heldParts.ForceLines = null;
                    if (!_heldParts.ForceLines.HasValue)
                    {
                        _heldStill = Math.Abs(heldWidth - _heldWidthSeen) <= 0.5f ? _heldStill + 1 : 0;
                        if (_heldStill >= 2) _heldMeasureWanted = true;
                    }
                    _heldWidthSeen = heldWidth;
                }
                // Lane B461 review: staged, the column lies over the left pane, which keeps its height for it
                if (_heldStaged)
                {
                    float stagedH = _heldColumn.layout.height;
                    if (stagedH > 1f && Math.Abs(stagedH - _appliedStagedMinH) > 0.01f)
                    {
                        _appliedStagedMinH = stagedH;
                        _leftPane.style.minHeight = stagedH;
                    }
                }
                float fullH = _lastGearFull ? _fullHeightAnim.Target : 0f;
                // Lane B461 review: the exchange's layout is final once its list is read and its tallest detail measured:
                // the cross-fade starts there, the held box at its height
                if (!_heldMeasuring && DetailReserveReady(fullH) && _exchangeStartPending) BeginExchangeTransition();
                bool heldPartsChanged = _heldParts.RefreshLayout();
                float curRootH = _root.layout.height > 1f ? _root.layout.height : 900f;
                float curFullH = _lastGearFull ? _fullHeightAnim.Target : 0f;
                float curHeldRowH = HeldRowHeight(_count > 4);
                if (heldPartsChanged
                    || Math.Abs(curRootH - _lastFitRootH) > 0.5f
                    || Math.Abs(curHeldRowH - _lastFitHeldRowH) > 0.5f
                    || Math.Abs(curFullH - _lastFitFullH) > 0.5f
                    || (_count > 4) != _lastFitTight)
                {
                    bool fitChanged = RefreshHeldFit(_count > 4, curFullH, heldSnap || _appearAnim.Value < 0.05f);
                    if (fitChanged) RefreshHeldListIfReady();
                    if (heldPartsChanged || fitChanged)
                    {
                        _lastTrayKey = int.MinValue;
                        ApplySpoilModelsLayout(heldSnap, _lastGearFull, curFullH);
                        if (_spoilsHeightLocked)
                        {
                            float tgtSpoilsH = ComputeSpoilsTargetHeight(_lastExchangeForAnim, _count > 4, _lastItemCount,
                                _lastGearCount, _lastHeldCount, _countedOpacityAnim.Target > 0.5f, curFullH);
                            _spoilsHeightAnim.SetTarget(tgtSpoilsH);
                        }
                        layoutChanged = true;
                    }
                }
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
            // Lane B461 review: the cross-fade into the exchange waits at its half until the panel stands still
            layoutChanged |= StepExchangeTransition(stepDt);

            if (layoutChanged) ApplyAnimatedStyles();

            // Lane B182: the counts move at their own speed every frame (CountFollow); rows also step smooth join/leave.
            double motion = 0; bool behind = false;
            for (int i = 0; i < _rows.Length; i++)
                if (_rows[i].IsShown) _rows[i].Tick(rawDt, stepDt, ref motion, ref behind);
            for (int i = 0; i < _items.Length; i++)
                if (_items[i].IsShown) _items[i].Tick(stepDt);
            _gil.Tick(rawDt, ref motion, ref behind);
            LastMotion = motion; LastBehind = behind;

            SyncDetails();
            bool wantModels = SpoilsModelRules.Active() && !SpoilsModelStage.SuppressRender;
            if (wantModels != _modelsEnabledLast)
            {
                _lastTrayKey = int.MinValue;
                ApplySpoilModelsLayout(false, _fullOpacityAnim.Target > 0.5f, _fullHeightAnim.Target);
            }
            if ((_itemCountShown > 0 || _stolenRowsShown > 0) && _itemIconAtlasVersion != ItemIcons.AtlasVersion)
            {
                _itemIconAtlasVersion = ItemIcons.AtlasVersion;
                for (int i = 0; i < _itemCountShown; i++) _items[i].RefreshIcon(SurveyItemOption);
                for (int i = 0; i < _stolenRowsShown; i++) _stolenItems[i].RefreshIcon();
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
            // Lane B461 review: until the cross-fade's half the exchange stages its held column out of the row, unseen (the
            // Tick reads its list there, to its final height); it takes its place in the row when the old columns are gone
            bool staged = _exchange && exLayout < 0.5f && (_heldStaged || _lastHeldForAnim);
            if (Math.Abs(exLayout - _appliedExchange) > 0.0005f || staged != _heldStaged)
            {
                _appliedExchange = exLayout;
                StageHeldColumn(staged);
                _leftPane.style.flexGrow = 2f - exLayout;
                float fadeOut = Math.Clamp(exLayout * 2f, 0f, 1f);
                // Lane B536: every spoils card the exchange does not use (<see cref="ExchangeCards"/>) goes out with
                // gil and items: the Stolen card, a child of the spoils row, fades and slides with _normalCols, then
                // hides; the swap itself stays animated, never a display snap
                // B536 review: the fade rides the exchange column animation, so it must not re-show the card at
                // opacity 1 when _exchange is up but no exchange columns were ever started (no held rows read):
                // there is no cross-fade to ride, and the card hides with the other non-exchange cards, as
                // RenderStolen already decided
                bool stolenShows = _stolenTotal > 0 && !(_exchange && !_lastExchangeForAnim);
                // an int key, not a string: formatting one here would allocate on every applied frame
                int stolenKey = stolenShows ? _stolenTotal * 1001 + (int)(fadeOut * 1000f) : 0;
                if (stolenKey != _appliedStolenKey)
                {
                    _appliedStolenKey = stolenKey;
                    if (stolenShows)
                    {
                        Ui.Show(_stolenBox, true);
                        _stolenBox.style.opacity = 1f - fadeOut;
                        _stolenBox.style.translate = new StyleTranslate(new Translate(new Length(-10f * fadeOut), new Length(0f)));
                    }
                    else if (Shown(_stolenBox)) Ui.Show(_stolenBox, false);
                }
                if (exLayout < 0.5f)
                {
                    float fade = exLayout * 2f;
                    Ui.Show(_normalCols, true);
                    _normalCols.style.opacity = 1f - fade;
                    _normalCols.style.translate = new StyleTranslate(new Translate(new Length(-10f * fade), new Length(0f)));
                    if (staged) { Ui.Show(_heldColumn, true); _heldColumn.style.opacity = 0f; }
                    else Ui.Show(_heldColumn, false);
                }
                else
                {
                    float fade = (exLayout - 0.5f) * 2f;
                    Ui.Show(_normalCols, false);
                    _normalCols.style.opacity = 0f;
                    Ui.Show(_heldColumn, true);
                    _heldColumn.style.opacity = fade;
                    _heldColumn.style.translate = new StyleTranslate(new Translate(new Length(10f * (1f - fade)), new Length(0f)));
                    // past the half the Stolen card is gone with the columns it no longer stands with
                    if (stolenShows && Shown(_stolenBox)) Ui.Show(_stolenBox, false);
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

        /// <summary>A closing results state arrived: begin the panel's fade-out, starting it from the root's real
        /// drawn opacity so nothing on screen jumps darker — while the opening runs the root sits at 1 (B504: only
        /// the content fades in), so a close that starts inside the fade-in descends from there instead of from the
        /// content's appear value. The content keeps its own fade, so its drawn text only ever moves as the two
        /// fades multiply. For the checks, <see cref="NotifyClosingForTest"/> reaches this same seam from a staged
        /// results view (a staged snapshot has no native closing state of its own).</summary>
        private void StartCloseFade()
        {
            if (_closing) return;
            _closing = true;
            _fadeOut = CloseFadeStart(DrawnOpacity(_root), _fadeOut);
        }

        /// <summary>Test seam for <see cref="StartCloseFade"/>.</summary>
        internal void NotifyClosingForTest() => StartCloseFade();

        /// <summary>Starting linear fade-out progress whose eased opacity matches <paramref name="appearOpacity"/> (the
        /// opacity the panel is actually drawn at when the close starts, the root's own) so closing mid-open never
        /// flashes brighter and never jumps darker.</summary>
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

        /// <summary>
        /// The spoils columns' title as laid out: its height with both margins (font, padding and border, a 6 px
        /// margin below and a 4 px one above; 36.8 px unmeasured, 4 px more for that top margin). The columns count
        /// it for the room their text rows take: with the top margin left out (the review of lane B430), a column
        /// that filled its room ran up to 4 px past its box, the models tray at UI 150%.
        /// </summary>
        private float WonTitleBlockHeight => _wonTitle.layout.height > 1f
            ? _wonTitle.layout.height + _wonTitle.resolvedStyle.marginTop + _wonTitle.resolvedStyle.marginBottom
            : 40.8f;

        private float ComputeSpoilsTargetHeight(bool exchangeCols, bool tight, int items, int gearCount, int heldCount, bool gilCounting, float fullTargetH)
        {
            float maxSpoils = ComputeAvailableSpoilsHeight(exchangeCols, tight, fullTargetH);

            // Measure the actual rendered column title (WonTitleBlockHeight) so releasing _spoils.style.height to
            // auto after the exchange transition moves by 0 px.
            float titleH = WonTitleBlockHeight;
            float colChrome = _shortViewport ? 13f : 17f;
            float gearRowH = GearRowHeight(exchangeCols, tight);
            float trayH = _trayWantEmpty ? 0f : (_trayHeightAnim.Target + _trayMarginAnim.Target);
            float wonDetailH = exchangeCols ? DetailBlockH(_wonDetail) : 0f;
            float gearColH = colChrome + titleH + (exchangeCols ? (_shortViewport ? 18f : ExchangeGearTop) : 0f)
                + (gearCount > 0 ? gearCount * gearRowH : EmptyLineH) + wonDetailH + trayH;

            float want;
            if (exchangeCols)
            {
                float heldRowH = HeldRowHeight(tight);
                int hRows = heldCount > 0 ? Math.Min(heldCount, _heldVisibleRows) : _heldVisibleRows;
                float heldDetailH = DetailBlockH(_heldDetail);
                float moreH = _shortViewport ? 18f : 24f;
                float heldColH = colChrome + titleH + moreH + hRows * heldRowH + moreH + heldDetailH;
                want = Math.Max(heldColH, gearColH);
            }
            else
            {
                float itemRowH = tight ? TightItemH : NormalItemH;
                float itemsColH = colChrome + titleH + (items > 0 ? items * itemRowH : EmptyLineH);
                float gilColH = colChrome + titleH + 46f + 36f + (gilCounting ? CountedLineH + 4f : 0f);
                want = Math.Max(gilColH, Math.Max(itemsColH, gearColH));
            }
            // Lane B461: the stolen card asks for its rows too (as many as it lists), like the other columns;
            // Lane B536: in the exchange it is hidden (<see cref="ExchangeCards"/>), so it asks nothing
            if (!exchangeCols) want = Math.Max(want, StolenCardHeight(Math.Min(_stolenTotal, MaxStolenRows)));
            return Math.Min(want, maxSpoils);
        }

        /// <summary>
        /// Lane B461: the least height of the gear-full banner's label that is its text's own (an empty label measures
        /// less). The estimate and the Tick's reading of the label go by the same line: the estimate used to take any
        /// label under 24 px for unmeasured, so a one-line label at a small UI scale (23 px) was asked for at its
        /// estimate by Render and at its own height by the Tick, each frame, and the banner, with the panel under it,
        /// shrank for seconds after the exchange opened (the owner, 2026-12-16: the page "can change size").
        /// </summary>
        private const float FullMeasuredMinH = 20f;

        private float EstimateFullHeight(string text)
        {
            if (_full.layout.height >= FullMeasuredMinH && ReferenceEquals(text, _fullTextKey))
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
            _hoverRow = _heldHoverRow = _wonCursorRow = _lastCursorWon = _cardRow = -1;
            _ownerNamesVersion = -1;
            _lastTrayKey = int.MinValue;
            _trayWantEmpty = true;
            _fullTextKey = "";
            _wasExchange = false;
            _firstExchangeRender = true;
            _inlineDetails = false;
            _heldVisibleRows = HeldRows;
            _heldViewTop = 0;
            _lastHeldTotal = 0;
            _lastGameHeldAbs = -1;
            _heldCursorVis = -1;
            _heldWalkTarget = -1;
            ClearHeldWalkTaps();
            _gear.ClearIntent();
            _heldRecordCount = 0;
            _appliedHeldBoxH = _lastFitRootH = _lastFitHeldRowH = _lastFitFullH = -1f;
            _measuredInlineDetailH = InlineDetailEstH;
            SyncShortViewport(0f);
            _apColsTarget = _apColsShown = 1;
            _apHeightLocked = _spoilsHeightLocked = false;
            _apCompactSwapped = true;
            _apWaitingSync = false;
            _lastExchangeForAnim = _lastHeldForAnim = _lastGearFull = false;
            _lastFrameAnimating = false;
            _lastFrameCurveStep = 0f;
            _lastHeldCount = _lastGearCount = _lastItemCount = 0;
            _gearParts.Reset();
            _heldParts.Reset();
            _appliedHeadMargin = _appliedApHeight = _appliedApOpacity = -1f;
            _appliedCountedH = _appliedCountedM = _appliedCountedO = -1f;
            _appliedNoItemsH = _appliedNoItemsO = -1f;
            _appliedGearRowH = _appliedGearBoxH = _appliedGearTop = -1f;
            _appliedNoGearH = _appliedNoGearO = _appliedHeldRowH = -1f;
            _appliedTrayH = _appliedTrayM = _appliedTrayO = _appliedGridScale = -1f;
            _lastGridMaxW = 0f;
            _appliedExchange = _appliedSpoilsH = -1f;
            // Lane B536: pair the stolen fade's key with the exchange reset above, so a fresh open repaints it
            _appliedStolenKey = -1;
            _appliedFullH = _appliedFullM = _appliedFullO = _appliedFullTextO = -1f;
            _stolenKey = -1;
            _stolenRowsShown = 0;
            _stolenTotal = 0;
            _heldMeasuring = _heldMeasureWanted = _heldTwoLine = false;
            _heldHave = _heldWidthSeen = float.NaN; // lane B461: the column's width the held rows were read at
            _detailReserveH = float.NaN; _detailReserveWanted = false; _detailProbePending = false;
            _exchangeStartPending = false; _exchangePhase = 0; _exchangeHoldT = 0f; _frameIndex = 0;
            if (_heldColumn != null)
            {
                _heldStaged = false;
                _heldColumn.EnableInClassList(StagedClass, false);
                _leftPane.style.minHeight = StyleKeyword.Null;
            }
            _appliedStagedMinH = -1f;
            _appliedHeldSlotH = _appliedWonSlotH = -1f;
            _heldSlot.style.minHeight = 0f; _wonSlot.style.minHeight = 0f;
            Ui.Show(_detailProbe.Root, false);
            _heldStill = 0;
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

            _card.Hide();
            _heldDetail.Hide();
            _wonDetail.Hide();
            // Lane B504: the panel's glass and the gradient behind it are drawn at full strength from the panel's
            // first frame; only the content fades in (the close fade still fades this root out over the backdrop)
            _root.style.opacity = 1f;
            _appliedContentO = -1f;
            ApplyContentOpacity(0f);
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
            if (!_open || (TapOverride == null && GameHost.Instance == null)) return;
            if (evt.pointerType == UnityEngine.UIElements.PointerType.mouse && evt.button != 0) return;
            if (Ui.Instance is { Pause: { Blocking: true } } || PlayerActedThisFrame()) return;
            if (!_exchange) { SendTap(ConfirmKey); return; }
            Vector2 at = evt.position;
            if (_picked)
            {
                if (_back.worldBound.Contains(at)) { _heldWalkTarget = -1; ClearHeldWalkTaps(); SendTap(CancelAction); }
                return;
            }
            if (_done.worldBound.Contains(at)) { _heldWalkTarget = -1; ClearHeldWalkTaps(); SendTap(SelectAction); }
            else if (_above.worldBound.Contains(at) || _below.worldBound.Contains(at) || _heldScrollBar.Track.worldBound.Contains(at)) return;
            else if (_heldColumn.worldBound.Contains(at)) { if (_side != 0) SendTap(LeftKey); }
            else if (_gearColumn.worldBound.Contains(at) && _side != 1) { _heldWalkTarget = -1; ClearHeldWalkTaps(); SendTap(RightKey); }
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
            /// <summary>Lane B461 review: the row's height is still moving: it is joining or leaving.</summary>
            internal bool HeightMoving => _heightAnim.Active;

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

        /// <summary>
        /// Lane B182 / B386: shared gear detail presentation built from <see cref="WonGearCard"/> and
        /// <see cref="SellValue"/>, reused for both the floating hover card and the inline held/won detail panels
        /// during Gear exchange so both sides and both looks (Remastered and Classic) stay identical.
        /// </summary>
        private sealed class GearDetailPanel
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _abRow0, _abRow1;
            private readonly Label _name, _kind, _stats, _formula, _sell;
            private readonly Label[] _rows = new Label[WonGearCard.Rows];
            private bool _valid;
            private WonGearCard.Record _record;
            private string _language, _nameKey, _ownerKey, _wornKey;

            internal bool IsShown => Root.style.display.value == DisplayStyle.Flex;
            internal string SellText => _sell.text;
            internal string SummaryText => _name.text + "|" + _kind.text + "|" + _stats.text + "|" + _formula.text
                + "|" + _rows[0].text + "|" + _rows[1].text + "|" + _rows[2].text + "|" + _rows[3].text;

            internal GearDetailPanel(VisualElement parent, bool inline)
            {
                Root = Box(parent, inline ? "br-gear-detail" : "br-gear-card");
                if (inline)
                {
                    var head = Box(Root, "br-detail-head");
                    _name = Ui.Label(head, "br-card-name");
                    _sell = Ui.Label(head, "br-card-sell");
                    var meta = Box(Root, "br-detail-meta");
                    _kind = Ui.Label(meta, "br-card-kind");
                    _stats = Ui.Label(meta, "br-card-stats");
                    _formula = Ui.Label(Root, "br-card-formula");
                    var abilities = Box(Root, "br-detail-abilities");
                    _abRow0 = Box(abilities, "br-detail-ab-row");
                    _abRow1 = Box(abilities, "br-detail-ab-row");
                    _rows[0] = Ui.Label(_abRow0, "br-card-ability");
                    _rows[1] = Ui.Label(_abRow0, "br-card-ability");
                    _rows[2] = Ui.Label(_abRow1, "br-card-ability");
                    _rows[3] = Ui.Label(_abRow1, "br-card-ability");
                }
                else
                {
                    Root.style.position = Position.Absolute;
                    _name = Ui.Label(Root, "br-card-name");
                    _kind = Ui.Label(Root, "br-card-kind");
                    _stats = Ui.Label(Root, "br-card-stats");
                    _sell = Ui.Label(Root, "br-card-sell");
                    _formula = Ui.Label(Root, "br-card-formula");
                    for (int i = 0; i < _rows.Length; i++) _rows[i] = Ui.Label(Root, "br-card-ability");
                }
                Ui.Show(Root, false);
            }

            internal void Show(in WonGearCard.Record r, string name, string owner, string wornBy, string lang,
                Func<int, string> abilityName, List<string> scratchLines)
            {
                bool same = _valid && WonGearCard.Same(in r, in _record)
                    && ReferenceEquals(lang, _language)
                    && name == _nameKey && owner == _ownerKey && wornBy == _wornKey;
                if (!same)
                {
                    _valid = true;
                    _record = r;
                    _language = lang;
                    _nameKey = name;
                    _ownerKey = owner;
                    _wornKey = wornBy;
                    Ui.Text(_name, name);
                    Ui.Text(_kind, WonGearCard.KindLine(in r, owner, wornBy));
                    string stats = WonGearCard.StatsLine(in r);
                    string formula = WonGearCard.FormulaLine(in r);
                    string sell = SellValue.CardText(in r);
                    Ui.Text(_stats, stats); Ui.Show(_stats, stats.Length > 0);
                    Ui.Text(_formula, formula); Ui.Show(_formula, formula.Length > 0);
                    Ui.Text(_sell, sell); Ui.Show(_sell, sell.Length > 0);
                    WonGearCard.AbilityLines(in r, abilityName, scratchLines);
                    if (_abRow0 != null) Ui.Show(_abRow0, scratchLines.Count > 0);
                    if (_abRow1 != null) Ui.Show(_abRow1, scratchLines.Count > 2);
                    for (int i = 0; i < _rows.Length; i++)
                    {
                        bool shown = i < scratchLines.Count;
                        Ui.Show(_rows[i], shown || _abRow0 != null);
                        if (shown)
                        {
                            Ui.Text(_rows[i], scratchLines[i]);
                            _rows[i].EnableInClassList("br-card-empty", scratchLines[i].StartsWith("·", StringComparison.Ordinal));
                        }
                        else
                        {
                            Ui.Text(_rows[i], "");
                            _rows[i].EnableInClassList("br-card-empty", false);
                        }
                    }
                }
                Ui.Show(Root, true);
            }

            internal void Hide()
            {
                _valid = false;
                Ui.Show(Root, false);
            }

            /// <summary>
            /// Lane B461 review: the tallest detail there can be (a stats line, a formula line, two ability rows), every
            /// line a glyph of the panel's own font: the hidden twin shows it once for the height the exchange reserves.
            /// </summary>
            internal void ShowTallest()
            {
                _valid = false;
                Ui.Text(_name, Glyph); Ui.Text(_kind, Glyph); Ui.Text(_stats, Glyph); Ui.Text(_formula, Glyph); Ui.Text(_sell, Glyph);
                Ui.Show(_stats, true); Ui.Show(_formula, true); Ui.Show(_sell, true);
                if (_abRow0 != null) Ui.Show(_abRow0, true);
                if (_abRow1 != null) Ui.Show(_abRow1, true);
                for (int i = 0; i < _rows.Length; i++)
                {
                    Ui.Text(_rows[i], Glyph);
                    Ui.Show(_rows[i], true);
                    _rows[i].EnableInClassList("br-card-empty", false);
                }
                Ui.Show(Root, true);
            }

            private const string Glyph = "\u00b7";

            /// <summary>The panel's height as laid out.</summary>
            internal float Height => Root.layout.height;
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
            ProbeClass = "br-gear-probe", TwoLineClass = "br-gear-two-line", MarkClass = "br-gear-mark";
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
            internal readonly Label Name, Probe, Mark, Dots, Value;
            /// <summary>The mark, dots and the value together: one item after the name, or the second line's box.</summary>
            internal readonly VisualElement Facts;
            internal string DotsText = "", ValueText = "";
            internal EquipmentMark MarkState = EquipmentMark.None;
            internal bool TwoLine;

            internal Part(VisualElement row, VisualElement name)
            {
                Row = row;
                // a hidden twin of the name's text in the name's own classes: the width the shown name needs when whole
                Name = name as Label ?? new Label();
                Probe = new Label(Name.text) { name = "gear-name-probe", enableRichText = false, pickingMode = PickingMode.Ignore };
                foreach (string c in Name.GetClasses()) Probe.AddToClassList(c);
                Probe.AddToClassList(ProbeClass);
                Mark = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                Mark.AddToClassList("ui-gear-mark");
                Mark.AddToClassList(MarkClass);
                Dots = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                Dots.AddToClassList(DotsClass);
                Value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                Value.AddToClassList(ValueClass);
                Facts = new VisualElement { pickingMode = PickingMode.Ignore };
                Facts.AddToClassList(FactsClass);
                Facts.Add(Mark);
                Facts.Add(Dots);
                Facts.Add(Value);
                int at = row.IndexOf(name) + 1;
                row.Insert(at, Probe);
                row.Insert(at + 1, Facts);
                Ui.Show(Mark, false);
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
        /// <summary>
        /// Lane B461: a list whose rows keep one height for a whole screen (the gear exchange's held list) sets this:
        /// every shown row runs on two lines (true) or on one (false), whatever the rows shown now would need.
        /// </summary>
        internal bool? ForceLines;
        /// <summary>Lane B461: whether the last <see cref="RefreshLayout"/> read a laid-out row.</summary>
        internal bool ReadLast { get; private set; }
        /// <summary>Lane B461: how many rows the last <see cref="RefreshLayout"/> read, and how many there are.</summary>
        internal int ReadRows { get; private set; }
        internal int Rows => _parts.Count;
        /// <summary>Lane B461: the room a row's content has (0 where no row is laid out).</summary>
        internal float RowWidth => _parts.Count > 0 ? _parts[0].Row.contentRect.width : 0f;

        internal GearRowParts(MenuList list) => _list = list;

        internal bool IsTwoLine(int row) => (uint)row < (uint)_parts.Count && _parts[row].TwoLine;

        /// <summary>A gear row's height: <paramref name="oneLine"/> on one line, <see cref="TwoLineRowH"/> while a row runs on two.</summary>
        internal float RowHeight(float oneLine) => AnyTwoLine && oneLine < TwoLineRowH ? TwoLineRowH : oneLine;

        /// <summary>Writes each row's dots, value ("" shows nothing), and optional equipment mark; makes the parts of new rows.</summary>
        internal void Sync(IReadOnlyList<string> dots, IReadOnlyList<string> values, IReadOnlyList<EquipmentMark> marks = null)
        {
            int count = Math.Min(dots.Count, values.Count);
            while (_parts.Count < count && _list.RowElement(_parts.Count) is { } row && _list.RowTextElement(_parts.Count) is { } name)
                _parts.Add(new Part(row, name));
            for (int i = 0; i < count && i < _parts.Count; i++)
            {
                var p = _parts[i];
                string name = _list.RowText(i);
                if (p.Probe.text != name) p.Probe.text = name;
                var mark = marks != null && i < marks.Count ? marks[i] : EquipmentMark.None;
                if (p.MarkState != mark)
                {
                    p.MarkState = mark;
                    bool hasMark = mark != EquipmentMark.None;
                    Ui.Show(p.Mark, hasMark);
                    if (hasMark)
                    {
                        Ui.Text(p.Mark, EquipmentMarkText.Glyph(mark));
                        p.Mark.EnableInClassList("ui-gear-mark-sale", mark == EquipmentMark.ForSale);
                        p.Mark.EnableInClassList("ui-gear-mark-fav", mark == EquipmentMark.Favourite);
                    }
                    Ui.Show(p.Facts, p.MarkState != EquipmentMark.None || p.DotsText.Length > 0 || p.ValueText.Length > 0);
                }
                if (p.DotsText != dots[i])
                {
                    p.DotsText = dots[i];
                    Ui.Text(p.Dots, dots[i]);
                    Ui.Show(p.Dots, dots[i].Length > 0);
                    Ui.Show(p.Facts, p.MarkState != EquipmentMark.None || p.DotsText.Length > 0 || p.ValueText.Length > 0);
                }
                if (p.ValueText != values[i])
                {
                    p.ValueText = values[i];
                    Ui.Text(p.Value, values[i]);
                    Ui.Show(p.Value, values[i].Length > 0);
                    Ui.Show(p.Facts, p.MarkState != EquipmentMark.None || p.DotsText.Length > 0 || p.ValueText.Length > 0);
                }
            }
        }

        /// <summary>
        /// Reads the last layout pass and puts each shown row on the line, or the two lines, it needs. True when a row
        /// changed (the view then gives the rows their height); nothing is written while the rows keep their lines.
        /// </summary>
        /// <remarks>
        /// Lane B461 review: <paramref name="haveOverride"/> is the room the row will have where it is going (the exchange
        /// stages its held column wider than it ends up); NaN reads the row's own.
        /// </remarks>
        internal bool RefreshLayout(float haveOverride = float.NaN)
        {
            bool changed = false, any = false, read = false;
            int readRows = 0;
            int shown = _list.ShownRows;
            for (int i = 0; i < _parts.Count && i < shown; i++)
            {
                var p = _parts[i];
                float have = float.IsNaN(haveOverride) ? p.Row.contentRect.width : haveOverride, name = p.Probe.layout.width;
                // not laid out yet: before the first layout pass the rects are NaN, and "NaN <= 0" is false
                if (!(have > 0f) || !(name > 0f)) continue;
                read = true;
                readRows++;
                var owner = _list.RowCountElement(i);
                var mark = _list.RowMarkElement(i);
                float facts = (Width(p.Mark) > 0f ? Width(p.Mark) + p.Mark.resolvedStyle.marginRight : 0f)
                    + (Width(p.Dots) > 0f ? Width(p.Dots) + p.Dots.resolvedStyle.marginRight : 0f) + Width(p.Value);
                float need = (Shown(mark) ? mark.layout.width + mark.resolvedStyle.marginLeft + mark.resolvedStyle.marginRight : 0f)
                    + name + NameMargins(p.Name) + (facts > 0f ? facts + DotsGap : 0f)
                    + (Shown(owner) ? owner.layout.width + OwnerGap : 0f);
                bool twoLine = ForceLines ?? (facts > 0f && need > have - Slack);
                any |= twoLine;
                if (twoLine == p.TwoLine) continue;
                p.TwoLine = twoLine;
                p.Row.EnableInClassList(TwoLineClass, twoLine);
                changed = true;
            }
            bool anyChanged = any != AnyTwoLine;
            if (anyChanged) AnyTwoLine = any;
            ReadLast = read;
            ReadRows = readRows;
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
