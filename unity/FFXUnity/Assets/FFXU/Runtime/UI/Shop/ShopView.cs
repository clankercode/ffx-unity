#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Shop
{
    /// <summary>
    /// UI Toolkit view for FFX's item shops and weapon/armour shops (lane B102).
    /// <para>
    /// Presentation logic lives in <see cref="ShopModel"/> and input planning in <see cref="ShopDriver"/>;
    /// this class is a thin view over them so a future Lua UI mod (B91) can replace drawing while reusing
    /// the same state reader and model.
    /// </para>
    /// </summary>
    internal sealed class ShopView
    {
        private const uint ShopMask = 0x3000u; // slot 0xc weapon shop (0x1000) | slot 0xd item shop (0x2000)
        private const float StickDeadzone = 0.55f;
        // lane B509: the hints of FFXU's own, templates whose keys are tokens (Ui.Hint names them for the player's
        // device and bindings and draws each as a badge)
        private const string ShopHint = "Click to select  ·  Click again or [Confirm] to confirm  ·  [Back] back";
        private const string DialogSelectHint = "[↑]/[↓] Select  ·  [Confirm] Confirm  ·  [Back] Cancel";

        private readonly VisualElement _layer, _panel, _listHost, _detailTop, _compareBox;
        private readonly VisualElement _modalScrim, _qtyCard, _dialogCard;
        private readonly Label _title, _ratioBadge, _equipSlots, _gil;
        private readonly Label _colLeft, _colRight, _moreAbove, _moreBelow, _emptyList;
        private readonly Label _selTitle, _selMeta, _selWarn, _hint, _help;
        private readonly Label _cmpOwner, _cmpNote;
        private readonly Label _wornName, _wornStats, _wornFormula;
        private readonly Label _selGearName, _selGearStats, _selGearFormula;
        private readonly Label[] _wornAbilities = new Label[ShopGearCompare.MaxSlots];
        private readonly Label[] _selAbilities = new Label[ShopGearCompare.MaxSlots];
        private readonly Button[] _tabButtons = new Button[3];
        private readonly Button _actionBtn;
        private readonly Button _sellMarkedBtn;
        private readonly MenuList _rowList;

        // Quantity modal controls.
        private readonly Label _qtyTitle, _qtyUnit, _qtyValue, _qtyHeld, _qtyTotal, _qtyGilAfter;
        private readonly Button _qtyMinus10, _qtyMinus1, _qtyPlus1, _qtyPlus10, _qtyConfirm, _qtyCancel;

        // Confirm / Notice modal controls.
        private readonly Label _dialogPrompt, _dialogSummary, _dialogHint;
        // lane B509: the lines while a marked batch sells (the count in them moves), made again only when it does
        private string _batchHint = "", _batchHelp = "", _sellMarkedHint = "";
        private int _batchHintSold = -1, _batchHintTotal = -1, _sellMarkedHintCount = -1;
        private readonly Button _dialogYes, _dialogNo;

        private readonly ShopState _state = new ShopState();
        private readonly ShopModel _model = new ShopModel();
        private readonly ShopDriver _driver = new ShopDriver();
        private readonly UiTextAdapter _textAdapter = new UiTextAdapter();
        private readonly List<int> _rowIcons = new List<int>(20);
        private readonly Action<int, bool> _onRowClick;

        private byte[] _buffer = Array.Empty<byte>();
        private bool _open;
        private bool _wasOpenLogged;
        private ulong _lastChangeKey;
        private double _lastWheelAt;
        private int _hoveredGameIndex = -1;
        private int _lastTab = -1;
        private int _lastCursor = -1;
        private ShopPage _lastPage;
        private IShopTextResolver? _lastText;

        // Lane B391: FFXU's own confirmation modal (Sell All Marked & Sell Favourite guard) + favourites-first nav.
        private enum OwnModalKind : byte { None = 0, SellMarked = 1, SellFavourite = 2 }
        private readonly object _ownModalOwner = new object();
        private OwnModalKind _ownModal;
        private int _ownModalCursor = 1; // 0 Yes, 1 No (default No, matching FFX's safety convention)
        private string _ownModalPrompt = "", _ownModalSummary = "";
        private GearIdentity _pendingFavouriteGear;
        private readonly List<GearIdentity> _confirmedBatchTargets = new List<GearIdentity>(32);
        private int _pendingBatchCount;
        private MenuNavRepeat _sellNavRepeat;
        private bool _sellNavActive, _sellNavWaitRelease;
        private MenuNavDirection _ownModalLastDir;
        private int _ignorePlayerActedFrame = -1;
        private double _postModalConfirmGraceUntil;
        private bool _hadFocusDuringBatch;
        private GearIdentity _pendingSoldGear;
        private uint _pendingSoldGil;
        private int _pendingSoldCount;
        private ushort _pendingSoldEquipUsed;
        private bool _wasInSellConfirm;
        private GameHost? _capturedHost;

        internal bool Open => _open;
        private static ShopView _claimOwner;
        /// <summary>A left press inside the open shop layer, including the margin around the panel, is the shop's.</summary>
        internal static bool ClaimsPress(Vector2 screenPos)
        {
            var me = _claimOwner;
            return me != null && GameInput.ClaimsOverlayPress(me._open, me._layer, screenPos);
        }
        internal ShopState State => _state;
        internal ShopModel Model => _model;
        internal ShopDriver Driver => _driver;
        internal MenuList RowList => _rowList;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains("shop-classic");
        internal Button TabElement(int index) => _tabButtons[index];
        internal Button ActionButton => _actionBtn;
        internal Button SellMarkedButton => _sellMarkedBtn;
        internal bool OwnModalOpen => _ownModal != OwnModalKind.None;
        internal string OwnModalPromptForTest => _ownModal != OwnModalKind.None ? _ownModalPrompt : "";
        internal string OwnModalSummaryForTest => _ownModal != OwnModalKind.None ? _ownModalSummary : "";
        internal Label HelpLabelForTest => _help;
        internal Label SelectedTitleLabelForTest => _selTitle;
        internal int HoveredGameIndexForTest => _hoveredGameIndex;
        internal void SetHoverForTest(int gameIndex) => SetHover(gameIndex);
        internal void ClearHoverForTest() => ClearHover();
        internal Button DialogButton(bool yes) => yes ? _dialogYes : _dialogNo;

        internal Button? QtyButton(string kind) => kind switch
        {
            "-10" => _qtyMinus10,
            "-1" => _qtyMinus1,
            "+1" => _qtyPlus1,
            "+10" => _qtyPlus10,
            "confirm" => _qtyConfirm,
            "cancel" => _qtyCancel,
            _ => null,
        };

        internal ShopView(VisualElement root, Ui? ui)
        {
            var safe = Ui.Safe(root);
            _layer = new VisualElement { name = "shop-layer", pickingMode = PickingMode.Position };
            _claimOwner = this;
            _layer.AddToClassList("shop-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-shop");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            // Prevent UI Toolkit's built-in navigation from colliding with FFX's direct keyboard/pad shop controls.
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "shop-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("shop-panel");

            // ---- Top Header ----
            var header = new VisualElement { name = "shop-header" };
            header.AddToClassList("shop-header");
            _panel.Add(header);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("shop-title-group");
            header.Add(titleGroup);
            _title = Ui.Label(titleGroup, "shop-title", "Shop");
            _ratioBadge = Ui.Label(titleGroup, "shop-ratio-badge", "");
            Ui.Show(_ratioBadge, false);

            var tabs = new VisualElement { name = "shop-tabs" };
            tabs.AddToClassList("shop-tabs");
            header.Add(tabs);
            string[] tabDefaults = { "Buy", "Sell", "Exit" };
            for (int i = 0; i < 3; i++)
            {
                int tabIndex = i;
                var btn = new Button(() => OnTabClick(tabIndex))
                {
                    name = "shop-tab-" + i,
                    text = tabDefaults[i],
                    focusable = false,
                };
                btn.AddToClassList("shop-tab");
                tabs.Add(btn);
                _tabButtons[i] = btn;
            }

            var wallet = new VisualElement();
            wallet.AddToClassList("shop-wallet");
            header.Add(wallet);
            _equipSlots = Ui.Label(wallet, "shop-equip-slots", "");
            Ui.Show(_equipSlots, false);
            _gil = Ui.Label(wallet, "shop-gil", "0 Gil");

            // ---- Main Body (List Left | Detail/Compare Right) ----
            var body = new VisualElement { name = "shop-body" };
            body.AddToClassList("shop-body");
            _panel.Add(body);

            var listPane = new VisualElement { name = "shop-list-pane" };
            listPane.AddToClassList("shop-list-pane");
            body.Add(listPane);

            var colHead = new VisualElement();
            colHead.AddToClassList("shop-col-head");
            listPane.Add(colHead);
            _colLeft = Ui.Label(colHead, "shop-col-label", "Item");
            _colRight = Ui.Label(colHead, "shop-col-label", "Price");

            _moreAbove = Ui.Label(listPane, "shop-more", "");
            Ui.Show(_moreAbove, false);

            _listHost = new VisualElement { name = "shop-list-host" };
            _listHost.AddToClassList("shop-list-host");
            _listHost.RegisterCallback<WheelEvent>(OnListWheel);
            _listHost.RegisterCallback<PointerLeaveEvent>(_ => ClearHover());
            listPane.Add(_listHost);

            _rowList = ui != null
                ? ui.Menu(_listHost, "shop-rows")
                : new MenuList(_listHost, "shop-rows", false);
            // B70/B85 rule: hover highlights visually only (CSS :hover) and previews detail/help (B350); first click selects, second confirms.
            _rowList.HoverSelects = false;
            _rowList.HoverChanged = OnRowHover;
            _rowList.GameMenuOpen = () => _open && _state.Open && _state.Ready;
            _onRowClick = OnRowClick;

            _emptyList = Ui.Label(_listHost, "shop-empty", "");
            Ui.Show(_emptyList, false);

            _moreBelow = Ui.Label(listPane, "shop-more", "");
            Ui.Show(_moreBelow, false);

            var detailPane = new VisualElement { name = "shop-detail-pane" };
            detailPane.AddToClassList("shop-detail-pane");
            body.Add(detailPane);

            _detailTop = new VisualElement();
            _detailTop.AddToClassList("shop-detail-top");
            detailPane.Add(_detailTop);

            _selTitle = Ui.Label(_detailTop, "shop-sel-title", "");
            _selMeta = Ui.Label(_detailTop, "shop-sel-meta", "");
            _selWarn = Ui.Label(_detailTop, "shop-sel-warn", "");
            Ui.Show(_selWarn, false);

            // Equipment comparison pane (weapon/armour shop).
            _compareBox = new VisualElement { name = "shop-compare" };
            _compareBox.AddToClassList("shop-compare");
            _detailTop.Add(_compareBox);

            var cmpHead = new VisualElement();
            cmpHead.AddToClassList("shop-compare-head");
            _compareBox.Add(cmpHead);
            _cmpOwner = Ui.Label(cmpHead, "shop-compare-owner", "");
            _cmpNote = Ui.Label(cmpHead, "shop-compare-note", "");
            Ui.Show(_cmpNote, false);

            var cmpCols = new VisualElement();
            cmpCols.AddToClassList("shop-compare-cols");
            _compareBox.Add(cmpCols);

            BuildCompareColumn(cmpCols, "shop-compare-col-left", "Currently Worn",
                out _wornName, out _wornStats, out _wornFormula, _wornAbilities);
            BuildCompareColumn(cmpCols, "shop-compare-col-right", "Selected",
                out _selGearName, out _selGearStats, out _selGearFormula, _selAbilities);
            Ui.Show(_compareBox, false);

            var detailBottom = new VisualElement();
            detailBottom.AddToClassList("shop-detail-bottom");
            detailPane.Add(detailBottom);

            var actionRow = new VisualElement();
            actionRow.AddToClassList("shop-action-row");
            detailBottom.Add(actionRow);
            _actionBtn = new Button(OnActionClick) { name = "shop-action-btn", text = "Buy", focusable = false };
            _actionBtn.AddToClassList("shop-action-btn");
            actionRow.Add(_actionBtn);
            _sellMarkedBtn = new Button(OpenSellMarkedConfirm) { name = "shop-sell-marked-btn", text = "Sell Marked", focusable = false };
            _sellMarkedBtn.AddToClassList("shop-action-btn");
            _sellMarkedBtn.AddToClassList("shop-sell-marked-btn");
            Ui.Show(_sellMarkedBtn, false);
            actionRow.Add(_sellMarkedBtn);

            _hint = Ui.Label(detailBottom, "shop-hint", "");

            // ---- Footer Help Line ----
            var footer = new VisualElement { name = "shop-footer" };
            footer.AddToClassList("shop-footer");
            _panel.Add(footer);
            _help = Ui.Label(footer, "shop-help", "");

            // ---- Modal Scrim (Qty Picker & Yes/No/Notice Dialog) ----
            _modalScrim = new VisualElement { name = "shop-modal-scrim", pickingMode = PickingMode.Position };
            _modalScrim.AddToClassList("shop-modal-scrim");
            _modalScrim.RegisterCallback<WheelEvent>(OnModalWheel);
            _layer.Add(_modalScrim);

            // Quantity Picker Card.
            _qtyCard = Ui.Panel(_modalScrim, "shop-qty-card");
            _qtyCard.pickingMode = PickingMode.Position;
            _qtyCard.AddToClassList("shop-modal-card");
            _qtyTitle = Ui.Label(_qtyCard, "shop-modal-title", "Buy Item");
            _qtyUnit = Ui.Label(_qtyCard, "shop-modal-sub", "");

            var qtyRow = new VisualElement();
            qtyRow.AddToClassList("shop-qty-row");
            _qtyCard.Add(qtyRow);
            _qtyMinus10 = MakeQtyButton(qtyRow, "shop-qty-m10", "-10", ShopDriver.ScanDown);
            _qtyMinus1 = MakeQtyButton(qtyRow, "shop-qty-m1", "-1", ShopDriver.ScanLeft);
            _qtyValue = Ui.Label(qtyRow, "shop-qty-value", "×1");
            _qtyPlus1 = MakeQtyButton(qtyRow, "shop-qty-p1", "+1", ShopDriver.ScanRight);
            _qtyPlus10 = MakeQtyButton(qtyRow, "shop-qty-p10", "+10", ShopDriver.ScanUp);

            var qtySummary = new VisualElement();
            qtySummary.AddToClassList("shop-qty-summary");
            _qtyCard.Add(qtySummary);
            _qtyHeld = Ui.Label(qtySummary, "shop-qty-line", "");
            _qtyTotal = Ui.Label(qtySummary, "shop-qty-line", "");
            _qtyTotal.AddToClassList("shop-qty-total");
            _qtyGilAfter = Ui.Label(qtySummary, "shop-qty-line", "");

            var qtyButtons = new VisualElement();
            qtyButtons.AddToClassList("shop-modal-buttons");
            _qtyCard.Add(qtyButtons);
            _qtyCancel = MakeModalButton(qtyButtons, "shop-qty-cancel", "Cancel", () => OnQtyTap(ShopDriver.ScanCancel));
            _qtyConfirm = MakeModalButton(qtyButtons, "shop-qty-confirm", "Confirm", () => OnQtyTap(ShopDriver.ScanConfirm));
            _qtyConfirm.AddToClassList("shop-modal-btn-selected");
            Ui.Hint(Ui.Label(_qtyCard, "shop-modal-hint", ""), "[←]/[→] ±1  ·  [↑]/[↓] ±10  ·  [Confirm] Confirm  ·  [Back] Cancel");

            // Confirm / Notice Card.
            _dialogCard = Ui.Panel(_modalScrim, "shop-dialog-card");
            _dialogCard.pickingMode = PickingMode.Position;
            _dialogCard.AddToClassList("shop-modal-card");
            _dialogPrompt = Ui.Label(_dialogCard, "shop-modal-title", "");
            _dialogSummary = Ui.Label(_dialogCard, "shop-modal-sub", "");

            // The game's yes/no window (TOMenuDrawYesNoWindow) stacks its two choices, Yes over No, and the
            // cursor moves up/down between them (B163): the same order here, on the right of the card.
            var dlgButtons = new VisualElement { name = "shop-dialog-choices" };
            dlgButtons.AddToClassList("shop-modal-buttons");
            _dialogCard.Add(dlgButtons);
            _dialogYes = MakeModalButton(dlgButtons, "shop-dialog-yes", "Yes", () => OnDialogClick(true));
            _dialogNo = MakeModalButton(dlgButtons, "shop-dialog-no", "No", () => OnDialogClick(false));
            GameYesNo.Stack(dlgButtons);
            _dialogHint = Ui.Label(_dialogCard, "shop-modal-hint", "");
            Ui.Hint(_dialogHint, DialogSelectHint);

            Ui.Show(_qtyCard, false);
            Ui.Show(_dialogCard, false);
            Ui.Show(_modalScrim, false);
            Ui.Show(_layer, false);
            SyncLook();
        }

        private static void BuildCompareColumn(
            VisualElement parent,
            string sideClass,
            string tag,
            out Label name,
            out Label stats,
            out Label formula,
            Label[] abilities)
        {
            var col = new VisualElement();
            col.AddToClassList("shop-compare-col");
            col.AddToClassList(sideClass);
            parent.Add(col);
            Ui.Label(col, "shop-compare-tag", tag);
            name = Ui.Label(col, "shop-compare-name", "");
            stats = Ui.Label(col, "shop-compare-stats", "");
            formula = Ui.Label(col, "shop-compare-formula", "");
            var list = new VisualElement();
            list.AddToClassList("shop-ability-list");
            col.Add(list);
            for (int i = 0; i < ShopGearCompare.MaxSlots; i++)
                abilities[i] = Ui.Label(list, "shop-ability", "");
        }

        private Button MakeQtyButton(VisualElement parent, string name, string label, int scan)
        {
            var btn = new Button(() => OnQtyTap(scan)) { name = name, text = label, focusable = false };
            btn.AddToClassList("shop-qty-btn");
            parent.Add(btn);
            return btn;
        }

        private static Button MakeModalButton(VisualElement parent, string name, string label, Action onClick)
        {
            var btn = new Button(onClick) { name = name, text = label, focusable = false };
            btn.AddToClassList("shop-modal-btn");
            parent.Add(btn);
            return btn;
        }

        internal void SyncLook() => _layer.EnableInClassList("shop-classic", Looks.LiveLook.Classic);

        /// <summary>
        /// The self-check's cost seam (review): Stopwatch ticks of each <see cref="Render"/> and <see cref="Pump"/>,
        /// null in play (one branch). <c>--selftest-shop=cost</c> sets it.
        /// </summary>
        internal static Action<long>? RenderCost, PumpCost;

        /// <summary>Updates view state on a new decoded game snapshot.</summary>
        internal void Render(Snapshot s, FfxGame game, UiText text)
        {
            if (RenderCost == null) { RenderCore(s, game, text); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void RenderCore(Snapshot s, FfxGame game, UiText text)
        {
            bool shopMaskUp = s.Save.Valid && !s.World.Battle && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu
                && (s.Menus.MainMask & ShopMask) != 0;
            if (!shopMaskUp)
            {
                Hide(s.Save.Valid ? s.Save.Gil : _state.Gil);
                return;
            }
            SyncLook();

            int len = game.ShopState(ref _buffer);
            if (len <= 0 || !_state.Parse(_buffer, len) || !_state.Open || !_state.Ready || _state.Page == ShopPage.Closed)
            {
                Hide(s.Save.Gil);
                return;
            }

            ObserveWeaponShopMarks(s, text);

            if (_state.ActiveTab != _lastTab || _state.Page != _lastPage || _state.ListCursor != _lastCursor
                || _state.DialogOpen || _state.Page is ShopPage.BuyQty or ShopPage.SellQty)
            {
                _hoveredGameIndex = -1;
                if (_state.ActiveTab != _lastTab || (_state.Page != ShopPage.SellList && _ownModal != OwnModalKind.None))
                    CloseOwnModal();
                _lastTab = _state.ActiveTab;
                _lastCursor = _state.ListCursor;
                _lastPage = _state.Page;
            }
            _textAdapter.Bind(text, s);
            _lastText = _textAdapter;
            _model.Build(_state, _textAdapter, _hoveredGameIndex, pendingRowTarget: _driver.PendingRowTarget);
            if (!_model.Visible)
            {
                Hide(_state.Gil);
                return;
            }

            ApplyModel(_textAdapter);
        }

        /// <summary>EditMode / self-test hook: renders a pre-populated <see cref="ShopState"/> without a live game.</summary>
        internal void RenderStagedForTest(ShopState state, IShopTextResolver text, bool classic)
        {
            _layer.EnableInClassList("shop-classic", classic);
            _state.CopyFrom(state);
            ObserveWeaponShopMarks(null, null);
            _hoveredGameIndex = -1;
            _lastTab = _state.ActiveTab;
            _lastCursor = _state.ListCursor;
            _lastPage = _state.Page;
            _lastText = text;
            _model.Build(_state, text, _hoveredGameIndex);
            if (!_model.Visible)
            {
                _open = false;
                Ui.Show(_layer, false);
                return;
            }
            ApplyModel(text, log: false);
        }

        private void ObserveWeaponShopMarks(Snapshot? s, UiText? text)
        {
            if (_state.IsWeaponShop)
            {
                var marks = EquipmentMarksStore.Current;
                if (_state.Page == ShopPage.SellConfirm)
                {
                    if (!_wasInSellConfirm)
                    {
                        _wasInSellConfirm = true;
                        _pendingSoldGil = _state.Gil;
                        _pendingSoldCount = _state.Sell.Count;
                        _pendingSoldEquipUsed = _state.EquipUsed;
                        _pendingSoldGear = default;
                        if (_state.ListCursor >= 0 && _state.ListCursor < _state.Sell.Count)
                        {
                            var soldEntry = _state.Sell[_state.ListCursor];
                            _pendingSoldGear = GearIdentity.FromShopEntry(in soldEntry);
                        }
                    }
                }
                else if (_wasInSellConfirm)
                {
                    _wasInSellConfirm = false;
                    if (_pendingSoldGear.Valid
                        && (_state.EquipUsed < _pendingSoldEquipUsed
                            || _state.Gil > _pendingSoldGil
                            || _state.Sell.Count < _pendingSoldCount
                            || !HasExactGearAtSlot(_state, _pendingSoldGear)))
                    {
                        marks.RemoveExact(in _pendingSoldGear);
                    }
                    _pendingSoldGear = default;
                }
                if (_state.Sell.Count > 0)
                    marks.ReconcileShopSell(_state);
            }
            else
            {
                _wasInSellConfirm = false;
                _pendingSoldGear = default;
            }
        }

        private static bool HasExactGearAtSlot(ShopState state, GearIdentity gear)
        {
            for (int i = 0; i < state.Sell.Count; i++)
            {
                var e = state.Sell[i];
                if (e.IsEmpty || !e.IsGear) continue;
                var id = GearIdentity.FromShopEntry(in e);
                if (id.Slot == gear.Slot && id.Fingerprint.Equals(gear.Fingerprint))
                    return true;
            }
            return false;
        }

        private void OnRowHover(int localRow)
        {
            if (!_open || _model.QtyModalOpen || _model.DialogModalOpen || _ownModal != OwnModalKind.None || localRow < 0)
            {
                ClearHover();
                return;
            }
            int gameIndex = localRow < _model.Rows.Count ? _model.Rows[localRow].GameIndex : _model.WindowBase + localRow;
            SetHover(gameIndex);
        }

        private void SetHover(int gameIndex)
        {
            if (!_open || _model.QtyModalOpen || _model.DialogModalOpen) return;
            var source = _state.ActiveTab == 1 ? _state.Sell : _state.Buy;
            if (gameIndex < 0 || gameIndex >= source.Count || source[gameIndex].IsEmpty) gameIndex = -1;
            if (gameIndex == _hoveredGameIndex) return;
            _hoveredGameIndex = gameIndex;
            RefreshHover();
        }

        private void ClearHover()
        {
            if (_hoveredGameIndex < 0) return;
            _hoveredGameIndex = -1;
            RefreshHover();
        }

        private void RefreshHover()
        {
            if (!_open || _lastText == null) return;
            _model.Build(_state, _lastText, _hoveredGameIndex, pendingRowTarget: _driver.PendingRowTarget);
            if (_model.Visible) ApplyModel(_lastText, log: false);
        }

        /// <summary>Pumps planned mouse-click scan codes into the game (B29: only while open and not blocked).</summary>
        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (_ownModal != OwnModalKind.None)
            {
                bool stillOpen = _open && s.Save.Valid && !s.World.Battle && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                    && !s.Menus.EscMenu && (s.Menus.MainMask & ShopMask) != 0 && _state.Page == ShopPage.SellList;
                if (!stillOpen) CloseOwnModal();
                else SetOwnModalCapture(host, true);
                return;
            }
            SetOwnModalCapture(host, false);
            if (!_open && !_driver.Busy) { _hadFocusDuringBatch = false; return; }
            if (_driver.SellingBatch)
            {
                if (host.Focused) _hadFocusDuringBatch = true;
                else if (_hadFocusDuringBatch)
                {
                    // Focus lost mid-batch: stop cleanly instead of driving inputs into an unfocused window.
                    _driver.Clear();
                    _hadFocusDuringBatch = false;
                    return;
                }
            }
            else
            {
                _hadFocusDuringBatch = false;
            }
            bool shopMaskUp = _open && s.Save.Valid && !s.World.Battle && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & ShopMask) != 0;
            bool playerActed = !blocked && _driver.Busy && _ignorePlayerActedFrame != Time.frameCount && PlayerActedThisFrame();
            int scan = _driver.NextScan(_state, shopMaskUp, blocked || host.Captured, playerActed, now, out bool quiet);
            if (scan != 0) host.TapUpdates(scan, 2, quiet);
        }

        /// <summary>
        /// Called right before <see cref="GameInput.Poll"/> (from <see cref="GameHost"/>) so:
        /// (1) FFXU's Sell Marked / Sell Favourite modal owns Up/Down/Enter/Esc cleanly;
        /// (2) pressing Confirm on a Favourite row in the weapon-shop Sell list asks first instead of selling directly;
        /// (3) pressing the Sell Marked key (default Z / pad West) opens Sell All Marked confirm;
        /// (4) when Favourites are pinned to the top, keyboard/pad Up/Down walks in displayed order keeping the game's cursor in step.
        /// Returns true while raw directional input should be suppressed for the reordered Sell list.
        /// </summary>
        internal bool SyncPrePoll(GameHost? host, Snapshot? s, bool blocked)
        {
            bool shopOpen = _open && s != null && s.Save.Valid && !s.World.Battle
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu
                && (s.Menus.MainMask & ShopMask) != 0 && _state.Open && _state.Ready;
            if (!shopOpen)
            {
                if (_ownModal != OwnModalKind.None) CloseOwnModal();
                ResetSellNav();
                return false;
            }

            if (_ownModal != OwnModalKind.None)
            {
                SetOwnModalCapture(host, true);
                ResetSellNav();
                ReadOwnModalInput();
                return false;
            }
            SetOwnModalCapture(host, false);

            bool onWeaponSell = !blocked && _state.IsWeaponShop && _state.Page == ShopPage.SellList && !_state.DialogOpen;
            double nowPre = Time.realtimeSinceStartupAsDouble;
            if (_driver.SellingBatch)
            {
                // Withhold Confirm presses during a batch so a fast double-press after modal confirmation never leaks
                // into the game or sells an unconfirmed row; Esc / Cancel / MouseBack / directions still abort cleanly.
                if (GameInput.ConfirmPressedThisFrame())
                {
                    GameInput.WithholdConfirmPress();
                    _ignorePlayerActedFrame = Time.frameCount;
                }
                ResetSellNav();
                return false;
            }
            if (nowPre < _postModalConfirmGraceUntil && GameInput.ConfirmPressedThisFrame())
            {
                GameInput.WithholdConfirmPress();
                _ignorePlayerActedFrame = Time.frameCount;
            }
            if (!onWeaponSell)
            {
                ResetSellNav();
                return false;
            }

            // (1) Sell All Marked hotkey (rebindable FfxuAction.EquipMark, default Z, or pad West).
            if (_model.SellMarkedCount > 0)
            {
                bool keyPressed = FfxuKeys.Pressed(FfxuAction.EquipMark);
                var pad = FfxuKeys.ScreenPad();
                bool padPressed = pad != null && pad.buttonWest.wasPressedThisFrame;
                if (keyPressed || padPressed)
                {
                    if (keyPressed)
                    {
                        int scan = FfxuKeys.ScanOf(FfxuAction.EquipMark);
                        if (scan > 0) GameInput.WithholdUntilReleased(scan);
                    }
                    if (padPressed) GameInput.WithholdPadButtonUntilReleased(0x4000);
                    OpenSellMarkedConfirm();
                    ResetSellNav();
                    return false;
                }
            }

            // (2) Favourite protection: intercept Confirm on a Favourite row so it can't be sold by accident.
            int activeGameIdx = _driver.PendingRowTarget >= 0 ? _driver.PendingRowTarget : _state.ListCursor;
            if (activeGameIdx >= 0 && activeGameIdx < _state.Sell.Count)
            {
                var cur = _state.Sell[activeGameIdx];
                if (!cur.IsEmpty && cur.IsGear && cur.Sellable && !cur.Equipped
                    && EquipmentMarksStore.Current.GetMark(GearIdentity.FromShopEntry(in cur)) == EquipmentMark.Favourite)
                {
                    if (GameInput.ConfirmPressedThisFrame())
                    {
                        GameInput.WithholdConfirmPress();
                        OpenSellFavouriteConfirm(activeGameIdx);
                        ResetSellNav();
                        return false;
                    }
                }
            }

            // (3) Favourites-first directional navigation when display order differs from game order.
            if (!_model.IsReordered || _model.DisplayToGame.Count <= 1)
            {
                ResetSellNav();
                return false;
            }

            if (_driver.PendingRowTarget >= 0 && GameInput.ConfirmPressedThisFrame())
            {
                GameInput.WithholdConfirmPress();
                int target = _driver.PendingRowTarget;
                if (target >= 0 && target < _state.Sell.Count)
                {
                    var e = _state.Sell[target];
                    if (e.Sellable && !e.Equipped && EquipmentMarksStore.Current.GetMark(GearIdentity.FromShopEntry(in e)) == EquipmentMark.Favourite)
                        OpenSellFavouriteConfirm(target);
                    else
                    {
                        _ignorePlayerActedFrame = Time.frameCount;
                        _driver.ClickRow(target, allowConfirm: true, _state, Time.realtimeSinceStartupAsDouble);
                    }
                }
                return true;
            }

            var held = GameInput.ReadHeldDirection();
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_sellNavActive)
            {
                _sellNavActive = true;
                _sellNavRepeat.Reset();
                _sellNavWaitRelease = held != MenuNavDirection.None;
            }
            if (_sellNavWaitRelease)
            {
                if (held == MenuNavDirection.None) _sellNavWaitRelease = false;
                return true;
            }

            var step = MenuLayoutNav.StepRepeat(ref _sellNavRepeat, held, now);
            if (step == MenuNavDirection.Up || step == MenuNavDirection.Down)
            {
                int curGame = _driver.PendingRowTarget >= 0 ? _driver.PendingRowTarget : _state.ListCursor;
                int curDisp = (curGame >= 0 && curGame < _model.GameToDisplay.Count) ? _model.GameToDisplay[curGame] : 0;
                int nextDisp = step == MenuNavDirection.Up ? Math.Max(0, curDisp - 1) : Math.Min(_model.DisplayToGame.Count - 1, curDisp + 1);
                if (nextDisp != curDisp)
                {
                    int targetGame = _model.DisplayToGame[nextDisp];
                    _ignorePlayerActedFrame = Time.frameCount;
                    _driver.ClickRow(targetGame, allowConfirm: false, _state, now);
                }
            }
            return true;
        }

        private void ResetSellNav()
        {
            _sellNavActive = false;
            _sellNavWaitRelease = false;
            _sellNavRepeat.Reset();
        }

        private void SetOwnModalCapture(GameHost? host, bool capture)
        {
            if (capture && host != null)
            {
                if (_capturedHost != host)
                {
                    _capturedHost?.Capture(_ownModalOwner, false);
                    _capturedHost = host;
                    host.Capture(_ownModalOwner, true);
                }
            }
            else if (_capturedHost != null)
            {
                _capturedHost.Capture(_ownModalOwner, false);
                _capturedHost = null;
            }
        }

        private void ReadOwnModalInput()
        {
            var kb = FfxuKeys.ScreenKeyboard();
            var pad = FfxuKeys.ScreenPad();
            var heldDir = GameInput.ReadHeldDirection();
            bool dirEdge = heldDir != _ownModalLastDir;
            _ownModalLastDir = heldDir;
            bool up = (dirEdge && heldDir == MenuNavDirection.Up)
                || (kb != null && kb.upArrowKey.wasPressedThisFrame)
                || (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame));
            bool down = (dirEdge && heldDir == MenuNavDirection.Down)
                || (kb != null && kb.downArrowKey.wasPressedThisFrame)
                || (pad != null && (pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame));
            bool confirm = GameInput.ConfirmPressedThisFrame()
                || (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame))
                || (pad != null && pad.buttonSouth.wasPressedThisFrame);
            bool cancel = PcMenuRouting.MouseBack
                || (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame))
                || (pad != null && pad.buttonEast.wasPressedThisFrame);

            if (up || down)
            {
                _ownModalCursor = _ownModalCursor == 0 ? 1 : 0;
                RefreshOwnModalDom();
            }
            else if (cancel)
            {
                GameInput.WithholdUntilReleased(0x01); // Esc
                GameInput.WithholdUntilReleased(0x2d); // X
                GameInput.WithholdPadButtonUntilReleased(0x2000); // East
                _ignorePlayerActedFrame = Time.frameCount;
                AnswerOwnModal(false);
            }
            else if (confirm)
            {
                GameInput.WithholdConfirmPress();
                _ignorePlayerActedFrame = Time.frameCount;
                AnswerOwnModal(_ownModalCursor == 0);
            }
        }

        private void OpenSellMarkedConfirm()
        {
            if (!_open || !_state.IsWeaponShop || _state.Page != ShopPage.SellList || _state.DialogOpen
                || _driver.SellingBatch || _model.SellMarkedCount <= 0)
                return;
            ClearHover();
            _confirmedBatchTargets.Clear();
            var marks = EquipmentMarksStore.Current;
            long gil = 0;
            for (int i = 0; i < _state.Sell.Count; i++)
            {
                var e = _state.Sell[i];
                if (!ShopModel.CanSellMarked(in e, marks)) continue;
                var id = GearIdentity.FromShopEntry(in e);
                if (!id.Valid) continue;
                _confirmedBatchTargets.Add(id);
                if (e.Price > 0) gil += e.Price;
            }
            if (_confirmedBatchTargets.Count == 0) return;
            _pendingBatchCount = _confirmedBatchTargets.Count;
            long after = (long)_state.Gil + gil;
            string noun = _pendingBatchCount == 1 ? "item" : "items";
            _ownModal = OwnModalKind.SellMarked;
            _ownModalCursor = 1; // default No
            _ownModalLastDir = GameInput.ReadHeldDirection();
            _ownModalPrompt = $"Sell all {_pendingBatchCount} marked {noun}?";
            _ownModalSummary = string.Format(CultureInfo.InvariantCulture,
                "+{0:N0} Gil   (Gil: {1:N0} → {2:N0})\nEquipped gear and favourites are kept.",
                gil, _state.Gil, after);
            RefreshOwnModalDom();
        }

        private void OpenSellFavouriteConfirm(int gameIndex)
        {
            if (!_open || !_state.IsWeaponShop || _state.Page != ShopPage.SellList || _state.DialogOpen
                || gameIndex < 0 || gameIndex >= _state.Sell.Count)
                return;
            var e = _state.Sell[gameIndex];
            if (e.IsEmpty || !e.IsGear || !e.Sellable || e.Equipped) return;
            ClearHover();
            _pendingFavouriteGear = GearIdentity.FromShopEntry(in e);
            string name = _lastText != null ? ShopModel.EntryName(in e, _lastText) : _model.SelectedTitle;
            long after = (long)_state.Gil + e.Price;
            _ownModal = OwnModalKind.SellFavourite;
            _ownModalCursor = 1; // default No so a mashed Confirm never sells a favourite
            _ownModalLastDir = GameInput.ReadHeldDirection();
            _ownModalPrompt = $"Sell favourite \"{name}\"?";
            _ownModalSummary = string.Format(CultureInfo.InvariantCulture,
                "Marked as a favourite  ·  +{0:N0} Gil   (Gil: {1:N0} → {2:N0})",
                e.Price, _state.Gil, after);
            RefreshOwnModalDom();
        }

        private void CloseOwnModal()
        {
            _ownModal = OwnModalKind.None;
            _ownModalPrompt = "";
            _ownModalSummary = "";
            _ownModalLastDir = MenuNavDirection.None;
            _pendingFavouriteGear = default;
            _pendingBatchCount = 0;
            SetOwnModalCapture(null, false);
            RefreshOwnModalDom();
        }

        private void AnswerOwnModal(bool yes)
        {
            var kind = _ownModal;
            var favGear = _pendingFavouriteGear;
            int planned = _pendingBatchCount;
            CloseOwnModal();
            double now = Time.realtimeSinceStartupAsDouble;
            _postModalConfirmGraceUntil = now + 0.25;
            if (!yes || !_open || _state.Page != ShopPage.SellList)
            {
                _confirmedBatchTargets.Clear();
                return;
            }
            if (kind == OwnModalKind.SellMarked && _confirmedBatchTargets.Count > 0)
            {
                var snapshot = new List<GearIdentity>(_confirmedBatchTargets);
                _driver.StartSellBatch(
                    s => PickNextConfirmedForSaleEntry(s, snapshot),
                    (s, idx) => IsConfirmedForSaleEntry(s, idx, snapshot),
                    Math.Max(1, planned), _state, now);
                Debug.Log($"ffx: shop: sell-all marked started ({planned} items)");
            }
            else if (kind == OwnModalKind.SellFavourite && favGear.Valid)
            {
                _driver.StartSellBatch(
                    s => FindExactGearEntry(s, favGear),
                    (s, idx) => IsExactGearEntry(s, idx, favGear),
                    1, _state, now);
                Debug.Log($"ffx: shop: confirmed favourite sale (slot {favGear.Slot})");
            }
        }

        private static bool MatchesConfirmedList(in GearIdentity id, List<GearIdentity> confirmed)
        {
            for (int k = 0; k < confirmed.Count; k++)
                if (confirmed[k].Slot == id.Slot && confirmed[k].Fingerprint.Equals(id.Fingerprint))
                    return true;
            return false;
        }

        private static bool IsConfirmedForSaleEntry(ShopState s, int idx, List<GearIdentity> confirmed)
        {
            if (idx < 0 || idx >= s.Sell.Count) return false;
            var e = s.Sell[idx];
            var store = EquipmentMarksStore.Current;
            if (!ShopModel.CanSellMarked(in e, store)) return false;
            var id = GearIdentity.FromShopEntry(in e);
            return id.Valid && MatchesConfirmedList(in id, confirmed);
        }

        private static int PickNextConfirmedForSaleEntry(ShopState s, List<GearIdentity> confirmed)
        {
            var store = EquipmentMarksStore.Current;
            store.ReconcileShopSell(s);
            int best = -1;
            int bestDist = int.MaxValue;
            int cur = s.ListCursor >= 0 ? s.ListCursor : 0;
            for (int i = 0; i < s.Sell.Count; i++)
            {
                if (!IsConfirmedForSaleEntry(s, i, confirmed)) continue;
                int dist = Math.Abs(i - cur);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = i;
                }
            }
            return best;
        }

        private static bool IsExactGearEntry(ShopState s, int idx, GearIdentity target)
        {
            if (idx < 0 || idx >= s.Sell.Count) return false;
            var e = s.Sell[idx];
            if (e.IsEmpty || !e.IsGear || !e.Sellable || e.Equipped) return false;
            var id = GearIdentity.FromShopEntry(in e);
            return id.Slot == target.Slot && id.Fingerprint.Equals(target.Fingerprint);
        }

        private static int FindExactGearEntry(ShopState s, GearIdentity target)
        {
            for (int i = 0; i < s.Sell.Count; i++)
                if (IsExactGearEntry(s, i, target)) return i;
            return -1;
        }

        private void RefreshOwnModalDom()
        {
            if (!_open) return;
            bool ownOpen = _ownModal != OwnModalKind.None;
            bool anyModal = ownOpen || _model.QtyModalOpen || _model.DialogModalOpen;
            Ui.Show(_modalScrim, anyModal);
            Ui.Show(_qtyCard, !ownOpen && _model.QtyModalOpen);
            Ui.Show(_dialogCard, ownOpen || (!_model.QtyModalOpen && _model.DialogModalOpen));
            if (ownOpen)
            {
                Ui.Text(_dialogPrompt, _ownModalPrompt);
                Ui.Show(_dialogSummary, _ownModalSummary.Length > 0);
                Ui.Text(_dialogSummary, _ownModalSummary);
                Ui.Show(_dialogNo, true);
                if (_dialogYes.text != "Yes") _dialogYes.text = "Yes";
                if (_dialogNo.text != "No") _dialogNo.text = "No";
                _dialogYes.EnableInClassList("shop-modal-btn-selected", GameYesNo.Selected(true, _ownModalCursor));
                _dialogNo.EnableInClassList("shop-modal-btn-selected", GameYesNo.Selected(false, _ownModalCursor));
                Ui.Hint(_dialogHint, DialogSelectHint);
            }
        }

        /// <summary>Lane B509: the footer's and the help line's templates while a marked batch sells.</summary>
        private void BuildBatchHints()
        {
            int sold = _driver.BatchSoldCount, total = _driver.BatchTotalPlanned;
            if (_batchHint.Length > 0 && sold == _batchHintSold && total == _batchHintTotal) return;
            _batchHintSold = sold;
            _batchHintTotal = total;
            _batchHint = $"Selling marked gear ({sold}/{total})  ·  [Back] cancel";
            _batchHelp = $"Selling marked gear ({sold}/{total})… press [Back] to cancel.";
        }

        private void Hide(uint gil)
        {
            if (_open)
            {
                _open = false;
                _hoveredGameIndex = -1;
                _lastTab = -1;
                _lastCursor = -1;
                _lastText = null;
                _wasInSellConfirm = false;
                _pendingSoldGear = default;
                CloseOwnModal();
                ResetSellNav();
                _driver.Clear();
                Ui.Show(_modalScrim, false);
                Ui.Show(_layer, false);
                if (_wasOpenLogged)
                {
                    _wasOpenLogged = false;
                    _lastChangeKey = 0;
                    Debug.Log($"ffx: shop: closed gil={gil}");
                }
            }
        }

        private void ApplyModel(IShopTextResolver text, bool log = true)
        {
            _open = true;
            Ui.Show(_layer, true);

            if (log)
            {
                ulong key = ShopModel.ChangeKey(_state);
                if (!_wasOpenLogged || key != _lastChangeKey)
                {
                    _wasOpenLogged = true;
                    _lastChangeKey = key;
                    Debug.Log($"ffx: shop: {ShopModel.DescribeChange(_state, text)}");
                }
            }

            Ui.Text(_title, _model.Title);
            bool hasRatio = _model.RatioBadge.Length > 0;
            Ui.Show(_ratioBadge, hasRatio);
            if (hasRatio) Ui.Text(_ratioBadge, _model.RatioBadge);

            for (int i = 0; i < 3; i++)
            {
                if (_tabButtons[i].text != _model.TabLabels[i]) _tabButtons[i].text = _model.TabLabels[i];
                bool active = i == _model.ActiveTab && (_model.ListFocused || _model.CommandFocused);
                bool focused = _model.CommandFocused && i == _model.CommandCursor;
                _tabButtons[i].EnableInClassList("shop-tab-active", active);
                _tabButtons[i].EnableInClassList("shop-tab-focused", focused);
            }

            bool hasEquipSlots = _model.EquipSlotsText.Length > 0;
            Ui.Show(_equipSlots, hasEquipSlots);
            if (hasEquipSlots) Ui.Text(_equipSlots, _model.EquipSlotsText);
            Ui.Text(_gil, _model.GilText);

            Ui.Text(_colLeft, _model.ColumnHeaderLeft);
            Ui.Text(_colRight, _model.ColumnHeaderRight);

            Ui.Show(_moreAbove, _model.AboveCount > 0);
            if (_model.AboveCount > 0) Ui.Text(_moreAbove, $"▲ {_model.AboveCount} more");
            Ui.Show(_moreBelow, _model.BelowCount > 0);
            if (_model.BelowCount > 0) Ui.Text(_moreBelow, $"▼ {_model.BelowCount} more");

            _rowIcons.Clear();
            bool anyIcon = false;
            if (!_model.IsWeaponShop)
            {
                for (int i = 0; i < _model.RowItemIds.Count; i++)
                {
                    int icon = ItemIcons.IconOf(_model.RowItemIds[i]);
                    _rowIcons.Add(icon);
                    if (icon >= 0) anyIcon = true;
                }
            }
            _rowList.SetColumns(_model.Columns);
            _rowList.Base = _model.WindowBase;
            _rowList.Total = _model.TotalEntries;
            int scope = (_model.IsWeaponShop ? 0x10000 : 0) | (_model.ActiveTab << 12) | _model.WindowBase;
            _rowList.Present(_model.RowLabels, _model.WindowCursor, scope, _model.RowEnabled, _onRowClick,
                _model.RowCounts, _model.RowGreyed, anyIcon ? _rowIcons : null, _model.RowMarks);

            bool empty = _model.RowLabels.Count == 0;
            Ui.Show(_emptyList, empty);
            if (empty) Ui.Text(_emptyList, _model.EmptyListText);

            // Selection detail pane.
            Ui.Show(_detailTop, _model.HasSelection);
            if (_model.HasSelection)
            {
                Ui.Text(_selTitle, _model.SelectedTitle);
                Ui.Text(_selMeta, _model.SelectedMeta);
                bool hasWarn = _model.SelectedWarning.Length > 0;
                Ui.Show(_selWarn, hasWarn);
                if (hasWarn) Ui.Text(_selWarn, _model.SelectedWarning);
                ApplyCompare(_model.Compare);
            }
            else
            {
                Ui.Show(_compareBox, false);
            }

            if (_actionBtn.text != _model.ActionButtonLabel) _actionBtn.text = _model.ActionButtonLabel;
            _actionBtn.SetEnabled(_model.CanConfirmSelected && !_driver.SellingBatch);

            bool showSellMarked = _model.IsWeaponShop && _model.ActiveTab == 1;
            Ui.Show(_sellMarkedBtn, showSellMarked);
            if (_driver.SellingBatch) BuildBatchHints();
            if (showSellMarked)
            {
                string sellMarkedText = _model.SellMarkedCount > 0
                    ? string.Format(CultureInfo.InvariantCulture, "Sell Marked ({0})", _model.SellMarkedCount)
                    : "Sell Marked";
                if (_sellMarkedBtn.text != sellMarkedText) _sellMarkedBtn.text = sellMarkedText;
                _sellMarkedBtn.SetEnabled(_model.SellMarkedCount > 0 && _model.Page == ShopPage.SellList && !_driver.SellingBatch);
                if (_driver.SellingBatch) Ui.Hint(_hint, _batchHint);
                else
                {
                    int marked = _model.SellMarkedCount;
                    if (marked > 0)
                    {
                        if (marked != _sellMarkedHintCount)
                        {
                            _sellMarkedHintCount = marked;
                            _sellMarkedHint = $"Click to select  ·  [Confirm] confirm  ·  [Mark] Sell Marked ({marked})  ·  [Back] back";
                        }
                        Ui.Hint(_hint, _sellMarkedHint);
                    }
                    else Ui.Hint(_hint, ShopHint);
                }
            }
            else
            {
                Ui.Hint(_hint, ShopHint);
            }

            // the footer's help line: the game's help text while it has one, FFXU's own line otherwise (a hint template)
            if (_driver.SellingBatch) Ui.Hint(_help, _batchHelp);
            else Ui.Text(_help, _model.HelpText.Length > 0
                ? _model.HelpText
                : (_model.CommandFocused ? "Choose Buy, Sell, or Exit." : "Select an item to inspect or confirm."));

            // Modals.
            if (_ownModal != OwnModalKind.None)
            {
                RefreshOwnModalDom();
                return;
            }
            bool anyModal = _model.QtyModalOpen || _model.DialogModalOpen;
            Ui.Show(_modalScrim, anyModal);
            Ui.Show(_qtyCard, _model.QtyModalOpen);
            Ui.Show(_dialogCard, !_model.QtyModalOpen && _model.DialogModalOpen);

            if (_model.QtyModalOpen)
            {
                Ui.Text(_qtyTitle, _model.QtyTitle);
                Ui.Text(_qtyUnit, _model.QtyUnitText);
                Ui.Text(_qtyValue, _model.QtyValueText);
                Ui.Text(_qtyHeld, _model.QtyHeldText);
                Ui.Text(_qtyTotal, _model.QtyTotalText);
                Ui.Text(_qtyGilAfter, _model.QtyGilAfterText);
                _qtyMinus10.SetEnabled(_model.CanDecreaseQty);
                _qtyMinus1.SetEnabled(_model.CanDecreaseQty);
                _qtyPlus1.SetEnabled(_model.CanIncreaseQty);
                _qtyPlus10.SetEnabled(_model.CanIncreaseQty);
            }
            else if (_model.DialogModalOpen)
            {
                Ui.Text(_dialogPrompt, _model.DialogPrompt);
                bool hasSummary = _model.DialogSummary.Length > 0;
                Ui.Show(_dialogSummary, hasSummary);
                if (hasSummary) Ui.Text(_dialogSummary, _model.DialogSummary);

                if (_model.DialogIsYesNo)
                {
                    Ui.Show(_dialogNo, true);
                    if (_dialogYes.text != _model.DialogYesLabel) _dialogYes.text = _model.DialogYesLabel;
                    if (_dialogNo.text != _model.DialogNoLabel) _dialogNo.text = _model.DialogNoLabel;
                    _dialogYes.EnableInClassList("shop-modal-btn-selected", GameYesNo.Selected(true, _model.DialogCursor));
                    _dialogNo.EnableInClassList("shop-modal-btn-selected", GameYesNo.Selected(false, _model.DialogCursor));
                    Ui.Hint(_dialogHint, DialogSelectHint);
                }
                else
                {
                    Ui.Show(_dialogNo, false);
                    if (_dialogYes.text != "OK") _dialogYes.text = "OK";
                    _dialogYes.EnableInClassList("shop-modal-btn-selected", true);
                    Ui.Hint(_dialogHint, "[Confirm] / [Back] Close");
                }
            }
        }

        private void ApplyCompare(ShopGearCompare cmp)
        {
            Ui.Show(_compareBox, cmp.Valid);
            if (!cmp.Valid) return;

            string kind = cmp.IsArmor ? "Armour" : "Weapon";
            string ownerText = cmp.OwnerName.Length > 0 ? $"Compare ({cmp.OwnerName} · {kind})" : $"Compare ({kind})";
            Ui.Text(_cmpOwner, ownerText);

            string note = cmp.OnWorn
                ? "Currently equipped"
                : (!cmp.OwnerInParty ? "Not in party yet" : "");
            Ui.Show(_cmpNote, note.Length > 0);
            if (note.Length > 0) Ui.Text(_cmpNote, note);

            Ui.Text(_wornName, cmp.WornName);
            Ui.Text(_selGearName, cmp.SelectedName);

            bool showWeaponStats = !cmp.IsArmor;
            Ui.Show(_wornStats, showWeaponStats && cmp.HasWorn);
            if (showWeaponStats && cmp.HasWorn)
                Ui.Text(_wornStats, $"Pow {cmp.WornPower}  ·  Crit {cmp.WornCrit}%");

            Ui.Show(_selGearStats, showWeaponStats);
            if (showWeaponStats)
            {
                string powDelta = cmp.HasWorn && !cmp.OnWorn && cmp.SelectedPower != cmp.WornPower
                    ? $" ({(cmp.SelectedPower > cmp.WornPower ? "+" : "")}{cmp.SelectedPower - cmp.WornPower})"
                    : "";
                string critDelta = cmp.HasWorn && !cmp.OnWorn && cmp.SelectedCrit != cmp.WornCrit
                    ? $" ({(cmp.SelectedCrit > cmp.WornCrit ? "+" : "")}{cmp.SelectedCrit - cmp.WornCrit}%)"
                    : "";
                Ui.Text(_selGearStats, $"Pow {cmp.SelectedPower}{powDelta}  ·  Crit {cmp.SelectedCrit}%{critDelta}");
            }

            bool hasWornFormula = showWeaponStats && !string.IsNullOrEmpty(cmp.WornFormulaText);
            Ui.Show(_wornFormula, hasWornFormula);
            if (hasWornFormula) Ui.Text(_wornFormula, cmp.WornFormulaText!);

            bool hasSelFormula = showWeaponStats && !string.IsNullOrEmpty(cmp.SelectedFormulaText);
            Ui.Show(_selGearFormula, hasSelFormula);
            if (hasSelFormula) Ui.Text(_selGearFormula, cmp.SelectedFormulaText!);

            for (int i = 0; i < ShopGearCompare.MaxSlots; i++)
            {
                ApplyAbilityCell(_wornAbilities[i], cmp.WornCells[i]);
                ApplyAbilityCell(_selAbilities[i], cmp.SelectedCells[i]);
            }
        }

        private static void ApplyAbilityCell(Label label, in ShopAbilityCell cell)
        {
            bool show = cell.Mark != ShopAbilityMark.NoSlot;
            Ui.Show(label, show);
            if (!show) return;

            string prefix = cell.Mark switch
            {
                ShopAbilityMark.Added => "+ ",
                ShopAbilityMark.Dropped => "− ",
                _ => "· ",
            };
            Ui.Text(label, cell.Mark == ShopAbilityMark.EmptySlot ? cell.Name : prefix + cell.Name);
            label.EnableInClassList("shop-ability-empty", cell.Mark == ShopAbilityMark.EmptySlot);
            label.EnableInClassList("shop-ability-added", cell.Mark == ShopAbilityMark.Added);
            label.EnableInClassList("shop-ability-dropped", cell.Mark == ShopAbilityMark.Dropped);
        }

        // ---- UI Event Handlers ----
        private void OnTabClick(int tab)
        {
            if (!_open || _ownModal != OwnModalKind.None) return;
            if (_driver.SellingBatch) { _driver.Clear(); return; }
            ClearHover();
            double now = Time.realtimeSinceStartupAsDouble;
            if (tab == 2) _driver.ExitShop(_state, now);
            else _driver.SwitchTab(tab, _state, now);
        }

        private void OnRowClick(int localRow, bool allowConfirm)
        {
            if (!_open || _model.QtyModalOpen || _model.DialogModalOpen || _ownModal != OwnModalKind.None || _driver.SellingBatch) return;
            ClearHover();
            int gameIndex = localRow >= 0 && localRow < _model.Rows.Count ? _model.Rows[localRow].GameIndex : _model.WindowBase + localRow;
            if (allowConfirm && _state.IsWeaponShop && _state.Page == ShopPage.SellList
                && _state.ListCursor == gameIndex && gameIndex >= 0 && gameIndex < _state.Sell.Count)
            {
                var e = _state.Sell[gameIndex];
                if (!e.IsEmpty && e.IsGear && e.Sellable && !e.Equipped
                    && EquipmentMarksStore.Current.GetMark(GearIdentity.FromShopEntry(in e)) == EquipmentMark.Favourite)
                {
                    OpenSellFavouriteConfirm(gameIndex);
                    return;
                }
            }
            _driver.ClickRow(gameIndex, allowConfirm, _state, Time.realtimeSinceStartupAsDouble, jump: true);
        }

        private void OnActionClick()
        {
            if (!_open || !_model.CanConfirmSelected || _ownModal != OwnModalKind.None || _driver.SellingBatch) return;
            ClearHover();
            if (_state.IsWeaponShop && _state.Page == ShopPage.SellList && _model.SelectedIsFavourite && _model.SelectedIsSellable)
            {
                OpenSellFavouriteConfirm(_state.ListCursor);
                return;
            }
            _driver.ConfirmSelected(_state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnQtyTap(int scan)
        {
            if (!_open || !_model.QtyModalOpen) return;
            _driver.TapOnPage(scan, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnDialogClick(bool yes)
        {
            if (!_open) return;
            if (_ownModal != OwnModalKind.None)
            {
                AnswerOwnModal(yes);
                return;
            }
            if (!_model.DialogModalOpen) return;
            if (_driver.SellingBatch)
            {
                if (yes) return; // never hijack an active SellBatch with a double-click on Yes
                _driver.Clear();
                _driver.AnswerDialog(false, _state, Time.realtimeSinceStartupAsDouble);
                return;
            }
            _driver.AnswerDialog(yes, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnListWheel(WheelEvent e)
        {
            if (!_open || _model.QtyModalOpen || _model.DialogModalOpen || _ownModal != OwnModalKind.None || _driver.SellingBatch) return;
            if (_state.Page != ShopPage.BuyList && _state.Page != ShopPage.SellList) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastWheelAt < 0.08) return;
            _lastWheelAt = now;
            ClearHover();
            int dir = e.delta.y > 0.01f ? 1 : (e.delta.y < -0.01f ? -1 : 0);
            if (dir == 0) return;
            if (_model.IsReordered && _model.DisplayToGame.Count > 1)
            {
                int curGame = _driver.PendingRowTarget >= 0 ? _driver.PendingRowTarget : _state.ListCursor;
                int curDisp = (curGame >= 0 && curGame < _model.GameToDisplay.Count) ? _model.GameToDisplay[curGame] : 0;
                int nextDisp = Math.Clamp(curDisp + dir, 0, _model.DisplayToGame.Count - 1);
                if (nextDisp != curDisp)
                    _driver.ClickRow(_model.DisplayToGame[nextDisp], allowConfirm: false, _state, now);
            }
            else
            {
                _driver.TapOnPage(dir > 0 ? ShopDriver.ScanDown : ShopDriver.ScanUp, _state, now);
            }
            e.StopPropagation();
        }

        private void OnModalWheel(WheelEvent e)
        {
            if (!_open || !_model.QtyModalOpen) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastWheelAt < 0.08) return;
            _lastWheelAt = now;
            if (e.delta.y < -0.01f && _model.CanIncreaseQty)
            {
                _driver.TapOnPage(ShopDriver.ScanRight, _state, now);
                e.StopPropagation();
            }
            else if (e.delta.y > 0.01f && _model.CanDecreaseQty)
            {
                _driver.TapOnPage(ShopDriver.ScanLeft, _state, now);
                e.StopPropagation();
            }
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
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone))
                return true;
            return false;
        }

        // ---- Self-test helpers (direct click triggers matching real pointer callbacks) ----
        internal void ClickTabForTest(int tab) => OnTabClick(tab);
        internal void ClickRowForTest(int localRow)
        {
            bool greyed = localRow >= 0 && localRow < _model.RowGreyed.Count && _model.RowGreyed[localRow];
            OnRowClick(localRow, !greyed);
        }
        internal void ClickActionForTest() => OnActionClick();
        internal void ClickSellMarkedForTest() => OpenSellMarkedConfirm();
        internal void ConfirmOwnModalForTest(bool yes) => AnswerOwnModal(yes);
        internal void ClickQtyForTest(int scan) => OnQtyTap(scan);
        internal void ClickDialogForTest(bool yes) => OnDialogClick(yes);

        private sealed class UiTextAdapter : IShopTextResolver
        {
            private UiText? _text;
            private Snapshot? _snapshot;

            internal void Bind(UiText text, Snapshot snapshot)
            {
                _text = text;
                _snapshot = snapshot;
            }

            public string Kernel(int id) => _text != null ? _text.Kernel(id) : "";
            public string KernelHelp(int id) => _text != null ? _text.KernelHelp(id) : "";
            public string GearName(long record) => _text != null ? _text.GearName(record) : "";
            public string Member(int index) => _text != null && _snapshot != null ? _text.Member(_snapshot, index) : $"#{index}";
            public string Raw(byte[] bytes) => _text != null ? _text.Raw(bytes) : "";
        }
    }
}
