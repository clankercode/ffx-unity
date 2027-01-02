#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.PartyPicker;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;
using Rig = FFXU.Runtime.Animation;

namespace FFXU.Tests
{
    /// <summary>Lane B150: the character-select record, the picker's rows and greying, and the taps it sends.</summary>
    public sealed class PartyPickerTests
    {
        private sealed class Names : IPickerText
        {
            private static readonly string[] All = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku", "Seymour" };
            public string Member(Snapshot s, int character) => character < All.Length ? All[character] : $"#{character}";
        }

        private static byte[] Record(PickerMode mode, byte flags, byte[] players, int selectable, int cursor,
            int partyMask = 3, ushort option = 0, uint ctrl = 7, ushort mask = 0, uint update = 100)
        {
            var b = new byte[PartyPickerState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'P'; b[3] = (byte)'P';
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), 64);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), update);
            b[12] = (byte)mode; b[13] = flags; b[14] = (byte)players.Length; b[15] = (byte)selectable;
            b[16] = (byte)partyMask; b[17] = (byte)(sbyte)cursor;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), option);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20), ctrl);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(24), mask);
            for (int i = 0; i < players.Length; i++)
            {
                b[28 + i] = players[i];
                b[36 + i] = 0x11;
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(44 + 2 * i), (ushort)(players[i] + 1));
            }
            return b;
        }

        private static PartyPickerState State(byte[] record)
        {
            var s = new PartyPickerState();
            Assert.That(s.Decode(record, record.Length), Is.True);
            return s;
        }

        private static Snapshot Save()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 18; i++)
                s.Save.Members.Add(new PartyMember { Index = (byte)i, Hp = 100u + (uint)i, MaxHp = 300, Mp = 9, MaxMp = 20, SphereLevels = 4 });
            return s;
        }

        [Test]
        public void TheRecordDecodesAndARecordOfAnotherKindIsRefused()
        {
            var s = State(Record(PickerMode.Select, PartyPickerState.FlagInputReady, new byte[] { 0, 4, 1 }, 2, 1, option: 2));
            Assert.That((s.Mode, s.Rows, s.Selectable, s.Cursor, s.Option), Is.EqualTo((PickerMode.Select, (byte)3, (byte)2, 1, (ushort)2)));
            Assert.That(s.Players[1], Is.EqualTo(4));
            Assert.That(s.Players[3], Is.EqualTo(0xff));
            Assert.That(PartyPickerState.ModelName(s.Models[1]), Is.EqualTo("c005"));
            Assert.That(PartyPickerState.ModelName(0x1009), Is.EqualTo("m009"));

            var bad = Record(PickerMode.Select, 1, new byte[] { 0 }, 1, 0);
            bad[3] = (byte)'M';
            var t = new PartyPickerState();
            Assert.That(t.Decode(bad, bad.Length), Is.False);
            Assert.That(t.Open, Is.False);

            // short buffer, unknown mode and out-of-range negative cursor fail/clamp cleanly
            Assert.That(t.Decode(Record(PickerMode.Select, 1, new byte[] { 0 }, 1, 0), 63), Is.False);
            Assert.That(t.Decode(new byte[16], 16), Is.False);
            var badMode = Record(PickerMode.Select, 1, new byte[] { 0, 1 }, 2, 0);
            badMode[12] = 99;
            Assert.That(t.Decode(badMode, badMode.Length), Is.False);
            Assert.That(t.Rows, Is.Zero);
            var negCursor = Record(PickerMode.Select, 1, new byte[] { 0, 1 }, 2, 0);
            negCursor[17] = unchecked((byte)(sbyte)-2);
            Assert.That(t.Decode(negCursor, negCursor.Length), Is.True);
            Assert.That(t.Cursor, Is.EqualTo(-1));
        }

        [Test]
        public void RowsFollowTheGamesOrderAndGreyWhatItRefuses()
        {
            // the member select: 7 rows drawn, the first 5 can be chosen (two joined members away from the party)
            var state = State(Record(PickerMode.Select, 1, new byte[] { 0, 4, 2, 1, 3, 5, 6 }, 5, 3, option: 1));
            var model = new PartyPickerModel();
            model.Build(state, Save(), new Names());
            Assert.That(model.Rows.Count, Is.EqualTo(7));
            Assert.That(model.Title, Is.EqualTo("Abilities"));
            Assert.That(model.Rows[1].Name, Is.EqualTo("Wakka"));
            Assert.That(model.Rows[1].Model, Is.EqualTo("c005"));
            Assert.That(model.Rows[1].Hp, Is.EqualTo(104));
            Assert.That(model.Rows[3].IsCursor, Is.True);
            for (int i = 0; i < 7; i++)
            {
                Assert.That(model.Rows[i].Greyed, Is.EqualTo(i >= 5), $"row {i}");
                Assert.That(model.Rows[i].Active, Is.EqualTo(i < 3), $"row {i}");
            }

            // the target window greys the rows the game draws grey (its mask)
            state = State(Record(PickerMode.Target, 3, new byte[] { 0, 1, 2 }, 3, 0, mask: 0b101, ctrl: 5));
            model.Build(state, Save(), new Names());
            Assert.That(model.Title, Is.EqualTo("Use on whom?"));
            Assert.That(new[] { model.Rows[0].Greyed, model.Rows[1].Greyed, model.Rows[2].Greyed }, Is.EqualTo(new[] { false, true, false }));

            // aeons in the window: no party rows to draw
            state = State(Record(PickerMode.Target, 7, new byte[0], 0, -1, ctrl: 5));
            model.Build(state, Save(), new Names());
            Assert.That(model.Rows, Is.Empty);
        }

        [TestCase(2, 900f, 2)]
        [TestCase(3, 1600f, 3)]
        [TestCase(7, 2400f, 7)]
        [TestCase(7, 700f, 4)]
        public void CardsFitTheWidthFromTwoToSevenMembers(int count, float width, int perRow)
        {
            var (row, card) = PickerLayout.Fit(count, width);
            Assert.That(row, Is.EqualTo(perRow));
            Assert.That(card, Is.LessThanOrEqualTo(PickerLayout.MaxCardWidth));
            Assert.That(card * row + PickerLayout.Gap * (row - 1), Is.LessThanOrEqualTo(width + 0.01f));
        }

        // 1280x720 (16:9), 1024x768 (4:3), 1920x820 (21:9) panels' card areas, and a short window
        [TestCase(7, 1167f, 520f, 1)]
        [TestCase(3, 1167f, 520f, 1)]
        [TestCase(7, 900f, 600f, 2)]
        [TestCase(7, 1768f, 650f, 1)]
        [TestCase(2, 1768f, 650f, 1)]
        [TestCase(7, 1167f, 300f, 1)]
        public void CardsStayInsideThePanelAtAnyShape(int count, float width, float height, int rows)
        {
            const float inset = 18f, chrome = 118f;
            var (perRow, card, model) = PickerLayout.Fit(count, width, height, inset, chrome, 0.68f);
            int got = (count + perRow - 1) / perRow;
            Assert.That(got, Is.EqualTo(rows));
            Assert.That(card * perRow + PickerLayout.Gap * (perRow - 1), Is.LessThanOrEqualTo(width));
            Assert.That(got * (model + chrome), Is.LessThanOrEqualTo(height + 0.01f), "cards taller than the panel");
            Assert.That(card, Is.LessThanOrEqualTo(PickerLayout.MaxCardWidth));
            // the model keeps its cell's shape: as wide as the card's inside, or narrower when height-limited
            Assert.That(model * 0.68f, Is.LessThanOrEqualTo(card - inset + 1f));
        }

        [Test]
        public void ThePictureFitsItsElementWithoutCropping()
        {
            var wide = PickerFit.Inside(new Rect(0, 0, 200, 100), 0.5f);
            Assert.That(wide.width, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(wide.height, Is.EqualTo(100f).Within(1e-3f));
            Assert.That(wide.x, Is.EqualTo(75f).Within(1e-3f));
            var tall = PickerFit.Inside(new Rect(10, 20, 50, 300), 0.5f);
            Assert.That(tall.width, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(tall.height, Is.EqualTo(100f).Within(1e-3f));
            Assert.That(tall.yMax, Is.EqualTo(320f).Within(1e-3f), "stands on the element's floor");
        }

        [Test]
        public void AFigureIsFramedWithHeadRoomAndArmsInside()
        {
            // a standing figure: tall and narrow; the view is the height with margins, feet near the floor
            var (cy, cx, half) = PickerFraming.Fit(0f, 1.7f, -0.2f, 0.2f, 0.68f);
            float top = cy + half, bottom = cy - half;
            Assert.That(top, Is.GreaterThanOrEqualTo(1.7f + 0.2f * 1.7f), "head room");
            Assert.That(bottom, Is.LessThan(0f).And.GreaterThan(-0.2f));
            Assert.That(cx, Is.EqualTo(0f).Within(1e-4f));
            // arms out wider than the cell: the view grows so both hands stay inside, the feet stay on the floor
            var (cy2, cx2, half2) = PickerFraming.Fit(0f, 1.7f, -1.0f, 0.6f, 0.68f);
            Assert.That(half2 * 0.68f, Is.GreaterThanOrEqualTo(0.8f), "both hands inside");
            Assert.That(cx2, Is.EqualTo(-0.2f).Within(1e-4f));
            Assert.That(cy2 - half2, Is.EqualTo(bottom).Within(1e-4f));
        }

        [Test]
        public void TapsWalkTheShorterWayWithWrap()
        {
            Assert.That(PartyPickerDriver.Step(0, 2, 7), Is.EqualTo(PartyPickerDriver.ScanDown));
            Assert.That(PartyPickerDriver.Step(0, 6, 7), Is.EqualTo(PartyPickerDriver.ScanUp));
            Assert.That(PartyPickerDriver.Distance(0, 6, 7), Is.EqualTo(1));
            Assert.That(PartyPickerDriver.Step(1, 1, 7), Is.EqualTo(0));
            Assert.That(PartyPickerDriver.SwitchStep(0, 1, 3), Is.EqualTo(PartyPickerDriver.ScanR1));
            Assert.That(PartyPickerDriver.SwitchStep(0, 2, 3), Is.EqualTo(PartyPickerDriver.ScanL1));
        }

        [Test]
        public void AClickWalksTheGamesCursorThenConfirms()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4 }, 5, 0, update: 100));
            Assert.That(d.Click(2, s, 0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 0), Is.EqualTo(PartyPickerDriver.ScanDown));
            // waits for the press to settle
            Assert.That(d.NextScan(State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4 }, 5, 1, update: 102)), true, false, false, 0.1), Is.EqualTo(0));
            s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4 }, 5, 1, update: 106));
            Assert.That(d.NextScan(s, true, false, false, 0.2), Is.EqualTo(PartyPickerDriver.ScanDown));
            s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4 }, 5, 2, update: 112));
            Assert.That(d.NextScan(s, true, false, false, 0.3), Is.EqualTo(PartyPickerDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void AClickOnTheAlreadySelectedCardConfirms()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 1, update: 100));
            Assert.That(d.Click(1, s, 0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 0), Is.EqualTo(PartyPickerDriver.ScanConfirm),
                "a click on the card the cursor is already on confirms");

            // The walk has arrived and the confirming scan has not been taken. A second click must still confirm.
            var walking = new PartyPickerDriver();
            var w = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 0, update: 200));
            Assert.That(walking.Click(1, w, 1.0), Is.True);
            Assert.That(walking.NextScan(w, true, false, false, 1.0), Is.EqualTo(PartyPickerDriver.ScanDown));
            w = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 1, update: 210));
            Assert.That(walking.Click(1, w, 1.2), Is.True);
            Assert.That(walking.NextScan(w, true, false, false, 1.2), Is.EqualTo(PartyPickerDriver.ScanConfirm));
        }

        [Test]
        public void ClicksOnRefusedMembersAndHoverSendNothing()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4 }, 3, 0));
            Assert.That(d.Click(4, s, 0), Is.False, "a greyed row");
            Assert.That(d.Click(9, s, 0), Is.False, "no such row");
            Assert.That(d.NextScan(s, true, false, false, 0), Is.EqualTo(0));

            // an all-target window has no cursor to walk; its one action is the confirm
            var all = State(Record(PickerMode.Target, 1, new byte[] { 0, 1, 2 }, 3, -1, mask: 0b111, ctrl: 5));
            Assert.That(d.Click(1, all, 0), Is.False);
            Assert.That(d.ConfirmAll(all, 0), Is.True);
            Assert.That(d.NextScan(all, true, false, false, 0), Is.EqualTo(PartyPickerDriver.ScanConfirm));
        }

        [Test]
        public void ThePlayerOrAClosedMenuStopsTheWalk()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 0));
            d.Click(3, s, 0);
            Assert.That(d.NextScan(s, true, false, true, 0), Is.EqualTo(0), "the player pressed a key");
            Assert.That(d.Busy, Is.False);
            d.Click(3, s, 0);
            Assert.That(d.NextScan(s, false, false, false, 0), Is.EqualTo(0), "the game's menu is shut");
            Assert.That(d.Busy, Is.False);
            // the select's first update (state 6) takes no input yet
            d.Click(2, s, 0);
            var entering = State(Record(PickerMode.Select, 0, new byte[] { 0, 1, 2, 3 }, 4, 0, ctrl: 6));
            Assert.That(d.NextScan(entering, true, false, false, 0), Is.EqualTo(0));
            Assert.That(d.Busy, Is.True);
        }

        [Test]
        public void BackIsTheGamesCancelAndTheStripSwitchesWithShoulderTaps()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2 }, 3, 1));
            Assert.That(d.Cancel(s, 0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 0), Is.EqualTo(PartyPickerDriver.ScanCancel));

            // a member page (Status): clicking another member taps R1/L1 until the game shows them, no confirm
            var page = new PartyPickerDriver();
            var p = State(Record(PickerMode.Page, 1, new byte[] { 0, 1, 2, 3 }, 4, 0, ctrl: 0, update: 200));
            Assert.That(page.Cancel(p, 0), Is.False, "Back in a page is the game's own Back key");
            Assert.That(page.Click(3, p, 0), Is.True);
            Assert.That(page.NextScan(p, true, false, false, 0), Is.EqualTo(PartyPickerDriver.ScanL1));
            p = State(Record(PickerMode.Page, 1, new byte[] { 0, 1, 2, 3 }, 4, 3, ctrl: 0, update: 210));
            Assert.That(page.NextScan(p, true, false, false, 0.2), Is.EqualTo(0));
            Assert.That(page.Busy, Is.False);
        }

        [Test]
        public void ATapThatMovesTheWrongWayAborts()
        {
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4, 5, 6 }, 7, 0, update: 100));
            d.Click(2, s, 0);
            d.NextScan(s, true, false, false, 0);
            s = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3, 4, 5, 6 }, 7, 6, update: 110));
            Assert.That(d.NextScan(s, true, false, false, 0.2), Is.EqualTo(0));
            Assert.That(d.WrongWays, Is.EqualTo(1));
        }

        [Test]
        public void RapidSecondClickAndAnimationTransitionsNeverDoubleConfirmOrPickWrongMember()
        {
            // B102 double-use guard: a second click while Confirm is in flight or during item-use animation must not fire a second Confirm
            var d = new PartyPickerDriver();
            var s = State(Record(PickerMode.Target, 3, new byte[] { 0, 1, 2 }, 3, 1, mask: 0b111, ctrl: 5, update: 100));
            Assert.That(d.Click(1, s, 0.0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 0.0), Is.EqualTo(PartyPickerDriver.ScanConfirm));
            // rapid second click before the game processes Confirm is refused
            Assert.That(d.Click(1, s, 0.2), Is.False);
            Assert.That(d.Click(2, s, 0.2), Is.False);
            // game enters item-use animation (ctrl 6, not input-ready): clicks during animation are also refused
            var anim = State(Record(PickerMode.Target, 2, new byte[] { 0, 1, 2 }, 3, 1, mask: 0b111, ctrl: 6, update: 106));
            Assert.That(d.Click(1, anim, 0.3), Is.False);
            // once back in state 5 (input-ready), a deliberate new click succeeds
            var ready = State(Record(PickerMode.Target, 3, new byte[] { 0, 1, 2 }, 3, 1, mask: 0b111, ctrl: 5, update: 120));
            Assert.That(d.Click(2, ready, 0.6), Is.True);

            // leaving InputReady mid-walk aborts instead of resuming after the transition
            Assert.That(d.NextScan(ready, true, false, false, 0.6), Is.EqualTo(PartyPickerDriver.ScanDown));
            var midAnim = State(Record(PickerMode.Target, 2, new byte[] { 0, 1, 2 }, 3, 2, mask: 0b111, ctrl: 6, update: 122));
            Assert.That(d.NextScan(midAnim, true, false, false, 0.7), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // changing the character at the target row or the main-menu option mid-walk aborts
            var sel = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 0, option: 4, update: 200));
            Assert.That(d.Click(2, sel, 2.0), Is.True);
            Assert.That(d.NextScan(sel, true, false, false, 2.0), Is.EqualTo(PartyPickerDriver.ScanDown));
            var swapped = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 5, 3 }, 4, 1, option: 4, update: 206));
            Assert.That(d.NextScan(swapped, true, false, false, 2.2), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // clicking the same card again mid-walk keeps the walk intact without resetting attempts or double-tapping
            var sel2 = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2, 3 }, 4, 0, option: 4, update: 220));
            Assert.That(d.Click(2, sel2, 3.0), Is.True);
            Assert.That(d.NextScan(sel2, true, false, false, 3.0), Is.EqualTo(PartyPickerDriver.ScanDown));
            Assert.That(d.Click(2, sel2, 3.05), Is.True);
            Assert.That(d.NextScan(sel2, true, false, false, 3.05), Is.EqualTo(0));
        }

            [Test]
        public void TheStripListsTheMembersAPageStepsThroughAndClicksOthers()
        {
            var state = State(Record(PickerMode.Page, 1, new byte[] { 0, 4, 1, 2, 3 }, 3, 1, ctrl: 0));
            var model = new PartyPickerModel();
            model.Build(state, Save(), new Names());
            var stage = new PartyPickerStage();
            try
            {
                int clicked = -1;
                var strip = new MemberStrip(stage, r => clicked = r);
                strip.Present(model);
                // only the rows L1/R1 step through; the shown member is the current one
                Assert.That(new[] { strip.RowOf(0), strip.RowOf(1), strip.RowOf(2), strip.RowOf(3) }, Is.EqualTo(new[] { 0, 1, 2, -1 }));
                Assert.That(strip.ItemElement(1)!.ClassListContains("picker-strip-current"), Is.True);
                Assert.That(strip.ItemElement(0)!.ClassListContains("picker-strip-current"), Is.False);
                var host = new UnityEngine.UIElements.VisualElement();
                strip.Attach(host);
                Assert.That(strip.Attached && host.Contains(strip.Root), Is.True);
                strip.Detach();
                Assert.That(strip.Attached || host.Contains(strip.Root), Is.False);
                Assert.That(clicked, Is.EqualTo(-1));
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void TheStageHoldsNothingWhileShutAndKeepsModelsBounded()
        {
            var stage = new PartyPickerStage();
            try
            {
                Assert.That(stage.Open, Is.False);
                stage.Tick(null, null);
                Assert.That(stage.Poses + stage.Draws, Is.Zero);
                var rows = new System.Collections.Generic.List<PickerRow>();
                for (int i = 0; i < 7; i++) rows.Add(new PickerRow { Row = i, Character = (byte)i, Model = $"c00{i + 1}", Name = "x" });
                stage.Show(rows, null, UnityEngine.Color.black);
                Assert.That(stage.Open && stage.CellCount == 7, Is.True);
                Assert.That(stage.KeptCount, Is.EqualTo(7));
                stage.SetMark(2, PartyPickerStage.Mark.Cursor);
                Assert.That(stage.MarkOf(2), Is.EqualTo(PartyPickerStage.Mark.Cursor));
                stage.Hide();
                Assert.That(stage.Open || stage.Atlas != null, Is.False);
                Assert.That(stage.MarkOf(2), Is.EqualTo(PartyPickerStage.Mark.None));
                // twenty opens of the same party add nothing; a long run of guests stays capped
                for (int n = 0; n < 20; n++) { stage.Show(rows, null, UnityEngine.Color.black); stage.Hide(); }
                Assert.That(stage.KeptCount, Is.EqualTo(7));
                for (int n = 0; n < 20; n++)
                {
                    rows[6] = new PickerRow { Row = 6, Character = 7, Model = $"c{100 + n:000}", Name = "guest" };
                    stage.Show(rows, null, UnityEngine.Color.black);
                    stage.Hide();
                }
                Assert.That(stage.KeptCount, Is.LessThanOrEqualTo(PartyPickerStage.MaxKept));
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void ChangeKeyIsStableAcrossIdleUpdatesAndModelNamesAreCached()
        {
            Assert.That(ReferenceEquals(PartyPickerState.ModelName(1), PartyPickerState.ModelName(1)), Is.True);
            var save = Save();
            var a = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2 }, 3, 0, update: 100));
            var b = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2 }, 3, 0, update: 101));
            ulong k0 = PartyPickerModel.ChangeKey(a, save, PickerMode.Select, 0, "us");
            Assert.That(PartyPickerModel.ChangeKey(b, save, PickerMode.Select, 0, "us"), Is.EqualTo(k0));
            var moved = State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2 }, 3, 1, update: 102));
            Assert.That(PartyPickerModel.ChangeKey(moved, save, PickerMode.Select, 0, "us"), Is.Not.EqualTo(k0));
            Assert.That(PartyPickerModel.ChangeKey(b, save, PickerMode.Select, 1, "us"), Is.Not.EqualTo(k0));
            save.Save.Members[1].Hp = 50;
            Assert.That(PartyPickerModel.ChangeKey(b, save, PickerMode.Select, 0, "us"), Is.Not.EqualTo(k0));
        }

        [Test]
        public void PickerCadencePosesEveryClockMoveFreezesWhenPausedAndSkipsInactiveStripThumbnails()
        {
            long k0 = PickerCadence.PoseKey(0.0);
            long kHeld = PickerCadence.PoseKey(0.0);   // the blended clock did not move (no game time passed)
            long k144 = PickerCadence.PoseKey(1.0 / 144.0); // one displayed frame at 144 fps (inside a 30 Hz step)
            long k100 = PickerCadence.PoseKey(0.010);  // one displayed frame at 100 fps (inside a 30 Hz step)

            // Undrawn cell always poses once regardless of pause or strip mode.
            Assert.That(PickerCadence.ShouldPose(hasDrawn: false, animateOnlyMarked: true, isMarked: false, paused: true, k0, k0), Is.True);

            // Once drawn: paused never re-poses.
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: false, isMarked: true, paused: true, k0, k100), Is.False);

            // Member strip mode (animateOnlyMarked=true): an inactive thumbnail never re-poses even when time advances.
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: true, isMarked: false, paused: false, k0, k100), Is.False);
            // review (B171): the active member re-poses on every frame its clock moves (smooth at 60-144 fps), not
            // only when a 30 Hz step passes; it rests only while the clock holds.
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: true, isMarked: true, paused: false, k0, k144), Is.True);
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: true, isMarked: true, paused: false, k0, k100), Is.True);
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: true, isMarked: true, paused: false, k0, kHeld), Is.False);

            // Full card mode (animateOnlyMarked=false): every member animates smoothly the same way.
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: false, isMarked: false, paused: false, k0, k144), Is.True);
            Assert.That(PickerCadence.ShouldPose(hasDrawn: true, animateOnlyMarked: false, isMarked: false, paused: false, k0, kHeld), Is.False);
        }

        [Test]
        public void PickerActiveMemberPosesOnEveryDisplayedFrameAt144Hz()
        {
            // review (B171): simulate 1 s of 144 fps frames over a 30 Hz game clock blended between updates (the stage's
            // ReserveIdle.Clock gives a fresh blended time every frame). The active strip member must re-pose on every
            // frame (144 poses), never hold one pose for several frames as a 30 Hz quantum did (30 poses).
            long last = long.MinValue;
            int poses = 0;
            for (int frame = 0; frame < 144; frame++)
            {
                double t = frame / 144.0;
                long key = PickerCadence.PoseKey(t);
                if (PickerCadence.ShouldPose(hasDrawn: frame > 0, animateOnlyMarked: true, isMarked: true, paused: false, last, key))
                {
                    poses++;
                    last = key;
                }
            }
            Assert.That(poses, Is.EqualTo(144));
        }

        private static byte[] RecordV2(PickerMode mode, byte flags, byte[] players, int selectable, int cursor,
            ushort[]? weapons = null, ushort[]? armours = null, int partyMask = 3, ushort option = 0, uint ctrl = 7, ushort mask = 0, uint update = 100)
        {
            var b = new byte[PartyPickerState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'P'; b[3] = (byte)'P';
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), PartyPickerState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), PartyPickerState.WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), update);
            b[12] = (byte)mode; b[13] = flags; b[14] = (byte)players.Length; b[15] = (byte)selectable;
            b[16] = (byte)partyMask; b[17] = (byte)(sbyte)cursor;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), option);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20), ctrl);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(24), mask);
            for (int i = 0; i < players.Length; i++)
            {
                b[28 + i] = players[i];
                b[36 + i] = 0x11;
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(44 + 2 * i), (ushort)(players[i] + 1));
                if (weapons != null && i < weapons.Length)
                    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(64 + 2 * i), weapons[i]);
                if (armours != null && i < armours.Length)
                    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(80 + 2 * i), armours[i]);
            }
            return b;
        }

        [Test]
        public void V2RecordDecodesEquippedWeaponAndArmourModelsAndChangesKey()
        {
            var save = Save();
            var s0 = State(RecordV2(PickerMode.Select, PartyPickerState.FlagInputReady, new byte[] { 0, 1, 2 }, 3, 0,
                weapons: new ushort[] { 0x4001, 0x4011, 0x4021 },
                armours: new ushort[] { 0x4060, 0, 0x4062 }));
            var model = new PartyPickerModel();
            model.Build(s0, save, new Names());
            Assert.That(model.Rows[0].WeaponModel, Is.EqualTo("w001"));
            Assert.That(model.Rows[0].ArmourModel, Is.EqualTo("w096"));
            Assert.That(model.Rows[1].WeaponModel, Is.EqualTo("w017"));
            Assert.That(model.Rows[1].ArmourModel, Is.EqualTo(""));
            Assert.That(model.Rows[2].WeaponModel, Is.EqualTo("w033"));
            Assert.That(model.Rows[2].ArmourModel, Is.EqualTo("w098"));

            ulong k0 = PartyPickerModel.ChangeKey(s0, save, PickerMode.Select, 0, "en");
            var s1 = State(RecordV2(PickerMode.Select, PartyPickerState.FlagInputReady, new byte[] { 0, 1, 2 }, 3, 0,
                weapons: new ushort[] { 0x4002, 0x4011, 0x4021 },
                armours: new ushort[] { 0x4060, 0, 0x4062 }));
            Assert.That(PartyPickerModel.ChangeKey(s1, save, PickerMode.Select, 0, "en"), Is.Not.EqualTo(k0));

            var s2 = State(RecordV2(PickerMode.Select, PartyPickerState.FlagInputReady, new byte[] { 0, 1, 2 }, 3, 0,
                weapons: new ushort[] { 0x4001, 0x4011, 0x4021 },
                armours: new ushort[] { 0x4061, 0, 0x4062 }));
            Assert.That(PartyPickerModel.ChangeKey(s2, save, PickerMode.Select, 0, "en"), Is.Not.EqualTo(k0));
        }

        [Test]
        public void HorizontalNavAppliesOnlyToHorizontalPartyCards()
        {
            Assert.That(PartyPickerView.ShouldRemapHorizontal(null), Is.False);
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.None, 0, new byte[] { 0, 1 }, 2, -1))), Is.False);
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.Select, 1, new byte[] { 0, 1, 2 }, 3, 0))), Is.True);
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.Target, PartyPickerState.FlagInputReady | PartyPickerState.FlagSingle, new byte[] { 0, 1 }, 2, 0, ctrl: 5))), Is.True);
            // All-target (no FlagSingle), Aeons (FlagAeons), and member Pages must NOT remap Left/Right.
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.Target, PartyPickerState.FlagInputReady, new byte[] { 0, 1 }, 2, -1, ctrl: 5))), Is.False);
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.Target, PartyPickerState.FlagInputReady | PartyPickerState.FlagSingle | PartyPickerState.FlagAeons, new byte[] { 0, 1 }, 2, 0, ctrl: 5))), Is.False);
            Assert.That(PartyPickerView.ShouldRemapHorizontal(State(Record(PickerMode.Page, PartyPickerState.FlagInputReady, new byte[] { 0, 1, 2 }, 3, 0, ctrl: 0))), Is.False);
        }

        [Test]
        public void GameInputProjectsHorizontalKeysDpadAndStickSafely()
        {
            // Left -> Up, Right -> Down, while Up/Down remain functional and Left/Right are cleared.
            bool u = false, d = false, l = true, r = false;
            GameInput.ProjectHorizontalDirections(ref u, ref d, ref l, ref r);
            Assert.That((u, d, l, r), Is.EqualTo((true, false, false, false)));

            u = false; d = false; l = false; r = true;
            GameInput.ProjectHorizontalDirections(ref u, ref d, ref l, ref r);
            Assert.That((u, d, l, r), Is.EqualTo((false, true, false, false)));

            u = true; d = false; l = false; r = false;
            GameInput.ProjectHorizontalDirections(ref u, ref d, ref l, ref r);
            Assert.That((u, d, l, r), Is.EqualTo((true, false, false, false)));

            // D-pad bits: Left (4) -> Up (1), Right (8) -> Down (2), face/shoulder buttons untouched.
            Assert.That(GameInput.ProjectHorizontalDpad(4 | 0x1000), Is.EqualTo((ushort)(1 | 0x1000)));
            Assert.That(GameInput.ProjectHorizontalDpad(8 | 0x0200), Is.EqualTo((ushort)(2 | 0x0200)));
            Assert.That(GameInput.ProjectHorizontalDpad(2 | 0x2000), Is.EqualTo((ushort)(2 | 0x2000)));

            // Left stick: extreme left (-32768) maps to +32767 (Up) without overflow; right (+28000) maps to -28000 (Down).
            short lx = short.MinValue, ly = 0;
            GameInput.ProjectHorizontalStick(ref lx, ref ly);
            Assert.That((lx, ly), Is.EqualTo(((short)0, short.MaxValue)));

            lx = 28000; ly = 2000;
            GameInput.ProjectHorizontalStick(ref lx, ref ly);
            Assert.That((lx, ly), Is.EqualTo(((short)0, (short)-28000)));

            // Vertical-dominant tilt keeps ly intact and strips stray lx.
            lx = 10000; ly = 26000;
            GameInput.ProjectHorizontalStick(ref lx, ref ly);
            Assert.That((lx, ly), Is.EqualTo(((short)0, (short)26000)));

            // Inside deadzone: untouched.
            lx = 3000; ly = -2000;
            GameInput.ProjectHorizontalStick(ref lx, ref ly);
            Assert.That((lx, ly), Is.EqualTo(((short)3000, (short)-2000)));
        }

        [Test]
        public void WrappedMultiRowPartyPickerUsesSharedLayoutNavAndFocusesWithoutConfirming()
        {
            // 7 members laid out in 2 rows (4 on row 0: 0,1,2,3; 3 on row 1: 4,5,6).
            var state = State(Record(PickerMode.Select, PartyPickerState.FlagInputReady,
                new byte[] { 0, 1, 2, 3, 4, 5, 6 }, 7, 0));

            Assert.That(PartyPickerView.ShouldUseGridNav(state, perRow: 7), Is.False, "single row uses HorizontalListNav");
            Assert.That(PartyPickerView.ShouldUseGridNav(state, perRow: 4), Is.True, "two rows use layout-driven grid nav");

            // Row 0 -> Row 1 with Down; Row 1 -> Row 0 with Up; Left/Right along each row.
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 0, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Down), Is.EqualTo(4));
            // Review fix (B293): the short second row is drawn centred (x 0.5, 1.5, 2.5 under columns 0-3), so each
            // card of row 0 goes to the nearest drawn card below, not the one sharing its left-aligned column index.
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 1, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Down), Is.EqualTo(4),
                "card 1 sits midway over 4 and 5: the tie goes to the lower row");
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 2, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Down), Is.EqualTo(5));
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 3, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Down), Is.EqualTo(6),
                "short centred second row: nearest drawn card below");
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 6, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Up), Is.EqualTo(2),
                "card 6 is drawn between 2 and 3, not under 2 alone");
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 4, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Up), Is.EqualTo(0));
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 5, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Right), Is.EqualTo(6));
            Assert.That(PartyPickerView.ResolveGridMove(state, 4, 5, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Left), Is.EqualTo(4));

            // Greyed-out (unselectable) cards in single-target mode are skipped cleanly.
            var targetState = State(Record(PickerMode.Target,
                (byte)(PartyPickerState.FlagInputReady | PartyPickerState.FlagSingle),
                new byte[] { 0, 1, 2, 3, 4, 5, 6 }, 7, 0, mask: (1 << 0) | (1 << 2) | (1 << 4), ctrl: 5));
            Assert.That(PartyPickerView.ResolveGridMove(targetState, 4, 0, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Right), Is.EqualTo(2),
                "greyed row 1 is skipped when moving Right from 0");
            Assert.That(PartyPickerView.ResolveGridMove(targetState, 4, 0, FFXU.Runtime.UI.FieldMenu.MenuNavDirection.Down), Is.EqualTo(4),
                "Down from 0 lands on row 4 directly below");

            // Focus walks the game's vertical list cursor (wrap-aware: 0 -> 4 takes 3 Up taps) and stops without Confirm.
            var driver = new PartyPickerDriver();
            Assert.That(driver.Focus(4, state, 1.0), Is.True);
            Assert.That(driver.FocusedTargetRow, Is.EqualTo(4));
            Assert.That(driver.NextScan(state, true, false, false, 1.0), Is.EqualTo(PartyPickerDriver.ScanUp));
            state.Update += PartyPickerDriver.SettleUpdates;
            state.Cursor = 4;
            Assert.That(driver.NextScan(state, true, false, false, 1.2), Is.EqualTo(0),
                "Focus stops at target row without sending Confirm");
            Assert.That(driver.Busy, Is.False);

            // Review fix (B293): Confirm pressed mid-walk turns the focus walk into a pick of the drawn card, so the
            // confirm lands on row 4 and never on a row the cursor passes through.
            state.Cursor = 0;
            Assert.That(driver.Focus(4, state, 2.0), Is.True);
            Assert.That(driver.Click(driver.FocusedTargetRow, state, 2.0), Is.True);
            Assert.That(driver.FocusedTargetRow, Is.EqualTo(-1));
            Assert.That(driver.TargetRow, Is.EqualTo(4));
            int confirms = 0;
            for (int i = 0; i < 8 && driver.Busy; i++)
            {
                int scan = driver.NextScan(state, true, false, false, 2.0 + i * 0.2);
                if (scan == PartyPickerDriver.ScanConfirm)
                {
                    Assert.That(state.Cursor, Is.EqualTo(4), "Confirm only on the drawn card");
                    confirms++;
                    break;
                }
                if (scan == PartyPickerDriver.ScanUp) state.Cursor = (state.Cursor + 6) % 7;
                else if (scan == PartyPickerDriver.ScanDown) state.Cursor = (state.Cursor + 1) % 7;
                state.Update += PartyPickerDriver.SettleUpdates;
            }
            Assert.That(confirms, Is.EqualTo(1));

            // SuppressPadDirections strips D-pad and left stick while keeping face/shoulder buttons.
            var pad = new FFXU.Interop.PadState { Buttons = 0x100f, ThumbLX = 20000, ThumbLY = -20000 };
            GameInput.SuppressPadDirections(ref pad);
            Assert.That(pad.Buttons, Is.EqualTo((ushort)0x1000));
            Assert.That(pad.ThumbLX, Is.EqualTo((short)0));
            Assert.That(pad.ThumbLY, Is.EqualTo((short)0));
        }

        /// <summary>
        /// Lane B252: a weapon or armour model's root in the picker is the holder's element frame itself, moved by the
        /// point's offset in that frame. The game's matrices say so (<c>--pose-gear</c>: every party weapon's root in its
        /// holder's element frame is <c>r 0,0,0</c>; Tidus's shield <c>w068</c> sits at <c>p -1.60,0,0.80</c> from
        /// element 13, his point's offset). With the exporter's FlipXY on the root (the first fix) this failed by 180°.
        /// </summary>
        [Test]
        public void GearRootIsTheElementFrameMovedByThePointsOffset()
        {
            var node = new UnityEngine.GameObject("element");
            try
            {
                var bonePos = new UnityEngine.Vector3(1.5f, -20000.2f, 0.7f);
                var boneRot = UnityEngine.Quaternion.Euler(30f, -70f, 115f);
                node.transform.SetPositionAndRotation(bonePos, boneRot);

                PartyPickerStage.GearRoot(bonePos, boneRot, UnityEngine.Vector3.zero, out var at, out var turn);
                Assert.That(UnityEngine.Vector3.Distance(at, bonePos), Is.LessThan(1e-4f));
                Assert.That(UnityEngine.Quaternion.Angle(turn, boneRot), Is.LessThan(0.01f));

                var offset = new UnityEngine.Vector3(-1.6f, 0f, 0.8f);
                PartyPickerStage.GearRoot(bonePos, boneRot, offset, out var shifted, out var turned);
                Assert.That(UnityEngine.Vector3.Distance(shifted, node.transform.TransformPoint(offset)), Is.LessThan(1e-3f));
                Assert.That(UnityEngine.Quaternion.Angle(turned, boneRot), Is.LessThan(0.01f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(node);
            }
        }

        private static UnityEngine.Transform Node(string name, UnityEngine.Transform parent, UnityEngine.Vector3 at,
            UnityEngine.Quaternion turn)
        {
            var t = new UnityEngine.GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            t.localRotation = turn;
            return t;
        }

        /// <summary>
        /// Lane B252: a rigid weapon part is drawn at its model's base element, as the world view's <c>TickRigid</c>
        /// puts it. Brotherhood (<c>w002</c>) has two rigid parts on elements 2 and 3, turned 90° about z from the root;
        /// the picker drew them at the root (identity), so the blade hung down Tidus's leg. Before the fix this failed:
        /// nothing placed them (the part stayed at identity).
        /// </summary>
        [Test]
        public void RigidPartsSitAtTheirModelsBaseElement()
        {
            var root = new UnityEngine.GameObject("w002").transform;
            try
            {
                var e0 = Node("SkeletonNode_0", root, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
                var e1 = Node("SkeletonNode_1", e0, UnityEngine.Vector3.zero, UnityEngine.Quaternion.Euler(0f, 0f, 90f));
                var e2 = Node("SkeletonNode_2", e1, new UnityEngine.Vector3(0.5f, 0f, 0f), UnityEngine.Quaternion.Euler(10f, 0f, 0f));
                var holder = Node("MeshNode0", root, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
                var shape = Node("MeshNode0Shape", holder, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
                var renderer = shape.gameObject.AddComponent<UnityEngine.MeshRenderer>();
                var meta = MeshExtras.OfModel(0);
                var parts = new[] { new ClassicLibrary.Part(renderer, new UnityEngine.Mesh(), meta, 0, 0) };
                var nodes = new System.Collections.Generic.Dictionary<int, UnityEngine.Transform> { [0] = e0, [1] = e1, [2] = e2 };

                int placed = PartyPickerStage.PlaceRigidParts(root, parts, new ushort[] { 2 }, nodes);
                Assert.That(placed, Is.EqualTo(1));
                Assert.That(UnityEngine.Vector3.Distance(shape.position, e2.position), Is.LessThan(1e-4f));
                Assert.That(UnityEngine.Quaternion.Angle(shape.rotation, e2.rotation), Is.LessThan(0.01f));

                // a part whose model has no base entry is left where it is
                Assert.That(PartyPickerStage.PlaceRigidParts(root, parts, System.Array.Empty<ushort>(), nodes), Is.EqualTo(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        /// <summary>
        /// Lane B252: Rikku's claws (<c>w062</c>) repeat her forearm chain below the element they are bound to (joints 3
        /// and 4 are 2.02 and 2.27 long, as her elements 11 and 12): the claws follow those elements. A weapon whose chain
        /// differs (a sword's single blade joint) follows nothing.
        /// </summary>
        [Test]
        public void AWeaponThatRepeatsTheHoldersChainFollowsIt()
        {
            var holderRoot = new UnityEngine.GameObject("c007").transform;
            var gearRoot = new UnityEngine.GameObject("w062").transform;
            try
            {
                var id = UnityEngine.Quaternion.identity;
                var h8 = Node("SkeletonNode_8", holderRoot, UnityEngine.Vector3.zero, id);
                var h9 = Node("SkeletonNode_9", h8, UnityEngine.Vector3.zero, UnityEngine.Quaternion.Euler(20f, 40f, 0f));
                var h10 = Node("SkeletonNode_10", h9, UnityEngine.Vector3.zero, UnityEngine.Quaternion.Euler(-50f, 10f, 40f));
                var h11 = Node("SkeletonNode_11", h10, new UnityEngine.Vector3(2.02f, 0f, 0f), id);
                var h12 = Node("SkeletonNode_12", h11, new UnityEngine.Vector3(2.27f, 0f, 0f), id);
                var holder = new System.Collections.Generic.Dictionary<int, UnityEngine.Transform>
                    { [8] = h8, [9] = h9, [10] = h10, [11] = h11, [12] = h12 };

                var g0 = Node("SkeletonNode_0", gearRoot, UnityEngine.Vector3.zero, id);
                var g1 = Node("SkeletonNode_1", g0, UnityEngine.Vector3.zero, id);
                var g2 = Node("SkeletonNode_2", g1, UnityEngine.Vector3.zero, id);
                var g3 = Node("SkeletonNode_3", g2, new UnityEngine.Vector3(2.02f, 0f, 0f), id);
                var g4 = Node("SkeletonNode_4", g3, new UnityEngine.Vector3(2.27f, 0f, 0f), id);
                Node("SkeletonNode_5", g0, UnityEngine.Vector3.zero, id);
                var gear = new System.Collections.Generic.Dictionary<int, UnityEngine.Transform>
                    { [0] = g0, [1] = g1, [2] = g2, [3] = g3, [4] = g4 };

                var pairs = PartyPickerStage.MatchFollow(gear, holder, 8);
                Assert.That(pairs.Count, Is.EqualTo(4));
                Assert.That(pairs[0].Gear, Is.SameAs(g1)); Assert.That(pairs[0].Holder, Is.SameAs(h9));
                Assert.That(pairs[3].Gear, Is.SameAs(g4)); Assert.That(pairs[3].Holder, Is.SameAs(h12));

                // a blade 3 long where the hand's next bone is 2.02: no follow
                g3.localPosition = new UnityEngine.Vector3(3f, 0f, 0f);
                Assert.That(PartyPickerStage.MatchFollow(gear, holder, 8), Is.Empty);
                // all-zero chains (a sword's joints all at the grip) are not a limb
                g3.localPosition = UnityEngine.Vector3.zero;
                g4.localPosition = UnityEngine.Vector3.zero;
                h11.localPosition = UnityEngine.Vector3.zero;
                h12.localPosition = UnityEngine.Vector3.zero;
                Assert.That(PartyPickerStage.MatchFollow(gear, holder, 8), Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(holderRoot.gameObject);
                UnityEngine.Object.DestroyImmediate(gearRoot.gameObject);
            }
        }

        /// <summary>
        /// Lane B252: a chain only cloth is skinned to (Rikku's headband tails stood straight up as "sticks" over her
        /// head) hangs straight down from its root after the pose, each bone keeping its length; a bone shared with the
        /// body is not in a chain. Before the fix the chain kept its rest (pointing up).
        /// </summary>
        [Test]
        public void ClothOnlyChainsHangStraightDown()
        {
            var root = new UnityEngine.GameObject("c007").transform;
            try
            {
                var id = UnityEngine.Quaternion.identity;
                var head = Node("SkeletonNode_32", root, new UnityEngine.Vector3(0f, 10f, 0f), id);
                var b33 = Node("SkeletonNode_33", head, UnityEngine.Vector3.zero, id);
                var b34 = Node("SkeletonNode_34", b33, new UnityEngine.Vector3(0f, 1f, 0f), id);
                var b35 = Node("SkeletonNode_35", b34, new UnityEngine.Vector3(0.3f, 1f, 0f), id);
                var only = new System.Collections.Generic.Dictionary<UnityEngine.Transform, bool>
                    { [head] = false, [b33] = true, [b34] = true, [b35] = true };
                var chains = PartyPickerStage.ChainsOf(only);
                Assert.That(chains.Length, Is.EqualTo(1));
                Assert.That(chains[0], Is.EqualTo(new[] { b33, b34, b35 }));

                float l1 = UnityEngine.Vector3.Distance(b33.position, b34.position);
                float l2 = UnityEngine.Vector3.Distance(b34.position, b35.position);
                Assert.That(b35.position.y, Is.GreaterThan(b33.position.y)); // up, as drawn before
                PartyPickerStage.HangChains(chains);
                var down1 = (b34.position - b33.position).normalized;
                var down2 = (b35.position - b34.position).normalized;
                Assert.That(UnityEngine.Vector3.Dot(down1, UnityEngine.Vector3.down), Is.GreaterThan(0.999f));
                Assert.That(UnityEngine.Vector3.Dot(down2, UnityEngine.Vector3.down), Is.GreaterThan(0.999f));
                Assert.That(UnityEngine.Vector3.Distance(b33.position, b34.position), Is.EqualTo(l1).Within(1e-4f));
                Assert.That(UnityEngine.Vector3.Distance(b34.position, b35.position), Is.EqualTo(l2).Within(1e-4f));
                Assert.That(head.position, Is.EqualTo(new UnityEngine.Vector3(0f, 10f, 0f)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void BodyCapsulesKeepOnlyThoseAChainCanReachAndNotItsRoot()
        {
            var root = new UnityEngine.GameObject("c007").transform;
            try
            {
                var id = UnityEngine.Quaternion.identity;
                var a = Node("SkeletonNode_33", root, new UnityEngine.Vector3(0f, 10f, 0f), id);
                var b = Node("SkeletonNode_34", a, new UnityEngine.Vector3(0f, -1f, 0f), id);
                var chains = new[] { new[] { a, b } };
                var bind = UnityEngine.Matrix4x4.identity;
                var body = new[]
                {
                    // the head the chain is tied to: holds its root, dropped
                    new PartyPickerStage.BodyCapsule(root, bind, new UnityEngine.Vector3(0f, 10.2f, 0f), new UnityEngine.Vector3(0f, 9.9f, 0f), 0.4f),
                    // the chest just under it: kept
                    new PartyPickerStage.BodyCapsule(root, bind, new UnityEngine.Vector3(0f, 9.5f, -0.5f), new UnityEngine.Vector3(0f, 8.5f, -0.5f), 0.3f),
                    // a foot far below the chain's reach: dropped
                    new PartyPickerStage.BodyCapsule(root, bind, new UnityEngine.Vector3(0f, 1f, 0f), new UnityEngine.Vector3(0f, 0f, 0f), 0.3f),
                };
                var kept = PartyPickerStage.ClearOfChains(body, chains);
                Assert.That(kept.Length, Is.EqualTo(1));
                Assert.That(kept[0].A, Is.EqualTo(body[1].A));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void HungChainsDrapeOverTheBodyNotThroughIt()
        {
            // review B252: Rikku leans forward in her idle, so straight down from her headband runs through her chest;
            // a chain must hang as far down as the body lets it and no further
            var root = new UnityEngine.GameObject("c007").transform;
            try
            {
                var id = UnityEngine.Quaternion.identity;
                var a = Node("SkeletonNode_33", root, new UnityEngine.Vector3(0.1f, 10f, 0f), id);
                var b = Node("SkeletonNode_34", a, new UnityEngine.Vector3(0f, 1f, 0f), id);
                var c = Node("SkeletonNode_35", b, new UnityEngine.Vector3(0f, 1f, 0f), id);
                var d = Node("SkeletonNode_36", c, new UnityEngine.Vector3(0f, 1f, 0f), id);
                var chains = new[] { new[] { a, b, c, d } };
                // a torso, leaning under the chain's root: axis from (0,9.4,-0.3) to (0,7,-0.6), radius 0.5
                var body = new[]
                {
                    new PartyPickerStage.PosedCapsule(new UnityEngine.Vector3(0f, 9.4f, -0.3f), new UnityEngine.Vector3(0f, 7f, -0.6f), 0.5f),
                };
                PartyPickerStage.HangChains(chains, body);
                var joints = new[] { a, b, c, d };
                for (int i = 0; i + 1 < joints.Length; i++)
                {
                    var p = joints[i].position;
                    var q = joints[i + 1].position;
                    Assert.That(UnityEngine.Vector3.Distance(p, q), Is.EqualTo(1f).Within(1e-3f), "bone length kept");
                    for (int s = 0; s <= 10; s++)
                    {
                        var x = UnityEngine.Vector3.Lerp(p, q, s / 10f);
                        float dist = FFXU.Runtime.Effects.ClothFallback.DistanceToSegment(x, body[0].A, body[0].B);
                        Assert.That(dist, Is.GreaterThan(0.5f - 0.02f), $"bone {i} enters the body at {x}");
                    }
                }
                // still hanging: every bone goes down, the body slopes away under it, so the chain ends below its root
                Assert.That(b.position.y, Is.LessThan(a.position.y));
                Assert.That(c.position.y, Is.LessThan(b.position.y));
                Assert.That(d.position.y, Is.LessThan(c.position.y));
                Assert.That((b.position - a.position).normalized.y, Is.LessThan(-0.5f), "turned only as far as the body asks");
                // and with no body the same chain hangs straight through
                PartyPickerStage.HangChains(chains);
                Assert.That((d.position - a.position).normalized.y, Is.LessThan(-0.999f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void AFailedModelBasesReadIsNotCached()
        {
            // Review B257: an empty read (archive closed, read failed) must not stay cached for the session.
            PartyPickerStage.ResetModelBasesCacheForTest();
            int calls = 0;
            try
            {
                PartyPickerStage.ModelBasesReaderForTest = model =>
                {
                    if (System.Threading.Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("archive closed");
                    return new ushort[] { 2, 3 };
                };
                var failed = PartyPickerStage.LoadModelBasesAsync("w002");
                Assert.That(failed.Wait(5000), Is.True);
                Assert.That(failed.Result, Is.Empty, "a failed read gives no bases");
                var again = PartyPickerStage.LoadModelBasesAsync("w002");
                Assert.That(again.Wait(5000), Is.True);
                Assert.That(again.Result, Is.EqualTo(new ushort[] { 2, 3 }), "the next ask reads again");
                Assert.That(calls, Is.EqualTo(2));
                var cached = PartyPickerStage.LoadModelBasesAsync("w002");
                Assert.That(cached.IsCompleted, Is.True, "a good read is cached");
                Assert.That(calls, Is.EqualTo(2));
            }
            finally { PartyPickerStage.ResetModelBasesCacheForTest(); }
        }

        [Test]
        public void ModelBasesLoadRunsOffTheMainThreadAndCachesPerModel()
        {
            PartyPickerStage.ResetModelBasesCacheForTest();
            int mainThread = Environment.CurrentManagedThreadId;
            int calls = 0;
            var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
            using var gate = new System.Threading.ManualResetEventSlim(false);
            try
            {
                PartyPickerStage.ModelBasesReaderForTest = model =>
                {
                    int n = System.Threading.Interlocked.Increment(ref calls);
                    threads.Add(Environment.CurrentManagedThreadId);
                    if (n == 1) gate.Wait(2000);
                    return model == "w002" ? new ushort[] { 2, 3 } : new ushort[] { 5 };
                };

                // Concurrent requests for the same model share one worker read off the main thread.
                var t1 = PartyPickerStage.LoadModelBasesAsync("w002");
                var t2 = PartyPickerStage.LoadModelBasesAsync("w002");
                Assert.That(ReferenceEquals(t1, t2), Is.True, "in-flight requests share one task");
                gate.Set();
                Assert.That(t1.Wait(5000), Is.True, "first load finishes");
                Assert.That(t1.Result, Is.EqualTo(new ushort[] { 2, 3 }));

                // Subsequent request for the same model returns the cached array immediately with no extra read.
                var t3 = PartyPickerStage.LoadModelBasesAsync("w002");
                Assert.That(t3.IsCompleted, Is.True, "cached hit is already completed");
                Assert.That(ReferenceEquals(t1.Result, t3.Result), Is.True, "same cached array, zero allocation");

                // Another model reads once on a worker thread.
                var t4 = PartyPickerStage.LoadModelBasesAsync("w045");
                Assert.That(t4.Wait(5000), Is.True, "second model load finishes");
                Assert.That(t4.Result, Is.EqualTo(new ushort[] { 5 }));

                Assert.That(calls, Is.EqualTo(2), "one read per distinct model");
                Assert.That(threads.Count, Is.EqualTo(2));
                foreach (int tid in threads)
                    Assert.That(tid, Is.Not.EqualTo(mainThread), "archive read must run off the main thread");
            }
            finally
            {
                gate.Set();
                PartyPickerStage.ResetModelBasesCacheForTest();
            }
        }

        [Test]
        public void GearCrossingScreenEdgeIsBroughtInsideWhileUnclippedMembersKeepTodaysFraming()
        {
            const float stageAspect = PartyPickerStage.StageAspect;
            var card = new Rect(0f, 0f, 165f, 350f); // halfH = 175, cardCenterX = 82.5
            float halfH = 0.5f * card.height;
            float cardCenterX = card.x + 0.5f * card.width;

            // 1. A member whose gear does not cross the cell or screen edge keeps exactly today's framing (zero shift, body centred).
            var (midShift, midScale) = PickerFraming.FitCellHorizontal(-0.55f, 0.55f, stageAspect);
            Assert.That(midShift, Is.EqualTo(0f));
            Assert.That(midScale, Is.EqualTo(1f));
            var midQuad = PickerFraming.PlaceOverflowQuad(card, stageAspect, -0.55f, 0.55f, midShift, safeLeft: -250f, safeRight: 950f);
            Assert.That(midQuad.height, Is.EqualTo(card.height).Within(1e-4f));
            Assert.That(midQuad.center.x, Is.EqualTo(cardCenterX).Within(1e-4f));

            // 2. A member with wide left-pointing gear (Tidus's sword) in a middle slot: off-axis frustum captures the sword
            //    with zero body shrink (scale = 1), and PlaceOverflowQuad cancels camShift so the body stays at cardCenterX.
            var (wideShift, wideScale) = PickerFraming.FitCellHorizontal(-1.35f, 0.60f, stageAspect, margin: 0.04f);
            Assert.That(wideScale, Is.EqualTo(1f), "wide sword fits in stage cell without shrinking body");
            Assert.That(wideShift, Is.LessThan(0f), "frustum shifts left to include the blade tip");
            var midWideQuad = PickerFraming.PlaceOverflowQuad(card, stageAspect, -1.35f, 0.60f, wideShift, safeLeft: -350f, safeRight: 950f);
            float bodyU = 0.5f - 0.5f * wideShift / stageAspect;
            float bodyScreenX = midWideQuad.xMin + bodyU * midWideQuad.width;
            Assert.That(bodyScreenX, Is.EqualTo(cardCenterX).Within(1e-3f), "unclamped body keeps exact card centre");

            // 3. The same wide-gear member on the leftmost card (safeLeft = -30): shifted right just enough to keep the blade tip inside safeLeft.
            const float safeLeft = -30f;
            var leftClamped = PickerFraming.PlaceOverflowQuad(card, stageAspect, -1.35f, 0.60f, wideShift, safeLeft: safeLeft, safeRight: 1100f);
            Assert.That(leftClamped.height, Is.EqualTo(card.height).Within(1e-4f), "body is never shrunk");
            float tipU = 0.5f + 0.5f * (-1.35f - wideShift) / stageAspect;
            Assert.That(tipU, Is.GreaterThan(0f).And.LessThan(1f), "blade tip stays inside the offscreen cell");
            float tipScreenX = leftClamped.xMin + tipU * leftClamped.width;
            Assert.That(tipScreenX, Is.EqualTo(safeLeft).Within(1e-3f), "blade tip lands cleanly inside the left safe screen edge");

            // 4. A member with wide right-pointing gear (Auron's greatsword) on the rightmost card (safeRight = 195): brought inside safeRight.
            var (rightShift, rightScale) = PickerFraming.FitCellHorizontal(-0.50f, 1.15f, stageAspect, margin: 0.04f);
            Assert.That(rightScale, Is.EqualTo(1f));
            const float safeRight = 195f;
            var rightClamped = PickerFraming.PlaceOverflowQuad(card, stageAspect, -0.50f, 1.15f, rightShift, safeLeft: -1000f, safeRight: safeRight);
            Assert.That(rightClamped.height, Is.EqualTo(card.height).Within(1e-4f));
            float swordTipU = 0.5f + 0.5f * (1.15f - rightShift) / stageAspect;
            float swordTipScreenX = rightClamped.xMin + swordTipU * rightClamped.width;
            Assert.That(swordTipScreenX, Is.EqualTo(safeRight).Within(1e-3f), "greatsword tip lands cleanly inside the right safe screen edge");
            // And the same member with plenty of room (21:9) is not shifted at all.
            var rightWide = PickerFraming.PlaceOverflowQuad(card, stageAspect, -0.50f, 1.15f, rightShift, safeLeft: -1000f, safeRight: cardCenterX + 1.15f * halfH + 40f);
            float rightBodyU = 0.5f - 0.5f * rightShift / stageAspect;
            Assert.That(rightWide.xMin + rightBodyU * rightWide.width, Is.EqualTo(cardCenterX).Within(1e-3f));
        }

        [Test]
        public void OffAxisPerspectiveMapsShiftedFrustumExactlyToCellUv()
        {
            const float fov = 18f, aspect = PartyPickerStage.StageAspect, near = 1f, far = 20f;
            // Zero shift matches Matrix4x4.Perspective bit-for-bit.
            var sym = PickerFraming.OffAxisPerspective(fov, aspect, 0f, near, far);
            var std = UnityEngine.Matrix4x4.Perspective(fov, aspect, near, far);
            for (int i = 0; i < 16; i++)
                Assert.That(sym[i], Is.EqualTo(std[i]).Within(1e-6f));

            // Non-zero camShift shifts NDC x by -camShift / aspect at any depth.
            const float camShift = -0.25f;
            var proj = PickerFraming.OffAxisPerspective(fov, aspect, camShift, near, far);
            float tanHalf = UnityEngine.Mathf.Tan(fov * 0.5f * UnityEngine.Mathf.Deg2Rad);
            foreach (float depth in new[] { 3.5f, 8.0f })
            {
                foreach (float p in new[] { camShift - aspect, 0f, camShift + aspect })
                {
                    var camPt = new UnityEngine.Vector4(p * depth * tanHalf, 0f, -depth, 1f);
                    var clip = proj * camPt;
                    float ndcX = clip.x / clip.w;
                    float expected = (p - camShift) / aspect;
                    Assert.That(ndcX, Is.EqualTo(expected).Within(1e-5f), $"depth={depth} p={p}");
                }
            }

            // Ultra-wide gear exceeding 2 * (stageAspect - margin) falls back to scaling so nothing clips.
            var (ultraShift, ultraScale) = PickerFraming.FitCellHorizontal(-2.0f, 1.6f, aspect, margin: 0.04f);
            Assert.That(ultraScale, Is.GreaterThan(1f));
            Assert.That((-2.0f / ultraScale) - ultraShift, Is.GreaterThanOrEqualTo(-(aspect - 0.04f) - 1e-4f));
            Assert.That((1.6f / ultraScale) - ultraShift, Is.LessThanOrEqualTo((aspect - 0.04f) + 1e-4f));

            // ScreenOverflow: zero whenever gear fits within clean plinth shift; positive past it.
            Assert.That(PickerFraming.ScreenOverflow(-0.6f, 0.6f, -0.7f, 5.0f, 0.2f), Is.EqualTo(0f));
            Assert.That(PickerFraming.ScreenOverflow(-0.85f, 0.5f, -0.7f, 5.0f, 0.2f), Is.EqualTo(0f));
            Assert.That(PickerFraming.ScreenOverflow(-1.35f, 0.5f, -0.7f, 5.0f, 0.2f), Is.EqualTo(0.45f).Within(1e-4f));
            Assert.That(PickerFraming.ScreenOverflow(-0.5f, 1.15f, -5.0f, 0.7f, 0.2f), Is.EqualTo(0.25f).Within(1e-4f));
        }

        /// <summary>
        /// Lane B285: PartyPickerView HP bars and values follow lane B94's single rule (<see cref="BattleHudView.ClassifyHp"/>
        /// via <see cref="PartyBars.ClassifyHp"/>): orange below 50%, red-orange at or below 25%, KO wins over both,
        /// styled in both Remastered and Classic looks.
        /// </summary>
        [Test]
        public void CardHpBarUsesB94ColoursAcrossAllBoundariesAndBothLooks()
        {
            var root = new VisualElement();
            var view = new PartyPickerView(root);
            try
            {
                var card = view.CardElement(0);
                Assert.That(card, Is.Not.Null);
                var hpBar = card!.Q(className: "picker-hp-bar");
                var hpLabel = card.Q<Label>(className: "picker-hp");
                Assert.That(hpBar, Is.Not.Null);
                Assert.That(hpLabel, Is.Not.Null);

                void Check(uint hp, uint maxHp, bool ko, BattleHudView.HpState expected, string label)
                {
                    view.BindCardForTest(0, new PickerRow
                    {
                        Row = 0,
                        Character = 0,
                        Name = "Tidus",
                        Hp = hp,
                        MaxHp = maxHp,
                        Mp = 10,
                        MaxMp = 20,
                        Level = 1,
                        Ko = ko,
                    });
                    bool wantLow = expected == BattleHudView.HpState.Low;
                    bool wantCrit = expected == BattleHudView.HpState.Critical;
                    bool wantKo = expected == BattleHudView.HpState.Ko;
                    Assert.That(hpBar!.ClassListContains(PartyPickerView.HpLowClass), Is.EqualTo(wantLow), $"{label}: bar low");
                    Assert.That(hpBar.ClassListContains(PartyPickerView.HpCriticalClass), Is.EqualTo(wantCrit), $"{label}: bar critical");
                    Assert.That(hpBar.ClassListContains(PartyPickerView.HpKoClass), Is.EqualTo(wantKo), $"{label}: bar ko");
                    Assert.That(hpLabel!.ClassListContains(PartyPickerView.HpLowClass), Is.EqualTo(wantLow), $"{label}: label low");
                    Assert.That(hpLabel.ClassListContains(PartyPickerView.HpCriticalClass), Is.EqualTo(wantCrit), $"{label}: label critical");
                    Assert.That(hpLabel.ClassListContains(PartyPickerView.HpKoClass), Is.EqualTo(wantKo), $"{label}: label ko");
                    Assert.That(hpBar.ClassListContains(PartyPickerView.HpLowClass) && hpBar.ClassListContains(PartyPickerView.HpCriticalClass),
                        Is.False, $"{label}: low and critical are mutually exclusive");
                }

                // All boundaries through the picker's own Card.Bind path.
                Check(100, 100, false, BattleHudView.HpState.Normal, "full (100%)");
                Check(50, 100, false, BattleHudView.HpState.Normal, "50% exact");
                Check(49, 100, false, BattleHudView.HpState.Low, "49% (orange)");
                Check(26, 100, false, BattleHudView.HpState.Low, "26% (orange)");
                Check(25, 100, false, BattleHudView.HpState.Critical, "25% exact (red-orange)");
                Check(24, 100, false, BattleHudView.HpState.Critical, "24% (red-orange)");
                Check(1, 100, false, BattleHudView.HpState.Critical, "1% (red-orange)");
                Check(0, 100, false, BattleHudView.HpState.Ko, "0/100 (KO)");
                Check(0, 0, false, BattleHudView.HpState.Normal, "0/0 (empty slot)");
                Check(40, 100, true, BattleHudView.HpState.Ko, "KO wins over Low HP");
                Check(20, 100, true, BattleHudView.HpState.Ko, "KO wins over Critical HP");
                Check(100, 100, true, BattleHudView.HpState.Ko, "KO wins over Full HP");
                // Non-round boundaries match BattleHudView.ClassifyHp exactly.
                Check(500, 999, false, BattleHudView.HpState.Normal, "500/999 Normal");
                Check(499, 999, false, BattleHudView.HpState.Low, "499/999 Low");
                Check(250, 999, false, BattleHudView.HpState.Low, "250/999 Low");
                Check(249, 999, false, BattleHudView.HpState.Critical, "249/999 Critical");
                // Healing back to 50% / full clears all warning classes.
                Check(50, 100, false, BattleHudView.HpState.Normal, "healed to 50%");
                Check(100, 100, false, BattleHudView.HpState.Normal, "healed to full");

                // Both Remastered and Classic looks style all three B94 tiers in order (low -> critical -> ko).
                string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-party-picker.uss"));
                int remLowBar = uss.IndexOf(".picker-hp-bar.picker-hp-low", StringComparison.Ordinal);
                int remCritBar = uss.IndexOf(".picker-hp-bar.picker-hp-critical", StringComparison.Ordinal);
                int remKoBar = uss.IndexOf(".picker-hp-bar.picker-hp-ko", StringComparison.Ordinal);
                Assert.That(remLowBar, Is.GreaterThanOrEqualTo(0), "Remastered orange low rule present");
                Assert.That(remCritBar, Is.GreaterThan(remLowBar), "Remastered critical rule after low");
                Assert.That(remKoBar, Is.GreaterThan(remCritBar), "Remastered KO rule after critical");
                Assert.That(uss.Substring(remLowBar, remCritBar - remLowBar), Does.Contain("#ffb044"));
                Assert.That(uss.Substring(remCritBar, remKoBar - remCritBar), Does.Contain("#ff9052"));
                Assert.That(uss.Substring(remKoBar, Math.Min(120, uss.Length - remKoBar)), Does.Contain("#ff9d8a"));

                int clsLowBar = uss.IndexOf(".picker-classic .picker-hp-bar.picker-hp-low", StringComparison.Ordinal);
                int clsCritBar = uss.IndexOf(".picker-classic .picker-hp-bar.picker-hp-critical", StringComparison.Ordinal);
                int clsKoBar = uss.IndexOf(".picker-classic .picker-hp-bar.picker-hp-ko", StringComparison.Ordinal);
                Assert.That(clsLowBar, Is.GreaterThanOrEqualTo(0), "Classic orange low rule present");
                Assert.That(clsCritBar, Is.GreaterThan(clsLowBar), "Classic critical rule after low");
                Assert.That(clsKoBar, Is.GreaterThan(clsCritBar), "Classic KO rule after critical");
                Assert.That(uss.Substring(clsLowBar, clsCritBar - clsLowBar), Does.Contain("#ffb044"));
                Assert.That(uss.Substring(clsCritBar, clsKoBar - clsCritBar), Does.Contain("#ff9052"));
                Assert.That(uss.Substring(clsKoBar, Math.Min(120, uss.Length - clsKoBar)), Does.Contain("#ff9d8a"));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void CellDrawsSortHeldWeaponAndArmourOpaquesBeforeBodyCardFringes()
        {
            // Review (B336): ordered character card fringes draw with ZWrite Off (q3020..3099), so opaque and card-core
            // draws of held weapons and armour (q2000/q2450) must sort before all character card fringes (matching
            // BattlePortraits) instead of overwriting hair/cloth fringes behind them.
            var body = new System.Collections.Generic.List<PartyPickerStage.DrawCall>
            {
                new PartyPickerStage.DrawCall { Submesh = 0, Pass = 0, Queue = 2000 },
                new PartyPickerStage.DrawCall { Submesh = 1, Pass = 7, Queue = ClassicMaterials.CardCoreQueue },
                new PartyPickerStage.DrawCall { Submesh = 1, Pass = 0, Queue = 3099 },
            };
            var weapon = new System.Collections.Generic.List<PartyPickerStage.DrawCall>
            {
                new PartyPickerStage.DrawCall { Submesh = 10, Pass = 0, Queue = 2000 },
                new PartyPickerStage.DrawCall { Submesh = 11, Pass = 7, Queue = ClassicMaterials.CardCoreQueue },
                new PartyPickerStage.DrawCall { Submesh = 11, Pass = 0, Queue = 3099 },
            };
            var armour = new System.Collections.Generic.List<PartyPickerStage.DrawCall>
            {
                new PartyPickerStage.DrawCall { Submesh = 20, Pass = 0, Queue = 2000 },
            };
            var scratch = new System.Collections.Generic.List<PartyPickerStage.DrawCall>();

            var merged = PartyPickerStage.CellDrawsOf(body, weapon, armour, scratch);
            Assert.That(merged.Count, Is.EqualTo(7));
            Assert.That(merged[0].Queue, Is.EqualTo(2000));
            Assert.That(merged[1].Queue, Is.EqualTo(2000));
            Assert.That(merged[2].Queue, Is.EqualTo(2000));
            Assert.That(merged[3].Queue, Is.EqualTo(ClassicMaterials.CardCoreQueue));
            Assert.That(merged[4].Queue, Is.EqualTo(ClassicMaterials.CardCoreQueue));
            Assert.That(merged[5].Queue, Is.EqualTo(3099));
            Assert.That(merged[6].Queue, Is.EqualTo(3099));
            Assert.That(merged[5].Submesh, Is.EqualTo(1), "stable order preserves body fringe before weapon fringe at equal queue");
            Assert.That(merged[6].Submesh, Is.EqualTo(11));

            // No gear: returns the body list directly without copying.
            Assert.That(PartyPickerStage.CellDrawsOf(body, null, null, scratch), Is.SameAs(body));
        }

        [Test]
        public void HighlightedCardDrawsInFrontOfNeighboursForCursorAndHover()
        {
            // Lane B382: highlighted (cursor / hover) member must draw last (in front of neighbours) while
            // unhighlighted members preserve lineup order; works for keys/pad cursor and mouse hover.
            var marks = new PartyPickerStage.Mark[7];
            var order = new int[7];

            // 1. Cursor on leftmost card (Tidus, slot 0): slot 0 draws last (in front of Wakka [1] et al.).
            marks[0] = PartyPickerStage.Mark.Cursor;
            int n = PickerDrawOrder.Build(marks, 7, hoverOverCursor: false, order);
            Assert.That(n, Is.EqualTo(7));
            Assert.That(order[6], Is.EqualTo(0), "cursor on slot 0 draws in front of neighbours");
            Assert.That(order[0], Is.EqualTo(1));
            Assert.That(order[5], Is.EqualTo(6));

            // 2. Cursor on middle card (slot 3): slot 3 draws last.
            Array.Clear(marks, 0, marks.Length);
            marks[3] = PartyPickerStage.Mark.Cursor;
            PickerDrawOrder.Build(marks, 7, hoverOverCursor: false, order);
            Assert.That(order[6], Is.EqualTo(3), "cursor on middle slot draws last");
            Assert.That(order[0..6], Is.EqualTo(new[] { 0, 1, 2, 4, 5, 6 }));

            // 3. Mouse hover on slot 1 while cursor is on slot 0 (hover more recent): slot 1 draws on top.
            Array.Clear(marks, 0, marks.Length);
            marks[0] = PartyPickerStage.Mark.Cursor;
            marks[1] = PartyPickerStage.Mark.Hover;
            PickerDrawOrder.Build(marks, 7, hoverOverCursor: true, order);
            Assert.That(order[6], Is.EqualTo(1), "hovered neighbour draws in front of cursor when mouse hovered");
            Assert.That(order[5], Is.EqualTo(0), "cursor stays in front of unhighlighted members");

            // 4. Keys/pad moved cursor to slot 0 while mouse rests on slot 1: cursor draws on top.
            PickerDrawOrder.Build(marks, 7, hoverOverCursor: false, order);
            Assert.That(order[6], Is.EqualTo(0), "cursor draws in front when keys/pad moved more recently");
            Assert.That(order[5], Is.EqualTo(1));

            // 5. All-target mode (all Cursor): keeps natural lineup order 0..6.
            for (int i = 0; i < 7; i++) marks[i] = PartyPickerStage.Mark.Cursor;
            PickerDrawOrder.Build(marks, 7, hoverOverCursor: false, order);
            Assert.That(order, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6 }));
        }

        [Test]
        public void TidusFacesCameraMoreAndRikkuUsesModestCameraAngle()
        {
            // Lane B426: every member (including Tidus) shares the camera-facing semicircle arc with no character
            // yaw bias away from the lens, and FFX-2 Rikku keeps her gently elevated modest camera pitch.
            foreach (var member in new[] { "c001", "c002", "c003", "c004", "c005", "c006", "c007" })
                Assert.That(PickerFraming.CharacterYawOffset(member), Is.EqualTo(0f), $"{member} keeps default camera-facing yaw");

            var tidusDir = PartyPickerStage.CellViewDirForTest(0, 7, focus: 1f, strip: false, "c001", "c001");
            var yunaDir = PartyPickerStage.CellViewDirForTest(0, 7, focus: 1f, strip: false, "c002", "c002");
            Assert.That(Vector3.Angle(tidusDir, yunaDir), Is.LessThan(0.01f),
                "Tidus faces the camera at the same angle as other party members");

            // FFX-2 Rikku gets a slightly elevated camera angle (higher pitch, never looking upward) for modesty.
            float x2RikkuPitch = PickerFraming.CharacterPitchOffset("c007", "x2_c026");
            Assert.That(x2RikkuPitch, Is.GreaterThan(0.03f), "FFX-2 Rikku elevates camera pitch for a modest angle");
            var x2RikkuDir = PartyPickerStage.CellViewDirForTest(4, 7, focus: 1f, strip: false, "c007", "x2_c026");
            var defaultDir = PartyPickerStage.CellViewDirForTest(4, 7, focus: 1f, strip: false, "c002", "c002");
            Assert.That(x2RikkuDir.y, Is.GreaterThan(defaultDir.y + 0.03f), "FFX-2 Rikku camera looks gently downward");
        }

        [Test]
        public void X2ModelsUseFfxBattleIdleAndKeepFfxWeaponsWhenRetargeted()
        {
            // Lane B382: FFX-2 Yuna (x2_c001) and Rikku (x2_c026) play their FFX battle idles (retargeted)
            // and keep their equipped FFX weapons when retargeting is ready.
            Assert.That(PartyPickerStage.ResolveIdleModel("c002", "x2_c001", hasRetarget: true), Is.EqualTo("c002"));
            Assert.That(PartyPickerStage.ResolveIdleModel("c007", "x2_c026", hasRetarget: true), Is.EqualTo("c007"));
            Assert.That(PartyPickerStage.ResolveIdleModel("c002", "x2_c201", hasRetarget: true), Is.EqualTo("c002"));
            Assert.That(PartyPickerStage.ResolveIdleModel("c007", "x2_c202", hasRetarget: true), Is.EqualTo("c007"));
            Assert.That(ReserveIdle.BattleIdle(PartyPickerStage.ResolveIdleModel("c002", "x2_c001", true)), Is.EqualTo(0x1047));
            Assert.That(ReserveIdle.BattleIdle(PartyPickerStage.ResolveIdleModel("c007", "x2_c026", true)), Is.EqualTo(0x1000));

            Assert.That(PartyPickerStage.ResolveWeaponModel("c002", "x2_c001", "w002", hasRetarget: true), Is.EqualTo("w002"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c007", "x2_c026", "w056", hasRetarget: true), Is.EqualTo("w056"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c002", "x2_c201", "w002", hasRetarget: true), Is.EqualTo("w002"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c007", "x2_c202", "w056", hasRetarget: true), Is.EqualTo("w056"));

            // Without a retarget rig (fallback): falls back to the model's own idle and hides unmapped weapons.
            Assert.That(PartyPickerStage.ResolveIdleModel("c002", "x2_c001", hasRetarget: false), Is.EqualTo("x2_c001"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c002", "x2_c001", "w002", hasRetarget: false), Is.EqualTo(""));

            // Normal FFX models keep their own idle and weapon regardless.
            Assert.That(PartyPickerStage.ResolveIdleModel("c001", "c001", hasRetarget: false), Is.EqualTo("c001"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c001", "c001", "w001", hasRetarget: false), Is.EqualTo("w001"));
        }

        [Test]
        public void WeddingDressUsesYunasBattleIdleAndKeepsHerStaff()
        {
            // Lane B439: the wedding dress (c043 standard, c121 HD) has its own skeleton like FFX-2 Yuna, so the picker
            // and status page pose it with Yuna's FFX battle idle through the retarget and keep her equipped staff.
            foreach (string dress in new[] { "c043", "c121" })
            {
                Assert.That(PartyPickerStage.ResolveIdleModel("c002", dress, hasRetarget: true), Is.EqualTo("c002"), dress);
                Assert.That(PartyPickerStage.ResolveWeaponModel("c002", dress, "w002", hasRetarget: true), Is.EqualTo("w002"), dress);
                Assert.That(PartyPickerStage.ResolveIdleModel("c002", dress, hasRetarget: false), Is.EqualTo(dress), dress);
                Assert.That(PartyPickerStage.ResolveWeaponModel("c002", dress, "w002", hasRetarget: false), Is.EqualTo(""), dress);
            }
            Assert.That(ReserveIdle.BattleIdle(PartyPickerStage.ResolveIdleModel("c002", "c121", true)), Is.EqualTo(0x1047));
            // Seymour's wedding robes (c044/c122) are not an outfit swap and keep their own idle and weapon.
            Assert.That(PartyPickerStage.ResolveIdleModel("c122", "c122", hasRetarget: false), Is.EqualTo("c122"));
            Assert.That(PartyPickerStage.ResolveWeaponModel("c044", "c044", "w044", hasRetarget: false), Is.EqualTo("w044"));
        }

        [Test]
        public void DirectHoverTransferClearsPreviousHoverMarkAndEnsembleLayerPreservesHitAreas()
        {
            // Review B382: PickerEnsembleLayer must sit behind picker-cards with PickingMode.Ignore so card hit areas
            // stay unchanged, and moving hover directly from slot A to slot B without an intervening leave must clear
            // slot A's Mark.Hover so only one card stays hover-highlighted.
            var root = new VisualElement();
            var view = new PartyPickerView(root);
            try
            {
                var panel = root.Q("picker-panel");
                var modelsLayer = root.Q("picker-models-layer");
                var cards = root.Q("picker-cards");
                Assert.That(panel, Is.Not.Null);
                Assert.That(modelsLayer, Is.Not.Null);
                Assert.That(cards, Is.Not.Null);
                Assert.That(panel!.IndexOf(modelsLayer!), Is.LessThan(panel.IndexOf(cards!)),
                    "ensemble model layer draws behind stat plinths");
                Assert.That(modelsLayer!.pickingMode, Is.EqualTo(PickingMode.Ignore),
                    "ensemble model layer must never steal pointer hit-testing from cards");
                Assert.That(view.CardElement(0)!.pickingMode, Is.EqualTo(PickingMode.Position));

                var rows = new[]
                {
                    new PickerRow { Row = 0, Character = 0, Name = "Tidus", IsCursor = true, Hp = 100, MaxHp = 100 },
                    new PickerRow { Row = 1, Character = 4, Name = "Wakka", IsCursor = false, Hp = 100, MaxHp = 100 },
                    new PickerRow { Row = 2, Character = 6, Name = "Rikku", IsCursor = false, Hp = 100, MaxHp = 100 },
                };
                view.OpenSelectForTest(rows);
                Assert.That(view.Stage.MarkOf(0), Is.EqualTo(PartyPickerStage.Mark.Cursor));
                Assert.That(view.Stage.MarkOf(1), Is.EqualTo(PartyPickerStage.Mark.None));
                Assert.That(view.Stage.MarkOf(2), Is.EqualTo(PartyPickerStage.Mark.None));

                view.HoverForTest(1, true);
                Assert.That(view.Stage.MarkOf(1), Is.EqualTo(PartyPickerStage.Mark.Hover));

                // Direct hover transfer to slot 2 without an intervening leave on slot 1:
                view.HoverForTest(2, true);
                Assert.That(view.Stage.MarkOf(2), Is.EqualTo(PartyPickerStage.Mark.Hover));
                Assert.That(view.Stage.MarkOf(1), Is.EqualTo(PartyPickerStage.Mark.None),
                    "previous hover slot must be cleared when hover moves directly to another slot");
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void BoneDriverElementTransformPrefersPrimaryAndAllocatesZeroBytes()
        {
            // Review B382: PartyPickerStage.PoseGear queries BoneDriver.ElementTransform every animated frame; reading
            // Transform.name per call marshalled fresh strings (64 B/call -> 320-512 B/frame). Pre-indexing elements at
            // construction must keep primary SkeletonNode_N precedence while allocating 0 B per lookup.
            var root = new GameObject("Root");
            var mesh = new Mesh();
            try
            {
                var dup = new GameObject("SkeletonNode1_13").transform;
                dup.SetParent(root.transform, false);
                var primary = new GameObject("SkeletonNode_13").transform;
                primary.SetParent(root.transform, false);
                var solo = new GameObject("SkeletonNode2_50").transform;
                solo.SetParent(root.transform, false);

                var smrGo = new GameObject("Body");
                smrGo.transform.SetParent(root.transform, false);
                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = new[] { dup, primary, solo };

                var inst = new ClassicLibrary.Instance(root);
                inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0u, 0));
                var driver = new StateView3D.BoneDriver(inst);

                Assert.That(driver.ElementTransform(13), Is.SameAs(primary), "primary SkeletonNode_13 beats SkeletonNode1_13");
                Assert.That(driver.ElementTransform(50), Is.SameAs(solo), "numbered fallback still resolves when no primary exists");
                Assert.That(driver.ElementTransform(99), Is.Null);

                // Warm up then assert 0 B allocated over 20 steady-state lookups.
                _ = driver.ElementTransform(13);
                long delta = FFXU.Runtime.Allocation.AllocCounter.Available ? Allocations.LeastBytes(() =>
                {
                    long b0 = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    for (int i = 0; i < 20; i++)
                    {
                        _ = driver.ElementTransform(13);
                        _ = driver.ElementTransform(50);
                    }
                    return FFXU.Runtime.Allocation.AllocCounter.Since(b0);
                }) : 0L;
                Assert.That(delta, Is.EqualTo(0L), "BoneDriver.ElementTransform must not allocate per frame");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }


        [Test]
        public void TidusLeftEdgeStaysOnPlinthAt16By9WithoutShiftingOntoWakka()
        {
            // Review B382: at 16:9 (1920x1080), Tidus's sword extends viewer-left and slightly back (-X, +Z).
            // Searching only +yaw capped at +48 deg left ov=0.62 -> PlaceOverflowQuad shifted Tidus +257 px directly
            // onto Wakka's plinth (cardWidth=250 px). Searching -yaw swings the camera viewer-right toward Tidus's
            // face AND foreshortens his sword cleanly so he stays over his own plinth without overlapping Wakka.
            var stage = new PartyPickerStage();
            var root = new GameObject("c001_test");
            var mesh = new Mesh();
            try
            {
                var mat = new Material(Shader.Find("Hidden/InternalErrorShader"));
                var head = new GameObject("SkeletonNode_1").transform;
                var feet = new GameObject("SkeletonNode_2").transform;
                var swordTip = new GameObject("SkeletonNode_50").transform;
                head.SetParent(root.transform, false);
                feet.SetParent(root.transform, false);
                swordTip.SetParent(root.transform, false);
                // Note: StageCore sets root.localRotation = Euler(0, 0, 180) (flips local X and Y).
                // In world space after FlipXY: head at (0, +1.0, 0), feet at (0, -1.0, 0),
                // sword tip at world (-1.55, 0, -0.25) -> local (+1.55, 0, -0.25), matching live c001's +yaw curve.
                head.localPosition = new Vector3(0f, -1.0f, 0f);
                feet.localPosition = new Vector3(0f, 1.0f, 0f);
                swordTip.localPosition = new Vector3(1.55f, 0f, -0.25f);

                var smrGo = new GameObject("Body");
                smrGo.transform.SetParent(root.transform, false);
                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.sharedMaterial = mat;
                smr.bones = new[] { head, feet, swordTip };

                var inst = new ClassicLibrary.Instance(root);
                inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0u, 0));
                stage.StageMemberForTest("c001", inst);

                const System.Reflection.BindingFlags Priv = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var cellsField = typeof(PartyPickerStage).GetField("_cells", Priv)!;
                var cells = (Array)cellsField.GetValue(stage)!;
                var member = cells.GetValue(0)!;
                member.GetType().GetField("Centre")!.SetValue(member, root.transform.position);
                member.GetType().GetField("HalfHeight")!.SetValue(member, 1.15f);
                typeof(PartyPickerStage).GetField("_cellCount", Priv)!.SetValue(stage, 7);

                // Exact 1920x1080 16:9 slot-0 budget from live devsave=109 measurement:
                stage.SetCellScreenBudget(0, safePMin: -0.544f, safePMax: 5.903f, maxShiftP: 0.247f);
                stage.Tick(null, null, paused: true);

                stage.CellExtent(0, out float pMin, out float pMax, out float camShift, out _);
                var elemRect = new Rect(0f, 0f, 250f, 590f); // halfH = 295 px
                float halfH = 0.5f * elemRect.height;
                float safeLeft = 0.5f * elemRect.width + (-0.544f) * halfH;
                float safeRight = 0.5f * elemRect.width + 5.903f * halfH;
                var quad = PickerFraming.PlaceOverflowQuad(elemRect, PartyPickerStage.StageAspect, pMin, pMax, camShift, safeLeft, safeRight);
                float bodyX = quad.center.x - camShift * halfH;
                float shiftPx = bodyX - elemRect.center.x;
                var gearScaleArr = (float[])typeof(PartyPickerStage).GetField("_cellGearScale", Priv)!.GetValue(stage)!;
                Assert.That(gearScaleArr[0], Is.GreaterThan(1f),
                    "16:9 slot-0 sword overflow fits by framing scale rather than turning sideways");
                Assert.That(shiftPx, Is.LessThan(elemRect.width * 0.45f),
                    $"Tidus shifted +{shiftPx:F0} px (cardWidth={elemRect.width:F0} px) onto Wakka's plinth (pMin={pMin:F3}, pMax={pMax:F3})");

                // On a wider ultrawide budget where clean shift fits his sword, scale stays smaller / closer to 1:
                stage.SetCellScreenBudget(0, safePMin: -0.95f, safePMax: 7.0f, maxShiftP: 0.34f);
                stage.Tick(null, null, paused: true);
                Assert.That(gearScaleArr[0], Is.LessThan(1.25f),
                    "wider ultrawide budget needs little or no pull-back while keeping Tidus facing the camera");

                UnityEngine.Object.DestroyImmediate(mat);
            }
            finally
            {
                stage.Dispose();
                UnityEngine.Object.DestroyImmediate(mesh);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Lane B480: a figure standing on its feet (world y -1) with its head at +1, plus a dress chain hanging to
        /// world y -3 (two nodes under a waist node) and a mesh that reaches as far. The root turns half about z as
        /// the stage does, so local y is flipped. <paramref name="clothDress"/> skins the dress to a cloth submesh.
        /// </summary>
        private static (GameObject Root, ClassicLibrary.Instance Inst, Mesh Mesh, Transform Head, Transform Feet)
            DressedFigure(string name, bool clothDress)
        {
            var root = new GameObject(name);
            // y is where the node stands once staged; the stage's half turn about z flips it, so it is built at -y
            Transform Node(int element, Transform parent, float y)
            {
                var t = new GameObject("SkeletonNode_" + element).transform;
                t.SetParent(parent, false);
                t.position = new Vector3(0f, -y, 0f);
                return t;
            }
            var hips = Node(5, root.transform, 0f);
            var head = Node(1, root.transform, 1f);
            var feet = Node(2, root.transform, -1f);
            var hem = Node(3, hips, -2f);
            var train = Node(4, hem, -3f);
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(0f, -1f, 0f), new Vector3(0.2f, 1f, 0f), new Vector3(-0.2f, 1f, 0f),
                    new Vector3(0f, 2f, 0f), new Vector3(0.4f, 3f, 0f), new Vector3(-0.4f, 3f, 0f),
                },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            var w = new BoneWeight[6];
            w[0] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            w[1] = new BoneWeight { boneIndex0 = 1, weight0 = 1f };
            w[2] = new BoneWeight { boneIndex0 = 2, weight0 = 1f };
            w[3] = new BoneWeight { boneIndex0 = 3, weight0 = 1f };
            w[4] = new BoneWeight { boneIndex0 = 4, weight0 = 1f };
            w[5] = new BoneWeight { boneIndex0 = 4, weight0 = 1f };
            mesh.boneWeights = w;
            mesh.bindposes = new Matrix4x4[5];
            var smrGo = new GameObject("Body");
            smrGo.transform.SetParent(root.transform, false);
            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { feet, head, hips, hem, train };
            var inst = new ClassicLibrary.Instance(root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0u, 0,
                clothSubmeshes: clothDress ? new[] { false, true } : null));
            return (root, inst, mesh, head, feet);
        }

        /// <summary>The frame a figure whose fit spans <paramref name="feet"/> to <paramref name="head"/> should get.</summary>
        private static (float CentreY, float Half) FeetToHeadFrame(Transform feet, Transform head)
        {
            var (cy, _, half) = PickerFraming.Fit(feet.position.y, head.position.y, 0f, 0f, PartyPickerStage.CellAspect);
            return (cy, half);
        }

        [Test]
        public void AWeddingDressBelowTheFeetDoesNotShrinkTheFigure()
        {
            // Owner report hiku08 (build 214): Yuna in the wedding dress (c121/c043) stood half the height of the others
            // on the "Choose a member" picker: the dress chain hangs a body height below her soles and the picker sized
            // her from every bone. With a rig map she is sized by her canonical bones, feet to head.
            Rig.RigMaps.ResetForTest();
            var stage = new PartyPickerStage();
            var (root, inst, mesh, head, feet) = DressedFigure("c121_test", clothDress: false);
            try
            {
                var bones = new System.Collections.Generic.List<Rig.RigMap.Bone>();
                foreach (var n in Rig.CanonicalRig.PersonRequired)
                {
                    int e = n == Rig.CanonicalRig.Head ? 1
                        : n == Rig.CanonicalRig.LeftFoot || n == Rig.CanonicalRig.RightFoot ? 2 : 5;
                    bones.Add(new Rig.RigMap.Bone(n, e, Vector3.zero, Quaternion.identity));
                }
                var map = Rig.RigMap.Create("c121", Rig.RigKind.Person, "test", 6, 2f, 0f, 1f, bones.ToArray(),
                    new[] { new Rig.RigMap.Chain("Cloth.0", new[] { 5, 3, 4 }) },
                    Array.Empty<Rig.RigMap.Socket>(), out string error);
                Assert.IsNotNull(map, error);
                Rig.RigMaps.SetForTest("c121", map);

                stage.StageMemberForTest("c121", inst);
                var (centre, half, floorV) = stage.FrameForTest(0);
                var want = FeetToHeadFrame(feet, head);
                Assert.That(half, Is.EqualTo(want.Half).Within(1e-3f),
                    "sized feet to head (the dress reaches 2 body heights below the head)");
                Assert.That(centre.y, Is.EqualTo(want.CentreY).Within(1e-3f), "feet on the cell floor");
                Assert.That(floorV, Is.EqualTo(PickerFraming.Bottom / (1f + PickerFraming.Top + PickerFraming.Bottom)).Within(1e-3f));
            }
            finally
            {
                stage.Dispose();
                Rig.RigMaps.ResetForTest();
                UnityEngine.Object.DestroyImmediate(mesh);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AClothChainBelowTheFeetDoesNotShrinkAFigureWithoutARigMap()
        {
            // Lane B480, the class: a model with no rig map (an FFX-2 costume, a wetsuit or a not yet mapped import) whose
            // skirt or train bones carry only cloth is still sized by its body bones, not by the hanging chain.
            Rig.RigMaps.ResetForTest();
            var stage = new PartyPickerStage();
            var (root, inst, mesh, head, feet) = DressedFigure("c999_test", clothDress: true);
            try
            {
                stage.StageMemberForTest("c999", inst);
                var (centre, half, _) = stage.FrameForTest(0);
                var want = FeetToHeadFrame(feet, head);
                Assert.That(half, Is.EqualTo(want.Half).Within(1e-3f), "the cloth-only chain is not part of the fit");
                Assert.That(centre.y, Is.EqualTo(want.CentreY).Within(1e-3f));
            }
            finally
            {
                stage.Dispose();
                UnityEngine.Object.DestroyImmediate(mesh);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Review B511: a test figure standing <paramref name="height"/> tall from its feet to its head. Its train hangs as cloth:
        /// with <paramref name="train"/>, 3 below the hem (as far as the wedding feathers hang); else just below the soles.
        /// </summary>
        private static (string Model, ClassicLibrary.Instance Instance, GameObject Root, Mesh Mesh)
            StandingFigure(string model, float height, bool train)
        {
            var (root, inst, mesh, head, _) = DressedFigure(model + "_test", clothDress: true);
            head.position = new Vector3(0f, 1f - height, 0f); // the feet stand at y -1
            var trainNode = root.transform.Find("SkeletonNode_5/SkeletonNode_3/SkeletonNode_4");
            Assert.That(trainNode, Is.Not.Null, "the fixture's train node");
            if (!train) trainNode.position = new Vector3(0f, 1.2f, 0f);
            return (model, inst, root, mesh);
        }

        private static void StageAndFrame(PartyPickerStage stage,
            (string Model, ClassicLibrary.Instance Instance, GameObject Root, Mesh Mesh)[] party)
        {
            var members = new (string Model, ClassicLibrary.Instance Instance)[party.Length];
            for (int i = 0; i < party.Length; i++) members[i] = (party[i].Model, party[i].Instance);
            stage.StageMembersForTest(members);
            for (int c = 0; c < party.Length; c++) stage.FrameForTest(c);
        }

        private static void Destroy((string Model, ClassicLibrary.Instance Instance, GameObject Root, Mesh Mesh)[] party)
        {
            foreach (var f in party)
            {
                UnityEngine.Object.DestroyImmediate(f.Mesh);
                if (f.Root != null) UnityEngine.Object.DestroyImmediate(f.Root);
            }
        }

        [Test]
        public void EveryFigureIsSizedByTheSameRuleAndNoneIsClippedByItsCell()
        {
            // Review B511. The owner (12-18 02:35): "show all the party on the same scale ... wakka's head is like 2x yuna's
            // and aurons ... the characters are all the same distance from the camera". Each figure used to fill its cell,
            // so a short one was drawn as tall as a tall one. The party has one frame now: one half-height (the most any
            // member needs alone) and so one camera distance for every member, the feet of all on the floor of their cells.
            // So a figure is drawn in proportion to its height, no figure's height is more than 1.3x the median of the
            // staged figures, and none is clipped, under the cursor or not. A train that hangs 3 below the hem (as far as
            // the wedding feathers) changes nothing.
            Rig.RigMaps.ResetForTest();
            var party = new[]
            {
                StandingFigure("c911", 2.0f, train: false),
                StandingFigure("c912", 2.0f, train: true),
                StandingFigure("c913", 1.4f, train: false),
                StandingFigure("c914", 2.5f, train: false),
            };
            var stage = new PartyPickerStage();
            try
            {
                StageAndFrame(stage, party);
                string report = stage.FrameCensus(out int figures, out int sized, out int whole, out int shared, out string differ);
                Assert.That((figures, sized, whole, shared), Is.EqualTo((4, 4, 4, 4)), report + (differ.Length > 0 ? " | " + differ : ""));
                Assert.That(differ, Is.Empty);

                // one frame: the tallest figure's own (2.5 tall, 42 per cent of room), for all four
                float tallest = 0.5f * 2.5f * (1f + PickerFraming.Top + PickerFraming.Bottom);
                float[] feet = new float[4], head = new float[4], halfOf = new float[4];
                for (int c = 0; c < 4; c++)
                {
                    var (_, half, floorV) = stage.FrameForTest(c);
                    halfOf[c] = half;
                    Assert.That(half, Is.EqualTo(tallest).Within(3e-3f), party[c].Model + " is on the party's half-height");
                    Assert.That(floorV, Is.EqualTo(PickerFraming.Feet).Within(1e-3f), party[c].Model + " stands on the floor");
                    stage.FitBoxOf(c, 0f, out feet[c], out head[c], out float u0, out float u1);
                    Assert.That(u0, Is.GreaterThanOrEqualTo(0f), party[c].Model + " inside its cell");
                    Assert.That(u1, Is.LessThanOrEqualTo(1f), party[c].Model + " inside its cell");
                }
                Assert.That(halfOf[2] - halfOf[3], Is.EqualTo(0f).Within(1e-5f), "the party's half-height is one number");
                Assert.That(halfOf[3] - 0.5f * 2.5f * (1f + PickerFraming.Top + PickerFraming.Bottom), Is.EqualTo(0f).Within(2e-3f),
                    "the tallest figure's own");
                Assert.That(feet[1] - feet[3], Is.EqualTo(0f).Within(1e-4f), "the feet of all are on one floor line");
                Assert.That(feet[2] - feet[3], Is.EqualTo(0f).Within(1e-4f), "the feet of all are on one floor line");
                Assert.That(head[0] - feet[0], Is.GreaterThan(0.5f).And.LessThan(0.62f), "a 2.0 figure fills about the cell's figure room");
                // in proportion to within the cell camera's small downward pitch (0.7 per cent here)
                Assert.That((head[2] - feet[2]) / (head[3] - feet[3]), Is.EqualTo(1.4f / 2.5f).Within(1e-2f),
                    "a figure is drawn in proportion to its height");
                Assert.That((head[0] - feet[0]) / (head[3] - feet[3]), Is.EqualTo(2.0f / 2.5f).Within(1e-2f));
                StringAssert.Contains("c912 fit 2.00 x1.00 of the median", report, "the long train does not change her height");
                StringAssert.Contains("c913 fit 1.40 x0.70 of the median", report);
            }
            finally
            {
                stage.Dispose();
                Destroy(party);
                Rig.RigMaps.ResetForTest();
            }
        }

        [Test]
        public void TheFrameCensusNamesAFigureTooTallForTheOthersAndOneClippedByItsCell()
        {
            Rig.RigMaps.ResetForTest();
            var party = new[]
            {
                StandingFigure("c921", 2.0f, train: false),
                StandingFigure("c922", 2.0f, train: true),
                StandingFigure("c923", 4.0f, train: false), // twice the others: a figure sized by every bone of a long dress
                StandingFigure("c924", 2.0f, train: false),
            };
            var stage = new PartyPickerStage();
            try
            {
                StageAndFrame(stage, party);
                // the checks' own hips framing is not judged
                stage.CloseUpForTest = "c922";
                stage.FrameCensus(out int figures, out int sized, out int whole, out int shared, out string differ);
                Assert.That((figures, sized, whole, shared), Is.EqualTo((3, 2, 3, 3)), differ);
                stage.CloseUpForTest = null;
                stage.FrameCensus(out figures, out sized, out whole, out shared, out differ);
                Assert.That((figures, sized, whole, shared), Is.EqualTo((4, 3, 4, 4)), differ);
                StringAssert.Contains("c923 is x2.00 the median height 2.00", differ);
                Assert.That(differ, Does.Not.Contain("c922"));

                // a figure drawn from 0.42 of its distance, as the checks' close-up draws it: its head leaves the cell
                var cells = (System.Array)typeof(PartyPickerStage)
                    .GetField("_cells", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(stage)!;
                object member = cells.GetValue(1)!;
                var half = member.GetType().GetField("HalfHeight")!;
                half.SetValue(member, (float)half.GetValue(member)! * 0.42f);
                stage.FrameCensus(out figures, out sized, out whole, out shared, out differ);
                Assert.That((figures, sized, whole, shared), Is.EqualTo((4, 3, 3, 3)), differ);
                StringAssert.Contains("c922 is not on the party's one camera distance, has its feet or head outside its cell", differ);
                Assert.That(differ, Does.Not.Contain("c923 has"), "the tall figure is whole, only out of proportion");
            }
            finally
            {
                stage.Dispose();
                Destroy(party);
                Rig.RigMaps.ResetForTest();
            }
        }

        [Test]
        public void ACellCameraTurnedByTheChecksYawSeesTheFigureFromBehind()
        {
            // --picker-yaw=180 takes the stills from behind, where a dress's train hangs; the player's own view has no such turn
            var front = PartyPickerStage.CellViewDirForTest(3, 7, 0f, false);
            PartyPickerStage.CellExtraYawForTest = 180f;
            try
            {
                var back = PartyPickerStage.CellViewDirForTest(3, 7, 0f, false);
                Assert.That(front.x * back.x + front.z * back.z, Is.LessThan(-0.99f), "the other way round");
            }
            finally { PartyPickerStage.CellExtraYawForTest = 0f; }
        }

        [Test]
        public void AtlasCellHeightMeetsOrExceedsDrawnSizeAt2394By1347()
        {
            // Lane B426: at 2394x1347 (owner report 0040/0051: 85% UI scale -> panel 0.68, and 100% UI scale),
            // the offscreen atlas cell height must be >= the physical drawn height of a cursor-focused chooser model
            // so characters are never bilinearly upscaled.
            foreach (float uiScale in new[] { 0.85f, 1.0f })
            {
                float ppp = InterfaceScale.Panel(uiScale, 2394, 1347) * InterfaceScale.PixelsPerUnit(2394, 1347);
                float layerH = 1347f / ppp;
                float cardsH = layerH * 0.96f - 146f;
                float modelH = Mathf.Floor(Mathf.Min(cardsH - 84f, cardsH * 0.78f - 84f));
                float drawnFocusedPx = modelH * PickerModelElement.CursorScale * ppp;

                int cellH = PickerFraming.CellHeight(1347, drawnFocusedPx, 8192);
                Assert.That(cellH, Is.GreaterThanOrEqualTo(Mathf.CeilToInt(drawnFocusedPx)),
                    $"uiScale={uiScale:P0}: cellH {cellH} < drawn focused height {drawnFocusedPx:F1} px at 2394x1347");
                int fallbackH = PickerFraming.CellHeight(1347, 0f, 8192);
                Assert.That(fallbackH, Is.GreaterThanOrEqualTo(Mathf.CeilToInt(drawnFocusedPx)),
                    $"uiScale={uiScale:P0}: fallback cellH {fallbackH} < drawn focused height {drawnFocusedPx:F1} px at 2394x1347");
            }
        }

        [Test]
        public void TidusYawIsWithinOtherMembersRangeInEverySlot()
        {
            // Lane B426: every member faces the camera in every slot (long weapons fit by framing, not by turning).
            // Tidus's effective camera yaw must stay within the other party members' range in every slot (including
            // slot 0 with a left-extending sword and slot 6 on the far right), both focused and unfocused.
            static float YawDeg(Vector3 viewDir) => Mathf.Atan2(-viewDir.x, -viewDir.z) * Mathf.Rad2Deg;

            float minOther = float.MaxValue, maxOther = float.MinValue;
            foreach (string other in new[] { "c002", "c003", "c004", "c005", "c006", "c007" })
            {
                for (int slot = 0; slot < 7; slot++)
                {
                    foreach (float focus in new[] { 0f, 1f })
                    {
                        float y = YawDeg(PartyPickerStage.CellViewDirForTest(slot, 7, focus, strip: false, other, other));
                        if (y < minOther) minOther = y;
                        if (y > maxOther) maxOther = y;
                    }
                }
            }

            // 1. Every slot 0..6 (unfocused and focused) without edge override:
            for (int slot = 0; slot < 7; slot++)
            {
                foreach (float focus in new[] { 0f, 1f })
                {
                    float ty = YawDeg(PartyPickerStage.CellViewDirForTest(slot, 7, focus, strip: false, "c001", "c001"));
                    Assert.That(ty, Is.InRange(minOther - 0.1f, maxOther + 0.1f),
                        $"Tidus slot {slot} focus={focus} yaw {ty:F1} deg outside others [{minOther:F1}, {maxOther:F1}]");
                }
            }

            // 2. Live-staged Tidus in slot 0 with long left-pointing sword under 16:9 and 21:9 budgets must NOT
            //    trigger foreshortening yaw past the others' range, and must still stay on his plinth inside safeLeft.
            var stage = new PartyPickerStage();
            var root = new GameObject("c001_yaw_test");
            var mesh = new Mesh();
            try
            {
                var mat = new Material(Shader.Find("Hidden/InternalErrorShader"));
                var head = new GameObject("SkeletonNode_1").transform;
                var feet = new GameObject("SkeletonNode_2").transform;
                var swordTip = new GameObject("SkeletonNode_50").transform;
                head.SetParent(root.transform, false);
                feet.SetParent(root.transform, false);
                swordTip.SetParent(root.transform, false);
                head.localPosition = new Vector3(0f, -1.0f, 0f);
                feet.localPosition = new Vector3(0f, 1.0f, 0f);
                swordTip.localPosition = new Vector3(1.55f, 0f, -0.25f);

                var smrGo = new GameObject("Body");
                smrGo.transform.SetParent(root.transform, false);
                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.sharedMaterial = mat;
                smr.bones = new[] { head, feet, swordTip };

                var inst = new ClassicLibrary.Instance(root);
                inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0u, 0));
                stage.StageMemberForTest("c001", inst);

                const System.Reflection.BindingFlags Priv = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var cells = (Array)typeof(PartyPickerStage).GetField("_cells", Priv)!.GetValue(stage)!;
                var member = cells.GetValue(0)!;
                member.GetType().GetField("Centre")!.SetValue(member, root.transform.position);
                member.GetType().GetField("HalfHeight")!.SetValue(member, 1.15f);
                typeof(PartyPickerStage).GetField("_cellCount", Priv)!.SetValue(stage, 7);

                stage.SetCellScreenBudget(0, safePMin: -0.544f, safePMax: 5.903f, maxShiftP: 0.247f);
                stage.Tick(null, null, paused: true);

                foreach (float focus in new[] { 0f, 1f })
                {
                    var dir = PartyPickerStage.CellViewDirForTest(0, 7, focus, strip: false, "c001", "c001");
                    float ty = YawDeg(dir);
                    Assert.That(ty, Is.InRange(minOther - 0.1f, maxOther + 0.1f),
                        $"Staged slot-0 Tidus focus={focus} yaw {ty:F1} deg outside others [{minOther:F1}, {maxOther:F1}]");
                }

                // Sword tip stays inside safeLeft and body stays over his own plinth via framing/scale, not yaw.
                stage.CellExtent(0, out float pMin, out float pMax, out float camShift, out _);
                var elemRect = new Rect(0f, 0f, 250f, 590f);
                float halfH = 0.5f * elemRect.height;
                float safeLeft = 0.5f * elemRect.width + (-0.544f) * halfH;
                float safeRight = 0.5f * elemRect.width + 5.903f * halfH;
                var quad = PickerFraming.PlaceOverflowQuad(elemRect, PartyPickerStage.StageAspect, pMin, pMax, camShift, safeLeft, safeRight);
                float bodyX = quad.center.x - camShift * halfH;
                float shiftPx = bodyX - elemRect.center.x;
                Assert.That(shiftPx, Is.LessThan(elemRect.width * 0.45f),
                    $"Tidus shifted +{shiftPx:F0} px onto Wakka's plinth without foreshortening yaw");
                float tipU = 0.5f + 0.5f * (pMin - camShift) / PartyPickerStage.StageAspect;
                float tipScreenX = quad.xMin + tipU * quad.width;
                Assert.That(tipScreenX, Is.GreaterThanOrEqualTo(safeLeft - 1f), "sword tip stays inside safeLeft");

                UnityEngine.Object.DestroyImmediate(mat);
            }
            finally
            {
                stage.Dispose();
                UnityEngine.Object.DestroyImmediate(mesh);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LineupHeightComesFromMeasuredGearNotAFixedCardAspect()
        {
            // Review B426: a fixed cardWidth * 1.75 cap shrank every single-row lineup by ~23% at 16:9 even when no
            // member's gear came near a screen edge (Yuna in slot 0, 1440p). The lineup stays at its heroic height
            // unless measured body+gear spans need less, and then only as much less as they need.
            const float chrome = 84f, cardW = 259f, height = 900f, baseModel = 340f;
            float heroic = Mathf.Floor(height * 0.78f - chrome);
            Assert.That(PickerLayout.HeroicModelHeight(baseModel, cardW, height, chrome, float.PositiveInfinity),
                Is.EqualTo(heroic), "no gear limit: the full heroic height, whatever the card's aspect");
            Assert.That(PickerLayout.HeroicModelHeight(baseModel, cardW, height, chrome, 500f), Is.EqualTo(500f),
                "a measured gear limit below heroic sets the height");
            Assert.That(PickerLayout.HeroicModelHeight(baseModel, cardW, height, chrome, 120f), Is.EqualTo(baseModel),
                "never below the layout's own fit (the per-member pull-back covers the rest)");

            // The fitted height is the tallest at which the budgets SyncScreenBudgets derives need no pull-back for
            // this member: slot 0 of 7 with a long blade to the left (pMin -1.2).
            const float panelW = 1882f;
            float cardCenterX = 0.5f * (panelW - (7f * cardW + 6f * PickerLayout.Gap)) + 0.5f * cardW;
            float fit = PickerModelElement.GearFitModelHeight(-1.2f, 0.45f, cardCenterX, panelW, cardW);
            Assert.That(fit, Is.LessThan(heroic).And.GreaterThan(baseModel));
            foreach (float h in new[] { fit - 1f, fit + 6f })
            {
                float halfH = 0.5f * h;
                float safePMin = ((PickerModelElement.ScreenEdgePad - cardCenterX) / PickerModelElement.CursorScale) / halfH;
                float safePMax = ((panelW - PickerModelElement.ScreenEdgePad - cardCenterX) / PickerModelElement.CursorScale) / halfH;
                float maxShiftP = PickerModelElement.MaxCleanShiftShare * cardW / halfH;
                float scale = PickerFraming.FitScreenScale(-1.2f, 0.45f, safePMin, safePMax, maxShiftP);
                if (h < fit) Assert.That(scale, Is.EqualTo(1f).Within(1e-4f), $"at {h:F0} px the member fits as is");
                else Assert.That(scale, Is.GreaterThan(1f), $"above the fit ({h:F0} px) the member would need pull-back");
            }
            Assert.That(PickerModelElement.GearFitModelHeight(-0.4f, 0.4f, panelW * 0.5f, panelW, cardW),
                Is.GreaterThan(2000f), "a centred member without long gear never limits the lineup");
        }

        [Test]
        public void CellHeightScalesAcrossResolutionsAndRespectsMaxTextureSizeAndScreenScaleFitsWeapons()
        {
            // Lane B426: 1080p, 1440p, 4K, and GPU texture-limit capping (4096 / 8192).
            Assert.That(PickerFraming.CellHeight(1080, 592f, 8192), Is.EqualTo(592));
            Assert.That(PickerFraming.CellHeight(1440, 836f, 8192), Is.EqualTo(836));
            Assert.That(PickerFraming.CellHeight(2160, 1183f, 8192), Is.EqualTo(1183));
            Assert.That(PickerFraming.CellHeight(720, 120f, 8192), Is.EqualTo(PickerFraming.MinCellHeight));

            int capped4k = PickerFraming.CellHeight(2160, 1250f, 4096);
            int atlasW4k = PartyPickerStage.Columns * (Mathf.RoundToInt(capped4k * PartyPickerStage.StageAspect) + PartyPickerStage.Gutter);
            Assert.That(atlasW4k, Is.LessThanOrEqualTo(4096), "4x2 atlas width respects GPU maxTextureSize");

            // FitScreenScale: 1.0 when within clean plinth shift; exact pull-back when a long weapon overflows left or right.
            Assert.That(PickerFraming.FitScreenScale(-0.6f, 0.5f, -0.55f, 5.0f, 0.25f), Is.EqualTo(1f));
            float leftScale = PickerFraming.FitScreenScale(-1.20f, 0.5f, -0.55f, 5.0f, 0.25f);
            Assert.That(leftScale, Is.EqualTo(1.50f).Within(1e-4f));
            Assert.That(PickerFraming.ScreenOverflow(-1.20f / leftScale, 0.5f / leftScale, -0.55f, 5.0f, 0.25f), Is.LessThan(1e-4f));
            float rightScale = PickerFraming.FitScreenScale(-0.5f, 1.20f, -5.0f, 0.55f, 0.25f);
            Assert.That(rightScale, Is.EqualTo(1.50f).Within(1e-4f));
            Assert.That(PickerFraming.ScreenOverflow(-0.5f / rightScale, 1.20f / rightScale, -5.0f, 0.55f, 0.25f), Is.LessThan(1e-4f));
        }
        [Test]
        public void AClickedFarMemberWalk_OneCursorSoundPerWalk()
        {
            // Lane B476: one click is one move of the player's, though the walk down the list needs two taps.
            var d = new PartyPickerDriver();
            var rule = new CursorSoundWalkRule();
            byte[] players = { 0, 1, 2, 3 };
            var s0 = State(Record(PickerMode.Select, 1, players, 4, 0, option: 4, update: 200));
            rule.Begin();
            Assert.That(d.Click(2, s0, 2.0), Is.True);
            Assert.That(rule.Tap(d.NextScan(s0, true, false, false, 2.0, out bool q1), q1), Is.EqualTo(PartyPickerDriver.ScanDown));
            // the game's answers: the cursor one member down, then on the member clicked
            var s1 = State(Record(PickerMode.Select, 1, players, 4, 1, option: 4, update: 206));
            Assert.That(rule.Tap(d.NextScan(s1, true, false, false, 2.1, out bool q2), q2), Is.EqualTo(PartyPickerDriver.ScanDown));
            var s2 = State(Record(PickerMode.Select, 1, players, 4, 2, option: 4, update: 212));
            Assert.That(rule.Tap(d.NextScan(s2, true, false, false, 2.2, out bool q3), q3), Is.EqualTo(PartyPickerDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("PartyPickerTests.AClickedFarMemberWalk_OneCursorSoundPerWalk");
        }

    }
}
