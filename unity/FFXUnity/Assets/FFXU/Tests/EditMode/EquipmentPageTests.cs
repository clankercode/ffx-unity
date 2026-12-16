#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B153 (equipment-page): EditMode coverage for <see cref="EquipmentState"/> wire round-trip,
    /// <see cref="EquipmentModel"/> (slot summaries, B80 <see cref="GearCompareModel"/> abilities/stats/formula,
    /// worn-by-other badges, celestial weapons, armour unequip, stat preview deltas, hover preview override,
    /// long-list scroll window, HP/MP confirmation dialog), <see cref="EquipmentDriver"/> cursor/slot/member/dialog
    /// taps + B29 gating, and <see cref="EquipmentPage"/> staged UI rendering in both looks.
    /// </summary>
    public sealed class EquipmentPageTests
    {
        private sealed class FakeText : IEquipmentTextResolver
        {
            private readonly Dictionary<int, string> _kernel = new Dictionary<int, string>
            {
                { 0x8001, "HP +20%" },
                { 0x8002, "Strength +10%" },
                { 0x8003, "Break Damage Limit" },
                { 0x8004, "Triple Overdrive" },
                { 0x8005, "Evade & Counter" },
                { 0x8006, "Magic Counter" },
                { 0x8007, "Auto-Haste" },
                { 0x8008, "Auto-Protect" },
            };
            private readonly Dictionary<long, string> _gear = new Dictionary<long, string>
            {
                { 101, "Brotherhood" },
                { 102, "Caladbolg" },
                { 103, "Longsword" },
                { 201, "Aegis Shield" },
                { 202, "Tetra Shield" },
                { 203, "Bucker" },
            };
            private static readonly string[] Members = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour" };

            public string Kernel(int id) => _kernel.TryGetValue(id, out string s) ? s : $"k{id:x4}";
            public string GearName(long record) => _gear.TryGetValue(record, out string s) ? s : $"Gear#{record}";
            public string Member(int index) => (uint)index < (uint)Members.Length ? Members[index] : $"#{index}";
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static EquipmentGear MakeGear(
            ushort slotId,
            uint nameRec,
            byte owner,
            byte equippedBy,
            bool armor,
            byte slots,
            ushort a0 = 0xff, ushort a1 = 0xff, ushort a2 = 0xff, ushort a3 = 0xff,
            byte power = 16, byte crit = 3, byte formula = 1,
            bool celestial = false, bool unequip = false,
            int previewHp = 1200, int previewMp = 120,
            byte s0 = 20, byte s1 = 15, byte s2 = 10, byte s3 = 10, byte s4 = 18, byte s5 = 17, byte s6 = 12, byte s7 = 11)
        {
            byte flags = EquipmentGear.FlagValid;
            if (armor) flags |= EquipmentGear.FlagIsArmor;
            if (unequip) flags |= EquipmentGear.FlagUnequip;
            if (celestial) flags |= EquipmentGear.FlagCelestial;
            if (!unequip && equippedBy != 0xff)
                flags |= equippedBy == owner ? EquipmentGear.FlagEquippedByCurrent : EquipmentGear.FlagEquippedByOther;
            var g = new EquipmentGear
            {
                SlotId = slotId,
                EntryFlags = flags,
                EquipFlags = celestial ? (byte)0x04 : (byte)0x00, // TkFindLegendWeapon: +3 & 4
                GearNameRec = nameRec,
                OwnerChr = owner,
                EquippedBy = equippedBy,
                Formula = formula,
                Power = power,
                Crit = crit,
                Slots = slots,
                Ability0 = a0,
                Ability1 = a1,
                Ability2 = a2,
                Ability3 = a3,
                PreviewMaxHp = previewHp,
                PreviewMaxMp = previewMp,
            };
            g.SetPreviewStats(s0, s1, s2, s3, s4, s5, s6, s7);
            return g;
        }

        private static EquipmentState MakeState(bool listOpen = true, byte altMode = 0, short cursor = 1)
        {
            var wornW = MakeGear(0x5000, 101, 0, 0, armor: false, slots: 4, a0: 0x8002, a1: 0x8005, power: 16, crit: 3, formula: 1,
                previewHp: 1200, previewMp: 120, s0: 22);
            var celestialW = MakeGear(0x5001, 102, 0, 0xff, armor: false, slots: 4, a0: 0x8003, a1: 0x8004, a2: 0x8005, a3: 0x8006,
                power: 20, crit: 10, formula: 0x11, celestial: true,
                previewHp: 1200, previewMp: 120, s0: 20);
            var otherW = MakeGear(0x5002, 103, 0, 2, armor: false, slots: 3, a0: 0x8002, power: 14, crit: 3, formula: 1,
                previewHp: 1200, previewMp: 120, s0: 22);
            var wornA = MakeGear(0x5003, 201, 0, 0, armor: true, slots: 4, a0: 0x8001, a1: 0x8007, power: 0, crit: 0, formula: 0,
                previewHp: 1200, previewMp: 120, s0: 22);
            var altA = MakeGear(0x5004, 202, 0, 0xff, armor: true, slots: 4, a0: 0x8007, a1: 0x8008, power: 0, crit: 0, formula: 0,
                previewHp: 1000, previewMp: 120, s0: 22);
            var unequipA = MakeGear(0xffff, 0, 0, 0xff, armor: true, slots: 0, unequip: true,
                previewHp: 1000, previewMp: 120, s0: 22);

            var s = new EquipmentState
            {
                Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagInputReady
                    | (listOpen ? EquipmentState.FlagListOpen : EquipmentState.FlagCanSwitchMember)),
                Update = 10,
                CtrlState = listOpen ? 19u : 10u,
                CurrentPlayer = 0,
                PlayerPos = 0,
                PlayerCount = 3,
                AltMode = altMode,
                ListCursor = listOpen ? cursor : (short)-1,
                ListFirst = 0,
                ListVisible = 5,
                EquipUsed = 6,
                EquipMax = 200,
                WeaponCount = 3,
                ArmourCount = 2,
                Hp = 1150,
                MaxHp = 1200,
                Mp = 100,
                MaxMp = 120,
                WornWeapon = wornW,
                WornArmour = wornA,
                Help = Encoding.UTF8.GetBytes("Choose equipment to wear."),
            };
            s.Players[0] = 0; s.Players[1] = 1; s.Players[2] = 2;
            byte[] st = { 22, 15, 10, 10, 18, 17, 12, 11 };
            Array.Copy(st, s.Stats, 8);
            if (altMode == 0)
            {
                s.Entries.Add(wornW);
                s.Entries.Add(celestialW);
                s.Entries.Add(otherW);
            }
            else
            {
                s.Entries.Add(wornA);
                s.Entries.Add(altA);
                s.Entries.Add(unequipA);
            }
            s.ListCount = (ushort)s.Entries.Count;
            return s;
        }

        [Test]
        public void WireEncodeAndParseRoundTripsAllFieldsAndRejectsTruncated()
        {
            var src = MakeState(listOpen: true, altMode: 0, cursor: 1);
            src.Flags |= EquipmentState.FlagDialogOpen | EquipmentState.FlagDialogYesNo;
            src.DialogCursor = 0;
            src.DialogText = Encoding.UTF8.GetBytes("Max HP will drop. Equip anyway?");
            src.DialogYes = Encoding.UTF8.GetBytes("Yes");
            src.DialogNo = Encoding.UTF8.GetBytes("No");

            byte[] wire = src.Encode();
            var dst = new EquipmentState();
            Assert.That(dst.Parse(wire, wire.Length), Is.True);
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.ListOpen, Is.True);
            Assert.That(dst.DialogOpen, Is.True);
            Assert.That(dst.CurrentPlayer, Is.EqualTo(0));
            Assert.That(dst.PlayerCount, Is.EqualTo(3));
            Assert.That(dst.ListCursor, Is.EqualTo(1));
            Assert.That(dst.MaxHp, Is.EqualTo(1200));
            Assert.That(dst.WornWeapon.GearNameRec, Is.EqualTo(101u));
            Assert.That(dst.WornArmour.GearNameRec, Is.EqualTo(201u));
            Assert.That(dst.Entries.Count, Is.EqualTo(3));
            Assert.That(dst.Entries[1].IsCelestial, Is.True);
            Assert.That(dst.Entries[2].EquippedByOther, Is.True);
            Assert.That(dst.Entries[2].EquippedBy, Is.EqualTo(2));
            Assert.That(Encoding.UTF8.GetString(dst.Help), Is.EqualTo("Choose equipment to wear."));
            Assert.That(Encoding.UTF8.GetString(dst.DialogText), Is.EqualTo("Max HP will drop. Equip anyway?"));

            Assert.That(dst.Parse(wire, wire.Length - 1), Is.False);
            wire[0] = (byte)'X';
            Assert.That(dst.Parse(wire, wire.Length), Is.False);
        }

        [Test]
        public void ModelNamesWeaponAndArmourWithAbilitiesEmptySlotsAndB80Compare()
        {
            var s = MakeState(listOpen: true, altMode: 0, cursor: 1); // Caladbolg selected vs Brotherhood worn
            var m = new EquipmentModel();
            var text = new FakeText();
            m.Build(s, text);

            Assert.That(m.Visible, Is.True);
            Assert.That(m.WeaponSlot.GearName, Is.EqualTo("Brotherhood"));
            Assert.That(m.ArmourSlot.GearName, Is.EqualTo("Aegis Shield")); // Armour is properly named, never "#N"
            Assert.That(m.WeaponSlot.CellTexts[0], Is.EqualTo("Strength +10%"));
            Assert.That(m.WeaponSlot.CellTexts[1], Is.EqualTo("Evade & Counter"));
            Assert.That(m.WeaponSlot.CellKinds[2], Is.EqualTo(EquipmentSlotCellKind.EmptySlot));
            Assert.That(m.WeaponSlot.CellKinds[3], Is.EqualTo(EquipmentSlotCellKind.EmptySlot));

            // B80 GearCompareModel checks: Brotherhood (Str+10%, Evade&Counter, empty, empty) vs Caladbolg (BDL, TripleOD, Evade&Counter, MagicCounter)
            Assert.That(m.CompareVisible, Is.True);
            Assert.That(m.Compare.OnWorn, Is.False);
            Assert.That(m.Compare.Worn[0].Mark, Is.EqualTo(GearCompareModel.Mark.Dropped));   // Str +10% dropped
            Assert.That(m.Compare.Worn[1].Mark, Is.EqualTo(GearCompareModel.Mark.Kept));      // Evade & Counter kept
            Assert.That(m.Compare.Worn[2].Mark, Is.EqualTo(GearCompareModel.Mark.EmptySlot));
            Assert.That(m.Compare.Selected[0].Mark, Is.EqualTo(GearCompareModel.Mark.Added)); // BDL added
            Assert.That(m.Compare.Selected[1].Mark, Is.EqualTo(GearCompareModel.Mark.Added)); // Triple OD added
            Assert.That(m.Compare.Selected[2].Mark, Is.EqualTo(GearCompareModel.Mark.Kept));  // Evade & Counter kept
            Assert.That(m.Compare.Selected[3].Mark, Is.EqualTo(GearCompareModel.Mark.Added)); // Magic Counter added
            Assert.That(m.Compare.PowerDiffers, Is.True);
            Assert.That(m.Compare.CritDiffers, Is.True);
            Assert.That(m.Compare.StatsUp, Is.True);
            Assert.That(m.CompareStatsText, Does.Contain("Power  16 → 20").And.Contain("Crit  3 → 10"));
            Assert.That(m.CompareFormulaText, Is.EqualTo("Stronger at full HP"));
            Assert.That(m.CompareOwnerBadge, Is.EqualTo("Celestial Weapon"));

            // Stat preview delta: Strength 22 -> 20 (down because Brotherhood's Str +10% is dropped)
            Assert.That(m.StatRows[2].Label, Is.EqualTo("Strength"));
            Assert.That(m.StatRows[2].Current, Is.EqualTo(22));
            Assert.That(m.StatRows[2].Preview, Is.EqualTo(20));
            Assert.That(m.StatRows[2].Sign, Is.EqualTo(-1));

            // Worn-by-another-member row is badged with Auron's name.
            Assert.That(m.VisibleRows[0].BadgeKind, Is.EqualTo(EquipmentBadgeKind.Equipped));
            Assert.That(m.VisibleRows[1].BadgeKind, Is.EqualTo(EquipmentBadgeKind.Celestial));
            Assert.That(m.VisibleRows[2].BadgeKind, Is.EqualTo(EquipmentBadgeKind.OtherMember));
            Assert.That(m.VisibleRows[2].Badge, Is.EqualTo("Auron"));
        }

        [Test]
        public void HoverOverridesCompareAndStatsWithoutMovingGameCursor()
        {
            var s = MakeState(listOpen: true, altMode: 0, cursor: 0); // game cursor on Brotherhood (worn)
            var m = new EquipmentModel();
            var text = new FakeText();

            m.Build(s, text, hoveredIndex: -1);
            Assert.That(m.Compare.OnWorn, Is.True);
            Assert.That(m.InspectIsHover, Is.False);

            // Hover row 2 (Longsword, worn by Auron): compare updates to Longsword while game cursor stays on 0.
            m.Build(s, text, hoveredIndex: 2);
            Assert.That(m.ListCursor, Is.EqualTo(0));
            Assert.That(m.InspectIndex, Is.EqualTo(2));
            Assert.That(m.InspectIsHover, Is.True);
            Assert.That(m.Compare.OnWorn, Is.False);
            Assert.That(m.CompareSelectedName, Is.EqualTo("Longsword"));
            Assert.That(m.CompareOwnerBadge, Is.EqualTo("Worn by Auron (swap)"));
        }

        [Test]
        public void ArmourUnequipRowMarksAllWornAbilitiesDroppedAndShowsHpDropPreview()
        {
            var s = MakeState(listOpen: true, altMode: 1, cursor: 2); // Unequip armour row
            var m = new EquipmentModel();
            m.Build(s, new FakeText());

            Assert.That(m.VisibleRows[2].IsUnequip, Is.True);
            Assert.That(m.CompareVisible, Is.True);
            Assert.That(m.Compare.OnWorn, Is.False);
            Assert.That(m.CompareSelectedName, Is.EqualTo("(None — Unequip)"));
            Assert.That(m.Compare.Worn[0].Mark, Is.EqualTo(GearCompareModel.Mark.Dropped));
            Assert.That(m.Compare.Worn[1].Mark, Is.EqualTo(GearCompareModel.Mark.Dropped));
            Assert.That(m.StatRows[0].Current, Is.EqualTo(1200));
            Assert.That(m.StatRows[0].Preview, Is.EqualTo(1000));
            Assert.That(m.StatRows[0].Sign, Is.EqualTo(-1));

            // Conversely, equipping armour onto an empty worn slot marks all new abilities Added (+).
            s.WornArmour = default;
            s.ListCursor = 1; // altA (Auto-Haste, Auto-Protect)
            m.Build(s, new FakeText());
            Assert.That(m.CompareVisible, Is.True);
            Assert.That(m.Compare.OnWorn, Is.False);
            Assert.That(m.CompareWornName, Is.EqualTo("(None)"));
            Assert.That(m.Compare.Selected[0].Mark, Is.EqualTo(GearCompareModel.Mark.Added));
            Assert.That(m.Compare.Selected[1].Mark, Is.EqualTo(GearCompareModel.Mark.Added));
        }

        [Test]
        public void LongListScrollsAroundCursorAndSupportsWheelOffset()
        {
            var s = MakeState(listOpen: true, altMode: 0, cursor: 10);
            s.Entries.Clear();
            for (int i = 0; i < 18; i++)
                s.Entries.Add(MakeGear((ushort)(0x5000 + i), 103, 0, i == 0 ? (byte)0 : (byte)0xff, false, 2));
            s.ListCount = 18;
            s.ListFirst = 6;

            var m = new EquipmentModel();
            m.Build(s, new FakeText());
            Assert.That(m.VisibleRows.Count, Is.EqualTo(EquipmentModel.MaxVisibleRows));
            Assert.That(m.WindowBase, Is.EqualTo(6));
            Assert.That(m.AboveCount, Is.EqualTo(6));
            Assert.That(m.BelowCount, Is.EqualTo(18 - 6 - EquipmentModel.MaxVisibleRows));

            // Explicit scroll offset to top.
            m.Build(s, new FakeText(), hoveredIndex: -1, scrollOffset: 0);
            Assert.That(m.WindowBase, Is.EqualTo(0));
            Assert.That(m.AboveCount, Is.EqualTo(0));
            Assert.That(m.BelowCount, Is.EqualTo(18 - EquipmentModel.MaxVisibleRows));
        }

        [Test]
        public void DriverWalksNonWrappingGearListAndConfirmsOnTarget()
        {
            Assert.That(EquipmentDriver.ListStep(0, 3, 10, 0, 5), Is.EqualTo(EquipmentDriver.ScanDown));
            Assert.That(EquipmentDriver.ListStep(3, 1, 10, 0, 5), Is.EqualTo(EquipmentDriver.ScanUp));
            Assert.That(EquipmentDriver.ListStep(0, 8, 15, 0, 5), Is.EqualTo(EquipmentDriver.ScanR2));
            Assert.That(EquipmentDriver.ListStep(10, 2, 15, 6, 5), Is.EqualTo(EquipmentDriver.ScanL2));
            Assert.That(EquipmentDriver.ListStep(4, 4, 10, 0, 5), Is.EqualTo(0));

            var driver = new EquipmentDriver();
            var s = MakeState(listOpen: true, altMode: 0, cursor: 0);
            uint upd = 10;
            Assert.That(driver.ClickGearRow(2, s, 1.0), Is.True);

            // Step 1: cursor 0 -> Down
            s.Update = upd;
            Assert.That(driver.NextScan(s, true, false, false, 1.0), Is.EqualTo(EquipmentDriver.ScanDown));
            // Settle gate blocks immediate next call.
            s.Update = upd + 1;
            Assert.That(driver.NextScan(s, true, false, false, 1.02), Is.EqualTo(0));
            // Game moved cursor to 1.
            upd += EquipmentDriver.SettleUpdates;
            s.Update = upd;
            s.ListCursor = 1;
            Assert.That(driver.NextScan(s, true, false, false, 1.1), Is.EqualTo(EquipmentDriver.ScanDown));
            // Game moved cursor to 2 -> Confirm!
            upd += EquipmentDriver.SettleUpdates;
            s.Update = upd;
            s.ListCursor = 2;
            Assert.That(driver.NextScan(s, true, false, false, 1.2), Is.EqualTo(EquipmentDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
        }
        [Test]
        public void DriverWalksNonWrappingGearListAndConfirmsOnTarget_OneCursorSoundPerWalk()
        {
        var rule = new CursorSoundWalkRule();
            Assert.That(EquipmentDriver.ListStep(0, 3, 10, 0, 5), Is.EqualTo(EquipmentDriver.ScanDown));
            Assert.That(EquipmentDriver.ListStep(3, 1, 10, 0, 5), Is.EqualTo(EquipmentDriver.ScanUp));
            Assert.That(EquipmentDriver.ListStep(0, 8, 15, 0, 5), Is.EqualTo(EquipmentDriver.ScanR2));
            Assert.That(EquipmentDriver.ListStep(10, 2, 15, 6, 5), Is.EqualTo(EquipmentDriver.ScanL2));
            Assert.That(EquipmentDriver.ListStep(4, 4, 10, 0, 5), Is.EqualTo(0));

            var driver = new EquipmentDriver();
            var s = MakeState(listOpen: true, altMode: 0, cursor: 0);
            uint upd = 10;
            Assert.That(driver.ClickGearRow(2, s, 1.0), Is.True);

            // Step 1: cursor 0 -> Down
            s.Update = upd;
            Assert.That(rule.Tap(driver.NextScan(s, true, false, false, 1.0, out bool q1), q1), Is.EqualTo(EquipmentDriver.ScanDown));
            // Settle gate blocks immediate next call.
            s.Update = upd + 1;
            Assert.That(rule.Tap(driver.NextScan(s, true, false, false, 1.02, out bool q2), q2), Is.EqualTo(0));
            // Game moved cursor to 1.
            upd += EquipmentDriver.SettleUpdates;
            s.Update = upd;
            s.ListCursor = 1;
            Assert.That(rule.Tap(driver.NextScan(s, true, false, false, 1.1, out bool q3), q3), Is.EqualTo(EquipmentDriver.ScanDown));
            // Game moved cursor to 2 -> Confirm!
            upd += EquipmentDriver.SettleUpdates;
            s.Update = upd;
            s.ListCursor = 2;
            Assert.That(rule.Tap(driver.NextScan(s, true, false, false, 1.2, out bool q4), q4), Is.EqualTo(EquipmentDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("EquipmentPageTests.cs.DriverWalksNonWrappingGearListAndConfirmsOnTarget");
        }


        [Test]
        public void DriverSwitchesMembersWithShortestWrapAwareShouldersAndCancelsOpenListFirst()
        {
            Assert.That(EquipmentDriver.MemberStep(0, 1, 7), Is.EqualTo(EquipmentDriver.ScanR1));
            Assert.That(EquipmentDriver.MemberStep(0, 6, 7), Is.EqualTo(EquipmentDriver.ScanL1));
            Assert.That(EquipmentDriver.MemberDistance(0, 6, 7), Is.EqualTo(1));

            var driver = new EquipmentDriver();
            var s = MakeState(listOpen: true, altMode: 0, cursor: 0);
            Assert.That(driver.ClickMember(2, s, 1.0), Is.True);

            // List is open -> Cancel first.
            Assert.That(driver.NextScan(s, true, false, false, 1.0), Is.EqualTo(EquipmentDriver.ScanCancel));
            // Game closed list and entered state 10 (CanSwitchMember).
            s.Update += EquipmentDriver.SettleUpdates;
            s.Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagInputReady | EquipmentState.FlagCanSwitchMember);
            s.CtrlState = 10;
            // Shortest from pos 0 to pos 2 in 3 members is 1 tap of L1!
            Assert.That(driver.NextScan(s, true, false, false, 1.1), Is.EqualTo(EquipmentDriver.ScanL1));
            s.Update += EquipmentDriver.SettleUpdates;
            s.PlayerPos = 2;
            Assert.That(driver.NextScan(s, true, false, false, 1.2), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void DriverRespectsB29GatingScrollingAndAnswersDialog()
        {
            var driver = new EquipmentDriver();
            var s = MakeState(listOpen: true, altMode: 0, cursor: 0);
            Assert.That(driver.ClickGearRow(1, s, 1.0), Is.True);

            // Scrolling pauses without clearing.
            s.Flags |= EquipmentState.FlagListScrolling;
            Assert.That(driver.NextScan(s, true, false, false, 1.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.True);

            // Blocked / playerActed / closed immediately clears (B29).
            s.Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagListOpen | EquipmentState.FlagInputReady);
            Assert.That(driver.NextScan(s, equipMenuOpen: false, blocked: false, playerActed: false, 1.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            // Dialog Yes walks cursor from No(1) to Yes(0) then Confirms.
            s.Flags |= EquipmentState.FlagDialogOpen | EquipmentState.FlagDialogYesNo;
            s.CtrlState = 22;
            s.DialogCursor = 1;
            Assert.That(driver.AnswerDialog(true, s, 2.0), Is.True);
            Assert.That(driver.NextScan(s, true, false, false, 2.0), Is.EqualTo(EquipmentDriver.ScanUp));
            s.Update += EquipmentDriver.SettleUpdates;
            s.DialogCursor = 0;
            Assert.That(driver.NextScan(s, true, false, false, 2.1), Is.EqualTo(EquipmentDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void HpDropDialogStacksYesOverNoOnTheRight()
        {
            // B163: the game's yes/no window (the same record the shop reads) stacks Yes over No.
            var root = new VisualElement();
            var page = new EquipmentPage(root, null);
            var s = MakeState(listOpen: true, altMode: 0, cursor: 1);
            s.Flags |= EquipmentState.FlagDialogOpen | EquipmentState.FlagDialogYesNo;
            s.DialogCursor = 1;
            s.DialogText = Encoding.UTF8.GetBytes("Max HP will drop. Equip anyway?");
            s.DialogYes = Encoding.UTF8.GetBytes("Yes");
            s.DialogNo = Encoding.UTF8.GetBytes("No");
            page.RenderStagedForTest(s, new FakeText(), classic: false);

            var yes = page.DialogButton(true);
            var no = page.DialogButton(false);
            var row = yes.parent;
            Assert.That(no.parent, Is.SameAs(row));
            Assert.That(row.IndexOf(yes), Is.LessThan(row.IndexOf(no)));
            Assert.That(row.style.flexDirection.value, Is.EqualTo(FlexDirection.Column));
            Assert.That(row.style.alignItems.value, Is.EqualTo(Align.FlexEnd));
            Assert.That(no.ClassListContains("equip-dialog-btn-selected"), Is.True);
            Assert.That(yes.ClassListContains("equip-dialog-btn-selected"), Is.False);
        }

        [Test]
        public void PageRendersStagedStateInRemasteredAndClassicLooks()
        {
            var root = new VisualElement();
            var page = new EquipmentPage(root, null);
            var s = MakeState(listOpen: true, altMode: 0, cursor: 1);
            var text = new FakeText();

            page.RenderStagedForTest(s, text, classic: false);
            Assert.That(page.Open, Is.True);
            Assert.That(page.ClassicClassActive, Is.False);
            Assert.That(page.Model.CompareSelectedName, Is.EqualTo("Caladbolg"));
            Assert.That(page.Model.ArmourSlot.GearName, Is.EqualTo("Aegis Shield"));

            page.RenderStagedForTest(s, text, classic: true);
            Assert.That(page.ClassicClassActive, Is.True);

            page.Show(false);
            Assert.That(page.Open, Is.False);
            page.Dispose();
        }

        [Test]
        public void PreviewReleasesAcrossTwentyOpensPausesWhenBlockedAndIsolatesStage()
        {
            var root = new VisualElement();
            using var page = new EquipmentPage(root, null);
            var text = new FakeText();
            for (int i = 0; i < 20; i++)
            {
                var s = MakeState(listOpen: true, altMode: (byte)(i % 2), cursor: (short)(i % 2));
                s.CurrentPlayer = (byte)(i % 7);
                page.RenderStagedForTest(s, text, classic: (i & 1) != 0);
                Assert.That(page.Preview.Want, Is.GreaterThanOrEqualTo(0));
                page.Preview.Pause();
                Assert.That(page.Preview.Stage.RenderRequested, Is.False, "paused behind another menu");
                page.Show(false);
                Assert.That(page.Preview.Want, Is.EqualTo(-1));
                Assert.That(page.Preview.Stage.ActiveInstanceCount, Is.EqualTo(0));
                Assert.That(page.Preview.Stage.HasRenderTarget, Is.False);
                Assert.That(page.Preview.Stage.RenderRequested, Is.False);
            }

            // Two SpoilsModelStage instances (Equipment preview and Results) keep independent backdrops and lifecycles.
            using var resultsStage = new FFXU.Runtime.UI.Battle.SpoilsModelStage();
            page.Preview.Stage.Backdrop = new UnityEngine.Color(0.04f, 0.05f, 0.16f, 1f);
            resultsStage.Backdrop = new UnityEngine.Color(0.04f, 0.12f, 0.16f, 1f);
            Assert.That(page.Preview.Stage.Backdrop, Is.Not.EqualTo(resultsStage.Backdrop));
            resultsStage.Release();
            Assert.That(page.Preview.Stage.Backdrop.b, Is.EqualTo(0.16f).Within(1e-4f));

            // Shutdown order: Application.quitting disposes SpoilsModelStage before Ui.OnDestroy disposes EquipmentPage.
            page.Preview.Stage.Dispose();
            Assert.DoesNotThrow(() => page.Dispose(), "Release after Dispose must not throw ObjectDisposedException");
        }
    }
}
