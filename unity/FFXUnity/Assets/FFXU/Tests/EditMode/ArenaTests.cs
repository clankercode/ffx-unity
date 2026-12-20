#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B289 (arena-ui): FXAC/FXAR binary decoders, ArenaModel, ArenaDriver, and ArenaPage staging tests.</summary>
    public sealed class ArenaTests
    {
        private sealed class FakeArenaText : IArenaTextResolver
        {
            public string Raw(byte[] bytes) => bytes.Length == 0 ? "" : Encoding.UTF8.GetString(bytes);
        }

        private static byte[] EncodeFxac(ArenaCapturesState s)
        {
            var buf = new byte[ArenaCapturesState.WireBytes];
            var span = buf.AsSpan();
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'A'; buf[3] = (byte)'C';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), ArenaCapturesState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), s.Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), s.Update);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), ArenaCapturesState.MonsterListLen);
            buf[14] = s.MaxCaptures;
            buf[15] = s.UnlockQuest;

            int off = ArenaCapturesState.HeaderBytes;
            for (int i = 0; i < ArenaCapturesState.MonsterListLen; i++)
            {
                var e = s.Entries[i];
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off, 2), e.Index);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 2, 2), e.MonsterId);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 4, 2), e.SpeciesId);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 6, 2), e.AreaId);
                buf[off + 8] = e.Captured;
                off += ArenaCapturesState.EntryBytes;
            }
            return buf;
        }

        private static byte[] EncodeFxar(ArenaState s)
        {
            int total = ArenaState.HeaderBytes;
            for (int i = 0; i < s.Items.Count; i++)
                total += ArenaState.ItemPrefixBytes + s.Items[i].Text.Length;

            var buf = new byte[total];
            var span = buf.AsSpan();
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'A'; buf[3] = (byte)'R';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), ArenaState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), s.Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), s.Update);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12, 4), s.Sbin);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), s.Gil);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20, 4), s.Page);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(24, 4), s.PageCount);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(28, 2), s.TargetRec);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(30, 2), (ushort)s.Items.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(32, 4), s.CtrlState);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(36, 4), s.Mode);
            buf[40] = s.UnlockQuest;
            buf[41] = s.EventBits;

            int off = ArenaState.HeaderBytes;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off, 2), it.RecIndex);
                buf[off + 2] = it.Kind;
                buf[off + 3] = it.Flags;
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 4, 2), it.X);
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 6, 2), it.Y);
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 8, 2), it.BaseX);
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 10, 2), it.BaseY);
                buf[off + 12] = it.DigitMode;
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 14, 2), it.CaptureIndex);
                BinaryPrimitives.WriteInt32LittleEndian(span.Slice(off + 16, 4), it.DigitValue);
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 20, 2), it.MonsterId);
                for (int d = 0; d < 8; d++)
                    BinaryPrimitives.WriteInt16LittleEndian(span.Slice(off + 22 + d * 2, 2), it.Nav[d]);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 38, 2), (ushort)it.Text.Length);
                off += ArenaState.ItemPrefixBytes;
                it.Text.CopyTo(buf, off);
                off += it.Text.Length;
            }
            return buf;
        }

        private static ArenaItem MakeItem(
            ushort recIndex,
            short x,
            short y,
            string text,
            byte flags = 0,
            byte digitMode = 0,
            int digitValue = 0,
            short captureIndex = -1,
            short monsterId = -1,
            short[]? nav = null,
            short? baseX = null)
        {
            var it = new ArenaItem
            {
                RecIndex = recIndex,
                Kind = 0,
                Flags = flags,
                X = x,
                Y = y,
                BaseX = baseX ?? x,
                BaseY = y,
                DigitMode = digitMode,
                CaptureIndex = captureIndex,
                DigitValue = digitValue,
                MonsterId = monsterId,
                Text = Encoding.UTF8.GetBytes(text),
            };
            for (int d = 0; d < 8; d++)
                it.Nav[d] = nav != null && d < nav.Length ? nav[d] : ArenaItem.NavNone;
            return it;
        }

        private static ArenaState SampleAreaSelectState(short targetRec = 10)
        {
            var s = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagArenaUnlocked | ArenaState.FlagIsMonsterArena,
                Update = 100,
                Sbin = ArenaState.SbinMonsterArena,
                Gil = 250000,
                Page = 20,
                PageCount = 31,
                TargetRec = targetRec,
            };

            s.Items.Add(MakeItem(1, 350, 16, "Arena Title"));
            s.Items.Add(MakeItem(2, 48, 16, "Pick an area."));
            s.Items.Add(MakeItem(3, 350, 44, "", ArenaItem.FlagHasDigit, digitMode: 2, digitValue: 250000));
            s.Items.Add(MakeItem(4, 48, 360, "Choose an area to view fiends."));

            // 2 columns x 4 rows (rec indices 10..13 left, 20..23 right)
            for (int r = 0; r < 4; r++)
            {
                ushort leftRec = (ushort)(10 + r);
                ushort rightRec = (ushort)(20 + r);
                short upL = (short)(r == 0 ? 13 : 10 + r - 1);
                short dnL = (short)(r == 3 ? 10 : 10 + r + 1);
                short upR = (short)(r == 0 ? 23 : 20 + r - 1);
                short dnR = (short)(r == 3 ? 20 : 20 + r + 1);

                byte fL = (byte)(ArenaItem.FlagFocusable | ArenaItem.FlagCanExit | (leftRec == targetRec ? ArenaItem.FlagIsTarget : 0));
                byte fR = (byte)(ArenaItem.FlagFocusable | ArenaItem.FlagCanExit | (rightRec == targetRec ? ArenaItem.FlagIsTarget : 0));
                if (r == 3) fR |= ArenaItem.FlagDimmed;

                s.Items.Add(MakeItem(leftRec, 101, (short)(90 + r * 28), "Area L" + r, fL,
                    nav: new short[] { upL, dnL, (short)rightRec, (short)rightRec, ArenaItem.NavOtherPage, -1, -1, -1 }));
                s.Items.Add(MakeItem(rightRec, 318, (short)(90 + r * 28), "Area R" + r, fR,
                    nav: new short[] { upR, dnR, (short)leftRec, (short)leftRec, ArenaItem.NavOtherPage, -1, -1, -1 }));
            }
            return s;
        }

        private static ArenaState SampleFiendListState(bool showFees = true, bool withConfirmDialog = false, bool withNoticeDialog = false, short targetRec = 10)
        {
            var s = new ArenaState
            {
                Flags = (ushort)(ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagIsMonsterArena
                    | (showFees ? ArenaState.FlagArenaUnlocked : 0)
                    | (withConfirmDialog || withNoticeDialog ? ArenaState.FlagDialogOpen : 0)),
                Update = 200,
                Sbin = ArenaState.SbinMonsterArena,
                Gil = 12000,
                Page = showFees ? 2u : 18u,
                PageCount = 31,
                TargetRec = targetRec,
            };

            s.Items.Add(MakeItem(1, 340, 16, "Region A"));
            s.Items.Add(MakeItem(2, 48, 16, "Pick a fiend."));
            s.Items.Add(MakeItem(3, 48, 355, "Hint footer."));

            // 3 fiends: rec 10 (3/10, 1500), rec 11 (0/10, 1500, dimmed), rec 12 (creation idx 120, unlocked, 6000)
            s.Items.Add(MakeItem(10, 118, 92, "Fiend Alpha",
                (byte)(ArenaItem.FlagFocusable | (targetRec == 10 ? ArenaItem.FlagIsTarget : 0)),
                captureIndex: 8, monsterId: 9,
                nav: new short[] { 12, 11, ArenaItem.NavOtherPage, ArenaItem.NavOtherPage, -1, -1, -1, ArenaItem.NavOtherPage }));
            s.Items.Add(MakeItem(11, 118, 124, "Fiend Beta",
                (byte)(ArenaItem.FlagFocusable | ArenaItem.FlagDimmed | (targetRec == 11 ? ArenaItem.FlagIsTarget : 0)),
                captureIndex: 27, monsterId: 28,
                nav: new short[] { 10, 12, ArenaItem.NavOtherPage, ArenaItem.NavOtherPage, -1, -1, -1, ArenaItem.NavOtherPage }));
            s.Items.Add(MakeItem(12, 118, 156, "Creation Gamma",
                (byte)(ArenaItem.FlagFocusable | (targetRec == 12 ? ArenaItem.FlagIsTarget : 0)),
                captureIndex: 120, monsterId: 300,
                nav: new short[] { 11, 10, ArenaItem.NavOtherPage, ArenaItem.NavOtherPage, -1, -1, -1, ArenaItem.NavOtherPage }));

            // Count digits (mode 1)
            s.Items.Add(MakeItem(20, 185, 93, "", ArenaItem.FlagHasDigit, digitMode: 1, digitValue: 3, captureIndex: 8));
            s.Items.Add(MakeItem(21, 185, 125, "", ArenaItem.FlagHasDigit, digitMode: 1, digitValue: 0, captureIndex: 27));
            s.Items.Add(MakeItem(22, 185, 157, "", ArenaItem.FlagHasDigit, digitMode: 1, digitValue: 1, captureIndex: 120));

            if (showFees)
            {
                s.Items.Add(MakeItem(30, 300, 93, "", ArenaItem.FlagHasDigit, digitMode: 2, digitValue: 1500, monsterId: 9));
                s.Items.Add(MakeItem(31, 300, 125, "", ArenaItem.FlagHasDigit, digitMode: 2, digitValue: 1500, monsterId: 28));
                s.Items.Add(MakeItem(32, 300, 157, "", ArenaItem.FlagHasDigit, digitMode: 2, digitValue: 6000, monsterId: 300));
            }

            if (withConfirmDialog)
            {
                s.Items.Add(MakeItem(40, 174, 170, "Fight this fiend?", ArenaItem.FlagFromDialog, baseX: 574));
                s.Items.Add(MakeItem(41, 220, 198, "", (byte)(ArenaItem.FlagFromDialog | ArenaItem.FlagHasDigit | ArenaItem.FlagDigitGold),
                    digitMode: 2, digitValue: 1500, monsterId: 9, baseX: 620));
                s.Items.Add(MakeItem(42, 220, 220, "", (byte)(ArenaItem.FlagFromDialog | ArenaItem.FlagHasDigit),
                    digitMode: 2, digitValue: 10500, baseX: 620));
                s.Items.Add(MakeItem(43, 190, 250, "Yes",
                    (byte)(ArenaItem.FlagFromDialog | ArenaItem.FlagFocusable | (targetRec == 43 ? ArenaItem.FlagIsTarget : 0)),
                    nav: new short[] { 44, 44, -1, -1, -1, -1, -1, -1 }, baseX: 590));
                s.Items.Add(MakeItem(44, 190, 276, "No",
                    (byte)(ArenaItem.FlagFromDialog | ArenaItem.FlagFocusable | (targetRec == 44 ? ArenaItem.FlagIsTarget : 0)),
                    nav: new short[] { 43, 43, -1, -1, -1, -1, -1, -1 }, baseX: 590));
            }
            else if (withNoticeDialog)
            {
                s.Items.Add(MakeItem(50, 174, 210, "None captured yet.",
                    (byte)(ArenaItem.FlagFromDialog | ArenaItem.FlagFocusable | ArenaItem.FlagIsTarget),
                    baseX: 574));
            }

            return s;
        }

        [Test]
        public void CapturesWireRoundTripAndProgressQueries()
        {
            var src = new ArenaCapturesState
            {
                Flags = ArenaCapturesState.FlagValid | ArenaCapturesState.FlagArenaUnlocked | ArenaCapturesState.FlagAreaConquest,
                Update = 77,
                MaxCaptures = 10,
                UnlockQuest = 7,
            };
            src.Entries[8] = new ArenaMonsterEntry(8, 9, 1003, 2, 3);
            src.Entries[15] = new ArenaMonsterEntry(15, 16, 1004, 2, 10);
            src.Entries[27] = new ArenaMonsterEntry(27, 28, 1006, 2, 0);
            src.Entries[120] = new ArenaMonsterEntry(120, 300, 1000, ArenaCapturesState.AreaAreaConquest, 1);

            byte[] wire = EncodeFxac(src);
            var dst = new ArenaCapturesState();
            Assert.That(dst.Decode(wire), Is.True);
            Assert.That(dst.Valid, Is.True);
            Assert.That(dst.ArenaUnlocked, Is.True);
            Assert.That(dst.AreaConquestUnlocked, Is.True);
            Assert.That(dst.SpeciesConquestUnlocked, Is.False);
            Assert.That(dst.OriginalUnlocked, Is.False);
            Assert.That(dst.Update, Is.EqualTo(77u));
            Assert.That(dst.UnlockQuest, Is.EqualTo(7));

            Assert.That(dst.TryFindByMonsterId(9, out var dingo), Is.True);
            Assert.That(dingo.Index, Is.EqualTo(8));
            Assert.That(dingo.Captured, Is.EqualTo(3));
            Assert.That(dingo.IsCapturable, Is.True);

            Assert.That(dst.TryFindByCaptureIndex(8, out var byIdx), Is.True);
            Assert.That(byIdx.MonsterId, Is.EqualTo(9));
            Assert.That(dst.SpeciesProgress(ArenaCapturesState.SpeciesNone, 1), Is.EqualTo((0, 0)));

            Assert.That(dst.TryFindByMonsterId(300, out var creation), Is.True);
            Assert.That(creation.IsCapturable, Is.False);

            Assert.That(dst.AreaProgress(2, 1), Is.EqualTo((2, 3)));
            Assert.That(dst.AreaConquestProgress(2), Is.EqualTo((2, 3)));
            Assert.That(dst.AreaProgress(2, 10), Is.EqualTo((1, 3)));
            Assert.That(dst.AreaProgress(0, 1), Is.EqualTo((0, 0)));
            Assert.That(dst.SpeciesProgress(1003, 1), Is.EqualTo((1, 1)));
            Assert.That(dst.SpeciesProgress(0, 1), Is.EqualTo((0, 0)));

            // Rejects bad magic or truncated buffer
            Assert.That(dst.Decode(wire.AsSpan(0, 100)), Is.False);
            wire[0] = (byte)'X';
            Assert.That(dst.Decode(wire), Is.False);
        }

        [Test]
        public void ArenaStateWireRoundTripAndChangeKey()
        {
            var src = SampleFiendListState(showFees: true, withConfirmDialog: true, targetRec: 44);
            byte[] wire = EncodeFxar(src);

            var dst = new ArenaState();
            Assert.That(dst.Decode(wire), Is.True);
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.Ready, Is.True);
            Assert.That(dst.DialogOpen, Is.True);
            Assert.That(dst.IsMonsterArena, Is.True);
            Assert.That(dst.Gil, Is.EqualTo(12000u));
            Assert.That(dst.Page, Is.EqualTo(2u));
            Assert.That(dst.TargetRec, Is.EqualTo(44));
            Assert.That(dst.Items.Count, Is.EqualTo(src.Items.Count));

            ulong key0 = dst.ChangeKey();
            src.TargetRec = 43;
            Assert.That(dst.Decode(EncodeFxar(src)), Is.True);
            Assert.That(dst.ChangeKey(), Is.Not.EqualTo(key0));

            // Truncated payload fails cleanly
            Assert.That(dst.Decode(wire.AsSpan(0, ArenaState.HeaderBytes + 4)), Is.False);
        }

        [Test]
        public void ModelClassifiesAreaSelectTwoColumns()
        {
            var st = SampleAreaSelectState(targetRec: 21);
            var model = new ArenaModel();
            model.Update(st, new FakeArenaText());

            Assert.That(model.Ready, Is.True);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.AreaSelect));
            Assert.That(model.Title, Is.EqualTo("Arena Title"));
            Assert.That(model.Subtitle, Is.EqualTo("Pick an area."));
            Assert.That(model.GilText, Is.EqualTo("250,000 Gil"));
            Assert.That(model.FooterHint, Is.EqualTo("Choose an area to view fiends."));
            Assert.That(model.CanGoBack, Is.True);
            Assert.That(model.IsExitBack, Is.True);
            Assert.That(model.Areas.Count, Is.EqualTo(8));
            Assert.That(model.Dialog.Open, Is.False);

            int selectedCount = 0;
            int dimmedCount = 0;
            foreach (var c in model.Areas)
            {
                if (c.Selected)
                {
                    selectedCount++;
                    Assert.That(c.RecIndex, Is.EqualTo(21));
                    Assert.That(c.Column, Is.EqualTo(1));
                }
                if (c.Dimmed) dimmedCount++;
            }
            Assert.That(selectedCount, Is.EqualTo(1));
            Assert.That(dimmedCount, Is.EqualTo(1));
        }

        [Test]
        public void ModelClassifiesFiendListPreUnlockUnlockedAndDialog()
        {
            var text = new FakeArenaText();
            var model = new ArenaModel();

            // Pre-unlock capture list: no fees, shows pager, counts formatted x/10
            var pre = SampleFiendListState(showFees: false, targetRec: 10);
            model.Update(pre, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.FiendList));
            Assert.That(model.ShowFees, Is.False);
            Assert.That(model.HasPrevPage, Is.True);
            Assert.That(model.HasNextPage, Is.True);
            Assert.That(model.CanGoBack, Is.True);
            Assert.That(model.IsExitBack, Is.False);
            Assert.That(model.Fiends.Count, Is.EqualTo(3));
            Assert.That(model.Fiends[0].CountText, Is.EqualTo("3/10"));
            Assert.That(model.Fiends[0].FeeText, Is.EqualTo(""));
            Assert.That(model.Fiends[1].Dimmed, Is.True);
            Assert.That(model.Fiends[2].IsCreation, Is.True);
            Assert.That(model.Fiends[2].CountText, Is.EqualTo("Unlocked"));

            // Unlocked + Confirm Yes/No dialog
            var confirm = SampleFiendListState(showFees: true, withConfirmDialog: true, targetRec: 44);
            model.Update(confirm, text);
            Assert.That(model.ShowFees, Is.True);
            Assert.That(model.Fiends[0].FeeText, Is.EqualTo("1,500 Gil"));
            Assert.That(model.Dialog.Open, Is.True);
            Assert.That(model.Dialog.IsYesNo, Is.True);
            Assert.That(model.Dialog.Prompt, Is.EqualTo("Fight this fiend?"));
            Assert.That(model.Dialog.YesRecIndex, Is.EqualTo(43));
            Assert.That(model.Dialog.NoRecIndex, Is.EqualTo(44));
            Assert.That(model.Dialog.SelectedYes, Is.False);
            Assert.That(model.Dialog.FeeText, Is.EqualTo("1,500 Gil"));
            Assert.That(model.Dialog.GilAfterText, Is.EqualTo("10,500 Gil"));

            // Notice dialog (e.g. not captured yet)
            var notice = SampleFiendListState(showFees: true, withNoticeDialog: true, targetRec: 50);
            model.Update(notice, text);
            Assert.That(model.Dialog.Open, Is.True);
            Assert.That(model.Dialog.IsYesNo, Is.False);
            Assert.That(model.Dialog.Prompt, Is.EqualTo("None captured yet."));
        }

        [Test]
        public void ModelFallsBackToGenericForNonArenaSaMenu()
        {
            var st = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady,
                Update = 10,
                Sbin = 5, // Triangle > Help
                Page = 0,
                PageCount = 2,
                TargetRec = 2,
            };
            st.Items.Add(MakeItem(1, 200, 20, "Help Title"));
            st.Items.Add(MakeItem(2, 60, 80, "Topic One", ArenaItem.FlagFocusable | ArenaItem.FlagIsTarget));

            var model = new ArenaModel();
            model.Update(st, new FakeArenaText());

            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.Generic));
            Assert.That(model.IsMonsterArena, Is.False);
            Assert.That(model.Title, Is.EqualTo("Help Title"));
            Assert.That(model.GenericRows.Count, Is.EqualTo(1));
            Assert.That(model.GenericRows[0].Selected, Is.True);
        }

        [Test]
        public void DriverNavigatesTwoColumnGridAndEnforcesB85AndB29()
        {
            var st = SampleAreaSelectState(targetRec: 10);
            var driver = new ArenaDriver();

            // Shortest path from left row 0 (10) to right row 1 (21) is 2 hops:
            // Down (10->11->21) or Right/Left (10->20->21), strictly shorter than Up (4 hops).
            int step1 = driver.NextStepScan(st, 10, 21);
            Assert.That(step1, Is.EqualTo(ArenaDriver.ScanDown).Or.EqualTo(ArenaDriver.ScanLeft).Or.EqualTo(ArenaDriver.ScanRight));

            // B85 first click on unselected cell 20: walks right, stops WITHOUT confirming!
            driver.ClickItem(20, allowConfirm: true, st, now: 1.0);
            int s1 = driver.NextScan(st, maskUp: true, blocked: false, playerActed: false, now: 1.0);
            Assert.That(s1, Is.EqualTo(ArenaDriver.ScanLeft).Or.EqualTo(ArenaDriver.ScanRight));

            // Settle gate blocks immediate repeat before 5 updates elapse
            st.Update = 102;
            Assert.That(driver.NextScan(st, true, false, false, 1.05), Is.EqualTo(0));

            // Once target reaches 20 and 5 updates pass, FocusItem finishes with 0 (no confirm!)
            st.Update = 106;
            st.TargetRec = 20;
            Assert.That(driver.NextScan(st, true, false, false, 1.2), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            // Second click on already-selected cell 20 confirms with ScanConfirm
            driver.ClickItem(20, allowConfirm: true, st, now: 1.25);
            Assert.That(driver.NextScan(st, true, false, false, 1.25), Is.EqualTo(ArenaDriver.ScanConfirm));

            // B85 safety: ConfirmItem aborts if cursor drifted away before emit
            st.Update = 120;
            driver.ClickItem(20, allowConfirm: true, st, now: 3.0);
            st.TargetRec = 21;
            Assert.That(driver.NextScan(st, true, false, false, 3.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);
            st.TargetRec = 20;

            // CommitHold blocks a follow-up tap while page/target haven't moved yet (< 1.0s)
            st.Update = 130;
            driver.ClickItem(20, allowConfirm: true, st, now: 4.0);
            Assert.That(driver.NextScan(st, true, false, false, 4.0), Is.EqualTo(ArenaDriver.ScanConfirm));
            st.Update = 136;
            driver.ClickItem(20, allowConfirm: true, st, now: 4.2);
            Assert.That(driver.NextScan(st, true, false, false, 4.2), Is.EqualTo(0));

            // B29: playerActed or blocked or !maskUp clears pending goal immediately
            driver.ClickItem(12, allowConfirm: true, st, now: 6.0);
            Assert.That(driver.Busy, Is.True);
            Assert.That(driver.NextScan(st, true, blocked: false, playerActed: true, now: 6.0), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            driver.ClickItem(12, allowConfirm: true, st, now: 6.1);
            Assert.That(driver.NextScan(st, maskUp: false, blocked: false, playerActed: false, now: 6.1), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);

            // Pre-unlock allowConfirm=false on already-selected item never confirms
            driver.ClickItem(20, allowConfirm: false, st, now: 6.2);
            Assert.That(driver.NextScan(st, true, false, false, 6.2), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void DriverAnswersDialogWithoutBleeding()
        {
            var st = SampleFiendListState(showFees: true, withConfirmDialog: true, targetRec: 44);
            var driver = new ArenaDriver();

            // Cursor starts on No (44); clicking Yes (43) steps Up/Down first, then confirms
            driver.AnswerDialog(43, st, now: 1.0);
            int move = driver.NextScan(st, true, false, false, 1.0);
            Assert.That(move, Is.EqualTo(ArenaDriver.ScanUp).Or.EqualTo(ArenaDriver.ScanDown));

            st.Update = 206;
            st.TargetRec = 43;
            int confirm = driver.NextScan(st, true, false, false, 1.2);
            Assert.That(confirm, Is.EqualTo(ArenaDriver.ScanConfirm));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void ArenaPageRegistersOnBit11AndSwitchesLooks()
        {
            bool savedLook = LiveLook.Classic;
            try
            {
                LiveLook.Set(false, "arena test");
                var root = new VisualElement();
                var page = new ArenaPage(root, null);
                Assert.That(page.Bit, Is.EqualTo(ArenaState.MenuBit));
                Assert.That(page.ClassicClassActive, Is.False);

                page.Show(true);
                Assert.That(page.Open, Is.True);

                LiveLook.Set(true, "arena test");
                page.Render(null!, null, null!);
                Assert.That(page.ClassicClassActive, Is.True);

                LiveLook.Set(false, "arena test");
                page.SyncLook();
                Assert.That(page.ClassicClassActive, Is.False);

                // FieldMenuView.Section picks ArenaPage when MainMask has bit 11 (0x800)
                var pages = new IFieldMenuPage[] { page };
                int bit = FieldMenuView.Section(ArenaState.MenuMask, pages, out var chosen);
                Assert.That(bit, Is.EqualTo(ArenaState.MenuBit));
                Assert.That(chosen, Is.SameAs(page));

                page.Show(false);
                Assert.That(page.Open, Is.False);
            }
            finally
            {
                LiveLook.Set(savedLook, "arena test restore");
            }
        }

        [Test]
        public void ArenaPageStagesAreaFiendsAndDialogInBothLooks()
        {
            bool savedLook = LiveLook.Classic;
            try
            {
                LiveLook.Set(false, "arena stage test");
                var root = new VisualElement();
                var page = new ArenaPage(root, null);
                var text = new FakeArenaText();
                page.Show(true);

                // Stage Area Select
                page.StageForTest(SampleAreaSelectState(targetRec: 21), text);
                Assert.That(page.TitleLabelForTest.text, Is.EqualTo("Arena Title"));
                Assert.That(page.BackButtonForTest.text, Is.EqualTo("Exit"));
                Assert.That(page.AreaGridForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(page.FiendPaneForTest.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(page.DialogShown, Is.False);

                // Stage Fiend List + Confirm Dialog in Classic look
                LiveLook.Set(true, "arena stage test");
                page.StageForTest(SampleFiendListState(showFees: true, withConfirmDialog: true, targetRec: 43), text);
                Assert.That(page.ClassicClassActive, Is.True);
                Assert.That(page.BackButtonForTest.text, Is.EqualTo("Back"));
                Assert.That(page.AreaGridForTest.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(page.FiendPaneForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(page.DialogShown, Is.True);
                Assert.That(page.ModalPromptForTest.text, Is.EqualTo("Fight this fiend?"));
            }
            finally
            {
                LiveLook.Set(savedLook, "arena stage test restore");
            }
        }

        [Test]
        public void GenericSaMenuShowsPagerAndSphereMonitorFallbackTitle()
        {
            var root = new VisualElement();
            var page = new ArenaPage(root, null);
            var text = new FakeArenaText();
            page.Show(true);

            var st = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady,
                Update = 50,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 0,
                PageCount = 3,
                TargetRec = 2,
            };
            st.Items.Add(MakeItem(2, 60, 80, "Sphere 1",
                ArenaItem.FlagFocusable | ArenaItem.FlagIsTarget,
                nav: new short[] { -1, -1, ArenaItem.NavOtherPage, ArenaItem.NavOtherPage, -1, -1, -1, -1 }));

            page.ApplyWire(EncodeFxar(st), 0, 1, text);
            Assert.That(page.Model.Kind, Is.EqualTo(ArenaScreenKind.Generic));
            Assert.That(page.TitleLabelForTest.text, Is.EqualTo("Sphere Monitor"));
            Assert.That(page.GenericListForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(page.PagerForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void OpenIdleWireRenderAllocatesZeroBytesAndTwentyOpenCloseCyclesDoNotLeak()
        {
            var root = new VisualElement();
            var page = new ArenaPage(root, null);
            var text = new FakeArenaText();
            int initialNodes = CountVisualElements(root);

            var area = SampleAreaSelectState(targetRec: 21);
            byte[] wire = EncodeFxar(area);
            page.Show(true);
            page.ApplyWire(wire, language: 0, textVersion: 1, text);

            // Warm up once on the idle path, then verify 50 idle frames with advancing update counter allocate 0 B.
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(8, 4), 101u);
            page.ApplyWire(wire, language: 0, textVersion: 1, text);

            uint next = 102;
            long idleBytes = Allocations.LeastBytes(() =>
            {
                long mem0 = AllocCounter.TotalBytes();
                for (int f = 0; f < 50; f++)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(8, 4), next++);
                    page.ApplyWire(wire, language: 0, textVersion: 1, text);
                }
                return AllocCounter.Since(mem0);
            });
            Assert.That(idleBytes, Is.EqualTo(0L), "open & idle ArenaPage.ApplyWire must allocate 0 bytes/frame");
            Assert.That(page.State.Update, Is.EqualTo(next - 1));

            // Open and close 20 times across different screen types: zero VisualElement growth.
            byte[] fiendWire = EncodeFxar(SampleFiendListState(showFees: true, withConfirmDialog: true, targetRec: 43));
            for (int cycle = 0; cycle < 20; cycle++)
            {
                page.Show(true);
                page.ApplyWire((cycle & 1) == 0 ? wire : fiendWire, language: 0, textVersion: 1, text);
                page.Show(false);
            }
            Assert.That(CountVisualElements(root), Is.EqualTo(initialNodes));
            Assert.That(page.Open, Is.False);
            Assert.That(page.Driver.Busy, Is.False);
        }

        [Test]
        public void MaskUpClearsOnBattleRoomChangeEscAndBitClear()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            s.Menus.MainMask = ArenaState.MenuMask;
            Assert.That(ArenaPage.IsMaskUp(s), Is.True);

            s.World.Battle = true;
            Assert.That(ArenaPage.IsMaskUp(s), Is.False);
            s.World.Battle = false;

            s.World.MapChange = true;
            Assert.That(ArenaPage.IsMaskUp(s), Is.False);
            s.World.MapChange = false;

            s.Menus.EscMenu = true;
            Assert.That(ArenaPage.IsMaskUp(s), Is.False);
            s.Menus.EscMenu = false;

            s.Menus.MainMask = 0;
            Assert.That(ArenaPage.IsMaskUp(s), Is.False);
        }

        private static int CountVisualElements(VisualElement node)
        {
            int count = 1;
            int n = node.hierarchy.childCount;
            for (int i = 0; i < n; i++)
                count += CountVisualElements(node.hierarchy[i]);
            return count;
        }

        [Test]
        public void AWalkAcrossTheAreaGrid_OneCursorSoundPerWalk()
        {
            // Lane B476: one click is one move of the player's, though the walk round the corner needs two taps.
            var st = SampleAreaSelectState(targetRec: 10);
            var driver = new ArenaDriver();
            var rule = new CursorSoundWalkRule();
            rule.Begin();
            driver.ClickItem(21, allowConfirm: true, st, now: 1.0);
            int first = rule.Tap(driver.NextScan(st, maskUp: true, blocked: false, playerActed: false, now: 1.0, out bool q1), q1);
            Assert.That(first, Is.EqualTo(ArenaDriver.ScanDown).Or.EqualTo(ArenaDriver.ScanRight));
            bool downFirst = first == ArenaDriver.ScanDown;
            // the game's answer: one row down, or one column over
            st.Update += 5;
            st.TargetRec = (short)(downFirst ? 11 : 20);
            int second = rule.Tap(driver.NextScan(st, true, false, false, 1.2, out bool q2), q2);
            Assert.That(second, Is.EqualTo(ArenaDriver.ScanLeft).Or.EqualTo(ArenaDriver.ScanRight), "then across");
            st.Update += 5;
            st.TargetRec = 21;
            Assert.That(rule.Tap(driver.NextScan(st, true, false, false, 1.4, out bool q3), q3), Is.EqualTo(0), "arrived: a first click never confirms");
            Assert.That(driver.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("ArenaTests.AWalkAcrossTheAreaGrid_OneCursorSoundPerWalk");
        }


        // ---- lane B575 (audit-small-fixes): the footer's hint never narrows below its text ----

        /// <summary>The game's text as the player reads it: cleaned, its keys remembered (as <c>UiText.Raw</c> does).</summary>
        private sealed class CleanArenaText : IArenaTextResolver
        {
            public string Raw(byte[] bytes) => MessageView.Clean(Encoding.UTF8.GetString(bytes));
        }

        /// <summary>The frames the player's panel gives: a layout, then the hint's geometry change answered.</summary>
        private static void Frames(KeyHintTests.HintPanel panel, ArenaPage page, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                panel.Layout();
                KeyRunLabel.RelayoutForTest(page.HintLabelForTest);
            }
            panel.Layout();
        }

        /// <summary>
        /// Lane B575 (the owner's report of 2026-12-17 14:29, build 228): the Monster Arena's area list shows the game's
        /// own hint (words and keys) after the fiend list's short Back hint. In a real panel at each Interface scale, at
        /// 16:9 and at 21:9, the hint keeps its line: it was squeezed to two letters a line under an empty footer.
        /// </summary>
        [TestCase(0.85f, 1920, 1080), TestCase(1f, 1920, 1080), TestCase(1.25f, 1920, 1080),
         TestCase(0.85f, 2560, 1080), TestCase(1f, 2560, 1080), TestCase(1.25f, 2560, 1080)]
        public void ArenaHintKeepsItsLineAfterTheFiendList(float uiScale, int width, int height)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            bool savedLook = LiveLook.Classic;
            try
            {
                var size = new Vector2Int(width, height);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = uiScale;
                LiveLook.Set(false, "arena hint test");
                using var panel = new KeyHintTests.HintPanel(width, height);
                panel.Window(size, InterfaceScale.Current);
                var page = new ArenaPage(panel.Root, null);
                page.Show(true);
                var text = new CleanArenaText();
                var areas = SampleAreaSelectState(targetRec: 21);
                areas.Items[3].Text = Encoding.UTF8.GetBytes("Select: {0b:4f}  Confirm: {0b:31}  Exit: {0b:39}");
                string hint = MessageView.Clean(Encoding.UTF8.GetString(areas.Items[3].Text));

                // the fiend list (FFXU's short Back hint), then the area list with the game's own
                page.StageForTest(SampleFiendListState(showFees: true), text);
                Frames(panel, page, 4);
                page.StageForTest(areas, text);
                Frames(panel, page, 8);

                string where = "UI " + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x"
                    + height;
                var label = page.HintLabelForTest;
                Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True,
                    where + ": the hint's keys are badges");
                Assert.That(boxes.Length, Is.EqualTo(3), where + ": the four arrows, confirm and exit");
                Assert.That(label.text, Does.Not.Contain("\n"), where + ": one line, as the footer has room for it");
                var mode = VisualElement.MeasureMode.Undefined;
                float natural = label.MeasureTextSize(KeyRunText.Rich(hint, KeyRunText.KeysOf(hint), false), 0f, mode, 0f,
                    mode).x;
                Assert.That(label.contentRect.width, Is.GreaterThanOrEqualTo(natural - 1f), where + ": as wide as its text");
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
                LiveLook.Set(savedLook, "arena hint test restore");
            }
        }
    }
}
