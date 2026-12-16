// FFXU (lane B449, auto-sale-marks): EditMode tests — the remembered list, the arrival watch on g_Equipment, the
// results list's glyph, and what the watch never does.
#nullable enable
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class AutoSaleMarksTests
    {
        private const int Rec = AutoSaleWatch.RecordBytes;

        private static readonly GearFingerprint Sword = new GearFingerprint(0x21, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff);
        private static readonly GearFingerprint Plain = new GearFingerprint(0x30, 0, false, 0, 0xffff, 0xffff, 0xffff, 0xffff);

        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-autosale-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private EquipmentMarksStore Store() => new EquipmentMarksStore(_dir);

        private static GearIdentity At(int slot, in GearFingerprint f) => new GearIdentity((ushort)slot, f);

        /// <summary>A g_Equipment record: in use unless its name is 0; nobody wears it unless said.</summary>
        private static void Put(byte[] table, int slot, ushort name, byte owner = 0, bool armor = false, byte worn = 0xff,
            byte slots = 0, params ushort[] abilities)
        {
            int o = slot * Rec;
            for (int k = 0; k < Rec; k++) table[o + k] = 0;
            table[o] = (byte)name;
            table[o + 1] = (byte)(name >> 8);
            table[o + 2] = name == 0 ? (byte)0 : (byte)1;
            table[o + 4] = owner;
            table[o + 5] = armor ? (byte)1 : (byte)0;
            table[o + 6] = worn;
            table[o + 0xb] = slots;
            for (int k = 0; k < abilities.Length && k < 4; k++)
            {
                table[o + 0x0e + 2 * k] = (byte)abilities[k];
                table[o + 0x0f + 2 * k] = (byte)(abilities[k] >> 8);
            }
        }

        private static GearFingerprint Piece(byte[] table, int slot) =>
            GearFingerprint.FromTableRecord(new ReadOnlySpan<byte>(table, slot * Rec, Rec));

        private static byte[] SwordRecordTable()
        {
            var t = new byte[AutoSaleWatch.TableBytes];
            Put(t, 3, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            return t;
        }

        /// <summary>Brings the watch to its baseline and asserts the frames it takes.</summary>
        private static void Settle(AutoSaleWatch w, byte[] table)
        {
            w.Reset();
            Assert.That(w.Step(1, true, false), Is.EqualTo(AutoSaleStep.Waiting), "the frame it starts");
            for (int i = 1; i < w.SettleTicks; i++)
                Assert.That(w.Step(1, true, false), Is.EqualTo(AutoSaleStep.Waiting), $"quiet frame {i}");
            Assert.That(w.Step(1, true, false), Is.EqualTo(AutoSaleStep.Changed), "the frame the baseline is due");
            Assert.That(w.Apply(table, 1), Is.EqualTo(0), "the baseline marks nothing");
            Assert.That(w.State, Is.EqualTo(AutoSaleState.Active));
            Assert.That(w.Step(1, true, false), Is.EqualTo(AutoSaleStep.Unchanged));
        }

        /// <summary>
        /// A look at <paramref name="table"/> after <paramref name="stamp"/> moved, in a quiet frame;
        /// <paramref name="exchange"/> is true while the results gear exchange is under way.
        /// </summary>
        private static int Arrive(AutoSaleWatch w, byte[] table, ulong stamp, bool exchange = false)
        {
            Assert.That(w.Step(stamp, true, false), Is.EqualTo(AutoSaleStep.Changed), "a changed table is asked for");
            return w.Apply(table, stamp, exchange);
        }

        [Test]
        public void AGearMarkedForSaleIsRememberedByWhatItIsWhateverSlotItIsIn()
        {
            var store = Store();
            store.SetSaveIdentity("dev-7");
            Assert.That(store.RememberedCount, Is.Zero);
            Assert.That(UserSettings.Current.AutoMarkGear, Is.True, "the setting is on by default");

            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);
            Assert.That(store.IsRemembered(At(150, Sword).Fingerprint), Is.True, "another slot, the same piece");
            Assert.That(store.IsRemembered(new GearFingerprint(0x21, 0, false, 2, 0x8001, 0xffff, 0xff, 0)), Is.True,
                "0, 0xff and 0xffff are all an empty slot");
            Assert.That(store.IsRemembered(Plain), Is.False, "another weapon");
            Assert.That(store.IsRemembered(new GearFingerprint(0x21, 1, false, 2, 0x8001, 0xffff, 0xffff, 0xffff)), Is.False,
                "another owner's");
            Assert.That(store.IsRemembered(new GearFingerprint(0x21, 0, false, 3, 0x8001, 0x8002, 0xffff, 0xffff)), Is.False,
                "other abilities");

            // Favourite takes it off, and so does unmarking a piece that was for sale.
            store.SetMark(At(3, Sword), EquipmentMark.Favourite);
            Assert.That(store.IsRemembered(Sword), Is.False, "a favourite is not sold again");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);
            store.SetMark(At(3, Sword), EquipmentMark.None);
            Assert.That(store.IsRemembered(Sword), Is.False, "unmarked gear is not sold again");
            Assert.That(store.ChangeCount, Is.EqualTo(4));
            Assert.That(store.GetChange(0).Reason, Is.EqualTo(EquipmentMarkReason.Player));
            Assert.That(store.GetChange(0).Mark, Is.EqualTo(EquipmentMark.ForSale));

            // A sale removes the mark and keeps the list: that is the point of the list.
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.RemoveExact(At(3, Sword)), Is.True);
            Assert.That(store.Count, Is.Zero);
            Assert.That(store.IsRemembered(Sword), Is.True);

            // The list is stored with the marks and comes back with them.
            var again = Store();
            again.SetSaveIdentity("dev-7");
            Assert.That(again.RememberedCount, Is.EqualTo(1));
            Assert.That(again.IsRemembered(Sword), Is.True);
        }

        [Test]
        public void AMarksFileFromBeforeTheListStillLoads()
        {
            var store = Store();
            string path = store.FilePathForKey("dev-8");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{\"version\":1,\"saveKey\":\"dev-8\",\"entries\":[{\"slot\":3,\"mark\":1,"
                + "\"nameId\":33,\"owner\":0,\"armor\":false,\"slots\":2,\"a0\":32769,\"a1\":65535,\"a2\":65535,\"a3\":65535}]}");
            store.SetSaveIdentity("dev-8");
            Assert.That(store.Count, Is.EqualTo(1), "the marks are there");
            Assert.That(store.GetMarkBySlot(3), Is.EqualTo(EquipmentMark.ForSale));
            Assert.That(store.RememberedCount, Is.Zero, "an old file has no list");

            // Gear the player had already marked before the list existed is remembered when it is marked again.
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);
            string json = File.ReadAllText(path);
            Assert.That(json, Does.Contain("\"version\": 2"));
            Assert.That(json, Does.Contain("\"remembered\""));
        }

        [Test]
        public void RememberedGearIsMarkedForSaleAsSoonAsItArrivesInAFreeSlot()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            store.ClearChanges();
            var w = new AutoSaleWatch(store);
            var table = SwordRecordTable();
            Settle(w, table);
            Assert.That(UserSettings.Current.AutoMarkGear, Is.True);

            // A drop lands in slot 40 between two looks.
            Put(table, 40, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 2), Is.EqualTo(1));
            Assert.That(store.GetMark(At(40, Sword)), Is.EqualTo(EquipmentMark.ForSale), "the new piece is marked at once");
            Assert.That(store.GetMark(At(3, Sword)), Is.EqualTo(EquipmentMark.ForSale), "the player's own mark stays");
            Assert.That(store.ChangeCount, Is.EqualTo(1));
            Assert.That(store.GetChange(0).Slot, Is.EqualTo(40));
            Assert.That(store.GetChange(0).Reason, Is.EqualTo(EquipmentMarkReason.Auto));
            Assert.That(w.Marked, Is.EqualTo(1));
            Assert.That(w.DescribeLast(table), Is.EqualTo("slot 40 (name 0x0021)"));

            // Gear nobody remembers arrives next: nothing.
            Put(table, 41, 0x30);
            Assert.That(Arrive(w, table, 3), Is.EqualTo(0));
            Assert.That(store.GetMarkBySlot(41), Is.EqualTo(EquipmentMark.None));
        }

        [Test]
        public void NothingIsMarkedWithTheSettingOff()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            store.ClearChanges();
            var w = new AutoSaleWatch(store) { Enabled = false };
            var table = SwordRecordTable();
            Assert.That(w.Step(1, true, false), Is.EqualTo(AutoSaleStep.Off));
            Put(table, 40, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(2, true, false), Is.EqualTo(AutoSaleStep.Off));
            Assert.That(w.Apply(table, 2), Is.EqualTo(0));
            Assert.That(store.Count, Is.EqualTo(1), "only the player's own mark");
            Assert.That(store.ChangeCount, Is.Zero);

            // Switched on again, the table as it stands is only a baseline: the piece already there is not marked.
            w.Enabled = true;
            Settle(w, table);
            Assert.That(store.GetMarkBySlot(40), Is.EqualTo(EquipmentMark.None));

            // And with nothing remembered there is nothing to watch.
            store.Forget(Sword);
            Assert.That(w.Step(3, true, false), Is.EqualTo(AutoSaleStep.Off));
        }

        [Test]
        public void TheWatchNeverMarksAFavouriteAGearSomebodyWearsOrAGearThePlayerUnmarked()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = SwordRecordTable();
            Settle(w, table);

            // The player marks a plain sword for sale, then makes slot 5 a favourite: its kind leaves the list, and
            // gear like it is not marked.
            store.SetMark(At(5, Plain), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Plain), Is.True);
            store.SetMark(At(5, Plain), EquipmentMark.Favourite);
            Assert.That(store.IsRemembered(Plain), Is.False);
            Put(table, 20, 0x30);
            Assert.That(Arrive(w, table, 2), Is.EqualTo(0), "favourite: not remembered any more");
            Assert.That(store.GetMark(At(5, Plain)), Is.EqualTo(EquipmentMark.Favourite));

            // A kind that is remembered, arriving on somebody's back: never marked.
            Put(table, 21, 0x21, worn: 0, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 3), Is.EqualTo(0), "worn: never marked");
            Assert.That(store.GetMarkBySlot(21), Is.EqualTo(EquipmentMark.None));

            // A slot the game does not count as owned: never marked.
            Put(table, 24, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            table[24 * Rec + 3] = 0x02;
            Assert.That(Arrive(w, table, 4), Is.EqualTo(0), "hidden: never marked");

            // Marked once as it arrives; the player unmarks it: that piece is never marked again. While the player's
            // own mark on slot 3 stands the kind stays remembered, so gear like it that arrives later is marked.
            Put(table, 22, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 5), Is.EqualTo(1));
            Assert.That(store.GetMarkBySlot(22), Is.EqualTo(EquipmentMark.ForSale));
            store.SetMark(At(22, Sword), EquipmentMark.None);
            Assert.That(store.IsRemembered(Sword), Is.True, "slot 3 is still marked for sale");
            Put(table, 22, 0x21, slots: 2, abilities: new ushort[] { 0x8002 });   // customized where it lies
            Assert.That(Arrive(w, table, 6), Is.EqualTo(0), "the piece the player unmarked is never marked again");
            Assert.That(store.GetMarkBySlot(22), Is.EqualTo(EquipmentMark.None));
            Put(table, 23, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 7), Is.EqualTo(1), "new gear like a kind still marked for sale is marked");
            Assert.That(store.GetMarkBySlot(23), Is.EqualTo(EquipmentMark.ForSale));

            // The player unmarks every piece of the kind: it leaves the list, and nothing is watched.
            store.SetMark(At(23, Sword), EquipmentMark.None);
            Assert.That(store.IsRemembered(Sword), Is.True, "slot 3 is still marked for sale");
            store.SetMark(At(3, Sword), EquipmentMark.None);
            Assert.That(store.IsRemembered(Sword), Is.False, "unmarked: the kind leaves the list");
            Put(table, 24, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(8, true, false), Is.EqualTo(AutoSaleStep.Off), "nothing remembered: nothing watched");
            Assert.That(store.GetMarkBySlot(24), Is.EqualTo(EquipmentMark.None));
        }

        [Test]
        public void APieceCustomizedWhereItLiesAndAListMovedUpByASaleBringNoNewGear()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            var stonestrike = new GearFingerprint(0x30, 0, false, 1, 0x8001, 0xffff, 0xffff, 0xffff);
            store.SetMark(At(3, stonestrike), EquipmentMark.ForSale);
            store.SetMark(At(1, Sword), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = new byte[AutoSaleWatch.TableBytes];
            Put(table, 7, 0x30);                       // a plain sword the player will customize
            Put(table, 0, 0x11);                       // something to sell
            Put(table, 1, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 2, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });   // a twin the player left unmarked
            Put(table, 3, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 4, 0x12);
            Settle(w, table);

            // Customizing slot 7 into the remembered kind is not gear arriving.
            Put(table, 7, 0x30, slots: 1, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 2), Is.EqualTo(0), "customized in place");
            Assert.That(store.GetMarkBySlot(7), Is.EqualTo(EquipmentMark.None));

            // Selling slot 0 moves the list up one slot: every piece after it changes slot, and none is new gear.
            Put(table, 0, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 1, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 2, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Put(table, 3, 0x12);
            Put(table, 4, 0x00);
            Assert.That(Arrive(w, table, 3), Is.EqualTo(0), "moved up by a sale");
            Assert.That(store.GetMarkBySlot(0), Is.EqualTo(EquipmentMark.None), "the twin that moved into slot 0 stays unmarked");

            // A slot that comes to hold another piece where it lies, outside the results gear exchange, is never new
            // gear (a piece customized or renamed there; the exchange has its own test, in AutoSaleMarksTests.Arrivals).
            Put(table, 6, 0x50);
            Settle(w, table);
            Put(table, 6, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(Arrive(w, table, 5), Is.EqualTo(0), "changed where it lies, no exchange under way");
            Assert.That(store.GetMarkBySlot(6), Is.EqualTo(EquipmentMark.None));
            Assert.That(w.Marked, Is.Zero);
        }

        [Test]
        public void ALoadOrNewGameStartsFromANewBaselineAndAGearTableReplacedWholeIsNotArrivals()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = SwordRecordTable();
            Settle(w, table);

            // The save machine runs and the table changes under it: never compared; a new baseline after.
            Assert.That(w.Step(2, false, true), Is.EqualTo(AutoSaleStep.Waiting), "a load is never diffed");
            Put(table, 44, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(3, false, false), Is.EqualTo(AutoSaleStep.Waiting), "a map still loading");
            Assert.That(w.Step(3, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(3, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(3, true, false), Is.EqualTo(AutoSaleStep.Changed));
            Assert.That(w.Apply(table, 3), Is.EqualTo(0), "the gear the loaded save already had is not marked");
            Assert.That(store.GetMarkBySlot(44), Is.EqualTo(EquipmentMark.None));

            // A change mid-window restarts it, and the table behind the new baseline is never diffed.
            Assert.That(w.Step(3, true, false), Is.EqualTo(AutoSaleStep.Unchanged));
            Assert.That(w.Step(4, false, true), Is.EqualTo(AutoSaleStep.Waiting), "another load");
            Put(table, 45, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(5, true, false), Is.EqualTo(AutoSaleStep.Waiting), "changed mid-window");
            Assert.That(w.Step(5, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(5, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(5, true, false), Is.EqualTo(AutoSaleStep.Changed));
            Assert.That(w.Apply(table, 5), Is.EqualTo(0), "gear the load brought is not marked");
            Assert.That(store.GetMarkBySlot(45), Is.EqualTo(EquipmentMark.None));

            // More changed slots than a battle or a shop can bring: the whole table was replaced.
            w.Reset();
            Assert.That(w.Step(6, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(6, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(6, true, false), Is.EqualTo(AutoSaleStep.Waiting));
            Assert.That(w.Step(6, true, false), Is.EqualTo(AutoSaleStep.Changed));
            Assert.That(w.Apply(table, 6), Is.EqualTo(0));
            var loaded = new byte[AutoSaleWatch.TableBytes];
            for (int i = 0; i < 30; i++) Put(loaded, i, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(w.Step(7, true, false), Is.EqualTo(AutoSaleStep.Changed));
            Assert.That(w.Apply(loaded, 7), Is.EqualTo(0), "a whole inventory at once is not 30 arrivals");
            Assert.That(w.Resynced, Is.EqualTo(1));
            Assert.That(store.Count, Is.EqualTo(1), "still only the player's own mark");
        }

        [Test]
        public void TheWatchAllocatesNothingAndOnlyComparesWhileTheTableStandsStill()
        {
            var store = Store();                 // no save key: nothing is written, so only the mark itself could allocate
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            var w = new AutoSaleWatch(store);
            var table = SwordRecordTable();
            Settle(w, table);
            for (int i = 0; i < 64; i++) { w.Step(1, true, false); w.Apply(table, 1); }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++)
            {
                w.Step(1, true, false);
                if ((i & 15) == 0) w.Apply(table, 1);
            }
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero, "an unchanged table costs no allocation");

            // And marking an arrival allocates no table, list or record beyond the mark's own.
            Put(table, 40, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            before = GC.GetAllocatedBytesForCurrentThread();
            w.Step(2, true, false);
            int marked = w.Apply(table, 2);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(marked, Is.EqualTo(1));
            Assert.That(bytes, Is.Zero, "an arrival marks with no allocation of its own");

            // Nor does a look in an exchange: its reference table is one buffer, taken once.
            Put(table, 9, 0x50);
            Settle(w, table);
            before = GC.GetAllocatedBytesForCurrentThread();
            Put(table, 9, 0x21, slots: 2, abilities: new ushort[] { 0x8002 });
            w.Step(3, true, false);
            Assert.That(w.Apply(table, 3, exchange: true), Is.EqualTo(0), "the same weapon with another ability is not the remembered piece");
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero, "a look in an exchange allocates nothing");
        }

        [Test]
        public void TheResultsListShowsTheSaleGlyphForWonGearTheListWillMark()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            var records = new byte[WonGearCard.RecordBytes * 3];
            Won(records, 0, 0x7000, 0x21, 0, false, 2, 0x8001);     // won, not yet in the inventory
            Won(records, 1, 0x7001, 0x30, 0, false, 0);             // won, nothing like it is remembered
            Won(records, 2, 0x5003, 0x21, 0, false, 2, 0x8001);     // owned and marked by the player

            Assert.That(BattleEndView.WonGearMark(store, true, records, 3, 0x7000), Is.EqualTo(EquipmentMark.ForSale),
                "a won row the list will mark shows the glyph on the first frame");
            Assert.That(BattleEndView.WonGearMark(store, true, records, 3, 0x7001), Is.EqualTo(EquipmentMark.None));
            Assert.That(BattleEndView.WonGearMark(store, true, records, 3, 0x5003), Is.EqualTo(EquipmentMark.ForSale),
                "an owned piece shows its own mark");
            Assert.That(BattleEndView.WonGearMark(store, false, records, 3, 0x7000), Is.EqualTo(EquipmentMark.None),
                "the setting off: nothing is promised");
            Assert.That(BattleEndView.WonGearMark(store, true, records, 3, 0x7200), Is.EqualTo(EquipmentMark.None), "no such row");

            // An owned piece of a remembered kind that the player left unmarked shows no glyph: the watch marks gear
            // as it arrives, never a piece the player already had.
            Won(records, 2, 0x5003, 0x21, 0, false, 2, 0x8002);
            Assert.That(BattleEndView.WonGearMark(store, true, records, 3, 0x5003), Is.EqualTo(EquipmentMark.None),
                "owned and unmarked");

            // The won record and the equipment table name the same piece the same way.
            var r = WonGearCard.Read(records, 0);
            var table = new byte[AutoSaleWatch.TableBytes];
            Put(table, 40, 0x21, slots: 2, abilities: new ushort[] { 0x8001 });
            Assert.That(GearIdentity.FingerprintOfWonGear(in r), Is.EqualTo(Piece(table, 40)));
        }

        /// <summary>A 24-byte results record (<see cref="WonGearCard"/>).</summary>
        private static void Won(byte[] into, int index, ushort id, ushort name, byte character, bool armor, byte slots, params ushort[] abilities)
        {
            int o = index * WonGearCard.RecordBytes;
            into[o] = (byte)id;
            into[o + 1] = (byte)(id >> 8);
            into[o + 2] = (byte)name;
            into[o + 3] = (byte)(name >> 8);
            into[o + 4] = character;
            into[o + 5] = armor ? (byte)1 : (byte)0;
            into[o + 9] = slots;
            for (int k = 0; k < abilities.Length && k < 4; k++)
            {
                into[o + 10 + 2 * k] = (byte)abilities[k];
                into[o + 11 + 2 * k] = (byte)(abilities[k] >> 8);
            }
        }
    }
}
