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

        private static List<string> Rows<T>(T page, Snapshot s) where T : FieldMenuPage
        {
            var rows = new FieldMenuRows();
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            return rows.Values.ToList();
        }

        private static readonly VisualElement Root = new();

        [Test]
        public void MemberPagesBuildTheRowsTheyAlwaysDid()
        {
            var s = Snap();
            Assert.That(Rows(new AbilitiesPage(Root, null), s), Is.EqualTo(new[] { "k3000", "k3002", "k305f", "k3061" }));
            // EquipmentPage was promoted to a dedicated full UI page in lane B153 (covered by EquipmentPageTests).
            Assert.That(new EquipmentPage(Root, null).Bit, Is.EqualTo(4));
            Assert.That(Rows(new OverdrivePage(Root, null), s), Is.EqualTo(new[] { "Charge 5/100    Mode 2" }));
            Assert.That(Rows(new StatusPage(Root, null), s), Is.EqualTo(new[]
            {
                "HP 101/200    MP 10/20", "Strength    1", "Defence    2", "Magic    3", "Magic def.    4", "Agility    5",
                "Luck    6", "Evasion    7", "Accuracy    8", "AP 7    S.Lv 3    Overdrive 5/100",
            }));
            var rows = new FieldMenuRows();
            var status = new StatusPage(Root, null);
            rows.Clear(status.Title);
            status.Build(s, new FakeText(), rows);
            Assert.That(rows.Title, Is.EqualTo("Status / Yuna"));
        }

        [Test]
        public void MemberPagesShowNothingWhileTheGameNamesNoMember()
        {
            var s = Snap();
            s.Menus.CurrentPlayer = 0xff;
            var rows = new FieldMenuRows();
            var page = new StatusPage(Root, null);
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            Assert.That(rows.Values, Is.Empty);
            Assert.That(rows.Title, Is.EqualTo("Status"));
        }

        [Test]
        public void AbilitiesStopAtTwelveRows()
        {
            var s = Snap();
            for (int i = 0; i < 12; i++) s.Save.Members[1].Commands[i] = 0xff;
            Assert.That(Rows(new AbilitiesPage(Root, null), s).Count, Is.EqualTo(AbilitiesPage.MaxRows));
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
            var status = new StatusPage(Root, null);
            Assert.That(status.Open, Is.False);
            Assert.That(status.Rows!.Drives, Is.False);
            status.Show(true);
            Assert.That(status.Open, Is.True);
            Assert.That(status.Rows!.Drives, Is.True);
            // hiding the page when Target cards cover it must disable its MenuList drive gate (B29)
            status.Show(false);
            Assert.That(status.Open, Is.False);
            Assert.That(status.Rows!.Drives, Is.False);

            // lane B151: Items is a custom page with no MenuList; its clicks are refused while hidden (B29)
            var items = new ItemsPage(Root, null);
            Assert.That(items.Rows, Is.Null);
            Assert.That(items.Open, Is.False);
            Assert.That(items.ClickBackForTest(), Is.False);
            // Show(true) only arms the section: Items is drawn (Open) once a real items state renders
            // (ItemsPageTests covers the staged render), so it still refuses clicks here
            items.Show(true);
            Assert.That(items.Open, Is.False);
            Assert.That(items.ClickBackForTest(), Is.False);
            items.Show(false);
            Assert.That(items.Open, Is.False);
            Assert.That(items.ClickBackForTest(), Is.False);
        }
    }
}
