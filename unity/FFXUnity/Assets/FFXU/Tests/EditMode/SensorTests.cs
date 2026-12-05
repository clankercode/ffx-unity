using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B48: Sensor and Scan (Libra) native wire decoding, rules, and formatting.</summary>
    public sealed class SensorTests
    {
        private static byte[] BuildRecord(
            uint update = 100,
            byte flags = SensorState.FlagInBattle | SensorState.FlagPartySensor | SensorState.FlagShowInfo | SensorState.FlagShowHelp | SensorState.FlagHelpEnabled,
            byte targetActor = 20,
            int targetHp = 1400,
            int targetMaxHp = 1800,
            byte targetWeak = SensorState.ElemFire | SensorState.ElemIce,
            byte targetAbsorb = SensorState.ElemLightning,
            byte targetImmune = SensorState.ElemWater,
            byte targetHalf = 0,
            byte[] targetHelp = null,
            byte[][] targetStatuses = null,
            byte scanActor = 0xff,
            short scanState = 0,
            int scanHp = 0,
            int scanMaxHp = 0,
            byte scanStr = 0,
            byte scanMag = 0,
            byte scanWeak = 0,
            byte scanAbsorb = 0,
            byte scanImmune = 0,
            byte scanHalf = 0,
            byte[] scanName = null,
            byte[] scanHelp = null,
            byte[][] scanImmunities = null)
        {
            targetHelp = targetHelp ?? Array.Empty<byte>();
            targetStatuses = targetStatuses ?? Array.Empty<byte[]>();
            scanName = scanName ?? Array.Empty<byte>();
            scanHelp = scanHelp ?? Array.Empty<byte>();
            scanImmunities = scanImmunities ?? Array.Empty<byte[]>();

            var buf = new List<byte>(SensorState.HeaderBytes + 64);
            var hdr = new byte[SensorState.HeaderBytes];
            BitConverter.GetBytes(SensorState.Magic).CopyTo(hdr, 0);
            BitConverter.GetBytes((ushort)SensorState.SupportedVersion).CopyTo(hdr, 4);
            BitConverter.GetBytes((ushort)SensorState.HeaderBytes).CopyTo(hdr, 6);
            BitConverter.GetBytes(update).CopyTo(hdr, 8);
            hdr[12] = flags;
            hdr[13] = targetActor;
            hdr[14] = targetWeak;
            hdr[15] = targetAbsorb;
            hdr[16] = targetImmune;
            hdr[17] = targetHalf;
            BitConverter.GetBytes((ushort)targetHelp.Length).CopyTo(hdr, 18);
            BitConverter.GetBytes(targetHp).CopyTo(hdr, 20);
            BitConverter.GetBytes(targetMaxHp).CopyTo(hdr, 24);
            hdr[28] = (byte)targetStatuses.Length;
            hdr[29] = scanActor;
            BitConverter.GetBytes(scanState).CopyTo(hdr, 30);
            BitConverter.GetBytes(scanHp).CopyTo(hdr, 32);
            BitConverter.GetBytes(scanMaxHp).CopyTo(hdr, 36);
            hdr[40] = scanStr;
            hdr[41] = scanMag;
            hdr[42] = scanWeak;
            hdr[43] = scanAbsorb;
            hdr[44] = scanImmune;
            hdr[45] = scanHalf;
            hdr[46] = (byte)scanName.Length;
            hdr[47] = (byte)scanImmunities.Length;
            BitConverter.GetBytes((ushort)scanHelp.Length).CopyTo(hdr, 48);
            buf.AddRange(hdr);

            buf.AddRange(targetHelp);
            for (int i = 0; i < targetStatuses.Length; i++)
            {
                buf.Add((byte)targetStatuses[i].Length);
                buf.AddRange(targetStatuses[i]);
            }
            buf.AddRange(scanName);
            buf.AddRange(scanHelp);
            for (int i = 0; i < scanImmunities.Length; i++)
            {
                buf.Add((byte)scanImmunities[i].Length);
                buf.AddRange(scanImmunities[i]);
            }
            return buf.ToArray();
        }

        [Test]
        public void SensorAimingRecordParsesAndShowsHpOnlyForAimedFiend()
        {
            var raw = BuildRecord(
                targetHelp: new byte[] { 0x61, 0x62, 0x63 },
                targetStatuses: new[] { new byte[] { 0x50, 0x51 } });
            var st = new SensorState();
            Assert.IsTrue(st.Parse(raw, raw.Length));
            Assert.IsTrue(st.InBattle);
            Assert.IsTrue(st.PartySensor);
            Assert.IsTrue(st.ShowInfo);
            Assert.IsTrue(st.ShowHelp);
            Assert.AreEqual(20, st.TargetActor);
            Assert.AreEqual((1400, 1800), (st.TargetHp, st.TargetMaxHp));
            Assert.AreEqual(3, st.TargetHelp.Length);
            Assert.AreEqual(1, st.TargetStatuses.Count);

            Assert.AreEqual("HP 1400 / 1800", SensorModel.TargetHpText(st, 20));
            Assert.AreEqual("", SensorModel.TargetHpText(st, 21), "only the aimed fiend gets HP");
            Assert.AreEqual("", SensorModel.TargetHpText(st, 0), "party members never get fiend HP");
        }

        [Test]
        public void HiddenOrNoSensorShowsNoHp()
        {
            var noSensor = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagHelpEnabled,
                targetHp: 0,
                targetMaxHp: 0,
                targetWeak: 0,
                targetAbsorb: 0,
                targetImmune: 0);
            var st = new SensorState();
            Assert.IsTrue(st.Parse(noSensor, noSensor.Length));
            Assert.IsFalse(st.ShowInfo);
            Assert.IsFalse(st.ShowHelp);
            Assert.AreEqual("", SensorModel.TargetHpText(st, 20));

            var hiddenFiend = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagPartySensor | SensorState.FlagTargetHidden | SensorState.FlagShowHelp | SensorState.FlagHelpEnabled,
                targetHp: 0,
                targetMaxHp: 0);
            Assert.IsTrue(st.Parse(hiddenFiend, hiddenFiend.Length));
            Assert.IsTrue(st.TargetHidden);
            Assert.IsFalse(st.ShowInfo);
            Assert.AreEqual("", SensorModel.TargetHpText(st, 20));
        }

        [Test]
        public void ScannedFiendRevealsHpEvenWithoutPartySensor()
        {
            var scanned = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagTargetScanned | SensorState.FlagShowInfo | SensorState.FlagShowHelp | SensorState.FlagHelpEnabled,
                targetHp: 900,
                targetMaxHp: 1800);
            var st = new SensorState();
            Assert.IsTrue(st.Parse(scanned, scanned.Length));
            Assert.IsFalse(st.PartySensor);
            Assert.IsTrue(st.TargetScanned);
            Assert.IsTrue(st.ShowInfo);
            Assert.AreEqual("HP 900 / 1800", SensorModel.TargetHpText(st, 20));
        }

        [Test]
        public void ScanPopupParsesFullStatsAndImmunities()
        {
            var raw = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagScanOpen,
                targetActor: 0xff,
                targetHp: 0,
                targetMaxHp: 0,
                targetWeak: 0,
                targetAbsorb: 0,
                targetImmune: 0,
                scanActor: 20,
                scanState: 4,
                scanHp: 1400,
                scanMaxHp: 1800,
                scanStr: 18,
                scanMag: 12,
                scanWeak: SensorState.ElemFire,
                scanAbsorb: SensorState.ElemWater,
                scanImmune: SensorState.ElemIce,
                scanHalf: SensorState.ElemLightning,
                scanName: new byte[] { 0x56, 0x70 },
                scanHelp: new byte[] { 0x71, 0x72, 0x73 },
                scanImmunities: new[] { new byte[] { 0x41, 0x42 }, new byte[] { 0x43 } });
            var st = new SensorState();
            Assert.IsTrue(st.Parse(raw, raw.Length));
            Assert.IsTrue(st.ScanOpen);
            Assert.AreEqual((20, (short)4), (st.ScanActor, st.ScanState));
            Assert.AreEqual((1400, 1800, (byte)18, (byte)12), (st.ScanHp, st.ScanMaxHp, st.ScanStr, st.ScanMag));
            Assert.AreEqual(2, st.ScanName.Length);
            Assert.AreEqual(3, st.ScanHelp.Length);
            Assert.AreEqual(2, st.ScanImmunities.Count);
        }

        [Test]
        public void InvalidBuffersClearStateAndUnchangedStringsReuseArrays()
        {
            var raw = BuildRecord(targetHelp: new byte[] { 0x61, 0x62 });
            var st = new SensorState();
            Assert.IsTrue(st.Parse(raw, raw.Length));
            var firstHelp = st.TargetHelp;
            Assert.IsTrue(st.Parse(raw, raw.Length));
            Assert.AreSame(firstHelp, st.TargetHelp, "steady frames reuse unchanged byte arrays");

            var bad = (byte[])raw.Clone();
            bad[0] = (byte)'X';
            Assert.IsFalse(st.Parse(bad, bad.Length));
            Assert.IsFalse(st.InBattle);
            Assert.IsFalse(st.ShowInfo);
            Assert.AreEqual(0, st.TargetHelp.Length);

            var future = (byte[])raw.Clone();
            BitConverter.GetBytes((ushort)2).CopyTo(future, 4);
            Assert.IsFalse(st.Parse(future, future.Length), "unknown version rejected");
            Assert.IsFalse(st.Parse(raw, 20), "short buffer rejected");
        }

        [Test]
        public void ElementFormattingCoversAllFourElementsAndAffinities()
        {
            Assert.AreEqual("", SensorModel.FormatElements(0));
            Assert.AreEqual("Fire, Ice", SensorModel.FormatElements(SensorState.ElemFire | SensorState.ElemIce));
            Assert.AreEqual("Fire, Ice, Lightning, Water", SensorModel.FormatElements(0x0f));
            Assert.AreEqual("", SensorModel.FormatAffinitySummary(0, 0, 0, 0));
            Assert.AreEqual(
                "Weak: Fire  ·  Absorb: Water  ·  Half: Lightning",
                SensorModel.FormatAffinitySummary(SensorState.ElemFire, SensorState.ElemWater, 0, SensorState.ElemLightning));
        }

        [Test]
        public void CommandHelpComesBackAfterAnAimThatShowedNothing()
        {
            // review fix: an aim without Sensor hid the help label, and leaving the aim left it hidden (the "nothing"
            // key matched the "already cleared" one), so the command help never showed again in that battle
            var safe = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(safe, helpBox, helpLabel, false);
            var text = new FFXU.Runtime.UI.UiText();
            var none = BuildRecord(flags: SensorState.FlagInBattle | SensorState.FlagHelpEnabled, targetHp: 0, targetMaxHp: 0,
                targetWeak: 0, targetAbsorb: 0, targetImmune: 0);
            var st = new SensorState();
            Assert.IsTrue(st.Parse(none, none.Length));

            view.ClearTargetHelp(); // the command menu first
            Assert.IsFalse(view.RenderTargetHelp(text, st), "nothing to show without Sensor");
            Assert.AreEqual(DisplayStyle.None, helpLabel.style.display.value, "an empty aim hides the label");
            view.ClearTargetHelp(); // back to the commands
            Assert.AreEqual(DisplayStyle.Flex, helpLabel.style.display.value, "the command help label shows again");

            // and the same after an aim that did show something
            var shown = BuildRecord();
            Assert.IsTrue(st.Parse(shown, shown.Length));
            Assert.IsTrue(view.RenderTargetHelp(text, st));
            Assert.IsTrue(helpBox.ClassListContains("battle-help-sensor"));
            view.ClearTargetHelp();
            Assert.AreEqual(DisplayStyle.Flex, helpLabel.style.display.value);
            Assert.IsFalse(helpBox.ClassListContains("battle-help-sensor"));
            Assert.AreEqual("", view.ShownMeta);
        }

        [Test]
        public void SensorViewAppliesClassicLookClassesCleanly()
        {
            var safe = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);

            var remastered = new SensorView(safe, helpBox, helpLabel, false);
            Assert.IsFalse(helpBox.ClassListContains("sensor-classic"));
            Assert.IsFalse(remastered.ScanPanel.ClassListContains("scan-classic"));

            var helpBoxClassic = new VisualElement();
            var helpLabelClassic = new Label();
            helpBoxClassic.Add(helpLabelClassic);
            var classic = new SensorView(safe, helpBoxClassic, helpLabelClassic, true);
            Assert.IsTrue(helpBoxClassic.ClassListContains("sensor-classic"));
            Assert.IsTrue(classic.ScanPanel.ClassListContains("scan-classic"));
        }
    }
}
