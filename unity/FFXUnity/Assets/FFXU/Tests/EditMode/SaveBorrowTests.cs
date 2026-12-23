#nullable enable
using System.Collections.Generic;
using FFXU.Interop;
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
    }
}
