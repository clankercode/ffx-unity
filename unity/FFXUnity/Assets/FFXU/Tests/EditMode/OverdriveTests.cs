using System;
using FFXU.Runtime.UI.Battle.Overdrive;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B28: the Overdrive window as the native library encodes it, and Swordplay's bar.</summary>
    public sealed class OverdriveTests
    {
        /// <summary>An "FXOD" v3 record (208 bytes, native/include/ffx_unity_battle.h): ffx-rust's replay at 1280x720, level 0.</summary>
        private static byte[] Record(short state = 4, short marker = 129, short step = 11, byte result = 0, byte kind = 1)
        {
            var b = new byte[OverdriveWindow.Bytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'O'; b[3] = (byte)'D';
            BitConverter.GetBytes(OverdriveWindow.Version).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)OverdriveWindow.Bytes).CopyTo(b, 6);
            BitConverter.GetBytes(4242u).CopyTo(b, 8);
            b[12] = kind; b[13] = 2;
            BitConverter.GetBytes(state).CopyTo(b, 14);
            BitConverter.GetBytes(3f).CopyTo(b, 16);
            BitConverter.GetBytes(2.5f).CopyTo(b, 20);
            BitConverter.GetBytes(2.53f).CopyTo(b, 24);
            short[] bar = { 118, 400, 275, 243, 267, 24, marker, step };
            for (int k = 0; k < bar.Length; k++) BitConverter.GetBytes(bar[k]).CopyTo(b, 28 + 2 * k);
            b[44] = result;
            return b;
        }

        private readonly struct ReelSpec
        {
            internal readonly int Pos;
            internal readonly int Vel;
            internal readonly int StopPos;
            internal readonly byte ReelState;
            internal readonly sbyte Shimmer;
            internal readonly byte CenterSymbol;
            internal readonly byte[] Strip;

            internal ReelSpec(
                int pos,
                int vel,
                int stopPos,
                byte reelState,
                byte[] strip,
                sbyte shimmer = 0,
                byte centerSymbol = SlotsLogic.SymbolEmpty)
            {
                Pos = pos;
                Vel = vel;
                StopPos = stopPos;
                ReelState = reelState;
                Strip = strip;
                Shimmer = shimmer;
                CenterSymbol = centerSymbol != SlotsLogic.SymbolEmpty
                    ? centerSymbol
                    : (strip != null && strip.Length > 0 ? SlotsLogic.PaylineSymbol(strip, strip.Length, pos) : SlotsLogic.SymbolEmpty);
            }
        }

        private static readonly byte[][] DefaultElementStrips = new byte[][]
        {
            new byte[] { 0, 1, 2, 3, 0, 1, 2, 3 },
            new byte[] { 3, 3, 2, 2, 0, 0, 1, 1 },
            new byte[] { 0, 0, 1, 1, 2, 2, 3, 3 },
        };

        /// <summary>Builds a valid 208-byte "FXOD" v3 Wakka Slots record.</summary>
        private static byte[] SlotsRecord(
            byte reelKind = SlotsLogic.ReelElement,
            short state = OverdriveWindow.SlotsSpinning,
            byte stepState = 1,
            byte bwakkPhase = 2,
            byte activeReel = 0,
            byte matched = 0,
            byte spinVisible = 1,
            byte spinIndex = 0,
            byte spinCount = 1,
            ushort magicId = 697,
            short windowX = 0xa6,
            int maxVel = SlotsLogic.DefaultMaxVel,
            byte resultKind = 0,
            byte resultHits = 0,
            ushort resultCommand = 0,
            ReelSpec[] reels = null,
            uint update = 4242u,
            byte timer = 2,
            float limit = 20f,
            float left = 17.5f,
            float shown = 17.54f)
        {
            var b = new byte[OverdriveWindow.Bytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'O'; b[3] = (byte)'D';
            BitConverter.GetBytes(OverdriveWindow.Version).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)OverdriveWindow.Bytes).CopyTo(b, 6);
            BitConverter.GetBytes(update).CopyTo(b, 8);
            b[12] = OverdriveWindow.Slots;
            b[13] = timer;
            BitConverter.GetBytes(state).CopyTo(b, 14);
            BitConverter.GetBytes(limit).CopyTo(b, 16);
            BitConverter.GetBytes(left).CopyTo(b, 20);
            BitConverter.GetBytes(shown).CopyTo(b, 24);
            b[44] = state >= OverdriveWindow.SlotsResultHold ? matched : (byte)0;

            b[104] = reelKind;
            b[105] = bwakkPhase;
            b[106] = activeReel;
            b[107] = matched;
            b[108] = spinVisible;
            b[109] = spinIndex;
            b[110] = spinCount;
            b[111] = stepState;
            BitConverter.GetBytes(magicId).CopyTo(b, 112);
            BitConverter.GetBytes(windowX).CopyTo(b, 114);
            BitConverter.GetBytes(maxVel).CopyTo(b, 116);
            b[120] = resultKind;
            b[121] = resultHits;
            BitConverter.GetBytes(resultCommand).CopyTo(b, 122);

            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                int o = 124 + 28 * k;
                ReelSpec spec = reels != null && k < reels.Length
                    ? reels[k]
                    : new ReelSpec(0, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[k]);

                BitConverter.GetBytes(spec.Pos).CopyTo(b, o);
                BitConverter.GetBytes(spec.Vel).CopyTo(b, o + 4);
                BitConverter.GetBytes(spec.StopPos).CopyTo(b, o + 8);
                b[o + 12] = spec.ReelState;
                int len = spec.Strip != null ? Math.Min(spec.Strip.Length, OverdriveWindow.SlotsStripMax) : 0;
                b[o + 13] = (byte)len;
                b[o + 14] = unchecked((byte)spec.Shimmer);
                b[o + 15] = spec.CenterSymbol;
                for (int j = 0; j < OverdriveWindow.SlotsStripMax; j++)
                    b[o + 16 + j] = j < len ? spec.Strip[j] : SlotsLogic.SymbolEmpty;
            }
            return b;
        }

        [Test]
        public void TheSwordplayRecordIsReadAsTheGameKeepsIt()
        {
            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(Record(), OverdriveWindow.Bytes));
            Assert.AreEqual((4242u, OverdriveWindow.Swordplay, (short)4, (byte)2), (w.Update, w.Kind, w.State, w.Timer));
            Assert.AreEqual((118, 275, 243, 267, 24, 129, 11), ((int)w.Start, (int)w.Length, (int)w.ZoneFirst, (int)w.ZoneLast, (int)w.ZoneWidth, (int)w.Marker, (int)w.Step));
            Assert.AreEqual(2.5f, w.Left, 1e-6f);
            Assert.AreEqual(2.53f, w.Shown, 1e-6f);
            Assert.IsTrue(w.Open);
        }

        [Test]
        public void AnythingElseIsNoWindow()
        {
            var w = new OverdriveWindow();
            var bad = Record();
            bad[0] = (byte)'X';
            Assert.IsFalse(w.Parse(bad, OverdriveWindow.Bytes));
            Assert.IsFalse(w.Open);
            Assert.IsFalse(w.Parse(Record(), 128), "short (a version 2 record)");
            var v2 = new byte[128];
            Array.Copy(Record(), v2, 128);
            BitConverter.GetBytes((ushort)2).CopyTo(v2, 4);
            BitConverter.GetBytes((ushort)128).CopyTo(v2, 6);
            Assert.IsFalse(w.Parse(v2, 128), "v2 128-byte record is rejected");
            var v2Full = Record();
            BitConverter.GetBytes((ushort)2).CopyTo(v2Full, 4);
            Assert.IsFalse(w.Parse(v2Full, OverdriveWindow.Bytes), "version 2 header is rejected");
            var later = Record();
            BitConverter.GetBytes((ushort)4).CopyTo(later, 4);
            Assert.IsFalse(w.Parse(later, OverdriveWindow.Bytes), "a version this reader doesn't know");
            Assert.IsTrue(w.Parse(Record(kind: 0), OverdriveWindow.Bytes));
            Assert.IsFalse(w.Open, "kind 0: none runs");
        }

        [Test]
        public void TheZoneIsTheGamesInclusiveTest()
        {
            var w = new OverdriveWindow();
            w.Parse(Record(), OverdriveWindow.Bytes);
            Assert.IsFalse(w.InZone(242));
            Assert.IsTrue(w.InZone(243));
            Assert.IsTrue(w.InZone(267));
            Assert.IsFalse(w.InZone(268));
            Assert.AreEqual(0f, w.Along(118), 1e-6f);
            Assert.AreEqual(1f, w.Along(393), 1e-6f);
            Assert.AreEqual(1f, w.Along(500), 1e-6f, "clamped to the bar");
        }

        [Test]
        public void TheMarkerStepsAndBouncesAsTheGameMovesIt()
        {
            // from 118 by 11 over 275: 129, 140, ...; the far end is 393
            Assert.AreEqual(129, OverdriveWindow.Ahead(118, 11, 118, 275, 1));
            Assert.AreEqual(118 + 11 * 12, OverdriveWindow.Ahead(118, 11, 118, 275, 12));
            // 382 + 11 = 393: at the end, not past it
            Assert.AreEqual(393, OverdriveWindow.Ahead(382, 11, 118, 275, 1));
            // 390 + 11 = 401 past 393: folded back to 385, then moving back
            Assert.AreEqual(385, OverdriveWindow.Ahead(390, 11, 118, 275, 1));
            Assert.AreEqual(374, OverdriveWindow.Ahead(390, 11, 118, 275, 2));
            // at the start: 120 - 11 = 109 below 118, folded to 127, moving forward again
            Assert.AreEqual(127, OverdriveWindow.Ahead(120, -11, 118, 275, 1));
            Assert.AreEqual(138, OverdriveWindow.Ahead(120, -11, 118, 275, 2));
        }

        [Test]
        public void BetweenUpdatesTheMarkerGlidesButAJumpBackIsShownAtOnce()
        {
            Assert.AreEqual(134.5f, OverdriveWindow.Between(129, 140, 11, .5f), 1e-4f);
            Assert.AreEqual(129f, OverdriveWindow.Between(129, 140, 11, 0f), 1e-4f);
            Assert.AreEqual(140f, OverdriveWindow.Between(129, 140, 11, 2f), 1e-4f, "clamped");
            // the game ran its window twice in one update: two steps still glide
            Assert.AreEqual(173f, OverdriveWindow.Between(162, 184, 11, .5f), 1e-4f);
            // a miss puts the marker back at the start: no glide across the bar
            Assert.AreEqual(129f, OverdriveWindow.Between(300, 129, 11, .3f), 1e-4f);
        }

        /// <summary>Auron's Dragon Fang: ↓ ← ↑ → with two pressed.</summary>
        private static byte[] Bushido(short state = 4, short done = 2, byte result = 0)
        {
            var b = Record(state: state, kind: OverdriveWindow.Bushido, result: result);
            b[45] = 4;
            BitConverter.GetBytes(done).CopyTo(b, 46);
            ushort[] keys = { 0x4000, 0x8000, 0x1000, 0x2000 };
            for (int k = 0; k < keys.Length; k++) BitConverter.GetBytes(keys[k]).CopyTo(b, 48 + 2 * k);
            return b;
        }

        [Test]
        public void BushidoShowsTheSequenceAndHowFarThePlayerIs()
        {
            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(Bushido(), OverdriveWindow.Bytes));
            Assert.AreEqual((OverdriveWindow.Bushido, 4, 2), (w.Kind, w.ButtonCount, w.ButtonsDone));
            Assert.AreEqual("↓←↑→", string.Concat(OverdriveWindow.ButtonName(w.Buttons[0]), OverdriveWindow.ButtonName(w.Buttons[1]),
                OverdriveWindow.ButtonName(w.Buttons[2]), OverdriveWindow.ButtonName(w.Buttons[3])));
            Assert.AreEqual((0xd0, 0xcb, 0xc8, 0xcd), (OverdriveWindow.KeyOf(w.Buttons[0]), OverdriveWindow.KeyOf(w.Buttons[1]),
                OverdriveWindow.KeyOf(w.Buttons[2]), OverdriveWindow.KeyOf(w.Buttons[3])));
            var view = new BushidoView(new VisualElement(), classic: false);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            Assert.AreEqual((4, 2), (view.CountShown, view.DoneShown));
            w.Parse(Bushido(state: 4, done: 0), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.AreEqual(0, view.DoneShown, "a wrong press sends the player back to the start");
            w.Parse(Bushido(state: 6, done: 4, result: 1), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(kind: OverdriveWindow.Swordplay), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsFalse(view.Visible, "another character's window");
        }

        [Test]
        public void FuryShowsTheGaugeAndTheHits()
        {
            var b = Record(kind: OverdriveWindow.Fury);
            BitConverter.GetBytes((short)120).CopyTo(b, 80);
            BitConverter.GetBytes((short)480).CopyTo(b, 82);
            b[84] = 9; b[85] = 5; b[86] = 2; b[87] = 0; b[88] = 6; b[89] = 4;
            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(b, OverdriveWindow.Bytes));
            Assert.AreEqual((120, 480, 9, 5, 2, false), ((int)w.Gauge, (int)w.GaugeWidth, w.Presses, w.Level, w.DirCount, w.Stick));
            var view = new FuryView(new VisualElement(), classic: true);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            Assert.AreEqual(5, view.LevelShown);
            Assert.AreEqual(.25f, view.FillShown, 1e-5f);
            Assert.IsTrue(view.Root.ClassListContains("od-classic"));
            BitConverter.GetBytes((short)9).CopyTo(b, 14);
            w.Parse(b, OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsFalse(view.Visible, "state 9: done");
        }

        [Test]
        public void EveryBushidoButtonHasAGlyphTheUiFontHas()
        {
            // Lato (the UI font) has ×, Δ, ○ and □ but no ✕ or △: a missing glyph would draw as a box
            Assert.AreEqual("×", OverdriveWindow.ButtonName(0x0040));
            Assert.AreEqual("Δ", OverdriveWindow.ButtonName(0x0010));
            foreach (ushort bit in new ushort[] { 0x1000, 0x2000, 0x4000, 0x8000, 0x4, 0x8, 0x1, 0x2, 0x10, 0x20, 0x40, 0x80 })
                Assert.AreNotEqual("?", OverdriveWindow.ButtonName(bit), $"0x{bit:x4}");
        }

        [Test]
        public void BushidosPromptsAreTheDevicesOwnButtons()
        {
            // every pad bit has a game button; with the default keys the prompt is the key the game reads for it
            var prefs = new FFXU.Runtime.UserSettings();
            foreach (ushort bit in new ushort[] { 0x1000, 0x2000, 0x4000, 0x8000, 0x4, 0x8, 0x1, 0x2, 0x10, 0x20, 0x40, 0x80 })
            {
                Assert.IsNotNull(OverdriveWindow.ButtonOf(bit), $"0x{bit:x4}");
                string key = FFXU.Runtime.UI.Text.ButtonGlyphs.Label(prefs, OverdriveWindow.ButtonOf(bit)!.Value, FFXU.Runtime.UI.Text.PromptDevice.Keyboard);
                Assert.AreEqual(FFXU.Runtime.UI.Text.ButtonGlyphs.KeyName(OverdriveWindow.KeyOf(bit)), key, $"0x{bit:x4}: the prompt names the key pressed");
            }
            // Circle is C, the game's own key for it (Enter only confirms menus)
            Assert.AreEqual(0x2e, OverdriveWindow.KeyOf(0x0020));
            // a PlayStation pad shows the pad's shapes, an Xbox pad its letters
            Assert.AreEqual("○", FFXU.Runtime.UI.Text.ButtonGlyphs.Label(prefs, FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.PlayStation));
            Assert.AreEqual("B", FFXU.Runtime.UI.Text.ButtonGlyphs.Label(prefs, FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.Xbox));
        }

        [Test]
        public void TheShownTimeIsTheGamesInAnyCulture()
        {
            var w = new OverdriveWindow();
            w.Parse(Record(), OverdriveWindow.Bytes);
            Assert.AreEqual(253, w.ShownHundredths);
            var culture = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.AreEqual("2.53", OverdriveWindow.TimeText(w.ShownHundredths));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = culture; }
            var bad = Record();
            BitConverter.GetBytes(float.NaN).CopyTo(bad, 24);
            w.Parse(bad, OverdriveWindow.Bytes);
            Assert.AreEqual(0, w.ShownHundredths, "a broken time shows 0.00");
        }

        [Test]
        public void AStaleResultIsNotAHitBeforeTheWindowScores()
        {
            // a result byte of 1 before the window has scored (state 5) is not a hit: only state 5 and on say so
            var view = new SwordplayView(new VisualElement(), classic: false);
            var w = new OverdriveWindow();
            w.Parse(Record(state: 4, result: 1), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsFalse(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(state: 7), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-missed"));
            w.Parse(Record(state: 9), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-missed"), "time up stays shown to the window's last frame");
        }

        [Test]
        public void TheBarIsShownWhileTheGameRunsItAndSaysHit()
        {
            var root = new VisualElement();
            var view = new SwordplayView(root, classic: false);
            var w = new OverdriveWindow();
            w.Parse(Record(state: 2), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsFalse(view.Visible, "state 2: the game's scene still opening");
            w.Parse(Record(state: 4, marker: 250), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            view.Place(1f);
            Assert.AreEqual(w.Along(250), view.MarkerShown, 1e-5f);
            Assert.AreEqual(w.Along(243), view.ZoneFrom, 1e-5f);
            Assert.AreEqual(w.Along(268), view.ZoneTo, 1e-5f);
            w.Parse(Record(state: 6, marker: 250, result: 1), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(state: 0), OverdriveWindow.Bytes);
            view.Render(w);
            Assert.IsFalse(view.Visible, "closed");
            var classic = new SwordplayView(root, classic: true);
            Assert.IsTrue(classic.Root.ClassListContains("od-classic"));
        }

        [Test]
        public void SlotsRecordParsesAllFieldsAndReels()
        {
            var strips = new byte[][]
            {
                new byte[] { 0, 10, 1, 10, 2, 3, 7, 8, 9, 10 },
                new byte[] { 0, 10, 7, 10, 1, 8, 2, 9, 3, 10 },
                new byte[] { 3, 10, 9, 10, 2, 8, 1, 7, 0, 10 },
            };
            var reels = new ReelSpec[]
            {
                new ReelSpec(0x0000_0000, 0x0000_0000, 0x0000_0000, SlotsLogic.ReelStopped, strips[0], shimmer: -2, centerSymbol: 10),
                new ReelSpec(0x0002_8000, 0x0000_3000, 0x0002_0000, SlotsLogic.ReelSpinning, strips[1], shimmer: 0, centerSymbol: 10),
                new ReelSpec(0x0008_4000, 0x0000_2800, 0x0008_0000, SlotsLogic.ReelAligning, strips[2], shimmer: 3, centerSymbol: 10),
            };
            byte[] raw = SlotsRecord(
                reelKind: SlotsLogic.ReelAurochs,
                state: OverdriveWindow.SlotsResultHold,
                stepState: 2,
                bwakkPhase: 2,
                activeReel: 2,
                matched: 1,
                spinVisible: 1,
                spinIndex: 0,
                spinCount: 1,
                magicId: 698,
                windowX: 0xa6,
                maxVel: 0x0000_3200,
                resultKind: 15,
                resultHits: 1,
                resultCommand: 0x3077,
                reels: reels,
                update: 9001u,
                timer: 2,
                limit: 20f,
                left: 11.25f,
                shown: 11.29f);

            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(raw, OverdriveWindow.Bytes));
            Assert.IsTrue(w.Open);
            Assert.AreEqual(9001u, w.Update);
            Assert.AreEqual(OverdriveWindow.Slots, w.Kind);
            Assert.AreEqual(OverdriveWindow.SlotsResultHold, w.State);
            Assert.AreEqual((byte)2, w.Timer);
            Assert.AreEqual(20f, w.Limit, 1e-6f);
            Assert.AreEqual(11.25f, w.Left, 1e-6f);
            Assert.AreEqual(11.29f, w.Shown, 1e-6f);
            Assert.AreEqual((byte)1, w.Result);

            Assert.AreEqual(SlotsLogic.ReelAurochs, w.SlotsReelKind);
            Assert.AreEqual((byte)2, w.SlotsBwakkPhase);
            Assert.AreEqual((byte)2, w.SlotsActiveReel);
            Assert.AreEqual((byte)1, w.SlotsMatched);
            Assert.AreEqual((byte)1, w.SlotsSpinVisible);
            Assert.AreEqual((byte)0, w.SlotsSpinIndex);
            Assert.AreEqual((byte)1, w.SlotsSpinCount);
            Assert.AreEqual((byte)2, w.SlotsStepState);
            Assert.AreEqual((ushort)698, w.SlotsMagicId);
            Assert.AreEqual((short)0xa6, w.SlotsWindowX);
            Assert.AreEqual(0x0000_3200, w.SlotsMaxVel);
            Assert.AreEqual((byte)15, w.SlotsResultKind);
            Assert.AreEqual((byte)1, w.SlotsResultHits);
            Assert.AreEqual((ushort)0x3077, w.SlotsResultCommand);

            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                var r = w.Reels[k];
                Assert.AreEqual(reels[k].Pos, r.Pos, $"reel {k} pos");
                Assert.AreEqual(reels[k].Vel, r.Vel, $"reel {k} vel");
                Assert.AreEqual(reels[k].StopPos, r.StopPos, $"reel {k} stopPos");
                Assert.AreEqual(reels[k].ReelState, r.ReelState, $"reel {k} state");
                Assert.AreEqual((byte)strips[k].Length, r.StripLen, $"reel {k} stripLen");
                Assert.AreEqual(reels[k].Shimmer, r.Shimmer, $"reel {k} shimmer");
                Assert.AreEqual(reels[k].CenterSymbol, r.CenterSymbol, $"reel {k} center");
                for (int j = 0; j < OverdriveWindow.SlotsStripMax; j++)
                {
                    byte expected = j < strips[k].Length ? strips[k][j] : SlotsLogic.SymbolEmpty;
                    Assert.AreEqual(expected, r.Strip[j], $"reel {k} strip[{j}]");
                }
            }

            // Parsing a non-Slots record clears all Slots fields and reels.
            Assert.IsTrue(w.Parse(Record(kind: OverdriveWindow.Swordplay), OverdriveWindow.Bytes));
            Assert.AreEqual(OverdriveWindow.Swordplay, w.Kind);
            Assert.AreEqual((byte)0, w.SlotsReelKind);
            Assert.AreEqual((ushort)0, w.SlotsMagicId);
            Assert.AreEqual((byte)0, w.SlotsResultKind);
            Assert.AreEqual((ushort)0, w.SlotsResultCommand);
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                Assert.AreEqual((byte)0, w.Reels[k].StripLen);
                Assert.AreEqual(SlotsLogic.SymbolEmpty, w.Reels[k].CenterSymbol);
                Assert.AreEqual(SlotsLogic.SymbolEmpty, w.Reels[k].Strip[0]);
            }

            // Close() also clears Slots fields and reels.
            Assert.IsTrue(w.Parse(raw, OverdriveWindow.Bytes));
            Assert.AreEqual((ushort)698, w.SlotsMagicId);
            w.Close();
            Assert.IsFalse(w.Open);
            Assert.AreEqual((ushort)0, w.SlotsMagicId);
            Assert.AreEqual((byte)0, w.SlotsActiveReel);
            Assert.AreEqual((byte)0, w.SlotsMatched);
            Assert.AreEqual((byte)0, w.SlotsResultKind);
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                Assert.AreEqual((byte)0, w.Reels[k].StripLen);
                Assert.AreEqual(SlotsLogic.SymbolEmpty, w.Reels[k].CenterSymbol);
            }
        }

        [Test]
        public void SlotsOutcomesMatchEngineRulesForAllFourReels()
        {
            // Verify symbol ID mapping (specifically 2 = Water, 3 = Lightning).
            Assert.AreEqual(2, SlotsLogic.SymbolWater);
            Assert.AreEqual(3, SlotsLogic.SymbolLightning);
            Assert.AreEqual("Water", SlotsLogic.SymbolName(2));
            Assert.AreEqual("Lightning", SlotsLogic.SymbolName(3));

            // Element Reels: 3x Fire/Ice/Water/Lightning -> kinds 2/4/6/8 + TripleMatch; 2x -> kinds 1/3/5/7.
            byte[] elemSyms = new byte[] { SlotsLogic.SymbolFire, SlotsLogic.SymbolIce, SlotsLogic.SymbolWater, SlotsLogic.SymbolLightning };
            for (int i = 0; i < elemSyms.Length; i++)
            {
                byte sym = elemSyms[i];
                byte other = elemSyms[(i + 1) % elemSyms.Length];
                var triple = SlotsLogic.EvaluateOutcome(sym, sym, sym);
                Assert.AreEqual((byte)(2 + 2 * i), triple.Kind, $"3x elem {sym}");
                Assert.AreEqual((byte)1, triple.Hits);
                Assert.IsTrue(triple.TripleMatch, $"3x elem {sym} triple");

                var pair = SlotsLogic.EvaluateOutcome(sym, other, sym);
                Assert.AreEqual((byte)(1 + 2 * i), pair.Kind, $"2x elem {sym}");
                Assert.AreEqual((byte)1, pair.Hits);
                Assert.IsFalse(pair.TripleMatch, $"2x elem {sym} not triple");
            }
            Assert.AreEqual("Water Fury!", SlotsLogic.EvaluateOutcome(2, 2, 2).Label);
            Assert.AreEqual("Thunder Fury!", SlotsLogic.EvaluateOutcome(3, 3, 3).Label);

            // Attack Reels: 3x 2-Hit -> 12 hits; 3x 1-Hit -> 6 hits; mixed sums; 3x Miss -> kind 16 Miss.
            var hit12 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2);
            Assert.AreEqual((17, 12, true, "12 Hits!"), ((int)hit12.Kind, (int)hit12.Hits, hit12.TripleMatch, hit12.Label));

            var hit6 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1);
            Assert.AreEqual((17, 6, true, "6 Hits!"), ((int)hit6.Kind, (int)hit6.Hits, hit6.TripleMatch, hit6.Label));

            var hit3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit1, SlotsLogic.SymbolMiss);
            Assert.AreEqual((17, 3, false, "3 Hits"), ((int)hit3.Kind, (int)hit3.Hits, hit3.TripleMatch, hit3.Label));

            var hit1 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit1, SlotsLogic.SymbolMiss, SlotsLogic.SymbolMiss);
            Assert.AreEqual((17, 1, false, "1 Hit"), ((int)hit1.Kind, (int)hit1.Hits, hit1.TripleMatch, hit1.Label));

            var missAttack = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolMiss, SlotsLogic.SymbolMiss, SlotsLogic.SymbolMiss);
            Assert.AreEqual((16, 1, false, "Miss"), ((int)missAttack.Kind, (int)missAttack.Hits, missAttack.TripleMatch, missAttack.Label));

            // Status Reels: 3x Skull/Hourglass/Down -> kinds 10/12/14 + TripleMatch; 2x -> kinds 9/11/13.
            byte[] statusSyms = new byte[] { SlotsLogic.SymbolSkull, SlotsLogic.SymbolHourglass, SlotsLogic.SymbolDown };
            for (int j = 0; j < statusSyms.Length; j++)
            {
                byte sym = statusSyms[j];
                byte other = statusSyms[(j + 1) % statusSyms.Length];
                var triple = SlotsLogic.EvaluateOutcome(sym, sym, sym);
                Assert.AreEqual((byte)(10 + 2 * j), triple.Kind, $"3x status {sym}");
                Assert.AreEqual((byte)1, triple.Hits);
                Assert.IsTrue(triple.TripleMatch, $"3x status {sym} triple");

                var pair = SlotsLogic.EvaluateOutcome(other, sym, sym);
                Assert.AreEqual((byte)(9 + 2 * j), pair.Kind, $"2x status {sym}");
                Assert.AreEqual((byte)1, pair.Hits);
                Assert.IsFalse(pair.TripleMatch, $"2x status {sym} not triple");
            }

            // Aurochs Reels: 3x Aurochs -> kind 15; mixed Aurochs + 2x Fire -> kind 1; 3 unrelated -> kind 16 Miss.
            var aurochs3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs);
            Assert.AreEqual((15, 1, true, "Aurochs Reels!"), ((int)aurochs3.Kind, (int)aurochs3.Hits, aurochs3.TripleMatch, aurochs3.Label));

            var aurochsFire2 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolFire, SlotsLogic.SymbolFire);
            Assert.AreEqual((1, 1, false), ((int)aurochsFire2.Kind, (int)aurochsFire2.Hits, aurochsFire2.TripleMatch));

            var unrelated = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolFire, SlotsLogic.SymbolIce);
            Assert.AreEqual((16, 1, false, "Miss"), ((int)unrelated.Kind, (int)unrelated.Hits, unrelated.TripleMatch, unrelated.Label));

            var threeElems = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolFire, SlotsLogic.SymbolIce, SlotsLogic.SymbolWater);
            Assert.AreEqual((16, 1, false, "Miss"), ((int)threeElems.Kind, (int)threeElems.Hits, threeElems.TripleMatch, threeElems.Label));

            // Empty (0xff) -> kind 0, hits 0.
            var empty0 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolEmpty, 0, 0);
            Assert.AreEqual((0, 0, false, ""), ((int)empty0.Kind, (int)empty0.Hits, empty0.TripleMatch, empty0.Label));
            var empty2 = SlotsLogic.EvaluateOutcome(0, 0, SlotsLogic.SymbolEmpty);
            Assert.AreEqual((0, 0, false, ""), ((int)empty2.Kind, (int)empty2.Hits, empty2.TripleMatch, empty2.Label));
        }

        [Test]
        public void SlotsInterpolationWrapsCircularlyAndSnapsWhenStopped()
        {
            const int len = 8;
            const int maxVel = SlotsLogic.DefaultMaxVel;

            // Downward zero-wrap: earlier = 0x0000_2000, later = 0x0007_f000 (delta = -0x3000 across 0).
            float mid = SlotsLogic.InterpolatePos(0x0000_2000, 0x0007_f000, len, maxVel, SlotsLogic.ReelSpinning, 0.5f);
            Assert.AreEqual((float)0x0000_0800, mid, 1f, "moves smoothly backward toward 0 across zero-wrap");
            float pastZero = SlotsLogic.InterpolatePos(0x0000_2000, 0x0007_f000, len, maxVel, SlotsLogic.ReelSpinning, 0.75f);
            Assert.AreEqual((float)0x0007_fc00, pastZero, 1f, "wraps cleanly across 0 into top of strip");

            // Normal linear glide.
            float linear = SlotsLogic.InterpolatePos(0x0003_0000, 0x0002_d000, len, maxVel, SlotsLogic.ReelSpinning, 0.5f);
            Assert.AreEqual((float)0x0002_e800, linear, 1f);

            // Settled ReelStopped snaps immediately to later regardless of alpha.
            float stopped = SlotsLogic.InterpolatePos(0x0003_4000, 0x0003_0000, len, maxVel, SlotsLogic.ReelStopped, 0.25f);
            Assert.AreEqual((float)0x0003_0000, stopped, 1f);

            // Huge jump (> 3.5 * maxVel) snaps immediately to later.
            float jump = SlotsLogic.InterpolatePos(0x0001_0000, 0x0004_0000, len, maxVel, SlotsLogic.ReelSpinning, 0.3f);
            Assert.AreEqual((float)0x0004_0000, jump, 1f);

            // PaylineSymbol wrap: top = len - 1 -> center = 0.
            byte[] strip = new byte[] { 10, 1, 2, 3, 4, 5, 6, 7 };
            Assert.AreEqual(1, SlotsLogic.PaylineSymbol(strip, len, 0f));
            Assert.AreEqual(10, SlotsLogic.PaylineSymbol(strip, len, (len - 1) * SlotsLogic.FpScale));
            Assert.AreEqual(10, SlotsLogic.PaylineSymbol(strip, len, (len - 1) * SlotsLogic.FpScale + 0x8000));
            Assert.AreEqual(10, SlotsLogic.PaylineSymbol(strip, len, -SlotsLogic.FpScale));
            Assert.AreEqual(SlotsLogic.SymbolEmpty, SlotsLogic.PaylineSymbol(strip, len, float.NaN));
        }

        [Test]
        public void SlotsAtlasUvsAndPackSheetFlipRowsCorrectly()
        {
            const float expectedWidth = SlotsAtlas.GlyphWidth / (float)SlotsAtlas.AtlasWidth - 2f / SlotsAtlas.AtlasWidth;
            const float expectedHeight = SlotsAtlas.GlyphHeight / (float)SlotsAtlas.AtlasHeight - 3f / SlotsAtlas.AtlasHeight;

            var uvs = new Rect[SlotsLogic.SymbolCount];
            for (int g = 0; g < SlotsLogic.SymbolCount; g++)
            {
                Rect uv = SlotsAtlas.GlyphUv(g);
                uvs[g] = uv;
                Assert.Greater(uv.xMin, 0f, $"glyph {g} xMin");
                Assert.Less(uv.xMax, 1f, $"glyph {g} xMax");
                Assert.Greater(uv.yMin, 0f, $"glyph {g} yMin");
                Assert.Less(uv.yMax, 1f, $"glyph {g} yMax");
                Assert.AreEqual(expectedWidth, uv.width, 1e-6f, $"glyph {g} X inset (1/512 each side)");
                Assert.AreEqual(expectedHeight, uv.height, 1e-6f, $"glyph {g} Y inset (1.5/256 each side)");
            }
            for (int a = 0; a < uvs.Length; a++)
            {
                for (int b = a + 1; b < uvs.Length; b++)
                    Assert.IsFalse(uvs[a].Overlaps(uvs[b]), $"glyphs {a} and {b} UV rects overlap");
            }
            Assert.AreEqual(default(Rect), SlotsAtlas.GlyphUv(-1));
            Assert.AreEqual(default(Rect), SlotsAtlas.GlyphUv(SlotsLogic.SymbolCount));

            // PackSheet flips top-row-first D3D11 rows into bottom-up Unity atlas space for sheets 0, 1, 2.
            for (int sheet = 0; sheet < SlotsLogic.SheetCount; sheet++)
            {
                var dst = new byte[SlotsAtlas.AtlasWidth * SlotsAtlas.AtlasHeight * 4];
                var src = new byte[SlotsAtlas.SheetWidth * SlotsAtlas.SheetHeight * 4];

                // Top row (srcY = 0, x = 5) -> RGBA (0x11, 0x22, 0x33, 0xff).
                int topSrc = (0 * SlotsAtlas.SheetWidth + 5) * 4;
                src[topSrc] = 0x11; src[topSrc + 1] = 0x22; src[topSrc + 2] = 0x33; src[topSrc + 3] = 0xff;
                // Bottom row (srcY = 127, x = 9) -> RGBA (0xaa, 0xbb, 0xcc, 0xdd).
                int botSrc = (127 * SlotsAtlas.SheetWidth + 9) * 4;
                src[botSrc] = 0xaa; src[botSrc + 1] = 0xbb; src[botSrc + 2] = 0xcc; src[botSrc + 3] = 0xdd;

                SlotsAtlas.PackSheet(dst, sheet, src, SlotsAtlas.SheetWidth, SlotsAtlas.SheetHeight);
                SlotsAtlas.SheetOrigin(sheet, out int slotX0, out int slotY0);

                int dstTop = ((slotY0 + 127) * SlotsAtlas.AtlasWidth + (slotX0 + 5)) * 4;
                Assert.AreEqual((0x11, 0x22, 0x33, 0xff), ((int)dst[dstTop], (int)dst[dstTop + 1], (int)dst[dstTop + 2], (int)dst[dstTop + 3]), $"sheet {sheet} srcY=0 -> slotY0+127");

                int dstBot = (slotY0 * SlotsAtlas.AtlasWidth + (slotX0 + 9)) * 4;
                Assert.AreEqual((0xaa, 0xbb, 0xcc, 0xdd), ((int)dst[dstBot], (int)dst[dstBot + 1], (int)dst[dstBot + 2], (int)dst[dstBot + 3]), $"sheet {sheet} srcY=127 -> slotY0");
            }

            // TexturePath for 565 & 644 (tex1), 697, 698, 691, and fallback 0 -> magic_0697.
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0565/tex1/d3d11/15072_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(565, 0));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0565/tex1/d3d11/15104_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(565, 1));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0565/tex1/d3d11/15136_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(565, 2));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0697/tex/d3d11/15072_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(697, 0));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0698/tex/d3d11/15104_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(698, 1));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0691/tex/d3d11/15136_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(691, 2));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0644/tex1/d3d11/15072_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(644, 0));
            Assert.AreEqual("ffx_data/gamedata/ps3data/magic/magic_0697/tex/d3d11/15072_19_0_0_128_64.dds.phyre", SlotsLogic.TexturePath(0, 0));
        }

        [Test]
        public void SlotsViewTracksTitlesPillsInterpolationOutcomeAndClassicLook()
        {
            var root = new VisualElement();
            var view = new SlotsView(root, classic: false);
            var w = new OverdriveWindow();
            Texture2D testTex = null;
            try
            {
                // Hidden in SlotsOpening (state 1) and when spinVisible == 0.
                Assert.IsTrue(w.Parse(SlotsRecord(state: OverdriveWindow.SlotsOpening, spinVisible: 1), OverdriveWindow.Bytes));
                view.Render(w);
                Assert.IsFalse(view.Visible, "hidden in SlotsOpening");

                Assert.IsTrue(w.Parse(SlotsRecord(state: OverdriveWindow.SlotsSpinning, spinVisible: 0), OverdriveWindow.Bytes));
                view.Render(w);
                Assert.IsFalse(view.Visible, "hidden when spinVisible == 0");

                // Shown in SlotsSlideIn (2), SlotsSpinning (3), SlotsResultHold (4), SlotsSlideOut (5), hidden in SlotsDone (6).
                short[] visibleStates = new short[]
                {
                    OverdriveWindow.SlotsSlideIn,
                    OverdriveWindow.SlotsSpinning,
                    OverdriveWindow.SlotsResultHold,
                    OverdriveWindow.SlotsSlideOut,
                };
                for (int i = 0; i < visibleStates.Length; i++)
                {
                    Assert.IsTrue(w.Parse(SlotsRecord(state: visibleStates[i], spinVisible: 1), OverdriveWindow.Bytes));
                    view.Render(w);
                    Assert.IsTrue(view.Visible, $"shown in state {visibleStates[i]}");
                }
                Assert.IsTrue(w.Parse(SlotsRecord(state: OverdriveWindow.SlotsDone, spinVisible: 1), OverdriveWindow.Bytes));
                view.Render(w);
                Assert.IsFalse(view.Visible, "hidden again in SlotsDone");

                // All 4 dynamic titles.
                string[] expectedTitles = new string[] { "Element Reels", "Attack Reels", "Status Reels", "Aurochs Reels" };
                for (byte rk = 0; rk < 4; rk++)
                {
                    Assert.IsTrue(w.Parse(SlotsRecord(reelKind: rk, state: OverdriveWindow.SlotsSpinning, spinVisible: 1, update: 100u + rk), OverdriveWindow.Bytes));
                    view.Render(w);
                    Assert.IsTrue(view.Visible);
                    Assert.AreEqual(expectedTitles[rk], view.TitleShown);
                }

                // Place(0.5f) interpolates reel display positions smoothly between two updates.
                var reels1 = new ReelSpec[]
                {
                    new ReelSpec(0x0002_0000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[0]),
                    new ReelSpec(0x0003_0000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[1]),
                    new ReelSpec(0x0000_2000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[2]),
                };
                var reels2 = new ReelSpec[]
                {
                    new ReelSpec(0x0001_d000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[0]),
                    new ReelSpec(0x0002_d000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[1]),
                    new ReelSpec(0x0007_f000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[2]),
                };
                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsSpinning, activeReel: 0, reels: reels1, update: 200u), OverdriveWindow.Bytes);
                view.Render(w);
                var pills = view.Root.Query(className: "od-slots-pill").ToList();
                Assert.AreEqual(3, pills.Count);
                Assert.IsTrue(pills[0].ClassListContains("od-slots-pill-active"));
                Assert.IsTrue(pills[1].ClassListContains("od-slots-pill-wait"));
                Assert.IsTrue(pills[2].ClassListContains("od-slots-pill-wait"));

                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsSpinning, activeReel: 0, reels: reels2, update: 201u), OverdriveWindow.Bytes);
                view.Render(w);
                view.Place(0.5f);
                Assert.AreEqual((float)0x0001_e800, view.GetReelDisplayPos(0), 1f);
                Assert.AreEqual((float)0x0002_e800, view.GetReelDisplayPos(1), 1f);
                Assert.AreEqual((float)0x0000_0800, view.GetReelDisplayPos(2), 1f);

                // 2-of-a-kind pair tension message while Reel 2 still spins.
                var pairReels = new ReelSpec[]
                {
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[0], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[1], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0002_0000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[2]),
                };
                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsSpinning, activeReel: 2, matched: 0, reels: pairReels, update: 210u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual(2, view.ActiveReelShown);
                Assert.AreEqual(2, view.StoppedCountShown);
                Assert.IsTrue(pills[0].ClassListContains("od-slots-pill-locked"));
                Assert.IsTrue(pills[1].ClassListContains("od-slots-pill-locked"));
                Assert.IsTrue(pills[2].ClassListContains("od-slots-pill-active"));
                StringAssert.Contains("Fire", view.OutcomeShown);
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                // 3-of-a-kind "GOOD!" + .od-hit class.
                var tripleReels = new ReelSpec[]
                {
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[0], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[1], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0007_0000, 0, 0x0007_0000, SlotsLogic.ReelStopped, DefaultElementStrips[2], centerSymbol: SlotsLogic.SymbolFire),
                };
                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsResultHold, activeReel: 3, matched: 1, reels: tripleReels, update: 220u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual(3, view.StoppedCountShown);
                Assert.IsTrue(pills[0].ClassListContains("od-slots-pill-matched"));
                Assert.IsTrue(pills[1].ClassListContains("od-slots-pill-matched"));
                Assert.IsTrue(pills[2].ClassListContains("od-slots-pill-matched"));
                StringAssert.StartsWith("GOOD!", view.OutcomeShown);
                Assert.AreEqual("3-of-a-kind bonus!", view.HintShown);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                // Miss -> .od-missed class.
                var missReels = new ReelSpec[]
                {
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[0], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0005_0000, 0, 0x0005_0000, SlotsLogic.ReelStopped, DefaultElementStrips[1], centerSymbol: SlotsLogic.SymbolIce),
                    new ReelSpec(0x0003_0000, 0, 0x0003_0000, SlotsLogic.ReelStopped, DefaultElementStrips[2], centerSymbol: SlotsLogic.SymbolWater),
                };
                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsResultHold, activeReel: 3, matched: 0, reels: missReels, update: 230u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Miss", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));

                // SetClassic toggles .od-classic live.
                Assert.IsFalse(view.Root.ClassListContains("od-classic"));
                view.SetClassic(true);
                Assert.IsTrue(view.Root.ClassListContains("od-classic"));
                view.SetClassic(false);
                Assert.IsFalse(view.Root.ClassListContains("od-classic"));

                // Atlas.SetForTest marks AtlasReady == true; Dispose releases cleanly without destroying external test texture.
                testTex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                Assert.IsFalse(view.AtlasReady);
                view.Atlas.SetForTest(testTex);
                Assert.IsTrue(view.AtlasReady);
                Assert.AreSame(testTex, view.Atlas.Texture);

                view.Dispose();
                Assert.IsFalse(view.AtlasReady);
                Assert.IsNull(view.Atlas.Texture);
                Assert.IsTrue(testTex != null, "Dispose must not destroy an external test texture");
            }
            finally
            {
                view.Dispose();
                if (testTex != null) UnityEngine.Object.DestroyImmediate(testTex);
            }
        }

        [Test]
        public void SlotsLogicCoversEdgeOutcomesMinValueVelocityTexturePathsTitleAndShimmer()
        {
            // Mixed and triple outcomes across Aurochs, Attack, and Status reels.
            var aurochs2Fire = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, SlotsLogic.SymbolFire);
            Assert.AreEqual((16, 1, false, "Miss"), ((int)aurochs2Fire.Kind, (int)aurochs2Fire.Hits, aurochs2Fire.TripleMatch, aurochs2Fire.Label));

            var hit4 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit2);
            Assert.AreEqual((17, 4, false, "4 Hits"), ((int)hit4.Kind, (int)hit4.Hits, hit4.TripleMatch, hit4.Label));

            var hit5 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit1);
            Assert.AreEqual((17, 5, false, "5 Hits"), ((int)hit5.Kind, (int)hit5.Hits, hit5.TripleMatch, hit5.Label));

            var hit6 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1);
            Assert.AreEqual((17, 6, true, "6 Hits!"), ((int)hit6.Kind, (int)hit6.Hits, hit6.TripleMatch, hit6.Label));

            var hit12 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2);
            Assert.AreEqual((17, 12, true, "12 Hits!"), ((int)hit12.Kind, (int)hit12.Hits, hit12.TripleMatch, hit12.Label));

            var aurochs3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs);
            Assert.AreEqual((15, 1, true, "Aurochs Reels!"), ((int)aurochs3.Kind, (int)aurochs3.Hits, aurochs3.TripleMatch, aurochs3.Label));

            var skull3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolSkull, SlotsLogic.SymbolSkull, SlotsLogic.SymbolSkull);
            Assert.AreEqual((10, 1, true, "Bio / Sleep / Silence / Dark!"), ((int)skull3.Kind, (int)skull3.Hits, skull3.TripleMatch, skull3.Label));

            var hourglass3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolHourglass, SlotsLogic.SymbolHourglass, SlotsLogic.SymbolHourglass);
            Assert.AreEqual((12, 1, true, "Petrify!"), ((int)hourglass3.Kind, (int)hourglass3.Hits, hourglass3.TripleMatch, hourglass3.Label));

            var down3 = SlotsLogic.EvaluateOutcome(SlotsLogic.SymbolDown, SlotsLogic.SymbolDown, SlotsLogic.SymbolDown);
            Assert.AreEqual((14, 1, true, "Full Break!"), ((int)down3.Kind, (int)down3.Hits, down3.TripleMatch, down3.Label));

            // InterpolatePos must handle maxVel == int.MinValue without throwing OverflowException.
            float minVelPos = 0f;
            Assert.DoesNotThrow(() =>
            {
                minVelPos = SlotsLogic.InterpolatePos(0x0003_0000, 0x0002_d000, 8, int.MinValue, SlotsLogic.ReelSpinning, 0.5f);
            });
            Assert.AreEqual((float)0x0002_e800, minVelPos, 1f, "int.MinValue maxVel interpolates safely");
            Assert.AreEqual(0f, SlotsLogic.InterpolatePos(0x0001_0000, 0x0002_0000, 0, int.MinValue, SlotsLogic.ReelSpinning, 0.5f), 1e-6f);

            // TexturePath for 565 (tex1), 644 (tex1), all 691..698 (tex), and out-of-range sheetIndex.
            string[] sheetFiles = new string[]
            {
                "15072_19_0_0_128_64.dds.phyre",
                "15104_19_0_0_128_64.dds.phyre",
                "15136_19_0_0_128_64.dds.phyre",
            };
            int[] tex1MagicIds = new int[] { 565, 644 };
            for (int m = 0; m < tex1MagicIds.Length; m++)
            {
                int id = tex1MagicIds[m];
                for (int s = 0; s < sheetFiles.Length; s++)
                {
                    Assert.AreEqual(
                        $"ffx_data/gamedata/ps3data/magic/magic_{id:D4}/tex1/d3d11/{sheetFiles[s]}",
                        SlotsLogic.TexturePath(id, s),
                        $"magic {id} sheet {s}");
                }
            }
            for (int id = 691; id <= 698; id++)
            {
                for (int s = 0; s < sheetFiles.Length; s++)
                {
                    Assert.AreEqual(
                        $"ffx_data/gamedata/ps3data/magic/magic_{id:D4}/tex/d3d11/{sheetFiles[s]}",
                        SlotsLogic.TexturePath(id, s),
                        $"magic {id} sheet {s}");
                }
            }
            Assert.AreEqual(SlotsLogic.TexturePath(697, 0), SlotsLogic.TexturePath(697, -1), "negative sheetIndex clamps safely to sheet 0");
            Assert.AreEqual(SlotsLogic.TexturePath(697, 0), SlotsLogic.TexturePath(697, 3), "sheetIndex >= 3 clamps safely to sheet 0");

            // ReelTitle fallback & ShimmerPulse bounds [0..1].
            Assert.AreEqual("Slots", SlotsLogic.ReelTitle(4));
            Assert.AreEqual("Slots", SlotsLogic.ReelTitle(255));
            Assert.AreEqual("", SlotsLogic.SymbolName(SlotsLogic.SymbolCount));
            Assert.AreEqual("", SlotsLogic.SymbolShortTag(SlotsLogic.SymbolEmpty));

            sbyte[] shimmerSamples = new sbyte[] { sbyte.MinValue, -4, -3, -2, -1, 0, 1, 2, 3, 4, sbyte.MaxValue };
            for (int i = 0; i < shimmerSamples.Length; i++)
            {
                float p = SlotsLogic.ShimmerPulse(shimmerSamples[i]);
                Assert.GreaterOrEqual(p, 0f, $"shimmer {shimmerSamples[i]} >= 0");
                Assert.LessOrEqual(p, 1f, $"shimmer {shimmerSamples[i]} <= 1");
            }
            Assert.AreEqual(1f, SlotsLogic.ShimmerPulse(0), 1e-6f);
            Assert.AreEqual(0f, SlotsLogic.ShimmerPulse(-3), 1e-6f);
            Assert.AreEqual(0f, SlotsLogic.ShimmerPulse(3), 1e-6f);
            Assert.AreEqual(0f, SlotsLogic.ShimmerPulse(sbyte.MinValue), 1e-6f);
            Assert.AreEqual(SlotsLogic.ShimmerPulse(-2), SlotsLogic.ShimmerPulse(2), 1e-6f);
            Assert.AreEqual(SlotsLogic.ShimmerPulse(-1), SlotsLogic.ShimmerPulse(1), 1e-6f);
        }

        [Test]
        public void SlotsAtlasGlyphSlotsResamplingGuardsAndLifecycleWorkCleanly()
        {
            // Verify all 11 symbols 0..10 map to their exact verified (sheet, col, d3dRow) quadrants.
            var expectedSlots = new (int Sheet, int Col, int D3dRow)[]
            {
                (0, 0, 1), // 0: Fire
                (0, 1, 1), // 1: Ice
                (1, 0, 1), // 2: Water
                (2, 0, 0), // 3: Lightning
                (1, 0, 0), // 4: Miss
                (1, 1, 1), // 5: 1 Hit
                (2, 0, 1), // 6: 2 Hit
                (0, 1, 0), // 7: Skull
                (1, 1, 0), // 8: Hourglass
                (0, 0, 0), // 9: Down
                (2, 1, 0), // 10: Aurochs
            };
            for (int g = 0; g < expectedSlots.Length; g++)
            {
                Assert.IsTrue(SlotsAtlas.TryGetGlyphSlot(g, out int sheet, out int col, out int d3dRow), $"glyph {g} exists");
                Assert.AreEqual(expectedSlots[g], (sheet, col, d3dRow), $"glyph {g} slot");
                SlotsAtlas.SheetOrigin(sheet, out int sx0, out int sy0);
                Rect uv = SlotsAtlas.GlyphUv(g);
                Assert.GreaterOrEqual(uv.xMin, sx0 / (float)SlotsAtlas.AtlasWidth, $"glyph {g} uv inside sheet X min");
                Assert.LessOrEqual(uv.xMax, (sx0 + SlotsAtlas.SheetWidth) / (float)SlotsAtlas.AtlasWidth, $"glyph {g} uv inside sheet X max");
                Assert.GreaterOrEqual(uv.yMin, sy0 / (float)SlotsAtlas.AtlasHeight, $"glyph {g} uv inside sheet Y min");
                Assert.LessOrEqual(uv.yMax, (sy0 + SlotsAtlas.SheetHeight) / (float)SlotsAtlas.AtlasHeight, $"glyph {g} uv inside sheet Y max");
            }
            Assert.IsFalse(SlotsAtlas.TryGetGlyphSlot(-1, out _, out _, out _));
            Assert.IsFalse(SlotsAtlas.TryGetGlyphSlot(SlotsLogic.SymbolCount, out _, out _, out _));
            Assert.IsFalse(SlotsAtlas.TryGetGlyphSlot(255, out _, out _, out _));

            // PackSheet resamples a PS2-sized 128x64 source into the 256x128 quadrant with Y flip.
            var dst = new byte[SlotsAtlas.AtlasWidth * SlotsAtlas.AtlasHeight * 4];
            var smallSrc = new byte[128 * 64 * 4];
            // Top-left (srcX=0, srcY=0) -> RGBA (0x12, 0x34, 0x56, 0xff)
            smallSrc[0] = 0x12; smallSrc[1] = 0x34; smallSrc[2] = 0x56; smallSrc[3] = 0xff;
            // Bottom-right (srcX=127, srcY=63) -> RGBA (0xfe, 0xdc, 0xba, 0x98)
            int brSrc = (63 * 128 + 127) * 4;
            smallSrc[brSrc] = 0xfe; smallSrc[brSrc + 1] = 0xdc; smallSrc[brSrc + 2] = 0xba; smallSrc[brSrc + 3] = 0x98;

            SlotsAtlas.PackSheet(dst, 1, smallSrc, 128, 64);
            SlotsAtlas.SheetOrigin(1, out int slotX0, out int slotY0);
            int resampledTopLeft = ((slotY0 + 127) * SlotsAtlas.AtlasWidth + slotX0) * 4;
            int resampledTopLeftNext = ((slotY0 + 126) * SlotsAtlas.AtlasWidth + (slotX0 + 1)) * 4;
            Assert.AreEqual((0x12, 0x34, 0x56, 0xff), ((int)dst[resampledTopLeft], (int)dst[resampledTopLeft + 1], (int)dst[resampledTopLeft + 2], (int)dst[resampledTopLeft + 3]), "128x64 top-left resamples to slot top-left");
            Assert.AreEqual((0x12, 0x34, 0x56, 0xff), ((int)dst[resampledTopLeftNext], (int)dst[resampledTopLeftNext + 1], (int)dst[resampledTopLeftNext + 2], (int)dst[resampledTopLeftNext + 3]), "128x64 top-left doubles across 2x2 block");
            int resampledBotRight = (slotY0 * SlotsAtlas.AtlasWidth + (slotX0 + 255)) * 4;
            Assert.AreEqual((0xfe, 0xdc, 0xba, 0x98), ((int)dst[resampledBotRight], (int)dst[resampledBotRight + 1], (int)dst[resampledBotRight + 2], (int)dst[resampledBotRight + 3]), "128x64 bottom-right resamples to slot bottom-right");

            // Null, out-of-range, and undersized buffer guards must never throw or mutate dst.
            var guardedDst = new byte[SlotsAtlas.AtlasWidth * SlotsAtlas.AtlasHeight * 4];
            guardedDst[0] = 0x5a;
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(null, 0, smallSrc, 128, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, 0, null, 128, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, -1, smallSrc, 128, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, 3, smallSrc, 128, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, 0, smallSrc, 0, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, 0, smallSrc, 128, -1));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(new byte[16], 0, smallSrc, 128, 64));
            Assert.DoesNotThrow(() => SlotsAtlas.PackSheet(guardedDst, 0, new byte[16], 256, 128));
            Assert.AreEqual(0x5a, guardedDst[0], "guarded PackSheet calls leave dst untouched");

            // HasGlyph + SetForTest + Dispose lifecycle.
            var atlas = new SlotsAtlas();
            Texture2D tex = null;
            try
            {
                for (byte g = 0; g < SlotsLogic.SymbolCount; g++)
                    Assert.IsFalse(atlas.HasGlyph(g), $"unloaded HasGlyph({g}) is false");
                Assert.IsFalse(atlas.HasGlyph(SlotsLogic.SymbolCount));
                Assert.IsFalse(atlas.HasGlyph(255));

                tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                int v0 = atlas.Version;
                atlas.SetForTest(tex);
                Assert.IsTrue(atlas.Ready);
                Assert.AreSame(tex, atlas.Texture);
                Assert.Greater(atlas.Version, v0);
                for (byte g = 0; g < SlotsLogic.SymbolCount; g++)
                    Assert.IsTrue(atlas.HasGlyph(g), $"loaded HasGlyph({g}) is true");
                Assert.IsFalse(atlas.HasGlyph(SlotsLogic.SymbolCount));
                Assert.IsFalse(atlas.HasGlyph(255));

                // EnsureLoading must never overwrite an externally bound test atlas.
                int vBeforeLoad = atlas.Version;
                atlas.EnsureLoading(698);
                Assert.IsFalse(atlas.Poll());
                Assert.AreSame(tex, atlas.Texture);
                Assert.AreEqual(vBeforeLoad, atlas.Version);

                // SetForTest(null) clears state without destroying external texture.
                atlas.SetForTest(null);
                Assert.IsFalse(atlas.Ready);
                Assert.IsNull(atlas.Texture);
                Assert.IsFalse(atlas.HasGlyph(0));
                Assert.IsTrue(tex != null);

                // Re-bind then Dispose.
                atlas.SetForTest(tex);
                int vBeforeDispose = atlas.Version;
                atlas.Dispose();
                Assert.IsFalse(atlas.Ready);
                Assert.IsNull(atlas.Texture);
                Assert.Greater(atlas.Version, vBeforeDispose);
                Assert.IsFalse(atlas.HasGlyph(0));
                Assert.IsTrue(tex != null, "Dispose must not destroy an external test texture");
            }
            finally
            {
                atlas.Dispose();
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void SlotsViewCoversAttackStatusAurochsTimeoutUrgencyRoundResetAndClassic()
        {
            var root = new VisualElement();
            var view = new SlotsView(root, classic: false);
            var w = new OverdriveWindow();
            var timeLabel = view.Root.Q<Label>(className: "od-time");
            var outcomeLabel = view.Root.Q<Label>(className: "od-slots-outcome");
            Assert.IsNotNull(timeLabel);
            Assert.IsNotNull(outcomeLabel);

            ReelSpec[] StoppedReels(byte s0, byte s1, byte s2, sbyte sh0 = 0, sbyte sh1 = 0, sbyte sh2 = 0)
            {
                return new ReelSpec[]
                {
                    new ReelSpec(0, 0, 0, SlotsLogic.ReelStopped, new byte[] { s0, s0, s0, s0 }, shimmer: sh0, centerSymbol: s0),
                    new ReelSpec(0, 0, 0, SlotsLogic.ReelStopped, new byte[] { s1, s1, s1, s1 }, shimmer: sh1, centerSymbol: s1),
                    new ReelSpec(0, 0, 0, SlotsLogic.ReelStopped, new byte[] { s2, s2, s2, s2 }, shimmer: sh2, centerSymbol: s2),
                };
            }

            try
            {
                // ---- Attack Reels: 12 Hits!, 6 Hits!, mixed 3 Hits, Miss ----
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAttack,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 1,
                    reels: StoppedReels(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit2),
                    update: 300u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Attack Reels", view.TitleShown);
                Assert.AreEqual("GOOD!  12 Hits!", view.OutcomeShown);
                Assert.AreEqual("3-of-a-kind bonus!", view.HintShown);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));
                Assert.IsTrue(outcomeLabel.ClassListContains("od-slots-outcome-good"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAttack,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 1,
                    reels: StoppedReels(SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1, SlotsLogic.SymbolHit1),
                    update: 301u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("GOOD!  6 Hits!", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAttack,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolHit2, SlotsLogic.SymbolHit1, SlotsLogic.SymbolMiss),
                    update: 302u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("3 Hits", view.OutcomeShown);
                Assert.AreEqual("All reels locked", view.HintShown);
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAttack,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolMiss, SlotsLogic.SymbolMiss, SlotsLogic.SymbolMiss),
                    update: 303u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Miss", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsTrue(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                // ---- Status Reels: 3x, 2x, Miss ----
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelStatus,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 1,
                    reels: StoppedReels(SlotsLogic.SymbolSkull, SlotsLogic.SymbolSkull, SlotsLogic.SymbolSkull),
                    update: 310u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Status Reels", view.TitleShown);
                Assert.AreEqual("GOOD!  Bio / Sleep / Silence / Dark!", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelStatus,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolHourglass, SlotsLogic.SymbolHourglass, SlotsLogic.SymbolSkull),
                    update: 311u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Petrify (2×)", view.OutcomeShown);
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelStatus,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolSkull, SlotsLogic.SymbolHourglass, SlotsLogic.SymbolDown),
                    update: 312u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Miss", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));

                // ---- Aurochs Reels: 3x Aurochs with shimmer, 2x Aurochs + Fire -> Miss ----
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAurochs,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 1,
                    reels: StoppedReels(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, sh0: -3, sh1: 0, sh2: 3),
                    update: 320u), OverdriveWindow.Bytes);
                view.Render(w);
                view.Place(0.5f);
                Assert.AreEqual("Aurochs Reels", view.TitleShown);
                Assert.AreEqual("GOOD!  Aurochs Reels!", view.OutcomeShown);
                Assert.AreEqual("3-of-a-kind bonus!", view.HintShown);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelAurochs,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolAurochs, SlotsLogic.SymbolAurochs, SlotsLogic.SymbolFire),
                    update: 321u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual("Miss", view.OutcomeShown);
                Assert.IsTrue(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));

                // ---- Timeout: stoppedCount < 3 and stoppedCount == 3 -> "Time's up" ----
                var partialReels = new ReelSpec[]
                {
                    new ReelSpec(0, 0, 0, SlotsLogic.ReelStopped, DefaultElementStrips[0], centerSymbol: SlotsLogic.SymbolFire),
                    new ReelSpec(0x0002_0000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[1]),
                    new ReelSpec(0x0001_0000, SlotsLogic.DefaultMaxVel, 0, SlotsLogic.ReelSpinning, DefaultElementStrips[2]),
                };
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 1,
                    matched: 0,
                    reels: partialReels,
                    update: 330u,
                    timer: 2,
                    limit: 20f,
                    left: 0f,
                    shown: 0f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual(1, view.StoppedCountShown);
                Assert.AreEqual("Time's up", view.HintShown);

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolFire, SlotsLogic.SymbolIce, SlotsLogic.SymbolWater),
                    update: 331u,
                    timer: 2,
                    limit: 20f,
                    left: 0f,
                    shown: 0f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.AreEqual(3, view.StoppedCountShown);
                Assert.AreEqual("Time's up", view.HintShown);

                // ---- Timer urgency classes: normal (>= 5s), od-time-warn (< 5s), od-time-crit (< 2s) ----
                w.Parse(SlotsRecord(
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 0,
                    update: 340u,
                    timer: 2,
                    limit: 20f,
                    left: 10.0f,
                    shown: 10.0f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsFalse(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-crit"));

                w.Parse(SlotsRecord(
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 0,
                    update: 341u,
                    timer: 2,
                    limit: 20f,
                    left: 4.5f,
                    shown: 4.5f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsTrue(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-crit"));

                w.Parse(SlotsRecord(
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 0,
                    update: 342u,
                    timer: 2,
                    limit: 20f,
                    left: 1.5f,
                    shown: 1.5f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsFalse(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsTrue(timeLabel.ClassListContains("od-time-crit"));

                // ---- Round-1 -> SlotsDone -> Round-2 reset clears every hit/miss/timer/outcome class ----
                // First verify ResetShownState clears active od-time-crit directly on transition to SlotsDone.
                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsDone, spinVisible: 1, update: 343u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsFalse(view.Visible);
                Assert.IsFalse(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-crit"));

                // Now Round-1 ResultHold with .od-hit + .od-slots-outcome-good -> SlotsDone -> Round-2 SlotsSpinning.
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 1,
                    reels: StoppedReels(SlotsLogic.SymbolFire, SlotsLogic.SymbolFire, SlotsLogic.SymbolFire),
                    update: 350u,
                    timer: 2,
                    limit: 20f,
                    left: 1.2f,
                    shown: 1.2f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsTrue(view.Root.ClassListContains("od-hit"));
                Assert.IsTrue(outcomeLabel.ClassListContains("od-slots-outcome-good"));

                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsDone, spinVisible: 1, update: 351u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsFalse(view.Visible);
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-crit"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-good"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 0,
                    matched: 0,
                    update: 360u,
                    timer: 2,
                    limit: 20f,
                    left: 19.0f,
                    shown: 19.0f), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsTrue(view.Visible);
                Assert.IsFalse(view.Root.ClassListContains("od-hit"));
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-warn"));
                Assert.IsFalse(timeLabel.ClassListContains("od-time-crit"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-good"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                // Also verify Miss round -> SlotsDone -> Round-2 clears .od-missed and .od-slots-outcome-miss.
                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsResultHold,
                    activeReel: 3,
                    matched: 0,
                    reels: StoppedReels(SlotsLogic.SymbolFire, SlotsLogic.SymbolIce, SlotsLogic.SymbolWater),
                    update: 370u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsTrue(view.Root.ClassListContains("od-missed"));
                Assert.IsTrue(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                w.Parse(SlotsRecord(state: OverdriveWindow.SlotsDone, spinVisible: 1, update: 371u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsFalse(view.Visible);
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                w.Parse(SlotsRecord(
                    reelKind: SlotsLogic.ReelElement,
                    state: OverdriveWindow.SlotsSpinning,
                    activeReel: 0,
                    matched: 0,
                    update: 380u), OverdriveWindow.Bytes);
                view.Render(w);
                Assert.IsTrue(view.Visible);
                Assert.IsFalse(view.Root.ClassListContains("od-missed"));
                Assert.IsFalse(outcomeLabel.ClassListContains("od-slots-outcome-miss"));

                // ---- Classic toggle live ----
                Assert.IsFalse(view.IsClassic);
                Assert.IsFalse(view.Root.ClassListContains("od-classic"));
                view.SetClassic(true);
                Assert.IsTrue(view.IsClassic);
                Assert.IsTrue(view.Root.ClassListContains("od-classic"));
                view.SetClassic(false);
                Assert.IsFalse(view.IsClassic);
                Assert.IsFalse(view.Root.ClassListContains("od-classic"));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void BushidoPromptsFollowAPadConnectedMidWindow()
        {
            var bytes = Bushido(state: 4, done: 0);
            BitConverter.GetBytes((ushort)0x0020).CopyTo(bytes, 48); // circle, then the three that Bushido wrote
            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(bytes, OverdriveWindow.Bytes));
            var view = new BushidoView(new VisualElement(), classic: false);
            int version = FFXU.Runtime.UI.Text.ButtonGlyphs.Version;
            var keyboard = new BushidoView.PromptClock(-1, 3, padPressed: false, keyPressed: false, playStation: false,
                FFXU.Runtime.UI.Text.PromptDevice.Keyboard);
            view.RenderForTest(w, keyboard);
            string key = FFXU.Runtime.UI.Text.ButtonGlyphs.Label(FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.Keyboard);
            Assert.AreEqual(key, view.KeyText(0));

            // a pad connected after the window opened: Version does not move, the prompts must
            var pad = new BushidoView.PromptClock(9, 3, false, false, playStation: false, FFXU.Runtime.UI.Text.PromptDevice.Keyboard);
            view.RenderForTest(w, pad);
            Assert.AreEqual(version, FFXU.Runtime.UI.Text.ButtonGlyphs.Version, "connecting a pad does not bump Version");
            Assert.AreEqual(FFXU.Runtime.UI.Text.ButtonGlyphs.Label(FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.Xbox), view.KeyText(0));

            view.RenderForTest(w, pad);
            Assert.AreEqual(FFXU.Runtime.UI.Text.ButtonGlyphs.Label(FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.Xbox), view.KeyText(0),
                "a steady frame does not rebuild");

            // back to the keyboard on a press this frame, still before Observe would bump Version
            var back = new BushidoView.PromptClock(9, 3, false, keyPressed: true, false, FFXU.Runtime.UI.Text.PromptDevice.Xbox);
            view.RenderForTest(w, back);
            Assert.AreEqual(key, view.KeyText(0));
            Assert.AreEqual(version, FFXU.Runtime.UI.Text.ButtonGlyphs.Version);

            var station = new BushidoView.PromptClock(4, 3, padPressed: true, keyPressed: false, playStation: true,
                FFXU.Runtime.UI.Text.PromptDevice.Keyboard);
            view.RenderForTest(w, station);
            Assert.AreEqual(FFXU.Runtime.UI.Text.ButtonGlyphs.Label(FFXU.Runtime.UI.Text.GameButton.Circle, FFXU.Runtime.UI.Text.PromptDevice.PlayStation), view.KeyText(0));
        }
    }
}
