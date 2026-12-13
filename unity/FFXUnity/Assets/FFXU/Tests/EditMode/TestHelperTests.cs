// FFXU (lane B44, debug-launcher): the test helper's tabs and the Cloisters tab's rules.
using System.Collections.Generic;
using System.Linq;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class TestHelperTests
    {
        private GameObject _host;

        private sealed class FakeTab : TestHelperTab
        {
            public int Chosen;
            private readonly string _title;
            public FakeTab(string title) { _title = title; }
            public override string Title => _title;
            public override void Rows(List<TestRow> rows)
            {
                rows.Add(TestRow.Heading("Heading"));
                rows.Add(TestRow.Button("First", () => Chosen = 1));
                rows.Add(TestRow.Button("Greyed", () => Chosen = 99, greyed: true));
                rows.Add(TestRow.Button("Second", () => Chosen = 2, value: "v"));
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null) Object.DestroyImmediate(_host);
            TestHelperTabs.Remove("Fake A");
            TestHelperTabs.Remove("Fake B");
        }

        private TestHelper Built()
        {
            _host = new GameObject("helper test");
            var helper = _host.AddComponent<TestHelper>(); // Awake does not run in EditMode
            Assert.That(helper.Build(new VisualElement()), Is.True);
            return helper;
        }

        [Test]
        public void TabsAreAddedWithOneCallAndReplacedByTitle()
        {
            int before = TestHelperTabs.Tabs.Count, version = TestHelperTabs.Version;
            TestHelperTabs.Add(new FakeTab("Fake A"));
            TestHelperTabs.Add(new FakeTab("Fake B"));
            Assert.That(TestHelperTabs.Tabs.Count, Is.EqualTo(before + 2));
            Assert.That(TestHelperTabs.Version, Is.GreaterThan(version));
            var again = new FakeTab("Fake A");
            TestHelperTabs.Add(again);
            Assert.That(TestHelperTabs.Tabs.Count, Is.EqualTo(before + 2), "same title: replaced");
            Assert.That(TestHelperTabs.Tabs.Contains(again), Is.True);
        }

        [Test]
        public void RowsChooseSkipHeadingsAndGreyedRowsDoNothing()
        {
            var tab = new FakeTab("Fake A");
            TestHelperTabs.Add(tab);
            var helper = Built();
            helper.OpenForTest();
            Assert.That(helper.SelectTab("Fake A"), Is.True);
            Assert.That(helper.CurrentRows.Count, Is.EqualTo(4));
            Assert.That(helper.Cursor, Is.EqualTo(1), "the cursor starts on the first row that isn't a heading");
            helper.ChooseRow(2);
            Assert.That(tab.Chosen, Is.EqualTo(0), "a greyed row does nothing");
            helper.ChooseRow(0);
            Assert.That(tab.Chosen, Is.EqualTo(0), "a heading does nothing");
            Assert.That(helper.ChooseRow("Second"), Is.True);
            Assert.That(tab.Chosen, Is.EqualTo(2));
            Assert.That(helper.SelectTab("No such tab"), Is.False);
        }

        [Test]
        public void TheXClosesTheHelper()
        {
            var helper = Built();
            helper.OpenForTest();
            Assert.That(helper.IsOpen, Is.True);
            Assert.That(helper.CloseButton.ClassListContains("ops-close"), Is.True, "the operations menu's X");
            var invoke = typeof(Clickable).GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public, null, new[] { typeof(EventBase) }, null);
            using (var click = ClickEvent.GetPooled())
            {
                click.target = helper.CloseButton;
                invoke.Invoke(helper.CloseButton.clickable, new object[] { click });
            }
            Assert.That(helper.IsOpen, Is.False);
        }

        [Test]
        public void TheSixCloistersMatchTheSkipsTable()
        {
            var names = new[] { "Besaid", "Kilika", "Djose", "Macalania", "Bevelle", "Zanarkand" };
            var rooms = new ushort[] { 122, 108, 214, 239, 306, 320 };
            var done = new ushort[] { 164, 344, 998, 1557, 2145, 2775 };
            var skipStory = new ushort[] { 164, 0, 998, 0, 0, 2775 };
            var exits = new ushort[] { 103, 45, 90, 106, 226, 318 };
            var from = new ushort[] { 0, 0, 0, 1542, 0, 0 };
            Assert.That(CloisterSite.All.Length, Is.EqualTo(6));
            for (int i = 0; i < 6; i++)
            {
                var site = CloisterSite.All[i];
                Assert.That(site.Name, Is.EqualTo(names[i]));
                Assert.That(site.Room, Is.EqualTo(rooms[i]), site.Name);
                Assert.That(site.DoneStory, Is.EqualTo(done[i]), site.Name + " (native TRIALS done_story)");
                Assert.That(site.SkipStory, Is.EqualTo(skipStory[i]), site.Name + " (native step done_story)");
                Assert.That(site.ExitRoom, Is.EqualTo(exits[i]), site.Name + " (post-trial room)");
                Assert.That(site.UnsolvedFrom, Is.EqualTo(from[i]), site.Name + " (native TRIALS unsolved_from)");
                Assert.That(site.Bit, Is.EqualTo((byte)(1 << i)), site.Name + " (Baaj's Anima bit order)");
                Assert.That(CloisterSite.ForRoom(site.Room), Is.SameAs(site));
                Assert.That(CloisterSite.Find(site.Name.ToUpperInvariant()), Is.SameAs(site));
            }
            Assert.That(CloisterSite.Find("Besaid").DevSave, Is.EqualTo(0), "no developer save reaches Besaid's cloister");
            for (int i = 1; i < 6; i++) Assert.That(CloisterSite.All[i].DevSave, Is.GreaterThan(0), CloisterSite.All[i].Name);
        }

        [Test]
        public void TheStateColumnReadsTheStoryAndTheAnimaBit()
        {
            var djose = CloisterSite.Find("Djose");
            Assert.That(djose.State(995, 0x03), Is.EqualTo("not done · sphere left"));
            Assert.That(djose.State(998, 0x03), Is.EqualTo("done · sphere left"));
            Assert.That(djose.State(998, 0x07), Is.EqualTo("done · sphere taken"));
            Assert.That(djose.SphereTaken(0x04), Is.True);
            Assert.That(djose.SphereTaken(0x3b), Is.False);
            Assert.That(djose.Finished(997), Is.False);
        }

        [Test]
        public void MacalaniaIsUnsolvedOnlyOnTheWayOut()
        {
            // B268/B301: the way in (1530, before Seymour) passes the cloister solved; after Shiva (1545) and after
            // w35 e4 shatters the bridge (1550), the trial is unsolved until Great Hall's escape writes 1557.
            var mac = CloisterSite.Find("Macalania");
            Assert.That(mac.Unsolved(1530), Is.False, "way in");
            Assert.That(mac.Unsolved(1540), Is.False, "after Seymour before Shiva");
            Assert.That(mac.Unsolved(1541), Is.False);
            Assert.That(mac.Unsolved(1542), Is.True);
            Assert.That(mac.Unsolved(1545), Is.True, "way out after Shiva");
            Assert.That(mac.Unsolved(1550), Is.True, "after bridge shatter (active trial)");
            Assert.That(mac.Unsolved(1556), Is.True);
            Assert.That(mac.Unsolved(1557), Is.False, "done after Great Hall escape");
            Assert.That(mac.State(1530, 0x07), Is.EqualTo("not yet open · sphere left"));
            Assert.That(mac.State(1545, 0x07), Is.EqualTo("not done · sphere left"));
            Assert.That(mac.State(1550, 0x07), Is.EqualTo("not done · sphere left"));
            Assert.That(mac.State(1557, 0x07), Is.EqualTo("done · sphere left"));
            foreach (var site in CloisterSite.All)
                Assert.That(site.Unsolved(site.DoneStory - 1), Is.True, site.Name);
        }

        [Test]
        public void TheHelperIsInTheLauncher()
        {
            // the helper and its Cloisters tab register when the helper wakes in a game; here, the tab's own rows
            var tab = new CloisterTab();
            var rows = new List<TestRow>();
            tab.Rows(rows);
            Assert.That(rows.Exists(r => r.Text == "Warp to it"), Is.True);
            Assert.That(rows.Exists(r => r.Text == "Warp + skip (no Destruction Sphere)"), Is.True);
            Assert.That(rows.Exists(r => r.Text == "Warp + skip (with Destruction Sphere)"), Is.True);
            int cloisters = rows.FindAll(r => !r.Header && (r.Text.StartsWith("● ") || r.Text.StartsWith("○ "))).Count;
            Assert.That(cloisters, Is.EqualTo(6));
        }
    }
}
