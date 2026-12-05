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
        /// <summary>An "FXOD" record (native/include/ffx_unity_battle.h): ffx-rust's replay at 1280x720, level 0.</summary>
        private static byte[] Record(short state = 4, short marker = 129, short step = 11, byte result = 0, byte kind = 1)
        {
            var b = new byte[128];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'O'; b[3] = (byte)'D';
            BitConverter.GetBytes((ushort)2).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)128).CopyTo(b, 6);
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

        [Test]
        public void TheSwordplayRecordIsReadAsTheGameKeepsIt()
        {
            var w = new OverdriveWindow();
            Assert.IsTrue(w.Parse(Record(), 128));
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
            Assert.IsFalse(w.Parse(bad, 128));
            Assert.IsFalse(w.Open);
            Assert.IsFalse(w.Parse(Record(), 64), "short (a version 1 record)");
            var later = Record();
            BitConverter.GetBytes((ushort)3).CopyTo(later, 4);
            Assert.IsFalse(w.Parse(later, 128), "a version this reader doesn't know");
            Assert.IsTrue(w.Parse(Record(kind: 0), 128));
            Assert.IsFalse(w.Open, "kind 0: none runs");
        }

        [Test]
        public void TheZoneIsTheGamesInclusiveTest()
        {
            var w = new OverdriveWindow();
            w.Parse(Record(), 128);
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
            Assert.IsTrue(w.Parse(Bushido(), 128));
            Assert.AreEqual((OverdriveWindow.Bushido, 4, 2), (w.Kind, w.ButtonCount, w.ButtonsDone));
            Assert.AreEqual("↓←↑→", string.Concat(OverdriveWindow.ButtonName(w.Buttons[0]), OverdriveWindow.ButtonName(w.Buttons[1]),
                OverdriveWindow.ButtonName(w.Buttons[2]), OverdriveWindow.ButtonName(w.Buttons[3])));
            Assert.AreEqual((0xd0, 0xcb, 0xc8, 0xcd), (OverdriveWindow.KeyOf(w.Buttons[0]), OverdriveWindow.KeyOf(w.Buttons[1]),
                OverdriveWindow.KeyOf(w.Buttons[2]), OverdriveWindow.KeyOf(w.Buttons[3])));
            var view = new BushidoView(new VisualElement(), classic: false);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            Assert.AreEqual((4, 2), (view.CountShown, view.DoneShown));
            w.Parse(Bushido(state: 4, done: 0), 128);
            view.Render(w);
            Assert.AreEqual(0, view.DoneShown, "a wrong press sends the player back to the start");
            w.Parse(Bushido(state: 6, done: 4, result: 1), 128);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(kind: OverdriveWindow.Swordplay), 128);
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
            Assert.IsTrue(w.Parse(b, 128));
            Assert.AreEqual((120, 480, 9, 5, 2, false), ((int)w.Gauge, (int)w.GaugeWidth, w.Presses, w.Level, w.DirCount, w.Stick));
            var view = new FuryView(new VisualElement(), classic: true);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            Assert.AreEqual(5, view.LevelShown);
            Assert.AreEqual(.25f, view.FillShown, 1e-5f);
            Assert.IsTrue(view.Root.ClassListContains("od-classic"));
            BitConverter.GetBytes((short)9).CopyTo(b, 14);
            w.Parse(b, 128);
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
            w.Parse(Record(), 128);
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
            w.Parse(bad, 128);
            Assert.AreEqual(0, w.ShownHundredths, "a broken time shows 0.00");
        }

        [Test]
        public void AStaleResultIsNotAHitBeforeTheWindowScores()
        {
            // a result byte of 1 before the window has scored (state 5) is not a hit: only state 5 and on say so
            var view = new SwordplayView(new VisualElement(), classic: false);
            var w = new OverdriveWindow();
            w.Parse(Record(state: 4, result: 1), 128);
            view.Render(w);
            Assert.IsFalse(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(state: 7), 128);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-missed"));
            w.Parse(Record(state: 9), 128);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-missed"), "time up stays shown to the window's last frame");
        }

        [Test]
        public void TheBarIsShownWhileTheGameRunsItAndSaysHit()
        {
            var root = new VisualElement();
            var view = new SwordplayView(root, classic: false);
            var w = new OverdriveWindow();
            w.Parse(Record(state: 2), 128);
            view.Render(w);
            Assert.IsFalse(view.Visible, "state 2: the game's scene still opening");
            w.Parse(Record(state: 4, marker: 250), 128);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            view.Place(1f);
            Assert.AreEqual(w.Along(250), view.MarkerShown, 1e-5f);
            Assert.AreEqual(w.Along(243), view.ZoneFrom, 1e-5f);
            Assert.AreEqual(w.Along(268), view.ZoneTo, 1e-5f);
            w.Parse(Record(state: 6, marker: 250, result: 1), 128);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(state: 0), 128);
            view.Render(w);
            Assert.IsFalse(view.Visible, "closed");
            var classic = new SwordplayView(root, classic: true);
            Assert.IsTrue(classic.Root.ClassListContains("od-classic"));
        }
    }
}
