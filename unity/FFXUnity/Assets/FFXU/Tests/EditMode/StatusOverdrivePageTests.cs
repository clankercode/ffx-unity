#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B162: EditMode tests for Triangle › Status and Overdrive wire codecs, model building,
    /// element/status mapping, look/compact classes, and Overdrive/Status input drivers.
    /// </summary>
    public sealed class StatusOverdrivePageTests
    {
        private sealed class FakeText : IStatusOverdriveText
        {
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string KernelName(int id) => id switch
            {
                0x8001 => "Strength +20%",
                0x8002 => "Firestrike",
                0x8003 => "Poisonproof",
                0x8004 => "Auto-Haste",
                0x3001 => "Spiral Cut",
                0x3010 => "Cheer",
                _ => $"k{id:x4}",
            };
            public string KernelHelp(int id) => id switch
            {
                0x3001 => "Strikes one enemy with a spinning slash.",
                0x3010 => "Raises party Strength.",
                _ => "",
            };
            public string Member(Snapshot? s, int index) => index switch
            {
                0 => "Tidus",
                1 => "Yuna",
                3 => "Kimahri",
                8 => "Valefor",
                9 => "Ifrit",
                _ => $"#{index}",
            };
            public string GearName(uint gearNameRec) => gearNameRec == 100 ? "Brotherhood" : (gearNameRec == 200 ? "Aegis Shield" : $"Gear#{gearNameRec}");
        }

        private static StatusPageState MakeStatusState()
        {
            var s = new StatusPageState
            {
                Update = 50,
                Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady
                    | StatusPageState.FlagHasWeapon | StatusPageState.FlagHasArmor,
                ChrId = 0,
                SubPage = -1,
                CtrlState = 4,
                MainMask = 0x42,
                Hp = 520, MaxHp = 572, BaseMaxHp = 520,
                Mp = 12, MaxMp = 12, BaseMaxMp = 12,
                TotalAp = 1234, ApTowardNext = 40, NextSlvTotalAp = 120, NextSlvRemaining = 80,
                SlvAvailable = 4, SlvSpent = 2,
                LimitMode = 1, LimitCharge = 100, LimitChargeMax = 100,
                MemberCount = 4,
                ElemStrike = 0x01, // Firestrike
                ElemAbsorb = 0x01, // Fire absorb
                ElemImmune = 0x02, // Ice immune
                ElemResist = 0x04, // Lightning resist
                ElemWeak = 0x08,   // Water weak
                AutoStatusTemp = 1 << 11, // Auto-Haste
                SosStatusTemp = 1 << 4,   // SOS Protect
                ActiveStatusPerm = 0x0008, // Poison active
                StatusResistExtra = 1 << 10, // Curse immune (0x102a)
                SkillLearned = 3, SkillTotal = 12,
                SpecialLearned = 2, SpecialTotal = 16,
                WhiteLearned = 1, WhiteTotal = 20,
                BlackLearned = 0, BlackTotal = 19,
                OverdriveLearned = 2, OverdriveTotal = 4,
                AutoAbilityCount = 4,
                ModeName = Encoding.UTF8.GetBytes("Comrade"),
                WeaponCaption = Encoding.UTF8.GetBytes("Weapon"),
                ArmorCaption = Encoding.UTF8.GetBytes("Armor"),
                NoneCaption = Encoding.UTF8.GetBytes("None"),
            };
            byte[] eff = { 18, 10, 5, 5, 10, 18, 10, 10 };
            byte[] bas = { 15, 10, 5, 5, 10, 18, 10, 10 };
            for (int i = 0; i < 8; i++) { s.EffectiveStats[i] = eff[i]; s.BaseStats[i] = bas[i]; }
            s.StatBoostPct[0] = 20;
            s.StatBoostPct[8] = 10;
            s.StatusResist[3] = 255; // Poisonproof
            s.StatusResist[14] = 50; // Dark Ward (50%)
            s.Weapon = new ItemsGearEntry
            {
                SlotId = 0, Flags = ItemsGearEntry.FlagOccupied | ItemsGearEntry.FlagEquipped,
                OwnerChr = 0, GearNameRec = 100, EquippedBy = 0, Slots = 4, Power = 16, Crit = 3,
                Ability0 = 0x8001, Ability1 = 0x8002, Ability2 = 0x00ff, Ability3 = 0x00ff,
            };
            s.Armor = new ItemsGearEntry
            {
                SlotId = 1, Flags = ItemsGearEntry.FlagOccupied | ItemsGearEntry.FlagArmor | ItemsGearEntry.FlagEquipped,
                OwnerChr = 0, GearNameRec = 200, EquippedBy = 0, Slots = 3,
                Ability0 = 0x8003, Ability1 = 0x8004, Ability2 = 0x00ff, Ability3 = 0x00ff,
            };
            s.StatusNames[0] = new StatusLocalizedName { Menu1Id = 0x1009, Text = Encoding.UTF8.GetBytes("Poison") };
            s.StatusNameCount = 1;
            return s;
        }

        private static OverdriveMenuState MakeOverdriveState(OverdriveFocus focus = OverdriveFocus.Bar)
        {
            var s = new OverdriveMenuState
            {
                Update = 100,
                Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                Focus = focus,
                ChrId = 0,
                CtrlState = focus == OverdriveFocus.Bar ? 3u : (focus == OverdriveFocus.ModesList ? 6u : 9u),
                MainMask = (1u << 21) | 2u,
                BarCursor = focus == OverdriveFocus.ModesList ? (sbyte)1 : (sbyte)0,
                SelectedMode = 0,
                LimitCharge = 60, LimitChargeMax = 100,
                ObtainedModes = (1u << 0) | (1u << 1) | (1u << 2) | (1u << 4),
                ListCursor = 0,
                ListTop = 0,
                ListVisibleRows = 7,
                ListTotal = 4,
                ModeCount = 5,
                LearnedModeCount = 4,
                TechCount = 2,
                MemberCount = 4,
                CategoryName = Encoding.UTF8.GetBytes("Swordplay"),
                Help = Encoding.UTF8.GetBytes("Select an Overdrive mode."),
            };
            s.BarLabels[0] = Encoding.UTF8.GetBytes("Overdrives");
            s.BarLabels[1] = Encoding.UTF8.GetBytes("Overdrive Modes");
            s.Modes[0] = new OverdriveModeRecord
            {
                ModeId = 0, Flags = OverdriveModeRecord.FlagLearned | OverdriveModeRecord.FlagSelected,
                GameListIndex = 0, Remaining = 0, Required = 0xffff,
                Name = Encoding.UTF8.GetBytes("Warrior"), Help = Encoding.UTF8.GetBytes("Charges on attack."),
            };
            s.Modes[1] = new OverdriveModeRecord
            {
                ModeId = 1, Flags = OverdriveModeRecord.FlagLearned | OverdriveModeRecord.FlagLearnable,
                GameListIndex = 1, Remaining = 0, Required = 100,
                Name = Encoding.UTF8.GetBytes("Comrade"), Help = Encoding.UTF8.GetBytes("Charges when allies take damage."),
            };
            s.Modes[2] = new OverdriveModeRecord
            {
                ModeId = 2, Flags = OverdriveModeRecord.FlagLearned | OverdriveModeRecord.FlagLearnable,
                GameListIndex = 2, Remaining = 0, Required = 150,
                Name = Encoding.UTF8.GetBytes("Stoic"), Help = Encoding.UTF8.GetBytes("Charges on taking damage."),
            };
            s.Modes[3] = new OverdriveModeRecord
            {
                ModeId = 3, Flags = OverdriveModeRecord.FlagLearnable,
                GameListIndex = -1, Remaining = 40, Required = 100,
                Name = Encoding.UTF8.GetBytes("Healer"), Help = Encoding.UTF8.GetBytes("Charges when healing allies."),
            };
            s.Modes[4] = new OverdriveModeRecord
            {
                ModeId = 4, Flags = OverdriveModeRecord.FlagLearned | OverdriveModeRecord.FlagLearnable,
                GameListIndex = 3, Remaining = 0, Required = 75,
                Name = Encoding.UTF8.GetBytes("Tactician"), Help = Encoding.UTF8.GetBytes("Charges on inflicting status."),
            };
            s.Techs[0] = new OverdriveTechRecord { Id = 0x3001, Kind = OverdriveTechRecord.KindCommand, Learned = 1 };
            s.Techs[1] = new OverdriveTechRecord { Id = 0, Kind = OverdriveTechRecord.KindGap, Learned = 0 };
            return s;
        }

        [Test]
        public void StatusWireRoundTripAndCorruptRejection()
        {
            var src = MakeStatusState();
            src.SubPage = 1;
            src.Flags |= StatusPageState.FlagInSubPage;
            src.SubCommands[0] = 0x3010;
            src.SubCommandCount = 1;
            byte[] wire = src.Encode();

            var dst = new StatusPageState();
            Assert.That(dst.Parse(wire, wire.Length), Is.True);
            Assert.That(dst.ChrId, Is.EqualTo(0));
            Assert.That(dst.MaxHp, Is.EqualTo(572u));
            Assert.That(dst.BaseMaxHp, Is.EqualTo(520u));
            Assert.That(dst.StatBoostPct[0], Is.EqualTo(20));
            Assert.That(dst.StatusResist[3], Is.EqualTo(255));
            Assert.That(dst.StatusResist[14], Is.EqualTo(50));
            Assert.That(dst.SubCommandCount, Is.EqualTo(1));
            Assert.That(dst.SubCommands[0], Is.EqualTo(0x3010));
            Assert.That(dst.Weapon.Ability0, Is.EqualTo(0x8001));
            Assert.That(dst.Armor.Ability1, Is.EqualTo(0x8004));
            Assert.That(Encoding.UTF8.GetString(dst.ModeName), Is.EqualTo("Comrade"));

            // Truncation & corruption checks
            for (int n = 0; n < wire.Length; n += 17)
                Assert.That(new StatusPageState().Parse(wire, n), Is.False, $"truncated at {n}");
            var bad = (byte[])wire.Clone();
            bad[0] = (byte)'X';
            Assert.That(new StatusPageState().Parse(bad, bad.Length), Is.False);
            var badCount = (byte[])wire.Clone();
            badCount[75] = 200; // sub_command_count > MaxSubCommands
            Assert.That(new StatusPageState().Parse(badCount, badCount.Length), Is.False);
        }

        [Test]
        public void OverdriveWireRoundTripAndCorruptRejection()
        {
            var src = MakeOverdriveState(OverdriveFocus.ModesList);
            byte[] wire = src.Encode();

            var dst = new OverdriveMenuState();
            Assert.That(dst.Parse(wire, wire.Length), Is.True);
            Assert.That(dst.Focus, Is.EqualTo(OverdriveFocus.ModesList));
            Assert.That(dst.ModeCount, Is.EqualTo(5));
            Assert.That(dst.LearnedModeCount, Is.EqualTo(4));
            Assert.That(dst.Modes[3].Remaining, Is.EqualTo(40));
            Assert.That(dst.Modes[3].Required, Is.EqualTo(100));
            Assert.That(dst.Modes[4].GameListIndex, Is.EqualTo(3));
            Assert.That(Encoding.UTF8.GetString(dst.Modes[1].Name), Is.EqualTo("Comrade"));
            Assert.That(dst.TechCount, Is.EqualTo(2));
            Assert.That(dst.Techs[0].Id, Is.EqualTo(0x3001));

            for (int n = 0; n < wire.Length; n += 13)
                Assert.That(new OverdriveMenuState().Parse(wire, n), Is.False, $"truncated at {n}");
            var bad = (byte[])wire.Clone();
            bad[3] = (byte)'Z';
            Assert.That(new OverdriveMenuState().Parse(bad, bad.Length), Is.False);
        }

        [Test]
        public void StatusModelBuildsStatsBonusesElementsStatusesGearAndAbilities()
        {
            var st = MakeStatusState();
            var model = new StatusPageModel();
            model.Build(st, null, new FakeText());

            Assert.That(model.Title, Is.EqualTo("Status  /  Tidus"));
            Assert.That(model.HpBonusText, Is.EqualTo("+52 (+10%)"));
            Assert.That(model.NextApText, Is.EqualTo("80"));
            Assert.That(model.LimitFull, Is.True);
            Assert.That(model.ModeName, Is.EqualTo("Comrade"));

            // Strength has +3 (+20%) bonus; Defence has none
            Assert.That(model.Stats[0].Effective, Is.EqualTo(18));
            Assert.That(model.Stats[0].BaseValue, Is.EqualTo(15));
            Assert.That(model.Stats[0].HasBonus, Is.True);
            Assert.That(model.Stats[0].BonusText, Is.EqualTo("+3 (+20%)"));
            Assert.That(model.Stats[1].HasBonus, Is.False);

            // Elements: Fire Strike+Absorb, Ice Immune, Lightning Half, Water Weak, Holy hidden (neutral)
            Assert.That(model.Elements.Count, Is.EqualTo(4));
            Assert.That(model.Elements[0].Affinity, Is.EqualTo(ElementAffinity.Absorb));
            Assert.That(model.Elements[0].Strike, Is.True);
            Assert.That(model.Elements[0].Label, Is.EqualTo("Strike · Absorb"));
            Assert.That(model.Elements[1].Affinity, Is.EqualTo(ElementAffinity.Immune));
            Assert.That(model.Elements[2].Affinity, Is.EqualTo(ElementAffinity.Resist));
            Assert.That(model.Elements[3].Affinity, Is.EqualTo(ElementAffinity.Weak));

            // Precedence check (ffx-battle/src/damage.rs): Weak > Absorb > Immune > Resist > Neutral
            Assert.That(StatusPageModel.ResolveElementAffinity(0x01, 0x01, 0x01, 0x01, 0), Is.EqualTo(ElementAffinity.Weak));
            Assert.That(StatusPageModel.ResolveElementAffinity(0x00, 0x01, 0x01, 0x01, 0), Is.EqualTo(ElementAffinity.Absorb));
            Assert.That(StatusPageModel.ResolveElementAffinity(0x00, 0x01, 0x01, 0x00, 0), Is.EqualTo(ElementAffinity.Immune));
            Assert.That(StatusPageModel.ResolveElementAffinity(0x00, 0x01, 0x00, 0x00, 0), Is.EqualTo(ElementAffinity.Resist));
            Assert.That(StatusPageModel.ResolveElementAffinity(0x00, 0x00, 0x00, 0x00, 0), Is.EqualTo(ElementAffinity.Neutral));

            // Statuses: Poison Active, Haste Auto, Protect SOS
            Assert.That(model.CurrentStatuses.Count, Is.EqualTo(3));
            Assert.That(model.CurrentStatuses[0].Name, Is.EqualTo("Poison"));
            Assert.That(model.CurrentStatuses[0].Tag, Is.EqualTo("Active"));
            Assert.That(model.CurrentStatuses[1].Tag, Is.EqualTo("Auto"));
            Assert.That(model.CurrentStatuses[2].Tag, Is.EqualTo("SOS"));

            // Immunities: Poison Immune, Darkness 50%, Curse Immune
            Assert.That(model.Immunities.Count, Is.EqualTo(3));
            Assert.That(model.Immunities[0].Name, Is.EqualTo("Poison"));
            Assert.That(model.Immunities[0].Tag, Is.EqualTo("Immune"));
            Assert.That(model.Immunities[1].Name, Is.EqualTo("Darkness"));
            Assert.That(model.Immunities[1].Tag, Is.EqualTo("50%"));
            Assert.That(model.Immunities[2].Name, Is.EqualTo("Curse"));

            // Gear
            Assert.That(model.Weapon.Name, Is.EqualTo("Brotherhood"));
            Assert.That(model.Weapon.AbilityCount, Is.EqualTo(2));
            Assert.That(model.Weapon.Abilities[0], Is.EqualTo("Strength +20%"));
            Assert.That(model.Armor.Name, Is.EqualTo("Aegis Shield"));
            Assert.That(model.Armor.Abilities[1], Is.EqualTo("Auto-Haste"));

            // Learned abilities summary
            Assert.That(model.AbilitiesSummary, Does.Contain("Skill 3/12"));
            Assert.That(model.AbilitiesSummary, Does.Contain("Overdrives 2/4"));
        }

        [Test]
        public void StatusAndOverdriveHandleAeonAndYunaCleanly()
        {
            var aeonSt = MakeStatusState();
            aeonSt.ChrId = 8;
            aeonSt.Flags |= StatusPageState.FlagIsAeon;
            var stModel = new StatusPageModel();
            stModel.Build(aeonSt, null, new FakeText());
            Assert.That(stModel.IsAeon, Is.True);
            Assert.That(stModel.ModeName, Is.EqualTo("—"));
            Assert.That(stModel.SlvText, Is.EqualTo("—"));

            var yunaOd = MakeOverdriveState(OverdriveFocus.OverdrivesList);
            yunaOd.ChrId = 1;
            yunaOd.Flags |= OverdriveMenuState.FlagIsYunaAeons;
            yunaOd.TechCount = 2;
            yunaOd.Techs[0] = new OverdriveTechRecord { Id = 8, Kind = OverdriveTechRecord.KindAeon, Learned = 1 };
            yunaOd.Techs[1] = new OverdriveTechRecord { Id = 9, Kind = OverdriveTechRecord.KindAeon, Learned = 1 };
            var odModel = new OverdrivePageModel();
            odModel.Build(yunaOd, null, new FakeText());
            Assert.That(odModel.Techs[0].Name, Is.EqualTo("Valefor"));
            Assert.That(odModel.Techs[1].Name, Is.EqualTo("Ifrit"));
            Assert.That(odModel.Modes[3].ProgressText, Is.EqualTo("60/100"));
            Assert.That(odModel.Modes[3].ProgressRatio, Is.EqualTo(0.6f).Within(0.01f));
        }

        [Test]
        public void StatusAndOverdrivePagesRespectClassicAndCompactClasses()
        {
            var root = new VisualElement();
            var status = new StatusPage(root, null);
            var st = MakeStatusState();
            status.RenderStagedForTest(st, null, new FakeText(), classic: true, compact: true);
            Assert.That(status.Open, Is.True);
            Assert.That(status.ClassicClassActive, Is.True);
            Assert.That(status.CompactClassActive, Is.True);
            Assert.That(status.StripHost, Is.Not.Null);

            status.RenderStagedForTest(st, null, new FakeText(), classic: false, compact: false);
            Assert.That(status.ClassicClassActive, Is.False);
            Assert.That(status.CompactClassActive, Is.False);

            // Sub-page detaches member strip
            st.SubPage = 0;
            st.Flags |= StatusPageState.FlagInSubPage;
            status.RenderStagedForTest(st, null, new FakeText(), classic: true, compact: false);
            Assert.That(status.StripHost, Is.Null);

            var overdrive = new OverdrivePage(root, null);
            var od = MakeOverdriveState(OverdriveFocus.ModesList);
            overdrive.RenderStagedForTest(od, null, new FakeText(), classic: true, compact: true);
            Assert.That(overdrive.Open, Is.True);
            Assert.That(overdrive.ClassicClassActive, Is.True);
            Assert.That(overdrive.CompactClassActive, Is.True);
            Assert.That(overdrive.StripHost, Is.Not.Null);
        }

        [Test]
        public void NextPageKeepsTheSubPageOnTheGamesInBetweenStates()
        {
            // lane B373 (owner report 2249, hiku19 ×3): Next Page walks TkMenuCtrlStatus 6 → 7 (opens page 1) → 8. The
            // record says "not in a sub-page" at 7, and the page drew the taller main body for that update: a bigger box
            // for a frame. The states between two pages (7/9/11/13, 15, 3 and back) keep the page last drawn.
            var root = new VisualElement();
            var status = new StatusPage(root, null);
            var st = MakeStatusState();
            st.CtrlState = 6; st.SubPage = 0; st.Flags |= StatusPageState.FlagInSubPage;
            status.RenderStagedForTest(st, null, new FakeText(), classic: false);
            var main = root.Q("status-main-body");
            var sub = root.Q("status-subpage-body");
            Assert.That(sub.style.display.value, Is.EqualTo(DisplayStyle.Flex), "page 0 is drawn");
            Assert.That(main.style.display.value, Is.EqualTo(DisplayStyle.None));

            foreach (uint between in new uint[] { 7, 15, 3 })
            {
                st.CtrlState = between; st.SubPage = -1;
                st.Flags &= unchecked((ushort)~(StatusPageState.FlagInSubPage | StatusPageState.FlagInputReady));
                status.RenderStagedForTest(st, null, new FakeText(), classic: false);
                Assert.That(main.style.display.value, Is.EqualTo(DisplayStyle.None), $"ctrl {between}: no main body");
                Assert.That(sub.style.display.value, Is.EqualTo(DisplayStyle.Flex), $"ctrl {between}: the sub-page stays");
            }

            st.CtrlState = 8; st.SubPage = 1; st.Flags |= StatusPageState.FlagInSubPage | StatusPageState.FlagInputReady;
            status.RenderStagedForTest(st, null, new FakeText(), classic: false);
            Assert.That(sub.style.display.value, Is.EqualTo(DisplayStyle.Flex), "page 1");

            // the game's main page (4) and a closed sub-page draw at once
            st.CtrlState = 4; st.SubPage = -1; st.Flags &= unchecked((ushort)~StatusPageState.FlagInSubPage);
            status.RenderStagedForTest(st, null, new FakeText(), classic: false);
            Assert.That(main.style.display.value, Is.EqualTo(DisplayStyle.Flex), "the main page at 4");
            Assert.That(sub.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void OverdriveKeepsItsBodyOnTheGamesInBetweenStates()
        {
            // lane B373 census: TkMenuCtrlLimit passes 4/5 → 6 (mode list) and 7/8 → 9 (overdrive list), 0-2 → 3 (bar)
            // with the sub-command bar's cursor still on the row picked, so the Transition focus keeps the same body.
            var root = new VisualElement();
            var page = new OverdrivePage(root, null);
            var modes = root.Q("overdrive-modes-grid");
            var techs = root.Q("overdrive-techs-grid");
            foreach (var (bar, steps, list, wantModes) in new[]
            {
                ((sbyte)1, new uint[] { 3, 4, 5 }, OverdriveFocus.ModesList, true),
                ((sbyte)0, new uint[] { 3, 7, 8 }, OverdriveFocus.OverdrivesList, false),
            })
            {
                var st = MakeOverdriveState(OverdriveFocus.Bar);
                st.BarCursor = bar;
                foreach (uint ctrl in steps)
                {
                    st.CtrlState = ctrl;
                    st.Focus = ctrl == 3 ? OverdriveFocus.Bar : OverdriveFocus.Transition;
                    page.RenderStagedForTest(st, null, new FakeText(), classic: false);
                    Assert.That(modes.style.display.value == DisplayStyle.Flex, Is.EqualTo(wantModes), $"bar {bar} ctrl {ctrl}");
                    Assert.That(techs.style.display.value == DisplayStyle.Flex, Is.EqualTo(!wantModes), $"bar {bar} ctrl {ctrl}");
                }
                st.CtrlState = wantModes ? 6u : 9u; st.Focus = list;
                page.RenderStagedForTest(st, null, new FakeText(), classic: false);
                Assert.That(modes.style.display.value == DisplayStyle.Flex, Is.EqualTo(wantModes), $"bar {bar} list");
                // cancel from the list: 2 (restart the bar window) → 3
                st.CtrlState = 2; st.Focus = OverdriveFocus.Transition;
                page.RenderStagedForTest(st, null, new FakeText(), classic: false);
                Assert.That(modes.style.display.value == DisplayStyle.Flex, Is.EqualTo(wantModes), $"bar {bar} ctrl 2");
            }
        }

        [Test]
        public void TheStatusPagesSettledStatesAreTheGamesWaits()
        {
            var st = MakeStatusState();
            foreach (uint c in new uint[] { 4, 6, 8, 10, 12, 14, 16 })
            {
                st.CtrlState = c;
                Assert.That(st.Settled, Is.True, $"TkMenuCtrlStatus waits at {c}");
            }
            foreach (uint c in new uint[] { 0, 1, 2, 3, 5, 7, 9, 11, 13, 15, 17, 18, 19 })
            {
                st.CtrlState = c;
                Assert.That(st.Settled, Is.False, $"TkMenuCtrlStatus passes through {c}");
            }
        }

        [Test]
        public void StatusPageHasNoFocusableControlUnderItsRightColumnOrAnywhereElse()
        {
            // The page is built once and afterwards only hidden (display: none), never removed. A ScrollView's own
            // scrollers are focusable by default, so with the focus left on, LeftArrow and Tab in the field could land
            // on controls the player never sees (B306, review of B301: --selftest-cloister-manual --devsave=7 failed
            // at Besaid Beach on them). The game's keys stay the game's: nothing under the right column, or anywhere
            // else on the page, takes focus, on the main page and on a sub-page.
            static string FocusableUnder(VisualElement root)
            {
                var leaked = new StringBuilder();
                void Visit(VisualElement el)
                {
                    if (el.focusable) leaked.Append(' ').Append(el.GetType().Name).Append('#').Append(el.name);
                    for (int i = 0; i < el.hierarchy.childCount; i++) Visit(el.hierarchy[i]);
                }
                Visit(root);
                return leaked.ToString();
            }

            var root = new VisualElement();
            var status = new StatusPage(root, null);
            var st = MakeStatusState();
            status.RenderStagedForTest(st, null, new FakeText(), classic: false, compact: false);
            var layer = root.Q("status-layer");
            var colRight = root.Q<ScrollView>("status-col-right");
            Assert.That(colRight, Is.Not.Null, "the Status page's right column is its ScrollView");
            Assert.That(FocusableUnder(colRight), Is.EqualTo(""), "focusable control(s) under the right column:");
            Assert.That(FocusableUnder(layer), Is.EqualTo(""), "focusable control(s) on the Status page:");

            st.SubPage = 0;
            st.Flags |= StatusPageState.FlagInSubPage;
            status.RenderStagedForTest(st, null, new FakeText(), classic: true, compact: true);
            Assert.That(FocusableUnder(layer), Is.EqualTo(""), "focusable control(s) on the Status sub-page:");
        }

        [Test]
        public void OverdriveDriverPlansExactTwoColTapsFromBarAndList()
        {
            // Grid step verification (2-column grid, 5 entries: rows (0,1), (2,3), (4))
            Assert.That(OverdriveDriver.StepTwoColGrid(0, 3, 5), Is.EqualTo(OverdriveDriver.ScanDown));
            Assert.That(OverdriveDriver.StepTwoColGrid(2, 3, 5), Is.EqualTo(OverdriveDriver.ScanRight));
            Assert.That(OverdriveDriver.StepTwoColGrid(3, 4, 5), Is.EqualTo(OverdriveDriver.ScanDown));
            Assert.That(OverdriveDriver.StepTwoColGrid(4, 1, 5), Is.EqualTo(OverdriveDriver.ScanUp));
            Assert.That(OverdriveDriver.StepTwoColGrid(1, 0, 5), Is.EqualTo(OverdriveDriver.ScanLeft));

            // Click learned mode at gameListIndex=3 (Tactician, modeId=4) starting from Bar cursor 0 (Overdrives):
            // Expect: Right (to tab 1) -> Confirm (enter ModesList) -> Down (0->2) -> Right (2->3) -> Confirm!
            var driver = new OverdriveDriver();
            var st = MakeOverdriveState(OverdriveFocus.Bar);
            st.BarCursor = 0;
            Assert.That(driver.ClickMode(3, 4, st, 10.0), Is.True);

            Assert.That(driver.NextScan(st, true, false, false, 10.0), Is.EqualTo(OverdriveDriver.ScanRight));
            st.Update += OverdriveDriver.SettleUpdates;
            st.BarCursor = 1;
            Assert.That(driver.NextScan(st, true, false, false, 10.2), Is.EqualTo(OverdriveDriver.ScanConfirm));

            st.Update += OverdriveDriver.SettleUpdates;
            st.Focus = OverdriveFocus.ModesList;
            st.ListCursor = 0;
            Assert.That(driver.NextScan(st, true, false, false, 10.4), Is.EqualTo(OverdriveDriver.ScanDown));

            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 2;
            Assert.That(driver.NextScan(st, true, false, false, 10.6), Is.EqualTo(OverdriveDriver.ScanRight));

            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 3;
            Assert.That(driver.NextScan(st, true, false, false, 10.8), Is.EqualTo(OverdriveDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void DriversRefuseUnlearnedFallbackAndYieldOnPlayerInput()
        {
            var odDriver = new OverdriveDriver();
            var od = MakeOverdriveState(OverdriveFocus.ModesList);
            // Unlearned index (-1) refused
            Assert.That(odDriver.ClickMode(-1, 3, od, 1.0), Is.False);
            // Fallback refused (B29)
            od.IsFallback = true;
            Assert.That(odDriver.ClickMode(1, 1, od, 1.0), Is.False);
            Assert.That(odDriver.RequestCancel(od, 1.0), Is.False);

            // Player manual input clears active goal immediately
            od.IsFallback = false;
            Assert.That(odDriver.ClickMode(2, 2, od, 1.0), Is.True);
            Assert.That(odDriver.Busy, Is.True);
            Assert.That(odDriver.NextScan(od, true, false, playerActed: true, 1.1), Is.EqualTo(0));
            Assert.That(odDriver.Busy, Is.False);

            // Clicking the already-equipped mode at the cursor finishes cleanly without buzzer/confirm
            od.ListCursor = 1;
            od.SelectedMode = 1;
            Assert.That(odDriver.ClickMode(1, 1, od, 2.0), Is.True);
            Assert.That(odDriver.NextScan(od, true, false, false, 2.0), Is.EqualTo(0));
            Assert.That(odDriver.Busy, Is.False);

            // StatusDriver refuses fallback
            var stDriver = new StatusDriver();
            var st = MakeStatusState();
            st.IsFallback = true;
            Assert.That(stDriver.RequestConfirm(st, 1.0), Is.False);
            Assert.That(stDriver.RequestCancel(st, 1.0), Is.False);
            st.IsFallback = false;
            Assert.That(stDriver.RequestConfirm(st, 1.0), Is.True);
            Assert.That(stDriver.NextScan(st, true, false, false), Is.EqualTo(StatusDriver.ScanConfirm));
        }

        [Test]
        public void DoubleOrFastClicksSendOneTapNotTwo()
        {
            // Status: a double click on "Abilities ›" (or Back) is one Confirm (or Cancel), never two: a second
            // Confirm on page 0 would close it and open page 1, a second Cancel in a sub-page would close Status.
            var stDriver = new StatusDriver();
            var st = MakeStatusState();
            Assert.That(stDriver.RequestConfirm(st, 1.0), Is.True);
            Assert.That(stDriver.RequestConfirm(st, 1.05), Is.False, "second click while the first is pending");
            Assert.That(stDriver.NextScan(st, true, false, false), Is.EqualTo(StatusDriver.ScanConfirm));
            Assert.That(stDriver.RequestConfirm(st, 1.2), Is.False, "second click while the tap settles");
            for (int i = 0; i < StatusDriver.SettleUpdates + 2; i++)
            {
                st.Update++;
                Assert.That(stDriver.NextScan(st, true, false, false), Is.EqualTo(0));
            }
            Assert.That(stDriver.RequestCancel(st, 1.6), Is.False, "fast click inside the hold");
            Assert.That(stDriver.RequestCancel(st, 1.0 + StatusDriver.CommitHoldSeconds + 0.01), Is.True);
            Assert.That(stDriver.NextScan(st, true, false, false), Is.EqualTo(StatusDriver.ScanCancel));

            // Overdrive: a slow double click on Back (the second after focus already left the list) is one Cancel,
            // not a second one that closes the Overdrive page.
            var odDriver = new OverdriveDriver();
            var od = MakeOverdriveState(OverdriveFocus.ModesList);
            Assert.That(odDriver.RequestCancel(od, 5.0), Is.True);
            Assert.That(odDriver.NextScan(od, true, false, false, 5.0), Is.EqualTo(OverdriveDriver.ScanCancel));
            od.Update += OverdriveDriver.SettleUpdates;
            od.Focus = OverdriveFocus.Bar;
            Assert.That(odDriver.RequestCancel(od, 5.3), Is.False, "second Back inside the hold");
            Assert.That(odDriver.NextScan(od, true, false, false, 5.3), Is.EqualTo(0));
            Assert.That(odDriver.RequestCancel(od, 5.0 + OverdriveDriver.CommitHoldSeconds + 0.01), Is.True);
            Assert.That(odDriver.NextScan(od, true, false, false, 6.1), Is.EqualTo(OverdriveDriver.ScanCancel));
        }

        [Test]
        public void OverdriveModesArrowNavigationFollowsSeventeenModeLayoutNotPackedGameGrid()
        {
            // Reproduces owner bug report 2026-12-13_1745_bika01:
            // Full 17-mode layout (2 columns): Stoic at display 0 (row 0, col 0; game 0),
            // Comrade at display 2 (row 1, col 0; game 1), Slayer at display 8 (row 4, col 0; game 2).
            var st = new OverdriveMenuState
            {
                Update = 100,
                Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                Focus = OverdriveFocus.ModesList,
                ChrId = 5,
                BarCursor = 1,
                SelectedMode = 2,
                ListCursor = 0,
                ListTotal = 3,
                ModeCount = 17,
                LearnedModeCount = 3,
            };
            byte[] order = { 2, 0, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            for (int i = 0; i < 17; i++)
            {
                sbyte gIdx = i == 0 ? (sbyte)0 : i == 2 ? (sbyte)1 : i == 8 ? (sbyte)2 : (sbyte)-1;
                byte flags = gIdx >= 0 ? OverdriveModeRecord.FlagLearned : OverdriveModeRecord.FlagLearnable;
                if (i == 0) flags |= OverdriveModeRecord.FlagSelected;
                st.Modes[i] = new OverdriveModeRecord
                {
                    ModeId = order[i],
                    Flags = flags,
                    GameListIndex = gIdx,
                    Required = 100,
                    Remaining = gIdx >= 0 ? (ushort)0 : (ushort)50,
                };
            }

            Assert.That(OverdrivePage.ShouldUseLayoutNav(st), Is.True);
            // Only active on ModesList for non-Aeon, non-fallback state.
            st.Focus = OverdriveFocus.Bar;
            Assert.That(OverdrivePage.ShouldUseLayoutNav(st), Is.False);
            st.Focus = OverdriveFocus.OverdrivesList;
            Assert.That(OverdrivePage.ShouldUseLayoutNav(st), Is.False);
            st.Focus = OverdriveFocus.ModesList;

            // Down from Stoic (0) -> Comrade (1), NOT Slayer (2); Right -> none (-1).
            Assert.That(OverdrivePage.ResolveLayoutMove(st, 0, MenuNavDirection.Down), Is.EqualTo(1));
            Assert.That(OverdrivePage.ResolveLayoutMove(st, 0, MenuNavDirection.Right), Is.EqualTo(-1));
            Assert.That(OverdrivePage.ResolveLayoutMove(st, 1, MenuNavDirection.Down), Is.EqualTo(2));
            Assert.That(OverdrivePage.ResolveLayoutMove(st, 2, MenuNavDirection.Up), Is.EqualTo(1));
            Assert.That(OverdrivePage.ResolveLayoutMove(st, 1, MenuNavDirection.Up), Is.EqualTo(0));

            // FocusMode drives LIMIT_WINDOW2 (0 -> 1 via Right, 1 -> 2 via Down) WITHOUT pressing Confirm.
            var root = new VisualElement();
            var page = new OverdrivePage(root, null);
            page.RenderStagedForTest(st, null, new FakeText(), classic: false);
            Assert.That(page.StepLayoutDirectionForTest(st, MenuNavDirection.Down, 10.0), Is.EqualTo(1));
            Assert.That(page.Driver.FocusedModeTarget, Is.EqualTo(1));
            Assert.That(page.Driver.NextScan(st, true, false, false, 10.0), Is.EqualTo(OverdriveDriver.ScanRight),
                "moving visually Down from Stoic to Comrade sends Right to LIMIT_WINDOW2");
            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 1;
            Assert.That(page.Driver.NextScan(st, true, false, false, 10.2), Is.EqualTo(0),
                "FocusMode stops at Comrade without sending Confirm");
            Assert.That(page.Driver.Busy, Is.False);

            // Chained rapid Down+Down from Stoic (0) walks all the way to Slayer (2).
            st.ListCursor = 0;
            Assert.That(page.StepLayoutDirectionForTest(st, MenuNavDirection.Down, 11.0), Is.EqualTo(1));
            Assert.That(page.StepLayoutDirectionForTest(st, MenuNavDirection.Down, 11.05), Is.EqualTo(2));
            Assert.That(page.Driver.FocusedModeTarget, Is.EqualTo(2));

            // Review fix (B293): Confirm pressed mid-walk (game cursor still on Stoic, FFXU lit on Slayer) is taken by
            // FFXU: the walk carries on to Slayer and confirms there, never on a mode the player didn't see lit.
            Assert.That(page.TakeConfirmDuringWalk(st, 11.1), Is.True);
            Assert.That(page.Driver.FocusedModeTarget, Is.EqualTo(-1), "the focus walk became a click-to-equip goal");
            Assert.That(page.Driver.Busy, Is.True);
            Assert.That(page.Driver.NextScan(st, true, false, false, 11.1), Is.EqualTo(OverdriveDriver.ScanDown),
                "no Confirm while the game cursor is still on Stoic");
            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 2;
            Assert.That(page.Driver.NextScan(st, true, false, false, 11.3), Is.EqualTo(OverdriveDriver.ScanConfirm),
                "Confirm lands on Slayer, the drawn highlight");

            // No walk in flight: the player's Confirm is left to the game.
            Assert.That(page.TakeConfirmDuringWalk(st, 12.0), Is.False);
        }

        [Test]
        public void ConfirmKeyActionsAreTheBoundConfirmAndEnter()
        {
            Assert.That(FFXU.Runtime.GameInput.IsConfirmKeyAction(FFXU.Runtime.GameInput.ConfirmAction), Is.True);
            Assert.That(FFXU.Runtime.GameInput.IsConfirmKeyAction(0x1c), Is.True, "Enter is the drivers' confirm tap");
            Assert.That(FFXU.Runtime.GameInput.IsConfirmKeyAction(0x2d), Is.False, "X is Back, not Confirm");
            Assert.That(FFXU.Runtime.GameInput.IsConfirmKeyAction(0x01), Is.False);
        }

        [Test]
        public void StatusPageSelfTestWaitPassesSlowBoxAndFailsStallOrStageLimit()
        {
            double stall = FFXU.Runtime.SelfTests.StatusPageSelfTest.StallSeconds;
            double stageLimit = FFXU.Runtime.SelfTests.StatusPageSelfTest.StageLimitSeconds;
            Assert.That(stall, Is.EqualTo(5.0).Within(1e-9));
            Assert.That(stageLimit, Is.InRange(30.0, 60.0));

            // 1. Busy box: updates tick slowly (every 2.5 s) for 25 s (well beyond the old 10 s limit) -> passes.
            var slow = new FFXU.Runtime.SelfTestProgress("StatusPage", stall) { Held = () => false };
            long update = 100;
            for (double t = 0.0; t <= 25.0; t += 2.5)
            {
                update++;
                Assert.That(
                    FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                        slow, t, 0.0, "open Status", update, stall, stageLimit, () => "Status page open"),
                    Is.False, $"slow progress at t={t:F1}s must not fail");
            }

            // 2. Real hang (frozen updates): fails at the 5 s no-progress stall limit and names the stage.
            var frozen = new FFXU.Runtime.SelfTestProgress("StatusPage", stall) { Held = () => false };
            Assert.That(
                FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                    frozen, 10.0, 10.0, "open Status", 500, stall, stageLimit, () => "Status page open"),
                Is.False);
            Assert.That(
                FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                    frozen, 14.9, 10.0, "open Status", 500, stall, stageLimit, () => "Status page open"),
                Is.False);
            Assert.That(
                FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                    frozen, 15.0, 10.0, "open Status", 500, stall, stageLimit, () => "Status page open"),
                Is.True, "no-progress hang must fail at 5 s");
            Assert.That(frozen.Message, Does.Contain("open Status"));
            Assert.That(frozen.Message, Does.Contain("stalled"));

            // 3. Real hang (updates keep ticking, menu never opens): fails at StageLimitSeconds and names the stage.
            var stuck = new FFXU.Runtime.SelfTestProgress("StatusPage", stall) { Held = () => false };
            long tick = 1;
            for (double t = 0.0; t < stageLimit; t += 1.0)
            {
                tick++;
                Assert.That(
                    FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                        stuck, t, 0.0, "open Triangle menu", tick, stall, stageLimit, () => "Triangle menu open"),
                    Is.False, $"should not fail before stage limit at t={t:F1}s");
            }
            tick++;
            Assert.That(
                FFXU.Runtime.SelfTests.StatusPageSelfTest.CheckStageWait(
                    stuck, stageLimit, 0.0, "open Triangle menu", tick, stall, stageLimit, () => "Triangle menu open"),
                Is.True, "stage limit must stop a ticking hang");
            Assert.That(stuck.Message, Does.Contain("open Triangle menu"));
        }

        [Test]
        public void OverdriveHoverShowsModeAndTechDescriptionsAndRestoresSelectedOnLeave()
        {
            var st = MakeOverdriveState(OverdriveFocus.ModesList);
            st.Modes[0].Name = Encoding.UTF8.GetBytes("Warrior");
            st.Modes[0].Help = Encoding.UTF8.GetBytes("Charges when character damages enemy.");
            st.Modes[1].Name = Encoding.UTF8.GetBytes("Comrade");
            st.Modes[1].Help = Encoding.UTF8.GetBytes("Charges when ally takes damage.");
            st.Modes[2].Name = Encoding.UTF8.GetBytes("Stoic");
            st.Modes[2].Help = Encoding.UTF8.GetBytes("Charges when character takes damage.");
            st.Modes[2].Flags = OverdriveModeRecord.FlagLearnable; // unlearned
            st.Modes[2].GameListIndex = -1;
            st.Modes[2].Required = 100;
            st.Modes[2].Remaining = 85; // 15/100
            st.ListCursor = 0; // Warrior focused

            var root = new VisualElement();
            var page = new OverdrivePage(root, null);
            var text = new FakeText();
            page.RenderStagedForTest(st, null, text, classic: false);

            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when character damages enemy."));

            // Hovering another learned mode shows its description immediately without driving the game.
            page.SetHoverModeForTest(1);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when ally takes damage."));
            Assert.That(page.Driver.Busy, Is.False);

            // Hovering an unlearned mode shows the same progress + description format a click shows.
            page.SetHoverModeForTest(2);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Stoic (15/100): Charges when character takes damage."));
            Assert.That(page.Driver.Busy, Is.False);

            // Moving off returns to the selected/focused mode's description.
            page.ClearHoverModeForTest();
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when character damages enemy."));

            // Overdrives (View) tab: hovering another learned technique previews its description; leaving restores focused.
            st.Focus = OverdriveFocus.OverdrivesList;
            st.BarCursor = 0;
            st.ListCursor = 0;
            st.TechCount = 2;
            st.Techs[0] = new OverdriveTechRecord { Id = 0x3001, Learned = 1, Kind = OverdriveTechRecord.KindCommand };
            st.Techs[1] = new OverdriveTechRecord { Id = 0x3010, Learned = 1, Kind = OverdriveTechRecord.KindCommand };
            page.RenderStagedForTest(st, null, text, classic: false);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Strikes one enemy with a spinning slash."));

            page.SetHoverTechForTest(1);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Raises party Strength."));
            Assert.That(page.Driver.Busy, Is.False);

            page.ClearHoverTechForTest();
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Strikes one enemy with a spinning slash."));
        }

        [Test]
        public void OverdriveHoverClearsOnClickScrollAndClose()
        {
            var st = MakeOverdriveState(OverdriveFocus.ModesList);
            st.Modes[0].Name = Encoding.UTF8.GetBytes("Warrior");
            st.Modes[0].Help = Encoding.UTF8.GetBytes("Charges when character damages enemy.");
            st.Modes[1].Name = Encoding.UTF8.GetBytes("Comrade");
            st.Modes[1].Help = Encoding.UTF8.GetBytes("Charges when ally takes damage.");
            st.ListCursor = 0;

            var root = new VisualElement();
            var page = new OverdrivePage(root, null);
            var text = new FakeText();
            page.SetFitLinesForTest(1, 1); // make mode grid scrollable
            page.RenderStagedForTest(st, null, text, classic: false);

            // Scrolling clears hover and restores selected mode's help.
            page.SetHoverModeForTest(1);
            Assert.That(page.HoveredModeIdForTest, Is.GreaterThanOrEqualTo(0));
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when ally takes damage."));
            page.ScrollForTest(1);
            Assert.That(page.HoveredModeIdForTest, Is.EqualTo(-1), "scrolling must clear hovered mode");
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when character damages enemy."));

            // Clicking a learned mode clears hover and restores selected mode's help.
            page.SetHoverModeForTest(1);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when ally takes damage."));
            page.ClickModeForTest(st.Modes[0].GameListIndex, st.Modes[0].ModeId);
            Assert.That(page.HoveredModeIdForTest, Is.EqualTo(-1), "clicking a mode must clear hover");
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Charges when character damages enemy."));

            // Closing the page clears hover.
            page.SetHoverModeForTest(1);
            page.Show(false);
            Assert.That(page.HoveredModeIdForTest, Is.EqualTo(-1));
        }

        [Test]
        public void AModeClickWalkFromTheBar_OneCursorSoundPerWalk()
        {
            // Lane B476: one click is one move of the player's: the bar step, the confirm into the list and the
            // list's own steps are one walk, so only its first direction tap sounds.
            var driver = new OverdriveDriver();
            var st = MakeOverdriveState(OverdriveFocus.Bar);
            st.BarCursor = 0;
            var rule = new CursorSoundWalkRule();
            rule.Begin();
            Assert.That(driver.ClickMode(3, 4, st, 10.0), Is.True);
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 10.0, out bool q1), q1), Is.EqualTo(OverdriveDriver.ScanRight));
            st.Update += OverdriveDriver.SettleUpdates;
            st.BarCursor = 1;
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 10.2, out bool q2), q2), Is.EqualTo(OverdriveDriver.ScanConfirm));
            st.Update += OverdriveDriver.SettleUpdates;
            st.Focus = OverdriveFocus.ModesList;
            st.ListCursor = 0;
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 10.4, out bool q3), q3), Is.EqualTo(OverdriveDriver.ScanDown));
            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 2;
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 10.6, out bool q4), q4), Is.EqualTo(OverdriveDriver.ScanRight));
            st.Update += OverdriveDriver.SettleUpdates;
            st.ListCursor = 3;
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 10.8, out bool q5), q5), Is.EqualTo(OverdriveDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("StatusOverdrivePageTests.AModeClickWalkFromTheBar_OneCursorSoundPerWalk");
        }

    }
}
