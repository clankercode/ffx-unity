#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Equipment (<c>MainMask</c> bit 4, lane B153): full equipment screen with member strip (L1/R1),
    /// Weapon/Armour slot cards with auto-abilities and empty slots, scrollable gear list in game order, lane B80's
    /// <see cref="GearCompareModel"/> comparison pane, exact stat preview deltas, hover-only compare preview,
    /// HP/MP drop confirmation modal, and B29-compliant input driving via <see cref="EquipmentDriver"/>.
    /// </summary>
    internal sealed class EquipmentPage : IFieldMenuPage, IDisposable
    {
        private const float StickDeadzone = 0.55f;
        private const byte TapMaskUp = 0x01;
        private const byte TapMaskDown = 0x02;
        private const byte TapMaskConfirm = 0x04;
        private const byte TapMaskCancel = 0x08;
        private const byte TapMaskShoulder = 0x10;
        private const byte TapMaskNav = TapMaskUp | TapMaskDown | TapMaskConfirm | TapMaskShoulder;
        private const byte TapMaskAll = TapMaskNav | TapMaskCancel;

        public int Bit => 4;
        public string Title => "Equipment";
        public bool Open => _open;
        public MenuList? Rows => null;
        /// <summary>Lane B150: Equipment draws its own member strip (L1/R1), so it embeds none of the picker's.</summary>
        public VisualElement? StripHost => null;
        public bool HasOwnBackButton => true;

        private readonly VisualElement _layer, _panel;
        private readonly Label _title, _inventoryBadge, _help, _hint;
        private readonly Label _l1Hint, _r1Hint;
        private readonly Button _backButton;
        private readonly Button[] _memberButtons = new Button[EquipmentState.MaxPlayers];

        // Member stats card.
        private readonly Label _memberName, _memberHp, _memberMp;
        private readonly StatSlot[] _statSlots = new StatSlot[EquipmentModel.StatRowCount];

        // Weapon & Armour slot cards.
        private readonly SlotCard[] _slotCards = new SlotCard[2];

        // Gear list pane.
        private readonly VisualElement _listCard, _listContentRow, _listHost;
        private readonly MenuScrollBar _listScrollBar;
        private readonly Label _listHeading, _listCounter, _moreAbove, _moreBelow, _emptyList;
        private readonly GearRowSlot[] _rowSlots = new GearRowSlot[EquipmentModel.MaxVisibleRows];
        private const float GearRowLinePixels = 37f;

        // B80 comparison pane.
        private readonly VisualElement _compareBox;
        private readonly Label _compareTag, _compareBadge, _compareWornHead, _compareSelHead;
        private readonly Label _compareWornName, _compareSelName, _compareOnWorn, _compareStats, _compareFormula;
        private readonly Label[] _compareWornRows = new Label[GearCompareModel.Rows];
        private readonly Label[] _compareSelRows = new Label[GearCompareModel.Rows];

        // B182: the highlighted piece in 3D, lower right beside the comparison.
        private readonly EquipmentPreview _preview;

        // HP/MP drop confirmation modal.
        private readonly VisualElement _modalScrim, _dialogCard;
        private readonly Label _dialogPrompt;
        private readonly Button _dialogYes, _dialogNo;

        private readonly EquipmentState _state = new EquipmentState();
        private readonly EquipmentModel _model = new EquipmentModel();
        private readonly EquipmentDriver _driver = new EquipmentDriver();
        private readonly UiTextAdapter _textAdapter = new UiTextAdapter();
        private IEquipmentTextResolver? _stagedText;

        private byte[] _buffer = Array.Empty<byte>();
        private bool _open;
        private bool _wasOpenLogged;
        private bool _hasChangeKey;
        private ulong _lastChangeKey;
        private int _hoveredGameIndex = -1;
        private int _scrollOffset = -1;
        // lane B509: the page the page key last showed: the rows the window had, the row its walk goes to, and
        // whether that walk is under way. -1 rows: no page is shown (the window follows the cursor, or the player's
        // scroll). The page stays until the cursor moves by other input, the window's rows change, or the walk ends
        // short of its row.
        private int _pageRows = -1, _pageTarget = -1;
        private bool _pageWalking;
        private short _lastGameCursor = -1;
        private byte _lastAltMode;
        private byte _lastPlayer = 0xff;
        private bool _lastListOpen;
        private bool _headerCompact;
        private GameHost? _lastHost;
        private byte _ownedTapMask;
        internal const float CompactHeaderWidth = 960f;
        /// <summary>Review of lane B435: from this many letters an ability cell's name is set smaller
        /// (<c>equip-slot-ab-long</c>): the game's longest, the French "Déf physique/magique +10/20 %", needs 195 px where
        /// half a card has 180 at UI 150 %; every other name of the five languages has 19 letters or fewer.</summary>
        internal const int LongAbilityName = 20;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        internal EquipmentState State => _state;
        internal EquipmentModel Model => _model;
        internal EquipmentDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains("equip-classic");
        internal Button BackButton => _backButton;
        internal VisualElement SlotElement(int slot) => _slotCards[slot].Root;
        internal VisualElement RowElement(int visibleSlot) => _rowSlots[visibleSlot].Root;
        internal Button RowMarkToggle(int visibleSlot) => _rowSlots[visibleSlot].MarkToggle;
        internal Button MemberElement(int index) => _memberButtons[index];
        internal Button DialogButton(bool yes) => yes ? _dialogYes : _dialogNo;
        internal int HoveredGameIndex => _hoveredGameIndex;
        internal EquipmentPreview Preview => _preview;

        internal EquipmentPage(VisualElement safe, Ui? ui)
        {
            _layer = new VisualElement { name = "equipment-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("equip-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-equipment");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            // Prevent UI Toolkit built-in focus navigation from colliding with FFX's direct keyboard/pad controls.
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "equipment-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("equip-panel");
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _panel.RegisterCallback<GeometryChangedEvent>(e => SyncHeaderDensity(e.newRect.width));

            // ---- Header ----
            var header = new VisualElement { name = "equip-header" };
            header.AddToClassList("equip-header");
            _panel.Add(header);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("equip-title-group");
            header.Add(titleGroup);
            _title = Ui.Label(titleGroup, "equip-title", "Equipment");
            _inventoryBadge = Ui.Label(titleGroup, "equip-inv-badge", "");

            var strip = new VisualElement { name = "equip-member-strip" };
            strip.AddToClassList("equip-member-strip");
            header.Add(strip);
            _l1Hint = Ui.Label(strip, "equip-shoulder-hint", "L1");
            for (int i = 0; i < EquipmentState.MaxPlayers; i++)
            {
                int pos = i;
                var btn = new Button(() => OnMemberClick(pos))
                {
                    name = "equip-member-" + i,
                    text = "",
                    focusable = false,
                };
                btn.AddToClassList("equip-member-pill");
                Ui.Show(btn, false);
                strip.Add(btn);
                _memberButtons[i] = btn;
            }
            _r1Hint = Ui.Label(strip, "equip-shoulder-hint", "R1");

            _backButton = new Button(OnBackClick)
            {
                name = "equip-back-btn",
                text = "Back",
                focusable = false,
            };
            _backButton.AddToClassList("equip-back-btn");
            header.Add(_backButton);

            // ---- Two-column Body ----
            var body = new VisualElement { name = "equip-body" };
            body.AddToClassList("equip-body");
            _panel.Add(body);

            // Left column: Member Status + Weapon/Armour slots.
            var leftCol = new VisualElement { name = "equip-left-col" };
            leftCol.AddToClassList("equip-left-col");
            body.Add(leftCol);

            var memberCard = new VisualElement { name = "equip-member-card" };
            memberCard.AddToClassList("equip-card");
            memberCard.AddToClassList("equip-member-card");
            leftCol.Add(memberCard);

            var memberHead = new VisualElement();
            memberHead.AddToClassList("equip-member-head");
            memberCard.Add(memberHead);
            _memberName = Ui.Label(memberHead, "equip-member-name", "");
            var vitals = new VisualElement();
            vitals.AddToClassList("equip-vitals");
            memberHead.Add(vitals);
            _memberHp = Ui.Label(vitals, "equip-vital-hp", "");
            _memberMp = Ui.Label(vitals, "equip-vital-mp", "");

            var statsGrid = new VisualElement { name = "equip-stats-grid" };
            statsGrid.AddToClassList("equip-stats-grid");
            memberCard.Add(statsGrid);
            for (int i = 0; i < EquipmentModel.StatRowCount; i++)
                _statSlots[i] = new StatSlot(statsGrid, i);

            for (int s = 0; s < 2; s++)
            {
                int slotIndex = s;
                var card = new SlotCard(leftCol, s == 0 ? "equip-slot-weapon" : "equip-slot-armour", s == 0 ? "WEAPON" : "ARMOUR");
                RegisterSlotClick(card.Root, () => OnSlotClick(slotIndex));
                _slotCards[s] = card;
            }

            // Right column: Gear List + B80 Comparison Pane.
            var rightCol = new VisualElement { name = "equip-right-col" };
            rightCol.AddToClassList("equip-right-col");
            body.Add(rightCol);

            _listCard = new VisualElement { name = "equip-list-card" };
            _listCard.AddToClassList("equip-card");
            _listCard.AddToClassList("equip-list-card");
            rightCol.Add(_listCard);

            var listHead = new VisualElement();
            listHead.AddToClassList("equip-list-head");
            _listCard.Add(listHead);
            _listHeading = Ui.Label(listHead, "equip-list-title", "Weapons");
            _listCounter = Ui.Label(listHead, "equip-list-counter", "");

            _moreAbove = Ui.Label(_listCard, "equip-more", " ");
            _moreAbove.style.visibility = Visibility.Hidden;

            _listContentRow = new VisualElement { name = "equip-list-content" };
            _listContentRow.AddToClassList("equip-list-content");
            _listCard.Add(_listContentRow);

            _listHost = new VisualElement { name = "equip-list-host" };
            _listHost.AddToClassList("equip-list-host");
            _listHost.RegisterCallback<WheelEvent>(OnListWheel);
            _listHost.RegisterCallback<PointerLeaveEvent>(_ => ClearHover());
            _listContentRow.Add(_listHost);

            for (int i = 0; i < EquipmentModel.MaxVisibleRows; i++)
            {
                var row = new GearRowSlot(_listHost, i);
                RegisterRowPointer(row);
                _rowSlots[i] = row;
            }

            _emptyList = Ui.Label(_listHost, "equip-empty", "");
            Ui.Show(_emptyList, false);

            _listScrollBar = new MenuScrollBar(_listContentRow, "equip-scroll-track", "equip-scroll-track",
                "equip-scroll-thumb", SeekListLine);
            _listContentRow.RegisterCallback<GeometryChangedEvent>(_ => FitList());

            _moreBelow = Ui.Label(_listCard, "equip-more", " ");
            _moreBelow.style.visibility = Visibility.Hidden;

            // B80 Comparison Pane.
            _compareBox = new VisualElement { name = "equip-compare" };
            _compareBox.AddToClassList("equip-card");
            _compareBox.AddToClassList("equip-compare");
            // B182: the comparison and the 3D preview share the column's foot; the row is always there, so the list
            // keeps its height whether the comparison shows or not.
            var lower = new VisualElement { name = "equip-lower", pickingMode = PickingMode.Ignore };
            lower.AddToClassList("equip-lower");
            rightCol.Add(lower);
            lower.Add(_compareBox);

            var cmpHead = new VisualElement();
            cmpHead.AddToClassList("equip-compare-head");
            _compareBox.Add(cmpHead);
            _compareTag = Ui.Label(cmpHead, "equip-compare-title", "COMPARE");
            _compareBadge = Ui.Label(cmpHead, "equip-compare-badge", "");
            Ui.Show(_compareBadge, false);

            var cmpCols = new VisualElement();
            cmpCols.AddToClassList("equip-compare-cols");
            _compareBox.Add(cmpCols);

            _ = BuildCompareColumn(cmpCols, "equip-cmp-col-worn", "Equipped",
                out _compareWornHead, out _compareWornName, _compareWornRows);
            var selCol = BuildCompareColumn(cmpCols, "equip-cmp-col-sel", "Selected",
                out _compareSelHead, out _compareSelName, _compareSelRows);
            _compareOnWorn = Ui.Label(selCol, "equip-cmp-on-worn", "Currently Equipped");
            _compareOnWorn.style.position = Position.Absolute;
            Ui.Show(_compareOnWorn, false);

            _compareStats = Ui.Label(_compareBox, "equip-cmp-stats", "");
            _compareFormula = Ui.Label(_compareBox, "equip-cmp-formula", "");
            Ui.Show(_compareBox, false);
            _preview = new EquipmentPreview(lower);

            // ---- Footer ----
            var footer = new VisualElement { name = "equip-footer" };
            footer.AddToClassList("equip-footer");
            _panel.Add(footer);
            _help = Ui.Label(footer, "equip-help", "");
            _hint = Ui.Label(footer, "equip-hint", "");

            // ---- HP/MP Drop Confirmation Modal ----
            _modalScrim = new VisualElement { name = "equip-modal-scrim", pickingMode = PickingMode.Position };
            _modalScrim.AddToClassList("equip-modal-scrim");
            _modalScrim.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _layer.Add(_modalScrim);

            _dialogCard = Ui.Panel(_modalScrim, "equip-dialog-card");
            _dialogCard.pickingMode = PickingMode.Position;
            _dialogCard.AddToClassList("equip-dialog-card");
            _dialogPrompt = Ui.Label(_dialogCard, "equip-dialog-prompt", "");
            // Yes over No, as the game's yes/no window draws them (B163, GameYesNo).
            var dlgBtns = new VisualElement { name = "equip-dialog-choices" };
            dlgBtns.AddToClassList("equip-dialog-buttons");
            _dialogCard.Add(dlgBtns);
            _dialogNo = new Button(() => OnDialogClick(false)) { name = "equip-dialog-no", text = "No", focusable = false };
            _dialogNo.AddToClassList("equip-dialog-btn");
            _dialogYes = new Button(() => OnDialogClick(true)) { name = "equip-dialog-yes", text = "Yes", focusable = false };
            _dialogYes.AddToClassList("equip-dialog-btn");
            dlgBtns.Add(_dialogYes);
            dlgBtns.Add(_dialogNo);
            GameYesNo.Stack(dlgBtns);
            Ui.Show(_modalScrim, false);

            SyncLook();
            Ui.Show(_layer, false);
        }

        private static VisualElement BuildCompareColumn(
            VisualElement parent,
            string sideClass,
            string headText,
            out Label head,
            out Label name,
            Label[] rows)
        {
            var col = new VisualElement { pickingMode = PickingMode.Ignore };
            col.AddToClassList("equip-cmp-col");
            col.AddToClassList(sideClass);
            parent.Add(col);
            head = Ui.Label(col, "equip-cmp-head", headText);
            name = Ui.Label(col, "equip-cmp-name", "");
            for (int i = 0; i < rows.Length; i++)
                rows[i] = Ui.Label(col, "equip-cmp-row", "");
            return col;
        }

        private static void RegisterSlotClick(VisualElement target, Action onClick)
        {
            int touchId = -1;
            target.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) onClick();
                    e.StopPropagation();
                }
            });
            target.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && touchId < 0) touchId = e.pointerId;
            });
            target.RegisterCallback<PointerCancelEvent>(_ => touchId = -1);
            target.RegisterCallback<PointerLeaveEvent>(e => { if (touchId == e.pointerId) touchId = -1; });
            target.RegisterCallback<PointerUpEvent>(e =>
            {
                if (touchId < 0 || e.pointerId != touchId) return;
                touchId = -1;
                onClick();
                e.StopPropagation();
            });
        }

        private void RegisterRowPointer(GearRowSlot slot)
        {
            // Small per-row mark toggle cycles none -> for sale -> favourite -> none without equipping the piece.
            slot.MarkToggle.clicked += () => CycleMarkAt(slot.GameIndex);
            slot.MarkToggle.RegisterCallback<ClickEvent>(e => e.StopPropagation());
            slot.MarkToggle.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            slot.MarkToggle.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());

            // Hover highlights and fills the B80 compare pane + stat preview ONLY (never sends game inputs).
            slot.Root.RegisterCallback<PointerEnterEvent>(_ => SetHover(slot.GameIndex));
            slot.Root.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (_hoveredGameIndex == slot.GameIndex) ClearHover();
            });
            slot.Root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) OnRowClick(slot.GameIndex);
                    e.StopPropagation();
                }
            });
            slot.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            slot.Root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            slot.Root.RegisterCallback<PointerLeaveEvent>(e => { if (slot.TouchId == e.pointerId) slot.TouchId = -1; });
            slot.Root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                OnRowClick(slot.GameIndex);
                e.StopPropagation();
            });
        }

        public void Show(bool show)
        {
            if (show == _open) return;
            if (!show)
            {
                Hide();
                return;
            }
            _open = true;
            _hasChangeKey = false;
            Ui.Show(_layer, true);
        }

        public void SyncLook() => _layer.EnableInClassList("equip-classic", Looks.LiveLook.Classic);

        /// <summary><see cref="IFieldMenuPage.Render"/> fallback (when called without <see cref="FfxGame"/>).</summary>
        public void Render(Snapshot s, UiText text) => Render(s, null, text);

        /// <summary>Reads native Equipment state and updates the page (called once per game update while open).</summary>
        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_open) return;
            if (RenderCost == null) { RenderCore(s, game, text); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void RenderCore(Snapshot s, FfxGame? game, UiText text)
        {
            if (game == null || s.World.MapLoading || s.World.MapChange || s.World.SceneLoading)
                return;

            int n = game.EquipmentState(ref _buffer);
            if (n <= 0 || !_state.Parse(_buffer, n) || !_state.Open || _state.CurrentPlayer >= 8)
                return;

            var marks = EquipmentMarksStore.Current;
            marks.ReconcileEquipment(_state);

            _driver.Observe(_state);

            // Snap visual scroll back to game cursor whenever the game's cursor, slot, member, or list mode changes.
            if (_state.ListCursor != _lastGameCursor
                || _state.AltMode != _lastAltMode
                || _state.CurrentPlayer != _lastPlayer
                || _state.ListOpen != _lastListOpen)
            {
                _lastGameCursor = _state.ListCursor;
                _lastAltMode = _state.AltMode;
                _lastPlayer = _state.CurrentPlayer;
                _lastListOpen = _state.ListOpen;
                if (!_driver.Paging)
                {
                    _scrollOffset = -1; // lane B509: a page walk keeps the page it shows; any other move gives it back
                    _pageRows = -1;
                    _pageWalking = false;
                }
                _hoveredGameIndex = -1;
            }

            // lane B509: a page gives its window back when the walk to its row ends short of it (the player moved
            // the cursor, a click, a timeout), or the window's rows change (a UI scale or aspect change): what it
            // showed is no longer a page with the cursor on it
            if (_pageRows >= 0 && _model.ListWindow.VisibleLines != _pageRows)
            {
                _pageRows = -1;
                _scrollOffset = -1;
            }
            if (_pageRows >= 0 && _pageWalking && !_driver.Paging)
            {
                _pageWalking = false;
                if (_state.ListCursor != _pageTarget)
                {
                    _pageRows = -1;
                    _scrollOffset = -1;
                }
            }

            bool classic = Looks.LiveLook.Classic;
            _layer.EnableInClassList("equip-classic", classic);
            SyncHeaderDensity(_panel.layout.width);
            ulong key = EquipmentModel.ChangeKey(_state, _hoveredGameIndex, _scrollOffset, classic);
            if (_hasChangeKey && key == _lastChangeKey)
                return;

            _hasChangeKey = true;
            _lastChangeKey = key;
            _textAdapter.Bind(text, s);
            _stagedText = null;
            _model.Build(_state, _textAdapter, _hoveredGameIndex, _scrollOffset);
            ApplyModel(log: true);
        }

        /// <summary>EditMode / self-test staging hook: renders a pre-populated state without a live game.</summary>
        internal void RenderStagedForTest(
            EquipmentState state,
            IEquipmentTextResolver text,
            bool classic,
            int hoveredIndex = -1,
            int scrollOffset = -1)
        {
            _layer.EnableInClassList("equip-classic", classic);
            _state.CopyFrom(state);
            _hoveredGameIndex = hoveredIndex;
            _scrollOffset = scrollOffset;
            _pageRows = -1; // lane B509: a staged render shows the window it is given
            _pageWalking = false;
            _stagedText = text;
            _model.Build(_state, text, hoveredIndex, scrollOffset);
            if (!_model.Visible)
            {
                _open = false;
                _hasChangeKey = false;
                _preview.Release();
                Ui.Show(_layer, false);
                return;
            }
            _open = true;
            Ui.Show(_layer, true);
            ApplyModel(log: false);
        }

        /// <summary>Pumps planned mouse/touch scan codes into the game (B29: only while Equipment is open and unblocked).</summary>
        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !_driver.Busy && _ownedTapMask == 0) return;
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !_driver.Busy && _ownedTapMask == 0) return;
            bool menuOpen = _open && s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & (1u << Bit)) != 0 && _state.Open;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            if (menuOpen && !effectiveBlocked) TickPreview();
            else if (_open) _preview.Pause();
            // lane B509: the page key is read first: one the list takes (kept from the game, on to its own walk) is
            // not the player acting against FFXU's walk, as an arrow key is
            bool pageTaken = menuOpen && !effectiveBlocked && (!_driver.Busy || _driver.Paging) && PageKey(now);
            bool playerActed = !effectiveBlocked && (_driver.Busy || _ownedTapMask != 0)
                && PlayerActedThisFrame(withoutPageKeys: pageTaken);
            if (!menuOpen || effectiveBlocked)
                ClearOwnedTaps(host, TapMaskAll);
            else if (playerActed)
                ClearOwnedTaps(host, TapMaskNav);
            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, playerActed, now, out bool quiet);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        /// <summary>
        /// Lane B509: the player's page key pages FFXU's list window (<see cref="ListPager"/>): the window shows the
        /// next full page at once and the driver walks the game's cursor to the row it keeps in it. The key is kept
        /// from the game, whose own page moves by the game's window: with fewer rows drawn that left rows 2-9 where
        /// 1-8 were meant, and at an end did nothing. True when the key was pressed and the list took it (also a
        /// press that has nowhere to page: it is still not the game's).
        /// </summary>
        private bool PageKey(double now)
        {
            if (_state.DialogOpen || !_state.ListOpen || _state.ListCursor < 0) return false;
            var win = _model.ListWindow;
            if (!win.CanScroll || _state.ListFirst < 0 || _state.ListVisible <= 0) return false;
            // read, and kept from the game, whenever the list pages here: in a walk too (a second press pages on
            // from the row the first is walking to) and while the list still scrolls (the game's own page would
            // move its window under FFXU's)
            int page = GameInput.ReadPagePress(withhold: true);
            if (page == 0) return false;
            if (_state.ListScrolling) return true;
            // on a walk the page shows the row the cursor is walking to, so that row is where the next page is from
            int cursor = _driver.PageTarget >= 0 ? _driver.PageTarget : _state.ListCursor;
            int first = _scrollOffset >= 0 ? _scrollOffset : win.FirstLine;
            // the page shown from now; the next move of the cursor by other input gives the window back (as a wheel
            // scroll's)
            var move = ListPager.Page(page, cursor, first, win.TotalLines, win.VisibleLines);
            if (move == null) return true;
            if (!_driver.Page(move.Value.Target, _state, now)) return false;
            _pageRows = win.VisibleLines;
            _pageTarget = move.Value.Target;
            _pageWalking = true;
            if (move.Value.First != win.FirstLine)
            {
                _scrollOffset = move.Value.First;
                _hasChangeKey = false;
            }
            return true;
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == EquipmentDriver.ScanUp || scan == EquipmentDriver.ScanL2) _ownedTapMask |= TapMaskUp;
            else if (scan == EquipmentDriver.ScanDown || scan == EquipmentDriver.ScanR2) _ownedTapMask |= TapMaskDown;
            else if (scan == EquipmentDriver.ScanConfirm) _ownedTapMask |= TapMaskConfirm;
            else if (scan == EquipmentDriver.ScanCancel) _ownedTapMask |= TapMaskCancel;
            else if (scan == EquipmentDriver.ScanL1 || scan == EquipmentDriver.ScanR1) _ownedTapMask |= TapMaskShoulder;
        }

        private void ClearOwnedTaps(GameHost? host, byte mask)
        {
            byte toClear = (byte)(_ownedTapMask & mask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            if (host == null) return;
            if ((toClear & TapMaskUp) != 0) { host.ClearTap(EquipmentDriver.ScanUp); host.ClearTap(EquipmentDriver.ScanL2); }
            if ((toClear & TapMaskDown) != 0) { host.ClearTap(EquipmentDriver.ScanDown); host.ClearTap(EquipmentDriver.ScanR2); }
            if ((toClear & TapMaskConfirm) != 0) host.ClearTap(EquipmentDriver.ScanConfirm);
            if ((toClear & TapMaskCancel) != 0) host.ClearTap(EquipmentDriver.ScanCancel);
            if ((toClear & TapMaskShoulder) != 0) { host.ClearTap(EquipmentDriver.ScanL1); host.ClearTap(EquipmentDriver.ScanR1); }
        }

        /// <summary>A key or button the player pressed this frame (lane B211's pages share it).</summary>
        internal static bool PlayerActedThisFrame(bool withoutPageKeys = false)
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || (!withoutPageKeys
                    && (kb.pageUpKey.wasPressedThisFrame || kb.pageDownKey.wasPressedThisFrame))
                || kb.escapeKey.wasPressedThisFrame))
                return true;
            var pad = Gamepad.current;
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame
                || (!withoutPageKeys && (pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame))
                || Math.Abs(pad.leftStick.y.ReadValue()) > StickDeadzone))
                return true;
            return false;
        }

        private void Hide()
        {
            _open = false;
            _hasChangeKey = false;
            _hoveredGameIndex = -1;
            _scrollOffset = -1;
            _pageRows = -1; // lane B509
            _pageWalking = false;
            _lastGameCursor = -1;
            ClearOwnedTaps(_lastHost, TapMaskAll);
            _driver.Reset();
            _state.Clear();
            _preview.Release();
            Ui.Show(_modalScrim, false);
            Ui.Show(_layer, false);
            if (_wasOpenLogged)
            {
                _wasOpenLogged = false;
                Debug.Log("ffx equipment: closed");
            }
        }

        /// <summary>Releases GPU/stage resources and unsubscribes render hooks when the UI shuts down.</summary>
        public void Dispose()
        {
            Hide();
            _preview.Dispose();
        }

        /// <summary>B182: turns the preview's model and advances its load (every frame while the page is open).</summary>
        private void TickPreview()
        {
            _preview.Stage.Backdrop = Looks.LiveLook.Classic ? ClassicPreviewBackdrop : RemasteredPreviewBackdrop;
            _preview.Tick(Time.unscaledDeltaTime);
        }

        private static readonly Color RemasteredPreviewBackdrop = new Color32(10, 30, 40, 255);
        private static readonly Color ClassicPreviewBackdrop = new Color32(10, 14, 42, 255);

        // ---- Pointer & wheel handlers ----

        /// <summary>Sets hover index for compare preview without sending any game input (also callable by self-tests).</summary>
        internal void SetHover(int gameIndex)
        {
            if (!_open || !_state.ListOpen || _state.DialogOpen) return;
            if (gameIndex < 0 || gameIndex >= _state.Entries.Count) gameIndex = -1;
            if (gameIndex == _hoveredGameIndex) return;
            _hoveredGameIndex = gameIndex;
            RefreshFromCurrentState();
        }

        internal void ClearHover()
        {
            if (_hoveredGameIndex < 0) return;
            _hoveredGameIndex = -1;
            RefreshFromCurrentState();
        }

        /// <summary>Scrolls the visible gear list window visually without mutating game state.</summary>
        internal void ScrollList(int deltaRows)
        {
            if (!_open || !_state.Open || _state.DialogOpen) return;
            var win = _model.ListWindow;
            if (!win.CanScroll) return;
            int cur = _scrollOffset >= 0 ? _scrollOffset : win.FirstLine;
            int next = ListWindow.Step(cur, deltaRows, win.TotalLines, win.VisibleLines);
            if (next == _scrollOffset) return;
            _scrollOffset = next;
            _pageRows = -1; // lane B509: the player scrolls: the window is theirs until the page key again
            _pageWalking = false;
            RefreshFromCurrentState();
        }

        private void SeekListLine(int line)
        {
            if (!_open || !_state.Open || _state.DialogOpen || !_model.ListWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _model.ListWindow.TotalLines, _model.ListWindow.VisibleLines);
            if (clamped == _scrollOffset) return;
            _scrollOffset = clamped;
            _pageRows = -1; // lane B509: the player seeks: the window is theirs until the page key again
            _pageWalking = false;
            RefreshFromCurrentState();
        }

        internal void SyncHeaderDensity(float panelWidth)
        {
            bool compact = panelWidth > 1f && panelWidth < CompactHeaderWidth;
            if (compact == _headerCompact) return;
            _headerCompact = compact;
            _panel.EnableInClassList("equip-header-compact", compact);
        }

        private void FitList()
        {
            float content = _listContentRow.contentRect.height;
            if (!(content > 1f)) return;
            int fit = ListWindow.FitLines(content, GearRowLinePixels, 1, EquipmentModel.MaxVisibleRows);
            if (fit == _model.FitRows) return;
            _model.FitRows = fit;
            _hasChangeKey = false;
        }

        private void OnListWheel(WheelEvent e)
        {
            e.StopPropagation();
            if (Math.Abs(e.delta.y) < 0.01f) return;
            ScrollList(e.delta.y > 0f ? 1 : -1);
        }

        internal void OnSlotClick(int slot)
        {
            if (!_open || !_state.Open) return;
            _driver.ClickSlot(slot, _state, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>
        /// Called right before <see cref="GameInput.Poll"/> (via <see cref="FieldMenuView.SyncHorizontalNav"/>) so
        /// the rebindable mark key (default Z) or pad West cycles the active row's mark without leaking to the game.
        /// </summary>
        internal void ReadMarkInput(Snapshot s, bool blocked)
        {
            if (blocked || !_open || !_state.Open || _state.DialogOpen || s == null
                || (s.Menus.MainMask & (1u << Bit)) == 0 || FfxuKeys.TextFieldFocused())
                return;
            bool keyPressed = FfxuKeys.Pressed(FfxuAction.EquipMark);
            var pad = Gamepad.current;
            bool padPressed = pad != null && pad.buttonWest.wasPressedThisFrame;
            if (!keyPressed && !padPressed) return;
            if (keyPressed)
            {
                int scan = FfxuKeys.ScanOf(FfxuAction.EquipMark);
                if (scan > 0) GameInput.WithholdUntilReleased(scan);
            }
            if (padPressed) GameInput.WithholdPadButtonUntilReleased(0x4000);
            int target = _state.ListOpen ? _state.ListCursor : _hoveredGameIndex;
            if (target >= 0) CycleMarkAt(target);
        }

        /// <summary>Cycles the mark (none → for sale → favourite → none) on row <paramref name="gameIndex"/>.</summary>
        internal EquipmentMark CycleMarkAt(int gameIndex)
        {
            if (!_open || !_state.Open || _state.DialogOpen) return EquipmentMark.None;
            if (gameIndex < 0 || gameIndex >= _state.Entries.Count) return EquipmentMark.None;
            var g = _state.Entries[gameIndex];
            if (!g.Valid || g.IsUnequip) return EquipmentMark.None;
            var id = GearIdentity.FromEquipment(in g);
            if (!id.Valid) return EquipmentMark.None;
            var marks = EquipmentMarksStore.Current;
            var next = marks.CycleMark(in id);
            RefreshFromCurrentState();
            return next;
        }

        internal void OnRowClick(int gameIndex)
        {
            if (!_open || !_state.Open) return;
            if (!_state.ListOpen)
            {
                // Clicking a previewed gear row while on slot-select opens that slot's list.
                _driver.ClickSlot(_state.AltMode, _state, Time.realtimeSinceStartupAsDouble);
                return;
            }
            _driver.ClickGearRow(gameIndex, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void OnMemberClick(int targetPos)
        {
            if (!_open || !_state.Open) return;
            _driver.ClickMember(targetPos, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void OnDialogClick(bool yes)
        {
            if (!_open || !_state.Open || !_state.DialogOpen) return;
            _driver.AnswerDialog(yes, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal void OnBackClick()
        {
            if (!_open || !_state.Open) return;
            _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        private void RefreshFromCurrentState()
        {
            var resolver = _stagedText ?? (_textAdapter.HasText ? (IEquipmentTextResolver)_textAdapter : null);
            if (!_open || !_state.Open || resolver == null) return;
            bool classic = Looks.LiveLook.Classic;
            _lastChangeKey = EquipmentModel.ChangeKey(_state, _hoveredGameIndex, _scrollOffset, classic);
            _hasChangeKey = true;
            _model.Build(_state, resolver, _hoveredGameIndex, _scrollOffset);
            ApplyModel(log: false);
        }

        // ---- DOM application ----

        private void ApplyModel(bool log)
        {
            Ui.Text(_title, "Equipment");
            Ui.Text(_inventoryBadge, _model.InventoryText);

            // Member strip.
            bool multi = _model.Members.Count > 1;
            Ui.Show(_l1Hint, multi);
            Ui.Show(_r1Hint, multi);
            for (int i = 0; i < EquipmentState.MaxPlayers; i++)
            {
                var btn = _memberButtons[i];
                if (i < _model.Members.Count)
                {
                    var m = _model.Members[i];
                    if (btn.text != m.Name) btn.text = m.Name;
                    btn.EnableInClassList("equip-member-pill-active", m.Current);
                    Ui.Show(btn, true);
                }
                else
                {
                    Ui.Show(btn, false);
                }
            }

            // Member status & stat preview grid.
            Ui.Text(_memberName, _model.MemberName);
            Ui.Text(_memberHp, _model.HpText);
            Ui.Text(_memberMp, _model.MpText);
            for (int i = 0; i < EquipmentModel.StatRowCount; i++)
                _statSlots[i].Apply(_model.StatRows[i], _model.CompareVisible);

            // Weapon & Armour slot cards.
            _slotCards[0].Apply(_model.WeaponSlot);
            _slotCards[1].Apply(_model.ArmourSlot);

            // Gear list pane.
            _listCard.EnableInClassList("equip-list-active", _model.ListOpen);
            Ui.Text(_listHeading, _model.ListHeading);
            string rangeText = _model.TotalEntries > 0
                ? (_model.ListOpen
                    ? $"{_model.WindowBase + 1}–{_model.WindowBase + _model.VisibleRows.Count} of {_model.TotalEntries}"
                    : $"{_model.TotalEntries} available")
                : "0 items";
            Ui.Text(_listCounter, rangeText);

            bool hasAbove = _model.AboveCount > 0;
            _moreAbove.style.visibility = hasAbove ? Visibility.Visible : Visibility.Hidden;
            Ui.Text(_moreAbove, hasAbove ? $"▲  {_model.AboveCount} more above" : " ");

            bool hasBelow = _model.BelowCount > 0;
            _moreBelow.style.visibility = hasBelow ? Visibility.Visible : Visibility.Hidden;
            Ui.Text(_moreBelow, hasBelow ? $"▼  {_model.BelowCount} more below" : " ");

            bool empty = _model.VisibleRows.Count == 0;
            Ui.Show(_emptyList, empty);
            if (empty) Ui.Text(_emptyList, _model.EmptyListText);

            for (int i = 0; i < EquipmentModel.MaxVisibleRows; i++)
            {
                if (i < _model.VisibleRows.Count)
                    _rowSlots[i].Apply(_model.VisibleRows[i], _model.ListOpen);
                else
                    _rowSlots[i].Hide();
            }
            _listScrollBar.Apply(_model.ListWindow);

            // B80 comparison pane.
            Ui.Show(_compareBox, _model.CompareVisible);
            if (_model.CompareVisible)
            {
                var cmp = _model.Compare;
                Ui.Text(_compareTag, _model.InspectIsHover ? "COMPARE · HOVER PREVIEW" : "COMPARE");
                bool showBadge = _model.CompareOwnerBadge.Length > 0;
                Ui.Show(_compareBadge, showBadge);
                if (showBadge) Ui.Text(_compareBadge, _model.CompareOwnerBadge);

                Ui.Text(_compareWornHead, "Equipped");
                Ui.Text(_compareSelHead, _model.InspectIsHover ? "Hovered" : "Selected");
                Ui.Text(_compareWornName, _model.CompareWornName);
                Ui.Text(_compareSelName, _model.CompareSelectedName);

                for (int i = 0; i < GearCompareModel.Rows; i++)
                {
                    ApplyCompareRow(_compareWornRows[i], _model.CompareWornRows[i], cmp.Worn[i].Mark);
                    ApplyCompareRow(_compareSelRows[i], _model.CompareSelectedRows[i],
                        cmp.OnWorn ? GearCompareModel.Mark.NoSlot : cmp.Selected[i].Mark);
                }

                Ui.Show(_compareOnWorn, cmp.OnWorn);
                _compareSelHead.style.visibility = cmp.OnWorn ? Visibility.Hidden : Visibility.Visible;

                bool hasStats = _model.CompareStatsText.Length > 0;
                Ui.Show(_compareStats, hasStats);
                if (hasStats)
                {
                    Ui.Text(_compareStats, _model.CompareStatsText);
                    _compareStats.EnableInClassList("equip-cmp-up", cmp.StatsUp);
                }

                bool hasFormula = _model.CompareFormulaText.Length > 0;
                Ui.Show(_compareFormula, hasFormula);
                if (hasFormula) Ui.Text(_compareFormula, _model.CompareFormulaText);
            }

            // B182: the 3D preview shows what the comparison inspects, or the focused slot's worn piece.
            bool inspect = _model.ListOpen && _model.InspectIndex >= 0 && _model.InspectIndex < _state.Entries.Count;
            _preview.Show(inspect ? _state.Entries[_model.InspectIndex]
                : _model.AltMode == 0 ? _state.WornWeapon : _state.WornArmour);

            // Footer.
            Ui.Text(_help, _model.HelpText);
            Ui.Hint(_hint, _model.HintText);

            // Confirmation modal.
            Ui.Show(_modalScrim, _model.DialogOpen);
            if (_model.DialogOpen)
            {
                Ui.Text(_dialogPrompt, _model.DialogPrompt);
                if (_dialogYes.text != _model.DialogYesLabel) _dialogYes.text = _model.DialogYesLabel;
                if (_dialogNo.text != _model.DialogNoLabel) _dialogNo.text = _model.DialogNoLabel;
                Ui.Show(_dialogNo, _model.DialogIsYesNo);
                _dialogYes.EnableInClassList("equip-dialog-btn-selected", GameYesNo.Selected(true, _model.DialogCursor));
                _dialogNo.EnableInClassList("equip-dialog-btn-selected", GameYesNo.Selected(false, _model.DialogCursor));
            }

            if (log && !_wasOpenLogged)
            {
                _wasOpenLogged = true;
                Debug.Log($"ffx equipment: opened member={_model.MemberName} slot={(_model.AltMode == 0 ? "weapon" : "armour")} "
                    + $"weapons={_state.WeaponCount} armours={_state.ArmourCount} players={_state.PlayerCount}");
            }
        }

        private static void ApplyCompareRow(Label label, string text, GearCompareModel.Mark mark)
        {
            Ui.Text(label, text.Length > 0 ? text : " ");
            label.EnableInClassList("equip-cmp-added", mark == GearCompareModel.Mark.Added);
            label.EnableInClassList("equip-cmp-dropped", mark == GearCompareModel.Mark.Dropped);
            label.EnableInClassList("equip-cmp-empty", mark == GearCompareModel.Mark.EmptySlot);
        }

        // ---- Sub-widgets ----

        private sealed class StatSlot
        {
            internal readonly VisualElement Root;
            private readonly Label _name, _value;

            internal StatSlot(VisualElement parent, int index)
            {
                Root = new VisualElement { name = "equip-stat-" + index, pickingMode = PickingMode.Ignore };
                Root.AddToClassList("equip-stat-cell");
                parent.Add(Root);
                _name = Ui.Label(Root, "equip-stat-label", "");
                _value = Ui.Label(Root, "equip-stat-value", "");
            }

            internal void Apply(in EquipmentStatRow row, bool showPreview)
            {
                Ui.Text(_name, row.Label);
                bool changed = showPreview && row.Sign != 0;
                Ui.Text(_value, changed ? $"{row.Current} → {row.Preview}" : row.Current.ToString());
                _value.EnableInClassList("equip-stat-up", changed && row.Sign > 0);
                _value.EnableInClassList("equip-stat-down", changed && row.Sign < 0);
            }
        }

        private sealed class SlotCard
        {
            internal readonly VisualElement Root;
            private readonly Label _mark, _kind, _count, _celestial, _name, _meta;
            private readonly Label[] _abilities = new Label[EquipmentGear.MaxAbilities];

            internal SlotCard(VisualElement parent, string name, string kindText)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Position };
                Root.AddToClassList("equip-card");
                Root.AddToClassList("equip-slot-card");
                parent.Add(Root);

                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("equip-slot-head");
                Root.Add(head);
                _mark = Ui.Label(head, "equip-slot-mark", "");
                _kind = Ui.Label(head, "equip-slot-kind", kindText);
                _celestial = Ui.Label(head, "equip-slot-celestial", "CELESTIAL");
                Ui.Show(_celestial, false);
                _count = Ui.Label(head, "equip-slot-count", "");

                _name = Ui.Label(Root, "equip-slot-name", "");

                var abGrid = new VisualElement { pickingMode = PickingMode.Ignore };
                abGrid.AddToClassList("equip-slot-abilities");
                Root.Add(abGrid);
                // Lane B435: two fixed rows of two cells. The old wrap row with 50 % cells laid each row 36 px tall (the
                // grid's own min-height) and in the player put one cell on a line, so three abilities ran past the card.
                for (int i = 0; i < EquipmentGear.MaxAbilities; i++)
                {
                    if (i % 2 == 0)
                    {
                        var abRow = new VisualElement { pickingMode = PickingMode.Ignore };
                        abRow.AddToClassList("equip-slot-row");
                        abGrid.Add(abRow);
                    }
                    _abilities[i] = Ui.Label(abGrid[i / 2], "equip-slot-ab", "");
                }

                _meta = Ui.Label(Root, "equip-slot-meta", "");
                Ui.Show(_meta, false);
            }

            internal void Apply(EquipmentSlotSummary s)
            {
                Root.EnableInClassList("equip-slot-focused", s.Focused);
                Root.EnableInClassList("equip-slot-open", s.Open);
                Ui.Text(_mark, s.Focused ? "▸" : "");
                Ui.Text(_kind, s.KindLabel.ToUpperInvariant());
                Ui.Text(_count, s.ChoiceCount == 1 ? "1 owned" : $"{s.ChoiceCount} owned");
                Ui.Show(_celestial, s.IsCelestial);
                Ui.Text(_name, s.GearName);

                for (int i = 0; i < EquipmentGear.MaxAbilities; i++)
                {
                    var lbl = _abilities[i];
                    var kind = s.CellKinds[i];
                    Ui.Show(lbl, kind != EquipmentSlotCellKind.NoSlot);
                    if (kind != EquipmentSlotCellKind.NoSlot)
                    {
                        Ui.Text(lbl, s.CellTexts[i]);
                        lbl.EnableInClassList("equip-slot-ab-empty", kind == EquipmentSlotCellKind.EmptySlot);
                        lbl.EnableInClassList("equip-slot-ab-long", s.CellTexts[i].Length >= LongAbilityName);
                    }
                }

                string meta = "";
                if (s.SlotIndex == 0 && s.HasGear)
                {
                    meta = $"Power {s.Power}  ·  Crit +{s.Crit}%";
                    if (s.FormulaText.Length > 0) meta += "  ·  " + s.FormulaText;
                }
                Ui.Show(_meta, meta.Length > 0);
                if (meta.Length > 0) Ui.Text(_meta, meta);
            }
        }

        private sealed class GearRowSlot
        {
            internal readonly VisualElement Root;
            internal readonly Button MarkToggle;
            internal int GameIndex = -1;
            internal int TouchId = -1;
            private readonly Label _mark, _name, _dots, _badge;

            internal GearRowSlot(VisualElement parent, int index)
            {
                Root = new VisualElement { name = "equip-row-" + index, pickingMode = PickingMode.Position };
                Root.AddToClassList("equip-row");
                parent.Add(Root);

                _mark = Ui.Label(Root, "equip-row-mark", "");
                MarkToggle = new Button { name = "equip-row-flag-" + index, text = "·", focusable = false };
                MarkToggle.AddToClassList("equip-row-flag");
                Root.Add(MarkToggle);
                _name = Ui.Label(Root, "equip-row-name", "");
                _dots = Ui.Label(Root, "equip-row-dots", "");
                _badge = Ui.Label(Root, "equip-row-badge", "");
                Ui.Show(Root, false);
            }

            internal void Apply(in EquipmentListRow r, bool listOpen)
            {
                GameIndex = r.GameIndex;
                Ui.Show(Root, true);
                Ui.Text(_mark, r.IsCursor ? "▸" : "");
                Ui.Show(MarkToggle, !r.IsUnequip);
                if (!r.IsUnequip)
                {
                    string glyph = r.Mark == EquipmentMark.None ? "·" : EquipmentMarkText.Glyph(r.Mark);
                    if (MarkToggle.text != glyph) MarkToggle.text = glyph;
                    MarkToggle.EnableInClassList("equip-row-flag-none", r.Mark == EquipmentMark.None);
                    MarkToggle.EnableInClassList("equip-row-flag-sale", r.Mark == EquipmentMark.ForSale);
                    MarkToggle.EnableInClassList("equip-row-flag-fav", r.Mark == EquipmentMark.Favourite);
                }
                Ui.Text(_name, r.Name);
                Ui.Text(_dots, r.SlotDots);
                Ui.Show(_dots, r.SlotDots.Length > 0);

                bool hasBadge = r.Badge.Length > 0;
                Ui.Show(_badge, hasBadge);
                if (hasBadge)
                {
                    Ui.Text(_badge, r.Badge);
                    _badge.EnableInClassList("equip-badge-equipped", r.BadgeKind == EquipmentBadgeKind.Equipped);
                    _badge.EnableInClassList("equip-badge-other", r.BadgeKind == EquipmentBadgeKind.OtherMember);
                    _badge.EnableInClassList("equip-badge-celestial", r.BadgeKind == EquipmentBadgeKind.Celestial);
                    _badge.EnableInClassList("equip-badge-unequip", r.BadgeKind == EquipmentBadgeKind.Unequip);
                }

                Root.EnableInClassList("equip-row-selected", r.IsCursor);
                Root.EnableInClassList("equip-row-hovered", r.IsHovered && !r.IsCursor);
                Root.EnableInClassList("equip-row-worn", r.IsEquippedByCurrent);
                Root.EnableInClassList("equip-row-unequip", r.IsUnequip);
                Root.EnableInClassList("equip-row-preview", !listOpen);
            }

            internal void Hide()
            {
                GameIndex = -1;
                TouchId = -1;
                Ui.Show(Root, false);
            }
        }

        private sealed class UiTextAdapter : IEquipmentTextResolver
        {
            private UiText? _text;
            private Snapshot? _snapshot;

            internal bool HasText => _text != null;

            internal void Bind(UiText text, Snapshot snapshot)
            {
                _text = text;
                _snapshot = snapshot;
            }

            public string Kernel(int id) => _text != null ? _text.Kernel(id) : $"0x{id:x4}";
            public string GearName(long record) => _text != null ? _text.GearName(record) : "";
            public string Member(int index) =>
                _text != null && _snapshot != null ? _text.Member(_snapshot, index) : $"#{index}";
            public string Raw(byte[] bytes) => _text != null ? _text.Raw(bytes) : "";
        }
    }
}
