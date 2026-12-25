// FFXU (lane B211, aeon-pages): mouse/touch on the styled Aeons and Customize pages, played as the game's own taps.
#nullable enable
using System;
using FFXU.Interop;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Where the game's input is on the Aeons or Customize section, from the "FXXM" record.</summary>
    public enum ExtraWhere : byte
    {
        Other = 0,
        /// <summary>Aeons: the tab bar (Status, Abilities, Attributes), Left/Right then Confirm.</summary>
        Tabs,
        /// <summary>Aeons: the aeon list (Up/Down or L1/R1 flip the aeon; Confirm opens the chosen view).</summary>
        AeonList,
        Status,
        Growth,
        Stats,
        /// <summary>Customize: the gear list and the ability list.</summary>
        Gear,
        Abilities,
        /// <summary>The game's yes/no or notice window.</summary>
        Dialog,
    }

    /// <summary>The record reduced to what the driver plans from (a test builds one directly).</summary>
    public struct ExtraSituation
    {
        public uint Update;
        public ExtraWhere Where;
        /// <summary>The game takes input there now.</summary>
        public bool Ready;
        public int TabCursor, TabCount;
        public int AeonPos, AeonCount;
        /// <summary>The aeon shown (its id; 0xff none).</summary>
        public byte Aeon;
        /// <summary>The open list's cursor and row count (game indices).</summary>
        public int ListCursor, ListCount;
        public bool DialogChoices;
        public int DialogCursor;
        /// <summary>The game's control state (any change after a commit ends the hold).</summary>
        public uint Ctrl;

        /// <summary>Reads the record (Aeons or Customize; Other when neither is open).</summary>
        public static ExtraSituation From(ExtraMenusState st)
        {
            var s = new ExtraSituation { Update = st.Update, Ctrl = st.Ctrl | (uint)st.KaizouState << 24, Aeon = st.Aeon };
            if (!st.Open) return s;
            if (st.DialogPresent)
            {
                s.Where = ExtraWhere.Dialog;
                s.DialogChoices = st.DialogChoices;
                s.DialogCursor = st.DialogCursor;
                s.Ready = st.DialogChoices ? st.DialogState == 1 : st.DialogState == 2;
                return s;
            }
            if (st.Slot == ExtraMenusState.SlotAeons)
            {
                s.TabCount = Math.Max(1, Math.Min((int)st.CommandCount, AeonsModel.Tabs));
                s.TabCursor = st.Window[0].Present ? st.Window[0].Cursor : 0;
                s.AeonPos = st.AeonPos; s.AeonCount = st.AeonCount;
                switch (st.Focus)
                {
                    case ExtraMenusState.FocusAeonCommands:
                        s.Where = ExtraWhere.Tabs;
                        s.Ready = st.Window[0].Present && st.Window[0].State == 5;
                        break;
                    case ExtraMenusState.FocusAeonList:
                        s.Where = ExtraWhere.AeonList;
                        s.Ready = true;
                        break;
                    case ExtraMenusState.FocusAeonStatus:
                        s.Where = ExtraWhere.Status;
                        s.Ready = true;
                        break;
                    case ExtraMenusState.FocusAeonGrowth:
                        s.Where = ExtraWhere.Growth;
                        s.Ready = st.Window[2].Present && st.Window[2].State == 2;
                        s.ListCursor = st.Window[2].Cursor; s.ListCount = st.Window[2].Rows;
                        break;
                    case ExtraMenusState.FocusAeonStats:
                        s.Where = ExtraWhere.Stats;
                        s.Ready = st.Window[3].Present && st.Window[3].State == 2;
                        s.ListCursor = st.Window[3].Cursor; s.ListCount = ExtraMenusState.Stats;
                        break;
                }
                // lane B373: the windows lag the game's control state by a few updates (a view still drawn while
                // TkMenuCtrlSummon closes it, the tab bar still answered while it reopens): input only where the
                // game waits for it, at the wait state of that place (the tutorial drives its own steps)
                if (!st.Tutorial && !AeonWaits(s.Where, st.Ctrl)) s.Ready = false;
            }
            else if (st.Slot == ExtraMenusState.SlotCustomize)
            {
                if (st.Focus == ExtraMenusState.FocusCustomizeList)
                {
                    s.Where = ExtraWhere.Abilities;
                    s.Ready = st.KaizouState == 7;
                    s.ListCursor = st.Window[2].Cursor; s.ListCount = st.Window[2].Rows;
                }
                else
                {
                    s.Where = ExtraWhere.Gear;
                    s.Ready = st.KaizouState == 2;
                    s.ListCursor = st.Window[0].Cursor; s.ListCount = st.Window[0].Rows;
                }
            }
            return s;
        }

        /// <summary>
        /// <c>TkMenuCtrlSummon</c> waits for input at <paramref name="where"/> in state <paramref name="ctrl"/>
        /// (<c>ffx-menu</c> <c>tk_menu_ctrl_summon</c>): 0xd the aeon list (the tab bar answers there too), 6 the tab
        /// bar alone, 0xf the status view, 0x12 the growth list, 0x1a the stat list. Every other state opens, closes
        /// or moves between them in a few updates while the windows still show the old place.
        /// </summary>
        public static bool AeonWaits(ExtraWhere where, uint ctrl) => where switch
        {
            ExtraWhere.Tabs => ctrl is 6 or 0xd,
            ExtraWhere.AeonList => ctrl == 0xd,
            ExtraWhere.Status => ctrl == 0xf,
            ExtraWhere.Growth => ctrl == 0x12,
            ExtraWhere.Stats => ctrl == 0x1a,
            _ => false,
        };

        /// <summary>The Aeons control state waits on the player (a place above or one of its yes/no windows).</summary>
        public static bool AeonSettled(uint ctrl) => ctrl is 6 or 0xd or 0xf or 0x12 or 0x1a
            or 0x14 or 0x15 or 0x17 or 0x1c or 0x1d or 0x1f;
    }

    /// <summary>
    /// Plans and paces the game's own scan codes for clicks on the styled Aeons and Customize pages (lane B211, the
    /// B29 rule: FFXU never writes an aeon, gear or the inventory; every change is the game's own input while its
    /// menu is up). Hover never acts. A tab click backs out to the tab bar, walks it with Left/Right and confirms; an
    /// aeon click flips with L1/R1 (from the tab bar or the aeon list); a row click walks the list with Up/Down and
    /// confirms; a dialog click moves the game's yes/no cursor (it opens on No) and confirms; Back is one Cancel, as
    /// the game's own button.
    /// </summary>
    public sealed class ExtraMenusDriver
    {
        public const int ScanConfirm = 0x1c, ScanCancel = 0x2d, ScanUp = 0xc8, ScanDown = 0xd0;
        public const int ScanLeft = 0xcb, ScanRight = 0xcd, ScanL1 = 0x1f, ScanR1 = 0x20;
        public const int SettleUpdates = 5;
        public const double CommitHoldSeconds = 1.0;
        public const int MaxStalls = 6;
        /// <summary>A tab's view-opening Confirm (never refused) is sent again while the game stays put, at most this often.</summary>
        public const int MaxConfirms = 3;

        private enum Goal : byte { None, Tab, Aeon, Row, Answer, Cancel, Leave }

        private Goal _goal;
        private int _target;
        private int _returnTab = -1;
        private bool _yes;
        private ExtraWhere _origin;
        private int _lastDistance = -1, _stalls, _attempts, _confirms;
        private double _startedAt;
        private bool _flip;
        private bool _sentAny, _lastWasCommit;
        private uint _lastSentUpdate, _commitCtrl;
        private ExtraWhere _commitWhere;
        private double _commitAt;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != Goal.None;
        public bool Leaving => _goal == Goal.Leave;
        public int WrongWays { get; private set; }
        /// <summary>For the checks: the last scan planned (0 none).</summary>
        public int LastScan { get; private set; }

        public void Clear()
        {
            _goal = Goal.None; _target = -1; _returnTab = -1; _lastDistance = -1; _stalls = 0; _attempts = 0; _confirms = 0;
        }

        public void Reset() { Clear(); _sentAny = false; _lastWasCommit = false; _flip = false; }

        /// <summary>Opens the view in tab row <paramref name="row"/> for the aeon shown (never one the game refuses).
        /// <paramref name="jump"/> false: the player's own Left or Right.</summary>
        public bool ClickTab(int row, in ExtraSituation s, double now, bool jump = true)
        {
            if (s.Where is ExtraWhere.Other or ExtraWhere.Dialog or ExtraWhere.Gear or ExtraWhere.Abilities) return false;
            if ((uint)row >= (uint)Math.Max(1, s.TabCount)) return false;
            if (row < TabKinds.Length && ExtraMenusState.CommandRefused(TabKinds[row], s.Aeon)) return false;
            Start(Goal.Tab, row, s, now);
            Jump.Begin(jump);
            return true;
        }

        /// <summary>Shows aeon <paramref name="pos"/> (its place in the roster), optionally reopening <paramref name="returnTab"/> afterwards.</summary>
        public bool ClickAeon(int pos, in ExtraSituation s, double now, int returnTab = -1)
        {
            if (s.Where is ExtraWhere.Other or ExtraWhere.Dialog or ExtraWhere.Gear or ExtraWhere.Abilities) return false;
            if ((uint)pos >= (uint)s.AeonCount || s.AeonCount <= 1) return false;
            if (pos == s.AeonPos && returnTab < 0 && s.Where is ExtraWhere.Tabs or ExtraWhere.AeonList) return false;
            Start(Goal.Aeon, pos, s, now);
            _returnTab = returnTab;
            return true;
        }

        /// <summary>Returns the Aeons section cleanly to the Roster (<c>0xd</c>) without entering the dead Status view (<c>0xf</c>).</summary>
        public bool ReturnToRoster(in ExtraSituation s, double now)
        {
            if (s.Where is ExtraWhere.Other or ExtraWhere.Dialog or ExtraWhere.Gear or ExtraWhere.Abilities) return false;
            if (s.Where == ExtraWhere.AeonList) { Clear(); return true; }
            int statusTab = 0;
            for (int k = 0; k < TabKinds.Length; k++)
                if (TabKinds[k] == ExtraMenusState.CommandStatus) { statusTab = k; break; }
            Start(Goal.Tab, statusTab, s, now);
            return true;
        }

        /// <summary>Walks the open list's cursor to game row <paramref name="gameIndex"/> and confirms it.</summary>
        public bool ClickRow(int gameIndex, in ExtraSituation s, double now)
        {
            if (s.Where is not (ExtraWhere.Growth or ExtraWhere.Stats or ExtraWhere.Gear or ExtraWhere.Abilities)) return false;
            if ((uint)gameIndex >= (uint)s.ListCount) return false;
            Start(Goal.Row, gameIndex, s, now);
            Jump.Begin(true);
            return true;
        }

        public bool Answer(bool yes, in ExtraSituation s, double now)
        {
            if (s.Where != ExtraWhere.Dialog) return false;
            Start(Goal.Answer, 0, s, now);
            _yes = yes;
            return true;
        }

        /// <summary>
        /// Back: one Cancel when that causes a visible change (closing a dialog or a sub-view), or <see cref="Goal.Leave"/>
        /// when on Aeons' Status/Roster/Tabs overview so any non-visible intermediate state is skipped and one Back leaves.
        /// </summary>
        public bool Back(in ExtraSituation s, double now)
        {
            if (s.Where == ExtraWhere.Other) return false;
            if (s.Where is ExtraWhere.Tabs or ExtraWhere.AeonList or ExtraWhere.Status)
            {
                Start(Goal.Leave, 0, s, now);
                return true;
            }
            Start(Goal.Cancel, 0, s, now);
            return true;
        }

        private void Start(Goal g, int target, in ExtraSituation s, double now)
        {
            _goal = g; _target = target; _returnTab = -1; _origin = s.Where; _startedAt = now;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(false);
            _lastDistance = -1; _stalls = 0; _attempts = 0; _confirms = 0; _flip = false;
        }

        /// <summary>
        /// The next scan to tap (0: wait or done). Clears the goal while the section is shut, blocked or the player
        /// acts, after 5 s or 80 taps.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(in ExtraSituation s, bool open, bool blocked, bool playerActed, double now) =>
            NextScan(s, open, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(in ExtraSituation s, bool open, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            LastScan = 0;
            // lane B373: the hold ends when the game settles somewhere new; a passing state on the way (or a stale
            // window read while it closes) is not an answer to the commit
            if (_lastWasCommit && s.Ready && (s.Ctrl != _commitCtrl || s.Where != _commitWhere)) _lastWasCommit = false;
            if (_goal == Goal.None) return 0;
            if (blocked || playerActed || !open || s.Where == ExtraWhere.Other || now - _startedAt > 5.0 || _attempts > 80)
            {
                Clear();
                return 0;
            }
            if (Jump.Answering(s.Update)) return 0;
            if (!s.Ready) return 0;
            if (_sentAny)
            {
                if (unchecked(s.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit && now - _commitAt < CommitHoldSeconds) return 0;
                _lastWasCommit = false;
            }
            _walk.Observe(s.TabCursor, s.AeonPos, s.ListCursor, ((int)s.Where << 8) | (s.DialogCursor & 0xff)); // lane B476
            int scan = Plan(s);
            if (scan == 0) return 0;
            _attempts++;
            _sentAny = true;
            _lastSentUpdate = s.Update;
            _lastWasCommit = scan == ScanConfirm || scan == ScanCancel;
            _commitCtrl = s.Ctrl; _commitWhere = s.Where; _commitAt = now;
            LastScan = scan;
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        /// <summary>Pure planning for one situation (the checks call it directly).</summary>
        public int Plan(in ExtraSituation s)
        {
            switch (_goal)
            {
                case Goal.Cancel:
                    Clear();
                    return ScanCancel;
                case Goal.Leave:
                    return PlanLeave(s);
                case Goal.Answer:
                    if (s.Where != ExtraWhere.Dialog) { Clear(); return 0; }
                    if (!s.DialogChoices) { Clear(); return ScanConfirm; }
                    if (!_yes) { Clear(); return ScanCancel; }
                    if (s.DialogCursor != 0) return ScanUp;
                    Clear();
                    return ScanConfirm;
                case Goal.Tab:
                    return PlanTab(s);
                case Goal.Aeon:
                    return PlanAeon(s);
                case Goal.Row:
                    return PlanRow(s);
                default:
                    Clear();
                    return 0;
            }
        }

        private static ExtraWhere ViewOf(byte kind) => kind switch
        {
            // Lane B392: Status IS the Roster/Status overview (0xd); never push into the dead duplicate 0xf state.
            ExtraMenusState.CommandStatus => ExtraWhere.AeonList,
            ExtraMenusState.CommandGrowth => ExtraWhere.Growth,
            ExtraMenusState.CommandStats => ExtraWhere.Stats,
            _ => ExtraWhere.Other,
        };

        /// <summary>The tab rows' kinds, set by the page before a tab goal (the record's <c>CommandKinds</c>).</summary>
        public readonly byte[] TabKinds = { 0, 1, 2 };

        /// <summary>Takes the tab rows' kinds from the record (Status alone when it lists none).</summary>
        public void TabKindsFrom(ExtraMenusState st)
        {
            for (int k = 0; k < TabKinds.Length; k++)
                TabKinds[k] = k < st.CommandCount ? st.CommandKinds[k] : (byte)k;
        }

        private int PlanLeave(in ExtraSituation s)
        {
            switch (s.Where)
            {
                case ExtraWhere.Status:
                    return ScanCancel;
                case ExtraWhere.AeonList:
                    if (s.TabCount <= 1) Clear();
                    return ScanCancel;
                case ExtraWhere.Tabs:
                    if (s.Ctrl != 0xd || s.TabCount <= 1) Clear();
                    return ScanCancel;
                default:
                    Clear();
                    return 0;
            }
        }

        private int PlanTab(in ExtraSituation s)
        {
            var want = (uint)_target < 3 ? ViewOf(TabKinds[_target]) : ExtraWhere.Other;
            if (want == ExtraWhere.AeonList)
            {
                switch (s.Where)
                {
                    case ExtraWhere.AeonList:
                        Clear();
                        return 0;
                    case ExtraWhere.Status:
                    case ExtraWhere.Growth:
                    case ExtraWhere.Stats:
                        return ScanCancel;
                    case ExtraWhere.Tabs:
                        if (s.Ctrl == 0xd) { Clear(); return 0; }
                        return ScanConfirm;
                    default:
                        Clear();
                        return 0;
                }
            }
            switch (s.Where)
            {
                case ExtraWhere.Dialog: Clear(); return 0;
                case ExtraWhere.Status:
                case ExtraWhere.Growth:
                case ExtraWhere.Stats:
                    if (s.Where == want) { Clear(); return 0; }
                    return ScanCancel;
                case ExtraWhere.AeonList:
                    // the goal stays until the view is open: a Confirm the game drops during the list's move (seen
                    // live on devsave 109) is sent again after the commit hold, never twice within it
                    if (s.TabCursor == _target || s.TabCount <= 1) return OpeningConfirm();
                    return ScanCancel;
                case ExtraWhere.Tabs:
                {
                    if (s.TabCursor == _target) return ScanConfirm; // to the aeon list, then its Confirm opens the view
                    if (Jump.Carries(GameMenuKind.MenuTabs, _target, s.TabCursor)) return 0;
                    int dist = Wrap(s.TabCursor, _target, s.TabCount);
                    if (!Progress(dist)) return 0;
                    return EquipmentDriver.MemberStep(s.TabCursor, _target, s.TabCount) == EquipmentDriver.ScanR1
                        ? ScanRight : ScanLeft;
                }
                default:
                    Clear();
                    return 0;
            }
        }

        private int PlanAeon(in ExtraSituation s)
        {
            switch (s.Where)
            {
                case ExtraWhere.Dialog: Clear(); return 0;
                case ExtraWhere.Status:
                case ExtraWhere.Growth:
                case ExtraWhere.Stats:
                    return ScanCancel;
                case ExtraWhere.Tabs:
                case ExtraWhere.AeonList:
                {
                    if (s.AeonPos == _target)
                    {
                        int ret = _returnTab;
                        if (ret >= 0 && (uint)ret < (uint)TabKinds.Length)
                        {
                            byte kind = TabKinds[ret];
                            if (ViewOf(kind) is ExtraWhere.Growth or ExtraWhere.Stats
                                && !ExtraMenusState.CommandRefused(kind, s.Aeon))
                            {
                                Start(Goal.Tab, ret, s, _startedAt);
                                return PlanTab(s);
                            }
                        }
                        Clear();
                        return 0;
                    }
                    int dist = Wrap(s.AeonPos, _target, s.AeonCount);
                    if (_lastDistance >= 0 && dist > _lastDistance && !_flip)
                    {
                        // the game's R1 went the other way: go the other way round, once
                        _flip = true;
                        _lastDistance = -1;
                    }
                    if (!Progress(dist)) return 0;
                    bool next = EquipmentDriver.MemberStep(s.AeonPos, _target, s.AeonCount) == EquipmentDriver.ScanR1;
                    return next ^ _flip ? ScanR1 : ScanL1;
                }
                default:
                    Clear();
                    return 0;
            }
        }

        /// <summary>The game's menu a list of these pages is.</summary>
        private static GameMenuKind ListMenu(ExtraWhere where) => where switch
        {
            ExtraWhere.Growth => GameMenuKind.AeonGrowth,
            ExtraWhere.Stats => GameMenuKind.AeonStats,
            ExtraWhere.Gear => GameMenuKind.CustomizeGear,
            ExtraWhere.Abilities => GameMenuKind.CustomizeAbilities,
            _ => GameMenuKind.None,
        };

        private int PlanRow(in ExtraSituation s)
        {
            if (s.Where != _origin) { Clear(); return 0; }
            if ((uint)_target >= (uint)s.ListCount || (uint)s.ListCursor >= (uint)s.ListCount) { Clear(); return 0; }
            if (Jump.Carries(ListMenu(s.Where), _target, s.ListCursor)) return 0;
            int dist = Math.Abs(s.ListCursor - _target);
            if (!Progress(dist)) return 0;
            // one Confirm only: a row the game refuses (it buzzes and stays) looks the same as a dropped tap, and a
            // second Confirm would buzz twice; the pointer's next click sends it again
            if (dist == 0) { Clear(); return ScanConfirm; }
            return s.ListCursor < _target ? ScanDown : ScanUp;
        }

        /// <summary>
        /// The Confirm that opens a tab's view. The goal is kept, so a Confirm the game drops is sent again after the
        /// commit hold, up to <see cref="MaxConfirms"/> times.
        /// </summary>
        private int OpeningConfirm()
        {
            if (++_confirms > MaxConfirms) { Clear(); return 0; }
            return ScanConfirm;
        }

        /// <summary>Wrap-aware taps between two places of <paramref name="count"/>.</summary>
        public static int Wrap(int from, int to, int count) => EquipmentDriver.MemberDistance(from, to, count);

        private bool Progress(int dist)
        {
            if (_lastDistance >= 0)
            {
                if (dist > _lastDistance) { WrongWays++; Clear(); return false; }
                // the same distance: the tap was lost (sent again after the settle), up to MaxStalls times
                if (dist == _lastDistance && dist > 0)
                {
                    if (++_stalls > MaxStalls) { Clear(); return false; }
                }
                else _stalls = 0;
            }
            _lastDistance = dist;
            return true;
        }
    }
}
