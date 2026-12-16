// FFXU (lane B449 review, auto-sale-marks): what counts as gear arriving: a free slot taken, and a piece won swapped
// in where a held piece stood while the results gear exchange is under way. Never a piece changed where it lies at
// another time, and never a table that changed under a load, a room change or the title.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class AutoSaleMarksTests
    {
        /// <summary>Quiet frames on <paramref name="stamp"/> until the watch asks for its new baseline, and gives it.</summary>
        private static void Resettle(AutoSaleWatch w, byte[] table, ulong stamp)
        {
            for (int i = 0; i < w.SettleTicks; i++)
                Assert.That(w.Step(stamp, true, false), Is.EqualTo(i + 1 < w.SettleTicks ? AutoSaleStep.Waiting : AutoSaleStep.Changed), $"quiet frame {i}");
            Assert.That(w.State, Is.EqualTo(AutoSaleState.Active));
            Assert.That(w.Apply(table, stamp), Is.EqualTo(0), "the new baseline marks nothing");
        }

        [Test]
        public void APieceCustomizedWhereItLiesIsNeverNewGearWhateverNameTheGameGivesIt()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            var stonestrike = new GearFingerprint(0x30, 0, false, 1, 0x8001, 0xffff, 0xffff, 0xffff);
            var renamed = new GearFingerprint(0x3131, 0, false, 1, 0x8001, 0xffff, 0xffff, 0xffff);
            store.SetMark(At(1, stonestrike), EquipmentMark.ForSale);
            store.SetMark(At(9, renamed), EquipmentMark.ForSale);
            store.SetMark(At(11, Plain), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = new byte[AutoSaleWatch.TableBytes];
            Put(table, 7, 0x30);                                                   // a plain sword the player will customize
            Put(table, 8, 0x30, slots: 1, abilities: new ushort[] { 0x8001 });     // will lose its ability
            Put(table, 1, 0x30, slots: 1, abilities: new ushort[] { 0x8001 });
            Put(table, 9, 0x3131, slots: 1, abilities: new ushort[] { 0x8001 });
            Put(table, 11, 0x30);
            Settle(w, table);

            // Customizing slot 7 writes the ability, and the game may give the weapon the name such a weapon
            // carries. It is the player's own piece, worked on: never new gear, though the player once marked a
            // piece of just that name and those abilities for sale.
            Put(table, 7, 0x3131, slots: 1, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 2), Is.EqualTo(0), "customized in place under a new name");
            Assert.That(store.GetMarkBySlot(7), Is.EqualTo(EquipmentMark.None));

            // An ability taken off slot 8 in place (the unlearn menu) leaves a piece of a kind that is remembered.
            Put(table, 8, 0x30);
            Assert.That(Arrive(w, table, 3), Is.EqualTo(0), "an ability taken off where it lies");
            Assert.That(store.GetMarkBySlot(8), Is.EqualTo(EquipmentMark.None));
            Assert.That(w.Marked, Is.Zero);
        }

        [Test]
        public void APieceMovedIntoAnEmptySlotIsNotNewGear()
        {
            // A list rebuilt or sorted can put a held piece where nothing stood. No copy was gained: not new gear.
            var store = Store();
            store.SetSaveIdentity("dev-10");
            var other = new GearFingerprint(0x21, 0, false, 2, 0x8003, 0xffff, 0xffff, 0xffff);
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            store.Remember(other);   // a kind on the list whose held piece the player left unmarked
            var w = new AutoSaleWatch(store);
            var table = new byte[AutoSaleWatch.TableBytes];
            Put(table, 3, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8003 });
            Put(table, 9, 0x50);
            Settle(w, table);

            // The list is rebuilt: the piece at 6 is written at 8 and 6 is left empty.
            Put(table, 6, 0);
            Put(table, 8, 0x21, slots: 2, abilities: new ushort[] { 0x8003 });
            Assert.That(Arrive(w, table, 2), Is.Zero, "moved, not arrived");
            Assert.That(store.GetMarkBySlot(8), Is.EqualTo(EquipmentMark.None));
            Assert.That(w.Marked, Is.Zero);

            // The same kind really arriving, beside it, is marked: one more copy than before.
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8003 });
            Assert.That(Arrive(w, table, 3), Is.EqualTo(1), "one more copy: arrived");
            Assert.That(store.GetMarkBySlot(6), Is.EqualTo(EquipmentMark.ForSale));
        }

        [Test]
        public void AGearFullExchangeBringsTheWonPieceInPlaceAndNothingElseDoes()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            var twin = new GearFingerprint(0x21, 0, false, 2, 0x8002, 0xffff, 0xffff, 0xffff);   // the same weapon, another ability
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            store.Remember(twin);   // a kind on the list whose held piece the player left unmarked
            var w = new AutoSaleWatch(store);
            var table = new byte[AutoSaleWatch.TableBytes];
            Put(table, 3, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8002 });   // held, never marked
            Put(table, 8, 0x50);
            Put(table, 9, 0x50);
            Settle(w, table);

            // The inventory is full: the won Sword takes slot 8's place in the table.
            Put(table, 8, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 2, exchange: true), Is.EqualTo(1), "swapped in place");
            Assert.That(store.GetMarkBySlot(8), Is.EqualTo(EquipmentMark.ForSale));

            // The player swaps again: a won Sword for the piece at slot 6, the same weapon with another ability.
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 3, exchange: true), Is.EqualTo(1), "swapped in place where a piece of the same name stood");
            Assert.That(store.GetMarkBySlot(6), Is.EqualTo(EquipmentMark.ForSale));

            // Swapped back: the player's own piece is at slot 6 again. It never arrived.
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8002 });
            Assert.That(Arrive(w, table, 4, exchange: true), Is.EqualTo(0), "swapped back: the player's own piece again");
            Assert.That(store.GetMark(At(6, twin)), Is.EqualTo(EquipmentMark.None));
            Assert.That(w.Marked, Is.EqualTo(2));

            // The exchange over, the table stands still, and the next piece to change where it lies is not new
            // gear: outside an exchange that is a piece customized there.
            Put(table, 9, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 5), Is.EqualTo(0), "changed where it lies once the exchange is over");
            Assert.That(store.GetMarkBySlot(9), Is.EqualTo(EquipmentMark.None));
            Assert.That(w.Marked, Is.EqualTo(2));
        }

        [Test]
        public void TheWatchComparesNoTableWhileALoadARoomChangeOrTheTitleIsUnderWay()
        {
            // What a frame is, from the snapshot alone.
            var s = new Snapshot();
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.False, "no save block");
            s.Save.Valid = true;
            s.World.Map = 0x7a;
            Assert.That(AutoSaleMarks.ReadFrame(s), Is.EqualTo(new AutoSaleMarks.Frame(true, false, false)), "a quiet frame in the field");
            s.World.MapChange = true;
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.False, "a map jump");
            s.World.MapChange = false;
            s.World.MapLoading = true;
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.False, "a field map loading");
            s.World.MapLoading = false;
            s.World.SceneLoading = true;
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.False, "a scene loading");
            s.World.SceneLoading = false;
            s.Menus.SaveState = 1;
            var f = AutoSaleMarks.ReadFrame(s);
            Assert.That(f.Saving, Is.True, "the game's save machine running");
            Assert.That(f.Quiet, Is.False);
            s.Menus.SaveState = 0;
            s.World.Map = PcMenuRouting.TitleMap;
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.False, "the title");
            s.World.Map = 0x7a;
            LoadCover.Begin();
            f = AutoSaleMarks.ReadFrame(s);
            Assert.That(f.Saving, Is.True, "a load pressed for: its cover is up until the room is shown");
            Assert.That(f.Quiet, Is.False);
            LoadCover.Fail();
            Assert.That(AutoSaleMarks.ReadFrame(s).Quiet, Is.True, "the load refused: nothing is under way");

            // The results gear exchange, and only it.
            s.Menus.BattleEnd.Open = true;
            s.Menus.BattleEnd.State = 0x25;
            Assert.That(AutoSaleMarks.ReadFrame(s).Exchange, Is.False, "gear won with room for it");
            s.Menus.BattleEnd.GearFull = true;
            Assert.That(AutoSaleMarks.ReadFrame(s).Exchange, Is.True);
            s.Menus.BattleEnd.State = 0x1b;
            Assert.That(AutoSaleMarks.ReadFrame(s).Exchange, Is.False, "before the spoils are listed");
            s.Menus.BattleEnd.State = 0x2a;
            Assert.That(AutoSaleMarks.ReadFrame(s).Exchange, Is.False, "the results leaving");
            s.Menus.BattleEnd.Open = false;
            Assert.That(AutoSaleMarks.ReadFrame(s).Exchange, Is.False);

            // So a table that changes while the game is not still is never compared: what it holds afterwards is
            // only the next baseline.
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = SwordRecordTable();
            Settle(w, table);
            Put(table, 40, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(2, quiet: false, saving: false), Is.EqualTo(AutoSaleStep.Waiting), "changed while the game was not still: not compared");
            Resettle(w, table, 2);
            Assert.That(store.GetMarkBySlot(40), Is.EqualTo(EquipmentMark.None), "gear that came with the load is not marked");
            Assert.That(w.Marked, Is.Zero);
        }
    }
}
