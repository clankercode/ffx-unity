using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The battle's command window and target selection (the game's cursors, driven through <see cref="MenuList"/>),
    /// the target marks over the battlers, and the results screen. A target can be picked from the list, from its
    /// mark in the world, or from its row in the turn order bar.
    /// </summary>
    internal sealed class BattleMenuView
    {
        private readonly VisualElement _root, _panel, _helpBox, _whoRow, _reserveRoot;
        private readonly Label _who, _partyBtn, _title, _target, _help;
        private int _specialsKey = -1;
        // lane B85 (part 2): Party swap button state and reserve party list (Change window 0xa)
        internal const int ChangeWindow = 0xa, SwapMainKey = 0x1e, SwapSideKey = 0x1f;
        private int _swapKey = -1, _swapTapKey;
        private double _partyClicked = -1;
        internal static int PartyClicks;
        internal Label PartyButton => _partyBtn;
        internal bool PartyButtonShown { get; private set; }
        internal bool PartyButtonEnabled { get; private set; }
        internal string PartyButtonReason { get; private set; } = "";
        internal bool ReserveOpen { get; private set; }
        internal int ReserveRowCount { get; private set; }
        internal Rect ReserveRowBound(int i) => (uint)i < (uint)_reserveRows.Count && i < ReserveRowCount ? _reserveRows[i].Root.worldBound : default;
        internal int ReserveRowActor(int i) => (uint)i < (uint)_reserveRows.Count && i < ReserveRowCount ? _reserveRows[i].Actor : -1;
        internal int ReserveReadyPortraits
        {
            get
            {
                int n = 0;
                for (int i = 0; i < ReserveRowCount && i < _reserveRows.Count; i++)
                    if (_reserveRows[i].PortraitReady) n++;
                return n;
            }
        }
        /// <summary>Lane B374: the game's battle gil entry (Pay, Bribe, Spare Change) drawn in place of the list.</summary>
        private readonly Battle.GilPanel _gil;
        private bool _wasGilOpen, _gilHelpWaitLayout, _gilHelpWantVisible;
        private int _gilHelpWaitFrame = -1;
        internal Battle.GilPanel Gil => _gil;
        internal bool GilOpen => _gil.Open;
        private readonly List<ReserveRow> _reserveRows = new();
        private readonly List<int> _reserveSlots = new();
        // lane B284: each reserve slot's worn gear (weapon model id | armour model id << 16), for ReserveGearStage
        private readonly List<uint> _reserveGear = new();
        private readonly CursorIntent _reserveIntent = new();
        private int _reserveCursor = -1, _reserveScope = -1, _reserveHovered = -1, _reserveAttempts, _reservePortraitsVersion = -1;
        private double _reserveLastRequest;
        private uint _reserveSentAt;
        private bool _reserveWaiting;
        /// <summary>The left page's tab text: "Overdrive", "Trigger" or both ("" none).</summary>
        internal string Specials { get; private set; } = "";
        /// <summary>
        /// Lane B28: the command window's pages as a row of tabs on its top edge, in the game's d-pad order: the left
        /// page (Overdrive, Trigger Commands) when it opens, the main page, the right page (Weapon, Armor, Escape…)
        /// when it lists a command. The one lit is the page the game's own window record is on.
        /// </summary>
        private readonly VisualElement _tabs;
        private readonly Label _backTab;
        private readonly Label[] _tab = new Label[3];
        private int _tabsKey = -1;
        // lane B85 (part 3): '< Back' tab at left of tab row wherever Cancel (0x2d) backs out one level
        internal const int CancelKey = 0x2d;
        private double _backClicked = -1;
        internal static int BackClicks;
        internal VisualElement TabsElement => _tabs;
        internal Label BackTab => _backTab;
        internal bool BackTabShown { get; private set; }
        /// <summary>For the checks: the tab lit, and the tabs shown (bits by <see cref="PageTab"/>).</summary>
        internal PageTab TabLit { get; private set; } = PageTab.None;
        internal int TabsShown { get; private set; }
        internal Label TabOf(PageTab t) => _tab[(int)t];
        private readonly MenuList _commands, _targets;
        private readonly List<string> _rows = new(), _targetNames = new(), _targetHps = new();
        // lane B272/B424: per-row 2-row status chip strips inside #targets + shared hover tooltip (bottom-left at mouse)
        private readonly List<TargetStatusStrip> _targetStrips = new();
        private readonly BattleStatusTooltip _statusTooltip;
        private readonly List<bool> _enabled = new(), _greyed = new();
        private readonly List<string> _counts = new();
        private readonly List<int> _rowIcons = new();
        private static readonly string[] Numbers = MakeNumbers();
        private static string[] MakeNumbers()
        {
            var n = new string[256];
            for (int i = 0; i < n.Length; i++) n[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return n;
        }
        /// <summary>Numbers past 255 (HP, MP), made once each: a list redrawn every frame allocates nothing.</summary>
        private readonly Dictionary<uint, string> _bigNumbers = new();
        private string Number(uint v)
        {
            if (v < Numbers.Length) return Numbers[v];
            if (_bigNumbers.TryGetValue(v, out var s)) return s;
            if (_bigNumbers.Count >= 1024) _bigNumbers.Clear();
            return _bigNumbers[v] = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        private readonly List<int> _targetIds = new();
        // lane B49: the other side's battlers while the game lets the side swap (a click there swaps and confirms)
        private readonly List<int> _otherIds = new();
        private readonly List<(VisualElement Mark, Vector3 Point)> _hands = new();
        /// <summary>Lane B146: the battler each open hand marks (its point is taken again each frame, where it is drawn).</summary>
        private readonly List<int> _handBattlers = new();
        private readonly BattleEndView _end;
        private readonly BattleStatusLine _status;
        /// <summary>Lane B80: the gear comparison beside the window while a Weapon or Armor list is open.</summary>
        private readonly GearComparePane _gear;
        internal GearComparePane Gear => _gear;
        private readonly AeonPreviewPane _aeon;
        /// <summary>Lane B189: the aeon preview card beside a Summon list.</summary>
        internal AeonPreviewPane Aeon => _aeon;
        private readonly SensorView _sensor;
        internal BattleStatusLine Status => _status;
        internal SensorView Sensor => _sensor;
        internal MenuList Targets => _targets;
        internal IReadOnlyList<int> TargetIds => _targetIds;
        internal IReadOnlyList<string> TargetNames => _targetNames;

        /// <summary>
        /// Lane B441: what a self-test stages in the Target list in the game's own place for a picture: each row's name, HP
        /// line and status mask as far as its array reaches (null: the game's own, for every row). The rows are laid out,
        /// and their chips packed, as for the game's own.
        /// </summary>
        internal (string?[] Names, string?[] Hps, ulong[] Statuses)? StagedTargets { get; set; }
        /// <summary>For checks (lane B272): displayed status mask on target list row <paramref name="row"/>.</summary>
        internal ulong TargetRowStatusMask(int row) =>
            (uint)row < (uint)_targetStrips.Count ? _targetStrips[row].ShownMask : 0UL;
        internal BattleStatusTooltip StatusTooltip => _statusTooltip;
        internal BattleStatusChipStrip? TargetStatusStripAt(int row) =>
            (uint)row < (uint)_targetStrips.Count ? _targetStrips[row].Strip : null;
        private int _handsOpen, _top, _aboveKey = -1, _belowKey = -1;
        private readonly Label _above, _below;
        /// <summary>The rows of commands shown at once: the game's longer lists (items, magic) scroll under the cursor.</summary>
        private const int MaxRows = 8;
        /// <summary>The lines of a list laid out in columns shown at once (the game shows three).</summary>
        private const int MaxGridLines = 5;
        /// <summary>The command window's width for one column, the reserve party list (0xa), and two-column grids.</summary>
        private const float Width = 340, PartyListWidth = 388, GridWidth = 600;
        private int _columnsShown = -1, _widthMode = -1;
        /// <summary>
        /// For the layout check: a made-up command list (two bytes an id, as the game's) and cursor shown instead of
        /// the game's. No developer save has a command list longer than the window.
        /// </summary>
        internal byte[] StagedIds;
        internal int StagedCursor;
        /// <summary>The staged list's columns (0: one).</summary>
        internal int StagedColumns;
        /// <summary>The columns the list shown is laid out in (1: a plain list).</summary>
        internal int ColumnsShown => Math.Max(1, _columnsShown);
        /// <summary>The game's index of the first entry shown.</summary>
        internal int Top => _top;
        /// <summary>The command window, for the layout checks: its box must not move while its cursor does.</summary>
        internal VisualElement Panel => _panel;
        /// <summary>The entries that show something above and below the window (for the checks).</summary>
        internal int AboveCount { get; private set; }
        internal int BelowCount { get; private set; }
        internal MenuList Commands => _commands;
        /// <summary>Who the game aims at: a battler's name, or the side when the command takes all of it.</summary>
        internal string Target { get; private set; } = "";
        internal bool TargetOpen => _handsOpen > 0;
        internal bool PanelOpen { get; private set; }
        internal BattleEndView End => _end;
        /// <summary>Lane B28 (owner item 4): the aimed battlers' outline and the bodies the mouse picks.</summary>
        private readonly BattleTargetOutline _outline = new();
        internal BattleTargetOutline Outline => _outline;
        private Snapshot? _shown;
        private bool _targeting;
        private int _side;
        private uint _aimMask;
        private readonly List<Renderer> _bodyRenderers = new();
        private readonly List<ushort> _heldSlots = new(8);
        private readonly List<(int Actor, Rect Box)> _bodies = new();
        private readonly List<(int Actor, Rect Box)> _weaponBodies = new();
        // lane B49: the other side's bodies while the side can swap
        private readonly List<(int Actor, Rect Box)> _otherBodies = new();
        private readonly List<(int Actor, Rect Box)> _otherWeaponBodies = new();
        private readonly List<int> _pickActors = new();
        // Lane B391: equipment marks & favourites-first order on battle Weapon/Armor lists.
        internal bool GearListActive => _gearListActive;
        internal IReadOnlyList<EquipmentMark> GearRowMarks => _rowMarks;
        private readonly List<EquipmentMark> _rowMarks = new();
        private readonly List<int> _gearDisplayToGame = new();
        private readonly List<int> _gearGameToDisplay = new();
        private int[] _gearVisibleGameRows = Array.Empty<int>();
        private bool _gearListActive, _gearListReordered;
        private MenuNavRepeat _gearNavRepeat;
        private bool _gearNavActive, _gearNavWaitRelease;
        private int _currentTarget = -1, _ctbHovered = -1, _listHovered = -1;
        /// <summary>For the checks: the battler under the mouse (-1 none), the highlighted target from body/list/CTB, and the bodies' screen boxes (panel points).</summary>
        internal int BodyHovered { get; private set; } = -1;
        internal int HoveredTarget { get; private set; } = -1;
        internal int AimWant => _aim.Want;
        internal bool ConfirmLocked => _aim.ConfirmLocked;
        private BodyPressTracker _bodyPress;
        // Lane B85 (part 1): exact screen position of a left-mouse press captured on the InputSystem event itself,
        // before any later motion in the same frame can drift Mouse.current.position onto another body.
        private bool _pressEventPending, _lastEventLeftDown;
        private Vector2 _pressEventPos;
        internal IReadOnlyList<(int Actor, Rect Box)> Bodies => _bodies;
        /// <summary>Lane B49, for the checks: the other side's bodies while the side can swap.</summary>
        internal IReadOnlyList<(int Actor, Rect Box)> OtherBodies => _otherBodies;
        /// <summary>For the checks: aims and confirms sent by a body click.</summary>
        internal static int BodyAims, BodyConfirms;

        internal BattleMenuView(VisualElement root, Ui ui)
        {
            _root = root;
            var safe = BattleLayout.Container(root);
            _panel = Ui.Panel(safe, "battle-command", Width);
            _panel.style.left = BattleLayout.Margin; _panel.style.bottom = BattleLayout.Margin;
            // lane B28: the pages as tabs (battle-ui-3 had the left page's alone). A click sends the game's own Left or
            // Right, and only where that one tap is the game's page switch (TOBtlGetMainPad, TOBtlGetLeftPad/RightPad)
            _tabs = new VisualElement { name = "battle-tabs", pickingMode = PickingMode.Ignore };
            _tabs.AddToClassList("battle-tabs");
            _tabs.EnableInClassList("battle-tabs-classic", Looks.LiveLook.Classic);
            _panel.Add(_tabs);
            _backTab = Ui.Label(_tabs, "battle-tab");
            _backTab.name = "battle-tab-back";
            _backTab.AddToClassList("battle-tab-back");
            _backTab.AddToClassList("battle-tab-live");
            _backTab.pickingMode = PickingMode.Position;
            Ui.Text(_backTab, "‹ Back");
            _backTab.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                ClickBack();
                e.StopPropagation();
            });
            Ui.Show(_backTab, false);
            for (int i = 0; i < 3; i++)
            {
                var tab = Ui.Label(_tabs, "battle-tab");
                tab.pickingMode = PickingMode.Position;
                var which = (PageTab)i;
                tab.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0) return;
                    ClickTab(which);
                    e.StopPropagation();
                });
                _tab[i] = tab;
            }
            _tab[(int)PageTab.Left].AddToClassList("battle-tab-left");
            _tab[(int)PageTab.Right].AddToClassList("battle-tab-right");
            Ui.Text(_tab[(int)PageTab.Main], "Commands");
            Ui.Text(_tab[(int)PageTab.Right], "Equip  ▸");
            Ui.Show(_tabs, false);
            _whoRow = new VisualElement { name = "battle-who-row", pickingMode = PickingMode.Ignore };
            _whoRow.AddToClassList("battle-who-row");
            _whoRow.EnableInClassList("battle-tabs-classic", Looks.LiveLook.Classic);
            _panel.Add(_whoRow);
            _who = Ui.Label(_whoRow, "battle-who");
            _partyBtn = Ui.Label(_whoRow, "battle-tab");
            _partyBtn.name = "battle-party-btn";
            _partyBtn.AddToClassList("battle-party-btn");
            _partyBtn.pickingMode = PickingMode.Position;
            _partyBtn.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                ClickParty();
                e.StopPropagation();
            });
            Ui.Show(_partyBtn, false);
            _title = Ui.Label(_panel, "ui-title");
            _above = Ui.Label(_panel, "battle-more"); _commands = ui.Menu(_panel, "commands"); _below = Ui.Label(_panel, "battle-more");
            _commands.FitLongLabels = true;
            _reserveRoot = new VisualElement { name = "battle-reserve", pickingMode = PickingMode.Ignore };
            _reserveRoot.AddToClassList("reserve-list");
            _reserveRoot.EnableInClassList("reserve-classic", Looks.LiveLook.Classic);
            Ui.Show(_reserveRoot, false);
            _panel.Add(_reserveRoot);
            _gil = new Battle.GilPanel(_panel, GilBack);
            _target = Ui.Label(_panel, "battle-target"); _targets = ui.Menu(_panel, "targets");
            // lane B441: a target row wraps (the aimed fiend's HP and its chips go under a long name), and a name too long
            // for the row beside its cursor steps down the fit tiers before it is ever cut
            _targets.FitLongLabels = true;
            _targets.WrapUnderName = true;
            _targets.Root.RegisterCallback<PointerLeaveEvent>(e => { if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) _listHovered = -1; });
            // The help line in a box of its own above the window, two lines high whatever it says (lane B21): as the
            // window's last child a help of another line count moved every row under a still pointer.
            _helpBox = new VisualElement { name = "battle-help-box", pickingMode = PickingMode.Ignore };
            _helpBox.AddToClassList("battle-help-box");
            safe.Add(_helpBox);
            _help = Ui.Label(_helpBox, "battle-help");
            _panel.RegisterCallback<GeometryChangedEvent>(_ => OnPanelGeometryChanged());
            var scanLayer = SafeArea.Attach(new VisualElement { name = UiOrder.ScanLayerName, pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform }, root);
            _statusTooltip = new BattleStatusTooltip(root, Looks.LiveLook.Classic);
            _sensor = new SensorView(safe, _helpBox, _help, Looks.LiveLook.Classic, scanLayer, _statusTooltip);
            _gear = new GearComparePane(safe, root);
            _aeon = new AeonPreviewPane(safe, root);
            _end = new BattleEndView(root, ui);
            _status = new BattleStatusLine(root);
            Ui.Show(_panel, false);
            BattleData.Shared.HoverTarget = actor => { _ctbHovered = actor; };
            BattleData.Shared.PickTarget = (actor, confirm) =>
            {
                if (_handsOpen == 0) return;
                // confirm=false aims the cursor without confirming (used by battle self-tests; hover uses HoverTarget).
                if (!confirm)
                {
                    if (_targetIds.Contains(actor)) Aim(actor, false);
                    return;
                }
                ClickTarget(actor);
            };
            // "All enemies" / "All allies": the heading is a button too
            _target.pickingMode = PickingMode.Position;
            _target.RegisterCallback<ClickEvent>(e =>
            {
                if (!_wholeSide || e.button != 0) return;
                ConfirmSide();
                e.StopPropagation();
            });
            UnityEngine.InputSystem.InputSystem.onEvent += OnInputEvent;
        }

        private void OnInputEvent(UnityEngine.InputSystem.LowLevel.InputEventPtr eventPtr, UnityEngine.InputSystem.InputDevice device)
        {
            if (device is not UnityEngine.InputSystem.Mouse mouse) return;
            if (!eventPtr.IsA<UnityEngine.InputSystem.LowLevel.StateEvent>()
                && !eventPtr.IsA<UnityEngine.InputSystem.LowLevel.DeltaStateEvent>()) return;
            if (!UnityEngine.InputSystem.InputControlExtensions.ReadValueFromEvent(mouse.leftButton, eventPtr, out float btn)) return;
            bool down = btn >= 0.5f;
            if (_targeting && down && !_lastEventLeftDown && !_aim.ConfirmLocked && !_pressEventPending)
            {
                if (!UnityEngine.InputSystem.InputControlExtensions.ReadValueFromEvent(mouse.position, eventPtr, out Vector2 pos))
                    pos = mouse.position.ReadValue();
                _pressEventPos = pos;
                _pressEventPending = true;
            }
            _lastEventLeftDown = down;
        }

        private int _lookRevision = Looks.LiveLook.Revision;

        internal void Render(Snapshot s, UiText text)
        {
            if (s.World.Battle && _lookRevision != Looks.LiveLook.Revision)
            {
                // lane B67/B75: F7 in a battle: the tabs' and the Sensor's colours follow the look (skip hidden field repaints)
                _lookRevision = Looks.LiveLook.Revision;
                _tabs.EnableInClassList("battle-tabs-classic", Looks.LiveLook.Classic);
                _whoRow.EnableInClassList("battle-tabs-classic", Looks.LiveLook.Classic);
                _reserveRoot.EnableInClassList("reserve-classic", Looks.LiveLook.Classic);
                _sensor.SetClassic(Looks.LiveLook.Classic);
                _statusTooltip.SetClassic(Looks.LiveLook.Classic);
            }
            _end.Render(s, text);
            _status.Render(s, text);
            var sensor = BattleData.Shared.Sensor;
            _sensor.RenderScan(s, text, sensor);
            var m = s.Menus;
            var target = m.BattleTarget;
            bool targeting = target.Open && !s.Boosters.AutoBattle;
            // lane mp-duel-hud-and-autolife: nothing is open in a turn that another player commands, as in a fiend's
            bool open = s.World.Battle && !m.EscMenu && !m.BattleEnd.Open && BattleSides.PlayerChooses(m) && (targeting || m.BattleDepth >= 0 && m.BattleIds.Length >= 2);
            // while a command runs or the battle is ending the game's windows are shut (its target record stays set until the next turn)
            if (BattleData.Shared.View.ActingActor != BattleView.NoActor
                || BattleData.Shared.Available && !BattleData.Shared.View.BattleActive) open = false;
            PanelOpen = open;
            _shown = s; _targeting = open && targeting; _side = target.Side; _aimMask = target.Mask;
            _currentTarget = _targeting ? target.Character : -1;
            if (!_targeting) { _ctbHovered = -1; _listHovered = -1; HoveredTarget = -1; _aim.PickClosed(); _bodyPress.Reset(); _pressEventPending = false; _statusTooltip.Hide(); }
            if (AimTrace && s.World.Battle && (BattleData.Shared.View.CursorType != _tracedLayout || target.Open != _tracedOpen))
            {
                _tracedLayout = BattleData.Shared.View.CursorType; _tracedOpen = target.Open;
                Debug.Log($"ffx aim: layout {_tracedLayout} target window {(target.Open ? "open" : "shut")} side {target.Side} switchable {target.Switchable} in {s.World.Level} update {s.Update}");
            }
            Ui.Show(_panel, open);
            Ui.Show(_helpBox, open);
            _handsOpen = 0;
            if (!open) { _gear.Hide(); _aeon.Hide(); CloseReserve(); _gil.Hide(); _wasGilOpen = false; _gilHelpWaitLayout = false; ClearGearListNav(); _statusTooltip.Hide(); return; }
            string who = m.BattleCharacter < 0 ? "" : BattleHudView.Name(s, text, m.BattleCharacter);
            Ui.Show(_who, who.Length > 0);
            Ui.Text(_who, who);
            RenderTabs(m, targeting);
            RenderPartyButton(m, targeting);
            Ui.Show(_whoRow, who.Length > 0 || PartyButtonShown);
            // lane B28: the tabs say which page this is; the heading only says when a target is being picked
            Ui.Show(_title, targeting);
            Ui.Text(_title, targeting ? "Target" : "");
            // The list as the game lays it out (lane B21): its columns from the battle view's record of the open level,
            // with each cell's id, whether the game greys it and its number. Down moves the game's cursor a whole line
            // of entries and Right one, so the rows are drawn as that grid and the keys move over them as in the game.
            var list = BattleData.Shared.View.List;
            bool known = StagedIds == null && list.Open && list.Depth == m.BattleDepth && list.Count > 0;
            bool reserveOpen = !targeting && known && list.Window == ChangeWindow;
            // lane B374: the gil entry (Pay, Bribe, Spare Change) draws its digits, not a one-row list
            bool gilOpen = !targeting && known && Battle.GilEntry.IsGilWindow(list.Window) && BattleData.Shared.GilOpen;
            int total = StagedIds != null ? StagedIds.Length / 2 : known ? list.Count : m.BattleIds.Length / 2;
            int columns = StagedIds != null ? Math.Max(1, StagedColumns) : known ? Math.Max(1, list.Columns) : 1;
            int cursor = targeting ? -1 : StagedIds != null ? StagedCursor : known ? list.Cursor : m.BattleCursor;
            if (cursor >= total) cursor = total - 1;
            int widthMode = columns > 1 && !gilOpen ? 2 : (reserveOpen || targeting || gilOpen) ? 1 : 0;
            if (columns != _columnsShown || widthMode != _widthMode)
            {
                _columnsShown = columns;
                _widthMode = widthMode;
                _commands.SetColumns(columns);
                _panel.style.width = widthMode == 2 ? GridWidth : widthMode == 1 ? PartyListWidth : Width;
                _panel.EnableInClassList("battle-grid", columns > 1);
            }
            if (reserveOpen)
            {
                ClearGearListNav();
                RenderReserveList(s, text, list, cursor, m.BattleDepth * 32 + m.BattleCharacter);
                Ui.Show(_commands.Root, false);
                Ui.Show(_above, false);
                Ui.Show(_below, false);
                AboveCount = BelowCount = 0;
                Ui.Show(_target, false);
                Ui.Show(_targets.Root, false);
                _gear.Hide();
                _aeon.Hide();
                _sensor.ClearTargetHelp();
                string rHelp = text.BattleHelp(s);
                _helpBox.style.visibility = rHelp.Length > 0 ? Visibility.Visible : Visibility.Hidden;
                Ui.Text(_help, rHelp);
                PlaceHelp();
                return;
            }
            CloseReserve();
            if (gilOpen)
            {
                ClearGearListNav();
                bool opening = !_wasGilOpen;
                _wasGilOpen = true;
                _gil.Render(BattleData.Shared.Gil, list.Count > 0 ? RowName(s, text, list.Cells[0].Id) : "Gil");
                Ui.Show(_commands.Root, false);
                Ui.Show(_above, false);
                Ui.Show(_below, false);
                AboveCount = BelowCount = 0;
                Ui.Show(_target, false);
                Ui.Show(_targets.Root, false);
                _gear.Hide();
                _aeon.Hide();
                _sensor.ClearTargetHelp();
                string gHelp = text.BattleHelp(s);
                _gilHelpWantVisible = gHelp.Length > 0;
                Ui.Text(_help, gHelp);
                if (opening)
                {
                    _gilHelpWaitLayout = true;
                    _gilHelpWaitFrame = Time.frameCount;
                    _helpBox.style.visibility = Visibility.Hidden;
                }
                else if (!_gilHelpWaitLayout)
                {
                    _helpBox.style.visibility = _gilHelpWantVisible ? Visibility.Visible : Visibility.Hidden;
                }
                PlaceHelp();
                return;
            }
            _wasGilOpen = false;
            _gilHelpWaitLayout = false;
            _gil.Hide();
            Ui.Show(_commands.Root, true);
            // A window of the list around the game's cursor, whole lines at a time, so a long list never grows off the
            // screen. The window is part of the list's scope: a row asked for with the pointer is forgotten when the
            // list scrolls. Lane B391: on battle Weapon/Armor lists, pin Favourites to the top while keeping the game's
            // cursor in step.
            bool isGearList = !targeting && known && HasAnyGearCell(list, total);
            int displayCursor = cursor;
            int visualDisplayCursor = cursor;
            _gearListActive = isGearList;
            _gearListReordered = false;
            if (isGearList)
            {
                _gearListReordered = OrderGearList(list, total, EquipmentMarksStore.Current, _gearDisplayToGame, _gearGameToDisplay);
                displayCursor = cursor >= 0 && cursor < _gearGameToDisplay.Count ? _gearGameToDisplay[cursor] : -1;
                visualDisplayCursor = _gearListReordered && _commands.Pending >= 0 && _commands.Pending < _gearGameToDisplay.Count
                    ? _gearGameToDisplay[_commands.Pending]
                    : displayCursor;
            }
            else
            {
                ClearGearListNav();
            }

            int lines = (total + columns - 1) / columns, shown = columns > 1 ? MaxGridLines : MaxRows;
            int topLine = Battle.ListWindow.Top(_top / columns, visualDisplayCursor < 0 ? -1 : visualDisplayCursor / columns, lines, shown);
            _top = topLine * columns;
            _rows.Clear(); _enabled.Clear(); _counts.Clear(); _greyed.Clear(); _rowIcons.Clear(); _rowMarks.Clear();
            bool anyIcon = false, anyMark = false;
            int cells = Math.Min(lines, shown) * columns;
            if (isGearList && _gearVisibleGameRows.Length != cells) _gearVisibleGameRows = new int[cells];
            for (int d = _top; d < _top + cells; d++)
            {
                // a grid keeps every cell of its last line (blank past the list's end), so the box keeps its size
                if (d >= total)
                {
                    if (isGearList) _gearVisibleGameRows[d - _top] = -1;
                    _rows.Add(""); _enabled.Add(false); _counts.Add(""); _greyed.Add(false); _rowIcons.Add(-1); _rowMarks.Add(EquipmentMark.None);
                    continue;
                }
                int i = isGearList && d < _gearDisplayToGame.Count ? _gearDisplayToGame[d] : d;
                if (isGearList) _gearVisibleGameRows[d - _top] = i;
                int id = StagedIds != null ? StagedIds[2 * i] | StagedIds[2 * i + 1] << 8
                    : known ? list.Cells[i].Id : m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8;
                bool blank = id == ListCell.Empty || known && list.Cells[i].Blank;
                bool isGear = known && list.Cells[i].Gear >= 0;
                // a piece of gear (Weapon, Armor) is named from its equipment record, as the help line names it
                _rows.Add(blank ? "" : isGear ? text.GearName(list.Cells[i].Gear) : RowName(s, text, id));
                _enabled.Add(!blank);
                // battle-ui-3: what the game greys (TOCheckBtlCommandUse below 0: a tutorial's locked command, too
                // little MP, nothing left to throw)
                _greyed.Add(!blank && known && list.Cells[i].Locked);
                // the number the game draws at the cell's right: an item's count, a spell's MP; on the left page each
                // row says what it is, an Overdrive (it costs the gauge) or a Trigger Command
                string count = !blank && known && list.Cells[i].HasValue ? Number(list.Cells[i].Value) : "";
                if (!blank && known && count.Length == 0 && list.Window == SpecialsWindow) count = list.Cells[i].Overdrive ? "Overdrive" : "Trigger";
                _counts.Add(count);
                int icon = !blank && !isGear && (id >> 12) == 2 ? ItemIcons.IconOf(id) : -1;
                _rowIcons.Add(icon);
                if (icon >= 0) anyIcon = true;
                var mark = !blank && isGear ? GearCellMark(list.Cells[i], EquipmentMarksStore.Current) : EquipmentMark.None;
                _rowMarks.Add(mark);
                if (mark != EquipmentMark.None) anyMark = true;
            }
            if (isGearList)
            {
                _commands.Base = 0;
                _commands.AbsoluteCursor = cursor;
                _commands.GameRows = _gearVisibleGameRows;
            }
            else
            {
                _commands.Base = _top;
                _commands.AbsoluteCursor = -1;
                _commands.GameRows = null;
            }
            _commands.Total = total;
            int scope = isGearList && _gearListReordered
                ? m.BattleDepth * 32 + m.BattleCharacter
                : m.BattleDepth * 32 + m.BattleCharacter + _top * 4096;
            _commands.Present(_rows, visualDisplayCursor < 0 ? -1 : visualDisplayCursor - _top, scope,
                _enabled, null, _counts, _greyed, anyIcon ? _rowIcons : null, anyMark ? _rowMarks : null);
            // what is above and below the window: entries that show something (the game's grids pad with empty cells)
            int above = 0, below = 0;
            for (int d = 0; d < total; d++)
            {
                if (d >= _top && d < _top + cells) continue;
                int i = isGearList && d < _gearDisplayToGame.Count ? _gearDisplayToGame[d] : d;
                bool shownCell = StagedIds != null || (known ? !list.Cells[i].Blank : !UiText.Empty(m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8));
                if (!shownCell) continue;
                if (d < _top) above++; else below++;
            }
            // a list that scrolls keeps both lines' height (one is hidden at each end), so its rows never jump
            Ui.Show(_above, lines > shown); Ui.Show(_below, lines > shown);
            AboveCount = above; BelowCount = below;
            if (above != _aboveKey)
            {
                _aboveKey = above; _above.text = "↑  " + above + " more";
                _above.style.visibility = above > 0 ? Visibility.Visible : Visibility.Hidden;
            }
            if (below != _belowKey)
            {
                _belowKey = below; _below.text = "↓  " + below + " more";
                _below.style.visibility = below > 0 ? Visibility.Visible : Visibility.Hidden;
            }
            Ui.Show(_target, targeting); Ui.Show(_targets.Root, targeting);
            // lane B80: the worn piece against the one under the cursor, while the game's open level is a gear list
            var compare = BattleData.Shared.View.Compare;
            if (!targeting && known && compare.Open) _gear.Render(compare, text, _panel, _helpBox, Looks.LiveLook.Classic);
            else _gear.Hide();
            // lane B189: the aeon under the game's cursor (or the one a mouse hover is walking it to) in a Summon list
            int aeonCell = !targeting && known ? AeonPreviewPane.CardCell(_commands.Pending, cursor) : -1;
            var aeon = aeonCell >= 0 ? AeonPreviewPane.AeonAt(list, BattleData.Shared.Aeons, aeonCell) : null;
            if (aeon != null) _aeon.Render(aeon, BattleData.Shared.Aeons, s, text, _panel, _helpBox, Looks.LiveLook.Classic, AeonPreviewPane.IsMagusSistersCell(list, aeonCell));
            else _aeon.Hide(release: targeting || !BattleData.SummonListOpen(list)); // a blank cell keeps the model loaded
            // the game's help line for the command under its cursor (empty while the game shows none). While aiming,
            // Sensor (or a previously Scanned fiend) supplies the targeted fiend's affinities and help text, and
            // lane B272 adds active lasting status pills (party and enemy) plus the enemy overdrive bar when active.
            if (!targeting)
            {
                _sensor.ClearTargetHelp();
                string help = text.BattleHelp(s);
                // the box keeps its place and size; an empty help hides only its text
                _helpBox.style.visibility = help.Length > 0 ? Visibility.Visible : Visibility.Hidden;
                Ui.Text(_help, help);
                PlaceHelp();
                return;
            }
            _targetNames.Clear(); _targetHps.Clear();
            int active = TargetList.Build(BattleData.Shared.View, target, s.Battlers, _targetIds, _otherIds);
            if (active >= 0 && active < _targetIds.Count) _currentTarget = _targetIds[active];
            var stagedRows = StagedTargets;
            for (int i = 0; i < _targetIds.Count; i++)
            {
                int id = _targetIds[i];
                string rowName = BattleHudView.Name(s, text, id), rowHp = SensorModel.TargetHpText(sensor, id);
                if (stagedRows is { } staged)
                {
                    if (i < staged.Names.Length && staged.Names[i] is { } name) rowName = name;
                    if (i < staged.Hps.Length && staged.Hps[i] is { } hp) rowHp = hp;
                }
                _targetNames.Add(rowName);
                _targetHps.Add(rowHp);
            }
            // lane B85: hovering a target row highlights its 3D body only (sends nothing); click aims, second click confirms
            _targets.Present(_targetNames, active, target.Side, null, (row, confirm) =>
            {
                if (row < 0 || row >= _targetIds.Count) return;
                int id = _targetIds[row];
                if (!confirm) _listHovered = id;
                else ClickTarget(id);
            }, _targetHps, null);
            RenderTargetRowStatuses();
            // The heading says "Target" and the list marks the one aimed at. A command that takes a whole side says
            // so in a line of its own (the list can mark only one row).
            int aimed = 0;
            for (uint mask = target.Mask; mask != 0; mask &= mask - 1) aimed++;
            int singleAimed = aimed == 1
                ? (active >= 0 && active < _targetIds.Count ? _targetIds[active] : target.Character)
                : -1;
            var aimedInfo = singleAimed >= 0 ? BattleData.Shared.View.Find(singleAimed) : null;
            bool showHelpBox = _sensor.RenderTargetHelp(text, sensor, aimedInfo, BattleData.Shared.View.BattleActive, s.Effects.Magic);
            _helpBox.style.visibility = showHelpBox ? Visibility.Visible : Visibility.Hidden;
            PlaceHelp();
            Target = aimed > 1 ? target.Side == 1 ? "All enemies" : "All allies" : BattleHudView.Name(s, text, target.Character);
            Ui.Show(_target, aimed > 1);
            Ui.Text(_target, aimed > 1 ? Target : "");
            // --no-side-confirm (checks only): a whole side's click walks to one battler, as before lane B28's fix
            _wholeSide = aimed > 1 && !OldSideClick;
            _target.EnableInClassList("battle-target-all", _wholeSide);
            _sideIds.Clear();
            if (_wholeSide) for (int i = 0; i < 32; i++) if ((target.Mask & (1u << i)) != 0) _sideIds.Add(i);
            for (int i = 0; i < 28; i++)
            {
                if ((target.Mask & (1u << i)) == 0 || BattleHudView.ActorOf(s, i) is not { } a) continue;
                if (_handsOpen == _hands.Count)
                {
                    var mark = new VisualElement { pickingMode = PickingMode.Position };
                    mark.AddToClassList("target-mark");
                    UiOrder.AddUnderBattleModal(_root, mark); // over battle HUD, under Scan / Esc menu / toasts / bug report
                    mark.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) return;
                        int actor = (int)mark.userData;
                        if (ClickTarget(actor) != TargetClickAction.None) e.StopPropagation();
                    });
                    _hands.Add((mark, Vector3.zero));
                    _handBattlers.Add(-1);
                }
                var hand = _hands[_handsOpen].Mark;
                hand.userData = i; hand.EnableInClassList("target-mark-on", _wholeSide || i == target.Character);
                // lane R5: over the body where it is drawn (a KO'd fighter's ragdoll lies where it fell)
                _handBattlers[_handsOpen] = i;
                _hands[_handsOpen++] = (hand, HandPoint(a));
            }
        }

        /// <summary>
        /// Lane B272/B424: a target's status chips, in up to two rows beside its name inside <c>#targets</c>. Lane B441:
        /// the row's parts wrap, so where there is no room beside the name they lie under it, and the strip then fills one
        /// row (the rest behind "+N") for the row to keep its height.
        /// </summary>
        private void RenderTargetRowStatuses()
        {
            var view = BattleData.Shared.View;
            bool classic = Looks.LiveLook.Classic;
            for (int i = 0; i < _targetIds.Count; i++)
            {
                var host = _targets.RowHost(i);
                if (host == null) continue;
                while (_targetStrips.Count <= i) _targetStrips.Add(new TargetStatusStrip(_statusTooltip));
                var strip = _targetStrips[i];
                // among the row's parts (lane B441: in the body that wraps them): beside its name where there is room
                strip.Attach(host);
                var info = view.Find(_targetIds[i]);
                // lane B441: a self-test's staged mask in the game's own place
                ulong mask = StagedTargets is { } staged && i < staged.Statuses.Length ? staged.Statuses[i] & BattleStatuses.DisplayMask
                    : info is { HasStatusMask: true } ? (info.StatusMask & BattleStatuses.DisplayMask) : 0UL;
                // lane B387: with Doom, the tag carries its countdown (the count B375's over-head badge reads)
                strip.Render(mask, BattleStatuses.DoomChipCount(info), classic);
            }
            for (int i = _targetIds.Count; i < _targetStrips.Count; i++)
                _targetStrips[i].Hide();
        }

        private sealed class TargetStatusStrip
        {
            private VisualElement? _parent;
            private readonly VisualElement _root;
            private readonly BattleStatusChipStrip _strip;
            internal BattleStatusChipStrip Strip => _strip;
            internal ulong ShownMask => _strip.ShownMask;

            internal TargetStatusStrip(BattleStatusTooltip tooltip)
            {
                _root = new VisualElement { name = "target-statuses", pickingMode = PickingMode.Ignore };
                _root.AddToClassList("target-statuses");
                Ui.Show(_root, false);
                _strip = new BattleStatusChipStrip(_root, "target-status-tag", shortLabels: true, gap: 3f, hPad: 10f, charWidth: 6.6f, fallbackWidth: 220f, tooltip: tooltip);
                _root.RegisterCallback<GeometryChangedEvent>(OnPartGeometry);
            }

            internal void Attach(VisualElement rowEl)
            {
                if (ReferenceEquals(_parent, rowEl))
                {
                    KeepBeforeCount(rowEl, _root);
                    return;
                }
                _parent = rowEl;
                _strip.RowLimit = BattleStatusChipStrip.MaxRows;
                _root.EnableInClassList(UnderClass, false);
                Watch(ref _watchedName, null);
                Watch(ref _watchedCount, null);
                KeepBeforeCount(rowEl, _root);
            }

            /// <summary>On the strip while its chips lie under the row's name: the theme gives them no margin above or below.</summary>
            private const string UnderClass = "target-statuses-under";

            /// <summary>
            /// The least width the theme gives a name of two lines, as a part of its line (<c>min-width</c> of
            /// <c>.ui-row-label-fit-wrap</c>): it leaves the chips' strip no room beside the name.
            /// </summary>
            private const float TwoLineLeast = 0.8f;
            private VisualElement? _watchedName, _watchedCount;

            /// <summary>
            /// Lane B441: a row whose parts wrap (its HP, or these chips, lie under the name's line) has no room for a
            /// second line of chips: the strip then fills one row and hides the rest behind "+N", and the row keeps its
            /// height as the aim moves. Decided from the room the row's parts take on the name's line as laid out; until
            /// the row has a width, from the layout as it was last laid out. The view is drawn once a game update, not
            /// once a frame, and a name or HP line new in that update is laid out a frame later: so the rule is asked
            /// again whenever the layout moves the name, the HP line or the strip (<see cref="OnPartGeometry"/>), and a
            /// row is right in the frame its texts change, not at its next update (x-left, UI 150 %, 1 of 5 runs left a
            /// row with its chips on two lines over its HP).
            /// </summary>
            private void UpdateRowLimit(bool chips)
            {
                var parts = _parent;
                if (parts == null) return;
                Label? name = null, count = null;
                VisualElement? cursor = null;
                for (int i = 0; i < parts.childCount; i++)
                {
                    var part = parts[i];
                    if (part.ClassListContains("ui-row-label")) name = part as Label;
                    else if (part.ClassListContains("ui-count")) count = part as Label;
                    else if (part.ClassListContains("ui-cursor")) cursor = part;
                }
                if (name == null) return;
                Watch(ref _watchedName, name);
                Watch(ref _watchedCount, count);
                bool under = false, wrapped = false;
                float width = parts.contentRect.width;
                if (width > .5f)
                {
                    // the name's line takes the cursor and the name, then what follows while it has room
                    float line = 0f;
                    if (cursor != null)
                    {
                        float mark = cursor.layout.width > .1f ? cursor.layout.width : cursor.resolvedStyle.minWidth.value;
                        if (!(mark >= 0f)) mark = 0f;
                        line += mark + cursor.resolvedStyle.marginLeft + cursor.resolvedStyle.marginRight;
                    }
                    // a name of two lines asks for the least width the theme gives it before it takes the line's room
                    float nameRoom = name.ClassListContains(BattleListRowFit.ClassTwoLine) ? TwoLineLeast * width : Room(name);
                    line += float.IsNaN(nameRoom) ? width : nameRoom + name.resolvedStyle.marginLeft + name.resolvedStyle.marginRight;
                    float countRoom = Room(count);
                    if (chips)
                    {
                        float least = _root.resolvedStyle.minWidth.value;
                        if (!(least >= 0f)) least = 0f;
                        least += _root.resolvedStyle.marginLeft;
                        if (line + least > width + .5f) under = wrapped = true;
                        else line += least;
                    }
                    // the HP line that has no room beside the name lies under it: no second line of chips then
                    if (countRoom > 0f && line + countRoom > width + .5f) wrapped = true;
                }
                else
                {
                    for (int i = 0; i < parts.childCount; i++)
                    {
                        var part = parts[i];
                        if (part == name || part == cursor) continue;
                        if (part.style.display.value == DisplayStyle.None || part.layout.width <= .1f) continue;
                        if (part.layout.yMin >= name.layout.yMax - .5f)
                        {
                            wrapped = true;
                            if (part == _root) under = true;
                        }
                    }
                }
                _root.EnableInClassList(UnderClass, under);
                _strip.RowLimit = wrapped ? 1 : BattleStatusChipStrip.MaxRows;
            }

            /// <summary>
            /// The row's name, its HP line or the strip is laid out in a new place (a frame after a text changed, or the
            /// row changed size): the rule is asked again with the layout's widths. It changes nothing where the row is
            /// already as the rule would have it.
            /// </summary>
            private void OnPartGeometry(GeometryChangedEvent _)
            {
                if (_parent == null) return;
                UpdateRowLimit(_strip.ShownMask != 0UL);
            }

            /// <summary>Asks <see cref="OnPartGeometry"/> of <paramref name="part"/> from now on and of the last one no longer.</summary>
            private void Watch(ref VisualElement? watched, VisualElement? part)
            {
                if (ReferenceEquals(watched, part)) return;
                if (watched != null) watched.UnregisterCallback<GeometryChangedEvent>(OnPartGeometry);
                watched = part;
                if (part != null) part.RegisterCallback<GeometryChangedEvent>(OnPartGeometry);
            }

            /// <summary>
            /// The room a part laid out for the text it shows takes on its line, margins included; not a number where it
            /// is not laid out (hidden, or shown first in this update). Nothing is measured here: a label the panel has
            /// not laid out yet measured as nothing, or with another text's width (lane B441's traces), so the layout
            /// tells and the rule is asked again when it moves the part.
            /// </summary>
            private static float Room(VisualElement? part)
            {
                if (part == null || part.layout.width <= .1f) return float.NaN;
                var style = part.resolvedStyle;
                return part.layout.width + style.marginLeft + style.marginRight;
            }

            private static void KeepBeforeCount(VisualElement rowEl, VisualElement strip)
            {
                int countIdx = -1;
                for (int i = 0; i < rowEl.childCount; i++)
                {
                    if (rowEl[i].ClassListContains("ui-count")) { countIdx = i; break; }
                }
                if (strip.parent != rowEl)
                {
                    if (countIdx >= 0) rowEl.Insert(countIdx, strip);
                    else rowEl.Add(strip);
                }
                else if (countIdx >= 0 && rowEl.IndexOf(strip) > countIdx)
                {
                    rowEl.Insert(countIdx, strip);
                }
            }

            internal void Hide() => _strip.Hide();

            internal void Render(ulong mask, int doomCount, bool classic)
            {
                UpdateRowLimit(mask != 0);
                _strip.Render(mask, doomCount, classic);
            }
        }

        /// <summary>Where a target hand points: over the body where it is drawn this frame (lanes R5, B146).</summary>
        private static Vector3 HandPoint(Actor a) =>
            (BattlerPoints.Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 16 * Vector3.up;

        /// <summary>The command window's pages, as the tabs show them in the game's d-pad order.</summary>
        internal enum PageTab { Left = 0, Main = 1, Right = 2, None = -1 }

        /// <summary>
        /// The tab for the page the game's window is on: <paramref name="page"/> is level 1's window kind (the view's
        /// list page byte; 0 at the main page), <paramref name="depth"/> the window's level. The left page is kind 0xc
        /// and the right one 0xd (<c>TOBtlSetCommand</c> with 0xffff and 0xfffe); a main page command's own list (Item,
        /// Magic...) is under the main page, and so is everything at level 0.
        /// </summary>
        internal static PageTab TabFor(int depth, int page) =>
            depth < 0 ? PageTab.None : depth >= 1 && page == SpecialsWindow ? PageTab.Left : depth >= 1 && page == RightWindow ? PageTab.Right : PageTab.Main;

        /// <summary>
        /// The key that takes the game to <paramref name="to"/>'s page from <paramref name="at"/> in one tap, 0 when no
        /// single tap does. The game switches pages only between a page and the main one, at the page's own level: Left
        /// on the main page's level 0 opens the left page (when it would: <paramref name="leftOpens"/>), Right the right
        /// one (when it lists a command); on the left page Right goes back, on the right page Left. Deeper in (a list
        /// under a page) or to the far page it takes more than one key, so a click does nothing.
        /// </summary>
        internal static int TabKey(PageTab at, int depth, PageTab to, bool leftOpens, bool rightOpens)
        {
            if (to == at || to == PageTab.None) return 0;
            if (at == PageTab.Main && depth == 0)
                return to == PageTab.Left && leftOpens ? CommandList.Left : to == PageTab.Right && rightOpens ? CommandList.Right : 0;
            if (depth != 1 || to != PageTab.Main) return 0;
            return at == PageTab.Left ? CommandList.Right : at == PageTab.Right ? CommandList.Left : 0;
        }

        /// <summary>For the checks: page switches sent by a tab click.</summary>
        internal static int TabClicks;
        // what a tab click reads: the page lit, the level and which pages the game would open (set each frame)
        private int _tabDepth = -1;
        private bool _tabLeftOpens, _tabRightOpens, _tabTargeting;
        /// <summary>A click on tab <paramref name="to"/>: the game's own page key when one tap switches to it.</summary>
        internal void ClickTab(PageTab to)
        {
            int key = ClickKey(to);
            if (key == 0) return;
            TabClicks++;
            GameHost.Instance?.TapUpdates(key, 2);
        }
        private int ClickKey(PageTab to) => _tabTargeting ? 0 : TabKey(TabLit, _tabDepth, to, _tabLeftOpens, _tabRightOpens);

        /// <summary>
        /// Lane B85 (part 3): whether the <c>‹ Back</c> tab shows in the tab row. Matches every submenu where the
        /// game's own Cancel (0x2d) backs out one level: the target window, the Party list (0xa), Items, Skill,
        /// Special, Black/White Magic, Summon, and depth-2+ Weapon/Armor/Overdrive/Trigger lists. Hidden at depth 0
        /// (main command list) and depth-1 side pages 0xc/0xd, where the game ignores Cancel.
        /// </summary>
        internal static bool ShowsBackTab(bool targeting, int depth, int window) =>
            targeting || (depth >= 1 && !(depth == 1 && (window == SpecialsWindow || window == RightWindow)));

        /// <summary>A click on the <c>‹ Back</c> tab: sends the game's own Cancel (0x2d) once to back out one level.</summary>
        internal void ClickBack()
        {
            if (!BackTabShown) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _backClicked < 0.35) return;
            _backClicked = now;
            _aim.Cancel();
            _gil.Cancel();
            BackClicks++;
            GameHost.Instance?.TapUpdates(CancelKey, 2);
        }

        private void RenderTabs(Menus m, bool targeting)
        {
            var view = BattleData.Shared.View;
            var list = view.List;
            int depth = m.BattleDepth;
            // the page from the game's window records: level 1's kind (the list's page byte) at the open level; while
            // the record isn't the open level's (a target pick, a frame between levels) the tab stays as it was
            var lit = !targeting && list.Open && list.Depth == depth ? TabFor(depth, list.Page) : TabLit == PageTab.None ? PageTab.Main : TabLit;
            bool showBack = targeting || (list.Open && list.Depth == depth
                ? ShowsBackTab(false, depth, list.Window)
                : depth <= 0 ? false : depth >= 2 ? true : BackTabShown);
            BackTabShown = showBack;
            // MsCheckLeftWindow and the right page's count for the one choosing (what Left and Right on the main page ask)
            int bits = view.Find(m.BattleCharacter) is { } chooser ? chooser.Left : 0;
            bool leftOpens = (bits & 3) != 0, rightOpens = (bits & 4) != 0;
            TabLit = lit; _tabDepth = depth; _tabLeftOpens = leftOpens; _tabRightOpens = rightOpens; _tabTargeting = targeting;
            // a page that is open shows its tab even when the game would not open it again now
            int shown = 1 << (int)PageTab.Main | (leftOpens || lit == PageTab.Left ? 1 << (int)PageTab.Left : 0) | (rightOpens || lit == PageTab.Right ? 1 << (int)PageTab.Right : 0);
            int key = (int)lit + 1 | shown << 2 | (bits & 3) << 5 | Math.Clamp(depth, 0, 3) << 7 | (targeting ? 1 << 9 : 0) | (showBack ? 1 << 10 : 0);
            if (key == _tabsKey) return;
            _tabsKey = key;
            TabsShown = shown;
            Ui.Show(_backTab, showBack);
            int left = bits & 3;
            Specials = left == 3 ? "Overdrive · Trigger" : left == 2 ? "Overdrive" : left == 1 ? "Trigger" : "";
            Ui.Text(_tab[(int)PageTab.Left], "◂  " + (Specials.Length > 0 ? Specials : "Overdrive · Trigger"));
            _tab[(int)PageTab.Left].EnableInClassList("battle-tab-overdrive", (bits & 2) != 0);
            for (int i = 0; i < 3; i++)
            {
                Ui.Show(_tab[i], (shown & 1 << i) != 0);
                _tab[i].EnableInClassList("battle-tab-on", i == (int)lit);
                // a tab a click would switch to (one tap of the game's own) looks like a button; the others don't
                _tab[i].EnableInClassList("battle-tab-live", ClickKey((PageTab)i) != 0);
            }
            Ui.Show(_tabs, true);
        }

        /// <summary>Lane B85 (part 2): what the Party swap button shows and sends in a given battle menu state.</summary>
        internal readonly struct SwapControl
        {
            internal readonly bool Show, Enabled, Active;
            internal readonly string Text, Reason;
            internal readonly int Key;
            internal SwapControl(bool show, bool enabled, bool active, string text, string reason, int key)
            { Show = show; Enabled = enabled; Active = active; Text = text; Reason = reason; Key = key; }
        }

        /// <summary>
        /// Lane B85 (part 2): whether the Party button shows, greys with a reason, lights up (while 0xa is open), or
        /// hides. Matches the game's own Change (0x3002) entry points: depth 0 (<c>TOBtlGetMainPad</c>, key A 0x1e)
        /// and depth-1 side pages 0xc/0xd (<c>TOBtlGetSidePad</c>, key S/L1 0x1f).
        /// </summary>
        internal static SwapControl SwapState(bool targeting, int depth, int window, BattleView.SwapAvailability status)
        {
            if (targeting) return default;
            if (depth >= 1 && window == ChangeWindow)
                return new SwapControl(true, false, true, "Party", "", 0);
            bool pageLevel = depth == 0 || (depth == 1 && (window == SpecialsWindow || window == RightWindow));
            if (!pageLevel || status == BattleView.SwapAvailability.Unknown || status == BattleView.SwapAvailability.Unavailable)
                return default;
            int key = depth == 0 ? SwapMainKey : SwapSideKey;
            switch (status)
            {
                case BattleView.SwapAvailability.Allowed:
                    return new SwapControl(true, true, false, "Party", "", key);
                case BattleView.SwapAvailability.NoReserve:
                    return new SwapControl(true, false, false, "Party · no reserve", "no reserve", 0);
                case BattleView.SwapAvailability.Forbidden:
                    return new SwapControl(true, false, false, "Party · locked", "forbidden", 0);
                case BattleView.SwapAvailability.AeonActive:
                    return new SwapControl(true, false, false, "Party · aeon", "aeon active", 0);
                default:
                    return default;
            }
        }

        internal void ClickParty()
        {
            if (_swapTapKey == 0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _partyClicked < 0.35) return;
            _partyClicked = now;
            PartyClicks++;
            GameHost.Instance?.TapUpdates(_swapTapKey, 2);
        }

        private void RenderPartyButton(Menus m, bool targeting)
        {
            var view = BattleData.Shared.View;
            var list = view.List;
            int depth = m.BattleDepth;
            int window = list.Open && list.Depth == depth ? list.Window : 0;
            var swap = SwapState(targeting, depth, window, view.SwapStatus);
            _swapTapKey = swap.Key;
            PartyButtonShown = swap.Show;
            PartyButtonEnabled = swap.Enabled;
            PartyButtonReason = swap.Reason;
            int key = (swap.Show ? 1 : 0) | (swap.Enabled ? 2 : 0) | (swap.Active ? 4 : 0)
                | ((int)view.SwapStatus + 2) << 3 | (window & 0xff) << 8 | Math.Clamp(depth, 0, 7) << 16 | (targeting ? 1 << 20 : 0);
            if (key == _swapKey) return;
            _swapKey = key;
            Ui.Show(_partyBtn, swap.Show);
            if (!swap.Show) return;
            Ui.Text(_partyBtn, swap.Text);
            _partyBtn.EnableInClassList("battle-tab-on", swap.Active);
            _partyBtn.EnableInClassList("battle-tab-live", swap.Enabled);
            _partyBtn.EnableInClassList("battle-tab-disabled", !swap.Enabled && !swap.Active);
        }

        /// <summary>Lane B374: the gil entry's Back: the game's own Cancel, one step back out of the entry.</summary>
        private void GilBack()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _backClicked < 0.35) return;
            _backClicked = now;
            BackClicks++;
            GameHost.Instance?.TapUpdates(CancelKey, 2);
        }

        private static readonly int[] GilGuardWords = new int[Interop.FfxGame.GilInputLength];
        private static bool _gilSuppressedMouse;

        /// <summary>
        /// Lane B374, called just before the frame's input reaches the game (<see cref="GameInput.Poll"/>): queries
        /// native <c>ffxu_battle_gil_input</c> directly (zero 1-frame lag behind <see cref="BattleData.Shared"/>).
        /// While the game's gil entry is open, the mouse is FFXU's, and a player Confirm (key or pad) is held back at
        /// 0 gil or while a walk/Confirm tap is in flight. Clears its own mouse suppression immediately on close,
        /// battle end, flee, or blocked input.
        /// </summary>
        internal static bool GuardGilInput(Interop.FfxGame? game, Snapshot? s, bool inputBlocked, Func<int, bool>? isTapBusy = null)
        {
            bool liveOpen = false;
            Battle.GilEntry live = default;
            if (!inputBlocked && game != null && s != null && s.World.Battle && !s.Menus.EscMenu
                && !s.Menus.BattleEnd.Open && !s.Menus.BattleTarget.Open)
            {
                liveOpen = game.BattleGilInput(GilGuardWords);
                if (liveOpen && !Battle.GilEntry.TryRead(GilGuardWords, out live)) live = default;
            }
            return ApplyGilInputGuard(liveOpen, live, isTapBusy, Battle.GilPanel.AnyConfirmLocked);
        }

        internal static bool ApplyGilInputGuard(bool open, in Battle.GilEntry live, Func<int, bool>? isTapBusy, bool confirmLocked)
        {
            if (!open)
            {
                if (_gilSuppressedMouse)
                {
                    _gilSuppressedMouse = false;
                    GameInput.SuppressGameMouse = false;
                }
                return false;
            }
            GameInput.SuppressGameMouse = true;
            _gilSuppressedMouse = true;
            bool busy = confirmLocked || (isTapBusy != null && Battle.GilPanel.AnyWalkTapBusy(isTapBusy));
            bool withhold = Battle.GilEntry.WithholdConfirm(true, live) || busy;
            if (withhold)
            {
                if (GameInput.ConfirmPressedThisFrame())
                {
                    GameInput.WithholdConfirmPress();
                    GilConfirmsHeld++;
                    Debug.Log($"ffx gil: confirm held back at {(live.Valid ? live.Amount : -1)} gil" + (busy ? " (tap in flight)" : ""));
                }
                GameInput.WithholdHeldConfirm();
            }
            return true;
        }
        /// <summary>For the checks: player Confirms held back at 0 gil.</summary>
        internal static int GilConfirmsHeld;

        /// <summary>Lane B391: whether any non-blank cell in <paramref name="list"/> is a piece of gear (Weapon/Armor list).</summary>
        internal static bool HasAnyGearCell(CommandList list, int total)
        {
            int n = Math.Min(total, list.Cells.Length);
            for (int i = 0; i < n; i++)
                if (!list.Cells[i].Blank && list.Cells[i].Gear >= 0) return true;
            return false;
        }

        internal static EquipmentMark GearCellMark(in ListCell cell, EquipmentMarksStore store)
        {
            if (cell.Blank || cell.Gear < 0) return EquipmentMark.None;
            ushort nameId = (ushort)(cell.Gear & 0xffffL);
            byte owner = (byte)((cell.Gear >> 16) & 0xffL);
            return store.GetMarkBySlotAndName(cell.Id, nameId, owner);
        }

        /// <summary>
        /// Lane B391: builds a stable Favourites-first order (<paramref name="displayToGame"/> and
        /// <paramref name="gameToDisplay"/>) for a battle Weapon/Armor list. Returns true when order changed.
        /// </summary>
        internal static bool OrderGearList(CommandList list, int total, EquipmentMarksStore store,
            List<int> displayToGame, List<int> gameToDisplay)
        {
            displayToGame.Clear();
            gameToDisplay.Clear();
            int n = Math.Min(total, list.Cells.Length);
            for (int i = 0; i < n; i++) gameToDisplay.Add(i);
            for (int i = 0; i < n; i++)
                if (GearCellMark(list.Cells[i], store) == EquipmentMark.Favourite) displayToGame.Add(i);
            for (int i = 0; i < n; i++)
                if (GearCellMark(list.Cells[i], store) != EquipmentMark.Favourite) displayToGame.Add(i);
            bool reordered = false;
            for (int d = 0; d < displayToGame.Count; d++)
            {
                int g = displayToGame[d];
                gameToDisplay[g] = d;
                if (g != d) reordered = true;
            }
            return reordered;
        }

        private void ClearGearListNav()
        {
            _gearListActive = false;
            _gearListReordered = false;
            _gearNavActive = false;
            _gearNavWaitRelease = false;
            _gearNavRepeat.Reset();
        }

        /// <summary>
        /// Lane B391: called right before <see cref="GameInput.Poll"/> while a battle Weapon/Armor list has Favourites
        /// pinned to the top, routing directional keys/D-pad/stick in displayed order and keeping the game's cursor in step.
        /// </summary>
        internal bool SyncGearNav(Snapshot? s, bool blocked)
        {
            if (blocked || !PanelOpen || _targeting || !_gearListActive || !_gearListReordered
                || s == null || !s.World.Battle || s.Menus.EscMenu || s.Menus.BattleEnd.Open
                || _gearDisplayToGame.Count <= 1)
            {
                _gearNavActive = false;
                _gearNavWaitRelease = false;
                _gearNavRepeat.Reset();
                return false;
            }

            if (_commands.Pending >= 0 && GameInput.ConfirmPressedThisFrame())
            {
                GameInput.WithholdConfirmPress();
                _commands.SelectGameRow(_commands.Pending, confirm: true);
                return true;
            }

            var held = GameInput.ReadHeldDirection();
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_gearNavActive)
            {
                _gearNavActive = true;
                _gearNavRepeat.Reset();
                _gearNavWaitRelease = held != MenuNavDirection.None;
            }
            if (_gearNavWaitRelease)
            {
                if (held == MenuNavDirection.None) _gearNavWaitRelease = false;
                return true;
            }

            var step = MenuLayoutNav.StepRepeat(ref _gearNavRepeat, held, now);
            if (step != MenuNavDirection.None)
            {
                int curGame = _commands.Pending >= 0 ? _commands.Pending : _commands.AbsoluteCursor;
                int curDisp = (curGame >= 0 && curGame < _gearGameToDisplay.Count) ? _gearGameToDisplay[curGame] : 0;
                int cols = Math.Max(1, _columnsShown);
                int delta = step switch
                {
                    MenuNavDirection.Up => -cols,
                    MenuNavDirection.Down => cols,
                    MenuNavDirection.Left => cols > 1 ? -1 : 0,
                    MenuNavDirection.Right => cols > 1 ? 1 : 0,
                    _ => 0,
                };
                int nextDisp = Math.Clamp(curDisp + delta, 0, _gearDisplayToGame.Count - 1);
                if (nextDisp != curDisp)
                    _commands.SelectGameRow(_gearDisplayToGame[nextDisp], confirm: false);
            }
            return true;
        }

        private void CloseReserve()
        {
            if (ReserveOpen || _reserveSlots.Count > 0)
            {
                ReserveOpen = false;
                ReserveRowCount = 0;
                _reserveCursor = -1;
                _reserveHovered = -1;
                _reserveIntent.Clear();
                _reserveSlots.Clear();
                _reserveGear.Clear();
                Ui.Show(_reserveRoot, false);
                StateView3D.Instance?.SetPortraitReserveSlots(null);
            }
        }

        private void RenderReserveList(Snapshot s, UiText text, CommandList list, int cursor, int scope)
        {
            ReserveOpen = true;
            Ui.Show(_reserveRoot, true);
            if (_reserveScope != scope)
            {
                _reserveScope = scope;
                _reserveHovered = -1;
                _reserveIntent.Clear();
            }
            _reserveCursor = cursor;
            var view = BattleData.Shared.View;
            var portraits = BattleHudView.Current?.Portraits;
            _reserveSlots.Clear();
            _reserveGear.Clear();
            int count = Math.Min(list.Count, BattleView.MaxReserve);
            ReserveRowCount = count;
            for (int i = 0; i < count; i++)
            {
                if (i == _reserveRows.Count) _reserveRows.Add(new ReserveRow(_reserveRoot, i, portraits, SelectReserve, HoverReserve));
                var cell = list.Cells[i];
                if (cell.Blank) { Ui.Show(_reserveRows[i].Root, false); continue; }
                int actor = cell.Id;
                var rm = view.FindReserve(actor);
                int hp = rm != null ? rm.Hp : 0, maxHp = rm != null ? rm.MaxHp : 0;
                int mp = rm != null ? rm.Mp : 0, maxMp = rm != null ? rm.MaxMp : 0;
                bool dead = rm != null && rm.Dead;
                bool stone = rm != null && rm.Stone;
                if (rm == null && (uint)actor < (uint)s.Save.Members.Count)
                {
                    var sm = s.Save.Members[actor];
                    hp = (int)sm.Hp; maxHp = (int)sm.MaxHp; mp = (int)sm.Mp; maxMp = (int)sm.MaxMp;
                    dead = hp <= 0;
                }
                int slot = rm != null && rm.Slot >= 0 ? rm.Slot : BattleHudView.ActorOf(s, actor)?.Slot ?? -1;
                if (slot >= 0)
                {
                    _reserveSlots.Add(slot);
                    _reserveGear.Add(rm != null ? rm.WeaponModel | (uint)rm.ArmourModel << 16 : 0u);
                }
                int portraitCell = portraits != null && actor >= 0 && actor < 8 ? portraits.AssignReserve(actor) : -1;
                string name = BattleData.Shared.Name(s, text, actor);
                _reserveRows[i].Show(actor, name, hp, maxHp, mp, maxMp, dead, stone, rm, text, i == cursor, cell.Locked, portraitCell);
            }
            for (int i = count; i < _reserveRows.Count; i++) Ui.Show(_reserveRows[i].Root, false);
            if (portraits != null) _reservePortraitsVersion = portraits.Version;
            StateView3D.Instance?.SetPortraitReserveSlots(_reserveSlots, _reserveGear);
        }

        private void HoverReserve(int row)
        {
            if (_reserveHovered == row && (_reserveCursor == row || _reserveIntent.Target >= 0)) return;
            _reserveHovered = row;
            SelectReserve(row, false);
        }

        private void SelectReserve(int row, bool confirm)
        {
            if (!ReserveOpen || (uint)row >= (uint)ReserveRowCount || row >= _reserveRows.Count) return;
            if (confirm && _reserveRows[row].Locked) confirm = false;
            if (_reserveCursor < 0 || !confirm && _reserveIntent.ConfirmPending) return;
            _reserveAttempts = 0;
            _reserveLastRequest = Time.realtimeSinceStartupAsDouble;
            _reserveIntent.Set(row, confirm);
            _reserveWalk.Begin(); // lane B476: one move of the player's
        }

        private CursorWalk _reserveWalk; // lane B476: the reserve list walk's quiet rule

        private void WalkReserve()
        {
            if (!ReserveOpen || _reserveIntent.Target < 0) return;
            var host = GameHost.Instance;
            if (host == null || !PanelOpen) { _reserveIntent.Clear(); return; }
            if (FfxuKeys.ScreenKeyboard()?.anyKey.wasPressedThisFrame == true
                || FfxuKeys.ScreenPad() is { } pad && GameInput.PressedPad(pad) != 0)
            { _reserveIntent.Clear(); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _reserveLastRequest > 2.0 || _reserveAttempts > 16) { _reserveIntent.Clear(); return; }
            if (host.View.Current is not { } state) return;
            if (_reserveWaiting && unchecked(state.Update - _reserveSentAt) < 5) return;
            _reserveWaiting = false;
            _reserveWalk.Observe(_reserveCursor); // lane B476
            int scan = _reserveIntent.Next(_reserveCursor, false);
            if (scan == 0) return;
            _reserveAttempts++;
            host.TapUpdates(scan, 2, _reserveWalk.Quiet(CursorWalk.MovesCursor(scan)));
            _reserveSentAt = state.Update;
            _reserveWaiting = true;
        }

        private sealed class ReserveRow
        {
            internal readonly VisualElement Root;
            internal int Actor { get; private set; } = -1;
            internal bool Locked { get; private set; }
            internal bool PortraitReady { get; private set; }
            private readonly Label _mark, _initial, _name, _status, _hpVal, _mpVal;
            private readonly VisualElement _hpStat, _hpFill, _mpFill;
            private readonly PortraitElement _portrait;
            private int _portraitCell = -1;
            private int _shownHp = -1, _shownMaxHp = -1, _shownMp = -1, _shownMaxMp = -1, _shownFlags = -1;
            private BattleHudView.HpState _hpState;
            private bool _selected, _ko, _locked;
            private int _touch = -1;
            private string _statusLang = "";
            private readonly List<byte[]> _statusSrc = new();
            private string _statusText = "";

            internal ReserveRow(VisualElement parent, int index, BattlePortraits portraits, Action<int, bool> select, Action<int> hover)
            {
                Root = new VisualElement { name = "reserve-row-" + index, pickingMode = PickingMode.Position };
                Root.AddToClassList("reserve-row");
                parent.Add(Root);

                _mark = Ui.Label(Root, "reserve-cursor");

                var avatar = new VisualElement { pickingMode = PickingMode.Ignore };
                avatar.AddToClassList("reserve-avatar");
                Root.Add(avatar);
                var disc = new VisualElement { pickingMode = PickingMode.Ignore };
                disc.AddToClassList("ctb-disc");
                avatar.Add(disc);
                _initial = Ui.Label(avatar, "reserve-initial");
                if (portraits != null)
                {
                    _portrait = new PortraitElement(portraits);
                    avatar.Add(_portrait);
                }
                var ring = new VisualElement { pickingMode = PickingMode.Ignore };
                ring.AddToClassList("ctb-ring");
                avatar.Add(ring);

                var body = new VisualElement { pickingMode = PickingMode.Ignore };
                body.AddToClassList("reserve-body");
                Root.Add(body);

                var top = new VisualElement { pickingMode = PickingMode.Ignore };
                top.AddToClassList("reserve-top");
                body.Add(top);
                _name = Ui.Label(top, "reserve-name");
                _status = Ui.Label(top, "reserve-status");

                var stats = new VisualElement { pickingMode = PickingMode.Ignore };
                stats.AddToClassList("reserve-stats");
                body.Add(stats);

                (_hpStat, _hpVal, _hpFill) = MakeStat(stats, "HP", "reserve-stat-hp", "party-value-hp", "party-fill-hp");
                (_, _mpVal, _mpFill) = MakeStat(stats, "MP", "reserve-stat-mp", "party-value-mp", "reserve-fill-mp");

                Root.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) hover(index);
                });
                Root.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.touch && _touch < 0) _touch = e.pointerId;
                });
                Root.RegisterCallback<PointerCancelEvent>(_ => _touch = -1);
                Root.RegisterCallback<PointerLeaveEvent>(e => { if (_touch == e.pointerId) _touch = -1; });
                Root.RegisterCallback<PointerUpEvent>(e =>
                {
                    if (_touch < 0 || e.pointerId != _touch) return;
                    _touch = -1;
                    select(index, true);
                    e.StopPropagation();
                });
                Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                    {
                        select(index, true);
                        e.StopPropagation();
                    }
                });
            }

            private static (VisualElement Stat, Label Value, VisualElement Fill) MakeStat(VisualElement parent, string tag, string statCls, string valCls, string fillCls)
            {
                var stat = new VisualElement { pickingMode = PickingMode.Ignore };
                stat.AddToClassList(statCls);
                parent.Add(stat);
                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("reserve-stat-head");
                stat.Add(head);
                Ui.Label(head, "reserve-tag", tag);
                var val = Ui.Label(head, "reserve-val");
                val.AddToClassList(valCls);
                var meter = new VisualElement { pickingMode = PickingMode.Ignore };
                meter.AddToClassList("reserve-meter");
                stat.Add(meter);
                var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.AddToClassList("reserve-fill");
                fill.AddToClassList(fillCls);
                meter.Add(fill);
                return (stat, val, fill);
            }

            internal void Show(int actor, string name, int hp, int maxHp, int mp, int maxMp, bool dead, bool stone,
                BattleView.ReserveMemberInfo rm, UiText text, bool selected, bool locked, int portraitCell)
            {
                Ui.Show(Root, true);
                Actor = actor;
                Locked = locked;
                Ui.Text(_name, name);
                Ui.Text(_initial, name.Length > 0 ? name.Substring(0, 1) : "");
                if (selected != _selected)
                {
                    _selected = selected;
                    Ui.Text(_mark, selected ? "▸" : "");
                    Root.EnableInClassList("reserve-row-selected", selected);
                }
                if (locked != _locked)
                {
                    _locked = locked;
                    Root.EnableInClassList("reserve-row-disabled", locked);
                }
                bool hpChanged = hp != _shownHp || maxHp != _shownMaxHp;
                bool koChanged = dead != _ko;
                if (hpChanged)
                {
                    _shownHp = hp; _shownMaxHp = maxHp;
                    float ratio = maxHp <= 0 ? 0 : Mathf.Clamp01((float)hp / maxHp);
                    _hpVal.text = hp + " / " + maxHp;
                    _hpFill.style.width = Length.Percent(ratio * 100);
                }
                if (mp != _shownMp || maxMp != _shownMaxMp)
                {
                    _shownMp = mp; _shownMaxMp = maxMp;
                    float ratio = maxMp <= 0 ? 0 : Mathf.Clamp01((float)mp / maxMp);
                    _mpVal.text = mp + " / " + maxMp;
                    _mpFill.style.width = Length.Percent(ratio * 100);
                }
                if (koChanged) { _ko = dead; Root.EnableInClassList("party-ko", dead); }
                if (hpChanged || koChanged)
                {
                    var hpState = BattleHudView.ClassifyHp(hp, maxHp, dead);
                    if (hpState != _hpState)
                    {
                        _hpState = hpState;
                        _hpStat.EnableInClassList(BattleHudView.HpLowClass, hpState == BattleHudView.HpState.Low);
                        _hpStat.EnableInClassList(BattleHudView.HpCriticalClass, hpState == BattleHudView.HpState.Critical);
                    }
                }
                UpdateStatus(dead, stone, rm, text);
                _portraitCell = portraitCell;
                RefreshPortrait();
            }

            internal void RefreshPortrait()
            {
                bool ready = _portrait != null && _portraitCell >= 0 && _portrait.Show(_portraitCell);
                PortraitReady = ready;
                Ui.Show(_initial, !ready);
            }

            private void UpdateStatus(bool dead, bool stone, BattleView.ReserveMemberInfo rm, UiText text)
            {
                int flags = (dead ? 1 : 0) | (stone ? 2 : 0) | (rm != null ? rm.Flags : 0);
                var list = rm?.Statuses;
                bool same = flags == _shownFlags && ReferenceEquals(_statusLang, text.Language) && SameList(list, _statusSrc);
                if (same) return;
                _shownFlags = flags;
                _statusLang = text.Language;
                _statusSrc.Clear();
                string joined = "";
                if (dead) joined = "KO";
                else if (stone) joined = "Petrified";
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        _statusSrc.Add(list[i]);
                        string s = text.Raw(list[i]);
                        if (s.Length == 0) continue;
                        if (joined.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        joined = joined.Length == 0 ? s : joined + " · " + s;
                    }
                }
                _statusText = joined;
                Ui.Text(_status, _statusText);
                Ui.Show(_status, _statusText.Length > 0);
            }

            private static bool SameList(List<byte[]> a, List<byte[]> b)
            {
                int ac = a?.Count ?? 0;
                if (ac != b.Count) return false;
                for (int i = 0; i < ac; i++)
                    if (!ReferenceEquals(a[i], b[i])) return false;
                return true;
            }
        }

        /// <summary>Lane B374 review: repositions the help box once the panel's layout settles and reveals it.</summary>
        internal void OnPanelGeometryChanged()
        {
            if (!PanelOpen) return;
            PlaceHelp();
            if (_gilHelpWaitLayout)
            {
                _gilHelpWaitLayout = false;
                _helpBox.style.visibility = _gilHelpWantVisible ? Visibility.Visible : Visibility.Hidden;
            }
        }

        /// <summary>
        /// The help box sits on the window's top edge, as wide as it: pinned to the same bottom-left corner of the
        /// safe area, raised by the window's height, so it moves only when the window's size does.
        /// </summary>
        private void PlaceHelp()
        {
            float height = _panel.resolvedStyle.height, width = _panel.resolvedStyle.width;
            if (float.IsNaN(height) || height <= 0) return;
            _helpBox.style.left = BattleLayout.Margin;
            _helpBox.style.width = width;
            _helpBox.style.bottom = BattleLayout.Margin + height + HelpGap;
        }

        /// <summary>
        /// A list cell's name. Most are kernel ids (an item, a command, a monster's ability: <c>id &gt;&gt; 12</c> 2 to
        /// 6), but the summon lists (Summon, and Yuna's Grand Summon) hold battler indices: 8 Valefor, 9 Ifrit...
        /// (lane B28; FFXU drew them as 0x0008). Those are named as the CTB bar names them.
        /// </summary>
        internal static string RowName(Snapshot s, UiText text, int id) =>
            IsBattler(id) ? BattleData.Shared.Name(s, text, id) : text.Kernel(id);

        /// <summary>A list cell that holds a party battler's index (a summon list's aeon), not a kernel id.</summary>
        internal static bool IsBattler(int id) => id >= 0 && id < BattlerInfo.FirstMonster;

        private const float HelpGap = 8;

        // lane B28: whether the game aims at a whole side now, and its battlers (the target mask's bits)
        private bool _wholeSide;
        private readonly List<int> _sideIds = new();
        private double _sideConfirmed = -1;

        /// <summary>
        /// Confirms the game's target as it stands (a whole side): one Confirm tap, as the game's own key would, not a
        /// walk. A second click before the game has taken the first is not sent again.
        /// </summary>
        private void ConfirmSide()
        {
            if (_aim.ConfirmLocked) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _sideConfirmed < .4) return;
            _sideConfirmed = now;
            _aim.LockConfirm(now, _shown?.Update ?? 0);
            SideConfirms++;
            GameHost.Instance?.TapUpdates(CommandList.Confirm, 2);
        }
        private static readonly bool OldSideClick = GameSettings.Flag("no-side-confirm");
        /// <summary>For the checks: Confirms sent for a whole side.</summary>
        internal static int SideConfirms;
        /// <summary>The window kind of the game's left page (<c>TOBtlSetCommand</c> with 0xffff).</summary>
        internal const int SpecialsWindow = 0xc;
        /// <summary>The window kind of the game's right page (Weapon, Armor, Escape…).</summary>
        internal const int RightWindow = 0xd;

        /// <summary>The help box, for the layout checks.</summary>
        internal VisualElement HelpBox => _helpBox;

        /// <summary>For the checks: the shown target marks' boxes (panel points).</summary>
        internal List<Rect> MarkBounds
        {
            get
            {
                _markBounds.Clear();
                for (int i = 0; i < _handsOpen && i < _hands.Count; i++)
                    if (_hands[i].Mark.resolvedStyle.display != DisplayStyle.None) _markBounds.Add(_hands[i].Mark.worldBound);
                return _markBounds;
            }
        }
        private readonly List<Rect> _markBounds = new();

        /// <summary>
        /// Lane B85 (part 1): what a click on a target battler does.
        /// Hover never sends input to the game; a first click on a non-current target aims (swapping sides when on the
        /// other side); a click on the current target (or a second click while already walking there) confirms;
        /// whole-side aims confirm on any member of the aimed side.
        /// </summary>
        internal enum TargetClickAction { None, Aim, Confirm, ConfirmSide }

        internal static TargetClickAction ClickAction(int actor, int currentTarget, int walkingTo,
            bool wholeSide, bool onAimedSide, bool onOtherSide, bool inSideMask)
        {
            if (actor < 0) return TargetClickAction.None;
            if (wholeSide)
            {
                if (inSideMask && (walkingTo < 0 || actor == walkingTo)) return TargetClickAction.ConfirmSide;
                if (!onAimedSide && !onOtherSide) return TargetClickAction.None;
                return actor == walkingTo ? TargetClickAction.Confirm : TargetClickAction.Aim;
            }
            if (!onAimedSide && !onOtherSide) return TargetClickAction.None;
            if (onAimedSide && actor == currentTarget && walkingTo < 0) return TargetClickAction.Confirm;
            if (actor == walkingTo) return TargetClickAction.Confirm;
            return TargetClickAction.Aim;
        }

        /// <summary>
        /// Lane B85 (part 1): tracks a mouse press-to-release over 3D battle bodies. Latches the body under the press
        /// so a press and release that drift onto another body count as a click on the body under the press (never the
        /// body drifted onto).
        /// </summary>
        internal struct BodyPressTracker
        {
            internal int PressedActor { get; private set; }
            internal bool Holding { get; private set; }

            internal void Reset() { PressedActor = -1; Holding = false; }

            internal int Step(int hovered, bool overUi, bool pressed, bool isPressed, bool released)
            {
                if (!Holding)
                {
                    if (!pressed) return -1;
                    if (overUi || hovered < 0) return -1;
                    PressedActor = hovered;
                    Holding = isPressed && !released;
                    return hovered;
                }
                if (released || !isPressed)
                {
                    Holding = false;
                    PressedActor = -1;
                }
                return -1;
            }
        }

        internal TargetClickAction ClickTarget(int actor, bool fromBody = false)
        {
            if (_handsOpen == 0 || _aim.ConfirmLocked) return TargetClickAction.None;
            var action = ClickAction(actor, _currentTarget, _aim.Want, _wholeSide,
                _targetIds.Contains(actor), _otherIds.Contains(actor), _sideIds.Contains(actor));
            switch (action)
            {
                case TargetClickAction.Aim:
                    if (fromBody) BodyAims++;
                    Aim(actor, false);
                    break;
                case TargetClickAction.Confirm:
                    if (fromBody) BodyConfirms++;
                    Aim(actor, true);
                    break;
                case TargetClickAction.ConfirmSide:
                    if (fromBody) BodyConfirms++;
                    ConfirmSide();
                    break;
            }
            return action;
        }

        /// <summary>
        /// Lane B28 / B85: each frame while the game picks a target, reads which battler's drawn pixels sit under the
        /// mouse (quarter-res ID pass read back one frame late, falling back to screen bounding boxes only before the
        /// first ID read arrives). Hover highlights only (sends nothing to the game, camera stays still); first click
        /// aims, second click confirms. A pointer over FFXU's own UI is not over a body.
        /// </summary>
        private void PickBodies(UnityEngine.Camera? camera)
        {
            _bodies.Clear(); _weaponBodies.Clear(); _otherBodies.Clear(); _otherWeaponBodies.Clear(); _pickActors.Clear();
            int hovered = -1;
            var s = _shown;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var host = GameHost.Instance;
            var pointer = mouse != null ? mouse.position.ReadValue() : new Vector2(-1, -1);
            // lane B497: not while the battle's free camera has the mouse
            bool input = host != null && host.Focused && !host.Captured && !PcMenuRouting.Claimed
                && !Cameras.CameraModes.BattleInputTaken;
            if (_targeting && s != null && camera != null && StateView3D.Instance is { } world && _root.panel != null)
            {
                var panel = _root.panel.visualTree.worldBound;
                for (int k = 0; k < _targetIds.Count + _otherIds.Count; k++)
                {
                    bool other = k >= _targetIds.Count;
                    int actor = other ? _otherIds[k - _targetIds.Count] : _targetIds[k];
                    _pickActors.Add(actor);
                    if (BattleHudView.ActorOf(s, actor) is not { } a) continue;
                    _bodyRenderers.Clear();
                    if (!world.Renderers(a.Slot, _bodyRenderers)) continue;
                    var b = _bodyRenderers[0].bounds;
                    for (int i = 1; i < _bodyRenderers.Count; i++) b.Encapsulate(_bodyRenderers[i].bounds);
                    if (ScreenBox(camera, b, panel) is { } box) (other ? _otherBodies : _bodies).Add((actor, box));
                    // lane B108: held weapons get separate screen boxes so hovering or clicking a weapon picks its holder
                    // without inflating the body's AABB across empty air
                    if (!ActorGroup.Disabled)
                    {
                        _heldSlots.Clear();
                        ActorGroup.CollectHeldSlots(s.Actors, a.Slot, _heldSlots, BattleData.Shared.View);
                        var weaponList = other ? _otherWeaponBodies : _weaponBodies;
                        for (int h = 0; h < _heldSlots.Count; h++)
                        {
                            _bodyRenderers.Clear();
                            if (!world.Renderers(_heldSlots[h], _bodyRenderers)) continue;
                            var wb = _bodyRenderers[0].bounds;
                            for (int i = 1; i < _bodyRenderers.Count; i++) wb.Encapsulate(_bodyRenderers[i].bounds);
                            if (ScreenBox(camera, wb, panel) is { } wbox) weaponList.Add((actor, wbox));
                        }
                    }
                }
                if (mouse != null && input && Screen.width > 0 && Screen.height > 0)
                {
                    if (_aim.ConfirmLocked)
                    {
                        _bodyPress.Reset();
                        _pressEventPending = false;
                    }
                    else
                    {
                        hovered = PickBodyAt(pointer, panel, out bool overUi);
                        bool pressed = _pressEventPending || mouse.leftButton.wasPressedThisFrame;
                        int pressHovered = hovered;
                        bool pressOverUi = overUi;
                        if (_pressEventPending)
                        {
                            _pressEventPending = false;
                            pressHovered = PickBodyAt(_pressEventPos, panel, out pressOverUi);
                        }
                        int clickedActor = _bodyPress.Step(pressHovered, pressOverUi,
                            pressed, mouse.leftButton.isPressed, mouse.leftButton.wasReleasedThisFrame);
                        if (clickedActor >= 0) ClickTarget(clickedActor, fromBody: true);
                    }
                }
                else
                {
                    _bodyPress.Reset();
                    _pressEventPending = false;
                }
            }
            else
            {
                _bodyPress.Reset();
                _pressEventPending = false;
            }
            BodyHovered = hovered;
            int outlineHover = _aim.ConfirmLocked ? -1 : _ctbHovered >= 0 ? _ctbHovered : _listHovered >= 0 ? _listHovered : hovered;
            if (outlineHover >= 0 && !_targetIds.Contains(outlineHover) && !_otherIds.Contains(outlineHover)) outlineHover = -1;
            HoveredTarget = outlineHover;
            bool needPick = _targeting && !_aim.ConfirmLocked && mouse != null && input;
            if (s != null) _outline.Update(s, _targeting, _side, _aimMask, outlineHover, needPick ? _pickActors : null);
        }

        private int PickBodyAt(Vector2 screenPos, Rect panel, out bool overUi)
        {
            var at = new Vector2(screenPos.x * panel.width / Screen.width, (Screen.height - screenPos.y) * panel.height / Screen.height);
            overUi = _root.panel.Pick(at) is { } picked && picked != _root && picked.pickingMode == PickingMode.Position;
            if (overUi) return -1;
            if (_outline.TryPickAt(screenPos, Screen.width, Screen.height, out int idPicked))
                return idPicked >= 0 && (_targetIds.Contains(idPicked) || _otherIds.Contains(idPicked)) ? idPicked : -1;
            // Fallback only while the first async ID readback is in flight.
            int hovered = BodyAtWithWeapons(_bodies, _weaponBodies, at, out float hoveredArea);
            if (_otherBodies.Count > 0 || _otherWeaponBodies.Count > 0)
            {
                int other = BodyAtWithWeapons(_otherBodies, _otherWeaponBodies, at, out float otherArea);
                if (other >= 0 && (hovered < 0 || otherArea < hoveredArea)) hovered = other;
            }
            return hovered;
        }

        // lane B28: the battler the game's target cursor is being walked to
        private readonly AimWalk _aim = new();

        /// <summary>
        /// Aims the game's target cursor at <paramref name="actor"/> (and with <paramref name="confirm"/> confirms it
        /// there): the game's own keys walk along the side (and swap it first for a battler on the other side), read
        /// back each step; which keys do which is the battle's layout (lane B49, <see cref="AimWalk"/>).
        /// </summary>
        private void Aim(int actor, bool confirm)
        {
            if (AimTrace) Debug.Log($"ffx aim: aim at {actor}{(confirm ? " and confirm" : "")} (walking to {_aim.Want})");
            _aim.Aim(actor, confirm, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>
        /// One frame of the walk: a tap once the game has taken the last one; Confirm on arrival. A key or pad button of
        /// the player's own drops it (the player's input wins over a walk the mouse started).
        /// </summary>
        private void WalkAim()
        {
            if (!_targeting || _shown?.Menus.BattleTarget == null) _aim.PickClosed();
            if (_aim.Want < 0 && !_aim.ConfirmLocked) return;
            var host = GameHost.Instance;
            if (host == null) return;
            if (FfxuKeys.ScreenKeyboard()?.anyKey.wasPressedThisFrame == true
                || FfxuKeys.ScreenPad() is { } pad && GameInput.PressedPad(pad) != 0
                || FfxuKeys.ScreenInputFree() && PcMenuRouting.MouseBackPressed(UnityEngine.InputSystem.Mouse.current))
            { _aim.Cancel(); return; }
            var s = _shown;
            var t = s?.Menus.BattleTarget;
            int wanted = _aim.Want;
            int key = _aim.Tick(_targeting && s != null && t != null, t?.Character ?? -1, t?.Count ?? 0, t?.Side ?? 0,
                t?.Mask ?? 0, t?.Switchable ?? false, wanted >= 0 && (_targetIds.Contains(wanted) || _otherIds.Contains(wanted)),
                BattleData.Shared.View.CursorType, s?.Update ?? 0, Time.realtimeSinceStartupAsDouble, out bool quiet,
                s?.Menus.BattleCharacter ?? -1);
            if (AimTrace && key == 0 && _aim.Want < 0 && wanted >= 0)
                Debug.Log(t?.Character == wanted ? $"ffx aim: arrived at {wanted}" : $"ffx aim: walk to {wanted} dropped (cursor {t?.Character} side {t?.Side} listed {_targetIds.Contains(wanted) || _otherIds.Contains(wanted)})");
            if (key == 0) return;
            if (AimTrace) Debug.Log($"ffx aim: want {_aim.Want} key 0x{key:x} cursor {t?.Character} side {t?.Side} count {t?.Count} mask 0x{t?.Mask:x} layout {BattleData.Shared.View.CursorType} update {s?.Update}");
            host.TapUpdates(key, 2, quiet);
            if (key == CommandList.Confirm) { AimConfirms++; AimConfirmedMask = t?.Mask ?? 0; }
        }
        /// <summary>For the checks: Confirms sent at the end of an aim walk.</summary>
        internal static int AimConfirms;
        /// <summary>For the checks (lane B49): the game's target bits when the last aim walk confirmed.</summary>
        internal static uint AimConfirmedMask;
        /// <summary>Lane B49 (checks): <c>--aim-trace</c> logs every tap of the aim walk with the target window it was planned from.</summary>
        private static readonly bool AimTrace = GameSettings.Flag("aim-trace");
        private int _tracedLayout = -2;
        private bool _tracedOpen;

        /// <summary>The battler whose box holds <paramref name="at"/>, the smallest box first; -1 none.</summary>
        internal static int BodyAt(IReadOnlyList<(int Actor, Rect Box)> bodies, Vector2 at)
        {
            int best = -1; float area = float.MaxValue;
            foreach (var (actor, box) in bodies)
            {
                if (!box.Contains(at)) continue;
                float a = box.width * box.height;
                if (a < area) { area = a; best = actor; }
            }
            return best;
        }

        /// <summary>
        /// Lane B108: the battler whose body or held-weapon box holds <paramref name="at"/>, smallest box first; -1 none.
        /// </summary>
        internal static int BodyAtWithWeapons(
            IReadOnlyList<(int Actor, Rect Box)> bodies,
            IReadOnlyList<(int Actor, Rect Box)> weapons,
            Vector2 at,
            out float bestArea)
        {
            int best = -1;
            bestArea = float.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                var (actor, box) = bodies[i];
                if (!box.Contains(at)) continue;
                float a = box.width * box.height;
                if (a < bestArea) { bestArea = a; best = actor; }
            }
            for (int i = 0; i < weapons.Count; i++)
            {
                var (actor, box) = weapons[i];
                if (!box.Contains(at)) continue;
                float a = box.width * box.height;
                if (a < bestArea) { bestArea = a; best = actor; }
            }
            return best;
        }

        /// <summary>A world box's screen box in panel points (top-left origin); null when it is behind the camera.</summary>
        private static Rect? ScreenBox(UnityEngine.Camera camera, Bounds b, Rect panel)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            var c = b.center; var e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = c + new Vector3((i & 1) != 0 ? e.x : -e.x, (i & 2) != 0 ? e.y : -e.y, (i & 4) != 0 ? e.z : -e.z);
                var v = camera.WorldToViewportPoint(corner);
                if (v.z <= 0) return null;
                x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
            }
            return Rect.MinMaxRect(x0 * panel.width, (1 - y1) * panel.height, x1 * panel.width, (1 - y0) * panel.height);
        }

        /// <summary>Lane B14: the target marks draw above the Esc menu, so they are hidden while it is open.</summary>
        internal void Cover()
        {
            for (int i = 0; i < _hands.Count; i++) Ui.Show(_hands[i].Mark, false);
            // the outline and the bodies too (Place stops while the Esc menu is up), and no walk runs on under it
            _outline.Clear();
            _bodies.Clear(); _weaponBodies.Clear(); _otherBodies.Clear(); _otherWeaponBodies.Clear(); _pickActors.Clear();
            BodyHovered = HoveredTarget = _ctbHovered = _listHovered = -1;
            _aim.Cancel();
            _bodyPress.Reset();
            _pressEventPending = false;
            CloseReserve();
            _gil.Hide();
            _wasGilOpen = false;
            _gilHelpWaitLayout = false;
        }

        /// <summary>The outline's pass and results screen's GPU resources freed (the UI's teardown).</summary>
        internal void Dispose()
        {
            UnityEngine.InputSystem.InputSystem.onEvent -= OnInputEvent;
            CloseReserve();
            _gil.Hide();
            _wasGilOpen = false;
            _gilHelpWaitLayout = false;
            _aeon.Dispose();
            _outline.Dispose();
            _end.Dispose();
            _statusTooltip.Dispose();
        }

        internal void Place()
        {
            _end.Tick(Time.unscaledDeltaTime);
            _aeon.Tick();
            if (_targeting) _sensor.PulseEnemyOd((int)(Time.realtimeSinceStartup * 2) % 2 == 0);
            if (PanelOpen)
            {
                PlaceHelp();
                if (_gilHelpWaitLayout && Time.frameCount != _gilHelpWaitFrame)
                {
                    _gilHelpWaitLayout = false;
                    _helpBox.style.visibility = _gilHelpWantVisible ? Visibility.Visible : Visibility.Hidden;
                }
            }
            if (_gil.Open && GameHost.Instance is { } gilHost && gilHost.View.Current is { } gilState)
            {
                var gilPad = FfxuKeys.ScreenPad();
                bool pressed = FfxuKeys.ScreenKeyboard()?.anyKey.wasPressedThisFrame == true
                    || gilPad != null && (GameInput.PressedPad(gilPad) != 0 || GameInput.FreshPadDirMask(gilPad) != 0)
                    || FfxuKeys.ScreenInputFree() && PcMenuRouting.MouseBackPressed(UnityEngine.InputSystem.Mouse.current);
                _gil.Walk(gilHost, gilState.Update, pressed);
            }
            if (ReserveOpen)
            {
                WalkReserve();
                var portraits = BattleHudView.Current?.Portraits;
                if (portraits != null && portraits.Version != _reservePortraitsVersion)
                {
                    _reservePortraitsVersion = portraits.Version;
                    for (int i = 0; i < ReserveRowCount && i < _reserveRows.Count; i++)
                        _reserveRows[i].RefreshPortrait();
                }
            }
            var camera = Ui.Camera;
            PickBodies(camera);
            WalkAim();
        }

        /// <summary>
        /// Projects a target hand's viewport point into panel coordinates, rejecting behind-camera, off-screen, or
        /// non-finite values and unlaid-out panels so no hand writes NaN or sticks at the screen edge.
        /// </summary>
        internal static bool ProjectHand(Vector3 viewport, float width, float height, out float left, out float top)
        {
            left = top = 0f;
            if (!(width > 0f) || !(height > 0f) || !float.IsFinite(width) || !float.IsFinite(height)) return false;
            if (!(viewport.z > 0f) || !float.IsFinite(viewport.x) || !float.IsFinite(viewport.y)) return false;
            if (viewport.x < -0.1f || viewport.x > 1.1f || viewport.y < -0.1f || viewport.y > 1.1f) return false;
            left = viewport.x * width - 11f;
            top = (1f - viewport.y) * height - 30f;
            return float.IsFinite(left) && float.IsFinite(top);
        }

        /// <summary>
        /// Lane B146: the target hands over their battlers, each frame after the camera is placed and the models posed
        /// (<see cref="UiFollowers"/>, 125), at the body's drawn place.
        /// </summary>
        internal void PlaceFollowers()
        {
            var camera = Ui.Camera;
            float rw = _root.layout.width, rh = _root.layout.height;
            for (int i = 0; i < _hands.Count; i++)
            {
                var hand = _hands[i];
                if (i >= _handsOpen || camera == null) { Ui.Show(hand.Mark, false); continue; }
                // lane B146: the body's drawn place this frame, not the one the target list was built at
                if (GameHost.Instance?.View.Current is { } s && BattleHudView.ActorOf(s, _handBattlers[i]) is { } a)
                    _hands[i] = hand = (hand.Mark, HandPoint(a));
                bool show = ProjectHand(camera.WorldToViewportPoint(hand.Point), rw, rh, out float left, out float top);
                Ui.Show(hand.Mark, show);
                if (!show) continue;
                hand.Mark.style.left = left;
                hand.Mark.style.top = top;
            }
        }
    }
}
