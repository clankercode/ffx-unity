#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>
    /// UI Toolkit page for FFX's <c>sa_menu</c> / Help slot (<c>MainMask</c> bit 11, slot <c>0xb</c>, lane B289),
    /// rendering the Monster Arena's capture list, area selector, Area/Species Conquest &amp; Original training lists,
    /// and fight confirmation/notice modals in both Remastered and Classic looks.
    /// </summary>
    internal sealed class ArenaPage : IFieldMenuPage
    {
        private const float StickDeadzone = 0.55f;
        private const int MaxAreaSlots = 16;
        private const int MaxFiendSlots = 8;
        private const int MaxGenericSlots = 64;
        private const int MaxArticleBlocks = 16;
        private const int MaxArticleCallouts = 8;

        /// <summary>
        /// Lane B304: realtime timestamp when a Sphere Monitor (<c>sbin == 11</c>) was last open, so
        /// <see cref="SkipTutorialButton"/> respects a player explicitly requesting a tutorial from a console.
        /// </summary>
        internal const double NoSphereMonitor = -1000.0;
        internal static double LastSphereMonitorAt = NoSphereMonitor;

        public int Bit => ArenaState.MenuBit;
        public string Title => "Monster Arena";
        public bool Open => _open;
        /// <summary>A left press inside the open arena layer, including the margin, is this page's.</summary>
        internal bool ClaimsPress(Vector2 screenPos) => GameInput.ClaimsOverlayPress(_open, _layer, screenPos);
        public MenuList? Rows => null;
        public VisualElement? StripHost => null;
        public bool HasOwnBackButton => true;

        private readonly VisualElement _layer, _panel, _body;
        private readonly VisualElement _areaGrid, _areaColLeft, _areaColRight;
        private readonly VisualElement _fiendPane, _fiendList, _pager;
        private readonly VisualElement _genericList;
        private readonly ScrollView _articleScroll;
        private readonly VisualElement _articleLayout, _articleDiagramWrap, _articleTextCol, _articleCalloutGrid;
        private readonly Image _articleDiagram;
        private readonly VisualElement _modalScrim, _modalCard, _modalCosts, _modalButtons;
        private readonly Label _title, _subtitle, _gil, _hint;
        private readonly Label _colName, _colCount, _colFee;
        private readonly Label _modalPrompt, _modalFeeLabel, _modalFeeVal, _modalAfterLabel, _modalAfterVal;
        private readonly Button _backBtn, _prevBtn, _nextBtn, _modalYesBtn, _modalNoBtn;

        private readonly Button[] _areaButtons = new Button[MaxAreaSlots];
        private readonly int[] _areaRecs = new int[MaxAreaSlots];

        private readonly VisualElement[] _fiendRows = new VisualElement[MaxFiendSlots];
        private readonly Label[] _fiendNames = new Label[MaxFiendSlots];
        private readonly Label[] _fiendCounts = new Label[MaxFiendSlots];
        private readonly Label[] _fiendFees = new Label[MaxFiendSlots];
        private readonly int[] _fiendRecs = new int[MaxFiendSlots];

        private readonly Label[] _genericLabels = new Label[MaxGenericSlots];
        private readonly int[] _genericRecs = new int[MaxGenericSlots];
        private readonly bool[] _genericFocusable = new bool[MaxGenericSlots];

        private readonly Label[] _articleBlocks = new Label[MaxArticleBlocks];
        private readonly Label[] _articleCallouts = new Label[MaxArticleCallouts];

        private readonly ArenaState _state = new ArenaState();
        private readonly ArenaModel _model = new ArenaModel();
        private readonly ArenaDriver _driver = new ArenaDriver();
        private readonly HelpDiagramCache _diagrams = new HelpDiagramCache();
        private readonly UiTextAdapter _textAdapter = new UiTextAdapter();

        private byte[] _buffer = Array.Empty<byte>();
        private bool _open;
        private bool _classic;
        private bool _hasKey;
        private ulong _lastWireHash;
        private int _lastLang = -1;
        private int _lastTextVer = -1;
        private int _lastGlyphVer = -1;
        private double _lastWheelAt;
        private GameHost? _lastHost;
        private byte _ownedTapMask;

        private const byte TapMaskUp = 0x01;
        private const byte TapMaskDown = 0x02;
        private const byte TapMaskLeft = 0x04;
        private const byte TapMaskRight = 0x08;
        private const byte TapMaskConfirm = 0x10;
        private const byte TapMaskCancel = 0x20;
        private const byte TapMaskAll = 0x3f;

        internal ArenaState State => _state;
        internal ArenaModel Model => _model;
        internal ArenaDriver Driver => _driver;
        internal bool ClassicClassActive => _layer.ClassListContains("arena-classic");
        internal Rect PanelBounds => _panel.worldBound;
        internal bool DialogShown => _modalScrim.style.display != DisplayStyle.None;

        internal ArenaPage(VisualElement safe, Ui? ui)
        {
            _ = ui;
            _layer = new VisualElement { name = "arena-layer", pickingMode = PickingMode.Position };
            _layer.AddToClassList("arena-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-arena");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            // Prevent UI Toolkit's built-in navigation from colliding with FFX's direct keyboard/pad input.
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "arena-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("arena-panel");
            _panel.RegisterCallback<WheelEvent>(OnWheel);

            // ---- Header ----
            var header = new VisualElement { name = "arena-header" };
            header.AddToClassList("arena-header");
            _panel.Add(header);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("arena-title-group");
            header.Add(titleGroup);
            _title = Ui.Label(titleGroup, "arena-title", Title);
            _subtitle = Ui.Label(titleGroup, "arena-subtitle", "");

            var headerRight = new VisualElement();
            headerRight.AddToClassList("arena-header-right");
            header.Add(headerRight);
            _gil = Ui.Label(headerRight, "arena-gil", "0 Gil");
            _backBtn = new Button(OnBackClick) { name = "arena-back", text = "Back", focusable = false };
            _backBtn.AddToClassList("arena-back-btn");
            headerRight.Add(_backBtn);

            // ---- Body ----
            _body = new VisualElement { name = "arena-body" };
            _body.AddToClassList("arena-body");
            _panel.Add(_body);

            // 1. Area Select Grid (2 columns x 8 rows)
            _areaGrid = new VisualElement { name = "arena-area-grid" };
            _areaGrid.AddToClassList("arena-area-grid");
            _body.Add(_areaGrid);

            _areaColLeft = new VisualElement { name = "arena-area-col-left" };
            _areaColLeft.AddToClassList("arena-area-col");
            _areaColLeft.AddToClassList("arena-area-col-left");
            _areaGrid.Add(_areaColLeft);

            _areaColRight = new VisualElement { name = "arena-area-col-right" };
            _areaColRight.AddToClassList("arena-area-col");
            _areaGrid.Add(_areaColRight);

            for (int i = 0; i < MaxAreaSlots; i++)
            {
                int slot = i;
                var btn = new Button(() => OnAreaClick(slot))
                {
                    name = "arena-area-" + i,
                    text = "",
                    focusable = false,
                };
                btn.AddToClassList("arena-area-cell");
                Ui.Show(btn, false);
                (i < 8 ? _areaColLeft : _areaColRight).Add(btn);
                _areaButtons[i] = btn;
                _areaRecs[i] = -1;
            }

            // 2. Fiend List Table
            _fiendPane = new VisualElement { name = "arena-fiend-pane" };
            _fiendPane.AddToClassList("arena-fiend-pane");
            _body.Add(_fiendPane);

            var colHead = new VisualElement { name = "arena-col-head" };
            colHead.AddToClassList("arena-col-head");
            _fiendPane.Add(colHead);
            _colName = Ui.Label(colHead, "arena-col-name", "Fiend");
            _colCount = Ui.Label(colHead, "arena-col-count", "Captured");
            _colFee = Ui.Label(colHead, "arena-col-fee", "Fee");

            _fiendList = new VisualElement { name = "arena-fiend-list" };
            _fiendList.AddToClassList("arena-fiend-list");
            _fiendPane.Add(_fiendList);

            for (int i = 0; i < MaxFiendSlots; i++)
            {
                int slot = i;
                var row = new VisualElement { name = "arena-fiend-" + i, pickingMode = PickingMode.Position };
                row.AddToClassList("arena-fiend-row");
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 0) { OnFiendClick(slot); e.StopPropagation(); }
                });
                var nameLbl = Ui.Label(row, "arena-fiend-name", "");
                nameLbl.pickingMode = PickingMode.Ignore;
                var countLbl = Ui.Label(row, "arena-fiend-count", "");
                countLbl.pickingMode = PickingMode.Ignore;
                var feeLbl = Ui.Label(row, "arena-fiend-fee", "");
                feeLbl.pickingMode = PickingMode.Ignore;
                Ui.Show(row, false);
                _fiendList.Add(row);
                _fiendRows[i] = row;
                _fiendNames[i] = nameLbl;
                _fiendCounts[i] = countLbl;
                _fiendFees[i] = feeLbl;
                _fiendRecs[i] = -1;
            }

            // 3. Generic sa_menu list (scrollable for Triangle > Help / Sphere Monitor)
            _genericList = new ScrollView(ScrollViewMode.Vertical) { name = "arena-generic-list" };
            _genericList.AddToClassList("arena-generic-list");
            FfxuKeys.DisableFocusRecursive(_genericList);
            _body.Add(_genericList);
            for (int i = 0; i < MaxGenericSlots; i++)
            {
                int slot = i;
                var lbl = Ui.Label(_genericList, "arena-generic-line", "");
                lbl.pickingMode = PickingMode.Position;
                lbl.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 0 && _genericFocusable[slot]) { OnGenericClick(slot); e.StopPropagation(); }
                });
                Ui.Show(lbl, false);
                _genericLabels[i] = lbl;
                _genericRecs[i] = -1;
            }

            // 4. Illustrated / prose tutorial & help article view (Sphere Monitor & Triangle > Help, lane B304)
            _articleScroll = new ScrollView(ScrollViewMode.Vertical) { name = "arena-article-scroll" };
            _articleScroll.AddToClassList("arena-article-scroll");
            // Scrolled by the wheel (sent to the element under the pointer) and reset per article; its hidden
            // scrollers must not take Tab or Left from the game (B306's page test).
            FfxuKeys.DisableFocusRecursive(_articleScroll);
            _body.Add(_articleScroll);

            _articleLayout = new VisualElement { name = "arena-article-layout" };
            _articleLayout.AddToClassList("arena-article-layout");
            _articleScroll.Add(_articleLayout);

            _articleDiagramWrap = new VisualElement { name = "arena-article-diagram-wrap" };
            _articleDiagramWrap.AddToClassList("arena-article-diagram-wrap");
            _articleLayout.Add(_articleDiagramWrap);

            _articleDiagram = new Image { name = "arena-article-diagram", scaleMode = ScaleMode.ScaleToFit };
            _articleDiagram.AddToClassList("arena-article-diagram");
            _articleDiagramWrap.Add(_articleDiagram);

            _articleTextCol = new VisualElement { name = "arena-article-text-col" };
            _articleTextCol.AddToClassList("arena-article-text-col");
            _articleLayout.Add(_articleTextCol);

            for (int i = 0; i < MaxArticleBlocks; i++)
            {
                var blk = Ui.Label(_articleTextCol, "arena-article-block", "");
                blk.enableRichText = true;
                Ui.Show(blk, false);
                _articleBlocks[i] = blk;
            }

            _articleCalloutGrid = new VisualElement { name = "arena-article-callouts" };
            _articleCalloutGrid.AddToClassList("arena-article-callouts");
            _articleScroll.Add(_articleCalloutGrid);

            for (int i = 0; i < MaxArticleCallouts; i++)
            {
                var card = Ui.Label(_articleCalloutGrid, "arena-article-callout", "");
                card.enableRichText = true;
                Ui.Show(card, false);
                _articleCallouts[i] = card;
            }

            // Shared pager bar (Fiend List and multi-page Generic sa_menu screens such as Help / Sphere Monitor)
            _pager = new VisualElement { name = "arena-pager" };
            _pager.AddToClassList("arena-pager");
            _body.Add(_pager);
            _prevBtn = new Button(() => OnPageClick(false)) { name = "arena-prev-page", text = "← Previous", focusable = false };
            _prevBtn.AddToClassList("arena-page-btn");
            _nextBtn = new Button(() => OnPageClick(true)) { name = "arena-next-page", text = "Next →", focusable = false };
            _nextBtn.AddToClassList("arena-page-btn");
            _pager.Add(_prevBtn);
            _pager.Add(_nextBtn);

            // ---- Footer ----
            var footer = new VisualElement { name = "arena-footer" };
            footer.AddToClassList("arena-footer");
            _panel.Add(footer);
            _hint = Ui.Label(footer, "arena-hint", "");

            // ---- Modal Scrim (Confirm Fight / Notice) ----
            _modalScrim = new VisualElement { name = "arena-modal-scrim", pickingMode = PickingMode.Position };
            _modalScrim.AddToClassList("arena-modal-scrim");
            _modalScrim.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _layer.Add(_modalScrim);

            _modalCard = Ui.Panel(_modalScrim, "arena-modal-card");
            _modalCard.pickingMode = PickingMode.Position;
            _modalCard.AddToClassList("arena-modal-card");

            _modalPrompt = Ui.Label(_modalCard, "arena-modal-prompt", "");
            _modalCosts = new VisualElement { name = "arena-modal-costs" };
            _modalCosts.AddToClassList("arena-modal-costs");
            _modalCard.Add(_modalCosts);

            var feeRow = new VisualElement();
            feeRow.AddToClassList("arena-modal-cost-row");
            _modalFeeLabel = Ui.Label(feeRow, "arena-modal-cost-label", "Fee");
            _modalFeeVal = Ui.Label(feeRow, "arena-modal-cost-val", "");
            _modalCosts.Add(feeRow);

            var afterRow = new VisualElement();
            afterRow.AddToClassList("arena-modal-cost-row");
            _modalAfterLabel = Ui.Label(afterRow, "arena-modal-cost-label", "Remaining");
            _modalAfterVal = Ui.Label(afterRow, "arena-modal-cost-val", "");
            _modalCosts.Add(afterRow);

            _modalButtons = new VisualElement { name = "arena-modal-buttons" };
            _modalButtons.AddToClassList("arena-modal-buttons");
            _modalCard.Add(_modalButtons);
            _modalYesBtn = new Button(() => OnDialogClick(true)) { name = "arena-modal-yes", text = "Yes", focusable = false };
            _modalYesBtn.AddToClassList("arena-modal-btn");
            _modalNoBtn = new Button(() => OnDialogClick(false)) { name = "arena-modal-no", text = "No", focusable = false };
            _modalNoBtn.AddToClassList("arena-modal-btn");
            _modalButtons.Add(_modalYesBtn);
            _modalButtons.Add(_modalNoBtn);
            GameYesNo.Stack(_modalButtons);

            Ui.Show(_modalScrim, false);
            Ui.Show(_areaGrid, false);
            Ui.Show(_fiendPane, false);
            Ui.Show(_genericList, false);
            Ui.Show(_articleScroll, false);
            Ui.Show(_pager, false);
            Ui.Show(_layer, false);
            SyncLook();
        }

        internal void Dispose() => _diagrams.Dispose();

        public void Show(bool show)
        {
            if (show == _open) return;
            _open = show;
            if (!show)
            {
                _hasKey = false;
                _driver.Reset();
                ClearOwnedTaps(null, TapMaskAll);
                _state.Clear();
                _model.Clear();
                _articleDiagram.image = null;
                _diagrams.Clear();
                Ui.Show(_modalScrim, false);
                Ui.Show(_layer, false);
                return;
            }
            _hasKey = false;
            SyncLook();
            Ui.Show(_layer, true);
        }

        public void SyncLook()
        {
            bool classic = Looks.LiveLook.Classic;
            if (classic == _classic && _layer.ClassListContains("arena-classic") == classic) return;
            _classic = classic;
            _layer.EnableInClassList("arena-classic", classic);
        }

        public void Render(Snapshot s, UiText text) => Render(s, null, text);

        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_open) return;
            SyncLook();
            if (game == null || s == null) return;
            int n = game.ArenaState(ref _buffer);
            if (n <= 0)
            {
                if (_state.Open) _state.Clear();
                return;
            }

            _textAdapter.Bind(text);
            ApplyWire(_buffer.AsSpan(0, n), s.World.Language, text.CacheVersion, _textAdapter);
        }

        internal void ApplyWire(ReadOnlySpan<byte> span, int language, int textVersion, IArenaTextResolver resolver)
        {
            if (!_open) return;
            SyncLook();
            // Hash raw wire payload skipping bytes 8..12 (update counter) before decoding so idle frames allocate zero bytes.
            ulong wireHash = HashWireWithoutUpdate(span);
            int glyphVer = Text.ButtonGlyphs.Version;
            if (_hasKey && wireHash == _lastWireHash && _lastLang == language && _lastTextVer == textVersion
                && _lastGlyphVer == glyphVer)
            {
                if (span.Length >= 12)
                    _state.Update = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
                if (_state.IsSphereMonitor)
                    LastSphereMonitorAt = Time.realtimeSinceStartupAsDouble;
                if (_diagrams.HasPending && _diagrams.PollPending())
                    RefreshArticleDiagram();
                return;
            }

            if (!_state.Decode(span))
                return;

            _hasKey = true;
            _lastWireHash = wireHash;
            _lastLang = language;
            _lastTextVer = textVersion;
            _lastGlyphVer = glyphVer;

            if (_state.IsSphereMonitor)
                LastSphereMonitorAt = Time.realtimeSinceStartupAsDouble;

            _model.Update(_state, resolver);
            ApplyModel();
        }

        private static ulong HashWireWithoutUpdate(ReadOnlySpan<byte> data)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < data.Length; i++)
            {
                if (i >= 8 && i < 12) continue;
                h = (h ^ data[i]) * 1099511628211UL;
            }
            return h;
        }

        internal static bool IsMaskUp(Snapshot s) =>
            s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
            && !s.World.SceneLoading && !s.Menus.EscMenu
            && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
            && (s.Menus.MainMask & ArenaState.MenuMask) != 0;

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !_driver.Busy && _ownedTapMask == 0) return;
            if (!_open || host == null || s == null)
            {
                _driver.Clear();
                ClearOwnedTaps(host, TapMaskAll);
                return;
            }
            bool effBlocked = blocked || !host.Focused;
            bool maskUp = IsMaskUp(s);

            bool playerActed = !effBlocked && (_driver.Busy || _ownedTapMask != 0) && PlayerActedThisFrame();
            if (!maskUp || effBlocked || playerActed)
                ClearOwnedTaps(host, TapMaskAll);

            int scan = _driver.NextScan(_state, maskUp, effBlocked, playerActed, now, out bool quiet);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == ArenaDriver.ScanUp) _ownedTapMask |= TapMaskUp;
            else if (scan == ArenaDriver.ScanDown) _ownedTapMask |= TapMaskDown;
            else if (scan == ArenaDriver.ScanLeft) _ownedTapMask |= TapMaskLeft;
            else if (scan == ArenaDriver.ScanRight) _ownedTapMask |= TapMaskRight;
            else if (scan == ArenaDriver.ScanConfirm) _ownedTapMask |= TapMaskConfirm;
            else if (scan == ArenaDriver.ScanCancel) _ownedTapMask |= TapMaskCancel;
        }

        private void ClearOwnedTaps(GameHost? host, byte clearMask)
        {
            byte toClear = (byte)(_ownedTapMask & clearMask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((toClear & TapMaskUp) != 0) h.ClearTap(ArenaDriver.ScanUp);
            if ((toClear & TapMaskDown) != 0) h.ClearTap(ArenaDriver.ScanDown);
            if ((toClear & TapMaskLeft) != 0) h.ClearTap(ArenaDriver.ScanLeft);
            if ((toClear & TapMaskRight) != 0) h.ClearTap(ArenaDriver.ScanRight);
            if ((toClear & TapMaskConfirm) != 0) h.ClearTap(ArenaDriver.ScanConfirm);
            if ((toClear & TapMaskCancel) != 0) h.ClearTap(ArenaDriver.ScanCancel);
        }

        private void ApplyModel()
        {
            SyncLook();
            if (!_model.Ready)
            {
                Ui.Show(_areaGrid, false);
                Ui.Show(_fiendPane, false);
                Ui.Show(_genericList, false);
                Ui.Show(_articleScroll, false);
                Ui.Show(_pager, false);
                Ui.Show(_modalScrim, false);
                Ui.Text(_title, _state.IsMonsterArena ? Title : "");
                Ui.Text(_subtitle, "");
                Ui.Show(_gil, false);
                return;
            }

            string fallbackTitle = _model.IsMonsterArena
                ? Title
                : (_state.Sbin == ArenaState.SbinSphereMonitor ? "Sphere Monitor" : "Help");
            Ui.Text(_title, _model.Title.Length > 0 ? _model.Title : fallbackTitle);
            Ui.Text(_subtitle, _model.Subtitle);
            Ui.Show(_subtitle, _model.Subtitle.Length > 0);
            Ui.Show(_gil, _model.IsMonsterArena);
            if (_model.IsMonsterArena) Ui.Text(_gil, _model.GilText);
            Ui.Show(_backBtn, _model.CanGoBack);
            _backBtn.text = _model.IsExitBack ? "Exit" : "Back";

            bool showArea = _model.Kind == ArenaScreenKind.AreaSelect;
            bool showFiends = _model.Kind == ArenaScreenKind.FiendList;
            bool showGeneric = _model.Kind == ArenaScreenKind.Generic;
            bool showArticle = _model.Kind == ArenaScreenKind.HelpArticle;

            Ui.Show(_areaGrid, showArea);
            Ui.Show(_fiendPane, showFiends);
            Ui.Show(_genericList, showGeneric);
            Ui.Show(_articleScroll, showArticle);

            if (showArea) ApplyAreas();
            else if (showFiends) ApplyFiends();
            else if (showGeneric) ApplyGeneric();
            else if (showArticle) ApplyArticle();

            bool showPager = (showFiends || showGeneric || showArticle) && (_model.HasPrevPage || _model.HasNextPage);
            Ui.Show(_pager, showPager);
            if (showPager)
            {
                _prevBtn.style.visibility = _model.HasPrevPage ? Visibility.Visible : Visibility.Hidden;
                _nextBtn.style.visibility = _model.HasNextPage ? Visibility.Visible : Visibility.Hidden;
            }

            // lane B509: the game's own hint is a game text; FFXU's is a template (Ui.Hint names its keys for the
            // player's device and bindings, as the ButtonGlyphs labels did, and draws each as a badge)
            if (_model.FooterHint.Length > 0) Ui.Text(_hint, _model.FooterHint);
            else Ui.Hint(_hint, showArticle ? FooterBackHint : FooterArticleHint);

            ApplyDialog();
        }

        // lane B509: FFXU's own footer hints, templates whose tokens Ui.Hint names for the device and the bindings
        private const string FooterBackHint = "[Cross]/[Esc]: Back";
        private const string FooterArticleHint = "[Arrows]: Select  ·  [Enter]/Click: Confirm  ·  [Cross]/[Esc]: Back";

        private void ApplyAreas()
        {
            int leftIdx = 0, rightIdx = 8;
            for (int i = 0; i < MaxAreaSlots; i++)
            {
                Ui.Show(_areaButtons[i], false);
                _areaRecs[i] = -1;
            }
            for (int i = 0; i < _model.Areas.Count; i++)
            {
                var cell = _model.Areas[i];
                int slot = cell.Column == 0 ? leftIdx++ : rightIdx++;
                if (cell.Column == 0 && slot >= 8) continue;
                if (cell.Column == 1 && slot >= MaxAreaSlots) continue;
                var btn = _areaButtons[slot];
                btn.text = cell.Name;
                btn.EnableInClassList("arena-area-cell-selected", cell.Selected);
                btn.EnableInClassList("arena-area-cell-dimmed", cell.Dimmed);
                Ui.Show(btn, true);
                _areaRecs[slot] = cell.RecIndex;
            }
        }

        private void ApplyFiends()
        {
            Ui.Show(_colCount, _model.ShowCounts);
            Ui.Show(_colFee, _model.ShowFees);
            for (int i = 0; i < MaxFiendSlots; i++)
            {
                if (i >= _model.Fiends.Count)
                {
                    Ui.Show(_fiendRows[i], false);
                    _fiendRecs[i] = -1;
                    continue;
                }
                var f = _model.Fiends[i];
                var row = _fiendRows[i];
                Ui.Show(row, true);
                _fiendRecs[i] = f.RecIndex;
                Ui.Text(_fiendNames[i], f.Name);
                Ui.Text(_fiendCounts[i], f.CountText);
                Ui.Text(_fiendFees[i], f.FeeText);
                Ui.Show(_fiendFees[i], _model.ShowFees);

                row.EnableInClassList("arena-fiend-row-selected", f.Selected);
                row.EnableInClassList("arena-fiend-row-dimmed", f.Dimmed);
                bool isFull = f.IsCreation ? f.Captured > 0 : f.Captured >= ArenaCapturesState.DefaultMaxCaptures;
                _fiendCounts[i].EnableInClassList("arena-fiend-count-full", isFull);
                _fiendCounts[i].EnableInClassList("arena-fiend-count-zero", f.Captured == 0);
            }
        }

        private void ApplyGeneric()
        {
            for (int i = 0; i < MaxGenericSlots; i++)
            {
                if (i >= _model.GenericRows.Count)
                {
                    Ui.Show(_genericLabels[i], false);
                    _genericRecs[i] = -1;
                    _genericFocusable[i] = false;
                    continue;
                }
                var r = _model.GenericRows[i];
                var lbl = _genericLabels[i];
                Ui.Text(lbl, r.Text);
                lbl.EnableInClassList("arena-generic-focusable", r.Focusable);
                lbl.EnableInClassList("arena-generic-selected", r.Selected);
                lbl.EnableInClassList("arena-generic-dimmed", r.Dimmed);
                Ui.Show(lbl, true);
                _genericRecs[i] = r.RecIndex;
                _genericFocusable[i] = r.Focusable;
            }
        }

        private void ApplyArticle()
        {
            var art = _model.Article;
            _articleLayout.EnableInClassList("arena-article-side-by-side", art.SideBySide);
            _articleLayout.EnableInClassList("arena-article-diagram-only", art.DiagramOnly);
            Ui.Show(_articleDiagramWrap, art.HasPicture);
            RefreshArticleDiagram();

            bool hasBlocks = art.BodyBlocks.Count > 0;
            Ui.Show(_articleTextCol, hasBlocks);
            for (int i = 0; i < MaxArticleBlocks; i++)
            {
                if (i >= art.BodyBlocks.Count)
                {
                    Ui.Show(_articleBlocks[i], false);
                    continue;
                }
                Ui.Text(_articleBlocks[i], art.BodyBlocks[i]);
                Ui.Show(_articleBlocks[i], true);
            }

            bool hasCallouts = art.Callouts.Count > 0;
            Ui.Show(_articleCalloutGrid, hasCallouts);
            for (int i = 0; i < MaxArticleCallouts; i++)
            {
                if (i >= art.Callouts.Count)
                {
                    Ui.Show(_articleCallouts[i], false);
                    continue;
                }
                Ui.Text(_articleCallouts[i], art.Callouts[i]);
                Ui.Show(_articleCallouts[i], true);
            }
            _articleScroll.scrollOffset = Vector2.zero;
        }

        private void RefreshArticleDiagram()
        {
            var art = _model.Article;
            if (!art.HasPicture || art.PictureId <= 0)
            {
                _articleDiagram.image = null;
                return;
            }
            if (_diagrams.TryGetOrRequest(_lastLang < 0 ? 1 : _lastLang, art.PictureId, out var tex) && tex != null)
            {
                _articleDiagram.image = tex;
                float maxW = art.DiagramOnly ? 860f : (art.SideBySide ? 360f : 560f);
                float maxH = art.DiagramOnly ? 500f : (art.SideBySide ? 380f : 270f);
                float scale = Math.Min(maxW / tex.width, maxH / tex.height);
                if (!art.DiagramOnly && scale > 1.35f) scale = 1.35f;
                _articleDiagram.style.width = Mathf.Round(tex.width * scale);
                _articleDiagram.style.height = Mathf.Round(tex.height * scale);
            }
            else
            {
                _articleDiagram.image = null;
            }
        }

        private void ApplyDialog()
        {
            var dlg = _model.Dialog;
            Ui.Show(_modalScrim, dlg.Open);
            if (!dlg.Open) return;

            Ui.Text(_modalPrompt, dlg.Prompt);
            bool showCosts = dlg.HasFee || dlg.HasGilAfter;
            Ui.Show(_modalCosts, showCosts);
            if (showCosts)
            {
                Ui.Show(_modalFeeLabel.parent, dlg.HasFee);
                Ui.Text(_modalFeeVal, dlg.FeeText);
                Ui.Show(_modalAfterLabel.parent, dlg.HasGilAfter);
                Ui.Text(_modalAfterVal, dlg.GilAfterText);
            }

            if (dlg.IsYesNo)
            {
                _modalYesBtn.text = dlg.YesLabel;
                _modalNoBtn.text = dlg.NoLabel;
                Ui.Show(_modalYesBtn, true);
                Ui.Show(_modalNoBtn, true);
                _modalYesBtn.EnableInClassList("arena-modal-btn-selected", dlg.SelectedYes);
                _modalNoBtn.EnableInClassList("arena-modal-btn-selected", !dlg.SelectedYes);
            }
            else
            {
                _modalYesBtn.text = "OK";
                Ui.Show(_modalYesBtn, true);
                Ui.Show(_modalNoBtn, false);
                _modalYesBtn.EnableInClassList("arena-modal-btn-selected", true);
            }
        }

        // ---- Event handlers ----
        private void OnAreaClick(int slot)
        {
            if (!_open || _model.Dialog.Open || (uint)slot >= MaxAreaSlots) return;
            int rec = _areaRecs[slot];
            if (rec >= 0) _driver.ClickItem(rec, true, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnFiendClick(int slot)
        {
            if (!_open || _model.Dialog.Open || (uint)slot >= MaxFiendSlots) return;
            int rec = _fiendRecs[slot];
            if (rec >= 0) _driver.ClickItem(rec, _state.ArenaUnlocked || _model.ShowFees, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnGenericClick(int slot)
        {
            if (!_open || _model.Dialog.Open || (uint)slot >= MaxGenericSlots) return;
            int rec = _genericRecs[slot];
            if (rec >= 0) _driver.ClickItem(rec, true, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnPageClick(bool next)
        {
            if (!_open || _model.Dialog.Open) return;
            _driver.Tap(next ? ArenaDriver.ScanRight : ArenaDriver.ScanLeft, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnBackClick()
        {
            if (!_open) return;
            _driver.Tap(ArenaDriver.ScanCancel, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnDialogClick(bool yes)
        {
            if (!_open || !_model.Dialog.Open) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_model.Dialog.IsYesNo)
            {
                _driver.AnswerDialog(_model.Dialog.YesRecIndex, _state, now);
                return;
            }
            int rec = yes ? _model.Dialog.YesRecIndex : _model.Dialog.NoRecIndex;
            _driver.AnswerDialog(rec, _state, now);
        }

        private void OnWheel(WheelEvent e)
        {
            if (!_open || _model.Dialog.Open) return;
            if (_model.Kind == ArenaScreenKind.HelpArticle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastWheelAt < 0.08) return;
            _lastWheelAt = now;
            if (e.delta.y > 0.01f) { _driver.Tap(ArenaDriver.ScanDown, _state, now); e.StopPropagation(); }
            else if (e.delta.y < -0.01f) { _driver.Tap(ArenaDriver.ScanUp, _state, now); e.StopPropagation(); }
        }

        private static bool PlayerActedThisFrame()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame
                || kb.escapeKey.wasPressedThisFrame))
                return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone))
                return true;
            return false;
        }

        // ---- Self-test & EditMode helpers ----
        internal void StageForTest(ArenaState state, IArenaTextResolver text)
        {
            _model.Update(state, text);
            ApplyModel();
        }

        internal Label TitleLabelForTest => _title;
        internal Button BackButtonForTest => _backBtn;
        internal VisualElement AreaGridForTest => _areaGrid;
        internal VisualElement FiendPaneForTest => _fiendPane;
        internal VisualElement GenericListForTest => _genericList;
        internal VisualElement ArticleScrollForTest => _articleScroll;
        internal Image ArticleDiagramForTest => _articleDiagram;
        internal HelpDiagramCache DiagramsForTest => _diagrams;
        internal VisualElement PagerForTest => _pager;
        internal Label ModalPromptForTest => _modalPrompt;
        internal Label HintLabelForTest => _hint;

        internal void ClickAreaByIndexForTest(int modelIndex)
        {
            if ((uint)modelIndex >= (uint)_model.Areas.Count) return;
            _driver.ClickItem(_model.Areas[modelIndex].RecIndex, true, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void ClickFiendByIndexForTest(int modelIndex, bool allowConfirm = true)
        {
            if ((uint)modelIndex >= (uint)_model.Fiends.Count) return;
            _driver.ClickItem(_model.Fiends[modelIndex].RecIndex, allowConfirm, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void ClickGenericByIndexForTest(int modelIndex)
        {
            if ((uint)modelIndex >= (uint)_model.GenericRows.Count) return;
            if (!_model.GenericRows[modelIndex].Focusable) return;
            _driver.ClickItem(_model.GenericRows[modelIndex].RecIndex, true, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void ClickPageForTest(bool next) => OnPageClick(next);
        internal void ClickBackForTest() => OnBackClick();
        internal void ClickDialogForTest(bool yes) => OnDialogClick(yes);

        private sealed class UiTextAdapter : IArenaRichTextResolver
        {
            private UiText? _text;
            internal void Bind(UiText text) => _text = text;
            public string Raw(byte[] bytes) => _text != null ? _text.Raw(bytes) : "";
            public string Rich(byte[] bytes) => _text != null ? MessageView.Rich(_text.Decoded(bytes)) : "";
        }
    }
}
