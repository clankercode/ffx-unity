// FFXU (lane B389, blitz-tech-menu): EditMode tests for the BlitzTechMenuState wire decoder,
// cell classification (learned vs set vs key vs unlearned vs passive over-HP), hidden window mask,
// and responsive layout across 16:9, 21:9, and 4:3 in both Remastered and Classic looks.
using System;
using System.Buffers.Binary;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class BlitzTechMenuTests
    {
        private static byte[] MakeBuffer(
            uint update = 42,
            byte flags = BlitzTechMenuState.FlagActive | BlitzTechMenuState.FlagGridOpen,
            byte slot = 2,
            byte player = 14,
            byte editSlot = 3,
            byte page = 0,
            byte slotCount = 4,
            sbyte cursor = 18,
            short baseHp = 934,
            short currentHp = 884,
            byte[] keyTechs = null,
            byte[] equipped = null,
            uint learnedP1 = (1u << 5) | (1u << 11) | (1u << 19),
            uint learnedP2 = (1u << 11) | (1u << 16) | (1u << 26),
            uint uncoveredP1 = (1u << 1) | (1u << 5) | (1u << 11) | (1u << 19),
            uint uncoveredP2 = (1u << 11) | (1u << 16) | (1u << 26))
        {
            var b = new byte[BlitzTechMenuState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'T';
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), BlitzTechMenuState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), BlitzTechMenuState.WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), update);
            b[12] = flags;
            b[13] = slot;
            b[14] = player;
            b[15] = editSlot;
            b[16] = page;
            b[17] = slotCount;
            b[18] = unchecked((byte)cursor);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), baseHp);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), currentHp);
            var keys = keyTechs ?? new byte[] { 29, 32, 41 };
            for (int i = 0; i < BlitzTechMenuState.KeyTechCount && i < keys.Length; i++) b[24 + i] = keys[i];
            var eq = equipped ?? new byte[] { 5, 11, 46, 0, 0 };
            for (int i = 0; i < BlitzTechMenuState.MaxEquipped && i < eq.Length; i++) b[27 + i] = eq[i];
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(32), learnedP1);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(36), learnedP2);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(40), uncoveredP1);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44), uncoveredP2);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 3 * 2), 90);   // Sphere Shot
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 5 * 2), 20);   // Venom Shot
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 11 * 2), 30);  // Wither Shot
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 19 * 2), 510); // Nap Pass 3
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 41 * 2), 50);  // Anti-Venom 2
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 46 * 2), 10);  // Regen
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(48 + 56 * 2), 950); // Passive cost > currentHp 884
            return b;
        }

        [Test]
        public void DecodeReadsKnownBufferAndRejectsTruncatedOrBadMagic()
        {
            var state = new BlitzTechMenuState();
            var buf = MakeBuffer();
            Assert.That(state.Decode(buf, buf.Length), Is.True);
            Assert.That(state.Update, Is.EqualTo(42u));
            Assert.That(state.Active, Is.True);
            Assert.That(state.GridOpen, Is.True);
            Assert.That(state.IsPage2, Is.False);
            Assert.That(state.Slot, Is.EqualTo(2));
            Assert.That(state.Player, Is.EqualTo(14));
            Assert.That(state.EditSlot, Is.EqualTo(3));
            Assert.That(state.SlotCount, Is.EqualTo(4));
            Assert.That(state.Cursor, Is.EqualTo(18));
            Assert.That(state.BaseHp, Is.EqualTo(934));
            Assert.That(state.CurrentHp, Is.EqualTo(884));
            Assert.That(state.KeyTechs, Is.EqualTo(new byte[] { 29, 32, 41 }));
            Assert.That(state.Equipped, Is.EqualTo(new byte[] { 5, 11, 46, 0, 0 }));
            Assert.That(state.IsLearned(5), Is.True);
            Assert.That(state.IsLearned(19), Is.True);
            Assert.That(state.IsLearned(41), Is.True);
            Assert.That(state.IsLearned(1), Is.False);
            Assert.That(state.IsUncovered(1), Is.True);
            Assert.That(state.IsEquipped(5), Is.True);
            Assert.That(state.IsEquipped(19), Is.False);
            Assert.That(state.IsKeyTech(41), Is.True);
            Assert.That(state.CostOf(19), Is.EqualTo(510));
            Assert.That(state.CostOf(46), Is.EqualTo(10));

            Assert.That(state.Decode(buf, BlitzTechMenuState.WireBytes - 1), Is.False);
            Assert.That(state.Active, Is.False);

            buf[0] = (byte)'X';
            Assert.That(state.Decode(buf, buf.Length), Is.False);
            Assert.That(state.Active, Is.False);
        }

        [Test]
        public void ClassifyCellDistinguishesLearnedSetKeyUnlearnedEmptyPassiveOverHpAndActions()
        {
            var state = new BlitzTechMenuState();
            var buf = MakeBuffer();
            Assert.That(state.Decode(buf, buf.Length), Is.True);

            // Page 1: index 4 -> tech 5 (Venom Shot: learned AND equipped in slot 0)
            var venom = BlitzTechMenu.ClassifyCell(state, 4);
            Assert.That(venom.TechId, Is.EqualTo(5));
            Assert.That(venom.Kind, Is.EqualTo(BlitzTechCellKind.LearnedSet));
            Assert.That(venom.Cost, Is.EqualTo(20));
            Assert.That(venom.EquippedSlot, Is.EqualTo(0));

            // Page 1: index 18 -> tech 19 (Nap Pass 3: learned, available, 510 HP)
            var napPass = BlitzTechMenu.ClassifyCell(state, 18);
            Assert.That(napPass.TechId, Is.EqualTo(19));
            Assert.That(napPass.Kind, Is.EqualTo(BlitzTechCellKind.LearnedAvailable));
            Assert.That(napPass.Cost, Is.EqualTo(510));
            Assert.That(napPass.OverHp, Is.False);

            // Page 1: index 0 -> tech 1 (uncovered, not learned)
            var unlearned = BlitzTechMenu.ClassifyCell(state, 0);
            Assert.That(unlearned.TechId, Is.EqualTo(1));
            Assert.That(unlearned.Kind, Is.EqualTo(BlitzTechCellKind.Unlearned));

            // Page 1: index 1 -> tech 2 (not learned, not uncovered)
            var empty = BlitzTechMenu.ClassifyCell(state, 1);
            Assert.That(empty.TechId, Is.EqualTo(2));
            Assert.That(empty.Kind, Is.EqualTo(BlitzTechCellKind.Empty));

            // Actions: 30 Drop Tech, 31 Next Page
            Assert.That(BlitzTechMenu.ClassifyCell(state, 30).Kind, Is.EqualTo(BlitzTechCellKind.Action));
            Assert.That(BlitzTechMenu.ClassifyCell(state, 31).Kind, Is.EqualTo(BlitzTechCellKind.Action));

            // Page 2: tech 41 (index 10) is learned AND a key tech; tech 56 (index 25) is passive over HP (950 > 884)
            var p2Buf = MakeBuffer(
                flags: BlitzTechMenuState.FlagActive | BlitzTechMenuState.FlagGridOpen | BlitzTechMenuState.FlagPage2,
                page: 1);
            Assert.That(state.Decode(p2Buf, p2Buf.Length), Is.True);
            var keyTech = BlitzTechMenu.ClassifyCell(state, 10);
            Assert.That(keyTech.TechId, Is.EqualTo(41));
            Assert.That(keyTech.Kind, Is.EqualTo(BlitzTechCellKind.LearnedAvailable));
            Assert.That(keyTech.IsKey, Is.True);

            var overHp = BlitzTechMenu.ClassifyCell(state, 25);
            Assert.That(overHp.TechId, Is.EqualTo(56));
            Assert.That(overHp.Kind, Is.EqualTo(BlitzTechCellKind.LearnedAvailable));
            Assert.That(overHp.OverHp, Is.True);

            // Luca halftime case: tech 3 (Sphere Shot) pre-equipped in slot 0 even when learned bit 3 is clear
            var preEquippedBuf = MakeBuffer(
                equipped: new byte[] { 3, 0, 0, 0, 0 },
                learnedP1: 1u << 1,
                uncoveredP1: 1u << 3,
                slotCount: 1);
            Assert.That(state.Decode(preEquippedBuf, preEquippedBuf.Length), Is.True);
            var preEq = BlitzTechMenu.ClassifyCell(state, 2);
            Assert.That(preEq.TechId, Is.EqualTo(3));
            Assert.That(preEq.Kind, Is.EqualTo(BlitzTechCellKind.LearnedSet));
            Assert.That(preEq.EquippedSlot, Is.EqualTo(0));
            Assert.That(preEq.Cost, Is.EqualTo(90));
        }

        [Test]
        public void HiddenMessageMaskHidesCollidingWindowsInBothLooksAndWindow4OnlyInRemastered()
        {
            var blitz = new BlitzState { Flags = BlitzState.FlagSetUp };
            blitz.WindowMessage[4] = 33;
            var menu = new BlitzTechMenuState();
            Assert.That(menu.Decode(MakeBuffer(), BlitzTechMenuState.WireBytes), Is.True);

            uint remastered = BlitzTechMenu.HiddenMessageMask(blitz, menu, classic: false, blocked: false);
            Assert.That(remastered, Is.EqualTo((1u << 0) | (1u << 1) | (1u << 4) | (1u << 5)));

            uint classic = BlitzTechMenu.HiddenMessageMask(blitz, menu, classic: true, blocked: false);
            Assert.That(classic, Is.EqualTo((1u << 0) | (1u << 5)));

            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, classic: false, blocked: true), Is.EqualTo(0u));

            blitz.WindowMessage[4] = 0xff;
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, classic: false, blocked: false), Is.EqualTo(0u));
        }

        [TestCase(1280f, 720f, "16:9 720p")]
        [TestCase(1920f, 1080f, "16:9 1080p")]
        [TestCase(1680f, 720f, "21:9 720p")]
        [TestCase(2560f, 1080f, "21:9 1080p")]
        [TestCase(960f, 720f, "4:3 720p")]
        [TestCase(1440f, 1080f, "4:3 1080p")]
        [TestCase(1024f, 576f, "16:9 125% scale")]
        public void RemasteredLayoutFitsViewportWithoutOverlapAcrossAspects(float w, float h, string label)
        {
            var view = new Vector2(w, h);
            var frame = MessageView.DesignFrame(view);
            var layout = BlitzTechMenu.ComputeRemasteredLayout(view);

            Assert.That(layout.Cells, Is.Not.Null.And.Length.EqualTo(BlitzTechMenuState.GridChoiceCount), label);
            Assert.That(layout.CardRect.xMin, Is.GreaterThanOrEqualTo(BlitzTechMenu.ViewportInset - 0.5f), label);
            Assert.That(layout.CardRect.yMin, Is.GreaterThanOrEqualTo(frame.y + frame.height * 0.27f - 1f),
                label + " must stay below Window 3 tech description");
            Assert.That(layout.CardRect.xMax, Is.LessThanOrEqualTo(w - BlitzTechMenu.ViewportInset + 0.5f), label);
            Assert.That(layout.CardRect.yMax, Is.LessThanOrEqualTo(h - BlitzTechMenu.ViewportInset + 0.5f), label);
            Assert.That(layout.RowHeight, Is.GreaterThanOrEqualTo(20f), label);
            Assert.That(layout.FooterHeight, Is.GreaterThanOrEqualTo(48f), label);

            for (int i = 0; i < layout.Cells.Length; i++)
            {
                var c = layout.Cells[i];
                Assert.That(c.width, Is.GreaterThanOrEqualTo(180f), $"{label} cell {i} width");
                Assert.That(c.height, Is.GreaterThanOrEqualTo(20f), $"{label} cell {i} height");
                Assert.That(c.xMin, Is.GreaterThanOrEqualTo(-0.5f), $"{label} cell {i} xMin");
                Assert.That(c.yMin, Is.GreaterThanOrEqualTo(-0.5f), $"{label} cell {i} yMin");
                Assert.That(c.xMax, Is.LessThanOrEqualTo(layout.GridWidth + 0.5f), $"{label} cell {i} xMax");
                Assert.That(c.yMax, Is.LessThanOrEqualTo(layout.GridHeight + 0.5f), $"{label} cell {i} yMax");
                for (int j = i + 1; j < layout.Cells.Length; j++)
                    Assert.That(c.Overlaps(layout.Cells[j]), Is.False, $"{label} cells {i} and {j} overlap");
            }

            // Column-major order: 0..9 in col 0, 10..19 in col 1, 20..29 in col 2; 30 & 31 below row 9
            Assert.That(layout.Cells[10].xMin, Is.GreaterThan(layout.Cells[0].xMax), label);
            Assert.That(layout.Cells[20].xMin, Is.GreaterThan(layout.Cells[10].xMax), label);
            Assert.That(layout.Cells[30].yMin, Is.GreaterThanOrEqualTo(layout.Cells[9].yMax), label);
            Assert.That(layout.Cells[31].yMin, Is.GreaterThanOrEqualTo(layout.Cells[29].yMax), label);
        }

        [TestCase(1280f, 720f, "16:9 720p")]
        [TestCase(1680f, 720f, "21:9 720p")]
        [TestCase(960f, 720f, "4:3 720p")]
        [TestCase(1920f, 1080f, "16:9 1080p")]
        public void ClassicFooterFitsUnderTechMenuAcrossAspects(float w, float h, string label)
        {
            var view = new Vector2(w, h);
            var frame = MessageView.DesignFrame(view);
            var win4 = new Rect(frame.x + frame.width * 0.068f, frame.y + frame.height * 0.276f,
                frame.width * 0.86f, frame.height * 0.51f);
            var footerSize = new Vector2(frame.width * 0.91f, 76f);
            var rect = BlitzTechMenu.ComputeClassicFooterRect(view, win4, footerSize);

            Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(BlitzTechMenu.ViewportInset - 0.5f), label);
            Assert.That(rect.xMax, Is.LessThanOrEqualTo(w - BlitzTechMenu.ViewportInset + 0.5f), label);
            Assert.That(rect.xMin, Is.EqualTo(win4.xMin).Within(1f), label + " aligns left edge with window 4");
            Assert.That(rect.width, Is.EqualTo(win4.width).Within(1f), label + " aligns width with window 4");
            Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(win4.yMax), label + " must sit under window 4");
            Assert.That(rect.yMax, Is.LessThanOrEqualTo(h - BlitzTechMenu.ViewportInset + 0.5f), label);
        }

        [Test]
        public void LiveUiSwitchesCleanlyBetweenRemasteredMenuAndClassicFooterAndHidesOnCover()
        {
            var host = new GameObject("BlitzTechMenu live UI test");
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                var ui = host.AddComponent<Ui>();
                var root = new VisualElement();
                var view = new BlitzTechMenu(root, ui);
                view.Place(new Vector2(1280f, 720f));

                var blitz = new BlitzState { Flags = BlitzState.FlagSetUp };
                blitz.WindowMessage[4] = BlitzCards.TechGridMessage;
                var menu = new BlitzTechMenuState();
                Assert.That(menu.Decode(MakeBuffer(), BlitzTechMenuState.WireBytes), Is.True);

                var snap = new FFXU.Api.Snapshot
                {
                    Update = 42,
                    World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
                };
                snap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 18, Flags = 8192 });

                // Remastered: full redesigned card shown, Classic footer hidden
                FFXU.Runtime.Looks.LiveLook.Set(false, "BlitzTechMenuTests");
                view.RenderForTest(blitz, menu, snap, blocked: false);
                Assert.That(view.RemasteredShown, Is.True);
                Assert.That(view.ClassicFooterShown, Is.False);
                Assert.That(view.GridShownRows, Is.EqualTo(BlitzTechMenuState.GridChoiceCount));
                Assert.That(view.GridCursor, Is.EqualTo(18));
                Assert.That(view.FooterText, Does.Contain("884"));

                // Cover(true) hides the menu (Esc menu up); Cover(false) restores it
                view.Cover(true);
                Assert.That(view.RemasteredShown, Is.False);
                Assert.That(view.ClassicFooterShown, Is.False);
                view.Cover(false);
                Assert.That(view.RemasteredShown, Is.True);

                // F7 -> Classic: Remastered card hides, Classic footer shows with HP & key/set techs
                FFXU.Runtime.Looks.LiveLook.Set(true, "BlitzTechMenuTests");
                view.Cover(false);
                Assert.That(view.RemasteredShown, Is.False);
                Assert.That(view.ClassicFooterShown, Is.True);
                Assert.That(view.FooterText, Does.Contain("884"));
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "BlitzTechMenuTests");
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void WrapWalkTakesShortestRingPathAndAllowsProgressPastTwoSeconds()
        {
            var intent = new CursorIntent();
            // From 0 to Next Page (31) on a 32-item wrapping ring: 1 tap Up (0xc8), not 31 taps Down.
            intent.Set(31, confirm: true);
            Assert.That(intent.WrapDistance(0, 32), Is.EqualTo(1));
            Assert.That(intent.NextWrap(0, 32), Is.EqualTo(0xc8), "0 -> 31 wraps Up");
            Assert.That(intent.NextWrap(31, 32), Is.EqualTo(0x1c), "confirms on arrival");
            Assert.That(intent.NextWrap(31, 32), Is.EqualTo(0), "cleared after confirm");

            // From 31 to 0: 1 tap Down (0xd0).
            intent.Set(0, confirm: false);
            Assert.That(intent.WrapDistance(31, 32), Is.EqualTo(1));
            Assert.That(intent.NextWrap(31, 32), Is.EqualTo(0xd0), "31 -> 0 wraps Down");

            // From 0 to Drop Tech (30): 2 taps Up (0xc8).
            intent.Set(30, confirm: true);
            Assert.That(intent.WrapDistance(0, 32), Is.EqualTo(2));
            Assert.That(intent.NextWrap(0, 32), Is.EqualTo(0xc8), "0 -> 30 wraps Up");

            // From 0 to 15: forward (Down); from 0 to 17: backward (Up).
            intent.Set(15, confirm: false);
            Assert.That(intent.NextWrap(0, 32), Is.EqualTo(0xd0));
            intent.Set(17, confirm: false);
            Assert.That(intent.NextWrap(0, 32), Is.EqualTo(0xc8));

            // A 16-step walk at 1x speed (~2.7s) making progress every ~0.17s must NOT time out;
            // a stalled walk with > 2s since last progress MUST time out.
            Assert.That(MenuList.WalkTimedOut(now: 2.7, lastRequest: 0.0, lastProgress: 2.55, ringWrap: true), Is.False,
                "active progress on a 32-cell ring must not abort at 2s");
            Assert.That(MenuList.WalkTimedOut(now: 3.0, lastRequest: 0.0, lastProgress: 0.9, ringWrap: true), Is.True,
                "stalled walk > 2s without progress must abort");
            Assert.That(MenuList.WalkTimedOut(now: 8.5, lastRequest: 0.0, lastProgress: 8.4, ringWrap: true), Is.True,
                "hard cap prevents runaway walks");

            // BlitzTechMenu configures its 32-cell MenuList for wrapping ring navigation.
            var host = new GameObject("BlitzTechMenu wrap config test");
            try
            {
                var ui = host.AddComponent<Ui>();
                var view = new BlitzTechMenu(new VisualElement(), ui);
                Assert.That(view.GridWraps, Is.True);
                Assert.That(view.GridTotal, Is.EqualTo(BlitzTechMenuState.GridChoiceCount));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void LearnedCountIncludesPreEquippedTechWhenLearnedBitIsClear()
        {
            var state = new BlitzTechMenuState();
            var buf = MakeBuffer(
                equipped: new byte[] { 3, 0, 0, 0, 0 },
                learnedP1: 1u << 1,
                learnedP2: 0u,
                uncoveredP1: 1u << 3,
                slotCount: 1);
            Assert.That(state.Decode(buf, buf.Length), Is.True);
            Assert.That(state.LearnedCount(), Is.EqualTo(2),
                "pre-equipped Sphere Shot (tech 3) must be counted beside Jecht Shot (tech 1)");
        }

        [Test]
        public void ClassicFooterRealignsWhenWindow4RectBecomesAvailableAfterLookSwitch()
        {
            var host = new GameObject("BlitzTechMenu classic realign test");
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                var ui = host.AddComponent<Ui>();
                var view = new BlitzTechMenu(new VisualElement(), ui);
                view.Place(new Vector2(1280f, 720f));

                var blitz = new BlitzState { Flags = BlitzState.FlagSetUp };
                blitz.WindowMessage[4] = BlitzCards.TechGridMessage;
                var menu = new BlitzTechMenuState();
                Assert.That(menu.Decode(MakeBuffer(), BlitzTechMenuState.WireBytes), Is.True);
                var snap = new FFXU.Api.Snapshot
                {
                    Update = 42,
                    World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
                };
                snap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 0, Flags = 8192 });

                // F7 to Classic before Window 4 has finished its first layout pass (TryWindowRect unavailable).
                FFXU.Runtime.Looks.LiveLook.Set(true, "BlitzTechMenuTests");
                view.Window4RectForTest = null;
                view.RenderForTest(blitz, menu, snap, blocked: false);
                Assert.That(view.ClassicFooterShown, Is.True);

                // Next frame: Window 4 finishes layout while the game is paused (only Cover runs).
                var win4 = new Rect(87f, 249f, 1180f, 360f);
                view.Window4RectForTest = win4;
                view.Cover(false);
                Assert.That(view.ClassicFooterElement.style.left.value.value, Is.EqualTo(win4.x).Within(1f),
                    "footer left must snap to Window 4 once laid out");
                Assert.That(view.ClassicFooterElement.style.width.value.value, Is.EqualTo(win4.width).Within(1f),
                    "footer width must snap to Window 4 once laid out");
                Assert.That(view.ClassicFooterElement.style.top.value.value,
                    Is.EqualTo(win4.yMax + BlitzTechMenu.ClassicFooterGap).Within(1f),
                    "footer top must sit directly beneath Window 4");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "BlitzTechMenuTests");
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SteadyStateRenderAndCoverAllocateZeroBytesInBothLooks()
        {
            if (!FFXU.Runtime.Allocation.AllocCounter.Available)
                Assert.Ignore(FFXU.Runtime.Allocation.AllocCounter.NotMeasurable);

            var host = new GameObject("BlitzTechMenu zero-alloc test");
            bool wasClassic = FFXU.Runtime.Looks.LiveLook.Classic;
            try
            {
                var ui = host.AddComponent<Ui>();
                var view = new BlitzTechMenu(new VisualElement(), ui);
                view.Place(new Vector2(1280f, 720f));
                view.Window4RectForTest = new Rect(87f, 249f, 1180f, 360f);

                var blitz = new BlitzState { Flags = BlitzState.FlagSetUp };
                blitz.WindowMessage[4] = BlitzCards.TechGridMessage;
                var buf = MakeBuffer();
                var menu = new BlitzTechMenuState();
                Assert.That(menu.Decode(buf, buf.Length), Is.True);
                var snap = new FFXU.Api.Snapshot
                {
                    Update = 42,
                    World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
                };
                snap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 18, Flags = 8192 });

                foreach (bool classic in new[] { false, true })
                {
                    FFXU.Runtime.Looks.LiveLook.Set(classic, "BlitzTechMenuTests");
                    // Warm up first open + layout
                    for (int i = 0; i < 4; i++)
                    {
                        snap.Update++;
                        menu.Decode(buf, buf.Length);
                        BlitzTechMenu.HiddenMessageMask(blitz, menu, classic, blocked: false);
                        view.RenderForTest(blitz, menu, snap, blocked: false);
                        view.Cover(false);
                    }

                    long bytes = FFXU.Tests.Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        for (int f = 0; f < 60; f++)
                        {
                            snap.Update++;
                            menu.Decode(buf, buf.Length);
                            _ = BlitzTechMenu.HiddenMessageMask(blitz, menu, classic, blocked: false);
                            view.RenderForTest(blitz, menu, snap, blocked: false);
                            view.Cover(false);
                        }
                        return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                    });
                    Assert.That(bytes, Is.EqualTo(0L),
                        (classic ? "Classic" : "Remastered") + " steady state must allocate 0 B/frame");
                }
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(wasClassic, "BlitzTechMenuTests");
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void HiddenMessageMaskClearsOutsideBlitzInBattleAndWhenWindow4IsClosing()
        {
            var blitz = new BlitzState { Flags = BlitzState.FlagSetUp };
            blitz.WindowMessage[4] = BlitzCards.TechGridMessage;
            var menu = new BlitzTechMenuState();
            Assert.That(menu.Decode(MakeBuffer(), BlitzTechMenuState.WireBytes), Is.True);

            // Active window 4 (State == 2) in bltz0200: masks 0/1/4/5 in Remastered, 0/5 in Classic.
            var openSnap = new FFXU.Api.Snapshot
            {
                Update = 50,
                World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
            };
            openSnap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 0, Flags = 8192 });
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, openSnap, classic: false, blocked: false),
                Is.EqualTo((1u << 0) | (1u << 1) | (1u << 4) | (1u << 5)));
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, openSnap, classic: true, blocked: false),
                Is.EqualTo((1u << 0) | (1u << 5)));

            // Opening window 4 (State == 1) in bltz0200: hides immediately to avoid a 1-frame overlap flash.
            var openingSnap = new FFXU.Api.Snapshot
            {
                Update = 51,
                World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
            };
            openingSnap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 1, Choice = 0, Flags = 8192 });
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, openingSnap, classic: false, blocked: false),
                Is.EqualTo((1u << 0) | (1u << 1) | (1u << 4) | (1u << 5)));

            // Closing window 4 (State == 3, fade-out while window 0 slot list reopens): must clear immediately!
            var closingSnap = new FFXU.Api.Snapshot
            {
                Update = 52,
                World = new FFXU.Api.World { Event = "bl/bltz0200", Language = 1 },
            };
            closingSnap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 3, Choice = 0, Flags = 8192 });
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, closingSnap, classic: false, blocked: false),
                Is.EqualTo(0u), "closing window 4 must immediately stop hiding windows 0/1/4/5");

            // Non-blitz room reusing window 4 (even if BlitzState/TechMenu were stale): must clear!
            var otherRoom = new FFXU.Api.Snapshot
            {
                Update = 53,
                World = new FFXU.Api.World { Event = "bs/bsil0000", Language = 1 },
            };
            otherRoom.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 0, Flags = 0 });
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, otherRoom, classic: false, blocked: false),
                Is.EqualTo(0u), "non-blitz room must never inherit Set Techs hidden mask");

            // Battle: must clear!
            var battleSnap = new FFXU.Api.Snapshot
            {
                Update = 54,
                World = new FFXU.Api.World { Event = "bl/bltz0200", Battle = true, Language = 1 },
            };
            battleSnap.Messages.Add(new FFXU.Api.Message { Window = 4, State = 2, Choice = 0, Flags = 0 });
            Assert.That(BlitzTechMenu.HiddenMessageMask(blitz, menu, battleSnap, classic: false, blocked: false),
                Is.EqualTo(0u), "battle must never inherit Set Techs hidden mask");
        }
    }
}
