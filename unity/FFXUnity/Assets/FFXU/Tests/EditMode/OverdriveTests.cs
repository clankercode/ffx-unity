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
            var b = new byte[64];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'O'; b[3] = (byte)'D';
            BitConverter.GetBytes((ushort)1).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)64).CopyTo(b, 6);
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
            Assert.IsTrue(w.Parse(Record(), 64));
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
            Assert.IsFalse(w.Parse(bad, 64));
            Assert.IsFalse(w.Open);
            Assert.IsFalse(w.Parse(Record(), 40), "short");
            var later = Record();
            BitConverter.GetBytes((ushort)2).CopyTo(later, 4);
            Assert.IsFalse(w.Parse(later, 64), "a version this reader doesn't know");
            Assert.IsTrue(w.Parse(Record(kind: 0), 64));
            Assert.IsFalse(w.Open, "kind 0: none runs");
        }

        [Test]
        public void TheZoneIsTheGamesInclusiveTest()
        {
            var w = new OverdriveWindow();
            w.Parse(Record(), 64);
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

        [Test]
        public void TheBarIsShownWhileTheGameRunsItAndSaysHit()
        {
            var root = new VisualElement();
            var view = new SwordplayView(root, classic: false);
            var w = new OverdriveWindow();
            w.Parse(Record(state: 2), 64);
            view.Render(w);
            Assert.IsFalse(view.Visible, "state 2: the game's scene still opening");
            w.Parse(Record(state: 4, marker: 250), 64);
            view.Render(w);
            Assert.IsTrue(view.Visible);
            view.Place(1f);
            Assert.AreEqual(w.Along(250), view.MarkerShown, 1e-5f);
            Assert.AreEqual(w.Along(243), view.ZoneFrom, 1e-5f);
            Assert.AreEqual(w.Along(268), view.ZoneTo, 1e-5f);
            w.Parse(Record(state: 6, marker: 250, result: 1), 64);
            view.Render(w);
            Assert.IsTrue(view.Root.ClassListContains("od-hit"));
            w.Parse(Record(state: 0), 64);
            view.Render(w);
            Assert.IsFalse(view.Visible, "closed");
            var classic = new SwordplayView(root, classic: true);
            Assert.IsTrue(classic.Root.ClassListContains("od-classic"));
        }
    }
}
