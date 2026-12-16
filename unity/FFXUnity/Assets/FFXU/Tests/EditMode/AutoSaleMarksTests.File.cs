// FFXU (lane B449 review, auto-sale-marks): the marks file: the step up from version 1, a file that does not load or
// comes from a newer FFXU, and that marks and the remembered list belong to one save each.
#nullable enable
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class AutoSaleMarksTests
    {
        [Test]
        public void AMarksFileFromBeforeTheListRemembersTheGearItHeldForSale()
        {
            var store = Store();
            string path = store.FilePathForKey("dev-8");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{\"version\":1,\"saveKey\":\"dev-8\",\"entries\":[{\"slot\":3,\"mark\":1,"
                + "\"nameId\":33,\"owner\":0,\"armor\":false,\"slots\":2,\"a0\":32769,\"a1\":65535,\"a2\":65535,\"a3\":65535}]}");
            store.SetSaveIdentity("dev-8");
            Assert.That(store.Count, Is.EqualTo(1), "the marks are there");
            Assert.That(store.GetMarkBySlot(3), Is.EqualTo(EquipmentMark.ForSale));
            // The player marked this piece for sale before the list existed, which is what puts a kind on it: a
            // player who upgrades with gear marked for sale must not have to mark it again to be remembered.
            Assert.That(store.RememberedCount, Is.EqualTo(1), "a version 1 file's for-sale marks are its remembered list");
            Assert.That(store.IsRemembered(Sword), Is.True);
            Assert.That(store.IsRemembered(Plain), Is.False);
            Assert.That(File.ReadAllText(path), Does.Contain("\"version\": 2"), "and the file is brought up to date at once");

            // A kind taken off the list while its piece stays marked (a mod's forget) does not come back with the
            // next load: only a version 1 file is seeded.
            store.SetMark(At(5, Plain), EquipmentMark.Favourite);
            string json = File.ReadAllText(path);
            Assert.That(json, Does.Contain("\"version\": 2"));
            Assert.That(json, Does.Contain("\"remembered\""));
            Assert.That(store.Forget(Sword), Is.True);
            var again = Store();
            again.SetSaveIdentity("dev-8");
            Assert.That(again.GetMarkBySlot(3), Is.EqualTo(EquipmentMark.ForSale), "the mark stays");
            Assert.That(again.RememberedCount, Is.Zero, "a version 2 file keeps the list it was written with: nothing is added back");
        }

        [Test]
        public void ACorruptOrNewerMarksFileNeverStopsTheStore()
        {
            var store = Store();
            string path = store.FilePathForKey("dev-8");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Empty, not JSON, not an object, a field of the wrong shape, and a version from a newer FFXU whose
            // entry does not load, whose remembered list has a null and an empty kind, and which has a field of its own.
            string[] bad =
            {
                "", "not json", "[1,2,3]", "{\"version\":2,\"entries\":\"no\"}",
                "{\"version\":99,\"saveKey\":\"dev-8\",\"entries\":[{\"slot\":900,\"mark\":7,\"nameId\":-5}],"
                    + "\"remembered\":[null,{\"nameId\":0},{\"nameId\":4,\"owner\":999,\"slots\":77,\"a0\":-3}],\"future\":[1]}",
                "{\"version\":99,\"entries\":[null,{\"slot\":2,\"mark\":1,\"nameId\":33,\"owner\":0,\"slots\":2,\"a0\":32769}],}",
            };
            for (int i = 0; i < bad.Length; i++)
            {
                File.WriteAllText(path, bad[i]);
                store.SetSaveIdentity("dev-8", forceReload: true);
                Assert.That(store.Count, Is.Zero, "no mark of a file that does not load: " + bad[i]);
                Assert.That(store.RememberedCount, Is.LessThanOrEqualTo(1), "a kind that loads is kept, bad ones are not: " + bad[i]);
                int kept = store.RememberedCount;
                // The store still works, and its next write replaces what it could not read.
                store.SetMark(At(40, Sword), EquipmentMark.ForSale);
                Assert.That(store.GetMarkBySlot(40), Is.EqualTo(EquipmentMark.ForSale));
                var fresh = Store();
                fresh.SetSaveIdentity("dev-8");
                Assert.That(fresh.GetMarkBySlot(40), Is.EqualTo(EquipmentMark.ForSale), "case " + i + " written over: " + bad[i]);
                Assert.That(fresh.RememberedCount, Is.EqualTo(kept + 1), "case " + i + ": what loaded, and the kind the mark put on the list");
            }
        }

        [Test]
        public void AMarksAndTheListAreEachSavesOwn()
        {
            var store = Store();
            store.SetSaveIdentity("dev-7");
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);

            // Another save: neither the marks nor the list of the first.
            store.SetSaveIdentity("dev-8");
            Assert.That(store.Count, Is.Zero);
            Assert.That(store.RememberedCount, Is.Zero);
            Assert.That(store.IsRemembered(Sword), Is.False, "a kind remembered in save 7 is not remembered in save 8");

            // A mod puts a kind on save 8's list: save 7's list does not change.
            Assert.That(store.Remember(Plain), Is.True);
            store.SetSaveIdentity("dev-7");
            Assert.That(store.RememberedCount, Is.EqualTo(1));
            Assert.That(store.IsRemembered(Sword), Is.True);
            Assert.That(store.IsRemembered(Plain), Is.False, "a kind remembered in save 8 is not remembered in save 7");
            Assert.That(store.GetMarkBySlot(3), Is.EqualTo(EquipmentMark.ForSale));
            store.SetSaveIdentity("dev-8");
            Assert.That(store.RememberedCount, Is.EqualTo(1));
            Assert.That(store.IsRemembered(Plain), Is.True);
            Assert.That(store.IsRemembered(Sword), Is.False);

            // Back to the title (no save): a mark or a kind set now belongs to no save and is written nowhere.
            string folder = Path.Combine(_dir, EquipmentMarksStore.SubfolderName);
            int files = Directory.GetFiles(folder).Length;
            store.ClearMemory();
            store.SetMark(At(3, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True, "in memory, until a save is loaded");
            Assert.That(Directory.GetFiles(folder).Length, Is.EqualTo(files), "no file is written without a save");
            store.SetSaveIdentity("dev-8");
            Assert.That(store.Count, Is.Zero, "the title's marks do not reach the save loaded next");
            Assert.That(store.IsRemembered(Sword), Is.False);
            Assert.That(store.IsRemembered(Plain), Is.True, "save 8's own list is back");
        }
    }
}
