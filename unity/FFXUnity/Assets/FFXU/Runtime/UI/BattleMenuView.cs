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
        private readonly List<string> _rows = new(), _targetNames = new();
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
        private readonly List<(VisualElement Mark, Vector3 Point)> _hands = new();
        private readonly BattleEndView _end;
        private readonly BattleStatusLine _status;
        internal BattleStatusLine Status => _status;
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
            _tabs.EnableInClassList("battle-tabs-classic", GameSettings.ForceClassic);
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
            _end = new BattleEndView(root, ui);
            _status = new BattleStatusLine(root);
            Ui.Show(_panel, false);
            BattleData.Shared.PickTarget = (actor, confirm) =>
            {
                // a whole side is aimed at: a click on any of it confirms the side (a pointer only shows it)
                if (_wholeSide) { if (confirm && _handsOpen > 0 && _sideIds.Contains(actor)) ConfirmSide(); return; }
                int row = _targetIds.IndexOf(actor);
                if (row >= 0 && _handsOpen > 0) _targets.Select(row, confirm);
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

        internal void Render(Snapshot s, UiText text)
        {
            _end.Render(s, text);
            _status.Render(s, text);
            var m = s.Menus;
            var target = m.BattleTarget;
            bool targeting = target.Open && !s.Boosters.AutoBattle;
            bool open = s.World.Battle && !m.EscMenu && !m.BattleEnd.Open && (targeting || m.BattleWindow != 0 && m.BattleDepth >= 0 && m.BattleIds.Length >= 2);
            // while a command runs the game's windows are shut (its target record stays set until the next turn)
            if (BattleData.Shared.View.ActingActor != BattleView.NoActor) open = false;
            PanelOpen = open;
            Ui.Show(_panel, open);
            Ui.Show(_helpBox, open);
            _handsOpen = 0;
            if (!open) return;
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
            // the game's help line for the command under its cursor (empty while the game shows none). For a target
            // the game's line only names it again ("A: Piranha"), which the list already does.
            string help = targeting ? "" : text.BattleHelp(s);
            // the box keeps its place and size; an empty help hides only its text
            _helpBox.style.visibility = help.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            Ui.Text(_help, help);
            PlaceHelp();
            if (!targeting) return;
            _targetNames.Clear(); _targetIds.Clear();
            int active = -1;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Dead || (b.Index >= BattleHudView.FirstMonster) != (target.Side == 1)) continue;
                if (b.Index == target.Character) active = _targetNames.Count;
                _targetIds.Add(b.Index); _targetNames.Add(BattleHudView.Name(s, text, b.Index));
            }
            _targets.Present(_targetNames, active, target.Side);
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
                        // there (Up/Down) would only switch side or narrow the aim, and the click did nothing
                        if (_wholeSide) { ConfirmSide(); e.StopPropagation(); return; }
                        int row = _targetIds.IndexOf((int)mark.userData);
                        if (row >= 0) { _targets.Select(row, true); e.StopPropagation(); }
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

        /// <summary>Lane B14: the target marks draw above the Esc menu, so they are hidden while it is open.</summary>
        internal void Cover()
        {
            for (int i = 0; i < _hands.Count; i++) Ui.Show(_hands[i].Mark, false);
        }

        internal void Place()
        {
            _end.Tick(Time.unscaledDeltaTime);
            var camera = Ui.Camera;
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
