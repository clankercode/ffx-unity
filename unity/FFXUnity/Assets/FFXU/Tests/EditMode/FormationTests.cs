#nullable enable
using System;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Formation;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B117 (formation): FXFM decoder, FormationModel, FormationDriver, and FormationView tests.</summary>
    public sealed class FormationTests
    {
        private sealed class FakeText : IFormationTextResolver
        {
            private static readonly string[] Names = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" };
            public string Member(int index) => index >= 0 && index < Names.Length ? Names[index] : $"#{index}";
            public string Raw(byte[] bytes, int length) => length <= 0 ? "" : Encoding.UTF8.GetString(bytes, 0, length);
        }

        private static Snapshot MakeSnapshot(params (byte Chr, uint Hp, uint MaxHp, uint Mp, uint MaxMp, byte Slv)[] specs)
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 18; i++)
                s.Save.Members.Add(new PartyMember { Index = (byte)i, Hp = 500, MaxHp = 500, Mp = 40, MaxMp = 40, SphereLevels = 2 });
            foreach (var sp in specs)
            {
                var m = s.Save.Members[sp.Chr];
                m.Hp = sp.Hp;
                m.MaxHp = sp.MaxHp;
                m.Mp = sp.Mp;
                m.MaxMp = sp.MaxMp;
                m.SphereLevels = sp.Slv;
                m.Joined = true;
            }
            return s;
        }

        private static FormationState MakeState(
            byte[] players,
            byte partyMask,
            byte listMax,
            int swapFrom,
            int swapTo,
            uint ctrlState = 0x0e,
            bool inputReady = true,
            uint update = 100,
            byte[]? memberFlags = null)
        {
            var s = new FormationState
            {
                Update = update,
                Flags = (ushort)(FormationState.FlagOpen
                    | (inputReady ? FormationState.FlagInputReady : 0)
                    | (swapTo >= 0 ? FormationState.FlagPickingSecond : 0)),
                ListMax = listMax,
                ListMax2 = (byte)players.Length,
                PartyMask = partyMask,
                CtrlState = ctrlState,
                SwapFrom = swapFrom,
                SwapTo = swapTo,
            };
            for (int i = 0; i < players.Length && i < FormationState.MaxRows; i++)
            {
                s.Players[i] = players[i];
                s.MemberFlags[i] = memberFlags != null && i < memberFlags.Length
                    ? memberFlags[i]
                    : (byte)(FormationState.PlyFlagJoin | FormationState.PlyFlagJoined);
            }
            return s;
        }

        [Test]
        public void FxFmRoundTripAndMalformedRejected()
        {
            var src = MakeState(
                new byte[] { 0, 1, 4, 3, 5, 2, 6 },
                partyMask: 3,
                listMax: 6,
                swapFrom: 1,
                swapTo: 4,
                ctrlState: 0x14,
                update: 777,
                memberFlags: new byte[] { 0x15, 0x11, 0x11, 0x11, 0x11, 0x11, 0x10 });
            byte[] help = Encoding.UTF8.GetBytes("Change battle members.");
            Array.Copy(help, src.Help, help.Length);
            src.HelpLength = (byte)help.Length;

            byte[] wire = new byte[FormationState.WireBytes];
            Assert.That(src.Encode(wire), Is.EqualTo(FormationState.WireBytes));

            var dst = new FormationState();
            Assert.That(dst.Parse(wire, wire.Length), Is.True);
            Assert.That(dst.Update, Is.EqualTo(777u));
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.InputReady, Is.True);
            Assert.That(dst.PickingSecond, Is.True);
            Assert.That(dst.ActiveCount, Is.EqualTo(3));
            Assert.That(dst.ReserveCount, Is.EqualTo(4));
            Assert.That(dst.ListMax, Is.EqualTo(6));
            Assert.That(dst.ListMax2, Is.EqualTo(7));
            Assert.That(dst.CtrlState, Is.EqualTo(0x14u));
            Assert.That(dst.SwapFrom, Is.EqualTo(1));
            Assert.That(dst.SwapTo, Is.EqualTo(4));
            Assert.That(dst.ActiveCursor, Is.EqualTo(4));
            Assert.That(dst.PendingPick, Is.EqualTo(1));
            Assert.That(dst.IsStoryFixed(0), Is.True);
            Assert.That(dst.IsLocked(0), Is.True);
            Assert.That(dst.IsLocked(1), Is.False);
            Assert.That(dst.IsJoinable(6), Is.False);
            Assert.That(dst.IsLocked(6), Is.True);
            Assert.That(dst.HelpLength, Is.EqualTo((byte)help.Length));
            Assert.That(Encoding.UTF8.GetString(dst.Help, 0, dst.HelpLength), Is.EqualTo("Change battle members."));

            // Malformed buffers rejected.
            Assert.That(dst.Parse(wire, FormationState.WireBytes - 1), Is.False);
            byte[] badMagic = (byte[])wire.Clone();
            badMagic[0] = (byte)'X';
            Assert.That(dst.Parse(badMagic, badMagic.Length), Is.False);
            byte[] badVersion = (byte[])wire.Clone();
            badVersion[4] = 99;
            Assert.That(dst.Parse(badVersion, badVersion.Length), Is.False);

            // Inconsistent counts clamp: party_mask <= min(list_max, 3) <= list_max <= list_max2 <= 8.
            byte[] clampedWire = (byte[])wire.Clone();
            clampedWire[14] = 2;  // list_max
            clampedWire[15] = 12; // list_max2 (> MaxRows)
            clampedWire[16] = 3;  // party_mask (> list_max)
            Assert.That(dst.Parse(clampedWire, clampedWire.Length), Is.True);
            Assert.That(dst.ListMax2, Is.EqualTo((byte)FormationState.MaxRows));
            Assert.That(dst.ListMax, Is.EqualTo((byte)2));
            Assert.That(dst.PartyMask, Is.EqualTo((byte)2));
        }

        [Test]
        public void ModelRowOrderAndActiveVsReserveForAllPartySizes()
        {
            var text = new FakeText();
            var model = new FormationModel();
            byte[] all = { 0, 1, 4, 5, 3, 2, 6 };

            for (int size = 1; size <= 7; size++)
            {
                byte[] party = new byte[size];
                Array.Copy(all, party, size);
                byte active = (byte)Math.Min(3, size);
                var snap = MakeSnapshot((0, 120, 520, 12, 36, 4));
                var state = MakeState(party, active, (byte)size, swapFrom: size - 1, swapTo: -1);

                model.Build(state, snap, text);
                Assert.That(model.Visible, Is.True, $"size {size}");
                Assert.That(model.Rows.Count, Is.EqualTo(size), $"size {size}");
                Assert.That(model.ActiveCount, Is.EqualTo(active), $"size {size}");
                Assert.That(model.ReserveCount, Is.EqualTo(size - active), $"size {size}");
                Assert.That(model.CursorRow, Is.EqualTo(size - 1), $"size {size}");
                Assert.That(model.PendingPickRow, Is.EqualTo(-1), $"size {size}");

                for (int i = 0; i < size; i++)
                {
                    var row = model.Rows[i];
                    Assert.That(row.CharacterId, Is.EqualTo(party[i]), $"size {size} row {i}");
                    Assert.That(row.IsActive, Is.EqualTo(i < active), $"size {size} row {i} active");
                    Assert.That(row.IsCursor, Is.EqualTo(i == size - 1), $"size {size} row {i} cursor");
                    Assert.That(row.IsLocked, Is.False, $"size {size} row {i} unlocked");
                }
                Assert.That(model.Rows[0].IsWeak, Is.True, "Tidus at 120/520 HP is weak");
                Assert.That(model.Rows[0].Hp, Is.EqualTo(120u));
                Assert.That(model.Rows[0].SphereLevels, Is.EqualTo(4));
            }
        }

        [Test]
        public void ModelGreysStoryLockedAndAbsentMembers()
        {
            var text = new FakeText();
            var model = new FormationModel();
            var snap = MakeSnapshot((0, 100, 500, 10, 30, 1)); // low HP on locked member
            byte[] flags =
            {
                FormationState.PlyFlagJoin | FormationState.PlyFlagFix | FormationState.PlyFlagJoined, // Tidus fixed
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,                             // Yuna free
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,                             // Wakka free
                FormationState.PlyFlagJoined,                                                          // Lulu absent
            };
            var state = MakeState(new byte[] { 0, 1, 4, 5 }, 3, 3, swapFrom: 1, swapTo: 2, ctrlState: 0x14, memberFlags: flags);

            model.Build(state, snap, text);
            Assert.That(model.Rows[0].LockReason, Is.EqualTo(FormationLockReason.StoryFixed));
            Assert.That(model.Rows[0].IsLocked, Is.True);
            Assert.That(model.Rows[0].IsWeak, Is.False, "locked rows stay grey rather than weak yellow");
            Assert.That(model.Rows[1].IsLocked, Is.False);
            Assert.That(model.Rows[1].IsPicked, Is.True);
            Assert.That(model.Rows[2].IsCursor, Is.True);
            Assert.That(model.Rows[3].LockReason, Is.EqualTo(FormationLockReason.Absent));
            Assert.That(model.Rows[3].IsLocked, Is.True);
            Assert.That(model.Prompt, Does.Contain("Yuna"));

            Assert.That(FormationModel.IsWeakHp(0, 500), Is.True, "0 HP is weak");
            Assert.That(FormationModel.IsWeakHp(249, 500), Is.True, "strictly below 50% HP is weak");
            Assert.That(FormationModel.IsWeakHp(250, 500), Is.False, "exact 50% HP is not weak (ms_calc_weak_level)");
            Assert.That(FormationModel.IsWeakHp(251, 500), Is.False, "above 50% HP is not weak");
            Assert.That(FormationModel.CanSwapPair(state, 1, 2), Is.True);
            Assert.That(FormationModel.CanSwapPair(state, 0, 2), Is.False, "fixed member cannot swap");
            Assert.That(FormationModel.CanSwapPair(state, 1, 3), Is.False, "absent member cannot swap");
            Assert.That(FormationModel.CanSwapPair(state, 1, 1), Is.False, "cannot swap with self");

            // Pass-3 row (row >= ListMax, not in frontline or reserve): TkMenuExchangePlayerPos cannot swap it.
            var pass3 = MakeState(new byte[] { 0, 4, 1 }, partyMask: 2, listMax: 2, swapFrom: 0, swapTo: -1);
            Assert.That(pass3.IsLocked(2), Is.True, "row >= ListMax is absent/locked even if PlyFlagJoin is set");
            Assert.That(FormationModel.CanSwapPair(pass3, 0, 1), Is.True);
            Assert.That(FormationModel.CanSwapPair(pass3, 0, 2), Is.False);
        }

        [Test]
        public void DriverStepAndDistanceWrapShortestAcrossPartySizes()
        {
            Assert.That(FormationDriver.Step(0, 0, 1), Is.EqualTo(0));
            Assert.That(FormationDriver.Distance(0, 0, 1), Is.EqualTo(0));

            // 7 members: 0 -> 6 wraps Up (1 tap); 6 -> 0 wraps Down (1 tap); 0 -> 5 wraps Up (2 taps).
            Assert.That(FormationDriver.Step(0, 6, 7), Is.EqualTo(FormationDriver.ScanUp));
            Assert.That(FormationDriver.Distance(0, 6, 7), Is.EqualTo(1));
            Assert.That(FormationDriver.Step(6, 0, 7), Is.EqualTo(FormationDriver.ScanDown));
            Assert.That(FormationDriver.Distance(6, 0, 7), Is.EqualTo(1));
            Assert.That(FormationDriver.Step(0, 5, 7), Is.EqualTo(FormationDriver.ScanUp));
            Assert.That(FormationDriver.Distance(0, 5, 7), Is.EqualTo(2));
            Assert.That(FormationDriver.Step(0, 3, 7), Is.EqualTo(FormationDriver.ScanDown));
            Assert.That(FormationDriver.Distance(0, 3, 7), Is.EqualTo(3));

            // 2 members: 0 <-> 1 is 1 tap.
            Assert.That(FormationDriver.Distance(0, 1, 2), Is.EqualTo(1));
            Assert.That(FormationDriver.Step(0, 1, 2), Is.EqualTo(FormationDriver.ScanDown));
        }

        [Test]
        public void DriverClickPairExecutesPickPickSwapSequence()
        {
            // Simulated 5-member game state machine matching TkMenuCtrlMain (states 0x0e / 0x14).
            byte[] order = { 0, 1, 4, 3, 5 };
            int swapFrom = 0;
            int swapTo = -1;
            uint ctrl = 0x0e;
            uint update = 100;
            double now = 10.0;
            var driver = new FormationDriver();

            FormationState Current() => MakeState(order, 3, 5, swapFrom, swapTo, ctrl, inputReady: true, update: update);

            void ApplyGameTap(int scan)
            {
                if (scan == FormationDriver.ScanDown)
                {
                    if (ctrl == 0x0e) swapFrom = (swapFrom + 1) % order.Length;
                    else if (ctrl == 0x14) swapTo = (swapTo + 1) % order.Length;
                }
                else if (scan == FormationDriver.ScanUp)
                {
                    if (ctrl == 0x0e) swapFrom = (swapFrom - 1 + order.Length) % order.Length;
                    else if (ctrl == 0x14) swapTo = (swapTo - 1 + order.Length) % order.Length;
                }
                else if (scan == FormationDriver.ScanConfirm)
                {
                    if (ctrl == 0x0e)
                    {
                        swapTo = swapFrom;
                        ctrl = 0x14;
                    }
                    else if (ctrl == 0x14 && swapTo != swapFrom)
                    {
                        byte tmp = order[swapFrom];
                        order[swapFrom] = order[swapTo];
                        order[swapTo] = tmp;
                        swapFrom = swapTo;
                        swapTo = -1;
                        ctrl = 0x0e;
                    }
                }
                else if (scan == FormationDriver.ScanCancel)
                {
                    if (ctrl == 0x14)
                    {
                        swapTo = -1;
                        ctrl = 0x0e;
                    }
                }
            }

            // Click 1: pick row 4 (Lulu in reserve). From cursor 0, shortest path is 1 Up tap then Confirm.
            Assert.That(driver.ClickRow(4, Current(), now), Is.True);
            int tap1 = driver.NextScan(Current(), true, false, false, now);
            Assert.That(tap1, Is.EqualTo(FormationDriver.ScanUp));
            ApplyGameTap(tap1);

            // Within SettleUpdates (5): must wait.
            update += 2; now += 0.06;
            Assert.That(driver.NextScan(Current(), true, false, false, now), Is.EqualTo(0));

            // Settled: now at row 4 -> Confirm picks row 4.
            update += 5; now += 0.16;
            int tap2 = driver.NextScan(Current(), true, false, false, now);
            Assert.That(tap2, Is.EqualTo(FormationDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
            ApplyGameTap(tap2);
            Assert.That(ctrl, Is.EqualTo(0x14u));
            Assert.That(swapFrom, Is.EqualTo(4));
            Assert.That(swapTo, Is.EqualTo(4));

            // Click 2: swap with row 1 (Yuna in front). From cursor 4, shortest path is 2 Down taps (4->0->1) then Confirm.
            update += 5; now += 0.16;
            Assert.That(driver.ClickRow(1, Current(), now), Is.True);
            int tap3 = driver.NextScan(Current(), true, false, false, now);
            Assert.That(tap3, Is.EqualTo(FormationDriver.ScanDown));
            ApplyGameTap(tap3);
            Assert.That(swapTo, Is.EqualTo(0));

            update += 5; now += 0.16;
            int tap4 = driver.NextScan(Current(), true, false, false, now);
            Assert.That(tap4, Is.EqualTo(FormationDriver.ScanDown));
            ApplyGameTap(tap4);
            Assert.That(swapTo, Is.EqualTo(1));

            update += 5; now += 0.16;
            int tap5 = driver.NextScan(Current(), true, false, false, now);
            Assert.That(tap5, Is.EqualTo(FormationDriver.ScanConfirm));
            ApplyGameTap(tap5);

            // Resulting order: Lulu (5) moved into front slot 1, Yuna (1) into reserve slot 4.
            Assert.That(ctrl, Is.EqualTo(0x0eu));
            Assert.That(swapFrom, Is.EqualTo(1));
            Assert.That(swapTo, Is.EqualTo(-1));
            Assert.That(order, Is.EqualTo(new byte[] { 0, 5, 4, 3, 1 }));
        }

        [Test]
        public void DriverRefusesLockedRowsSameRowAndHandlesCancelAndGuards()
        {
            byte[] flags =
            {
                FormationState.PlyFlagJoin | FormationState.PlyFlagFix | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoined,
            };
            var pickFirst = MakeState(new byte[] { 0, 1, 5 }, 2, 2, swapFrom: 1, swapTo: -1, ctrlState: 0x0e, memberFlags: flags);
            var driver = new FormationDriver();

            // Locked (StoryFixed) and Absent rows refused.
            Assert.That(driver.ClickRow(0, pickFirst, 1.0), Is.False);
            Assert.That(driver.ClickRow(2, pickFirst, 1.0), Is.False);
            Assert.That(driver.Busy, Is.False);

            // Same-row click while picking second is refused.
            var pickSecond = MakeState(new byte[] { 0, 1, 5 }, 2, 2, swapFrom: 1, swapTo: 1, ctrlState: 0x14, memberFlags: flags);
            Assert.That(driver.ClickRow(1, pickSecond, 2.0), Is.False);

            // Cancel drops pending pick, then closes page.
            Assert.That(driver.RequestCancel(pickSecond, 2.0), Is.True);
            Assert.That(driver.NextScan(pickSecond, true, false, false, 2.0), Is.EqualTo(FormationDriver.ScanCancel));
            var afterCancel = MakeState(new byte[] { 0, 1, 5 }, 2, 2, swapFrom: 1, swapTo: -1, ctrlState: 0x0e, update: 110, memberFlags: flags);
            Assert.That(driver.RequestCancel(afterCancel, 2.3), Is.True);
            Assert.That(driver.NextScan(afterCancel, true, false, false, 2.3), Is.EqualTo(FormationDriver.ScanCancel));

            // B29: menu closed / blocked / playerActed immediately clears without sending a tap.
            var free = MakeState(new byte[] { 0, 1, 4, 3 }, 3, 4, swapFrom: 0, swapTo: -1, update: 200);
            driver.Reset();
            Assert.That(driver.ClickRow(2, free, 5.0), Is.True);
            Assert.That(driver.NextScan(free, formationMenuOpen: false, blocked: false, playerActed: false, 5.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            Assert.That(driver.ClickRow(2, free, 5.1), Is.True);
            Assert.That(driver.NextScan(free, formationMenuOpen: true, blocked: false, playerActed: true, 5.1), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            // Transition state (!InputReady): holds goal without tapping.
            var trans = MakeState(new byte[] { 0, 1, 4, 3 }, 3, 4, swapFrom: 0, swapTo: -1, ctrlState: 0x0c, inputReady: false, update: 210);
            Assert.That(driver.ClickRow(2, trans, 6.0), Is.True);
            Assert.That(driver.NextScan(trans, true, false, false, 6.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.True);

            // Wrong-way guard: distance grows -> aborts instead of oscillating.
            driver.Reset();
            var at1 = MakeState(new byte[] { 0, 1, 4, 3, 5, 2, 6 }, 3, 7, swapFrom: 1, swapTo: -1, update: 300);
            Assert.That(driver.ClickRow(3, at1, 7.0), Is.True);
            Assert.That(driver.NextScan(at1, true, false, false, 7.0), Is.EqualTo(FormationDriver.ScanDown));
            var wentBack = MakeState(new byte[] { 0, 1, 4, 3, 5, 2, 6 }, 3, 7, swapFrom: 0, swapTo: -1, update: 306);
            Assert.That(driver.NextScan(wentBack, true, false, false, 7.2), Is.EqualTo(0));
            Assert.That(driver.WrongWays, Is.EqualTo(1));
            Assert.That(driver.Busy, Is.False);

            // Stall guard: cursor never moves after MaxStalls -> aborts cleanly.
            driver.Reset();
            uint u = 400;
            double t = 8.0;
            var stuck = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: -1, update: u);
            Assert.That(driver.ClickRow(2, stuck, t), Is.True);
            for (int k = 0; k <= FormationDriver.MaxStalls + 1; k++)
            {
                stuck.Update = u;
                driver.NextScan(stuck, true, false, false, t);
                u += FormationDriver.SettleUpdates;
                t += 0.17;
            }
            Assert.That(driver.StallAborts, Is.EqualTo(1));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void FormationViewRendersStagedPartiesAndBothLooks()
        {
            var root = new VisualElement();
            var view = new FormationView(root);
            var text = new FakeText();
            var snap = MakeSnapshot(
                (0, 520, 520, 36, 36, 3),
                (1, 475, 475, 84, 84, 2),
                (4, 618, 618, 20, 20, 1),
                (3, 644, 644, 78, 78, 0),
                (5, 380, 380, 92, 92, 5));
            byte[] flags =
            {
                FormationState.PlyFlagJoin | FormationState.PlyFlagFix | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoined,
            };
            var state = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 4, swapFrom: 1, swapTo: 3, ctrlState: 0x14, memberFlags: flags);

            // Remastered look.
            view.RenderStagedForTest(state, snap, text, classic: false);
            Assert.That(view.Open, Is.True);
            Assert.That(view.ClassicClassActive, Is.False);
            Assert.That(view.VisibleRowCount, Is.EqualTo(5));
            Assert.That(view.RowElementForTest(0)!.ClassListContains("formation-row-locked"), Is.True);
            Assert.That(view.RowElementForTest(1)!.ClassListContains("formation-row-picked"), Is.True);
            Assert.That(view.RowElementForTest(3)!.ClassListContains("formation-row-selected"), Is.True);
            Assert.That(view.RowElementForTest(4)!.ClassListContains("formation-row-locked"), Is.True);

            // Classic look.
            view.RenderStagedForTest(state, snap, text, classic: true);
            Assert.That(view.ClassicClassActive, Is.True);

            // Single-member (Tidus alone): Reserve section hidden, 1 visible row.
            var solo = MakeState(new byte[] { 0 }, 1, 1, swapFrom: 0, swapTo: -1);
            view.RenderStagedForTest(solo, snap, text, classic: false);
            Assert.That(view.VisibleRowCount, Is.EqualTo(1));
            Assert.That(view.RowElementForTest(0), Is.Not.Null);
            Assert.That(view.RowElementForTest(1), Is.Null);

            // Story split: PartyMask = 1, ListMax2 = 7 (6 reserve/absent rows must all bind without dropping row 6).
            byte[] splitFlags =
            {
                FormationState.PlyFlagJoin | FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoined, FormationState.PlyFlagJoined, FormationState.PlyFlagJoined,
                FormationState.PlyFlagJoined, FormationState.PlyFlagJoined, FormationState.PlyFlagJoined,
            };
            var split = MakeState(new byte[] { 1, 0, 2, 3, 4, 5, 6 }, partyMask: 1, listMax: 1, swapFrom: 6, swapTo: -1, memberFlags: splitFlags);
            view.RenderStagedForTest(split, snap, text, classic: true);
            Assert.That(view.VisibleRowCount, Is.EqualTo(7));
            Assert.That(view.RowElementForTest(6), Is.Not.Null, "6th reserve row (index 6) must be rendered");
            Assert.That(view.RowElementForTest(6)!.ClassListContains("formation-row-selected"), Is.True);
            Assert.That(view.RowElementForTest(6)!.ClassListContains("formation-row-locked"), Is.True);

            // Closed state hides cleanly.
            var closed = new FormationState();
            view.RenderStagedForTest(closed, snap, text, classic: false);
            Assert.That(view.Open, Is.False);
        }

        [Test]
        public void FormationViewRendersHpMpSlvBarsAndChangeKeyTracksAp()
        {
            var root = new VisualElement();
            var view = new FormationView(root);
            var text = new FakeText();
            var snap = MakeSnapshot(
                (0, 500, 500, 40, 40, 3),  // full HP/MP
                (1, 200, 500, 0, 80, 0),   // low HP (40%), 0 MP, S.Lv 0 AP 0
                (2, 100, 500, 20, 40, 99), // critical HP (20%), 50% MP, maxed S.Lv
                (3, 0, 500, 10, 40, 2),    // reserve KO
                (8, 1200, 1200, 80, 80, 99)); // aeon: no S.Lv bar
            var ap = new PartyApEntry[FfxGame.PartyApCount];
            ap[0] = new PartyApEntry { ApTowardNext = 250, NextSlvTotalAp = 1000, SlvAvailable = 3 };
            ap[1] = new PartyApEntry { ApTowardNext = 0, NextSlvTotalAp = 500, SlvAvailable = 0 };
            ap[2] = new PartyApEntry { ApTowardNext = 0, NextSlvTotalAp = 22000, SlvAvailable = 99 };
            ap[3] = new PartyApEntry { ApTowardNext = 400, NextSlvTotalAp = 800, SlvAvailable = 2 };

            var state = MakeState(new byte[] { 0, 1, 2, 3, 8 }, partyMask: 3, listMax: 5, swapFrom: 0, swapTo: -1);
            ulong k1 = FormationModel.ChangeKey(state, snap, classic: false, ap);
            ap[0].ApTowardNext = 500;
            ulong k2 = FormationModel.ChangeKey(state, snap, classic: false, ap);
            Assert.That(k2, Is.Not.EqualTo(k1), "ChangeKey must change when AP progress changes");

            view.RenderStagedForTest(state, snap, text, classic: false, ap);
            var r0 = view.RowElementForTest(0)!;
            Assert.That(r0.Q("formation-active-0-hp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r0.Q("formation-active-0-mp-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r0.Q("formation-active-0-slv-fill").style.width.value.value, Is.EqualTo(50f).Within(0.01f));

            var r1 = view.RowElementForTest(1)!;
            Assert.That(r1.Q("formation-active-1-hp-fill").style.width.value.value, Is.EqualTo(40f).Within(0.01f));
            Assert.That(r1.Q(className: "formation-stat-cell-hp").ClassListContains(BattleHudView.HpLowClass), Is.True);
            Assert.That(r1.Q("formation-active-1-mp-fill").style.display.value, Is.EqualTo(DisplayStyle.None));
            var r1SlvFill = r1.Q("formation-active-1-slv-fill");
            Assert.That(r1SlvFill.parent.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(r1SlvFill.style.display.value, Is.EqualTo(DisplayStyle.None));

            var r2 = view.RowElementForTest(2)!;
            Assert.That(r2.Q(className: "formation-stat-cell-hp").ClassListContains(BattleHudView.HpCriticalClass), Is.True);
            Assert.That(r2.Q("formation-active-2-slv-fill").style.width.value.value, Is.EqualTo(100f).Within(0.01f));
            Assert.That(r2.Q(className: "formation-stat-cell-slv").ClassListContains(PartyBars.SlvMaxClass), Is.True);

            var r3 = view.RowElementForTest(3)!;
            Assert.That(r3.Q("formation-reserve-0-hp-fill").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r3.Q(className: "formation-stat-cell-hp").ClassListContains(PartyBars.HpKoClass), Is.True);
            Assert.That(r3.Q("formation-reserve-0-slv-fill").style.width.value.value, Is.EqualTo(50f).Within(0.01f));

            var r4 = view.RowElementForTest(4)!;
            var r4SlvFill = r4.Q("formation-reserve-1-slv-fill");
            Assert.That(r4SlvFill.parent.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r4SlvFill.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(r4.Q(className: "formation-stat-cell-slv").ClassListContains(PartyBars.SlvMaxClass), Is.False);
        }

        [Test]
        public void DriverCommitGateBlocksBleedAndClearsAfterStateMovesOn()
        {
            var driver = new FormationDriver();
            var pick0 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: -1, ctrlState: 0x0e, update: 100);
            Assert.That(driver.ClickRow(0, pick0, 1.0), Is.True);
            Assert.That(driver.NextScan(pick0, true, false, false, 1.0), Is.EqualTo(FormationDriver.ScanConfirm));

            // Rapid second click while snapshot still shows the pre-commit state (0x0e, 0, -1): held by commit gate!
            pick0.Update = 106;
            Assert.That(driver.ClickRow(0, pick0, 1.2), Is.True);
            Assert.That(driver.NextScan(pick0, true, false, false, 1.2), Is.EqualTo(0), "commit gate must block bleed on stale pre-commit snapshot");

            // State advances to 0x14 (pick0 accepted), then user cancels via keyboard back to (0x0e, 0, -1) within 1s:
            var picked = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: 0, ctrlState: 0x14, update: 112);
            Assert.That(driver.ClickRow(2, picked, 1.3), Is.True);
            // Observe 0x14 -> clears _lastWasCommit so a subsequent hybrid cancel->mouse click won't stall.
            int step = driver.NextScan(picked, true, false, false, 1.3);
            Assert.That(step, Is.EqualTo(FormationDriver.ScanDown));

            // Player cancels by keyboard -> back to (0x0e, 0, -1) at t = 1.5s (< CommitHoldSeconds after t=1.0).
            Assert.That(driver.NextScan(pick0, true, false, playerActed: true, 1.45), Is.EqualTo(0));
            pick0.Update = 120;
            Assert.That(driver.ClickRow(1, pick0, 1.5), Is.True);
            Assert.That(driver.NextScan(pick0, true, false, false, 1.5), Is.EqualTo(FormationDriver.ScanDown),
                "stale commit gate must not block a fresh mouse click after state moved on");

            // Idle Observe() clears _lastWasCommit even when the player cancelled purely via keyboard while driver was idle.
            driver.Reset();
            var s0 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: -1, ctrlState: 0x0e, update: 200);
            Assert.That(driver.ClickRow(0, s0, 2.0), Is.True);
            Assert.That(driver.NextScan(s0, true, false, false, 2.0), Is.EqualTo(FormationDriver.ScanConfirm));
            // Driver is now idle; game transitions to 0x14, observed passively while idle, then keyboard cancels back to 0x0e.
            var s1 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: 0, ctrlState: 0x14, update: 203);
            driver.Observe(s1);
            s0.Update = 208;
            Assert.That(driver.ClickRow(2, s0, 2.25), Is.True);
            Assert.That(driver.NextScan(s0, true, false, false, 2.25), Is.EqualTo(FormationDriver.ScanDown),
                "passive Observe() must clear stale commit gate after keyboard-only cancel");
        }
        [Test]
        public void DriverCommitGateBlocksBleedAndClearsAfterStateMovesOn_OneCursorSoundPerWalk()
        {
        var rule = new CursorSoundWalkRule();
            var driver = new FormationDriver();
            var pick0 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: -1, ctrlState: 0x0e, update: 100);
            Assert.That(driver.ClickRow(0, pick0, 1.0), Is.True);
            Assert.That(rule.Tap(driver.NextScan(pick0, true, false, false, 1.0, out bool q1), q1), Is.EqualTo(FormationDriver.ScanConfirm));

            // Rapid second click while snapshot still shows the pre-commit state (0x0e, 0, -1): held by commit gate!
            pick0.Update = 106;
            Assert.That(driver.ClickRow(0, pick0, 1.2), Is.True);
            Assert.That(rule.Tap(driver.NextScan(pick0, true, false, false, 1.2, out bool q2), q2), Is.EqualTo(0), "commit gate must block bleed on stale pre-commit snapshot");

            // State advances to 0x14 (pick0 accepted), then user cancels via keyboard back to (0x0e, 0, -1) within 1s:
            var picked = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: 0, ctrlState: 0x14, update: 112);
            Assert.That(driver.ClickRow(2, picked, 1.3), Is.True);
            // Observe 0x14 -> clears _lastWasCommit so a subsequent hybrid cancel->mouse click won't stall.
            int step = rule.Tap(driver.NextScan(picked, true, false, false, 1.3, out bool q3), q3);
            Assert.That(step, Is.EqualTo(FormationDriver.ScanDown));

            // Player cancels by keyboard -> back to (0x0e, 0, -1) at t = 1.5s (< CommitHoldSeconds after t=1.0).
            Assert.That(rule.Tap(driver.NextScan(pick0, true, false, playerActed: true, 1.45, out bool q4), q4), Is.EqualTo(0));
            pick0.Update = 120;
            Assert.That(driver.ClickRow(1, pick0, 1.5), Is.True);
            Assert.That(rule.Tap(driver.NextScan(pick0, true, false, false, 1.5, out bool q5), q5), Is.EqualTo(FormationDriver.ScanDown),
                "stale commit gate must not block a fresh mouse click after state moved on");

            // Idle Observe() clears _lastWasCommit even when the player cancelled purely via keyboard while driver was idle.
            driver.Reset();
            var s0 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: -1, ctrlState: 0x0e, update: 200);
            Assert.That(driver.ClickRow(0, s0, 2.0), Is.True);
            Assert.That(rule.Tap(driver.NextScan(s0, true, false, false, 2.0, out bool q6), q6), Is.EqualTo(FormationDriver.ScanConfirm));
            // Driver is now idle; game transitions to 0x14, observed passively while idle, then keyboard cancels back to 0x0e.
            var s1 = MakeState(new byte[] { 0, 1, 4, 3, 5 }, 3, 5, swapFrom: 0, swapTo: 0, ctrlState: 0x14, update: 203);
            driver.Observe(s1);
            s0.Update = 208;
            Assert.That(driver.ClickRow(2, s0, 2.25), Is.True);
            Assert.That(rule.Tap(driver.NextScan(s0, true, false, false, 2.25, out bool q7), q7), Is.EqualTo(FormationDriver.ScanDown),
                "passive Observe() must clear stale commit gate after keyboard-only cancel");
                rule.AssertOneCursorSoundPerWalk("FormationTests.cs.DriverCommitGateBlocksBleedAndClearsAfterStateMovesOn");
        }

    }
}
