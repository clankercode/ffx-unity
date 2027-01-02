#nullable enable
using System;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;

namespace FFXU.Runtime.UI.Shop
{
    /// <summary>
    /// Plans and paces the game's own keyboard scan codes to drive FFX's shop from mouse/touch clicks without ever
    /// mutating gil or inventory directly (lane B102).
    /// <para>
    /// Follows lane B29 (sends inputs only while the game's shop is open and ready) and lanes B70/B85 (hover never
    /// sends inputs; first click on an unselected row moves the cursor there; second click on the selected row confirms).
    /// </para>
    /// </summary>
    public sealed class ShopDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = 0xc8;
        public const int ScanDown = 0xd0;
        public const int ScanLeft = 0xcb;
        public const int ScanRight = 0xcd;

        private enum GoalKind : byte
        {
            None = 0,
            SwitchTab = 1,
            ExitShop = 2,
            SelectRow = 3,
            ConfirmRow = 4,
            SingleTap = 5,
            AnswerDialog = 6,
            SellBatch = 7,
        }

        private GoalKind _goal;
        private int _target;
        private int _targetTab;
        private bool _targetYes;
        private ShopPage _originPage;
        private uint _originCtrlState;
        private int _singleScan;
        private int _attempts;
        private double _startedAt;
        private double _lastProgressAt;
        private int _lastProgressCursor;
        private ushort _lastProgressDialogCursor;
        private ShopPage _lastProgressPage;
        private uint _sentAt;
        private bool _waiting;
        private Func<ShopState, int>? _batchPicker;
        private Func<ShopState, int, bool>? _batchValidator;
        private int _batchTargetGameIdx = -1;
        private int _batchSoldCount;
        private int _batchTotalPlanned;
        private bool _batchSawSellConfirm;

        // The gate between goals (never reset by Clear or a new goal): a click starts a new goal from the snapshot it
        // saw, which can still show the page the last tap is leaving. Without the gate a double click on the selected
        // row (or on Yes, Confirm, a tab) sent its second Confirm/Cancel at once, and the game took it in the window
        // the first one opened: a second buy in the amount window, Yes to "Equip it now?", or the shop closed.
        internal const int Settle = 5;
        internal const double CommitHold = 1.0;
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private ShopPage _commitPage;
        private uint _commitCtrl;
        private bool _commitDialog;
        private double _commitAt;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != GoalKind.None;
        public bool SellingBatch => _goal == GoalKind.SellBatch;
        public int BatchSoldCount => _batchSoldCount;
        public int BatchTotalPlanned => _batchTotalPlanned;
        public int PendingRowTarget => (_goal == GoalKind.SelectRow || _goal == GoalKind.ConfirmRow) ? _target : -1;

        public void Clear()
        {
            _goal = GoalKind.None;
            _target = -1;
            _singleScan = 0;
            _attempts = 0;
            _waiting = false;
            _batchPicker = null;
            _batchValidator = null;
            _batchTargetGameIdx = -1;
            _batchSawSellConfirm = false;
        }

        /// <summary>
        /// Lane B391: sells one or more weapon-shop Sell list items one by one through the game's own Up/Down/Confirm
        /// inputs (never writing gil or inventory directly). <paramref name="pickNextTarget"/> inspects the live
        /// <see cref="ShopState"/> and returns the next game index in <c>Sell</c> to sell, or -1 when done.
        /// </summary>
        public bool StartSellBatch(Func<ShopState, int> pickNextTarget, int plannedCount, ShopState state, double now) =>
            StartSellBatch(pickNextTarget, null, plannedCount, state, now);

        /// <summary>
        /// Overload with <paramref name="isTargetValid"/> checked before both initiating and confirming each sale so a
        /// stray cursor move can never confirm a Favourite, worn piece, or unconfirmed row.
        /// </summary>
        public bool StartSellBatch(Func<ShopState, int> pickNextTarget, Func<ShopState, int, bool>? isTargetValid,
            int plannedCount, ShopState state, double now)
        {
            if (pickNextTarget == null || plannedCount <= 0 || state == null || !state.Open || !state.Ready
                || !state.IsWeaponShop || state.Page != ShopPage.SellList)
                return false;
            StartGoal(GoalKind.SellBatch, -1, state, now);
            Jump.Begin(PagesEnabled);
            _batchPicker = pickNextTarget;
            _batchValidator = isTargetValid;
            _batchTargetGameIdx = -1;
            _batchSoldCount = 0;
            _batchTotalPlanned = Math.Min(plannedCount, 200);
            _batchSawSellConfirm = false;
            return true;
        }

        /// <summary>Switches to tab 0 (Buy) or 1 (Sell), entering that list so arrow/row input works immediately.</summary>
        public void SwitchTab(int tab, ShopState state, double now)
        {
            if (tab != 0 && tab != 1) return;
            if (!state.Open || !state.Ready) return;
            StartGoal(GoalKind.SwitchTab, tab, state, now);
            Jump.Begin(true);
        }

        /// <summary>Backs out of any sub-window and closes the shop via Cancel.</summary>
        public void ExitShop(ShopState state, double now)
        {
            if (!state.Open || !state.Ready) return;
            StartGoal(GoalKind.ExitShop, 2, state, now);
        }

        /// <summary>
        /// B85 click rule on a list row: if not currently selected (or still on the Command bar), walks the game's
        /// cursor to <paramref name="gameIndex"/> without confirming; if already selected on the active list and
        /// <paramref name="allowConfirm"/> is true, confirms it. <paramref name="jump"/>: a real click, whose cursor goes
        /// there in one step (<see cref="ClickJump"/>); not the player's keys or wheel in a list FFXU shows in another
        /// order, whose every move keeps its cursor sound.
        /// </summary>
        public void ClickRow(int gameIndex, bool allowConfirm, ShopState state, double now, bool jump = false)
        {
            if (gameIndex < 0 || !state.Open || !state.Ready) return;
            if (state.Page == ShopPage.Command)
            {
                StartGoal(GoalKind.SelectRow, gameIndex, state, now);
                Jump.Begin(jump);
                _targetTab = state.ActiveTab == 1 ? 1 : 0;
                return;
            }
            if (state.Page != ShopPage.BuyList && state.Page != ShopPage.SellList) return;
            if (state.ListCursor == gameIndex && allowConfirm)
                StartGoal(GoalKind.ConfirmRow, gameIndex, state, now);
            else
            {
                StartGoal(GoalKind.SelectRow, gameIndex, state, now);
                Jump.Begin(jump);
            }
        }

        /// <summary>Confirms the currently selected list row (explicit Buy/Sell button).</summary>
        public void ConfirmSelected(ShopState state, double now)
        {
            if (!state.Open || !state.Ready) return;
            if (state.Page != ShopPage.BuyList && state.Page != ShopPage.SellList) return;
            if (state.ListCursor < 0) return;
            StartGoal(GoalKind.ConfirmRow, state.ListCursor, state, now);
        }

        /// <summary>Sends a single bounded tap (e.g. quantity +/-1, +/-10, Confirm, Cancel, scroll step) while on the same page.</summary>
        public void TapOnPage(int scan, ShopState state, double now)
        {
            if (scan <= 0 || !state.Open || !state.Ready) return;
            StartGoal(GoalKind.SingleTap, 0, state, now);
            _singleScan = scan;
        }

        /// <summary>Answers a Yes/No confirm or Notice dialog without bleeding into a subsequent dialog.</summary>
        public void AnswerDialog(bool yes, ShopState state, double now)
        {
            if (!state.Open || !state.Ready || !state.DialogOpen) return;
            StartGoal(GoalKind.AnswerDialog, 0, state, now);
            _targetYes = yes;
        }

        private void StartGoal(GoalKind kind, int target, ShopState state, double now)
        {
            _goal = kind;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(false);
            _target = target;
            _originPage = state.Page;
            _originCtrlState = state.CtrlState;
            _singleScan = 0;
            _attempts = 0;
            _startedAt = now;
            _lastProgressAt = now;
            _lastProgressCursor = state.ListCursor;
            _lastProgressDialogCursor = state.DialogCursor;
            _lastProgressPage = state.Page;
            _waiting = false;
        }

        private ListPager _pager; // lane B509: the walk of a single-column list

        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>Lane B476: what changes when the game's cursor moves on any of the shop's pages.</summary>
        private static int CursorOf(ShopState s) =>
            ((int)s.Page << 12) | ((s.CmdCursor & 0xf) << 8) | (s.ListCursor & 0xff) | ((s.DialogCursor & 0xf) << 16);

        /// <summary>
        /// Computes the next scan code to tap for <paramref name="state"/> (0: wait or finished).
        /// Enforces B29: returns 0 and clears whenever <paramref name="shopMaskUp"/> or <paramref name="blocked"/>
        /// says the game's shop cannot be driven. The overload below without its quiet flag (lane B476).
        /// </summary>
        public int NextScan(ShopState state, bool shopMaskUp, bool blocked, bool playerActed, double now) =>
            NextScan(state, shopMaskUp, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(ShopState state, bool shopMaskUp, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            if (_goal == GoalKind.None) return 0;
            if (blocked || playerActed || !shopMaskUp || !state.Open || !state.Ready
                || state.Page == ShopPage.Closed)
            {
                Clear();
                return 0;
            }
            _walk.Observe(CursorOf(state)); // lane B476: the game's cursor, on whatever page
            if (state.ListCursor != _lastProgressCursor || state.Page != _lastProgressPage
                || state.DialogCursor != _lastProgressDialogCursor)
            {
                _lastProgressCursor = state.ListCursor;
                _lastProgressDialogCursor = state.DialogCursor;
                _lastProgressPage = state.Page;
                _lastProgressAt = now;
            }
            bool longWalk = _goal == GoalKind.SellBatch || _goal == GoalKind.SelectRow;
            int maxAttempts = longWalk ? 250 : 80;
            double refTime = longWalk ? _lastProgressAt : _startedAt;
            double maxSeconds = _goal == GoalKind.SellBatch ? 6.0 : 4.0;
            if (now - refTime > maxSeconds || _attempts > maxAttempts)
            {
                Clear();
                return 0;
            }
            if (_waiting && unchecked(state.Update - _sentAt) < 5) return 0;
            _waiting = false;

            if (Jump.Answering(state.Update)) return 0;
            // Never send taps while a window is fading in, transitioning states, or mid-scroll animation.
            if (!state.InputReady || state.ListScrolling) return 0;

            // Across goals: the game has had Settle updates to take the last tap, and after a Confirm/Cancel its
            // page or state has moved on (or CommitHold passed: a press the game ignored).
            if (_sentAny)
            {
                if (unchecked(state.Update - _lastSentUpdate) < Settle) return 0;
                if (_lastWasCommit && state.Page == _commitPage && state.CtrlState == _commitCtrl
                    && state.DialogOpen == _commitDialog && now - _commitAt < CommitHold)
                    return 0;
            }

            ShopPage page = state.Page;
            uint ctrl = state.CtrlState;
            bool dialog = state.DialogOpen;
            int scan = PlanStep(state, now);
            if (scan == 0) return 0;

            _attempts++;
            _sentAt = state.Update;
            _waiting = true;
            _sentAny = true;
            _lastSentUpdate = state.Update;
            _lastWasCommit = scan == ScanConfirm || scan == ScanCancel;
            _commitPage = page;
            _commitCtrl = ctrl;
            _commitDialog = dialog;
            _commitAt = now;
            // lane B509: the game's page key moves its cursor too: one of the walk's taps, as Up and Down are
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan) || ListPager.IsPage(scan));
            return scan;
        }

        private int PlanStep(ShopState s, double now)
        {
            switch (_goal)
            {
                case GoalKind.SingleTap:
                    if (s.Page != _originPage) { Clear(); return 0; }
                    int single = _singleScan;
                    Clear();
                    return single;

                case GoalKind.AnswerDialog:
                    // Abort immediately if the dialog transitioned (e.g. BuyConfirm -> EquipConfirm).
                    if (s.Page != _originPage || s.CtrlState != _originCtrlState || !s.DialogOpen)
                    {
                        Clear();
                        return 0;
                    }
                    if (!s.DialogIsYesNo)
                    {
                        Clear();
                        return ScanConfirm;
                    }
                    if (!_targetYes)
                    {
                        Clear();
                        return ScanCancel;
                    }
                    if (s.DialogCursor != 0) return ScanUp;
                    Clear();
                    return ScanConfirm;

                case GoalKind.ExitShop:
                    if (s.Page == ShopPage.Command)
                    {
                        Clear();
                        return ScanCancel;
                    }
                    return ScanCancel;

                case GoalKind.SwitchTab:
                    if (s.Page == ShopPage.BuyList && _target == 0) { Clear(); return 0; }
                    if (s.Page == ShopPage.SellList && _target == 1) { Clear(); return 0; }
                    if (s.Page != ShopPage.Command) return ScanCancel;
                    if (s.CmdCursor != _target)
                    {
                        if (Jump.Carries(GameMenuKind.MenuTabs, _target, s.CmdCursor)) return 0;
                        int diff = (_target - s.CmdCursor + 3) % 3;
                        return diff == 1 ? ScanRight : ScanLeft;
                    }
                    Clear();
                    return ScanConfirm;

                case GoalKind.SelectRow:
                    if (s.Page == ShopPage.Command)
                    {
                        if (s.CmdCursor != _targetTab)
                        {
                            if (Jump.Carries(GameMenuKind.MenuTabs, _targetTab, s.CmdCursor)) return 0;
                            int diff = (_targetTab - s.CmdCursor + 3) % 3;
                            return diff == 1 ? ScanRight : ScanLeft;
                        }
                        return ScanConfirm;
                    }
                    if (s.Page != ShopPage.BuyList && s.Page != ShopPage.SellList) { Clear(); return 0; }
                    if (s.ListCursor < 0) { Clear(); return 0; }
                    if (s.ListCursor == _target) { Clear(); return 0; }
                    if (Jump.Carries(ListMenu(s), _target, s.ListCursor)) return 0;
                    return s.ListColumns == 1
                        ? Walk(s.ListCursor, _target, s)
                        : StepList(s.ListCursor, _target, s.ListColumns, s.ListCount);

                case GoalKind.ConfirmRow:
                    if (s.Page != _originPage || (s.Page != ShopPage.BuyList && s.Page != ShopPage.SellList))
                    {
                        Clear();
                        return 0;
                    }
                    if (s.ListCursor != _target)
                    {
                        Clear();
                        return 0;
                    }
                    Clear();
                    return ScanConfirm;

                case GoalKind.SellBatch:
                    if (!s.IsWeaponShop || _batchPicker == null || _batchSoldCount >= _batchTotalPlanned || _batchSoldCount >= 200)
                    {
                        Clear();
                        return 0;
                    }
                    if (s.Page == ShopPage.SellConfirm && s.DialogOpen)
                    {
                        // Never confirm a SellConfirm dialog if we didn't initiate it on this exact validated row.
                        if (_batchTargetGameIdx < 0 || s.ListCursor != _batchTargetGameIdx
                            || (_batchValidator != null && !_batchValidator(s, s.ListCursor)))
                        {
                            Clear();
                            return 0;
                        }
                        _batchSawSellConfirm = true;
                        if (!s.DialogIsYesNo) return ScanConfirm;
                        if (s.DialogCursor != 0) return ScanUp;
                        return ScanConfirm;
                    }
                    // The game's "sold" notice sits between SellConfirm and the sell list. Dismiss it (the same
                    // Confirm AnswerDialog uses for a notice) and keep the batch; clearing here sold one piece and
                    // stopped. Any other page is the shop having left the sell list.
                    if (s.Page == ShopPage.Notice)
                        return ScanConfirm;
                    if (s.Page != ShopPage.SellList)
                    {
                        Clear();
                        return 0;
                    }
                    if (_batchSawSellConfirm)
                    {
                        _batchSawSellConfirm = false;
                        _batchTargetGameIdx = -1;
                        _batchSoldCount++;
                        Jump.Begin(PagesEnabled); // the next piece may have the last one's row
                        _pager = default; // lane B509: the sale changed the list; the next walk trusts the page keys anew
                        _startedAt = now;
                        _attempts = 0;
                        if (_batchSoldCount >= _batchTotalPlanned)
                        {
                            Clear();
                            return 0;
                        }
                    }
                    if (s.ListCursor < 0) { Clear(); return 0; }
                    int nextTarget = _batchPicker(s);
                    if (nextTarget < 0 || nextTarget >= s.Sell.Count)
                    {
                        Clear();
                        return 0;
                    }
                    if (s.ListCursor != nextTarget)
                    {
                        _batchTargetGameIdx = -1;
                        if (Jump.Carries(ListMenu(s), nextTarget, s.ListCursor)) return 0;
                        return s.ListColumns == 1
                            ? Walk(s.ListCursor, nextTarget, s)
                            : StepList(s.ListCursor, nextTarget, s.ListColumns, s.ListCount);
                    }
                    if (_batchValidator != null && !_batchValidator(s, nextTarget))
                    {
                        Clear();
                        return 0;
                    }
                    _batchTargetGameIdx = nextTarget;
                    return ScanConfirm;

                default:
                    Clear();
                    return 0;
            }
        }

        /// <summary>
        /// Lane B509: false walks a list the old way, one Up / Down tap per row and no jump (the self-test's <c>lists-steps</c>,
        /// for the before number of a batch).
        /// </summary>
        internal static bool PagesEnabled = true;

        /// <summary>Lane B509: walks a single-column list to <paramref name="target"/> the soonest way (<see cref="PlanWalk"/>).</summary>
        private int Walk(int cursor, int target, ShopState s) =>
            PlanWalk(ref _pager, cursor, target, s.ListFirst, s.ListVisible, s.ListCount);

        /// <summary>
        /// Lane B509: the next tap of a single-column list's walk from <paramref name="cursor"/> to
        /// <paramref name="target"/>, the game's list window showing <paramref name="rows"/> rows from
        /// <paramref name="top"/> of <paramref name="count"/>: the game's page key where it saves steps
        /// (<see cref="ListPager"/>), Up or Down otherwise, 0 when the cursor is there. Never Confirm or Cancel, so a
        /// batch can only sell the row its picker chose. A click on a far row and the marked batch both walk this way.
        /// </summary>
        internal static int PlanWalk(ref ListPager pager, int cursor, int target, int top, int rows, int count)
        {
            if (cursor == target) return 0;
            if (!PagesEnabled || rows <= 0) return cursor > target ? ScanUp : ScanDown;
            // a new walk begins again, also to the row the last one reached: a sale removes a row, and the next
            // marked one takes its index (the last tap's result must not be read as this walk's)
            if (!pager.Begun || pager.Target != target || pager.Done) pager.Begin(target);
            return pager.Step(cursor, top, rows, count);
        }

        /// <summary>The game's menu the open list is.</summary>
        private static GameMenuKind ListMenu(ShopState s) => (s.IsWeaponShop, s.Page) switch
        {
            (true, ShopPage.BuyList) => GameMenuKind.GearShopBuy,
            (true, ShopPage.SellList) => GameMenuKind.GearShopSell,
            (false, ShopPage.BuyList) => GameMenuKind.ItemShopBuy,
            (false, ShopPage.SellList) => GameMenuKind.ItemShopSell,
            _ => GameMenuKind.None,
        };

        private static int StepList(int current, int target, int columns, int count)
        {
            if (columns > 1)
                return CommandList.Step(current, target, columns, count > 0 ? count : int.MaxValue);
            if (current > target) return ScanUp;
            if (current < target) return ScanDown;
            return 0;
        }
    }
}
