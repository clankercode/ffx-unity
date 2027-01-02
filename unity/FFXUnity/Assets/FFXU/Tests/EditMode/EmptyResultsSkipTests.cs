// FFXU (lane B402, battle-ui-polish): the battle results are skipped only when they are fully empty (no gil, no AP, no
// items, no equipment, no level-up, nothing gained in the battle such as a steal), and the skip goes through the
// game's own results states by tapping Confirm where the game waits for it, never writing game memory.
// Lane B430: a steal the game's own hit record shows (the battle's steal count) counts as a gain even when the bag's
// count did not move. Made-up values only.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class EmptyResultsSkipTests
    {
        private const int Confirm = 0x1c;

        /// <summary>The shape of the owner's Calm Lands flee: open, nothing won, three rows, no level-up.</summary>
        private static BattleEnd EmptyFlee(uint state = 0x13)
        {
            var e = new BattleEnd { Open = true, State = state, GilWon = 0, GilLeft = 0, GilStep = 1, Ap = new byte[72] };
            for (short c = 0; c < 3; c++) e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            return e;
        }

        private static Snapshot Snap(bool battle, uint gil, BattleEnd? end = null, uint update = 0, params (ushort id, byte n)[] items)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = gil } };
            s.Update = update;
            s.World.Battle = battle;
            byte slot = 0;
            foreach (var (id, n) in items) s.Save.Items.Add(new ItemStack { Slot = slot++, Id = id, Count = n });
            if (end != null) { s.Menus.BattleEnd = end; s.Menus.MainMask = 0x20000; }
            return s;
        }

        [Test]
        public void ADuelsWaitsEachTapOnTheirOwnClock()
        {
            var skip = new EmptyResultsSkip();
            var e = EmptyFlee(EmptyResultsSkip.GilWaitState);
            int taps = 0;
            int last = 0;
            bool take = true;
            bool Tap(int scan) { last = scan; if (!take) return false; taps++; return true; }

            bool Go(uint update) => skip.Step(e, true, update, 0, Tap, false, null, false, null, 0, null, true);
            Assert.That(Go(10), Is.True);
            Assert.That((taps, last), Is.EqualTo((1, Confirm)), "the gil wait is tapped at once");
            Assert.That(Go(10), Is.True);
            Assert.That(taps, Is.EqualTo(1), "the same update is not tapped twice");
            Assert.That(Go(11), Is.True);
            Assert.That(taps, Is.EqualTo(1), "the six-update retry stays inside the state");

            e.State = AutoBattleResultsSkip.ApCountState;
            Assert.That(Go(12), Is.True);
            Assert.That(taps, Is.EqualTo(2), "the next wait is tapped at once, not six updates later");

            take = false;
            Assert.That(Go(18), Is.True);
            Assert.That(taps, Is.EqualTo(2), "a tap the host could not take is not counted");
            take = true;
            Assert.That(Go(19), Is.True);
            Assert.That(taps, Is.EqualTo(3), "the missed tap is retried on the next update of the same state");

            e.State = AutoBattleResultsSkip.ExchangeState;
            Assert.That(Go(20), Is.True);
            Assert.That((taps, last), Is.EqualTo((4, AutoBattleResultsSkip.SelectScan)), "the exchange taps Select, on its own clock");
        }

        [Test]
        public void OnlyFullyEmptyResultsAreSkipped()
        {
            Assert.That(EmptyResultsSkip.IsEmpty(EmptyFlee(), false), Is.True, "the owner's flee: nothing on the screen");
            Assert.That(EmptyResultsSkip.IsEmpty(EmptyFlee(), true), Is.False, "something gained in the battle (a steal)");

            var gil = EmptyFlee(); gil.GilWon = 1;
            Assert.That(EmptyResultsSkip.IsEmpty(gil, false), Is.False, "gil");
            var ap = EmptyFlee(); ap.Ap[4 * 2] = 1;
            Assert.That(EmptyResultsSkip.IsEmpty(ap, false), Is.False, "AP for one character");
            var item = EmptyFlee(); item.Items.Add(new ItemStack { Id = 0x2000, Count = 1 });
            Assert.That(EmptyResultsSkip.IsEmpty(item, false), Is.False, "an item");
            var gear = EmptyFlee(); gear.Gear = new byte[] { 0x01, 0x70 };
            Assert.That(EmptyResultsSkip.IsEmpty(gear, false), Is.False, "equipment");
            var spoil = EmptyFlee(); spoil.GearSpoils.Add(new GearSpoil { Used = true, Id = 0x7000 });
            Assert.That(EmptyResultsSkip.IsEmpty(spoil, false), Is.False, "named equipment");
            var full = EmptyFlee(); full.GearFull = true;
            Assert.That(EmptyResultsSkip.IsEmpty(full, false), Is.False, "the equipment exchange");
            var level = EmptyFlee(); level.Rows[1].Flash = 20;
            Assert.That(EmptyResultsSkip.IsEmpty(level, false), Is.False, "a level-up");
            var shut = EmptyFlee(); shut.Open = false;
            Assert.That(EmptyResultsSkip.IsEmpty(shut, false), Is.False, "closed results are never 'skipped'");
        }

        [Test]
        public void StealsAndMugDuringTheBattleCountAsGains()
        {
            var potion = ((ushort)0x2000, (byte)3);
            // a steal: an item count rises while the battle runs
            var skip = new EmptyResultsSkip();
            skip.Observe(Snap(false, 100, null, 1, potion));
            skip.Observe(Snap(true, 100, null, 2, potion));
            Assert.That(skip.Gained, Is.False, "battle start is the baseline");
            skip.Observe(Snap(true, 100, null, 3, ((ushort)0x2000, (byte)2)));
            Assert.That(skip.Gained, Is.False, "an item used is no gain");
            skip.Observe(Snap(true, 100, null, 4, ((ushort)0x2000, (byte)3)));
            Assert.That(skip.Gained, Is.True, "the same item back up (a steal after a use)");

            // a new item kind appears
            skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1, potion));
            skip.Observe(Snap(true, 100, null, 2, potion, ((ushort)0x2001, (byte)1)));
            Assert.That(skip.Gained, Is.True, "a new item kind");

            // an item used up (gone from the list) and stolen back
            skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1, ((ushort)0x2005, (byte)1)));
            skip.Observe(Snap(true, 100, null, 2));
            skip.Observe(Snap(true, 100, null, 3, ((ushort)0x2005, (byte)1)));
            Assert.That(skip.Gained, Is.True, "an item used up and then stolen back");

            // Mug: gil rises during the battle, even after paying some away
            skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 500, null, 1));
            skip.Observe(Snap(true, 300, null, 2));
            Assert.That(skip.Gained, Is.False, "gil paid (Bribe, Pay) is no gain");
            skip.Observe(Snap(true, 350, null, 3));
            Assert.That(skip.Gained, Is.True, "gil stolen");

            // the next battle starts clean; the results' own payouts are not "gains in the battle"
            skip.Observe(Snap(false, 350, null, 4));
            skip.Observe(Snap(true, 350, null, 5));
            Assert.That(skip.Gained, Is.False, "a new battle forgets the last one's gains");
            var end = EmptyFlee(0x9);
            skip.Observe(Snap(false, 900, end, 6, ((ushort)0x2009, (byte)9)));
            Assert.That(skip.Gained, Is.False, "changes once the battle has ended are not counted");
        }

        [Test]
        public void EmptyResultsTapConfirmOnlyWhereTheGameWaitsForIt()
        {
            var skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1));
            var taps = new List<int>();
            Func<int, bool> tap = scan => { taps.Add(scan); return true; };
            uint update = 10;
            // every results state a flee walks through, a few frames each (several frames may show the same update)
            uint[] path = { 0, 9, 0x10, 0x11, 0x12, 0x13, 0x13, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1a, 0x1b, 6, 7, 8 };
            int tapsAt13 = 0, tapsAt1a = 0;
            foreach (uint state in path)
            {
                for (int frame = 0; frame < 3; frame++)
                {
                    var e = EmptyFlee(state);
                    int before = taps.Count;
                    bool hide = skip.Step(e, update, tap);
                    Assert.That(hide, Is.True, $"state 0x{state:x}: empty results stay hidden");
                    if (taps.Count > before)
                    {
                        Assert.That(EmptyResultsSkip.WaitsForConfirm(state), Is.True, $"a tap at 0x{state:x}, which doesn't wait for Confirm");
                        if (state == 0x13) tapsAt13++; else tapsAt1a++;
                    }
                    if (frame == 1) update++;
                }
            }
            Assert.That(taps, Is.All.EqualTo(Confirm), "only Confirm is pressed");
            Assert.That(tapsAt13, Is.GreaterThanOrEqualTo(1), "the gil panel's wait is tapped through");
            Assert.That(tapsAt1a, Is.GreaterThanOrEqualTo(1), "the closing wait is tapped through");
            Assert.That(tapsAt13 + tapsAt1a, Is.LessThanOrEqualTo(5), "one tap per few updates, not one per frame");

            // closed: the skip lets go
            var shut = EmptyFlee(8); shut.Open = false;
            Assert.That(skip.Step(shut, update, tap), Is.False);
            Assert.That(skip.Skipping, Is.False);
        }

        [Test]
        public void AnythingOnTheResultsShowsThemAsBeforeForTheWholeOpen()
        {
            var taps = new List<int>();
            Func<int, bool> tap = scan => { taps.Add(scan); return true; };

            // AP is counted down to 0 before the gil panel: seen once, the screen shows to the end
            var skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1));
            var ap = EmptyFlee(0x9); ap.Ap[0] = 12;
            Assert.That(skip.Step(ap, 10, tap), Is.False, "AP: the screen shows");
            Assert.That(skip.Step(EmptyFlee(0x13), 20, tap), Is.False, "still shown once the AP has been counted");
            Assert.That(skip.Step(EmptyFlee(0x1a), 30, tap), Is.False);
            Assert.That(taps, Is.Empty, "a shown screen is never tapped by the skip");

            // a steal in the battle: shown
            skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1, ((ushort)0x2000, (byte)1)));
            skip.Observe(Snap(true, 100, null, 2, ((ushort)0x2000, (byte)2)));
            Assert.That(skip.Step(EmptyFlee(0x13), 10, tap), Is.False, "a steal: the screen shows");
            Assert.That(taps, Is.Empty);

            // the next results open is judged afresh
            var shut = EmptyFlee(8); shut.Open = false;
            skip.Step(shut, 11, tap);
            skip.Observe(Snap(true, 100, null, 12, ((ushort)0x2000, (byte)2)));
            Assert.That(skip.Step(EmptyFlee(0x13), 20, tap), Is.True, "a later empty flee is skipped");
        }

        [Test]
        public void ARecordedStealShowsOtherwiseEmptyResults()
        {
            // the bag already held 99 of the item: a steal into it moves nothing the inventory watch can see
            var skip = new EmptyResultsSkip();
            int taps = 0;
            Func<int, bool> tap = _ => { taps++; return true; };
            skip.Observe(Snap(true, 100, null, 1, ((ushort)0x2000, (byte)99)));
            skip.Observe(Snap(true, 100, null, 2, ((ushort)0x2000, (byte)99)));
            Assert.That(skip.Gained, Is.False);
            Assert.That(skip.Step(EmptyFlee(0x13), 10, tap), Is.True, "without the steal count the results read as empty, as before");
            Assert.That(taps, Is.EqualTo(1), "one Confirm while it was skipped");

            // lane B430: the steal the game's own hit record shows (the battle's steal count) counts first
            skip = new EmptyResultsSkip();
            taps = 0;
            skip.Observe(Snap(true, 100, null, 1, ((ushort)0x2000, (byte)99)));
            Assert.That(skip.Step(EmptyFlee(0x13), 20, 1, tap), Is.False, "a steal alone: the screen shows");
            Assert.That(skip.Step(EmptyFlee(0x1a), 21, 1, tap), Is.False, "to the end of the open");
            Assert.That(skip.Step(EmptyFlee(0x1a), 22, 0, tap), Is.False, "also once the count is read as 0 again");
            Assert.That(taps, Is.EqualTo(0), "a shown screen is never tapped by the skip");
            Assert.That(skip.Skipping, Is.False);

            // the next open is judged afresh
            var shut = EmptyFlee(8); shut.Open = false;
            skip.Step(shut, 23, tap);
            Assert.That(skip.Step(EmptyFlee(0x13), 30, 0, tap), Is.True, "a later flee without a steal is skipped");
        }

        [Test]
        public void AStealAloneShowsWithTheAutoBattleSkipOnAndIsTappedOnlyWhereItsRuleSays()
        {
            // lane B430 with lane B411: with the results skip of auto battle on, a steal still shows the screen,
            // and only the waits that rule names are tapped for it, never the skip's own Confirm
            var skip = new EmptyResultsSkip();
            int taps = 0;
            Func<int, bool> tap = _ => { taps++; return true; };
            skip.Observe(Snap(true, 100, null, 1, ((ushort)0x2000, (byte)1)));
            uint[] path = { 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1a, 0x1a };
            uint update = 10;
            foreach (uint state in path)
            {
                int before = taps;
                Assert.That(skip.Step(EmptyFlee(state), true, update, 1, tap, true), Is.False,
                    $"state {state}: a steal shows the screen, with the auto-battle skip on or off");
                if (taps > before)
                    Assert.That(AutoBattleResultsSkip.Taps(state, false), Is.True,
                        $"state {state}: tapped only where the shown screen's rule says");
                update++;
            }
            Assert.That(taps, Is.GreaterThan(0), "the shown screen's own waits are tapped for auto battle");
            Assert.That(skip.Skipping, Is.False);
        }

        [Test]
        public void NoTapWhileTheGameIsPausedOrTheSameUpdateIsDrawnAgain()
        {
            var skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1));
            int taps = 0;
            Func<int, bool> tap = _ => { taps++; return true; };
            for (int frame = 0; frame < 50; frame++) skip.Step(EmptyFlee(0x13), 40, tap);
            Assert.That(taps, Is.EqualTo(1), "one tap while the game shows the same update (paused, Esc menu, slow frame)");
            // a refused tap (one still pending) is retried on a later update
            skip = new EmptyResultsSkip();
            skip.Observe(Snap(true, 100, null, 1));
            int tries = 0;
            Func<int, bool> busy = _ => { tries++; return tries > 1; };
            skip.Step(EmptyFlee(0x13), 50, busy);
            skip.Step(EmptyFlee(0x13), 51, busy);
            Assert.That(tries, Is.EqualTo(2), "a busy tap is tried again on the next update");
        }
    }
}
