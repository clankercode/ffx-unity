#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B601 (mp-save-borrow): the argument checks and the state type, without the native library.</summary>
    public sealed class SaveBorrowTests
    {
        private static KeyValuePair<int, int> Item(int id, int count) => new KeyValuePair<int, int>(id, count);

        [Test]
        public void OnlyAWholeBlockIsBorrowed()
        {
            Assert.AreEqual(0x68C0, SaveBorrow.BlockSize);
            Assert.IsNull(SaveBorrow.CheckBlock(new byte[0x68C0]));
            StringAssert.Contains("no block", SaveBorrow.CheckBlock(null));
            foreach (int size in new[] { 0, 0x68BF, 0x68C1, 0x6900 })
                StringAssert.Contains(size.ToString(), SaveBorrow.CheckBlock(new byte[size]));
        }

        [Test]
        public void SpoilsAreCapped()
        {
            var most = new SaveSpoils { Gil = SaveBorrow.MaxGil };
            for (int id = SaveBorrow.FirstItem; id <= SaveBorrow.LastItem; id++) most.Items.Add(Item(id, 99));
            for (int i = 0; i < most.Ap.Length; i++) most.Ap[i] = SaveBorrow.MaxAp;
            Assert.IsNull(SaveBorrow.CheckSpoils(most));
            Assert.IsNull(SaveBorrow.CheckSpoils(new SaveSpoils()));

            most.Items.Add(Item(0x2000, 1));
            StringAssert.Contains("112 items", SaveBorrow.CheckSpoils(most));
            StringAssert.Contains("gil", SaveBorrow.CheckSpoils(new SaveSpoils { Gil = SaveBorrow.MaxGil + 1 }));
            var ap = new SaveSpoils();
            ap.Ap[6] = SaveBorrow.MaxAp + 1;
            StringAssert.Contains("AP", SaveBorrow.CheckSpoils(ap));
            foreach (var bad in new[] { Item(0x1FFF, 1), Item(0x2070, 1), Item(-1, 1), Item(0x2000, 0), Item(0x2000, 100), Item(0x2000, -1) })
            {
                var spoils = new SaveSpoils();
                spoils.Items.Add(bad);
                Assert.IsNotNull(SaveBorrow.CheckSpoils(spoils), bad.ToString());
            }
        }

        [Test]
        public void TheStateFollowsTheEvents()
        {
            var state = new SaveBorrowState();
            Assert.IsFalse(state.Borrowed);
            Assert.IsTrue(state.Take("[{\"kind\":\"borrowed\"},{\"kind\":\"refused\",\"writer\":\"debugSave\",\"text\":\"No.\"}]"));
            Assert.IsTrue(state.Borrowed);
            Assert.AreEqual("No.", state.Refusal);
            Assert.IsNull(state.LastExit);

            Assert.IsTrue(state.Take("[{\"kind\":\"restored\",\"exit\":\"win\",\"differs\":0,\"room_changed\":false,"
                + "\"spoils\":{\"gil\":250,\"items\":[[8192,3]],\"ap\":[[0,40],[6,7]]},\"errors\":[]}]"));
            Assert.IsFalse(state.Borrowed);
            Assert.AreEqual("win", state.LastExit);
            Assert.AreEqual(250u, state.LastSpoils.Gil);
            Assert.AreEqual(Item(0x2000, 3), state.LastSpoils.Items[0]);
            Assert.AreEqual(new uint[] { 40, 0, 0, 0, 0, 0, 7 }, state.LastSpoils.Ap);
            Assert.IsEmpty(state.LastErrors);

            Assert.IsTrue(state.Take("[{\"kind\":\"borrowed\"}]"));
            Assert.IsNull(state.Refusal);
            Assert.AreEqual(0u, state.LastSpoils.Gil);
            Assert.IsTrue(state.Take("[{\"kind\":\"restored\",\"exit\":\"title\",\"spoils\":{},\"errors\":[\"x\"]}]"));
            Assert.AreEqual("title", state.LastExit);
            Assert.AreEqual(new[] { "x" }, state.LastErrors);
        }

        [Test]
        public void BrokenEventsAreRefusedWithoutAnException()
        {
            var state = new SaveBorrowState();
            foreach (string bad in new[] { "", "{}", "[1]", "[{\"kind\":\"restored\",\"spoils\":{\"gil\":-1}}]" })
                Assert.IsFalse(state.Take(bad), bad);
            Assert.IsTrue(state.Take("[{\"kind\":\"something new\"}]"));
            Assert.IsFalse(state.Borrowed);
        }

        /// <summary>A second borrow that fails gives the own block back; the native side says so.</summary>
        [Test]
        public void AFailedSecondBorrowEndsTheFirst()
        {
            var state = new SaveBorrowState();
            Assert.IsTrue(state.Take("[{\"kind\":\"borrowed\"}]"));
            Assert.IsTrue(state.Take("[{\"kind\":\"restored\",\"exit\":\"failed\",\"differs\":0,\"room_changed\":false,"
                + "\"spoils\":{\"gil\":0,\"items\":[],\"ap\":[]},\"errors\":[\"eiAbmParaGet: x\"]}]"));
            Assert.IsFalse(state.Borrowed);
            Assert.AreEqual("failed", state.LastExit);
        }

        /// <summary>A load while borrowed asks for no quick save first: the guard would refuse it, and the load with it.</summary>
        /// <summary>Lane B611: whoever waits for a borrow hears why it did not happen.</summary>
        [Test]
        public void ABorrowThatDidNotHappenSaysWhy()
        {
            var state = new SaveBorrowState();
            Assert.IsNull(state.NotBorrowed);
            Assert.IsTrue(state.Take("[{\"kind\":\"not_borrowed\",\"text\":\"a battle runs\"}]"));
            Assert.IsFalse(state.Borrowed);
            Assert.AreEqual("a battle runs", state.NotBorrowed);
            Assert.IsTrue(state.Take("[{\"kind\":\"borrowed\"}]"));
            Assert.IsTrue(state.Borrowed);
            Assert.IsNull(state.NotBorrowed);
        }

        [Test]
        public void ALoadWhileBorrowedKeepsNoProgressFirst()
        {
            Assert.IsTrue(SaveRules.KeepsProgress(true, 1, true, borrowed: false));
            Assert.IsFalse(SaveRules.KeepsProgress(true, 1, true, borrowed: true));
        }

        private static readonly GearFingerprint Sword = new GearFingerprint(0x21, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff);
        private static readonly GearFingerprint Plain = new GearFingerprint(0x30, 0, false, 0, 0xffff, 0xffff, 0xffff, 0xffff);

        private static GearIdentity At(int slot, in GearFingerprint f) => new GearIdentity((ushort)slot, f);

        /// <summary>The player's marks go by the player's own gear: the host's table must not prune, move or add any,
        /// in memory or in the file.</summary>
        [Test]
        public void TheHostsGearChangesNoMarkOfThePlayers()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-borrow-marks-" + Guid.NewGuid().ToString("N"));
            try
            {
                bool borrowed = false;
                var store = new EquipmentMarksStore(dir) { Borrowed = () => borrowed };
                store.SetSaveIdentity("dev-7");
                store.SetMark(At(3, Sword), EquipmentMark.ForSale);
                store.SetMark(At(4, Plain), EquipmentMark.Favourite);
                string path = store.FilePathForKey("dev-7");
                byte[] file = File.ReadAllBytes(path);
                int version = store.Version;

                void Unchanged(string what)
                {
                    Assert.AreEqual(version, store.Version, what);
                    Assert.AreEqual(2, store.Count, what);
                    Assert.AreEqual(EquipmentMark.ForSale, store.GetMark(At(3, Sword)), what);
                    Assert.AreEqual(EquipmentMark.Favourite, store.GetMark(At(4, Plain)), what);
                    Assert.AreEqual(file, File.ReadAllBytes(path), what);
                }

                // The host holds neither piece at its place: one is elsewhere, one is gone.
                var hosts = new List<GearIdentity> { At(9, Sword), At(10, new GearFingerprint(0x55, 1, true, 1, 0x8002, 0xffff, 0xffff, 0xffff)) };
                var won = new byte[WonGearCard.RecordBytes];
                won[0] = 0x55;
                borrowed = true;
                Assert.IsFalse(store.Reconcile(hosts, fullInventory: true));
                Unchanged("reconciled");
                store.ReconcileHeldGear(won, 1);
                Unchanged("the results' held gear");
                Assert.AreEqual(EquipmentMark.None, store.SetMark(At(9, Sword), EquipmentMark.ForSale, EquipmentMarkReason.Auto));
                Assert.AreEqual(EquipmentMark.ForSale, store.CycleMark(At(3, Sword)), "the mark it has");
                Assert.IsFalse(store.RemoveExact(At(3, Sword)));
                Assert.IsFalse(store.Remember(Plain));
                Assert.IsFalse(store.Forget(Sword));
                store.ClearAll();
                Unchanged("set, sold, remembered, cleared");

                // The views may show the host's gear until the game has run on after the restore, however many frames that is.
                uint update = 500;
                Assert.IsTrue(store.StepHold(update));
                borrowed = false;
                for (int i = 0; i < 100; i++) Assert.IsTrue(store.StepHold(update), "frames of the same update");
                for (int i = 1; i < EquipmentMarksStore.HoldUpdates; i++)
                    Assert.IsTrue(store.StepHold(++update), $"update {i} after the restore");
                Assert.IsFalse(store.Reconcile(hosts, fullInventory: true));
                Unchanged("just after the restore");
                Assert.IsFalse(store.StepHold(++update));
                Assert.IsTrue(store.Reconcile(hosts, fullInventory: true), "the player's own gear again");
                Assert.AreEqual(1, store.Count);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        /// <summary>Neither the borrow nor the restore is gear arriving: the watch starts again from the player's own table.</summary>
        [Test]
        public void TheAutoSaleWatchForgetsTheTableOverABorrow()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-borrow-watch-" + Guid.NewGuid().ToString("N"));
            try
            {
                bool borrowed = false;
                var store = new EquipmentMarksStore(dir) { Borrowed = () => borrowed };
                store.SetSaveIdentity("dev-7");
                store.Remember(Sword);
                var watch = new AutoSaleWatch(store, settleTicks: 1);
                var own = new byte[AutoSaleWatch.TableBytes];
                var host = new byte[AutoSaleWatch.TableBytes];
                int o = 5 * AutoSaleWatch.RecordBytes;
                host[o] = 0x21; host[o + 2] = 1; host[o + 6] = AutoSaleWatch.WornByNone; host[o + 0xb] = 2;
                host[o + 0xe] = 0x01; host[o + 0xf] = 0x80;
                for (int i = 0; i < 6; i++) host[o + 0x10 + i] = 0xff;
                Assert.IsTrue(store.IsRemembered(GearFingerprint.FromTableRecord(new ReadOnlySpan<byte>(host, o, AutoSaleWatch.RecordBytes))));

                void Settle(ulong stamp, byte[] table)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        if (watch.Step(stamp, true, false) != AutoSaleStep.Changed) continue;
                        Assert.AreEqual(0, watch.Apply(table, stamp), "a baseline");
                        return;
                    }
                    Assert.Fail("no baseline");
                }

                Settle(1, own);
                borrowed = true;
                Assert.AreEqual(0, watch.Apply(host, 2), "a table read as the borrow came");
                Assert.AreEqual(AutoSaleStep.Off, watch.Step(2, true, false));
                Assert.AreEqual(AutoSaleState.Off, watch.State);
                borrowed = false;
                uint update = 500;
                while (store.StepHold(++update)) Assert.AreEqual(AutoSaleStep.Off, watch.Step(3, true, false));
                Settle(3, own);
                Assert.AreEqual(0, store.Count);
                Assert.AreEqual(AutoSaleStep.Changed, watch.Step(4, true, false));
                Assert.AreEqual(1, watch.Apply(host, 4), "gear that arrives in the player's own game is marked again");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
