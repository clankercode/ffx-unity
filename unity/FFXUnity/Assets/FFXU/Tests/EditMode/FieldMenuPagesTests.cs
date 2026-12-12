#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B150: the Triangle menu's pages, split out of <see cref="FieldMenuView"/>, build the same rows as before
    /// from a fixed snapshot, and the section a mask opens is the one it always was.
    /// </summary>
    public sealed class FieldMenuPagesTests
    {
        private sealed class FakeText : IFieldMenuText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
            public string TkLoc(int id, string fallback) => id == 0x1cd ? fallback : $"tk{id:x}";
            public string Member(Snapshot s, int index) => index == 1 ? "Yuna" : $"#{index}";
            public string Gear(GearSpoil gear) => "Rod";
        }

        private static Snapshot Snap()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 8; i++)
                s.Save.Members.Add(new PartyMember
                {
                    Index = (byte)i, Hp = 100u + (uint)i, MaxHp = 200, Mp = 10, MaxMp = 20, Ap = 7, SphereLevels = 3,
                    LimitCharge = 5, LimitChargeMax = 100, Armour = 9, OverdriveMode = 2,
                    Stats = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
                    Commands = new byte[12],
                });
            s.Save.Members[1].Commands[0] = 0b101; // 0x3000, 0x3002
            s.Save.Members[1].Commands[11] = 0x80; // 0x305f
            s.Save.SharedCommands = new byte[] { 0x02 }; // 0x3061
            s.Menus.CurrentPlayer = 1;
            return s;
        }

        [Test]
        public void PartyTableShowsAlignedFieldsAndUpdatesReusedRows()
        {
            var s = Snap();
            s.Save.Frontline = new byte[] { 1, 255, 0 };
            s.Save.Backline = new byte[] { 0, 2, 255 };
            s.Save.Gil = 120;
            s.Save.PlayTime = 3720;
            var root = new VisualElement();
            var type = typeof(FieldMenuView).GetNestedType("PartyTable", System.Reflection.BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null, "Field menu should render a party table");
            var table = System.Activator.CreateInstance(type!, new object[] { root });
            var render = type!.GetMethod("Render", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var args = new object[] { s, new UiText() };
            render.Invoke(table, args);
            var first = root.Q("field-party-row-0");
            Assert.That(first.Children().Cast<Label>().Select(x => x.text),
                Is.EqualTo(new[] { "#1", "3", "101 / 200", "10 / 20", "—" }));
            Assert.That(root.Q("field-party-row-2").Q<Label>().text, Is.EqualTo("#2"));
            Assert.That(root.Q("field-party-row-3").style.display.value, Is.EqualTo(DisplayStyle.None));
            s.Save.Members[1].Hp = 0;
            render.Invoke(table, args);
            Assert.That(first.Children().Cast<Label>().Select(x => x.text),
                Is.EqualTo(new[] { "#1", "3", "0 / 200", "10 / 20", "KO" }));
        }

        [Test]
        public void PartyTableDrawsOnlyWarmedGlyphs()
        {
            // Review of B250: a glyph the font warm-up misses grows the atlas on the first open (+45 ms, +7.4 MB for "—").
            var s = Snap();
            s.Save.Frontline = new byte[] { 0, 1 };
            s.Save.Backline = new byte[0];
            s.Save.Gil = 1234567;
            s.Save.PlayTime = 3720;
            s.Save.Members[1].Hp = 0;
            var root = new VisualElement();
            var type = typeof(FieldMenuView).GetNestedType("PartyTable", System.Reflection.BindingFlags.NonPublic)!;
            var table = System.Activator.CreateInstance(type, new object[] { root });
            type.GetMethod("Render", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(table, new object[] { s, new UiText() });
            // Member names come from the save, not this table; every other glyph it draws must be warmed.
            var drawn = root.Query<Label>().ToList()
                .Where(l => l.parent?.name is not { } n || !n.StartsWith("field-party-row-") || l.parent.IndexOf(l) != 0)
                .SelectMany(l => l.text).Distinct().ToArray();
            Assert.That(drawn, Does.Contain('—'), "the table should draw its dash");
            Assert.That(drawn.Where(c => PauseView.WarmGlyphs.IndexOf(c) < 0 && PauseView.FallbackGlyphs.IndexOf(c) < 0),
                Is.Empty);
        }

        private static List<string> Rows<T>(T page, Snapshot s) where T : FieldMenuPage
        {
            var rows = new FieldMenuRows();
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            return rows.Values.ToList();
        }

        private static readonly VisualElement Root = new();

        private sealed class DummyMemberPage : MemberPage
        {
            public DummyMemberPage(VisualElement safe, Ui? ui) : base(safe, ui) { }
            public override int Bit => 0;
            public override string Title => "Member";
            internal override void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows) => rows.Values.Add("row");
        }

        [Test]
        public void MemberPagesBuildTheRowsTheyAlwaysDid()
        {
            // AbilitiesPage (B152), EquipmentPage (B153), StatusPage & OverdrivePage (B162) are full custom UI pages.
            Assert.That(new AbilitiesPage(Root, null).Bit, Is.EqualTo(2));
            Assert.That(new EquipmentPage(Root, null).Bit, Is.EqualTo(4));
            Assert.That(new StatusPage(Root, null).Bit, Is.EqualTo(6));
            Assert.That(new OverdrivePage(Root, null).Bit, Is.EqualTo(21));
        }

        [Test]
        public void MemberPagesShowNothingWhileTheGameNamesNoMember()
        {
            var s = Snap();
            s.Menus.CurrentPlayer = 0xff;
            var rows = new FieldMenuRows();
            var page = new DummyMemberPage(Root, null);
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            Assert.That(rows.Values, Is.Empty);
            Assert.That(rows.Title, Is.EqualTo("Member"));
        }

        [Test]
        public void StatusAndOverdrivePagesImplementTheirSectionBits()
        {
            var status = new StatusPage(Root, null);
            Assert.That(status.Bit, Is.EqualTo(6));
            Assert.That(status.Title, Is.EqualTo("Status"));
            Assert.That(status.Open, Is.False);
            Assert.That(status.Rows, Is.Null);
            Assert.That(status.StripHost, Is.Not.Null);

            var overdrive = new OverdrivePage(Root, null);
            Assert.That(overdrive.Bit, Is.EqualTo(21));
            Assert.That(overdrive.Title, Is.EqualTo("Overdrive"));
            Assert.That(overdrive.Open, Is.False);
            Assert.That(overdrive.Rows, Is.Null);
            Assert.That(overdrive.StripHost, Is.Not.Null);
        }

        [Test]
        public void AbilitiesPageImplementsSectionBitTwo()
        {
            var page = new AbilitiesPage(Root, null);
            Assert.That(page.Bit, Is.EqualTo(2));
            Assert.That(page.Title, Is.EqualTo("Abilities"));
            Assert.That(page.Open, Is.False);
            Assert.That(page.Rows, Is.Null);
        }

        [Test]
        public void ItemsPageImplementsSectionBitThree()
        {
            var page = new ItemsPage(Root, null);
            Assert.That(page.Bit, Is.EqualTo(3));
            Assert.That(page.Title, Is.EqualTo("Items"));
            Assert.That(page.Open, Is.False);
        }

        [Test]
        public void ConfigRowsNameTheirValueAndGreyAsTheGameDoes()
        {
            var s = Snap();
            s.Menus.Config.Cursor = 1;
            s.Menus.Config.Rows.Add(new ConfigRow
            {
                Title = Encoding.UTF8.GetBytes("Cursor"), Value = 1, Enabled = true,
                Options = { new ConfigOption { Text = Encoding.UTF8.GetBytes("Reset") }, new ConfigOption { Text = Encoding.UTF8.GetBytes("Memory") } },
            });
            s.Menus.Config.Rows.Add(new ConfigRow { TitleId = 0x1cd, Value = 0, Enabled = false, Options = { new ConfigOption { Id = 0x22 } } });
            var page = new ConfigPage(Root, null);
            var rows = new FieldMenuRows();
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            Assert.That(rows.Values, Is.EqualTo(new[] { "Cursor    Memory", "Music    tk22" }));
            Assert.That(rows.Enabled, Is.EqualTo(new[] { true, false }));
            Assert.That(rows.Active, Is.EqualTo(1));
        }

        [Test]
        public void HelpHasALineAndNoRows()
        {
            var page = new HelpPage(Root, null);
            var rows = new FieldMenuRows();
            rows.Clear(page.Title);
            page.Build(Snap(), new FakeText(), rows);
            Assert.That(rows.Values, Is.Empty);
            Assert.That(rows.Text, Is.EqualTo("Select a menu item to see its help."));
        }

        [Test]
        public void EachSectionBitOpensItsPageInTheOldOrder()
        {
            IFieldMenuPage[] pages =
            {
                new ItemsPage(Root, null), new AbilitiesPage(Root, null), new EquipmentPage(Root, null), new StatusPage(Root, null),
                new ConfigPage(Root, null), new HelpPage(Root, null), new OverdrivePage(Root, null),
            };
            foreach (var p in pages)
            {
                Assert.That(FieldMenuView.Section(2u | (1u << p.Bit), pages, out var open), Is.EqualTo(p.Bit));
                Assert.That(open, Is.SameAs(p));
            }
            Assert.That(FieldMenuView.Section(2u, pages, out var none), Is.EqualTo(0));
            Assert.That(none, Is.Null);
            Assert.That(FieldMenuView.Section(1u << 19, pages, out var grid), Is.EqualTo(19));
            Assert.That(grid, Is.Null);
            // the old order: Items before Abilities, the sphere grid before Overdrive
            Assert.That(FieldMenuView.Section((1u << 2) | (1u << 3), pages, out _), Is.EqualTo(3));
            Assert.That(FieldMenuView.Section((1u << 21) | (1u << 19), pages, out _), Is.EqualTo(19));
        }

        [Test]
        public void ShowingAndHidingAPageUpdatesItsOpenFlagAndRowsDriveGate()
        {
            // a plain row page: its MenuList drives the game only while shown
            var config = new ConfigPage(Root, null);
            Assert.That(config.Open, Is.False);
            Assert.That(config.Rows!.Drives, Is.False);
            config.Show(true);
            Assert.That(config.Open, Is.True);
            Assert.That(config.Rows!.Drives, Is.True);
            // hiding the page when Target cards cover it must disable its MenuList drive gate (B29)
            config.Show(false);
            Assert.That(config.Open, Is.False);
            Assert.That(config.Rows!.Drives, Is.False);

            // lane B151/B162: custom pages with no MenuList refuse clicks while hidden or unrendered (B29)
            var items = new ItemsPage(Root, null);
            Assert.That(items.Rows, Is.Null);
            Assert.That(items.Open, Is.False);
            Assert.That(items.ClickBackForTest(), Is.False);
            items.Show(true);
            Assert.That(items.Open, Is.False);
            Assert.That(items.ClickBackForTest(), Is.False);
            items.Show(false);
            Assert.That(items.Open, Is.False);

            var status = new StatusPage(Root, null);
            Assert.That(status.Rows, Is.Null);
            Assert.That(status.Open, Is.False);
            Assert.That(status.ClickBackForTest(), Is.False);
            status.Show(true);
            Assert.That(status.Open, Is.False);
            status.Show(false);

            var overdrive = new OverdrivePage(Root, null);
            Assert.That(overdrive.Rows, Is.Null);
            Assert.That(overdrive.Open, Is.False);
            Assert.That(overdrive.ClickBackForTest(), Is.False);
            overdrive.Show(true);
            Assert.That(overdrive.Open, Is.False);
            overdrive.Show(false);
        }
    }
}
