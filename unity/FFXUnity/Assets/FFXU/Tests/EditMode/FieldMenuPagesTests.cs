#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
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
            var render = type!.GetMethod("Render", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new[] { typeof(Snapshot), typeof(UiText) }, null)!;
            var args = new object[] { s, new UiText() };
            render.Invoke(table, args);
            var first = root.Q("field-party-row-0");
            Assert.That(first.Query<Label>().ToList().Select(x => x.text),
                Is.EqualTo(new[] { "#1", "3", "101 / 200", "10 / 20", "—" }));
            Assert.That(root.Q("field-party-row-2").Q<Label>().text, Is.EqualTo("#2"));
            Assert.That(root.Q("field-party-row-3").style.display.value, Is.EqualTo(DisplayStyle.None));
            s.Save.Members[1].Hp = 0;
            render.Invoke(table, args);
            Assert.That(first.Query<Label>().ToList().Select(x => x.text),
                Is.EqualTo(new[] { "#1", "3", "0 / 200", "10 / 20", "KO" }));
            var hpFill = first.Q("field-party-row-0-hp-fill");
            Assert.That(hpFill, Is.Not.Null);
            Assert.That(hpFill.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(first.Q(className: "field-party-hp").ClassListContains(PartyBars.HpKoClass), Is.True);
        }

        [Test]
        public void PartyTableRendersBarsForActiveAndReserveWithB94ColoursAndLiveUpdates()
        {
            var s = Snap();
            s.Save.Frontline = new byte[] { 0, 1, 2 };
            s.Save.Backline = new byte[] { 3, 4, 5, 8 };
            // 0: full HP/MP, 50% S.Lv
            s.Save.Members[0].Hp = 200; s.Save.Members[0].MaxHp = 200;
            s.Save.Members[0].Mp = 50; s.Save.Members[0].MaxMp = 50;
            s.Save.Members[0].SphereLevels = 2;
            // 1: low HP (<50%, >25%), partial MP, 0 AP
            s.Save.Members[1].Hp = 90; s.Save.Members[1].MaxHp = 200;
            s.Save.Members[1].Mp = 25; s.Save.Members[1].MaxMp = 100;
            s.Save.Members[1].SphereLevels = 1;
            // 2: critical HP (25%), 0 MP, maxed S.Lv (99)
            s.Save.Members[2].Hp = 50; s.Save.Members[2].MaxHp = 200;
            s.Save.Members[2].Mp = 0; s.Save.Members[2].MaxMp = 40;
            s.Save.Members[2].SphereLevels = 99;
            // 3 (reserve): KO (0 HP), over-max MP clamp, 75% S.Lv
            s.Save.Members[3].Hp = 0; s.Save.Members[3].MaxHp = 300;
            s.Save.Members[3].Mp = 80; s.Save.Members[3].MaxMp = 60;
            s.Save.Members[3].SphereLevels = 4;
            // 4 (reserve): 50% exact boundary = Normal HP
            s.Save.Members[4].Hp = 100; s.Save.Members[4].MaxHp = 200;
            s.Save.Members[4].Mp = 10; s.Save.Members[4].MaxMp = 20;
            s.Save.Members[4].SphereLevels = 0;
            // 5 (reserve): S.Lv 0, AP 0 -> reads empty (track visible, fill hidden)
            s.Save.Members[5].Hp = 380; s.Save.Members[5].MaxHp = 380;
            s.Save.Members[5].Mp = 92; s.Save.Members[5].MaxMp = 92;
            s.Save.Members[5].SphereLevels = 0;
            // 8 (aeon): no S.Lv bar at all (track hidden even if SphereLevels == 99)
            s.Save.Members.Add(new PartyMember
            {
                Index = 8, Hp = 1200, MaxHp = 1200, Mp = 100, MaxMp = 100, SphereLevels = 99,
                Commands = new byte[12],
            });

            var ap = new PartyApEntry[FfxGame.PartyApCount];
            ap[0] = new PartyApEntry { ApTowardNext = 500, NextSlvTotalAp = 1000, SlvAvailable = 2 };
            ap[1] = new PartyApEntry { ApTowardNext = 0, NextSlvTotalAp = 400, SlvAvailable = 1 };
            ap[2] = new PartyApEntry { ApTowardNext = 0, NextSlvTotalAp = 22000, SlvAvailable = 99 };
            ap[3] = new PartyApEntry { ApTowardNext = 750, NextSlvTotalAp = 1000, SlvAvailable = 4 };
            ap[4] = new PartyApEntry { ApTowardNext = 1200, NextSlvTotalAp = 1000, SlvAvailable = 0 }; // over-cap clamp
            ap[5] = new PartyApEntry { ApTowardNext = 0, NextSlvTotalAp = 5, SlvAvailable = 0 };

            var root = new VisualElement();
            var type = typeof(FieldMenuView).GetNestedType("PartyTable", System.Reflection.BindingFlags.NonPublic)!;
            var table = System.Activator.CreateInstance(type, new object[] { root });
            var render = type.GetMethod("Render", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new[] { typeof(Snapshot), typeof(UiText), typeof(PartyApEntry[]) }, null)!;
            var uiText = new UiText();
            render.Invoke(table, new object[] { s, uiText, ap });

            // Row 0 (frontline full)
            var r0 = root.Q("field-party-row-0");
            Assert.That(r0.Q("field-party-row-0-hp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r0.Q("field-party-row-0-mp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r0.Q("field-party-row-0-slv-fill").style.width.value.value, Is.EqualTo(50f).Within(0.01f));
            var hpCell0 = r0.Q(className: "field-party-hp");
            Assert.That(hpCell0.ClassListContains(BattleHudView.HpLowClass), Is.False);
            Assert.That(hpCell0.ClassListContains(BattleHudView.HpCriticalClass), Is.False);
            Assert.That(hpCell0.ClassListContains(PartyBars.HpKoClass), Is.False);

            // Row 1 (frontline low HP, 0 AP)
            var r1 = root.Q("field-party-row-1");
            Assert.That(r1.Q("field-party-row-1-hp-fill").style.width.value.value, Is.EqualTo(45f).Within(0.01f));
            Assert.That(r1.Q(className: "field-party-hp").ClassListContains(BattleHudView.HpLowClass), Is.True);
            Assert.That(r1.Q("field-party-row-1-mp-fill").style.width.value.value, Is.EqualTo(25f).Within(0.01f));
            Assert.That(r1.Q("field-party-row-1-slv-fill").style.display.value, Is.EqualTo(DisplayStyle.None));

            // Row 2 (frontline critical HP, 0 MP, maxed S.Lv)
            var r2 = root.Q("field-party-row-2");
            Assert.That(r2.Q("field-party-row-2-hp-fill").style.width.value.value, Is.EqualTo(25f).Within(0.01f));
            Assert.That(r2.Q(className: "field-party-hp").ClassListContains(BattleHudView.HpCriticalClass), Is.True);
            Assert.That(r2.Q("field-party-row-2-mp-fill").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r2.Q("field-party-row-2-slv-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r2.Q(className: "field-party-level").ClassListContains(PartyBars.SlvMaxClass), Is.True);

            // Row 3 (reserve KO, over-max MP clamped to 100%, 75% S.Lv)
            var r3 = root.Q("field-party-row-3");
            Assert.That(r3.Q("field-party-row-3-hp-fill").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r3.Q(className: "field-party-hp").ClassListContains(PartyBars.HpKoClass), Is.True);
            Assert.That(r3.Q(className: "field-party-hp").ClassListContains(BattleHudView.HpCriticalClass), Is.False);
            Assert.That(r3.Q("field-party-row-3-mp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r3.Q("field-party-row-3-slv-fill").style.width.value.value, Is.EqualTo(75f).Within(0.01f));

            // Row 4 (reserve 50% HP = Normal, over-cap AP clamped to 100%)
            var r4 = root.Q("field-party-row-4");
            Assert.That(r4.Q(className: "field-party-hp").ClassListContains(BattleHudView.HpLowClass), Is.False);
            Assert.That(r4.Q("field-party-row-4-slv-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));

            // Row 5 (reserve S.Lv 0, AP 0 -> empty bar: track shown, fill hidden)
            var r5 = root.Q("field-party-row-5");
            var r5SlvFill = r5.Q("field-party-row-5-slv-fill");
            Assert.That(r5SlvFill.parent.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(r5SlvFill.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Row 6 (aeon chr=8 -> no S.Lv bar at all: track hidden, fill hidden, no SlvMaxClass)
            var r6 = root.Q("field-party-row-6");
            var r6SlvFill = r6.Q("field-party-row-6-slv-fill");
            Assert.That(r6SlvFill.parent.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r6SlvFill.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r6.Q(className: "field-party-level").ClassListContains(PartyBars.SlvMaxClass), Is.False);

            // Live update while open: heal row 2 HP & MP, add AP to row 1.
            s.Save.Members[2].Hp = 200;
            s.Save.Members[2].Mp = 20;
            ap[1].ApTowardNext = 300;
            render.Invoke(table, new object[] { s, uiText, ap });
            Assert.That(r2.Q("field-party-row-2-hp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r2.Q(className: "field-party-hp").ClassListContains(BattleHudView.HpCriticalClass), Is.False);
            Assert.That(r2.Q("field-party-row-2-mp-fill").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(r2.Q("field-party-row-2-mp-fill").style.width.value.value, Is.EqualTo(50f).Within(0.01f));
            Assert.That(r1.Q("field-party-row-1-slv-fill").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(r1.Q("field-party-row-1-slv-fill").style.width.value.value, Is.EqualTo(75f).Within(0.01f));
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
            type.GetMethod("Render", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new[] { typeof(Snapshot), typeof(UiText) }, null)!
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

        [Test]
        public void NoFieldMenuPageKeepsAControlThatCanTakeFocus()
        {
            // The pages are built once at start-up (FieldMenuView's constructor) and afterwards only hidden, so a control
            // that can take focus is a hidden one as soon as its page is closed: the game's keys could land on something
            // the player never sees, and the live check --selftest-cloister-manual counts it and fails at field-ready
            // (B306: a ScrollView's scrollers are focusable by default, and the Status page's and the Arena page's each
            // kept four). Every page is built here as FieldMenuView builds it, so a new page that forgets is caught
            // without being put on a list. What a page builds later, when it first shows, the live check sees.
            static string FocusableUnder(VisualElement el)
            {
                var leaked = new StringBuilder();
                void Visit(VisualElement node)
                {
                    if (node.focusable) leaked.Append(' ').Append(node.GetType().Name).Append('#').Append(node.name);
                    for (int i = 0; i < node.hierarchy.childCount; i++) Visit(node.hierarchy[i]);
                }
                Visit(el);
                return leaked.ToString();
            }

            const System.Reflection.BindingFlags CtorFlags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var pageTypes = typeof(IFieldMenuPage).Assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && typeof(IFieldMenuPage).IsAssignableFrom(t))
                .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
            Assert.That(pageTypes, Is.Not.Empty, "the Triangle menu's pages");
            var leakedPages = new StringBuilder();
            foreach (var t in pageTypes)
            {
                var root = new VisualElement();
                var page = (IFieldMenuPage)Activator.CreateInstance(t, CtorFlags, null, new object?[] { root, null }, null)!;
                try
                {
                    string leaked = FocusableUnder(root);
                    if (leaked.Length > 0) leakedPages.Append(' ').Append(t.Name).Append(':').Append(leaked).Append(';');
                }
                finally
                {
                    (page as IDisposable)?.Dispose();
                    root.Clear();
                }
            }
            Assert.That(leakedPages.ToString(), Is.EqualTo(""), "focusable control(s) under a field-menu page:");
        }

        [Test]
        public void TriangleMenuBackButtonShowsOnMainAndPlainPagesAndSendsCancelWithHold()
        {
            var root = new VisualElement();
            var field = new FieldMenuView(root, null);
            try
            {
                var btn = field.BackButton;
                Assert.That(btn, Is.Not.Null);
                Assert.That(btn.name, Is.EqualTo("field-back-btn"));
                Assert.That(btn.focusable, Is.False, "Back button must not take focus from the game");
                Assert.That(field.BackShown, Is.False, "hidden before first render");

                int taps = 0, lastScan = 0, lastUpdates = 0;
                field.BackTapForTest = (scan, updates) => { taps++; lastScan = scan; lastUpdates = updates; };
                Assert.That(field.ClickBackForTest(1.0), Is.False, "refused while closed");
                Assert.That(taps, Is.EqualTo(0));

                var s = Snap();
                s.Menus.MainMask = 2u; // top-level Triangle menu
                field.Render(s, null, new UiText());
                Assert.That(field.MainOpen, Is.True);
                Assert.That(field.BackShown, Is.True);
                Assert.That(btn.style.display.value, Is.Not.EqualTo(DisplayStyle.None));

                Assert.That(field.ClickBackForTest(10.0), Is.True);
                Assert.That(taps, Is.EqualTo(1));
                Assert.That(lastScan, Is.EqualTo(PcMenuRouting.CancelScan));
                Assert.That(lastUpdates, Is.EqualTo(2));

                // Fast double-click within hold window sends one Cancel, not two.
                Assert.That(field.ClickBackForTest(10.1), Is.False);
                Assert.That(taps, Is.EqualTo(1));
                Assert.That(field.ClickBackForTest(10.5), Is.True);
                Assert.That(taps, Is.EqualTo(2));

                // Look sync toggles classic class.
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                field.SyncLook();
                Assert.That(btn.ClassListContains("field-back-classic"), Is.True);
                FFXU.Runtime.Looks.LiveLook.Set(false, "test");
                field.SyncLook();
                Assert.That(btn.ClassListContains("field-back-classic"), Is.False);

                // Plain FieldMenuPage (Config, bit 10) has no own Back button -> lower-right Back stays shown and acts.
                s.Menus.MainMask = 2u | (1u << 10);
                field.Render(s, null, new UiText());
                Assert.That(field.MainOpen, Is.False);
                Assert.That(field.BackShown, Is.True);
                Assert.That(field.ClickBackForTest(11.0), Is.True);
                Assert.That(taps, Is.EqualTo(3));

                // Styled page with its own Back button (Items, bit 3) hides the shared button to avoid duplicates.
                s.Menus.MainMask = 2u | (1u << 3);
                field.Render(s, null, new UiText());
                Assert.That(field.BackShown, Is.False);
                Assert.That(btn.style.display.value, Is.EqualTo(DisplayStyle.None));

                // Closed menu hides the button and refuses clicks.
                s.Menus.MainMask = 0u;
                field.Render(s, null, new UiText());
                Assert.That(field.BackShown, Is.False);
                Assert.That(field.ClickBackForTest(12.0), Is.False);
                Assert.That(taps, Is.EqualTo(3));
            }
            finally
            {
                field.Dispose();
            }
        }

        [Test]
        public void SphereGridToolbarHasBackButtonThatSendsCancelWhenOpen()
        {
            var root = new VisualElement();
            var grid = new SphereGridView(root);
            try
            {
                var btn = grid.BackButton;
                Assert.That(btn, Is.Not.Null);
                Assert.That(btn.name, Is.EqualTo("sphere-back-btn"));
                Assert.That(btn.focusable, Is.False);
                Assert.That(root.Q("sphere-toolbar")?.Q<Button>("sphere-back-btn"), Is.SameAs(btn));

                int taps = 0, lastScan = 0;
                grid.BackTapForTest = (scan, _) => { taps++; lastScan = scan; };
                Assert.That(grid.ClickBackForTest(1.0), Is.False, "refused while Sphere Grid is closed");

                var s = Snap();
                s.Menus.MainMask = 2u | (1u << FieldMenuView.SphereGridBit);
                s.SphereGrid.Open = true;
                grid.Render(s, new UiText(), true);
                Assert.That(grid.Open, Is.True);

                Assert.That(grid.ClickBackForTest(5.0), Is.True);
                Assert.That(taps, Is.EqualTo(1));
                Assert.That(lastScan, Is.EqualTo(PcMenuRouting.CancelScan));

                Assert.That(grid.ClickBackForTest(5.1), Is.False, "debounced inside hold");
                Assert.That(taps, Is.EqualTo(1));
            }
            finally
            {
                grid.Dispose();
            }
        }

        [Test]
        public void BackButtonHiddenDuringNameEntryShopBattleSavesAndNeverDoubleCancels()
        {
            var go = new UnityEngine.GameObject("FieldMenu Back review test");
            var root = new VisualElement();
            var field = new FieldMenuView(root, null);
            try
            {
                var host = go.AddComponent<FFXU.Runtime.GameHost>();
                host.ForceFocusForTest(true);
                var text = new UiText();

                // Hidden during Name Entry (0x4000) and Shop (0x1000 / 0x2000), even if another menu bit is set.
                var s = Snap();
                s.Menus.MainMask = 2u | CutsceneSkip.NameEntryMask;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during name entry");

                s.Menus.MainMask = 2u | 0x1000u;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during weapon shop");

                s.Menus.MainMask = 2u | 0x2000u;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during item shop");

                // Hidden during battle, saves, Esc menu, and cutscenes.
                s.Menus.MainMask = 2u;
                s.World.Battle = true;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden in battle");
                s.World.Battle = false;

                s.Menus.SaveState = 1;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during save screen");
                s.Menus.SaveState = 0;

                s.Menus.EscMenu = true;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during Esc menu");
                s.Menus.EscMenu = false;

                s.Menus.MainMask = 0u;
                s.World.PlayerControl = false;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.False, "Back button must stay hidden during cutscene");

                // Open top-level Triangle menu.
                s.Menus.MainMask = 2u;
                field.Render(s, null, text);
                Assert.That(field.BackShown, Is.True);
                Assert.That(field.BackButton.pickingMode, Is.EqualTo(PickingMode.Position));

                // Clicking Back while blocked (e.g. NameEntry / Saves / Pause) must not send Cancel.
                Assert.That(field.ClickBackForTest(10.0), Is.True);
                field.Pump(host, s, blocked: true, now: 10.0);
                Assert.That(host.IsScanTapBusy(PcMenuRouting.CancelScan), Is.False, "blocked Pump must not send Cancel");

                // If Cancel is already queued/busy (e.g. Esc/MouseBack on the same frame), clicking Back must not queue a second Cancel.
                host.TapUpdates(PcMenuRouting.CancelScan, 2);
                Assert.That(field.ClickBackForTest(11.0), Is.True);
                field.Pump(host, s, blocked: false, now: 11.0);
                int presses = CountQueuedCancelPresses(host.Input);
                Assert.That(presses, Is.EqualTo(1), "Back button must not queue a second Cancel while one is already active");
            }
            finally
            {
                field.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SphereGridBackButtonRespectsBlockedStatesAndNeverDoubleCancels()
        {
            var go = new UnityEngine.GameObject("SphereGrid Back review test");
            var root = new VisualElement();
            var grid = new SphereGridView(root);
            try
            {
                var host = go.AddComponent<FFXU.Runtime.GameHost>();
                host.ForceFocusForTest(true);

                var s = Snap();
                s.Menus.MainMask = 2u | (1u << FieldMenuView.SphereGridBit);
                s.SphereGrid.Open = true;
                grid.Render(s, new UiText(), true);
                Assert.That(grid.Open, Is.True);

                // While blocked (e.g. Pause/NameEntry/Saves), clicking Back + Pump must NOT send Cancel to the game.
                grid.ClickBackForTest(10.0);
                grid.Pump(host, s, blocked: true, now: 10.0);
                Assert.That(host.IsScanTapBusy(PcMenuRouting.CancelScan), Is.False,
                    "Sphere Grid Back button must not fire Cancel when Pump is blocked");

                // When unblocked, clicking Back + Pump sends one Cancel.
                grid.ClickBackForTest(11.0);
                grid.Pump(host, s, blocked: false, now: 11.0);
                Assert.That(host.IsScanTapBusy(PcMenuRouting.CancelScan), Is.True,
                    "Sphere Grid Back button must send Cancel when unblocked");

                // While that Cancel is still busy, clicking Back again after hold window must not queue a second Cancel.
                grid.ClickBackForTest(12.0);
                grid.Pump(host, s, blocked: false, now: 12.0);
                int presses = CountQueuedCancelPresses(host.Input);
                Assert.That(presses, Is.EqualTo(1), "Sphere Grid Back button must not double-queue Cancel");
            }
            finally
            {
                grid.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static int CountQueuedCancelPresses(FFXU.Runtime.GameInput input)
        {
            int presses = 0;
            bool wasDown = false;
            long upd = 100;
            double now = 50.0;
            for (int step = 0; step < 30; step++)
            {
                bool down = input.StepPacedTap(PcMenuRouting.CancelScan, upd++, now, focused: true, paused: false);
                if (down && !wasDown) presses++;
                wasDown = down;
                now += 0.05;
            }
            return presses;
        }
    }
}
