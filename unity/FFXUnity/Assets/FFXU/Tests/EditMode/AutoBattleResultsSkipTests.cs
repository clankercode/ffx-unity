// FFXU (lane B411, auto-battle-results): with auto battle on, the battle results go on by themselves. Confirm is tapped
// only where the game's own results controller reads it (TkBtlEndCtrl on g_BtlEnd_State), through B402's one step-and-tap
// seam; nothing the player must answer is tapped. Made-up values only.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class AutoBattleResultsSkipTests
    {
        private const int Confirm = 0x1c;

        /// <summary>
        /// A won battle with AP to count: the level-up entries (0xa), the AP count and the AP and level-up page (0xc-0xf),
        /// the gil text (0x14-0x17), the gil count and the spoils page (0x18-0x1a), the close.
        /// </summary>
        private static readonly uint[] WinPath =
            { 0, 9, 0xa, 0xb, 0xc, 0xd, 0xe, 0xf, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b, 6, 7, 8 };
        /// <summary>A battle with no AP to show (a flee): the gil panel (0x10-0x13), then the gil count and the spoils page.</summary>
        private static readonly uint[] FleePath =
            { 0, 9, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b, 6, 7, 8 };
        /// <summary>The equipment exchange the closing wait leads into when the gear doesn't fit (the player's answers).</summary>
        private static readonly uint[] ExchangePath =
            { 0x1c, 0x1d, 0x1e, 0x1f, 0x20, 0x21, 0x20, 0x22, 0x23, 0x20, 0x24, 0x25, 0x26, 0x25, 0x27, 0x20, 0x28, 0x29, 0x25, 0x2a, 0x2b };

        /// <summary>The results of a won battle: 480 gil, two of an item, AP for three fighters, with a level-up when asked.</summary>
        private static BattleEnd Won(uint state, bool gearFull = false, bool levelUp = false)
        {
            var e = new BattleEnd
            {
                Open = true, State = state, GilWon = 480, GilStep = 40, GilLeft = state == 0x18 ? 240u : 0u,
                GearFull = gearFull, Ap = new byte[72],
            };
            e.Items.Add(new ItemStack { Slot = 0, Id = 0x2001, Count = 2 });
            for (short c = 0; c < 3; c++)
            {
                bool up = levelUp && c == 1;
                e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true, Flash = (short)(up ? 20 : 0) });
                e.Ap[8 * c] = (byte)(up ? 0 : 6);
            }
            return e;
        }

        /// <summary>A flee with gil stolen on the way: nothing to count in AP, so the game shows the gil panel first.</summary>
        private static BattleEnd Fled(uint state)
            => new() { Open = true, State = state, GilWon = 200, GilStep = 20, GilLeft = state == 0x18 ? 80u : 0u, Ap = new byte[72] };

        /// <summary>The owner's empty flee (lane B402): nothing on the screen.</summary>
        private static BattleEnd Empty(uint state)
        {
            var e = new BattleEnd { Open = true, State = state, GilWon = 0, GilLeft = 0, GilStep = 1, Ap = new byte[72] };
            for (short c = 0; c < 3; c++) e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            return e;
        }

        /// <summary>
        /// Steps every state of <paramref name="path"/> in turn, three frames each, the game's update moving on with every
        /// frame, as the results view does once per decoded snapshot. Returns the states the Confirm taps landed in (one
        /// entry each) and whether the screen was ever hidden.
        /// </summary>
        private static List<uint> Walk(EmptyResultsSkip skip, Func<uint, BattleEnd> end, uint[] path, bool autoSkip, out bool hidden)
        {
            var taps = new List<uint>();
            uint state = 0;
            Func<int, bool> tap = scan =>
            {
                Assert.That(scan, Is.EqualTo(Confirm), "only Confirm is pressed");
                taps.Add(state);
                return true;
            };
            hidden = false;
            uint update = 10;
            foreach (uint s in path)
            {
                state = s;
                for (int frame = 0; frame < 3; frame++)
                {
                    hidden |= skip.Step(end(s), true, update, 0, tap, autoSkip);
                    update++;
                }
            }
            return taps;
        }

        private static Func<string, string> Arg(string? value) => name => (name == AutoBattleResultsSkip.ArgName ? value : null)!;
        private static bool NoFlag(string name) => false;

        private static bool Always(int scan) => true;

        [Test]
        public void OnlyTheWaitsOfTheResultsAreTapped()
        {
            // TkBtlEndCtrl reads Confirm (rep & 0x20) in 0xb/0xc, 0xe, 0x13, 0x17/0x18 and 0x1a; 0xb steps on to 0xc in the
            // same call and 0x17 to 0x18, so 0xc and 0x18 are the states a snapshot shows. Nothing else in 0..0x2b reads it.
            var waits = new List<uint>();
            var leftToThePlayer = new List<uint>();
            for (uint state = 0; state <= 0x2b; state++)
            {
                if (AutoBattleResultsSkip.Taps(state, false)) waits.Add(state);
                if (AutoBattleResultsSkip.Taps(state, true)) leftToThePlayer.Add(state);
            }
            Assert.That(waits, Is.EqualTo(new[] { 0xcu, 0xeu, 0x13u, 0x18u, 0x1au }),
                "the AP count, the AP and level-up page, the gil panel, the gil count, the spoils page: where the game reads Confirm");
            Assert.That(leftToThePlayer, Is.EqualTo(new[] { 0xcu, 0xeu, 0x13u }),
                "with the equipment full the gil count and the spoils page are left: their Confirm opens the exchange");
        }

        // Lane B536: the Select scan the exchange's own Done button sends (BattleEndView.SelectAction).
        private const int Select = 0x31;

        private static WonGearCard.Record WonRecord(ushort id, ushort name, byte chr, bool armor = true)
            => new WonGearCard.Record { Id = id, Name = name, Character = chr, Armor = armor, Slots = 2 };

        private static byte[] Records(params WonGearCard.Record[] records)
        {
            var bytes = new byte[records.Length * WonGearCard.RecordBytes];
            for (int i = 0; i < records.Length; i++)
            {
                var r = records[i];
                int o = i * WonGearCard.RecordBytes;
                bytes[o] = (byte)r.Id; bytes[o + 1] = (byte)(r.Id >> 8);
                bytes[o + 2] = (byte)r.Name; bytes[o + 3] = (byte)(r.Name >> 8);
                bytes[o + 4] = r.Character; bytes[o + 5] = r.Armor ? (byte)1 : (byte)0;
                bytes[o + 6] = r.Formula; bytes[o + 7] = r.Power; bytes[o + 8] = r.Crit; bytes[o + 9] = r.Slots;
                ushort[] abilities = { (ushort)r.Ability0, (ushort)r.Ability1, (ushort)r.Ability2, (ushort)r.Ability3 };
                for (int a = 0; a < 4; a++) { bytes[o + 10 + 2 * a] = (byte)abilities[a]; bytes[o + 11 + 2 * a] = (byte)(abilities[a] >> 8); }
                bytes[o + 20] = (byte)r.Sell; bytes[o + 21] = (byte)(r.Sell >> 8); bytes[o + 22] = (byte)(r.Sell >> 16); bytes[o + 23] = (byte)(r.Sell >> 24);
            }
            return bytes;
        }

        [Test]
        public void TheExchangeIsLeftOnlyWhenEveryWonPieceIsForSale()
        {
            var store = new EquipmentMarksStore();
            var sale = WonRecord(0x7000, 100, 4);
            var sale2 = WonRecord(0x7001, 101, 1);
            store.Remember(GearIdentity.FingerprintOfWonGear(in sale));
            store.Remember(GearIdentity.FingerprintOfWonGear(in sale2));
            var both = Records(sale, sale2);

            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, both, 2), Is.True,
                "all for sale: the gil count is tapped, the exchange is left without a swap");
            Assert.That(AutoBattleResultsSkip.Taps(0x1a, true, store, true, both, 2), Is.True);
            Assert.That(AutoBattleResultsSkip.Taps(0x1c, true, store, true, both, 2, picked: false), Is.True,
                "in the exchange's first state, nothing picked: Select leaves it");
            Assert.That(AutoBattleResultsSkip.Taps(0x20, true, store, true, both, 2, picked: false), Is.True,
                "B536 review: the entry states can pass between snapshots (the live legs first saw the list state): " +
                "Select is the list state's own Done there too");
            Assert.That(AutoBattleResultsSkip.Taps(0x21, true, store, true, both, 2, picked: false), Is.False,
                "past the list state (the swap's own steps): no Select is sent late");
            Assert.That(AutoBattleResultsSkip.Taps(0x20, true, store, true, both, 2, picked: true), Is.False,
                "a piece already picked at the list: the swap is the player's to finish or leave");
            Assert.That(AutoBattleResultsSkip.Taps(0x1c, true, store, true, both, 2, picked: true), Is.False,
                "a piece already picked: the swap is the player's to finish or leave");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, false, both, 2), Is.False, "auto-mark off: a remembered piece is not read as for sale");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, both[..WonGearCard.RecordBytes], 1), Is.True,
                "one piece, for sale: skipped too");

            var oneUnmarked = Records(sale, WonRecord(0x7001, 102, 1));
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, oneUnmarked, 2), Is.False, "one piece not marked for sale: the exchange is the player's");
            Assert.That(AutoBattleResultsSkip.Taps(0x1a, true, store, true, oneUnmarked, 2), Is.False);
            Assert.That(AutoBattleResultsSkip.Taps(0x1c, true, store, true, oneUnmarked, 2), Is.False);

            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, both, 0), Is.False, "no won gear read: nothing to judge");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, null, 2), Is.False, "marks unreadable: the exchange is the player's");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, null, true, both, 2), Is.False, "no mark store: the exchange is the player's");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, false, store, true, both, 2), Is.True, "gear fits: the ordinary skip, marks beside the point");
        }

        // B536 review: unreadable records must stop at the exchange, never read past the buffer or be judged on a
        // partial count; a piece the screen shows its own ForSale mark on counts even with auto-mark off (the brief:
        // every won piece marked for sale — the store's own mark, not only the remembered kind).
        [Test]
        public void UnreadableOrPartialWonRecordsStopAtTheExchangeAndOwnMarksCount()
        {
            var store = new EquipmentMarksStore();
            var sale = WonRecord(0x7000, 100, 4);
            store.Remember(GearIdentity.FingerprintOfWonGear(in sale));
            var one = Records(sale);

            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, one, 2), Is.False,
                "count claims a second piece the buffer does not hold: unreadable, not for sale");
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, store, true, new byte[10], 1), Is.False,
                "a truncated record: unreadable");
            Assert.That(AutoBattleResultsSkip.AllWonForSale(store, true, one, 2), Is.False);
            Assert.That(AutoBattleResultsSkip.AllWonForSale(store, true, one, 1), Is.True);

            // a piece already in a slot the player marked for sale: its own mark, auto-mark off
            var held = WonRecord(0x5005, 100, 4);
            var heldRecords = Records(held);
            var own = new EquipmentMarksStore();
            var gear = GearIdentity.FromWonGear(in held);
            Assert.That(gear.Valid, Is.True);
            own.SetMark(in gear, EquipmentMark.ForSale);
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, own, false, heldRecords, 1), Is.True,
                "the piece's own ForSale mark counts with auto-mark off");
            Assert.That(AutoBattleResultsSkip.Taps(0x1c, true, own, false, heldRecords, 1, picked: false), Is.True);
            Assert.That(AutoBattleResultsSkip.Taps(0x18, true, own, true, heldRecords, 1), Is.True);
        }

        /// <summary>
        /// Lane B547 (B536): a won piece the results gave no name is still a piece left behind: the close log counts it
        /// as "(no name)", alone or among named ones. With no namer at all nothing is claimed, and the line never ends
        /// in "left behind: " with nothing after it.
        /// </summary>
        [Test]
        public void AnUnnamedPieceLeftBehindIsLoggedAsNoNameNeverAsAnEmptySuffix()
        {
            var store = new EquipmentMarksStore();
            var named = WonRecord(0x7000, 100, 4);
            var unnamed = WonRecord(0x7001, 101, 4);
            store.Remember(GearIdentity.FingerprintOfWonGear(in named));
            store.Remember(GearIdentity.FingerprintOfWonGear(in unnamed));
            var records = Records(named, unnamed);
            var e = new BattleEnd { Open = true, State = 0x1c, GearFull = true, Ap = new byte[72] };
            e.GearSpoils.Add(new GearSpoil { Used = true, Id = 0x7000, NameId = 100, Character = 4 });
            const string left = "ffx results: auto battle left the gear exchange (every won piece for sale)";

            // both pieces left without a name: the exchange is left the same way, and both are counted
            var blank = new EmptyResultsSkip();
            for (int frame = 0; frame < 3; frame++)
                blank.Step(e, true, 100u + (uint)frame, 0, _ => true, true, store, true, records, 2, (index, _) => "");
            Assert.That(blank.ExchangeSkipped, Is.True);
            Assert.That(blank.LeftBehindText, Is.EqualTo(EmptyResultsSkip.NoName + ", " + EmptyResultsSkip.NoName));
            Assert.That(EmptyResultsSkip.ExchangeLeftLog(blank.LeftBehindText),
                Is.EqualTo(left + "; left behind: (no name), (no name)"));

            // one named, one not: the named one keeps its name, the other is counted
            var mixed = new EmptyResultsSkip();
            for (int frame = 0; frame < 3; frame++)
                mixed.Step(e, true, 200u + (uint)frame, 0, _ => true, true, store, true, records, 2,
                    (index, _) => index == 0 ? "Won Piece 100" : null);
            Assert.That(mixed.ExchangeSkipped, Is.True);
            Assert.That(mixed.LeftBehindText, Is.EqualTo("Won Piece 100, " + EmptyResultsSkip.NoName));

            // no namer (the results not read): the exchange is left, and the line ends after its first clause
            var noNamer = new EmptyResultsSkip();
            for (int frame = 0; frame < 3; frame++)
                noNamer.Step(e, true, 300u + (uint)frame, 0, _ => true, true, store, true, records, 2);
            Assert.That(noNamer.ExchangeSkipped, Is.True);
            Assert.That(noNamer.LeftBehindText, Is.Null);
            Assert.That(EmptyResultsSkip.ExchangeLeftLog(noNamer.LeftBehindText), Is.EqualTo(left));
            Assert.That(EmptyResultsSkip.ExchangeLeftLog(""), Is.EqualTo(left), "an empty text ends the line the same way");
        }

        [Test]
        public void LeavingTheExchangeSendsSelectOnceAndLogsThePiecesLeft()
        {
            var store = new EquipmentMarksStore();
            var sale = WonRecord(0x7000, 100, 4);
            store.Remember(GearIdentity.FingerprintOfWonGear(in sale));
            var records = Records(sale);
            var skip = new EmptyResultsSkip();
            int sends = 0;
            var stray = new List<int>();
            Func<int, bool> tap = scan => { sends++; stray.Add(scan); return true; };
            var e = new BattleEnd { Open = true, State = 0x1c, GearFull = true, Ap = new byte[72] };
            e.GearSpoils.Add(new GearSpoil { Used = true, Id = 0x7000, NameId = 100, Character = 4 });
            for (int frame = 0; frame < 3; frame++)
                skip.Step(e, true, 100u + (uint)frame, 0, tap, true, store, true, records, 1,
                    (index, _) => "Won Piece " + (100 + index));
            Assert.That(stray, Is.EqualTo(new[] { Select }), "Select, once: the game's own way out, no picks");
            Assert.That(skip.ExchangeSkipped, Is.True);
            Assert.That(skip.LeftBehindText, Is.EqualTo("Won Piece 100"), "the log line names the piece left behind");

            // one unmarked piece: nothing is sent, nothing logged
            var skip2 = new EmptyResultsSkip();
            int sends2 = 0;
            Func<int, bool> tap2 = _ => { sends2++; return true; };
            var unmarked = Records(WonRecord(0x7000, 102, 4));
            for (int frame = 0; frame < 3; frame++)
                skip2.Step(e, true, 200u + (uint)frame, 0, tap2, true, store, true, unmarked, 1,
                    (index, _) => "Won Piece " + (100 + index));
            Assert.That(sends2, Is.Zero, "an unmarked piece: the results stop at the exchange");
            Assert.That(skip2.ExchangeSkipped, Is.False);
            Assert.That(skip2.LeftBehindText, Is.Null);
        }

        [Test]
        public void TheSkipWantsAutoBattleAndTheRow()
        {
            Assert.That(AutoBattleResultsSkip.Wanted(true, true), Is.True, "auto battle on and the row on");
            Assert.That(AutoBattleResultsSkip.Wanted(true, false), Is.False, "the row is Off: unchanged");
            Assert.That(AutoBattleResultsSkip.Wanted(false, true), Is.False, "auto battle is off: unchanged");
            Assert.That(AutoBattleResultsSkip.Wanted(false, false), Is.False);
        }

        [Test]
        public void AWonBattleIsTappedThroughEveryWaitAndNothingElse()
        {
            foreach (bool levelUp in new[] { false, true })
            {
                var taps = Walk(new EmptyResultsSkip(), s => Won(s, levelUp: levelUp), WinPath, true, out bool hidden);
                Assert.That(hidden, Is.False, "something is on the screen, so it shows");
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0xeu, 0x18u, 0x1au }),
                    "the AP count, the AP and level-up page, the gil count, the spoils page: one Confirm each, nothing in between");
            }
        }

        [Test]
        public void ABattleWithNoApIsTappedThroughTheGilPanelAndTheSpoils()
        {
            var taps = Walk(new EmptyResultsSkip(), Fled, FleePath, true, out bool hidden);
            Assert.That(hidden, Is.False, "gil was won: the screen shows");
            Assert.That(taps, Is.EqualTo(new[] { 0x13u, 0x18u, 0x1au }), "the gil panel, the gil count, the spoils page");
        }

        [Test]
        public void FullEquipmentLeavesTheEndAndTheExchangeToThePlayer()
        {
            var skip = new EmptyResultsSkip();
            var taps = Walk(skip, s => Won(s, gearFull: true), WinPath, true, out _);
            Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0xeu }),
                "only the AP count and the AP page: with the gear full the spoils page's Confirm opens the exchange");
            var exchange = Walk(skip, s => Won(s, gearFull: true), ExchangePath, true, out _);
            Assert.That(exchange, Is.Empty, "nothing in the equipment exchange is ever tapped: the choice is the player's");
        }

        [Test]
        public void OffOrAutoBattleOffTapsNothing()
        {
            foreach (uint[] path in new[] { WinPath, FleePath, ExchangePath })
            {
                var taps = Walk(new EmptyResultsSkip(), s => Won(s, gearFull: path == ExchangePath), path, false, out bool hidden);
                Assert.That(taps, Is.Empty, "the row off, or auto battle off: the results wait for the player as before");
                Assert.That(hidden, Is.False, "and they show");
            }

            // F4 switched off while the results are up: the rest of the screen waits, as it does from the start
            var skip = new EmptyResultsSkip();
            int tapsOn = 0, tapsAfter = 0;
            skip.Step(Won(0xc), true, 10, 0, _ => { tapsOn++; return true; }, true);
            for (uint u = 11; u < 60; u++) skip.Step(Won(0xe), true, u, 0, _ => { tapsAfter++; return true; }, false);
            Assert.That(tapsOn, Is.EqualTo(1));
            Assert.That(tapsAfter, Is.Zero, "auto battle off: the AP page waits");
        }

        [Test]
        public void OneTapPerWaitNotPerFrameAndAMissedTapComesAgain()
        {
            var skip = new EmptyResultsSkip();
            int taps = 0;
            Func<int, bool> tap = _ => { taps++; return true; };
            // the same update drawn again and again (a paused game, a slow frame): one tap
            for (int frame = 0; frame < 50; frame++) skip.Step(Won(0xe), true, 40, 0, tap, true);
            Assert.That(taps, Is.EqualTo(1), "one tap while the game shows the same update");

            // the tap is in flight (held two updates, then released): it is not repeated
            for (uint u = 41; u < 40 + EmptyResultsSkip.RetapUpdates; u++) skip.Step(Won(0xe), true, u, 0, tap, true);
            Assert.That(taps, Is.EqualTo(1), "a tap in flight is not repeated");

            // the wait is still there RetapUpdates later, so the game never saw the tap: one more
            skip.Step(Won(0xe), true, 40 + EmptyResultsSkip.RetapUpdates, 0, tap, true);
            Assert.That(taps, Is.EqualTo(2), "a wait still there RetapUpdates later gets another tap");
            for (uint u = 47; u < 52; u++) skip.Step(Won(0xe), true, u, 0, tap, true);
            Assert.That(taps, Is.EqualTo(2), "and again no more until the next RetapUpdates");

            // a tap the game cannot take yet is tried again on the next update, never twice for the same update
            skip = new EmptyResultsSkip();
            int tries = 0;
            Func<int, bool> busy = _ => ++tries > 2;
            skip.Step(Won(0xe), true, 50, 0, busy, true);
            skip.Step(Won(0xe), true, 50, 0, busy, true);
            Assert.That(tries, Is.EqualTo(1), "the same update is not tried twice");
            skip.Step(Won(0xe), true, 51, 0, busy, true);
            skip.Step(Won(0xe), true, 52, 0, busy, true);
            Assert.That(tries, Is.EqualTo(3), "refused on 51, tried again on 52 and taken");
            Assert.That(skip.AutoTaps, Is.EqualTo(1), "only a taken tap counts");
        }

        [Test]
        public void EmptyResultsKeepB402sOwnSkip()
        {
            // nothing on the screen: it stays hidden and is tapped through its two waits, as before this lane
            var taps = Walk(new EmptyResultsSkip(), Empty, FleePath, true, out bool hidden);
            Assert.That(hidden, Is.True, "empty results stay hidden");
            Assert.That(taps, Is.Not.Empty, "tapped through");
            Assert.That(taps, Is.SubsetOf(new[] { 0x13u, 0x1au }), "an empty screen only has the gil panel's and the closing wait");
        }

        [Test]
        public void SteppingAllocatesNothing()
        {
            var skip = new EmptyResultsSkip();
            var e = Won(0x1a);
            Func<int, bool> tap = Always;
            uint update = 100;
            bool shown = true, wanted = false, taps = false, active = true;
            Allocations.None("auto-battle results skip: the rule and one step, steady frame", () =>
            {
                update++;
                active = AutoBattleResultsSkip.ActiveFor(true);
                wanted = AutoBattleResultsSkip.Wanted(true, true);
                taps = AutoBattleResultsSkip.Taps(e.State, e.GearFull);
                shown = skip.Step(e, true, update, 0, tap, true);
            });
            Assert.That(shown, Is.False);
            Assert.That(taps, Is.True);
            Assert.That(wanted, Is.True);
            if (!AutoBattleResultsSkip.Forced.HasValue) Assert.That(active, Is.EqualTo(UserSettings.Current.SkipResultsInAutoBattle));
        }

        [Test]
        public void TheRowDefaultsOnAndTheCommandLineWins()
        {
            Assert.That(new UserSettings().SkipResultsInAutoBattle, Is.True, "on by default (the owner: 2026-12-16)");
            Assert.That(JsonUtility.FromJson<UserSettings>("{}").SkipResultsInAutoBattle, Is.True,
                "settings saved before this row load with it on");

            Assert.That(AutoBattleResultsSkip.Parse("on"), Is.True);
            Assert.That(AutoBattleResultsSkip.Parse(" OFF "), Is.False);
            Assert.That(AutoBattleResultsSkip.Parse("1"), Is.True);
            Assert.That(AutoBattleResultsSkip.Parse("0"), Is.False);
            Assert.That(AutoBattleResultsSkip.Parse("maybe"), Is.Null);
            Assert.That(AutoBattleResultsSkip.Parse(""), Is.Null);
            Assert.That(AutoBattleResultsSkip.Parse(null!), Is.Null);
            Assert.That(AutoBattleResultsSkip.IsEnabled(false, "on"), Is.True);
            Assert.That(AutoBattleResultsSkip.IsEnabled(true, "off"), Is.False);
            Assert.That(AutoBattleResultsSkip.IsEnabled(true, "maybe"), Is.True, "an unknown value leaves the saved row");

            var on = new UserSettings { SkipResultsInAutoBattle = true };
            Assert.That(on.WithOverrides(Arg(null), NoFlag, false).SkipResultsInAutoBattle, Is.True, "a player's run keeps the saved On");
            Assert.That(on.WithOverrides(Arg("off"), NoFlag, false).SkipResultsInAutoBattle, Is.False, "--auto-battle-results=off");
            Assert.That(on.WithOverrides(Arg(null), NoFlag, true).SkipResultsInAutoBattle, Is.False,
                "a run that ends itself or loads a developer save has it off unless asked: its checks tap Confirm themselves");
            Assert.That(on.WithOverrides(Arg("on"), NoFlag, true).SkipResultsInAutoBattle, Is.True, "--auto-battle-results=on asks");
            var off = new UserSettings { SkipResultsInAutoBattle = false };
            Assert.That(off.WithOverrides(Arg(null), NoFlag, false).SkipResultsInAutoBattle, Is.False, "Off stays Off");
            Assert.That(off.WithOverrides(Arg("on"), NoFlag, false).SkipResultsInAutoBattle, Is.True);
        }

        [Test]
        public void TheViewSkipsOnlyTheGamesOwnResultsWhileAutoBattleIsOn()
        {
            bool saved = UserSettings.Current.SkipResultsInAutoBattle;
            try
            {
                var s = new Snapshot();
                s.Boosters.AutoBattle = true;
                UserSettings.Current.SkipResultsInAutoBattle = true;
                if (!AutoBattleResultsSkip.Forced.HasValue)
                {
                    Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.True, "auto battle on and the row on");
                    Assert.That(AutoBattleResultsSkip.ActiveFor(true), Is.True, "read live, as the row is changed in Settings");
                }
                Assert.That(BattleEndView.AutoSkipFor(s, staged: true), Is.False, "a staged results (a picture, a gallery) is never tapped");
                s.Boosters.AutoBattle = false;
                Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.False, "auto battle off: unchanged, also mid-results (F4)");
                s.Boosters.AutoBattle = true;
                UserSettings.Current.SkipResultsInAutoBattle = false;
                if (!AutoBattleResultsSkip.Forced.HasValue)
                {
                    Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.False, "the row off: unchanged");
                    Assert.That(AutoBattleResultsSkip.ActiveFor(true), Is.False);
                }

                Assert.That(BattleEndView.AutoSkipHolds(true, true, false), Is.True, "FFXU's own input is held while the skip goes on");
                Assert.That(BattleEndView.AutoSkipHolds(true, false, false), Is.False, "nothing to hold once the results are shut");
                Assert.That(BattleEndView.AutoSkipHolds(true, true, true), Is.False, "nor while the PC menu has the game paused");
                Assert.That(BattleEndView.AutoSkipHolds(false, true, false), Is.False, "nor when nothing is skipped");
            }
            finally { UserSettings.Current.SkipResultsInAutoBattle = saved; }
        }

        [Test]
        public void GamePageHasTheRowThatTogglesAndRespectsTheCommandLine()
        {
            bool savedBefore = UserSettings.Current.SkipResultsInAutoBattle;
            string row = AutoBattleResultsSkip.RowName;
            PauseView? view = null;
            GameObject? host = null;
            try
            {
                UserSettings.Current.SkipResultsInAutoBattle = false;
                OptionsPanel.AutoBattleResultsArgForTest = null;
                (view, host) = OpenOptions();
                var options = view.Options;

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, row, out string initial), Is.True, "Settings › Game has the row");
                Assert.That(initial, Does.Contain("Off"));
                Assert.That(initial, Does.Not.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, row, out _, out bool greyed), Is.True);
                Assert.That(greyed, Is.False, "an unpinned row is not greyed");
                Assert.That(options.TryRowDescriptionForTest(OptionsPanel.GamePage, row, out string description, out Label label), Is.True);
                Assert.That(description, Is.EqualTo(AutoBattleResultsSkip.Description), "the row has its description line");
                Assert.That(description, Has.Length.LessThanOrEqualTo(120), "lane B406: at most 120 characters");
                Assert.That(label, Is.Not.Null);

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, row, 1), Is.True);
                Assert.That(UserSettings.Current.SkipResultsInAutoBattle, Is.True, "stepping switches the saved row to On");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, row, out string afterOn), Is.True);
                Assert.That(afterOn, Does.Contain("On"));
                Assert.That(afterOn, Does.Not.Contain("Off"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, row, 1), Is.True);
                Assert.That(UserSettings.Current.SkipResultsInAutoBattle, Is.False, "stepping again switches back to Off");
                CloseOptions(ref view, ref host);
            }
            finally
            {
                CloseOptions(ref view, ref host);
                OptionsPanel.AutoBattleResultsArgForTest = null;
                UserSettings.Current.SkipResultsInAutoBattle = savedBefore;
            }

            // --auto-battle-results=on locks the row and shows "(command line)", without touching the saved row
            try
            {
                UserSettings.Current.SkipResultsInAutoBattle = false;
                OptionsPanel.AutoBattleResultsArgForTest = "on";
                (view, host) = OpenOptions();
                var options = view.Options;
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, row, out string pinned), Is.True);
                Assert.That(pinned, Does.Contain("(command line)"));
                Assert.That(pinned, Does.Contain("On"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, row, out _, out bool cliGreyed), Is.True);
                Assert.That(cliGreyed, Is.True, "--auto-battle-results=on greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, row, 1), Is.True);
                Assert.That(UserSettings.Current.SkipResultsInAutoBattle, Is.False, "a pinned row never overwrites the saved setting");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, row, out string afterClick), Is.True);
                Assert.That(afterClick, Does.Contain("On"));
                CloseOptions(ref view, ref host);
            }
            finally
            {
                CloseOptions(ref view, ref host);
                OptionsPanel.AutoBattleResultsArgForTest = null;
                UserSettings.Current.SkipResultsInAutoBattle = savedBefore;
            }

            // --auto-battle-results=off pins Off over a saved On
            try
            {
                UserSettings.Current.SkipResultsInAutoBattle = true;
                OptionsPanel.AutoBattleResultsArgForTest = "off";
                (view, host) = OpenOptions();
                var options = view.Options;
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, row, out string pinnedOff), Is.True);
                Assert.That(pinnedOff, Does.Contain("(command line)"));
                Assert.That(pinnedOff, Does.Contain("Off"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, row, out _, out bool offGreyed), Is.True);
                Assert.That(offGreyed, Is.True, "--auto-battle-results=off greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, row, 1), Is.True);
                Assert.That(UserSettings.Current.SkipResultsInAutoBattle, Is.True, "--auto-battle-results=off keeps the saved On");
                CloseOptions(ref view, ref host);
            }
            finally
            {
                CloseOptions(ref view, ref host);
                OptionsPanel.AutoBattleResultsArgForTest = null;
                UserSettings.Current.SkipResultsInAutoBattle = savedBefore;
            }
        }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void AScriptPageOverTheResultsStopsTheSkip()
        {
            // The results' controller has no yes/no and no page of the story's. The game's message windows do read Confirm
            // (a page turned, a choice taken), so while one is up the skip sends nothing.
            Assert.That(AutoBattleResultsSkip.PageOpen(new List<Message>()), Is.False, "no page: nothing to wait for");
            Assert.That(AutoBattleResultsSkip.PageOpen(new List<Message> { new Message { State = 3 } }), Is.False,
                "a page that is closing is on its way out");
            foreach (ushort state in new ushort[] { 1, 2, 4 })
                Assert.That(AutoBattleResultsSkip.PageOpen(new List<Message> { new Message { State = state } }), Is.True,
                    $"a page in state {state} is up");
            Assert.That(AutoBattleResultsSkip.PageOpen(new List<Message> { new Message { State = 3 }, new Message { State = 2 } }), Is.True);

            bool saved = UserSettings.Current.SkipResultsInAutoBattle;
            try
            {
                UserSettings.Current.SkipResultsInAutoBattle = true;
                var s = new Snapshot();
                s.Boosters.AutoBattle = true;
                Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.True, "no page up: the skip goes on");
                foreach (ushort state in new ushort[] { 1, 2, 4 })
                {
                    s.Messages.Clear();
                    s.Messages.Add(new Message { State = state, Mode = 0x02 });
                    Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.False,
                        $"a yes/no page in state {state} over the results: the skip waits for the player");
                }
                s.Messages.Clear();
                s.Messages.Add(new Message { State = 3 });
                Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.True, "once the page is closing the skip goes on again");
                s.Messages.Clear();
                Assert.That(BattleEndView.AutoSkipFor(s, staged: false), Is.True, "and with no page left");
            }
            finally { UserSettings.Current.SkipResultsInAutoBattle = saved; }
        }

        /// <summary>The game in battle with its results open (closed when <paramref name="end"/> is null), as the view gets it.</summary>
        private static Snapshot Game(BattleEnd? end, uint update, bool autoBattle = true)
        {
            var s = new Snapshot { Save = new Save { Valid = true, Gil = 1234 } };
            s.Update = update;
            s.World.Battle = true;
            s.Boosters.AutoBattle = autoBattle;
            if (end != null) { s.Menus.BattleEnd = end; s.Menus.MainMask = 0x20000; }
            return s;
        }

        /// <summary>
        /// Renders every state of <paramref name="path"/> into the view for three frames each, the game's update moving on
        /// with every frame. Returns the states a Confirm tap was asked for at the view's seam (B402's skip and this lane's).
        /// </summary>
        private static List<uint> WalkView(BattleEndView view, Func<uint, BattleEnd> end, uint[] path, ref uint update)
        {
            var taps = new List<uint>();
            uint state = 0;
            view.TapOverride = scan =>
            {
                Assert.That(scan, Is.EqualTo(Confirm), "only Confirm is pressed");
                taps.Add(state);
                return true;
            };
            var text = ViewText();
            foreach (uint s in path)
            {
                state = s;
                for (int frame = 0; frame < 3; frame++) { view.Render(Game(end(s), update), text); update++; }
            }
            return taps;
        }

        /// <summary>
        /// A text the view can name the won item with: its kernel name is filled in ahead, as the gear exchange tests fill
        /// theirs (a text without a game cannot look one up).
        /// </summary>
        private static UiText ViewText()
        {
            var text = new UiText();
            var kernel = (Dictionary<int, string>)typeof(UiText).GetField("_kernel", Any)!.GetValue(text)!;
            kernel[0x2001] = "Won Item";
            return text;
        }

        private static AutoInputHold HoldOf(BattleEndView view) =>
            (AutoInputHold)typeof(BattleEndView).GetField("_autoSkipInput", Any)!.GetValue(view)!;

        private static void Show(bool on)
        {
            BattleEndView.SuppressBackdrop = on;
            SpoilsModelStage.SuppressRender = on;
        }

        /// <summary>
        /// An editor panel with a <see cref="Ui"/>, as the gear exchange tests build one: the view renders the game's own
        /// results into it. The <see cref="Ui"/> is <c>Ui.Instance</c> meanwhile (what its Awake makes it, which EditMode
        /// does not run): the view asks it whether the PC menu is up.
        /// </summary>
        private sealed class ResultsPanel : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly GameObject _uiGo;
            private readonly Ui? _instanceBefore;
            internal readonly VisualElement Root;
            internal readonly Ui Ui;

            internal ResultsPanel()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                _panel = create.Invoke(null, new object[] { _owner })!;
                Root = (VisualElement)panelType.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.AddToClassList("ui-game");
                Root.style.width = 1600;
                Root.style.height = 900;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var baseSheet = Resources.Load<StyleSheet>("ffxu");
                if (baseSheet != null) Root.styleSheets.Add(baseSheet);
                _uiGo = new GameObject("auto-battle results view test");
                Ui = _uiGo.AddComponent<Ui>();
                var instance = typeof(Ui).GetProperty("Instance", Any)!;
                _instanceBefore = (Ui?)instance.GetValue(null);
                instance.GetSetMethod(true)!.Invoke(null, new object[] { Ui });
            }

            public void Dispose()
            {
                typeof(Ui).GetProperty("Instance", Any)!.GetSetMethod(true)!.Invoke(null, new object?[] { _instanceBefore });
                if (_uiGo != null) UnityEngine.Object.DestroyImmediate(_uiGo);
                if (_panel is IDisposable d) d.Dispose();
                UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        [Test]
        public void TheViewTapsTheGamesOwnResultsOncePerWaitThroughItsSeam()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            try
            {
                uint update = 10;
                var taps = WalkView(view, s => Won(s), WinPath, ref update);
                Assert.That(view.Open, Is.True, "something is on the results: the screen shows");
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0xeu, 0x18u, 0x1au }), "one Confirm at each of the game's waits, nothing else");
                Assert.That(view.SkipEmpty.AutoTaps, Is.EqualTo(4));
                Assert.That(view.SkipEmpty.AutoTappedStates, Is.EqualTo((1u << 0xc) | (1u << 0xe) | (1u << 0x18) | (1u << 0x1a)));
                Assert.That(view.SkipEmpty.SkippedCount, Is.Zero, "B402's own skip never ran: the screen had something on it");
            }
            finally { Show(false); }
        }

        [Test]
        public void TheViewPassesALevelUpPageAndAFleeWithGilAndLeavesAnEmptyFleeToB402()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            try
            {
                var text = ViewText();
                uint update = 10;
                // a level-up: its entries page (0xa) is the game's own and passes by itself; the waits are tapped as in any win
                var level = WalkView(view, s => Won(s, levelUp: true), WinPath, ref update);
                Assert.That(level, Is.EqualTo(new[] { 0xcu, 0xeu, 0x18u, 0x1au }), "the level-up page is never tapped");
                for (int frame = 0; frame < 3; frame++) { view.Render(Game(null, update), text); update++; }

                // a flee with gil stolen on the way: the gil panel, the gil count and the spoils page
                var fled = WalkView(view, Fled, FleePath, ref update);
                Assert.That(fled, Is.EqualTo(new[] { 0x13u, 0x18u, 0x1au }));
                Assert.That(view.SkipEmpty.AutoTaps, Is.EqualTo(7));
                for (int frame = 0; frame < 3; frame++) { view.Render(Game(null, update), text); update++; }

                // an empty flee (lane B402): the screen stays hidden and is tapped through its two waits; this lane adds nothing
                int autoTaps = view.SkipEmpty.AutoTaps;
                var empty = WalkView(view, Empty, FleePath, ref update);
                Assert.That(view.Open, Is.False, "empty results stay hidden");
                Assert.That(empty, Is.Not.Empty, "tapped through");
                Assert.That(empty, Is.SubsetOf(new[] { 0x13u, 0x1au }), "the gil panel's and the closing wait only");
                Assert.That(view.SkipEmpty.AutoTaps, Is.EqualTo(autoTaps), "one tapper here: B402's, none of this lane's");
                Assert.That(view.SkipEmpty.SkippedCount, Is.EqualTo(1));
            }
            finally { Show(false); }
        }

        [Test]
        public void ALostBattleHasNoResultsToTap()
        {
            // A lost battle (game over) never opens the results; with the menu slot's bit gone the view treats them as closed
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            try
            {
                int asked = 0;
                view.TapOverride = _ => { asked++; return true; };
                var text = ViewText();
                uint update = 10;
                var lost = new BattleEnd { Open = false, State = 0, GilWon = 480, GilLeft = 0, GilStep = 40, Ap = new byte[72] };
                for (int frame = 0; frame < 10; frame++) { view.Render(Game(lost, update), text); update++; }
                Assert.That(view.Open, Is.False, "no results are shown");
                var stale = Game(Won(0x1a), update);
                stale.Menus.MainMask = 0;
                for (int frame = 0; frame < 10; frame++) { view.Render(stale, text); update++; }
                Assert.That(asked, Is.Zero, "nothing is tapped while the results are closed, whatever their record says");
                Assert.That(view.SkipEmpty.AutoTaps, Is.Zero);
                Assert.That(HoldOf(view).Held, Is.False, "and nothing is held");
            }
            finally { Show(false); }
        }

        [Test]
        public void TheViewStopsWhenAutoBattleOrTheRowGoesOffMidResults()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            bool saved = UserSettings.Current.SkipResultsInAutoBattle;
            try
            {
                var taps = new List<uint>();
                uint state = 0;
                view.TapOverride = scan => { taps.Add(state); return true; };
                var text = ViewText();
                uint update = 10;
                state = 0xc; view.Render(Game(Won(state), update++), text);
                state = 0xe;
                for (int frame = 0; frame < 5; frame++) view.Render(Game(Won(state), update++, autoBattle: false), text);
                UserSettings.Current.SkipResultsInAutoBattle = false;
                for (int frame = 0; frame < 5; frame++) view.Render(Game(Won(state), update++), text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu }), "F4 off, or the row off, while the results are open: the AP page waits");
                // back on: the rest goes on from where the results are
                UserSettings.Current.SkipResultsInAutoBattle = true;
                state = 0x18; view.Render(Game(Won(state), update++), text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0x18u }));
            }
            finally { UserSettings.Current.SkipResultsInAutoBattle = saved; Show(false); }
        }

        [Test]
        public void AScriptPageOverTheResultsStopsTheTaps()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            try
            {
                var taps = new List<uint>();
                uint state = 0;
                view.TapOverride = scan => { taps.Add(state); return true; };
                var text = ViewText();
                uint update = 10;
                state = 0xc; view.Render(Game(Won(state), update++), text);
                state = 0xe;
                var page = Game(Won(state), update++);
                page.Messages.Add(new Message { State = 2, Mode = 0x02, Choice = 0 });
                for (int frame = 0; frame < 12; frame++) { page.Update = update++; view.Render(page, text); }
                Assert.That(taps, Is.EqualTo(new[] { 0xcu }), "a yes/no page up over the AP page: no Confirm reaches it");
                Assert.That(HoldOf(view).Held, Is.False, "nothing to send: nothing held");
                page.Messages[0].State = 3;
                page.Update = update++;
                view.Render(page, text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0xeu }), "the page closing: the wait is tapped again");
                state = 0x18; view.Render(Game(Won(state), update++), text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0xeu, 0x18u }));
            }
            finally { Show(false); }
        }

        [Test]
        public void AScriptPageOverEmptyResultsStopsTheEmptySkipsTapsToo()
        {
            // The same seam taps an empty screen through (lane B402), whatever auto battle is: with a script page up that
            // Confirm would reach the page as well, so it waits for the player like the rest
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            var taps = new List<uint>();
            uint state = 0;
            view.TapOverride = scan => { taps.Add(state); return true; };
            var text = ViewText();
            uint update = 10;
            try
            {
                state = 0x13; view.Render(Game(Empty(state), update++, autoBattle: false), text);
                Assert.That(taps, Is.EqualTo(new[] { 0x13u }), "the gil panel's wait is tapped through: nothing is on the screen");
                state = 0x1a;
                var page = Game(Empty(state), update++, autoBattle: false);
                page.Messages.Add(new Message { State = 4, Mode = 0x10 });
                for (int frame = 0; frame < 12; frame++) { page.Update = update++; view.Render(page, text); }
                Assert.That(taps, Is.EqualTo(new[] { 0x13u }), "a page waiting for Confirm over the closing wait: no Confirm reaches it");
                page.Messages[0].State = 3;
                page.Update = update++;
                for (int frame = 0; frame < 2; frame++) { page.Update = update++; view.Render(page, text); }
                Assert.That(taps, Is.EqualTo(new[] { 0x13u, 0x1au }), "the page closing: the closing wait is tapped through");
                Assert.That(view.SkipEmpty.SkippedCount, Is.EqualTo(1), "and the empty screen was still skipped as one");
                Assert.That(view.SkipEmpty.AutoTaps, Is.Zero, "none of it was auto battle's");
            }
            finally { Show(false); }
        }

        [Test]
        public void ThePcMenuStopsTheTapsAndALoadLeavesNothingBehind()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { SkipEmpty = new EmptyResultsSkip() };
            var ui = panel.Ui;
            var pause = new PauseView(new VisualElement(), ui);
            var pauseProperty = typeof(Ui).GetProperty("Pause", Any)!;
            int asked = 0;
            var taps = new List<uint>();
            uint state = 0;
            view.TapOverride = scan => { asked++; taps.Add(state); return true; };
            var text = ViewText();
            uint update = 10;
            try
            {
                Assert.That(Ui.Instance, Is.SameAs(ui), "the panel's Ui is the one the view asks about the PC menu");
                pauseProperty.GetSetMethod(true)!.Invoke(ui, new object[] { pause });
                state = 0xc; view.Render(Game(Won(state), update++), text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu }), "the AP count's wait is tapped");
                Assert.That(HoldOf(view).Held, Is.True);

                // Esc: the PC menu has the game paused. A Load from battle starts here: nothing is sent, the hold is let go
                pause.OpenForTest();
                state = 0xe;
                for (int frame = 0; frame < 20; frame++) { view.Render(Game(Won(state), update++), text); }
                Assert.That(asked, Is.EqualTo(1), "with the PC menu up the seam is not even asked for a tap");
                Assert.That(HoldOf(view).Held, Is.False);

                // the save loads: the battle is gone; then the menu closes
                for (int frame = 0; frame < 5; frame++) { view.Render(Game(null, update++), text); }
                pause.Dispose();
                for (int frame = 0; frame < 5; frame++) { view.Render(Game(null, update++), text); }
                Assert.That(asked, Is.EqualTo(1), "nothing is sent into the game that was loaded");

                // the next results (a battle in the loaded game) start clean
                state = 0x1a; view.Render(Game(Won(state), update++), text);
                Assert.That(taps, Is.EqualTo(new[] { 0xcu, 0x1au }));
                Assert.That(view.SkipEmpty.AutoTappedStates, Is.EqualTo(1u << 0x1a), "nothing is left of the results before the load");
            }
            finally
            {
                pauseProperty.GetSetMethod(true)!.Invoke(ui, new object?[] { null });
                Show(false);
            }
        }

        [Test]
        public void TheHoldForAnUnfocusedWindowFollowsTheResults()
        {
            // What lets the taps reach an unfocused window (lane B332's hold) is taken only while the game's own results
            // are open, auto battle is on and the row is on, and let go the frame any of that ends
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            var view = new BattleEndView(panel.Root, panel.Ui) { TapOverride = Always, SkipEmpty = new EmptyResultsSkip() };
            bool saved = UserSettings.Current.SkipResultsInAutoBattle;
            var hold = HoldOf(view);
            var text = ViewText();
            try
            {
                uint update = 10;
                view.Render(Game(null, update++), text);
                Assert.That(hold.Held, Is.False, "in battle: nothing to tap, nothing held");
                view.Render(Game(Won(0x9), update++), text);
                Assert.That(hold.Held, Is.True, "the results open with auto battle on: held");
                view.Render(Game(Won(0xc), update++, autoBattle: false), text);
                Assert.That(hold.Held, Is.False, "auto battle switched off while the results are open: let go");
                view.Render(Game(Won(0xe), update++), text);
                Assert.That(hold.Held, Is.True);
                UserSettings.Current.SkipResultsInAutoBattle = false;
                view.Render(Game(Won(0xe), update++), text);
                Assert.That(hold.Held, Is.False, "the row switched off in Settings: let go");
                UserSettings.Current.SkipResultsInAutoBattle = true;
                view.Render(Game(Won(0x18), update++), text);
                Assert.That(hold.Held, Is.True);
                view.Render(Game(null, update++), text);
                Assert.That(hold.Held, Is.False, "the results closed: let go the same frame");
            }
            finally
            {
                UserSettings.Current.SkipResultsInAutoBattle = saved;
                view.Dispose();
                Show(false);
            }
            Assert.That(hold.Held, Is.False, "the view's end lets the hold go whatever it last asked");
        }

        [Test]
        public void TheViewsFramesInBattleAndInTheResultsAllocateNothing()
        {
            Assert.That(AutoBattleResultsSkip.Forced, Is.Null, "an EditMode run is not automated: the saved row decides");
            using var panel = new ResultsPanel();
            Show(true);
            using var view = new BattleEndView(panel.Root, panel.Ui) { TapOverride = Always, SkipEmpty = new EmptyResultsSkip() };
            try
            {
                var text = ViewText();
                var battle = Game(null, 50);
                var spoils = Game(Won(0x1a), 60);
                Allocations.None("auto-battle results skip: a frame in battle, the results closed", () => view.Render(battle, text));
                Allocations.None("auto-battle results skip: a frame with the results shown at a wait (the same update: no tap)",
                    () => view.Render(spoils, text));
                Assert.That(view.Open, Is.True, "the results were shown for those frames");
                Assert.That(view.SkipEmpty.AutoTaps, Is.EqualTo(1), "one tap for the spoils page's wait, the first frame");
            }
            finally { Show(false); }
        }

        /// <summary>The PC menu, open on Settings › Game.</summary>
        private static (PauseView View, GameObject Host) OpenOptions()
        {
            var host = new GameObject("auto-battle results options test");
            var ui = host.AddComponent<Ui>();
            var view = new PauseView(new VisualElement(), ui);
            view.OpenForTest();
            view.Options.Show(null!, null!);
            view.Options.SetCategory(OptionsPanel.GamePage);
            return (view, host);
        }

        private static void CloseOptions(ref PauseView? view, ref GameObject? host)
        {
            view?.Dispose();
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
            view = null;
            host = null;
        }
    }
}
