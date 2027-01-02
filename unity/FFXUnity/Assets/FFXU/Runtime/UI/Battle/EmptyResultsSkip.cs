#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime.EquipmentMarks;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B402: the battle results are skipped when there is nothing on them (most flees: "+0 gil", "No items",
    /// "No equipment", an empty "AP earned"). The screen stays hidden and the game is walked through its own results
    /// states (<c>TkBtlEndCtrl</c>, <c>g_BtlEnd_State</c>) by tapping Confirm where it waits for one, as a player would:
    /// the gil panel's wait (0x13) and the closing wait (0x1a). Nothing in the game's memory is written, and every other
    /// state runs on its own, so the game stays in step at any speed.
    /// <para>
    /// Anything on the screen shows it as before: gil, AP for anyone (which is also what level-ups need), an item,
    /// equipment, the equipment exchange, a level-up row, or anything gained during the battle. A steal or Mug goes
    /// straight to the inventory and gil, not to the results' lists, so since lane B430 the steals the game's own hit
    /// records show (<c>ffxu_battle_stolen</c>, listed in the results' STOLEN section) count first: a battle with
    /// only a steal shows them, also when the bag was full and its count didn't rise. The inventory and gil are still
    /// watched from the battle's start as before (any item count or the gil above its lowest point in the battle
    /// counts), for other mid-battle gains and a native library from before the steals were read.
    /// </para>
    /// <para>
    /// The decision is made per results open: once something is seen the screen shows to its end; a later open is
    /// judged afresh.
    /// </para>
    /// <para>
    /// Lane mp-duel-battle-ui: a duel's results are skipped whatever is on them. Nobody wins anything in a duel, and what
    /// was stolen or used in it goes back with the player's own save once the results are closed.
    /// </para>
    /// </summary>
    internal sealed class EmptyResultsSkip
    {
        /// <summary>The gil panel waits for Confirm (after fading in, 0x11-0x12).</summary>
        internal const uint GilWaitState = 0x13;
        /// <summary>The closing wait: Confirm goes on to 0x1b (or the spoils, 0x1c, which an empty screen never has).</summary>
        internal const uint SpoilsWaitState = 0x1a;
        internal const int ConfirmScan = 0x1c;
        /// <summary>
        /// Game updates between Confirm taps while a wait state holds: a tap lasts two updates, and the game moves on
        /// the update it sees it, so one tap normally does; a state that outlives this gets another.
        /// </summary>
        internal const uint RetapUpdates = 6;

        /// <summary>The kernel's item ids are 0x2000 + index (<see cref="ItemStack.Id"/>); 0x1000 slots cover them.</summary>
        private const int ItemBase = 0x2000, ItemSlots = 0x1000;

        private readonly short[] _low = new short[ItemSlots];
        private readonly short[] _now = new short[ItemSlots];
        private bool _inBattle;
        private uint _lowGil;
        private bool _open, _shown, _tapped;
        private uint _lastTap;
        private const uint NoState = 0xffffffff;
        private uint _autoState = NoState, _autoLast, _autoTried;

        /// <summary>Something was gained during the battle that the results' lists don't show (a steal, Mug).</summary>
        internal bool Gained { get; private set; }
        /// <summary>The results are open and being skipped (hidden, tapped through).</summary>
        internal bool Skipping { get; private set; }
        /// <summary>For the checks: results opens skipped since start-up.</summary>
        internal int SkippedCount { get; private set; }
        /// <summary>For the checks: Confirm taps auto battle's results skip (lane B411) has had the game take.</summary>
        internal int AutoTaps { get; private set; }
        /// <summary>
        /// For the log line when the results close: the states auto battle's skip tapped in this results, one bit each.
        /// </summary>
        internal uint AutoTappedStates { get; private set; }
        /// <summary>Lane B536: the exchange was left by Select because every won piece was for sale.</summary>
        internal bool ExchangeSkipped { get; private set; }
        /// <summary>Lane B536: the won pieces left behind (named by the view), for the one log line; null when none. A
        /// piece the view gave no name is <see cref="NoName"/> (lane B547).</summary>
        internal string? LeftBehindText { get; private set; }

        /// <summary>Lane B547 (B536): what the log calls a won piece the results gave no name.</summary>
        internal const string NoName = "(no name)";

        /// <summary>
        /// Lane B547 (B536): the close log's line for an exchange the auto battle's skip left without a swap. With no
        /// piece named the line ends after its first clause: never "left behind: " with nothing after it.
        /// </summary>
        internal static string ExchangeLeftLog(string? leftBehind) =>
            ExchangeLeftLine + (string.IsNullOrEmpty(leftBehind) ? "" : "; left behind: " + leftBehind);
        /// <summary>What happened, for <see cref="ExchangeLeftLog"/>.</summary>
        private const string ExchangeLeftLine = "ffx results: auto battle left the gear exchange (every won piece for sale)";

        /// <summary>
        /// True when nothing is on the results: no gil, no AP, no item, no equipment (nor the exchange), no level-up, and
        /// nothing gained during the battle.
        /// </summary>
        internal static bool IsEmpty(BattleEnd e, bool gainedInBattle) => IsEmpty(e, gainedInBattle, 0);

        /// <summary>
        /// True when nothing is on the results or was stolen in the battle: <paramref name="stolen"/> is the battle's
        /// steal count (<see cref="BattleView.StolenCount"/>; its items and gil are the results' STOLEN section).
        /// </summary>
        internal static bool IsEmpty(BattleEnd e, bool gainedInBattle, int stolen)
        {
            if (!e.Open || gainedInBattle || stolen > 0) return false;
            if (e.GilWon != 0 || e.GilLeft != 0) return false;
            var ap = e.Ap;
            for (int i = 0; i < ap.Length; i++) if (ap[i] != 0) return false;
            if (e.Items.Count != 0 || e.GearSpoils.Count != 0 || e.GearFull) return false;
            var gear = e.Gear;
            for (int i = 0; i < gear.Length; i++) if (gear[i] != 0) return false;
            var rows = e.Rows;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Flash > 0) return false;
            return true;
        }

        /// <summary>The results states that wait for Confirm on an empty screen.</summary>
        internal static bool WaitsForConfirm(uint state) => state == GilWaitState || state == SpoilsWaitState;

        /// <summary>
        /// The key that takes a duel's results on from <paramref name="state"/>, 0 where they go on by themselves. They are
        /// empty, so only an empty screen's two waits are expected; the others are here so that no duel can ever leave a
        /// player before a screen that is hidden.
        /// </summary>
        internal static int DuelScan(uint state) => state switch
        {
            GilWaitState or SpoilsWaitState or AutoBattleResultsSkip.ApCountState or AutoBattleResultsSkip.ApPageState
                or AutoBattleResultsSkip.GilCountState => ConfirmScan,
            AutoBattleResultsSkip.ExchangeState or AutoBattleResultsSkip.ExchangeListState => AutoBattleResultsSkip.SelectScan,
            _ => 0,
        };

        /// <summary>
        /// Watches the inventory and gil while a battle runs (once per decoded snapshot). A battle's start is the
        /// baseline; an item count or the gil above its lowest point since then is a gain.
        /// </summary>
        internal void Observe(Snapshot s)
        {
            bool battle = s.World.Battle && !s.Menus.BattleEnd.Open && s.Save.Valid;
            if (!battle)
            {
                if (s.World.Battle && s.Menus.BattleEnd.Open) _inBattle = false;
                else if (!s.World.Battle) _inBattle = false;
                return;
            }
            Count(s.Save, _now);
            if (!_inBattle)
            {
                _inBattle = true;
                Gained = false;
                Array.Copy(_now, _low, ItemSlots);
                _lowGil = s.Save.Gil;
                return;
            }
            if (s.Save.Gil > _lowGil) Gained = true;
            else _lowGil = s.Save.Gil;
            for (int i = 0; i < ItemSlots; i++)
            {
                short n = _now[i];
                if (n > _low[i]) Gained = true;
                else if (n < _low[i]) _low[i] = n;
            }
        }

        private static void Count(Save save, short[] into)
        {
            Array.Clear(into, 0, ItemSlots);
            var items = save.Items;
            for (int i = 0; i < items.Count; i++)
            {
                int at = items[i].Id - ItemBase;
                if ((uint)at < ItemSlots) into[at] = (short)Math.Min(short.MaxValue, into[at] + items[i].Count);
            }
        }

        /// <summary>Steps the skip with the results' open state from <paramref name="e"/> (no steal read).</summary>
        internal bool Step(BattleEnd e, uint update, Func<int, bool> tap) => Step(e, e.Open, update, 0, tap);

        /// <summary>Steps the skip with the results' open state from <paramref name="e"/> and the battle's steal count.</summary>
        internal bool Step(BattleEnd e, uint update, int stolen, Func<int, bool> tap) => Step(e, e.Open, update, stolen, tap);

        /// <summary>
        /// One step per decoded snapshot: true while the results are open and empty (the screen stays hidden). Taps
        /// Confirm through <paramref name="tap"/> in the wait states, at most once per <see cref="RetapUpdates"/> game
        /// updates and never twice for the same update (a paused game, or a frame that draws the same update again).
        /// <paramref name="stolen"/>, the battle's steal count (<see cref="BattleView.StolenCount"/>), shows them.
        /// <para>
        /// Lane B411: a screen that shows (<see cref="IsEmpty"/> false) is left on screen and returns false as before;
        /// with <paramref name="autoSkip"/> (auto battle on and the row on) its own waits are tapped the same way,
        /// where <see cref="AutoBattleResultsSkip.Taps"/> says, and nothing the player must answer is.
        /// </para>
        /// </summary>
        internal bool Step(BattleEnd e, bool open, uint update, int stolen, Func<int, bool> tap, bool autoSkip = false)
            => Step(e, open, update, stolen, tap, autoSkip, null, false, null, 0, null);

        /// <summary>
        /// Lane B536: <see cref="Step(BattleEnd,bool,uint,int,Func{int,bool},bool)"/> with the won gear's marks (the store,
        /// the auto-mark setting, the native records and their count, as the results view reads them) and a namer for the
        /// pieces left behind. The marks decide the one exchange skip (<see cref="AutoBattleResultsSkip.Taps(uint,bool,EquipmentMarksStore,bool,byte[],int,bool)"/>);
        /// without them nothing changes. With <paramref name="duel"/> the results are a duel's: hidden and gone through
        /// whatever is on them (<see cref="DuelScan"/>).
        /// </summary>
        internal bool Step(BattleEnd e, bool open, uint update, int stolen, Func<int, bool> tap, bool autoSkip,
            EquipmentMarksStore? marks, bool autoMark, byte[]? wonRecords, int wonCount, Func<int, WonGearCard.Record, string?>? nameWon = null,
            bool duel = false)
        {
            if (!open)
            {
                if (_open)
                {
                    _open = false;
                    Gained = false;
                    _inBattle = false;
                }
                Skipping = false;
                _autoState = NoState;
                return false;
            }
            if (!_open)
            {
                _open = true;
                _shown = false;
                _tapped = false;
                _autoState = NoState;
                AutoTappedStates = 0;
                ExchangeSkipped = false;
                LeftBehindText = null;
            }
            if (!duel && !_shown && !IsEmpty(e, Gained, stolen)) _shown = true;
            if (_shown)
            {
                Skipping = false;
                if (autoSkip)
                {
                    bool picked = e.Picked;
                    if (AutoBattleResultsSkip.Taps(e.State, e.GearFull, marks, autoMark, wonRecords, wonCount, picked))
                    {
                        if (e.State >= AutoBattleResultsSkip.ExchangeState && e.State <= 0x2b)
                        {
                            if (AutoTap(e.State, update, tap, AutoBattleResultsSkip.SelectScan))
                            {
                                ExchangeSkipped = true;
                                LeftBehindText = LeftBehind(wonRecords, wonCount, nameWon);
                            }
                        }
                        else AutoTap(e.State, update, tap);
                    }
                }
                return false;
            }
            if (!Skipping) SkippedCount++;
            Skipping = true;
            int scan = duel ? DuelScan(e.State) : WaitsForConfirm(e.State) ? ConfirmScan : 0;
            // a duel's waits each get their own clock, as auto battle's skip does: a tap in the gil wait must not hold
            // the AP count (or the exchange) for six updates. The retry stays inside the one state.
            if (duel)
            {
                if (scan != 0 && TapDue(e.State, update) && tap(scan)) _autoLast = update;
            }
            else if (scan != 0 && (!_tapped || unchecked(update - _lastTap) >= RetapUpdates) && tap(scan))
            {
                _tapped = true;
                _lastTap = update;
            }
            return true;
        }

        /// <summary>
        /// Whether a tap is due for <paramref name="state"/> at <paramref name="update"/>. A new state taps at once
        /// (the clock is rewound by <see cref="RetapUpdates"/>); a state that holds retries only after that many game
        /// updates, and never twice for the same update. Marks the update as tried either way.
        /// </summary>
        private bool TapDue(uint state, uint update)
        {
            if (_autoState != state)
            {
                _autoState = state;
                _autoLast = unchecked(update - RetapUpdates);
                _autoTried = unchecked(update - 1);
            }
            if (update == _autoTried || unchecked(update - _autoLast) < RetapUpdates) return false;
            _autoTried = update;
            return true;
        }

        /// <summary>
        /// Lane B411: one Confirm tap for the wait state <paramref name="state"/>, paced as the empty results' taps are:
        /// never twice for the same game update (a paused game, or a frame that draws the same update again), and again
        /// only <see cref="RetapUpdates"/> game updates after the last tap the host took. So a wait that outlives one
        /// tap, or a tap the host could not take, gets another, and a state that moves on gets none.
        /// </summary>
        private void AutoTap(uint state, uint update, Func<int, bool> tap) => AutoTap(state, update, tap, ConfirmScan);

        /// <summary>Lane B536: <see cref="AutoTap(uint,uint,Func{int,bool})"/> sending <paramref name="scan"/>; true when the host took the tap.</summary>
        private bool AutoTap(uint state, uint update, Func<int, bool> tap, int scan)
        {
            if (!TapDue(state, update)) return false;
            if (!tap(scan)) return false;
            _autoLast = update;
            AutoTaps++;
            AutoTappedStates |= 1u << (int)(state & 31);
            return true;
        }

        /// <summary>Lane B536: the won pieces' names joined for the log line (the view names them; none named, none logged).</summary>
        private static string? LeftBehind(byte[]? records, int count, Func<int, WonGearCard.Record, string?>? nameWon)
        {
            if (records == null || count <= 0 || nameWon == null) return null;
            string? joined = null;
            for (int i = 0; i < count; i++)
            {
                string? n = nameWon(i, WonGearCard.Read(records, i));
                // lane B547 (B536): a piece the view gave no name is still a piece left behind: it is counted, as "(no name)"
                if (string.IsNullOrEmpty(n)) n = NoName;
                joined = joined == null ? n : joined + ", " + n;
            }
            return joined;
        }
    }
}
