// FFXU (lane B29, message-text).
using System;
using FFXU.Interop;
using FFXU.Runtime.UI.Text;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class MessageTextTests
    {
        private const double Update = 1.0 / 30;
        private const float Frame = 1f / 60;

        /// <summary>Plays updates of the game (state, openness) at 30 a second, drawn at 60 fps; the opacities drawn.</summary>
        private static float[] Play(WindowFade fade, params (int State, float Open)[] updates)
        {
            var drawn = new float[updates.Length * 2];
            for (int i = 0; i < updates.Length; i++)
            {
                fade.Update(updates[i].State, updates[i].Open, Update);
                for (int k = 0; k < 2; k++)
                {
                    fade.Advance(Frame);
                    drawn[i * 2 + k] = fade.Opacity;
                }
            }
            return drawn;
        }

        private static float LargestStep(float[] drawn, float from = 0)
        {
            float worst = 0, last = from;
            foreach (float o in drawn) { worst = Math.Max(worst, Math.Abs(o - last)); last = o; }
            return worst;
        }

        [Test]
        public void AWindowTheGameGrowsFadesInStepByStepWithIt()
        {
            // kind 0: 0x2aa/4096 a frame, six updates from nothing to the whole window
            var fade = new WindowFade();
            var updates = new (int, float)[8];
            for (int i = 0; i < 6; i++) updates[i] = (1, Math.Min(1f, (i + 1) * 0x2aa / 4096f));
            updates[6] = (2, 1); updates[7] = (2, 1);
            var drawn = Play(fade, updates);
            Assert.That(drawn[^1], Is.EqualTo(1).Within(1e-6));
            // every 60 fps frame moves, and none jumps: the old view went 0.65 then 1 (a third of the range at once)
            Assert.That(LargestStep(drawn), Is.LessThan(0.2f));
            for (int i = 1; i < 10; i++) Assert.That(drawn[i], Is.GreaterThan(drawn[i - 1]), $"frame {i} stood still");
        }

        [Test]
        public void AWindowTheGamePopsStillFadesIn()
        {
            // kinds 1 and 2: the whole window drawn from the first frame of its opening
            var fade = new WindowFade();
            var drawn = Play(fade, (1, 1), (2, 1), (2, 1), (2, 1), (2, 1), (2, 1));
            Assert.That(drawn[0], Is.GreaterThan(0).And.LessThan(0.5f));
            Assert.That(LargestStep(drawn), Is.LessThan(0.25f));
            Assert.That(drawn[^1], Is.EqualTo(1).Within(1e-6));
            // a fifth of a second at the latest (12 frames)
            Assert.That(drawn[11], Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void AClosingWindowFadesOutAndThenIsGone()
        {
            var fade = new WindowFade();
            Play(fade, (2, 1), (2, 1));
            Assert.That(fade.Opacity, Is.EqualTo(1));
            var updates = new (int, float)[8];
            for (int i = 0; i < 6; i++) updates[i] = (3, Math.Max(0f, 1 - (i + 1) * 0x2aa / 4096f));
            updates[6] = (0, -1); updates[7] = (0, -1);
            var drawn = Play(fade, updates);
            Assert.That(LargestStep(drawn, 1), Is.LessThan(0.2f));
            Assert.That(drawn[^1], Is.EqualTo(0));
            Assert.That(fade.Visible, Is.False);
        }

        [Test]
        public void WithoutTheGamesProgressItFadesInAFifthOfASecond()
        {
            var fade = new WindowFade();
            var drawn = Play(fade, (1, -1), (1, -1), (2, -1), (2, -1), (2, -1), (2, -1));
            Assert.That(LargestStep(drawn), Is.LessThan(0.25f));
            Assert.That(drawn[^1], Is.EqualTo(1));
            // gone from the game (the view stops seeing it): out in the same time
            drawn = Play(fade, (0, -1), (0, -1), (0, -1), (0, -1), (0, -1), (0, -1));
            Assert.That(LargestStep(drawn, 1), Is.LessThan(0.25f));
            Assert.That(drawn[^1], Is.EqualTo(0));
            Assert.That(fade.Visible, Is.False);
        }

        [Test]
        public void AWindowFirstSeenOpenShowsAtOnce()
        {
            var fade = new WindowFade();
            fade.Update(2, 1, Update);
            Assert.That(fade.Opacity, Is.EqualTo(1));
            Assert.That(fade.Visible, Is.True);
        }

        [Test]
        public void TheEaseIsSoftAtBothEnds()
        {
            Assert.That(WindowFade.Ease(0), Is.EqualTo(0));
            Assert.That(WindowFade.Ease(1), Is.EqualTo(1));
            Assert.That(WindowFade.Ease(0.5f), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(WindowFade.Ease(0.05f), Is.LessThan(0.05f));
            Assert.That(WindowFade.Ease(0.95f), Is.GreaterThan(0.95f));
            Assert.That(WindowFade.Ease(float.NaN), Is.EqualTo(0).Or.NaN);
        }

        [Test]
        public void TheWindowsAnswerIsReadAsTheHeaderSays()
        {
            var bytes = new byte[MessageWindows.Length];
            BitConverter.GetBytes(77u).CopyTo(bytes, 0);
            BitConverter.GetBytes(0x0102_0304u).CopyTo(bytes, 4);
            bytes[8] = 1;
            int w = 12 + 3 * MessageWindows.WindowStride;
            bytes[w] = 1; bytes[w + 1] = 1;
            BitConverter.GetBytes((short)2).CopyTo(bytes, w + 2);
            BitConverter.GetBytes((ushort)3).CopyTo(bytes, w + 4);
            BitConverter.GetBytes((ushort)4).CopyTo(bytes, w + 6);
            BitConverter.GetBytes(0.25f).CopyTo(bytes, w + 8);
            BitConverter.GetBytes((short)256).CopyTo(bytes, w + 12);
            BitConverter.GetBytes((short)448).CopyTo(bytes, w + 14);
            BitConverter.GetBytes(80f).CopyTo(bytes, w + 16);
            BitConverter.GetBytes(340f).CopyTo(bytes, w + 20);
            BitConverter.GetBytes(432f).CopyTo(bytes, w + 24);
            BitConverter.GetBytes(396f).CopyTo(bytes, w + 28);
            var windows = new MessageWindows();
            Assert.That(windows.Parse(bytes), Is.True);
            Assert.That(windows.Update, Is.EqualTo(77));
            Assert.That(windows.AlBhedLetters, Is.EqualTo(0x0102_0304u));
            Assert.That(windows.AlBhedForced, Is.True);
            var f = windows.Frames[3];
            Assert.That((f.Known, f.AlBhed, f.Kind, f.State, f.Anchor, f.Openness), Is.EqualTo((true, true, (short)2, (ushort)3, (ushort)4, 0.25f)));
            Assert.That((f.PosX, f.PosY), Is.EqualTo(((short)256, (short)448)));
            Assert.That((f.RectX0, f.RectY0, f.RectX1, f.RectY1), Is.EqualTo((80f, 340f, 432f, 396f)));
            Assert.That(f.HasRect, Is.True);
            Assert.That(windows.Frames[2].Known, Is.False);
            Assert.That(windows.Frames[2].HasRect, Is.False);
            Assert.That(windows.Parse(new byte[10]), Is.False);
        }

        [Test]
        public void BattleWindowFramePlacementHonoursTheGamesRectAndAnchor()
        {
            var view = new UnityEngine.Vector2(1280, 720);
            var size = new UnityEngine.Vector2(360, 100);
            // TODrawAMES_EVJIMAKU: bottom-centred subtitle (anchor 4, rect centred at x=256, near bottom of 512x416)
            var sub = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 96, 352, 416, 396, 4);
            Assert.That(sub.x, Is.EqualTo(640 - 180).Within(0.5f), "horizontally centred");
            Assert.That(sub.y, Is.GreaterThan(550f), "near the bottom, not top-left");
            Assert.That(sub.y + size.y, Is.LessThanOrEqualTo(view.y - 8 + 0.01f), "clamped inside bottom margin");

            // TODrawAMES_CENTERMES: centred on screen (anchor 4, rect centred at 256, 208)
            var mid = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 128, 178, 384, 238, 4);
            Assert.That(mid.x, Is.EqualTo(640 - 180).Within(0.5f));
            Assert.That(mid.y, Is.EqualTo(360 - 50).Within(0.5f));

            // TODrawAMES with explicit anchors 0..3: TL, BL, TR, BR
            var tl = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 64, 52, 256, 156, 0);
            Assert.That(tl.x, Is.EqualTo(64f / 512f * 1280f).Within(0.5f));
            Assert.That(tl.y, Is.EqualTo(52f / 416f * 720f).Within(0.5f));

            var bl = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 64, 156, 256, 260, 1);
            Assert.That(bl.x, Is.EqualTo(64f / 512f * 1280f).Within(0.5f));
            Assert.That(bl.y + size.y, Is.EqualTo(260f / 416f * 720f).Within(0.5f));

            var tr = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 256, 52, 448, 156, 2);
            Assert.That(tr.x + size.x, Is.EqualTo(448f / 512f * 1280f).Within(0.5f));
            Assert.That(tr.y, Is.EqualTo(52f / 416f * 720f).Within(0.5f));

            var br = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 256, 156, 448, 260, 3);
            Assert.That(br.x + size.x, Is.EqualTo(448f / 512f * 1280f).Within(0.5f));
            Assert.That(br.y + size.y, Is.EqualTo(260f / 416f * 720f).Within(0.5f));

            // Clamping: an edge rect never leaves the viewport (8 px margin)
            var clamped = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 0, 0, 20, 20, 4);
            Assert.That(clamped.x, Is.EqualTo(8f));
            Assert.That(clamped.y, Is.EqualTo(8f));
        }

        [Test]
        public void OnlyBattleWindowsWithTheGamesRectThisUpdateArePlacedByIt()
        {
            var rect = new MessageWindowFrame { Known = true, RectX0 = 96, RectY0 = 352, RectX1 = 416, RectY1 = 396, Anchor = 4 };
            // A window not in use this update: its old rect is still in the bytes, but Known is false.
            var stale = rect; stale.Known = false;
            // In use, with no rect laid out yet (zeros) or a broken one.
            var unset = new MessageWindowFrame { Known = true };
            var nan = rect; nan.RectX1 = float.NaN;
            var flat = rect; flat.RectY1 = flat.RectY0;
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, rect, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Rect));
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, stale, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point), "stale rect");
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, unset, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point), "unset rect");
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, nan, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point));
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, flat, 1), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point));
            // A closing window that lost its frame keeps its place; one that never had a frame goes to its point.
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(true, stale, 3), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Keep));
            // Field, title and chest windows (and --old-message-place) never use the rect, even when the game has one.
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(false, rect, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point), "field");
            Assert.That(FFXU.Runtime.UI.MessageView.FramePlacement(false, stale, 3), Is.EqualTo(FFXU.Runtime.UI.MessageView.FramePlace.Point));
        }

        [TestCase(1024, 768)]
        [TestCase(1280, 720)]
        [TestCase(2560, 1080)]
        public void BattleWindowRectScalesFromThe512By416ScreenAtEveryAspect(int width, int height)
        {
            var view = new UnityEngine.Vector2(width, height);
            var size = new UnityEngine.Vector2(width * 0.3f, height * 0.1f);
            // The tutorial's bottom subtitle: centred on x 256, its bottom edge at 396 of 416
            var at = FFXU.Runtime.UI.MessageView.AnchorFrame(view, size, 96, 352, 416, 396, 4);
            Assert.That(at.x + size.x * 0.5f, Is.EqualTo(width * 0.5f).Within(0.5f), "centred");
            Assert.That(at.y + size.y * 0.5f, Is.EqualTo(374f / 416f * height).Within(0.5f), "rect centre, 416 lines");
            // The same rect read as 448 lines would sit 7% higher: the 416 scale is the one that keeps it at the bottom
            Assert.That(at.y + size.y * 0.5f, Is.GreaterThan(374f / 448f * height + 0.05f * height));
        }

        [Test]
        public void BottomBattleSubtitleClearsPartyPanelAt16By9AndStaysCentredWhenRoomAllows()
        {
            // 16:9 panel coordinates (used by both 1280x720 at 1x and 1920x1080 at 1.5x): party panel sits at right edge.
            var view16x9 = new UnityEngine.Vector2(1280, 720);
            var party16x9 = new UnityEngine.Rect(760, 592, 496, 104);
            var subSize = new UnityEngine.Vector2(293, 126);
            var raw = FFXU.Runtime.UI.MessageView.AnchorFrame(view16x9, subSize, 136, 338, 376, 396, 4);
            Assert.That(raw.x + subSize.x, Is.GreaterThan(party16x9.xMin), "raw centred subtitle overlaps the party panel");

            var cleared = FFXU.Runtime.UI.MessageView.ClearObstacle(view16x9, subSize, raw, party16x9, out float maxW);
            Assert.That(cleared.x + subSize.x, Is.EqualTo(party16x9.xMin - FFXU.Runtime.UI.MessageView.PartyClearanceGap).Within(0.5f),
                "right edge is inset cleanly before the party panel");
            Assert.That(cleared.x, Is.GreaterThanOrEqualTo(FFXU.Runtime.UI.MessageView.EdgeMargin));
            Assert.That(cleared.y, Is.EqualTo(raw.y), "vertical placement stays the game's");
            Assert.That(maxW, Is.EqualTo(party16x9.xMin - FFXU.Runtime.UI.MessageView.PartyClearanceGap - FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.5f),
                "reports available wrap width left of the party panel");

            // A wide subtitle that exceeds the space left of the party panel gets clamped to EdgeMargin and wrapped to maxW.
            var wideSize = new UnityEngine.Vector2(820, 100);
            var wideRaw = FFXU.Runtime.UI.MessageView.AnchorFrame(view16x9, wideSize, 96, 352, 416, 396, 4);
            var wideCleared = FFXU.Runtime.UI.MessageView.ClearObstacle(view16x9, wideSize, wideRaw, party16x9, out float wideMax);
            Assert.That(wideCleared.x, Is.EqualTo(FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.5f));
            Assert.That(wideCleared.x + wideMax, Is.EqualTo(party16x9.xMin - FFXU.Runtime.UI.MessageView.PartyClearanceGap).Within(0.5f));

            // 21:9 (2560x1080 -> panel 1707x720): plenty of room between the centred subtitle and the party panel.
            var view21x9 = new UnityEngine.Vector2(1707, 720);
            var party21x9 = new UnityEngine.Rect(1707 - 24 - 496, 592, 496, 104);
            var rawWide = FFXU.Runtime.UI.MessageView.AnchorFrame(view21x9, subSize, 136, 338, 376, 396, 4);
            var kept = FFXU.Runtime.UI.MessageView.ClearObstacle(view21x9, subSize, rawWide, party21x9, out _);
            Assert.That(kept, Is.EqualTo(rawWide), "stays centred at the game's place when there is room");

            // Mid-screen tutorial box above the party panel: untouched, no width cap.
            var midSize = new UnityEngine.Vector2(560, 140);
            var midRaw = FFXU.Runtime.UI.MessageView.AnchorFrame(view16x9, midSize, 96, 140, 416, 220, 4);
            Assert.That(midRaw.y + midSize.y, Is.LessThan(party16x9.yMin));
            var midKept = FFXU.Runtime.UI.MessageView.ClearObstacle(view16x9, midSize, midRaw, party16x9, out float midMax);
            Assert.That(midKept, Is.EqualTo(midRaw), "windows above the party panel never move");
            Assert.That(float.IsPositiveInfinity(midMax), Is.True);

            // Hidden party panel (empty rect): untouched.
            var hiddenKept = FFXU.Runtime.UI.MessageView.ClearObstacle(view16x9, subSize, raw, default, out float hiddenMax);
            Assert.That(hiddenKept, Is.EqualTo(raw));
            Assert.That(float.IsPositiveInfinity(hiddenMax), Is.True);
        }

        [Test]
        public void KnownAlBhedLettersArePinkAndEveryColourCodeTakesTheGamesColour()
        {
            // Lane B376: each is the game's tint for the colour code's face nibble (FFX.exe's table), pink included.
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:97}A", 0, -1).Body, Is.EqualTo("<color=#ff8be0>A</color>"));
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:46}A", 0, -1).Body, Is.EqualTo("<color=#333333>A</color>"));
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:48}A", 0, -1).Body, Is.EqualTo("<color=#39ecf7>A</color>"));
            // The game's own primer line: the letter in colour 6, back to colour 0 after it.
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("Found {0a:97}X{0a:41}!", 0, -1).Body, Is.EqualTo("Found <color=#ff8be0>X</color>!"));
        }

        [Test]
        public void TheDigitMarkClosesAtALineEndAndDropsColourInside()
        {
            // An end mark lost past a line break must not leave the mark open on the next line.
            var body = FFXU.Runtime.UI.MessageView.Layout("{0a:43}12{10:5e}3\n45", 0, -1).Body;
            Assert.That(body, Does.Contain("3</u></b></color></mark>\n<color=#ffd800>45"));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean("{10:5e}9{10:5f}"), Is.EqualTo("9"));
        }

        [Test]
        public void AlBhedKnownLettersRenderInPinkAndUntranslatedInDefaultColour()
        {
            // {0a:97} sets pen+0x1b = 0x56 (known Al Bhed -> pink #ff8be0); {0a:a1} sets 0x60 (default white)
            var mixed = FFXU.Runtime.UI.MessageView.Layout("{0a:97}H{0a:a1}i {0a:97}Tidus", 0, -1).Body;
            Assert.That(mixed, Is.EqualTo("<color=#ff8be0>H</color>i <color=#ff8be0>Tidus</color>"));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean("{0a:97}H{0a:a1}i {0a:97}Tidus"), Is.EqualTo("Hi Tidus"));
            // All untranslated: no colour tag
            var plain = FFXU.Runtime.UI.MessageView.Layout("Fayth", 0, -1).Body;
            Assert.That(plain, Is.EqualTo("Fayth"));
        }

        [Test]
        public void NumberEntryMarksTheSelectedDigitWithoutAlteringPlainText()
        {
            const string atThree = "Lend 000{10:5e}1{10:5f}500 gil to O'aka.";
            const string atFour = "Lend 0001{10:5e}5{10:5f}00 gil to O'aka.";
            var richThree = FFXU.Runtime.UI.MessageView.Layout(atThree, 0, -1).Body;
            var richFour = FFXU.Runtime.UI.MessageView.Layout(atFour, 0, -1).Body;
            Assert.That(richThree, Does.Contain("000<mark=#2bb6c966"));
            Assert.That(richThree, Does.Contain(">1</u></b></color></mark>500"));
            Assert.That(richFour, Does.Contain("0001<mark=#2bb6c966"));
            Assert.That(richFour, Does.Contain(">5</u></b></color></mark>00"));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(atThree), Is.EqualTo("Lend 0001500 gil to O'aka."));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(atFour), Is.EqualTo("Lend 0001500 gil to O'aka."));
        }

        [Test]
        public void OnlyTheSaveMachinesScreenStatesKeepTheSaveListUp()
        {
            // ffx-rust m5a_savedata.rs: handlers for 1..6 (save), 0xb..0x11 (load), 0x15..0x1b (the Al Bhed
            // compilation sphere's merge); 0 and 0xa are idle, and the merge ends in 0x14 (save_done), which has none
            foreach (uint state in new uint[] { 1, 2, 3, 4, 5, 6, 0xb, 0xc, 0xd, 0xe, 0xf, 0x10, 0x11, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b })
                Assert.That(FFXU.Runtime.UI.SaveLoadView.MachineShowsScreen(state), Is.True, $"state 0x{state:x}");
            foreach (uint state in new uint[] { 0, 7, 8, 9, 0xa, 0x12, 0x13, 0x14, 0x1c, 0xffffffff })
                Assert.That(FFXU.Runtime.UI.SaveLoadView.MachineShowsScreen(state), Is.False, $"state 0x{state:x}");
        }

        [Test]
        public void AListSendsNoTapOnceTheGamesMenuIsClosed()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "slots", false);
            bool open = true;
            list.GameMenuOpen = () => open;
            list.Present(new[] { "Save 1", "Save 2", "Save 3" }, 0, 0);
            list.Select(2, false);
            Assert.That(list.Pending, Is.EqualTo(2), "the game's menu is up: a hover walks its cursor");
            // the game closes its menu while the list is still drawn (the compilation sphere's save list, 2026-12-04)
            open = false;
            list.Present(new[] { "Save 1", "Save 2", "Save 3" }, 0, 0);
            list.Select(1, false);
            Assert.That(list.Drives, Is.False);
            Assert.That(list.Pending, Is.EqualTo(2), "the new hover planned nothing");
            // the pump drops what was planned and sends nothing (no host is needed: it returns before any tap)
            list.Pump(null, UnityEngine.Time.realtimeSinceStartupAsDouble, false);
            Assert.That(list.Pending, Is.EqualTo(-1));
            list.Select(0, true);
            Assert.That(list.Pending, Is.EqualTo(-1), "a click plans nothing either");
        }

        [Test]
        public void AFieldWindowSitsAtItsScriptAnchorCorner()
        {
            // lane B154: TOSetMessageWindowPosition's anchors on the 512x416 screen: 0 top-left, 1 bottom-left,
            // 2 top-right, 3 bottom-right (the blitzball holder tags sit left of the stat strips at (390, 85) anchor 3)
            var view = new UnityEngine.Vector2(1024, 832);
            var size = new UnityEngine.Vector2(120, 40);
            var tl = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 35, 30, 0);
            Assert.That(tl.x, Is.EqualTo(70).Within(0.01f)); Assert.That(tl.y, Is.EqualTo(60).Within(0.01f));
            var bl = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 35, 300, 1);
            Assert.That(bl.x, Is.EqualTo(70).Within(0.01f)); Assert.That(bl.y, Is.EqualTo(560).Within(0.01f));
            var tr = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 390, 85, 2);
            Assert.That(tr.x, Is.EqualTo(660).Within(0.01f)); Assert.That(tr.y, Is.EqualTo(170).Within(0.01f));
            var br = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 390, 85, 3);
            Assert.That(br.x, Is.EqualTo(660).Within(0.01f)); Assert.That(br.y, Is.EqualTo(130).Within(0.01f));
            // the box stays on screen
            var off = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 10, 5, 3);
            Assert.That(off.x, Is.EqualTo(FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.01f));
            Assert.That(off.y, Is.EqualTo(FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.01f));
            var far = FFXU.Runtime.UI.MessageView.AnchorCorner(view, size, 512, 416, 0);
            Assert.That(far.x + size.x, Is.EqualTo(view.x - FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.01f));
            Assert.That(far.y + size.y, Is.EqualTo(view.y - FFXU.Runtime.UI.MessageView.EdgeMargin).Within(0.01f));
            // centred (4) and unknown anchors keep the dialogue placement
            Assert.That(FFXU.Runtime.UI.MessageView.IsCornerAnchor(4), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.IsCornerAnchor(-1), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.IsCornerAnchor(3), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzAnchor(4), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzAnchor(5), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzAnchor(-1), Is.False);
        }

        [TestCase(1280, 960)]  // 4:3 panel (1024x768 / 960x720 Expand)
        [TestCase(1280, 720)]  // 16:9 panel (720p / 1080p / 1440p)
        [TestCase(1707, 720)]  // 21:9 panel (2560x1080 / 3440x1440)
        public void BlitzEncounterLogAtAnchor4ClearsFiveOptionBreakthroughMenuAtEveryAspect(int width, int height)
        {
            var view = new UnityEngine.Vector2(width, height);
            // w0 Breakthrough with 5 options (~280 px tall) at (35, 30) anchor 0
            var choiceSize = new UnityEngine.Vector2(280, 280);
            var choiceAt = FFXU.Runtime.UI.MessageView.AnchorPoint(view, choiceSize, 35, 30, 0);
            // w6 Encounter log (5 lines, ~180 px tall) at (38, 343) anchor 4
            var logSize = new UnityEngine.Vector2(320, 180);
            var logAt = FFXU.Runtime.UI.MessageView.AnchorPoint(view, logSize, 38, 343, 4);
            Assert.That(choiceAt.y + choiceSize.y, Is.LessThan(logAt.y - 40f),
                $"choice bottom ({choiceAt.y + choiceSize.y:F1}) must sit cleanly above encounter log top ({logAt.y:F1})");
            Assert.That(logAt.y + logSize.y, Is.LessThanOrEqualTo(view.y - FFXU.Runtime.UI.MessageView.EdgeMargin + 0.01f),
                "encounter log stays inside bottom edge");
            // Blitz dialogue at (256, 448) anchor 4 stays centred, at the bottom of the 16:9 frame and on screen; unknown
            // anchor falls back to Anchor
            var dlg = FFXU.Runtime.UI.MessageView.AnchorPoint(view, new UnityEngine.Vector2(420, 110), 256, 448, 4);
            var frame = FFXU.Runtime.UI.MessageView.DesignFrame(view);
            Assert.That(dlg.x + 210f, Is.EqualTo(view.x * 0.5f).Within(0.5f));
            Assert.That(dlg.y + 110f, Is.LessThanOrEqualTo(view.y - FFXU.Runtime.UI.MessageView.EdgeMargin + 0.5f));
            Assert.That(dlg.y + 110f, Is.GreaterThan(frame.yMax - 60f), "the dialogue sits at the frame's bottom");
            Assert.That(FFXU.Runtime.UI.MessageView.AnchorPoint(view, choiceSize, 256, 448, 99),
                Is.EqualTo(FFXU.Runtime.UI.MessageView.Anchor(view, choiceSize, 256, 448)));
        }

        [TestCase(1280, 960)]  // 4:3: the 2D layer is letterboxed, 120 px above and below
        [TestCase(1280, 720)]  // 16:9: the frame is the view
        [TestCase(1707, 720)]  // 21:9: the 2D layer is pillarboxed, ~213 px each side
        public void BlitzNameTagsFollowTheStatStripsInTheSixteenByNineFrame(int width, int height)
        {
            // lane B154: the holder tags sit left of the game's stat strips at (390, 85) anchor 3; the strips are drawn in
            // the centred 16:9 frame (Ui2dOverlay), so the tag's corner is that frame's point, at every aspect
            var view = new UnityEngine.Vector2(width, height);
            var frame = FFXU.Runtime.UI.MessageView.DesignFrame(view);
            Assert.That(frame.width / frame.height, Is.EqualTo(16f / 9f).Within(0.01f));
            Assert.That(frame.center.x, Is.EqualTo(width * 0.5f).Within(0.01f));
            Assert.That(frame.center.y, Is.EqualTo(height * 0.5f).Within(0.01f));
            var size = new UnityEngine.Vector2(120, 40);
            var tag = FFXU.Runtime.UI.MessageView.AnchorPoint(view, size, 390, 85, 3);
            Assert.That(tag.x + size.x, Is.EqualTo(frame.x + 390f * frame.width / 512f).Within(0.01f));
            Assert.That(tag.y + size.y, Is.EqualTo(frame.y + 85f * frame.height / 416f).Within(0.01f));
        }

        [Test]
        public void ABlankWindowIsOnlySpacesAndBlitzEventsAreNamed()
        {
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlank(null), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlank("\u3000\u3000\n\u3000 \n"), Is.True, "the encounter log opens with full-width spaces");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlank(""), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlank("\u3000Tidus"), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzEvent("bltz0000"), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzEvent("bltz0201"), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzEvent("lchb1300"), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBlitzEvent(null), Is.False);
            // Blitzball holder/opponent name tags (kind 1/2 pop window, no options) draw bare, without a box (lane B154:
            // one mechanism, the game's window kind, in every room; MessageViewBareTests covers the other rooms)
            var pop = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, State = 2, Openness = 1 };
            var plate = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 0, State = 2, Openness = 1 };
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, pop, 0), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, plate, 2), Is.False, "choice menu keeps its box");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, plate, 0), Is.False, "kind 0 plate keeps its box");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, pop, 2), Is.False, "options keep a box");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(true, pop, 0), Is.True, "lane B184: battle subtitles are bare too");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(true, plate, 0), Is.False, "battle kind 0 boxes keep theirs");
        }

        [Test]
        public void AConfirmedChoiceTakesNoSecondPickUntilTheGameOpensItAgain()
        {
            var pick = new FFXU.Runtime.UI.MessageView.OnePick();
            int confirms = 0;
            pick.Track(2, "Pass\nShoot", 100, confirms);
            Assert.That(pick.Armed(confirms), Is.True, "a new opening takes a pick");
            confirms++; // the click's confirm tap went out
            pick.Track(2, "Pass\nShoot", 101, confirms);
            Assert.That(pick.Armed(confirms), Is.False, "no second pick into the same opening");
            // the game swaps the text in place (the next menu in the same window): a new opening
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", 104, confirms);
            Assert.That(pick.Armed(confirms), Is.True);
            confirms++;
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", 105, confirms);
            Assert.That(pick.Armed(confirms), Is.False);
            // the window closes and opens again with the same text: a new opening
            pick.Track(3, "Tidus\nWakka\nLetty\nJassu", 110, confirms);
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", 120, confirms);
            Assert.That(pick.Armed(confirms), Is.True);
            // a confirm the game dropped: the same opening stays up, and the list re-arms after LatchUpdates
            confirms++;
            uint at = 200;
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", at, confirms);
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", at + FFXU.Runtime.UI.MessageView.OnePick.LatchUpdates, confirms);
            Assert.That(pick.Armed(confirms), Is.False, "still latched within the grace");
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", at + FFXU.Runtime.UI.MessageView.OnePick.LatchUpdates + 1, confirms);
            Assert.That(pick.Armed(confirms), Is.True, "re-armed once the game plainly didn't take it");
            // closing straight to gone (state 0 / Reset) clears the latch so a later opening with the same text is armed at once
            confirms++;
            Assert.That(pick.Armed(confirms), Is.False, "second click after confirm is blocked immediately");
            int openingBeforeReset = pick.Opening;
            pick.Reset(confirms);
            Assert.That(pick.Opening, Is.GreaterThan(openingBeforeReset), "reset advances the opening scope");
            pick.Track(2, "Tidus\nWakka\nLetty\nJassu", at + 50, confirms);
            Assert.That(pick.Armed(confirms), Is.True, "same text reopened after disappearance is armed immediately");
        }

        [Test]
        public void AnInPlaceMenuSwapClearsAnyPendingRowIntentAndOpeningStateBlocksClicks()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "blitz", false);
            var pick = new FFXU.Runtime.UI.MessageView.OnePick();
            int state = 1;
            int confirms = 0;
            list.GameMenuOpen = () => state == 2 && pick.Armed(confirms);
            list.HoverSelects = false;
            // click while the window is still opening (state 1) must be ignored
            pick.Track(state, "Pass\nShoot", 10, confirms);
            list.Present(new[] { "Pass", "Shoot" }, 0, pick.Opening);
            list.Select(1, true);
            Assert.That(list.Pending, Is.EqualTo(-1), "opening window rejects clicks");
            // once open (state 2), clicking row 1 plans the walk
            state = 2;
            pick.Track(state, "Pass\nShoot", 12, confirms);
            list.Present(new[] { "Pass", "Shoot" }, 0, pick.Opening);
            list.Select(1, true);
            Assert.That(list.Pending, Is.EqualTo(1));
            // game swaps the window in place with new rows (same window id, still state 2): stale intent must be dropped
            int prevOpening = pick.Opening;
            pick.Track(state, "Tidus\nLetty\nJassu\nBotta", 14, confirms);
            Assert.That(pick.Opening, Is.Not.EqualTo(prevOpening));
            list.Present(new[] { "Tidus", "Letty", "Jassu", "Botta" }, 0, pick.Opening);
            Assert.That(list.Pending, Is.EqualTo(-1), "stale row intent from previous menu is cleared");
            // non-blitz list keeps HoverSelects on by default
            var normal = new FFXU.Runtime.UI.MenuList(root, "normal", false);
            Assert.That(normal.HoverSelects, Is.True);
        }

        [Test]
        public void BlitzSelfTestOnlyWarpsWithExplicitFlagAndStallsAfterTwentySeconds()
        {
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseWarp(null, out int m, out int e), Is.False);
            Assert.That(m, Is.EqualTo(-1));
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseWarp("", out m, out e), Is.False);
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseWarp("bad", out m, out e), Is.False);
            Assert.That(m, Is.EqualTo(-1), "malformed warp argument must never warp to map 0");
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseWarp("-1,0", out m, out e), Is.False);
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseWarp("62,0", out m, out e), Is.True);
            Assert.That((m, e), Is.EqualTo((62, 0)));
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.HasStalled(100.0, 80.0), Is.False);
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.HasStalled(100.1, 80.0), Is.True);
            // Tutorial on map 355 (bl/bltz0005) must not count as entering the match room (62)
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.IsInMatchRoom(355, "bl/bltz0005"), Is.False);
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.IsInMatchRoom(62, "bl/bltz0000"), Is.True);
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.IsInMatchRoom(62, "lc/lchb1300"), Is.False);
        }

        [Test]
        public void AListThatDoesNotHoverSelectStillTakesAClick()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "blitz", false);
            list.GameMenuOpen = () => true;
            list.HoverSelects = false;
            list.Present(new[] { "Pass", "Shoot" }, 0, 0);
            list.Select(1, true);
            Assert.That(list.Pending, Is.EqualTo(1), "a click walks the game's cursor and confirms");
        }

        [Test]
        public void AListWithoutAGameMenuStillDrivesLocally()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "local", false);
            int picked = -1;
            list.Present(new[] { "A", "B" }, 0, 0, null, (row, click) => { if (click) picked = row; });
            Assert.That(list.Drives, Is.True);
            list.Select(1, true);
            Assert.That(picked, Is.EqualTo(1));
        }

        [Test]
        public void TheEscMenusStillIsBehindTheGamesWindowsAndTheDimOverThem()
        {
            // the root as Ui builds it: a game window, then the menu's layer (its dim)
            var root = new UnityEngine.UIElements.VisualElement();
            var window = new UnityEngine.UIElements.VisualElement { name = "message-1" };
            root.Add(window);
            var layer = new UnityEngine.UIElements.VisualElement { name = "pause-layer" };
            root.Add(layer);
            var backdrop = new FFXU.Runtime.UI.PcMenuBackdrop(layer);
            try
            {
                Assert.That(root.IndexOf(backdrop.Still), Is.EqualTo(0), "the still is behind every game window");
                Assert.That(root.IndexOf(window), Is.LessThan(root.IndexOf(layer)), "the dim is over the windows");
                Assert.That(backdrop.Still.parent, Is.Not.SameAs(layer), "the still no longer covers the windows");
                // a screen put at the back later (the map's) goes in front of the still when the menu opens
                var map = new UnityEngine.UIElements.VisualElement { name = "map" };
                root.Insert(0, map);
                backdrop.Start();
                Assert.That(root.IndexOf(backdrop.Still), Is.EqualTo(0));
                backdrop.Stop();
            }
            finally { backdrop.Dispose(); }
            Assert.That(backdrop.Still.parent, Is.Null);
        }

        [Test]
        public void TheWorldUnderTheMenuIsAsBrightAsBeforeAndTheWindowsDimWithIt()
        {
            // what the dim lets through of what is under it: the world through the glass (its tint lifted), a game
            // window (nothing lifted). The world's share stays what it was under the old 0.2 dim.
            float eased = 1;
            float overlay = FFXU.Runtime.UI.PcMenuBackdrop.GlassOverlay(eased);
            float lift = FFXU.Runtime.UI.PcMenuBackdrop.GlassLift(eased);
            Assert.That(overlay, Is.EqualTo(FFXU.Runtime.UI.PcMenuBackdrop.GlassDim));
            Assert.That(lift * (1 - overlay), Is.EqualTo(1 - 0.2f).Within(1e-5), "the world through the glass");
            Assert.That(1 - overlay, Is.LessThan(0.5f), "a game window dims by more than half, as the world does");
            // at the start of the glass's fade: the plain dim, nothing lifted
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.GlassOverlay(0), Is.EqualTo(FFXU.Runtime.UI.PcMenuBackdrop.PlainDim));
            Assert.That(FFXU.Runtime.UI.PcMenuBackdrop.GlassLift(0), Is.EqualTo(1).Within(1e-6));
            // the still under the plain dim: as dark as it was with nothing over it (linear light, the dim's colour aside)
            var old = new UnityEngine.Color(0.48f, 0.56f, 0.57f).linear;
            var tint = FFXU.Runtime.UI.PcMenuBackdrop.StillTint(FFXU.Runtime.UI.PcMenuBackdrop.PlainDim).linear;
            float through = 1 - FFXU.Runtime.UI.PcMenuBackdrop.PlainDim;
            Assert.That(tint.r * through, Is.EqualTo(old.r).Within(2e-3));
            Assert.That(tint.g * through, Is.EqualTo(old.g).Within(2e-3));
            Assert.That(tint.b * through, Is.EqualTo(old.b).Within(2e-3));
        }

        [Test]
        public void AButtonIsNamedByItsKeyOrItsPadButton()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Circle, PromptDevice.Keyboard), Is.EqualTo("C"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Cross, PromptDevice.Keyboard), Is.EqualTo("X"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Down, PromptDevice.Keyboard), Is.EqualTo("↓"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.L2, PromptDevice.Keyboard), Is.EqualTo("PgUp"));
            // the game reads the pad's A as Cross and B as Circle (platform.md, "Pad buttons")
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Cross, PromptDevice.Xbox), Is.EqualTo("A"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Circle, PromptDevice.Xbox), Is.EqualTo("B"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Triangle, PromptDevice.PlayStation), Is.EqualTo("Δ"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Square, PromptDevice.PlayStation), Is.EqualTo("□"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.L1, PromptDevice.Xbox), Is.EqualTo("LB"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.R2, PromptDevice.PlayStation), Is.EqualTo("R2"));
        }

        [Test]
        public void AButtonFollowsThePlayersBindings()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            // Circle (C, 0x2e) moved onto Q (0x10); the pad's Cross onto B
            FFXU.Runtime.GameInput.Bind(prefs, 0x2e, 0x10, false);
            FFXU.Runtime.GameInput.Bind(prefs, 0x1000, 0x2000, true);
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Circle, PromptDevice.Keyboard), Is.EqualTo("Q"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Cross, PromptDevice.Xbox), Is.EqualTo("B"));
            Assert.That(ButtonGlyphs.Label(prefs, GameButton.Circle, PromptDevice.Xbox), Is.EqualTo("A"), "the swap");
        }

        [Test]
        public void TheTextsButtonCodesAreTheGamesButtons()
        {
            Assert.That(ButtonCodes.Button((byte)'1'), Is.EqualTo(GameButton.Circle));
            Assert.That(ButtonCodes.Button((byte)'2'), Is.EqualTo(GameButton.Cross));
            Assert.That(ButtonCodes.Button((byte)'A'), Is.Null);
            Assert.That(ButtonCodes.Button((byte)'8'), Is.EqualTo(GameButton.Start));
            Assert.That(ButtonCodes.Button((byte)'9'), Is.EqualTo(GameButton.Select));
            Assert.That(ButtonCodes.Button(0x20), Is.EqualTo(GameButton.L1), "the PC help's switch-character key");
            Assert.That(ButtonCodes.Label((byte)'C', PromptDevice.Keyboard), Is.EqualTo("↑→"), "Wakka's diagonal");
            // '@' plus direction bits: the arrows they name
            Assert.That(ButtonCodes.Label((byte)'D', PromptDevice.Keyboard), Is.EqualTo("↓"));
            Assert.That(ButtonCodes.Label((byte)'@', PromptDevice.Xbox), Is.EqualTo("D-pad"));
            Assert.That(ButtonCodes.Label(0x23, PromptDevice.Keyboard), Is.Null);
        }

        [Test]
        public void AButtonInTheTextIsDrawnAsItsLabel()
        {
            var before = ButtonGlyphs.Current;
            try
            {
                ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
                // the owner's tutorial line (".scratch/owner-2026-12-04/key-prompt-missing.png"): ": Go down." with no key
                string plain = FFXU.Runtime.UI.MessageView.Clean("{0b:44}: Go down.");
                Assert.That(plain, Is.EqualTo("[↓]: Go down."));
                ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
                Assert.That(FFXU.Runtime.UI.MessageView.Clean("Press {0b:31}."), Is.EqualTo("Press [○]."));
                var rich = FFXU.Runtime.UI.MessageView.Layout("{0b:32} Cancel", 0, -1).Body;
                Assert.That(rich, Does.Contain("<b>×</b>"));
            }
            finally { ButtonGlyphs.UseForTest(before); }
        }

        [Test]
        public void TheUisGameTextIsTheOneTheViewsDrawWith()
        {
            // Ui.GameText (the owner's test seam, 2026-12-05): the views' own text cache, before Awake and before any
            // game is bound, so a check reads a line as the views draw it instead of through the game's API.
            var host = new UnityEngine.GameObject("Ui text test");
            try
            {
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                var text = ui.GameText;
                Assert.That(text, Is.Not.Null);
                Assert.That(ui.GameText, Is.SameAs(text), "one cache for every read");
                Assert.That(text.Game, Is.Null, "nothing bound until the first snapshot");
                Assert.That(text.Raw(Array.Empty<byte>()), Is.EqualTo(""), "no text reads as blank without a game");
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }
}
}
