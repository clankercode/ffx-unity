#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Arena;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B304 (<c>tutorial-machines</c>): verifies Sphere Monitor (<c>s_monitor</c>, <c>sbin == 11</c>) and
    /// Triangle › Help (<c>now_help</c>, <c>sbin == 5</c>) menu, 2-column topic grid, diagram-only, illustrated
    /// side-by-side, callout-grid, and text article models, B85/B29 driver safety, <see cref="HelpDiagramCache"/>
    /// language paths and transparent-margin auto-crop, both looks, 0 B/frame idle render, and 20 open/close cycles.
    /// </summary>
    public sealed class TutorialMachinesTests
    {
        private sealed class FakeRichText : IArenaRichTextResolver
        {
            public string Raw(byte[] bytes) => bytes != null ? Encoding.UTF8.GetString(bytes) : "";
            public string Rich(byte[] bytes) => bytes != null ? "[RICH]" + Encoding.UTF8.GetString(bytes) : "";
        }

        private static ArenaItem MakeItem(
            ushort recIndex,
            short x,
            short y,
            string text,
            byte flags = 0,
            byte kind = ArenaItem.KindText,
            short baseX = -1,
            short baseY = -1,
            int digitValue = 0,
            short[]? nav = null)
        {
            var it = new ArenaItem
            {
                RecIndex = recIndex,
                Kind = kind,
                Flags = flags,
                X = x,
                Y = y,
                BaseX = baseX < 0 ? x : baseX,
                BaseY = baseY < 0 ? y : baseY,
                DigitValue = digitValue,
                Text = Encoding.UTF8.GetBytes(text),
            };
            for (int d = 0; d < 8; d++)
                it.Nav[d] = nav != null && d < nav.Length ? nav[d] : ArenaItem.NavNone;
            return it;
        }

        private static byte[] EncodeFxar(ArenaState s)
        {
            int total = ArenaState.HeaderBytes;
            for (int i = 0; i < s.Items.Count; i++)
                total += ArenaState.ItemPrefixBytes + s.Items[i].Text.Length;
            var buf = new byte[total];
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'A'; buf[3] = (byte)'R';
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), ArenaState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), s.Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), s.Update);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), s.Sbin);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(16, 4), s.Gil);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(20, 4), s.Page);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(24, 4), s.PageCount);
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(28, 2), s.TargetRec);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(30, 2), (ushort)s.Items.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(32, 4), s.CtrlState);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(36, 4), s.Mode);
            buf[40] = s.UnlockQuest;
            buf[41] = s.EventBits;

            int off = ArenaState.HeaderBytes;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(off, 2), it.RecIndex);
                buf[off + 2] = it.Kind;
                buf[off + 3] = it.Flags;
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 4, 2), it.X);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 6, 2), it.Y);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 8, 2), it.BaseX);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 10, 2), it.BaseY);
                buf[off + 12] = it.DigitMode;
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 14, 2), it.CaptureIndex);
                BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(off + 16, 4), it.DigitValue);
                BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 20, 2), it.MonsterId);
                for (int d = 0; d < 8; d++)
                    BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 22 + d * 2, 2), it.Nav[d]);
                BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(off + 38, 2), (ushort)it.Text.Length);
                it.Text.CopyTo(buf, off + ArenaState.ItemPrefixBytes);
                off += ArenaState.ItemPrefixBytes + it.Text.Length;
            }
            return buf;
        }

        private static ArenaState SampleBasicTermsGrid(short targetRec = 15)
        {
            var st = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 100,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 18,
                PageCount = 34,
                TargetRec = targetRec,
            };
            st.Items.Add(MakeItem(20, 60, 40, "Information on the CTB window."));
            st.Items.Add(MakeItem(25, 170, 355, "Select / Confirm / Exit"));
            // 7 left items (recs 15..21) and 5 right items (recs 23..27)
            string[] leftNames = { "Battle Mode", "CTB Window", "Damage Indicators", "Switch", "Overdrives", "Trigger Commands", "Elements" };
            string[] rightNames = { "Status Ailments", "The Info Window", "Change Weapon/Armor", "Defend", "Overkill" };
            for (int r = 0; r < leftNames.Length; r++)
            {
                ushort rec = (ushort)(15 + r);
                short up = (short)(r == 0 ? 15 + leftNames.Length - 1 : rec - 1);
                short dn = (short)(r == leftNames.Length - 1 ? 15 : rec + 1);
                short lr = r < rightNames.Length ? (short)(23 + r) : ArenaItem.NavNone;
                byte f = (byte)(ArenaItem.FlagFocusable | (rec == targetRec ? ArenaItem.FlagIsTarget : 0));
                st.Items.Add(MakeItem(rec, 101, (short)(94 + r * 37), leftNames[r], f,
                    nav: new short[] { up, dn, lr, lr, ArenaItem.NavOtherPage, -1, -1, ArenaItem.NavOtherPage }));
            }
            for (int r = 0; r < rightNames.Length; r++)
            {
                ushort rec = (ushort)(23 + r);
                short up = (short)(r == 0 ? 23 + rightNames.Length - 1 : rec - 1);
                short dn = (short)(r == rightNames.Length - 1 ? 23 : rec + 1);
                short lr = (short)(15 + r);
                byte f = (byte)(ArenaItem.FlagFocusable | (rec == targetRec ? ArenaItem.FlagIsTarget : 0));
                st.Items.Add(MakeItem(rec, 298, (short)(94 + r * 37), rightNames[r], f,
                    nav: new short[] { up, dn, lr, lr, ArenaItem.NavOtherPage, -1, -1, ArenaItem.NavOtherPage }));
            }
            return st;
        }

        [Test]
        public void SphereMonitorMainAndFiendListClassifyCleanlyAndPreserveBackVsExit()
        {
            var text = new FakeRichText();
            var model = new ArenaModel();

            // Page 13: Root Sphere Monitor menu (TargetCanExit -> IsExitBack == true, footer extracted cleanly)
            var root = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanExit,
                Update = 10,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 13,
                PageCount = 34,
                TargetRec = 13,
            };
            root.Items.Add(MakeItem(9, 60, 40, "Display tutorials."));
            root.Items.Add(MakeItem(5, 175, 355, "Arrows: Select  Enter: Confirm  X: Exit"));
            root.Items.Add(MakeItem(13, 111, 88, "Tutorials", ArenaItem.FlagFocusable | ArenaItem.FlagIsTarget | ArenaItem.FlagCanExit,
                nav: new short[] { 8, 10, -1, -1, ArenaItem.NavOtherPage, -1, -1, -1 }));
            root.Items.Add(MakeItem(10, 111, 136, "Fiend Info", ArenaItem.FlagFocusable | ArenaItem.FlagCanExit,
                nav: new short[] { 13, 12, -1, -1, ArenaItem.NavOtherPage, -1, -1, -1 }));
            root.Items.Add(MakeItem(12, 111, 184, "Basic Controls", ArenaItem.FlagFocusable | ArenaItem.FlagCanExit,
                nav: new short[] { 10, 8, -1, -1, ArenaItem.NavOtherPage, -1, -1, -1 }));
            root.Items.Add(MakeItem(8, 111, 232, "Basic Terms", ArenaItem.FlagFocusable | ArenaItem.FlagCanExit,
                nav: new short[] { 12, 13, -1, -1, ArenaItem.NavOtherPage, -1, -1, -1 }));

            model.Update(root, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.Generic));
            Assert.That(model.Title, Is.EqualTo("Display tutorials."));
            Assert.That(model.Subtitle, Is.EqualTo("Sphere Monitor"));
            Assert.That(model.FooterHint, Is.EqualTo("Arrows: Select  Enter: Confirm  X: Exit"));
            Assert.That(model.CanGoBack, Is.True);
            Assert.That(model.IsExitBack, Is.True);
            Assert.That(model.GenericRows.Count, Is.EqualTo(4), "footer hint must not leak into menu rows");
            Assert.That(model.GenericRows[0].Text, Is.EqualTo("Tutorials"));
            Assert.That(model.GenericRows[0].Selected, Is.True);
            Assert.That(model.GenericRows[3].Text, Is.EqualTo("Basic Terms"));

            // Page 4: Fiend Info submenu (TargetCanBack -> IsExitBack == false)
            var fiends = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 20,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 4,
                PageCount = 34,
                TargetRec = 13,
            };
            fiends.Items.Add(MakeItem(12, 60, 40, "Select fiend to fight against."));
            fiends.Items.Add(MakeItem(3, 175, 355, "Select / Confirm / Exit"));
            fiends.Items.Add(MakeItem(13, 111, 88, "Iron Giant", ArenaItem.FlagFocusable | ArenaItem.FlagIsTarget,
                nav: new short[] { 10, 8, -1, -1, -1, -1, -1, ArenaItem.NavOtherPage }));
            fiends.Items.Add(MakeItem(8, 111, 136, "Larva", ArenaItem.FlagFocusable,
                nav: new short[] { 13, 10, -1, -1, -1, -1, -1, ArenaItem.NavOtherPage }));
            fiends.Items.Add(MakeItem(10, 111, 184, "Chimera", ArenaItem.FlagFocusable,
                nav: new short[] { 8, 13, -1, -1, -1, -1, -1, ArenaItem.NavOtherPage }));

            model.Update(fiends, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.Generic));
            Assert.That(model.IsExitBack, Is.False);
            Assert.That(model.GenericRows.Count, Is.EqualTo(3));
            Assert.That(model.GenericRows[0].Text, Is.EqualTo("Iron Giant"));
        }

        [Test]
        public void BasicTermsTwoColumnGridClassifiesIntoAreaSelectAndDrivesWithB85()
        {
            var text = new FakeRichText();
            var st = SampleBasicTermsGrid(targetRec: 15);
            var model = new ArenaModel();
            model.Update(st, text);

            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.AreaSelect));
            Assert.That(model.Title, Is.EqualTo("Sphere Monitor"));
            Assert.That(model.Subtitle, Is.EqualTo("Information on the CTB window."));
            Assert.That(model.FooterHint, Is.EqualTo("Select / Confirm / Exit"));
            Assert.That(model.IsExitBack, Is.False);
            Assert.That(model.Areas.Count, Is.EqualTo(12));
            Assert.That(model.Areas[0].Name, Is.EqualTo("Battle Mode"));
            Assert.That(model.Areas[0].Column, Is.EqualTo(0));
            Assert.That(model.Areas[1].Name, Is.EqualTo("Status Ailments"));
            Assert.That(model.Areas[1].Column, Is.EqualTo(1));

            // B85: first click on right-column "The Info Window" (rec 24) walks via BFS without confirming
            var driver = new ArenaDriver();
            driver.ClickItem(24, allowConfirm: true, st, now: 1.0);
            int step1 = driver.NextScan(st, maskUp: true, blocked: false, playerActed: false, now: 1.0);
            Assert.That(step1, Is.EqualTo(ArenaDriver.ScanDown).Or.EqualTo(ArenaDriver.ScanLeft).Or.EqualTo(ArenaDriver.ScanRight));

            // Player input cancels immediately (B29)
            Assert.That(driver.NextScan(st, maskUp: true, blocked: false, playerActed: true, now: 1.1), Is.EqualTo(0));
            Assert.That(driver.Busy, Is.False);
        }

        [Test]
        public void DiagramOnlyAndIllustratedArticlesClassifySideBySideStackedAndCallouts()
        {
            var text = new FakeRichText();
            var model = new ArenaModel();

            // 1. Basic Controls (Normal Mode): DiagramOnly with pic help5 and Back (from offscreen Dummy target)
            var controls = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 30,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 19,
                PageCount = 34,
                TargetRec = 3,
            };
            controls.Items.Add(MakeItem(2, 60, 40, "Basic Controls (Normal Mode)"));
            controls.Items.Add(MakeItem(5, 8, 72, "", kind: ArenaItem.KindPicture, baseX: 512, baseY: 512, digitValue: 5));
            controls.Items.Add(MakeItem(6, 230, 355, "X: Exit"));

            model.Update(controls, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.HelpArticle));
            Assert.That(model.Title, Is.EqualTo("Basic Controls (Normal Mode)"));
            Assert.That(model.Subtitle, Is.EqualTo("Sphere Monitor"));
            Assert.That(model.IsExitBack, Is.False);
            Assert.That(model.Article.HasPicture, Is.True);
            Assert.That(model.Article.PictureId, Is.EqualTo(5));
            Assert.That(model.Article.DiagramOnly, Is.True);
            Assert.That(model.Article.SideBySide, Is.False);

            // 2. Battle Mode (Page 22): diagram + 4 callouts in 2x2 grid below
            var battle = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 40,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 22,
                PageCount = 34,
                TargetRec = 2,
            };
            battle.Items.Add(MakeItem(3, 60, 40, "Battle Mode"));
            battle.Items.Add(MakeItem(4, 140, 75, "", kind: ArenaItem.KindPicture, baseX: 256, baseY: 256, digitValue: 6));
            battle.Items.Add(MakeItem(5, 110, 267, "1: Help Window\nDisplays info."));
            battle.Items.Add(MakeItem(6, 110, 308, "2: Command Window\nDisplays commands."));
            battle.Items.Add(MakeItem(7, 288, 267, "3: CTB Window\nDisplays turns."));
            battle.Items.Add(MakeItem(8, 288, 308, "4: Status Window\nDisplays HP & MP."));
            battle.Items.Add(MakeItem(9, 230, 355, "X: Exit"));

            model.Update(battle, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.HelpArticle));
            Assert.That(model.Article.HasPicture, Is.True);
            Assert.That(model.Article.PictureId, Is.EqualTo(6));
            Assert.That(model.Article.Callouts.Count, Is.EqualTo(4));
            Assert.That(model.Article.Callouts[0], Does.StartWith("[RICH]1: Help Window"));
            Assert.That(model.Article.BodyBlocks, Is.Empty);

            // 3. CTB Window (Page 23): SideBySide diagram left + prose right
            var ctb = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 50,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 23,
                PageCount = 34,
                TargetRec = 2,
            };
            ctb.Items.Add(MakeItem(5, 60, 40, "The CTB Window"));
            ctb.Items.Add(MakeItem(3, 106, 98, "", kind: ArenaItem.KindPicture, baseX: 128, baseY: 256, digitValue: 7));
            ctb.Items.Add(MakeItem(4, 172, 96, "Shows turn order."));

            model.Update(ctb, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.HelpArticle));
            Assert.That(model.Article.SideBySide, Is.True);
            Assert.That(model.Article.BodyBlocks.Count, Is.EqualTo(1));
            Assert.That(model.Article.BodyBlocks[0], Is.EqualTo("[RICH]Shows turn order."));

            // 4. Overdrives (Page 25): Stacked diagram above prose
            var od = new ArenaState
            {
                Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                Update = 60,
                Sbin = ArenaState.SbinSphereMonitor,
                Page = 25,
                PageCount = 34,
                TargetRec = 3,
            };
            od.Items.Add(MakeItem(5, 60, 40, "Overdrives"));
            od.Items.Add(MakeItem(2, 190, 90, "", kind: ArenaItem.KindPicture, baseX: 256, baseY: 128, digitValue: 9));
            od.Items.Add(MakeItem(4, 120, 205, "Overdrive gauge charges in battle."));

            model.Update(od, text);
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.HelpArticle));
            Assert.That(model.Article.SideBySide, Is.False);
            Assert.That(model.Article.DiagramOnly, Is.False);
            Assert.That(model.Article.BodyBlocks.Count, Is.EqualTo(1));
        }

        [Test]
        public void HelpDiagramCacheMapsAllLanguagesAndAutoCropsTransparentMargins()
        {
            Assert.That(HelpDiagramCache.ArchivePath(0, 5), Is.EqualTo("ffx_data/gamedata/ps3data/help/helpgra/d3d11/help5.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(1, 5), Is.EqualTo("ffx_data/gamedata/ps3data/help_us/helpgra/d3d11/help5.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(2, 6), Is.EqualTo("ffx_data/gamedata/ps3data/help_fr/helpgra/d3d11/help6.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(3, 7), Is.EqualTo("ffx_data/gamedata/ps3data/help_es/helpgra/d3d11/help7.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(4, 8), Is.EqualTo("ffx_data/gamedata/ps3data/help_de/helpgra/d3d11/help8.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(5, 9), Is.EqualTo("ffx_data/gamedata/ps3data/help_it/helpgra/d3d11/help9.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(9, 10), Is.EqualTo("ffx_data/gamedata/ps3data/help_kr/helpgra/d3d11/help10.dds.phyre"));
            Assert.That(HelpDiagramCache.ArchivePath(10, 16), Is.EqualTo("ffx_data/gamedata/ps3data/help_ch/helpgra/d3d11/help16.dds.phyre"));

            // Synthetic 16x16 image with opaque 4x3 block at (6..9, 4..6)
            const int w = 16, h = 16;
            var rgba = new byte[w * h * 4];
            for (int y = 4; y <= 6; y++)
                for (int x = 6; x <= 9; x++)
                {
                    int idx = (y * w + x) * 4;
                    rgba[idx] = (byte)(x * 10);
                    rgba[idx + 1] = (byte)(y * 20);
                    rgba[idx + 2] = 0xaa;
                    rgba[idx + 3] = 255;
                }

            HelpDiagramCache.CropOpaqueBounds(rgba, w, h, out int cx, out int cy, out int cw, out int ch);
            // Padded by 2px: x in [4..11] => w=8, y in [2..8] => h=7
            Assert.That(cx, Is.EqualTo(4));
            Assert.That(cy, Is.EqualTo(2));
            Assert.That(cw, Is.EqualTo(8));
            Assert.That(ch, Is.EqualTo(7));

            byte[] flipped = HelpDiagramCache.CopyCroppedFlipped(rgba, w, h, cx, cy, cw, ch);
            Assert.That(flipped.Length, Is.EqualTo(cw * ch * 4));
            // Topmost opaque pixel in source is (6, 4) -> cropped coords (2, 2) -> flipped row = ch - 1 - 2 = 4
            int topIdx = (4 * cw + 2) * 4;
            Assert.That(flipped[topIdx], Is.EqualTo(60));
            Assert.That(flipped[topIdx + 1], Is.EqualTo(80));
            Assert.That(flipped[topIdx + 3], Is.EqualTo(255));
        }

        [Test]
        public void ArenaPageStagesTutorialConsoleScreensInBothLooksWithZeroIdleAllocAndNoLeaks()
        {
            bool savedClassic = LiveLook.Classic;
            var root = new VisualElement();
            var page = new ArenaPage(root, null);
            var text = new FakeRichText();
            try
            {
                int initialNodes = CountVisualElements(root);
                var gridWire = EncodeFxar(SampleBasicTermsGrid(targetRec: 15));

                var article = new ArenaState
                {
                    Flags = ArenaState.FlagOpen | ArenaState.FlagReady | ArenaState.FlagTargetCanBack,
                    Update = 200,
                    Sbin = ArenaState.SbinSphereMonitor,
                    Page = 32,
                    PageCount = 34,
                    TargetRec = 2,
                };
                article.Items.Add(MakeItem(4, 60, 40, "Elements"));
                article.Items.Add(MakeItem(3, 160, 90, "There are four elements: fire, ice, lightning, and water."));
                article.Items.Add(MakeItem(5, 230, 355, "X: Exit"));
                var articleWire = EncodeFxar(article);

                LiveLook.Set(false, "tutorial-machines test");
                page.Show(true);
                page.ApplyWire(gridWire, language: 1, textVersion: 1, text);
                Assert.That(page.ClassicClassActive, Is.False);
                Assert.That(page.AreaGridForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(page.BackButtonForTest.text, Is.EqualTo("Back"));

                LiveLook.Set(true, "tutorial-machines test classic");
                page.ApplyWire(articleWire, language: 1, textVersion: 1, text);
                Assert.That(page.ClassicClassActive, Is.True);
                Assert.That(page.ArticleScrollForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(page.TitleLabelForTest.text, Is.EqualTo("Elements"));
                Assert.That(page.HintLabelForTest.text, Is.EqualTo("X: Exit"));
                Assert.That(page.BackButtonForTest.text, Is.EqualTo("Back"));

                // Warm up idle path, then verify 50 idle frames allocate 0 bytes.
                BinaryPrimitives.WriteUInt32LittleEndian(articleWire.AsSpan(8, 4), 201u);
                page.ApplyWire(articleWire, language: 1, textVersion: 1, text);
                uint next = 202;
                Assert.That(Allocations.LeastBytes(() =>
                {
                    long mem0 = AllocCounter.TotalBytes();
                    for (int f = 0; f < 50; f++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(articleWire.AsSpan(8, 4), next++);
                        page.ApplyWire(articleWire, language: 1, textVersion: 1, text);
                    }
                    return AllocCounter.Since(mem0);
                }), Is.EqualTo(0L));

                // 20 open/close cycles across 2-column grid and article: 0 VisualElement growth.
                for (int i = 0; i < 20; i++)
                {
                    page.Show(true);
                    page.ApplyWire((i & 1) == 0 ? gridWire : articleWire, language: 1, textVersion: 1, text);
                    page.Show(false);
                }
                Assert.That(CountVisualElements(root), Is.EqualTo(initialNodes));
            }
            finally
            {
                page.Dispose();
                ArenaPage.LastSphereMonitorAt = -1000.0;
                LiveLook.Set(savedClassic, "tutorial-machines test restore");
            }
        }

        [Test]
        public void WireDecodeRoundTripsPictureItemsAndHelpPagerFlags()
        {
            var src = new ArenaState
            {
                Flags = (ushort)(ArenaState.FlagOpen | ArenaState.FlagReady
                    | ArenaState.FlagTargetCanBack | ArenaState.FlagTargetHasPrev | ArenaState.FlagTargetHasNext),
                Update = 77,
                Sbin = ArenaState.SbinHelp,
                Page = 29,
                PageCount = 155,
                TargetRec = 2,
            };
            src.Items.Add(MakeItem(1, 60, 40, "Auto-Abilities"));
            src.Items.Add(MakeItem(4, 140, 80, "", kind: ArenaItem.KindPicture, baseX: 256, baseY: 128, digitValue: 12));
            src.Items.Add(MakeItem(5, 110, 210, "Weapon and armor abilities."));
            src.Items.Add(MakeItem(6, 200, 355, "Left/Right: Page  X: Exit"));

            byte[] wire = EncodeFxar(src);
            var dst = new ArenaState();
            Assert.That(dst.Decode(wire), Is.True);
            Assert.That(dst.IsHelp, Is.True);
            Assert.That(dst.IsSphereMonitor, Is.False);
            Assert.That(dst.TargetCanBack, Is.True);
            Assert.That(dst.TargetCanExit, Is.False);
            Assert.That(dst.TargetHasPrev, Is.True);
            Assert.That(dst.TargetHasNext, Is.True);
            Assert.That(dst.Items.Count, Is.EqualTo(4));
            Assert.That(dst.Items[1].IsPicture, Is.True);
            Assert.That(dst.Items[1].PictureId, Is.EqualTo(12));
            Assert.That(dst.Items[1].PictureWidth, Is.EqualTo(256));
            Assert.That(dst.Items[1].PictureHeight, Is.EqualTo(128));

            var model = new ArenaModel();
            model.Update(dst, new FakeRichText());
            Assert.That(model.Kind, Is.EqualTo(ArenaScreenKind.HelpArticle));
            Assert.That(model.HasPrevPage, Is.True);
            Assert.That(model.HasNextPage, Is.True);
            Assert.That(model.CanGoBack, Is.True);
            Assert.That(model.IsExitBack, Is.False);
            Assert.That(model.Subtitle, Is.EqualTo("Help"));
            Assert.That(model.Article.PictureId, Is.EqualTo(12));
        }

        [Test]
        public void SkipTutorialAutoSkipSuppressedRightAfterSphereMonitor()
        {
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.SuppressAutoSkipAfterMonitor(100.5, 100.0), Is.True);
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.SuppressAutoSkipAfterMonitor(102.9, 100.0), Is.True);
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.SuppressAutoSkipAfterMonitor(103.1, 100.0), Is.False);
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.SuppressAutoSkipAfterMonitor(10.0, -1000.0), Is.False);
        }

        [Test]
        public void SkipTutorialSettingWinsOutsideTheMonitorGraceAndForcedWinsAlways()
        {
            // Review of lane B304: the grace only turns the setting off right after a Sphere Monitor frame.
            double none = ArenaPage.NoSphereMonitor;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(null, 500.0, none, true), Is.True,
                "a story tutorial with no Sphere Monitor before it is skipped when the setting says Skip");
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(null, 500.0, 499.0, true), Is.False,
                "a tutorial picked on a Sphere Monitor plays");
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(null, 500.0, 496.0, true), Is.True,
                "after the grace the setting decides again");
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(null, 500.0, 499.0, false), Is.False);
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(true, 500.0, 499.0, false), Is.True);
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.AutoSkipWanted(false, 500.0, none, true), Is.False);
        }

        [Test]
        public void SphereMonitorStampResetsOnRoomChangeLoadBattleAndTitle()
        {
            // Review of lane B304: the stamp must not carry a "play this tutorial" into another room or a load.
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(null), Is.True, "no game");
            var s = new Snapshot();
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.True, "title: no save loaded");
            s.Save.Valid = true;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.False, "field, same room");
            s.World.MapChange = true;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.True, "room change");
            s.World.MapChange = false;
            s.World.MapLoading = true;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.True, "map load (save load, F7 reload)");
            s.World.MapLoading = false;
            s.World.SceneLoading = true;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.True, "scene load");
            s.World.SceneLoading = false;
            s.World.Battle = true;
            Assert.That(FFXU.Runtime.UI.SkipTutorialButton.MonitorStampResets(s), Is.True, "battle");
        }

        [Test]
        public void ClosingThePageFreesDiagramTexturesAndTheCacheStaysUsable()
        {
            // Review of lane B304: diagrams were kept until FieldMenuView was disposed (game quit); a closed page
            // must hold no diagram texture.
            var root = new VisualElement();
            var page = new ArenaPage(root, null);
            var tex = new UnityEngine.Texture2D(4, 4);
            try
            {
                page.Show(true);
                page.DiagramsForTest.PutForTest(1, 6, tex);
                page.DiagramsForTest.PutForTest(1, 7, null);
                Assert.That(page.DiagramsForTest.CountForTest, Is.EqualTo(2));
                page.Show(false);
                Assert.That(page.DiagramsForTest.CountForTest, Is.EqualTo(0), "close empties the cache");
                Assert.That(tex == null, Is.True, "close destroys the texture (Unity null)");
                Assert.That(page.ArticleDiagramForTest.image, Is.Null);
                Assert.That(page.DiagramsForTest.HasPending, Is.False);
                // reopening still works: the cache is cleared, not disposed
                page.Show(true);
                var again = new UnityEngine.Texture2D(4, 4);
                page.DiagramsForTest.PutForTest(1, 6, again);
                Assert.That(page.DiagramsForTest.TryGetOrRequest(1, 6, out var got), Is.True);
                Assert.That(got, Is.SameAs(again));
            }
            finally
            {
                page.Dispose();
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static int CountVisualElements(VisualElement node)
        {
            int count = 1;
            int n = node.hierarchy.childCount;
            for (int i = 0; i < n; i++)
                count += CountVisualElements(node.hierarchy[i]);
            return count;
        }
    }
}
