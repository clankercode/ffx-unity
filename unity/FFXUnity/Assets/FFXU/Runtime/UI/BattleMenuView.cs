using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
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
        private readonly VisualElement _root, _panel, _helpBox;
        private readonly Label _who, _title, _target, _help;
        private int _specialsKey = -1;
        /// <summary>The left page's tab text: "Overdrive", "Trigger" or both ("" none).</summary>
        internal string Specials { get; private set; } = "";
        /// <summary>
        /// Lane B28: the command window's pages as a row of tabs on its top edge, in the game's d-pad order: the left
        /// page (Overdrive, Trigger Commands) when it opens, the main page, the right page (Weapon, Armor, Escape…)
        /// when it lists a command. The one lit is the page the game's own window record is on.
        /// </summary>
        private readonly VisualElement _tabs;
        private readonly Label[] _tab = new Label[3];
        private int _tabsKey = -1;
        /// <summary>For the checks: the tab lit, and the tabs shown (bits by <see cref="PageTab"/>).</summary>
        internal PageTab TabLit { get; private set; } = PageTab.None;
        internal int TabsShown { get; private set; }
        internal Label TabOf(PageTab t) => _tab[(int)t];
        private readonly MenuList _commands, _targets;
        private readonly List<string> _rows = new(), _targetNames = new(), _targetHps = new();
        private readonly List<bool> _enabled = new(), _greyed = new();
        private readonly List<string> _counts = new();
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
        private readonly BattleEndView _end;
        private readonly BattleStatusLine _status;
        /// <summary>Lane B80: the gear comparison beside the window while a Weapon or Armor list is open.</summary>
        private readonly GearComparePane _gear;
        internal GearComparePane Gear => _gear;
        private readonly SensorView _sensor;
        internal BattleStatusLine Status => _status;
        internal SensorView Sensor => _sensor;
        internal MenuList Targets => _targets;
        internal IReadOnlyList<int> TargetIds => _targetIds;
        internal IReadOnlyList<string> TargetNames => _targetNames;
        private int _handsOpen, _top, _aboveKey = -1, _belowKey = -1;
        private readonly Label _above, _below;
        /// <summary>The rows of commands shown at once: the game's longer lists (items, magic) scroll under the cursor.</summary>
        private const int MaxRows = 8;
        /// <summary>The lines of a list laid out in columns shown at once (the game shows three).</summary>
        private const int MaxGridLines = 5;
        /// <summary>The command window's width for one column and for the game's grids (items, magic, skills).</summary>
        private const float Width = 310, GridWidth = 600;
        private int _columnsShown = -1;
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
        // lane B49: the other side's bodies while the side can swap (a click there swaps and confirms)
        private readonly List<(int Actor, Rect Box)> _otherBodies = new();
        private readonly List<(int Actor, Rect Box)> _otherWeaponBodies = new();
        private Vector2 _lastPointer = new(-1, -1);
        /// <summary>For the checks: the battler under the mouse (-1 none), and the bodies' screen boxes (panel points).</summary>
        internal int BodyHovered { get; private set; } = -1;
        internal IReadOnlyList<(int Actor, Rect Box)> Bodies => _bodies;
        /// <summary>Lane B49, for the checks: the other side's bodies while the side can swap (a click there swaps).</summary>
        internal IReadOnlyList<(int Actor, Rect Box)> OtherBodies => _otherBodies;
        /// <summary>For the checks: aims and confirms sent by a body under the mouse.</summary>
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
            _who = Ui.Label(_panel, "battle-who");
            _title = Ui.Label(_panel, "ui-title");
            _above = Ui.Label(_panel, "battle-more"); _commands = ui.Menu(_panel, "commands"); _below = Ui.Label(_panel, "battle-more");
            _target = Ui.Label(_panel, "battle-target"); _targets = ui.Menu(_panel, "targets");
            // The help line in a box of its own above the window, two lines high whatever it says (lane B21): as the
            // window's last child a help of another line count moved every row under a still pointer.
            _helpBox = new VisualElement { name = "battle-help-box", pickingMode = PickingMode.Ignore };
            _helpBox.AddToClassList("battle-help-box");
            safe.Add(_helpBox);
            _help = Ui.Label(_helpBox, "battle-help");
            _sensor = new SensorView(safe, _helpBox, _help, Looks.LiveLook.Classic);
            _gear = new GearComparePane(safe, root);
            _end = new BattleEndView(root, ui);
            _status = new BattleStatusLine(root);
            Ui.Show(_panel, false);
            BattleData.Shared.PickTarget = (actor, confirm) =>
            {
                // a whole side is aimed at: a click on any of it confirms the side (a pointer only shows it)
                if (_handsOpen == 0) return;
                // lane B49: a click on the other side swaps to it (the game's own swap key, which the battle's layout
                // names) and confirms the one clicked there; a pointer alone never swaps the side
                if (confirm && _otherIds.Contains(actor)) { Aim(actor, true); return; }
                if (_wholeSide) { if (confirm && _sideIds.Contains(actor)) ConfirmSide(); return; }
                if (_targetIds.Contains(actor)) Aim(actor, confirm);
            };
            // "All enemies" / "All allies": the heading is a button too
            _target.pickingMode = PickingMode.Position;
            _target.RegisterCallback<ClickEvent>(e =>
            {
                if (!_wholeSide || e.button != 0) return;
                ConfirmSide();
                e.StopPropagation();
            });
        }

        private int _lookRevision = Looks.LiveLook.Revision;

        internal void Render(Snapshot s, UiText text)
        {
            if (s.World.Battle && _lookRevision != Looks.LiveLook.Revision)
            {
                // lane B67/B75: F7 in a battle: the tabs' and the Sensor's colours follow the look (skip hidden field repaints)
                _lookRevision = Looks.LiveLook.Revision;
                _tabs.EnableInClassList("battle-tabs-classic", Looks.LiveLook.Classic);
                _sensor.SetClassic(Looks.LiveLook.Classic);
            }
            _end.Render(s, text);
            _status.Render(s, text);
            var sensor = BattleData.Shared.Sensor;
            _sensor.RenderScan(s, text, sensor);
            var m = s.Menus;
            var target = m.BattleTarget;
            bool targeting = target.Open && !s.Boosters.AutoBattle;
            bool open = s.World.Battle && !m.EscMenu && !m.BattleEnd.Open && (targeting || m.BattleWindow != 0 && m.BattleDepth >= 0 && m.BattleIds.Length >= 2);
            // while a command runs or the battle is ending the game's windows are shut (its target record stays set until the next turn)
            if (BattleData.Shared.View.ActingActor != BattleView.NoActor
                || BattleData.Shared.Available && !BattleData.Shared.View.BattleActive) open = false;
            PanelOpen = open;
            _shown = s; _targeting = open && targeting; _side = target.Side; _aimMask = target.Mask;
            if (AimTrace && s.World.Battle && (BattleData.Shared.View.CursorType != _tracedLayout || target.Open != _tracedOpen))
            {
                _tracedLayout = BattleData.Shared.View.CursorType; _tracedOpen = target.Open;
                Debug.Log($"ffx aim: layout {_tracedLayout} target window {(target.Open ? "open" : "shut")} side {target.Side} switchable {target.Switchable} in {s.World.Level} update {s.Update}");
            }
            Ui.Show(_panel, open);
            Ui.Show(_helpBox, open);
            _handsOpen = 0;
            if (!open) { _gear.Hide(); return; }
            string who = m.BattleCharacter < 0 ? "" : BattleHudView.Name(s, text, m.BattleCharacter);
            Ui.Show(_who, who.Length > 0);
            Ui.Text(_who, who);
            RenderTabs(m, targeting);
            // lane B28: the tabs say which page this is; the heading only says when a target is being picked
            Ui.Show(_title, targeting);
            Ui.Text(_title, targeting ? "Target" : "");
            // The list as the game lays it out (lane B21): its columns from the battle view's record of the open level,
            // with each cell's id, whether the game greys it and its number. Down moves the game's cursor a whole line
            // of entries and Right one, so the rows are drawn as that grid and the keys move over them as in the game.
            var list = BattleData.Shared.View.List;
            bool known = StagedIds == null && list.Open && list.Depth == m.BattleDepth && list.Count > 0;
            int total = StagedIds != null ? StagedIds.Length / 2 : known ? list.Count : m.BattleIds.Length / 2;
            int columns = StagedIds != null ? Math.Max(1, StagedColumns) : known ? Math.Max(1, list.Columns) : 1;
            int cursor = targeting ? -1 : StagedIds != null ? StagedCursor : known ? list.Cursor : m.BattleCursor;
            if (cursor >= total) cursor = total - 1;
            if (columns != _columnsShown)
            {
                _columnsShown = columns;
                _commands.SetColumns(columns);
                _panel.style.width = columns > 1 ? GridWidth : Width;
                _panel.EnableInClassList("battle-grid", columns > 1);
            }
            // A window of the list around the game's cursor, whole lines at a time, so a long list never grows off the
            // screen. The window is part of the list's scope: a row asked for with the pointer is forgotten when the
            // list scrolls.
            int lines = (total + columns - 1) / columns, shown = columns > 1 ? MaxGridLines : MaxRows;
            int topLine = ListWindow.Top(_top / columns, cursor < 0 ? -1 : cursor / columns, lines, shown);
            _top = topLine * columns;
            _rows.Clear(); _enabled.Clear(); _counts.Clear(); _greyed.Clear();
            int cells = Math.Min(lines, shown) * columns;
            for (int i = _top; i < _top + cells; i++)
            {
                // a grid keeps every cell of its last line (blank past the list's end), so the box keeps its size
                if (i >= total) { _rows.Add(""); _enabled.Add(false); _counts.Add(""); _greyed.Add(false); continue; }
                int id = StagedIds != null ? StagedIds[2 * i] | StagedIds[2 * i + 1] << 8
                    : known ? list.Cells[i].Id : m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8;
                bool blank = id == ListCell.Empty || known && list.Cells[i].Blank;
                // a piece of gear (Weapon, Armor) is named from its equipment record, as the help line names it
                _rows.Add(blank ? "" : known && list.Cells[i].Gear >= 0 ? text.GearName(list.Cells[i].Gear) : RowName(s, text, id));
                _enabled.Add(!blank);
                // battle-ui-3: what the game greys (TOCheckBtlCommandUse below 0: a tutorial's locked command, too
                // little MP, nothing left to throw)
                _greyed.Add(!blank && known && list.Cells[i].Locked);
                // the number the game draws at the cell's right: an item's count, a spell's MP; on the left page each
                // row says what it is, an Overdrive (it costs the gauge) or a Trigger Command
                string count = !blank && known && list.Cells[i].HasValue ? Number(list.Cells[i].Value) : "";
                if (!blank && known && count.Length == 0 && list.Window == SpecialsWindow) count = list.Cells[i].Overdrive ? "Overdrive" : "Trigger";
                _counts.Add(count);
            }
            _commands.Base = _top; _commands.Total = total;
            _commands.Present(_rows, cursor < 0 ? -1 : cursor - _top, m.BattleDepth * 32 + m.BattleCharacter + _top * 4096, _enabled, null, _counts, _greyed);
            // what is above and below the window: entries that show something (the game's grids pad with empty cells)
            int above = 0, below = 0;
            for (int i = 0; i < total; i++)
            {
                if (i >= _top && i < _top + cells) continue;
                bool shownCell = StagedIds != null || (known ? !list.Cells[i].Blank : !UiText.Empty(m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8));
                if (!shownCell) continue;
                if (i < _top) above++; else below++;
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
            // the game's help line for the command under its cursor (empty while the game shows none). While aiming,
            // Sensor (or a previously Scanned fiend) supplies the targeted fiend's affinities, statuses and help text.
            if (targeting)
            {
                bool showHelpBox = _sensor.RenderTargetHelp(text, sensor);
                _helpBox.style.visibility = showHelpBox ? Visibility.Visible : Visibility.Hidden;
            }
            else
            {
                _sensor.ClearTargetHelp();
                string help = text.BattleHelp(s);
                // the box keeps its place and size; an empty help hides only its text
                _helpBox.style.visibility = help.Length > 0 ? Visibility.Visible : Visibility.Hidden;
                Ui.Text(_help, help);
            }
            PlaceHelp();
            if (!targeting) return;
            _targetNames.Clear(); _targetHps.Clear();
            int active = TargetList.Build(BattleData.Shared.View, target, s.Battlers, _targetIds, _otherIds);
            for (int i = 0; i < _targetIds.Count; i++)
            {
                int id = _targetIds[i];
                _targetNames.Add(BattleHudView.Name(s, text, id));
                _targetHps.Add(SensorModel.TargetHpText(sensor, id));
            }
            // a row aims by the game's own cursor walk (Aim), not by the list's own Up/Down: which of the game's keys
            // walk the side and which swap it is the battle's (lane B49, AimWalk.Keys)
            _targets.Present(_targetNames, active, target.Side, null, (row, confirm) => { if (row < _targetIds.Count) Aim(_targetIds[row], confirm); }, _targetHps, null);
            // The heading says "Target" and the list marks the one aimed at. A command that takes a whole side says
            // so in a line of its own (the list can mark only one row).
            int aimed = 0;
            for (uint mask = target.Mask; mask != 0; mask &= mask - 1) aimed++;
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
                    _root.Add(mark);
                    mark.RegisterCallback<ClickEvent>(e =>
                    {
                        // lane B28: on a whole side every mark confirms it; walking the game's cursor to one battler
                        // there would only swap the side or narrow the aim, and the click did nothing
                        if (_wholeSide) { ConfirmSide(); e.StopPropagation(); return; }
                        int actor = (int)mark.userData;
                        if (_targetIds.Contains(actor)) { Aim(actor, true); e.StopPropagation(); }
                    });
                    _hands.Add((mark, Vector3.zero));
                }
                var hand = _hands[_handsOpen].Mark;
                hand.userData = i; hand.EnableInClassList("target-mark-on", _wholeSide || i == target.Character);
                // lane R5: over the body where it is drawn (a KO'd fighter's ragdoll lies where it fell)
                _hands[_handsOpen++] = (hand, StateView3D.BodyPoint(a) + 16 * Vector3.up);
            }
        }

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

        private void RenderTabs(Menus m, bool targeting)
        {
            var view = BattleData.Shared.View;
            var list = view.List;
            int depth = m.BattleDepth;
            // the page from the game's window records: level 1's kind (the list's page byte) at the open level; while
            // the record isn't the open level's (a target pick, a frame between levels) the tab stays as it was
            var lit = !targeting && list.Open && list.Depth == depth ? TabFor(depth, list.Page) : TabLit == PageTab.None ? PageTab.Main : TabLit;
            // MsCheckLeftWindow and the right page's count for the one choosing (what Left and Right on the main page ask)
            int bits = view.Find(m.BattleCharacter) is { } chooser ? chooser.Left : 0;
            bool leftOpens = (bits & 3) != 0, rightOpens = (bits & 4) != 0;
            TabLit = lit; _tabDepth = depth; _tabLeftOpens = leftOpens; _tabRightOpens = rightOpens; _tabTargeting = targeting;
            // a page that is open shows its tab even when the game would not open it again now
            int shown = 1 << (int)PageTab.Main | (leftOpens || lit == PageTab.Left ? 1 << (int)PageTab.Left : 0) | (rightOpens || lit == PageTab.Right ? 1 << (int)PageTab.Right : 0);
            int key = (int)lit + 1 | shown << 2 | (bits & 3) << 5 | Math.Clamp(depth, 0, 3) << 7 | (targeting ? 1 << 9 : 0);
            if (key == _tabsKey) return;
            _tabsKey = key;
            TabsShown = shown;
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
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _sideConfirmed < .4) return;
            _sideConfirmed = now;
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
        /// Lane B28: each frame while the game picks a target, the screen boxes of the bodies it could aim at (the side
        /// it aims at now: the target list's battlers); the mouse over one aims the game at it, a click confirms it (a
        /// whole side: the side). The smallest box under the pointer wins (a small fiend before a large one behind it).
        /// A pointer over FFXU's own UI is not over a body. Only a pointer that moved aims (one resting on a body as the
        /// pick opens, or while keys walk the cursor, leaves it be), and only while the player's input is the game's:
        /// not unfocused, not while another FFXU screen (the operations menu, F12, the map) holds the input.
        /// Then the outline is told what to draw.
        /// </summary>
        private void PickBodies(UnityEngine.Camera? camera)
        {
            _bodies.Clear(); _weaponBodies.Clear(); _otherBodies.Clear(); _otherWeaponBodies.Clear();
            int hovered = -1;
            var s = _shown;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var host = GameHost.Instance;
            var pointer = mouse != null ? mouse.position.ReadValue() : new Vector2(-1, -1);
            // the pointer's move is measured every frame, so a pick opening under a still mouse sees no move
            bool moved = (pointer - _lastPointer).sqrMagnitude > .25f;
            _lastPointer = pointer;
            bool input = host != null && host.Focused && !host.Captured && !PcMenuRouting.Claimed;
            if (_targeting && s != null && camera != null && StateView3D.Instance is { } world && _root.panel != null)
            {
                var panel = _root.panel.visualTree.worldBound;
                for (int k = 0; k < _targetIds.Count + _otherIds.Count; k++)
                {
                    bool other = k >= _targetIds.Count;
                    int actor = other ? _otherIds[k - _targetIds.Count] : _targetIds[k];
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
                    var at = new Vector2(pointer.x * panel.width / Screen.width, (Screen.height - pointer.y) * panel.height / Screen.height);
                    bool overUi = _root.panel.Pick(at) is { } picked && picked != _root && picked.pickingMode == PickingMode.Position;
                    // a hover takes the side aimed at only (lane B49: a pointer never swaps the side); a click takes the
                    // smallest body under the pointer on either side (a party member in front of a fiend is clicked)
                    bool click = mouse.leftButton.wasPressedThisFrame;
                    if (!overUi)
                    {
                        hovered = BodyAtWithWeapons(_bodies, _weaponBodies, at, out float hoveredArea);
                        if (click && (_otherBodies.Count > 0 || _otherWeaponBodies.Count > 0))
                        {
                            int other = BodyAtWithWeapons(_otherBodies, _otherWeaponBodies, at, out float otherArea);
                            if (other >= 0 && (hovered < 0 || otherArea < hoveredArea)) hovered = other;
                        }
                    }
                    if (hovered >= 0)
                    {
                        if (click) { BodyConfirms++; BattleData.Shared.PickTarget?.Invoke(hovered, true); }
                        // lane B49: a body of the other side takes a click, not a hover (a pointer never swaps the side)
                        else if (moved && hovered != BodyHovered && _targetIds.Contains(hovered)) { BodyAims++; BattleData.Shared.PickTarget?.Invoke(hovered, false); }
                    }
                }
            }
            BodyHovered = hovered;
            if (s != null) _outline.Update(s, _targeting, _side, _aimMask, _targetIds.Contains(hovered) ? hovered : -1);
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
            if (_aim.Want < 0) return;
            var host = GameHost.Instance;
            if (host == null) return;
            if (UnityEngine.InputSystem.Keyboard.current?.anyKey.wasPressedThisFrame == true
                || UnityEngine.InputSystem.Gamepad.current is { } pad && GameInput.PressedPad(pad) != 0)
            { _aim.Cancel(); return; }
            var s = _shown;
            var t = s?.Menus.BattleTarget;
            int wanted = _aim.Want;
            int key = _aim.Tick(_targeting && s != null && t != null, t?.Character ?? -1, t?.Count ?? 0, t?.Side ?? 0,
                t?.Mask ?? 0, t?.Switchable ?? false, _targetIds.Contains(_aim.Want) || _otherIds.Contains(_aim.Want),
                BattleData.Shared.View.CursorType, s?.Update ?? 0, Time.realtimeSinceStartupAsDouble);
            if (AimTrace && key == 0 && _aim.Want < 0 && wanted >= 0)
                Debug.Log(t?.Character == wanted ? $"ffx aim: arrived at {wanted}" : $"ffx aim: walk to {wanted} dropped (cursor {t?.Character} side {t?.Side} listed {_targetIds.Contains(wanted) || _otherIds.Contains(wanted)})");
            if (key == 0) return;
            if (AimTrace) Debug.Log($"ffx aim: want {_aim.Want} key 0x{key:x} cursor {t?.Character} side {t?.Side} count {t?.Count} mask 0x{t?.Mask:x} layout {BattleData.Shared.View.CursorType} update {s?.Update}");
            host.TapUpdates(key, 2);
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
            _bodies.Clear(); _weaponBodies.Clear(); _otherBodies.Clear(); _otherWeaponBodies.Clear(); BodyHovered = -1;
            _aim.Cancel();
        }

        /// <summary>The outline's pass and results screen's GPU resources freed (the UI's teardown).</summary>
        internal void Dispose()
        {
            _outline.Dispose();
            _end.Dispose();
        }

        internal void Place()
        {
            _end.Tick(Time.unscaledDeltaTime);
            if (PanelOpen) PlaceHelp();
            var camera = Ui.Camera;
            PickBodies(camera);
            WalkAim();
            for (int i = 0; i < _hands.Count; i++)
            {
                var hand = _hands[i];
                if (i >= _handsOpen || camera == null) { Ui.Show(hand.Mark, false); continue; }
                var at = camera.WorldToViewportPoint(hand.Point);
                Ui.Show(hand.Mark, at.z > 0);
                hand.Mark.style.left = at.x * _root.layout.width - 11;
                hand.Mark.style.top = (1 - at.y) * _root.layout.height - 30;
            }
        }
    }
}
