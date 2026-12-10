#nullable enable
using System.Linq;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B196 (aeon-tutorial): every story tutorial step draws a page (Aeons, Customize, the tutorial frame, the
    /// sphere grid), the extra menus record round-trips, and the tutorial skip backs out of a section with Cancel.
    /// </summary>
    public sealed class TutorialPagesTests
    {
        private sealed class FakeText : IFieldMenuText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
            public string TkLoc(int id, string fallback) => fallback;
            public string Member(Snapshot s, int index) => index == 8 ? "Valefor" : $"#{index}";
            public string Gear(GearSpoil gear) => $"gear{gear.NameId:x}";
        }

        /// <summary>Lane B211: the styled pages' models read text through <see cref="IExtraMenusText"/>.</summary>
        private sealed class FakeExtraText : IExtraMenusText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string GearName(long record) => $"gear{record & 0xffff:x}";
            public string Member(int index) => index == 8 ? "Valefor" : $"#{index}";
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static readonly VisualElement Root = new();

        private static Snapshot Snap(uint mask)
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 10; i++)
                s.Save.Members.Add(new PartyMember
                {
                    Index = (byte)i, Hp = 300, MaxHp = 400, Mp = 20, MaxMp = 30,
                    Stats = new byte[] { 11, 12, 13, 14, 15, 16, 17, 18 }, Commands = new byte[12],
                });
            s.Menus.MainMask = mask;
            return s;
        }

        private static FieldMenuRows Build(ExtraMenuPage page, Snapshot s)
        {
            var rows = new FieldMenuRows();
            rows.Clear(page.Title);
            page.Build(s, new FakeText(), rows);
            return rows;
        }

        private static AeonsModel Aeons(ExtraMenusState st, Snapshot s, int hover = -1)
        {
            var back = new ExtraMenusState();
            CopyInto(st, back);
            var m = new AeonsModel();
            m.Build(back, s, new FakeExtraText(), hover, "Teach the aeon", back.Tutorial);
            return m;
        }

        private static CustomizeModel Customize(ExtraMenusState st, Snapshot s, int hover = -1)
        {
            var back = new ExtraMenusState();
            CopyInto(st, back);
            var m = new CustomizeModel();
            m.Build(back, s, new FakeExtraText(), hover, "", back.Tutorial);
            return m;
        }

        private static string[] Names(System.Collections.Generic.List<ExtraRow> rows) => rows.Select(r => r.Name).ToArray();

        private static ExtraMenusState AeonCommands()
        {
            var st = new ExtraMenusState();
            st.Clear();
            st.Flags = ExtraMenusState.FlagOpen | ExtraMenusState.FlagTutorial;
            st.Slot = ExtraMenusState.SlotAeons;
            st.Focus = ExtraMenusState.FocusAeonCommands;
            st.MainMask = (1u << 7) | (1u << 0x16);
            st.TutoChoice = 4;
            st.Aeon = 8;
            st.CommandCount = 3;
            st.CommandKinds[0] = 0; st.CommandKinds[1] = 1; st.CommandKinds[2] = 2;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 1 };
            st.SetLabel(ExtraMenusState.LabelCommands + 1, Encoding.UTF8.GetBytes("Abilities"));
            var help = Encoding.UTF8.GetBytes("Teach the aeon");
            System.Buffer.BlockCopy(help, 0, st.Help, 0, help.Length);
            st.HelpLength = (byte)help.Length;
            return st;
        }

        private static void CopyInto(ExtraMenusState from, ExtraMenusState to)
        {
            var b = new byte[ExtraMenusState.WireBytes];
            from.Encode(b);
            Assert.That(to.Parse(b, b.Length), Is.True);
        }

        [Test]
        public void TheRecordRoundTrips()
        {
            var st = AeonCommands();
            st.RowCount = 2;
            st.Rows[0] = new ExtraMenusRow { Id = 0x3010, Kind = ExtraMenusRow.GrowLearnable, Item = 0x2001, Need = 3, Flags = ExtraMenusRow.FlagItem };
            st.Rows[1] = new ExtraMenusRow { Id = 0x4001, GearName = 0x55, GearCharacter = 1, Flags = ExtraMenusRow.FlagGear };
            var back = new ExtraMenusState();
            CopyInto(st, back);
            Assert.That(back.Open && back.Tutorial, Is.True);
            Assert.That(back.Slot, Is.EqualTo(7));
            Assert.That(back.Focus, Is.EqualTo(ExtraMenusState.FocusAeonCommands));
            Assert.That(back.TutoChoice, Is.EqualTo(4));
            Assert.That(back.Aeon, Is.EqualTo(8));
            Assert.That(back.CommandKinds, Is.EqualTo(new byte[] { 0, 1, 2 }));
            Assert.That(back.Window[0].Cursor, Is.EqualTo(1));
            Assert.That(back.Cursor, Is.EqualTo(1));
            Assert.That(back.RowCount, Is.EqualTo(2));
            Assert.That(back.Rows[0].HasItem && back.Rows[0].Need == 3, Is.True);
            Assert.That(back.Rows[1].IsGear && back.Rows[1].GearName == 0x55, Is.True);
            Assert.That(back.LabelLength[1], Is.EqualTo("Abilities".Length));
            Assert.That(back.HelpLength, Is.EqualTo("Teach the aeon".Length));
        }

        [Test]
        public void AShortOrForeignRecordIsRefused()
        {
            var b = new byte[ExtraMenusState.WireBytes];
            AeonCommands().Encode(b);
            var st = new ExtraMenusState();
            Assert.That(st.Parse(b, 100), Is.False);
            b[0] = (byte)'Z';
            Assert.That(st.Parse(b, b.Length), Is.False);
            Assert.That(st.Open, Is.False);
        }

        [Test]
        public void TheAeonTutorialDrawsTheAeonsCommandsAndTheSkipHint()
        {
            // the owner's report: MainMask 0x400080 (Aeons under the tutorial) was a black screen
            var m = Aeons(AeonCommands(), Snap((1u << 7) | (1u << 0x16)));
            Assert.That(m.Visible, Is.True);
            Assert.That(m.AeonName, Is.EqualTo("Valefor"));
            Assert.That(m.TabLabels, Is.EqualTo(new[] { "Status", "Abilities", "Attributes" }));
            Assert.That(m.TabCursor, Is.EqualTo(1));
            Assert.That(m.TabFocused, Is.True);
            Assert.That(m.Help, Does.StartWith("Teach the aeon"));
            Assert.That(m.Help, Does.Contain(TutorialPage.Hint));
        }

        [Test]
        public void TheAeonGrowthListShowsEachAbilityAndItsCost()
        {
            var st = AeonCommands();
            st.Focus = ExtraMenusState.FocusAeonGrowth;
            st.Window[2] = new ExtraMenusWindow { Present = true, Rows = 2, Cursor = 0 };
            st.RowCount = 2;
            st.Rows[0] = new ExtraMenusRow { Id = 0x3010, Kind = ExtraMenusRow.GrowLearnable, Item = 0x2001, Need = 3, Flags = ExtraMenusRow.FlagItem };
            st.Rows[1] = new ExtraMenusRow { Id = 0x3011, Kind = ExtraMenusRow.GrowLearnt };
            st.RowExt[0].Owned = 5;
            var m = Aeons(st, Snap((1u << 7) | (1u << 0x16)));
            Assert.That(Names(m.Rows), Is.EqualTo(new[] { "k3010", "k3011" }));
            Assert.That(m.Rows[0].Detail, Is.EqualTo("k2001 ×3"));
            Assert.That(m.Rows[1].Badge, Is.EqualTo("Learnt"));
            Assert.That(m.Rows.Select(r => r.Enabled), Is.EqualTo(new[] { true, false }));
            Assert.That(m.Rows[0].Cursor, Is.True);
            Assert.That(m.CostLine, Is.EqualTo("k2001 ×3"));
            Assert.That(m.CostHave, Is.EqualTo("Have 5"));
            Assert.That(m.CostShort, Is.False);
        }

        [Test]
        public void TheAeonStatsShowTenValues()
        {
            var st = AeonCommands();
            st.Focus = ExtraMenusState.FocusAeonStatus;
            var m = Aeons(st, Snap((1u << 7) | (1u << 0x16)));
            Assert.That(m.StatValues.Length, Is.EqualTo(ExtraMenusState.Stats));
            Assert.That(m.StatNames[0] + " " + m.StatValues[0], Is.EqualTo("HP 300/400"));
            Assert.That(m.StatNames[2] + " " + m.StatValues[2], Is.EqualTo("Strength 11"));
            Assert.That(m.StatNames[9] + " " + m.StatValues[9], Is.EqualTo("Accuracy 18"));
        }

        [Test]
        public void CustomizeListsGearThenAbilitiesWithTheirCost()
        {
            var st = new ExtraMenusState();
            st.Clear();
            st.Flags = ExtraMenusState.FlagOpen | ExtraMenusState.FlagTutorial;
            st.Slot = ExtraMenusState.SlotCustomize;
            st.Focus = ExtraMenusState.FocusCustomizeGear;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 2, Cursor = 1 };
            st.RowCount = 2;
            st.Rows[0] = new ExtraMenusRow { GearName = 0x21, Flags = ExtraMenusRow.FlagGear };
            st.Rows[1] = new ExtraMenusRow { GearName = 0x22, Flags = ExtraMenusRow.FlagGear };
            var m = Customize(st, Snap((1u << 9) | (1u << 0x16)));
            Assert.That(Names(m.Gear), Is.EqualTo(new[] { "gear21", "gear22" }));
            Assert.That(m.Gear[1].Cursor, Is.True);
            Assert.That(m.Help, Does.Contain(TutorialPage.Hint));

            st.Focus = ExtraMenusState.FocusCustomizeList;
            st.Window[2] = new ExtraMenusWindow { Present = true, Rows = 2, Cursor = 0 };
            st.Rows[0] = new ExtraMenusRow { Id = 0x8000, Kind = ExtraMenusRow.KaizouUsable, Item = 0x2010, Need = 4, Flags = ExtraMenusRow.FlagItem };
            st.Rows[1] = new ExtraMenusRow { Id = 0x8001, Kind = ExtraMenusRow.KaizouShort, Item = 0x2011, Need = 99, Flags = ExtraMenusRow.FlagItem };
            st.RowExt[0].Owned = 4;
            st.RowExt[1].Owned = 7;
            m = Customize(st, Snap((1u << 9) | (1u << 0x16)));
            Assert.That(Names(m.Abilities), Is.EqualTo(new[] { "k8000", "k8001" }));
            Assert.That(m.Abilities[0].Detail, Is.EqualTo("k2010 ×4  (4)"));
            Assert.That(m.Abilities.Select(r => r.Enabled), Is.EqualTo(new[] { true, false }));
            Assert.That(m.Abilities[1].Short, Is.True);
            Assert.That(m.CostHave, Is.EqualTo("Have 4 · enough"));
        }

        [Test]
        public void APageWithoutItsRecordShowsNothingStale()
        {
            var st = new ExtraMenusState();
            st.Clear();
            var a = Aeons(st, Snap(1u << 7));
            Assert.That(a.Visible, Is.False);
            Assert.That(a.Roster, Is.Empty);
            var k = Customize(st, Snap(1u << 9));
            Assert.That(k.Visible, Is.False);
            Assert.That(k.Gear, Is.Empty);
        }

        [Test]
        public void TheTutorialFrameAlwaysHasTheSkipHint()
        {
            var page = new TutorialPage(Root, null);
            page.State.Clear();
            Assert.That(Build(page, Snap(1u << 0x16)).Text, Is.EqualTo(TutorialPage.Hint));
        }

        /// <summary>
        /// The census: the slots the game's tutorial table (0x00c5a868) runs under slot 0x16 (7 Aeons, 9 Customize,
        /// 0x13 the sphere grid, 0x15 Overdrive) and the controller alone each open a page or the grid; none falls
        /// through to nothing.
        /// </summary>
        [Test]
        public void EveryTutorialSlotOpensAPage()
        {
            IFieldMenuPage[] pages =
            {
                new ItemsPage(Root, null), new AbilitiesPage(Root, null), new EquipmentPage(Root, null), new StatusPage(Root, null),
                new ConfigPage(Root, null), new HelpPage(Root, null), new OverdrivePage(Root, null),
                new AeonsPage(Root, null), new CustomizePage(Root, null), new TutorialPage(Root, null),
            };
            uint tuto = 1u << 0x16;
            Assert.That(FieldMenuView.Section(tuto | (1u << 7), pages, out var a), Is.EqualTo(7));
            Assert.That(a, Is.InstanceOf<AeonsPage>());
            Assert.That(FieldMenuView.Section(tuto | (1u << 9), pages, out var k), Is.EqualTo(9));
            Assert.That(k, Is.InstanceOf<CustomizePage>());
            Assert.That(FieldMenuView.Section(tuto | (1u << 0x15), pages, out var o), Is.EqualTo(0x15));
            Assert.That(o, Is.InstanceOf<OverdrivePage>());
            Assert.That(FieldMenuView.Section(tuto | (1u << 0x13), pages, out var g), Is.EqualTo(0x13));
            Assert.That(g, Is.Null, "the sphere grid draws itself");
            Assert.That(FieldMenuView.Section(tuto, pages, out var t), Is.EqualTo(0x16));
            Assert.That(t, Is.InstanceOf<TutorialPage>());
            // the Triangle menu's own Aeons and Customize (no tutorial) open the same pages
            Assert.That(FieldMenuView.Section(2u | (1u << 7), pages, out _), Is.EqualTo(7));
            Assert.That(FieldMenuView.Section(2u | (1u << 9), pages, out _), Is.EqualTo(9));
        }

        [Test]
        public void ATutorialSectionDoesNotStopTheSkip()
        {
            var s = Snap((1u << 7) | (1u << 0x16));
            Assert.That(CutsceneSkip.TutorialActive(s), Is.True);
            Assert.That(CutsceneSkip.HasBlockingMenu(s), Is.False);
            // outside a tutorial the same section is the player's own menu and stops a cutscene skip
            Assert.That(CutsceneSkip.HasBlockingMenu(Snap(1u << 7)), Is.True);
        }

        [Test]
        public void TheSkipBacksOutOfASectionAndConfirmsMessages()
        {
            var section = Snap((1u << 7) | (1u << 0x16));
            Assert.That(CutsceneSkip.TutorialKey(section, false), Is.EqualTo(PcMenuRouting.CancelScan));
            Assert.That(CutsceneSkip.TutorialKey(section, true), Is.EqualTo(CutsceneSkip.ConfirmScan));
            // the controller alone (between sections) and the grid's demonstrations get Confirm as before
            Assert.That(CutsceneSkip.TutorialKey(Snap(1u << 0x16), false), Is.EqualTo(CutsceneSkip.ConfirmScan));
            Assert.That(CutsceneSkip.TutorialKey(Snap((1u << 0x13) | (1u << 0x16)), false), Is.EqualTo(CutsceneSkip.ConfirmScan));
        }

        [Test]
        public void TheSkipStartsInAnAeonTutorialAndTapsCancel()
        {
            var skip = new CutsceneSkip();
            var s = Snap((1u << 7) | (1u << 0x16));
            s.Update = 100;
            s.World.Map = 17;
            double speed = 1;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            int key = -1;
            skip.Tick(s, false, false, true, 0, v => speed = v, (k, _) => key = k, clock: () => 0);
            Assert.That(key, Is.EqualTo(PcMenuRouting.CancelScan));
            Assert.That(skip.Active, Is.True);
        }

        [Test]
        public void TheSkipButtonShowsOnlyWhileATutorialRuns()
        {
            var c = new SkipTutorialButton.Controller();
            Assert.That(c.Tick(false, false, false, () => true, 0), Is.False);
            Assert.That(c.Visible, Is.False);
            // opens with auto-skip off: shown, nothing started
            Assert.That(c.Tick(true, false, false, () => false, 1), Is.False);
            Assert.That(c.Visible, Is.True);
            // a skip runs: hidden
            c.Tick(true, true, false, () => false, 2);
            Assert.That(c.Visible, Is.False);
            // blocked by an FFXU screen: hidden
            c.Tick(true, false, true, () => false, 3);
            Assert.That(c.Visible, Is.False);
        }

        [Test]
        public void AutoSkipAsksOncePerTutorialAndRespectsACancel()
        {
            var c = new SkipTutorialButton.Controller();
            int reads = 0;
            System.Func<bool> on = () => { reads++; return true; };
            Assert.That(c.Tick(true, false, false, on, 0), Is.True);
            // refused for now (the controller's first updates): asks again
            Assert.That(c.Tick(true, false, false, on, 0.5), Is.True);
            c.Started();
            Assert.That(c.Tick(true, true, false, on, 1), Is.False);
            // the player cancelled the skip: the same tutorial is not skipped again
            Assert.That(c.Tick(true, false, false, on, 2), Is.False);
            Assert.That(reads, Is.EqualTo(1), "the setting is read once per tutorial");
            // the next tutorial asks again
            c.Tick(false, false, false, on, 3);
            Assert.That(c.Tick(true, false, false, on, 4), Is.True);
            // and gives up after the retry window
            Assert.That(c.Tick(true, false, false, on, 4 + SkipTutorialButton.AutoRetrySeconds + 1), Is.False);
            Assert.That(c.AutoDone, Is.True);
        }

        [Test]
        public void TheSettingDefaultsToSkipAndTheCommandLineWins()
        {
            var prefs = new UserSettings();
            Assert.That(prefs.AutoSkipTutorials, Is.True);
            System.Func<string, string> none = _ => null!;
            System.Func<string, bool> noFlag = _ => false;
            Assert.That(prefs.WithOverrides(none, noFlag, false).AutoSkipTutorials, Is.True);
            Assert.That(prefs.WithOverrides(none, noFlag, true).AutoSkipTutorials, Is.False, "automated runs show tutorials");
            Assert.That(prefs.WithOverrides(n => n == "tutorial-skip" ? "on" : null!, noFlag, true).AutoSkipTutorials, Is.True);
            Assert.That(prefs.WithOverrides(n => n == "tutorial-skip" ? "off" : null!, noFlag, false).AutoSkipTutorials, Is.False);
        }

        [Test]
        public void AeonsListShowsOwnedAeonsAndStatsRespectGrowMask()
        {
            var st = AeonCommands();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.AeonCount = 2;
            st.AeonPos = 0;
            st.Roster[0] = 8;
            st.Roster[1] = 9;
            var m = Aeons(st, Snap((1u << 7) | (1u << 0x16)));
            Assert.That(Names(m.Roster), Is.EqualTo(new[] { "Valefor", "#9" }));
            Assert.That(m.Roster[0].Detail, Is.EqualTo("HP 300/400  MP 20/30"));
            Assert.That(m.Roster[0].Cursor, Is.True);

            st.Focus = ExtraMenusState.FocusAeonStats;
            st.Window[3] = new ExtraMenusWindow { Present = true, Rows = 10, Cursor = 0 };
            st.GrowMask = 0b0000_000101u; // HP and Strength growable
            m = Aeons(st, Snap((1u << 7) | (1u << 0x16)));
            Assert.That(m.Rows.Count, Is.EqualTo(ExtraMenusState.Stats));
            Assert.That(m.Rows[0].Enabled, Is.True);
            Assert.That(m.Rows[1].Enabled, Is.False);
            Assert.That(m.Rows[2].Enabled, Is.True);
        }

        [Test]
        public void CustomizeSkipsMissingSentinelsAndAppliesRowBaseOffset()
        {
            var st = new ExtraMenusState();
            st.Clear();
            st.Flags = ExtraMenusState.FlagOpen | ExtraMenusState.FlagTutorial;
            st.Slot = ExtraMenusState.SlotCustomize;
            st.Focus = ExtraMenusState.FocusCustomizeList;
            st.RowBase = 16;
            st.Window[2] = new ExtraMenusWindow { Present = true, Rows = 80, First = 16, Cursor = 17 };
            st.RowCount = 3;
            st.Rows[0] = new ExtraMenusRow { Id = 0x8000, Kind = ExtraMenusRow.KaizouUsable, Item = 0x2010, Need = 4, Flags = ExtraMenusRow.FlagItem };
            st.Rows[1] = new ExtraMenusRow { Id = 0x8001, Kind = ExtraMenusRow.KaizouShort, Item = 0x2011, Need = 99, Flags = ExtraMenusRow.FlagItem };
            st.Rows[2] = new ExtraMenusRow { Id = 0, Kind = 0x11, Value = 0xff }; // missing-item sentinel
            var m = Customize(st, Snap((1u << 9) | (1u << 0x16)));
            Assert.That(Names(m.Abilities), Is.EqualTo(new[] { "k8000", "k8001" }));
            Assert.That(m.Abilities.Select(r => r.GameIndex), Is.EqualTo(new[] { 16, 17 }));
            Assert.That(m.Abilities[1].Cursor, Is.True);
        }

        [Test]
        public void TutorialOnlySkipStopsWhenTutorialEndsAndLeavesPostTutorialDialogueAlone()
        {
            foreach (double startSpeed in new[] { 1.0, 2.0 })
            {
                var skip = new CutsceneSkip();
                double speed = startSpeed;
                int taps = 0, cancelClears = 0;
                // Mid-tutorial inside Aeons growth submenu while a message is typing (State == 1)
                var mid = Snap((1u << 7) | (1u << 0x16));
                mid.Update = 200;
                mid.World.Map = 0x4b;
                mid.Messages.Add(new Message { Window = 1, State = 1, Mode = 0, Choice = -1, Text = new byte[] { 0x30 } });

                Assert.That(skip.OnChord(mid, false, null, false, speed, v => speed = v,
                    k => { if (k == PcMenuRouting.CancelScan) cancelClears++; }, tutorialOnly: true),
                    Is.EqualTo(CutsceneSkip.TriggerResult.Started));
                Assert.That(speed, Is.EqualTo(CutsceneSkip.SkipSpeed));

                // Tutorial ends and post-tutorial voiced dialogue opens immediately (PlayerControl still false)
                var after = Snap(0);
                after.Update = 205;
                after.World.Map = 0x4b;
                after.Messages.Add(new Message { Window = 1, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x31 } });
                var stop = skip.Tick(after, false, false, true, 0, v => speed = v, (_, _) => taps++,
                    k => { if (k == PcMenuRouting.CancelScan) cancelClears++; }, currentSpeed: speed);
                Assert.That(stop, Is.EqualTo(CutsceneSkip.StopReason.TutorialEnd));
                Assert.That(skip.Active, Is.False);
                Assert.That(speed, Is.EqualTo(startSpeed), "speed must return to player speed after tutorial ends");
                Assert.That(taps, Is.EqualTo(0), "post-tutorial dialogue must never be tapped");
                Assert.That(cancelClears, Is.GreaterThanOrEqualTo(1));
            }
            // Non-tutorial Aeons, Customize, and Sphere Grid still refuse skip
            foreach (uint mask in new[] { 1u << 7, 1u << 9, 1u << 0x13, 2u | (1u << 7) })
            {
                var s = Snap(mask);
                s.World.Map = 0x4b;
                if ((mask & (1u << 0x13)) != 0) s.SphereGrid.Open = true;
                Assert.That(CutsceneSkip.TutorialActive(s), Is.False);
                Assert.That(CutsceneSkip.TutorialGridOpen(s), Is.False);
                Assert.That(CutsceneSkip.HasBlockingMenu(s), Is.True);
            }
        }

        [Test]
        public void SkipTutorialButtonLabelReflectsRebindAndIdleTickAllocatesNothing()
        {
            Assert.That(SkipTutorialButton.FormatLabel(UnityEngine.InputSystem.Key.End), Is.EqualTo("Skip tutorial  (End / L3)"));
            Assert.That(SkipTutorialButton.FormatLabel(UnityEngine.InputSystem.Key.K), Is.EqualTo("Skip tutorial  (K / L3)"));
            Assert.That(SkipTutorialButton.FormatLabel(UnityEngine.InputSystem.Key.None), Is.EqualTo("Skip tutorial  (L3)"));

            var c = new SkipTutorialButton.Controller();
            System.Func<bool> cached = () => true;
            System.Action tick = () => c.Tick(false, false, false, cached, 1.0);
            tick();
            Assert.That(Allocations.Least(tick), Is.EqualTo(0));
        }

        [Test]
        public void FieldMenuPageFitLinesAvoidsBottomOverflowOn720pWithTutorialText()
        {
            Assert.That(FieldMenuPage.CopyLines(""), Is.EqualTo(0));
            Assert.That(FieldMenuPage.CopyLines("Help line"), Is.EqualTo(1));
            Assert.That(FieldMenuPage.CopyLines("Help line\n" + TutorialPage.Hint), Is.EqualTo(3));

            int fit720 = FieldMenuPage.ComputeFitLines(720f, 3);
            Assert.That(fit720, Is.InRange(7, 9), "10-13 row lists must scroll inside 720p rather than clipping off the bottom");
            int fit1080 = FieldMenuPage.ComputeFitLines(1080f, 3);
            Assert.That(fit1080, Is.GreaterThan(fit720));
        }
    }
}
