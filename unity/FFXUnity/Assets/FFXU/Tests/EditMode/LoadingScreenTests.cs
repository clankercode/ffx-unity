using System.Linq;
using FFXU.Api;
using FFXU.Runtime.Setup;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class LoadingScreenTests
    {
        private static RecentImport Row(long seq, string kind, string name, string state) =>
            new RecentImport { seq = seq, kind = kind, name = name, state = state };

        [Test]
        public void ListsSplitByStateNewestFirstWithinTheWait()
        {
            var rows = new[] {
                Row(1, "map", "/map/old/old00/", "done"),            // before this wait
                Row(2, "map", "/map/bsil/bsil02/", "running"),
                Row(3, "map2d", "/map/bsil/bsil02/", "done"),
                Row(4, "chr", "w041", "done"),
                Row(5, "chr", "c001", "asked"),
                Row(6, "chr", "m334", "failed"),
            };
            var lists = LoadingList.Split(rows, 2, 8, 8);
            Assert.That(lists.Loading.Select(r => r.seq), Is.EqualTo(new long[] { 2, 5 }), "in progress first, then the queue");
            Assert.That(lists.Loaded.Select(r => r.seq), Is.EqualTo(new long[] { 6, 4, 3 }));
            Assert.That((lists.MoreLoading, lists.MoreLoaded), Is.EqualTo((0, 0)));
        }

        [Test]
        public void TheQueueFollowsWhatIsInProgressInTheOrderItWillBeRead()
        {
            var rows = new[] {
                Row(1, "texture", "a", "done"), Row(2, "texture", "b", "running"),
                Row(3, "texture", "c", "asked"), Row(4, "texture", "d", "asked"), Row(5, "texture", "e", "asked"),
            };
            var lists = LoadingList.Split(rows, 1, 3, 8);
            Assert.That(lists.Loading.Select(r => r.name), Is.EqualTo(new[] { "b", "c", "d" }));
            Assert.That(lists.MoreLoading, Is.EqualTo(1));
        }

        [Test]
        public void HundredsOfFilesKeepTheNewestAndCountTheRest()
        {
            var rows = Enumerable.Range(1, 300).Select(i => Row(i, "chr", $"m{i:000}", i % 3 == 0 ? "running" : "done")).ToArray();
            var lists = LoadingList.Split(rows, 1, 8, 14);
            Assert.That(lists.Loading.Count, Is.EqualTo(8));
            Assert.That(lists.Loading[0].seq, Is.EqualTo(300));
            Assert.That(lists.MoreLoading, Is.EqualTo(100 - 8));
            Assert.That(lists.Loaded.Count, Is.EqualTo(14));
            Assert.That(lists.MoreLoaded, Is.EqualTo(200 - 14));
        }

        [Test]
        public void TheLoadLogListsAFileAskedAgainAnewAndAWaitStartsAtItsFirstUnfinishedFile()
        {
            var log = new LoadLog();
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "asked");
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "done");
            Assert.That(LoadingList.Since(log.Rows), Is.EqualTo(2), "all finished: the next wait starts after them");
            log.Note("texture", "PS3Data/map/bsil/bsil06/tex/b.dds", "asked");
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "asked"); // shared with the next map
            Assert.That(log.Rows.Select(r => (r.seq, r.state)), Is.EqualTo(new[] { (2L, "asked"), (3L, "asked") }));
            Assert.That(LoadingList.Since(log.Rows), Is.EqualTo(2));
            Assert.That(log.Unfinished("texture", "PS3Data/map/bsil/bsil00/tex/a.dds"), Is.True);
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "done");
            Assert.That(log.Rows[1].Path, Is.EqualTo("map/bsil/bsil00/tex/a"));
            Assert.That(log.Rows[1].KindLabel, Is.EqualTo("texture"));
        }

        [TestCase(16f / 9, "SetupSeaStill")]
        [TestCase(4f / 3, "SetupSeaStill")]
        [TestCase(16f / 10, "SetupSeaStill")]
        [TestCase(2560f / 1080, "SetupSeaStillWide")]
        [TestCase(3440f / 1440, "SetupSeaStillWide")]
        [TestCase(32f / 9, "SetupSeaStillWide")]
        public void TheWelcomePicksTheStillNearestTheWindowsAspect(float aspect, string still) =>
            Assert.That(SetupSea.StillFor(aspect), Is.EqualTo(still));

        [Test]
        public void TheStillIsCroppedToTheWindowNeverStretched()
        {
            var narrower = SetupSea.Crop(16f / 9, 4f / 3); // a 4:3 window: the middle of the width, full height
            Assert.That(narrower.height, Is.EqualTo(1).Within(1e-6));
            Assert.That(narrower.width, Is.EqualTo(0.75f).Within(1e-6));
            Assert.That(narrower.x, Is.EqualTo(0.125f).Within(1e-6));
            var wider = SetupSea.Crop(840f / 360, 32f / 9); // wider than the still: the middle band, full width
            Assert.That(wider.width, Is.EqualTo(1).Within(1e-6));
            Assert.That(wider.height * (32f / 9), Is.EqualTo(840f / 360).Within(1e-4));
            Assert.That(wider.y + wider.height / 2, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(SetupSea.Crop(16f / 9, 16f / 9), Is.EqualTo(new UnityEngine.Rect(0, 0, 1, 1)));
        }

        [TestCase("map", "/map/bsil/bsil02/", "map", "map/bsil/bsil02")]
        [TestCase("map2d", "/map/kami/kami01/", "map layers", "map/kami/kami01")]
        [TestCase("chr", "w041", "weapon", "chr/w041")]
        [TestCase("chr", "c001", "character", "chr/c001")]
        [TestCase("chr", "f002", "object", "chr/f002")]
        [TestCase("chr-motions", "c001", "motion", "chr/c001")]
        public void RowsReadAsKindAndGamePath(string kind, string name, string label, string path)
        {
            var row = Row(1, kind, name, "running");
            Assert.That((row.KindLabel, row.Path), Is.EqualTo((label, path)));
        }

        private static Actor Actor(ushort slot, string model, short parent = -1) => new Actor { Slot = slot, Model = model, Parent = parent };

        [Test]
        public void ShowcaseRemembersWeaponsAndObjectsAndPrefersANamedHeldWeapon()
        {
            var memory = new ShowcaseMemory();
            var room = new[] { Actor(0, "c001"), Actor(1, "m334"), Actor(2, "f002"), Actor(3, "w041", 0), Actor(4, "w042", 1) };
            memory.Note(room, member => member == 0 ? "Brotherhood" : "");
            Assert.That(memory.Entries.Select(e => e.Model), Is.EquivalentTo(new[] { "f002", "w041", "w042" }), "people and monsters are not kept");
            Assert.That(memory.Pick(_ => true)!.Name, Is.EqualTo("Brotherhood"), "a named weapon first");
            Assert.That(memory.Pick(model => model != "w041")!.Model, Is.EqualTo("w042"), "then a weapon the library holds");
            Assert.That(memory.Pick(model => model == "f002")!.Model, Is.EqualTo("f002"), "then an object");
            Assert.That(memory.Pick(_ => false), Is.Null, "nothing held: the list alone");
            Assert.That(ShowcaseMemory.Owner(room[4], room), Is.EqualTo(-1), "bound to a monster: no name");
        }

        [Test]
        public void ShowcaseMemoryIsBoundedAndKeepsTheLatestSeen()
        {
            var memory = new ShowcaseMemory();
            for (int i = 0; i < ShowcaseMemory.Kept + 5; i++) memory.Note(new[] { Actor(0, $"f{i:000}") }, _ => "");
            Assert.That(memory.Entries.Count, Is.EqualTo(ShowcaseMemory.Kept));
            Assert.That(memory.Entries.Any(e => e.Model == "f000"), Is.False, "the oldest seen dropped off");
            Assert.That(memory.Pick(_ => true)!.Model, Is.EqualTo($"f{ShowcaseMemory.Kept + 4:000}"), "the latest seen first");
        }
    }
}
