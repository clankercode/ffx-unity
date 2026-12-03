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
            Assert.That(lists.Loading.Select(r => r.seq), Is.EqualTo(new long[] { 5, 2 }));
            Assert.That(lists.Loaded.Select(r => r.seq), Is.EqualTo(new long[] { 6, 4, 3 }));
            Assert.That((lists.MoreLoading, lists.MoreLoaded), Is.EqualTo((0, 0)));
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
        public void ShowcasePicksAHeldWeaponThenAnObjectAndNamesTheOwnersWeapon()
        {
            var actors = new[] { Actor(0, "c001"), Actor(1, "m334"), Actor(2, "f002"), Actor(3, "w041", 0), Actor(4, "w042", 1) };
            var weapon = ShowcasePicker.Pick(actors, model => model != "w042");
            Assert.That(weapon!.Model, Is.EqualTo("w041"));
            Assert.That(ShowcasePicker.Owner(weapon, actors), Is.EqualTo(0));
            Assert.That(ShowcasePicker.Owner(actors[4], actors), Is.EqualTo(-1), "bound to a monster: no name");
            Assert.That(ShowcasePicker.Pick(actors, model => model == "f002")!.Model, Is.EqualTo("f002"));
            Assert.That(ShowcasePicker.Pick(actors, model => model == "c001" || model == "m334"), Is.Null, "people and monsters are not shown");
        }
    }
}
