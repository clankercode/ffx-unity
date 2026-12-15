using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B48: Sensor and Scan (Libra) native wire decoding, rules, and formatting; lane B319: the overkill line.</summary>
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
            int targetOverkill = 0,
            int scanOverkill = 0,
            byte flags2 = 0,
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
            // lane B319: the header's last two words and its second flags byte
            BitConverter.GetBytes(targetOverkill).CopyTo(hdr, 52);
            BitConverter.GetBytes(scanOverkill).CopyTo(hdr, 56);
            hdr[60] = flags2;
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

        [Test]
        public void AlwaysSensorDefaultsOffPersistsAndRespectsCommandLineOverride()
        {
            var defaults = new UserSettings();
            Assert.That(defaults.AlwaysSensor, Is.False, "Always-on Sensor defaults to Off");
            Assert.That(AlwaysSensor.IsEnabled(defaults.AlwaysSensor, null), Is.False);
            Assert.That(AlwaysSensor.Label(false), Is.EqualTo("Off"));
            Assert.That(AlwaysSensor.Label(true), Is.EqualTo("Always on"));

            var cliOn = defaults.WithOverrides(name => name == "always-sensor" ? "on" : null, _ => false);
            Assert.That(cliOn.AlwaysSensor, Is.True, "--always-sensor=on overrides default Off");

            var cliFlag = defaults.WithOverrides(_ => null, name => name == "always-sensor");
            Assert.That(cliFlag.AlwaysSensor, Is.True, "bare --always-sensor flag enables Always on");

            var savedOn = new UserSettings { AlwaysSensor = true };
            var cliOff = savedOn.WithOverrides(name => name == "always-sensor" ? "off" : null, _ => false);
            Assert.That(cliOff.AlwaysSensor, Is.False, "--always-sensor=off overrides saved Always on");

            var cliArgWinsOverFlag = savedOn.WithOverrides(
                name => name == "always-sensor" ? "off" : null,
                name => name == "always-sensor");
            Assert.That(cliArgWinsOverFlag.AlwaysSensor, Is.False,
                "explicit --always-sensor=off takes precedence over bare flag");

            var cliInvalid = savedOn.WithOverrides(name => name == "always-sensor" ? "bogus" : null, _ => false);
            Assert.That(cliInvalid.AlwaysSensor, Is.True, "unknown --always-sensor value keeps saved setting");

            Assert.That(AlwaysSensor.Parse(" ON "), Is.True);
            Assert.That(AlwaysSensor.Parse("true"), Is.True);
            Assert.That(AlwaysSensor.Parse("1"), Is.True);
            Assert.That(AlwaysSensor.Parse("OFF"), Is.False);
            Assert.That(AlwaysSensor.Parse("false"), Is.False);
            Assert.That(AlwaysSensor.Parse("0"), Is.False);
            Assert.That(AlwaysSensor.Parse(null), Is.Null);
            Assert.That(AlwaysSensor.Parse("invalid"), Is.Null);

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-always-sensor-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                savedOn.Save(dir);
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.AlwaysSensor, Is.True, "AlwaysSensor=true persists through Save/Load");

                var savedOff = new UserSettings { AlwaysSensor = false };
                savedOff.Save(dir);
                var loadedOff = UserSettings.Load(dir);
                Assert.That(loadedOff.AlwaysSensor, Is.False, "AlwaysSensor=false persists through Save/Load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GamePageHasSensorRowThatTogglesAndRespectsCommandLine()
        {
            bool savedBefore = UserSettings.Current.AlwaysSensor;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.AlwaysSensor = false;
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                host = new GameObject("Always sensor options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "AP share", out _), Is.True,
                    "Settings › Game has AP share beside Sensor");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string initial), Is.True,
                    "Settings › Game has the Sensor row");
                Assert.That(initial, Does.Contain("Off"));
                Assert.That(initial, Does.Not.Contain("(command line)"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Sensor", out _, out bool initialGreyed), Is.True);
                Assert.That(initialGreyed, Is.False, "unpinned Sensor row is not greyed");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1), Is.True);
                Assert.That(UserSettings.Current.AlwaysSensor, Is.True, "stepping switches saved setting to Always on");
                if (!AlwaysSensor.Forced.HasValue)
                    Assert.That(AlwaysSensor.Active, Is.True, "AlwaysSensor.Active tracks UserSettings.Current live");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string afterOn), Is.True);
                Assert.That(afterOn, Does.Contain("Always on"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1), Is.True);
                Assert.That(UserSettings.Current.AlwaysSensor, Is.False, "stepping again switches back to Off");
                if (!AlwaysSensor.Forced.HasValue)
                    Assert.That(AlwaysSensor.Active, Is.False, "AlwaysSensor.Active tracks toggle back to Off live");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string afterOff), Is.True);
                Assert.That(afterOff, Does.Contain("Off"));
            }
            finally
            {
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                UserSettings.Current.AlwaysSensor = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Command-line override locks the row and shows "(command line)".
            host = null;
            view = null;
            try
            {
                UserSettings.Current.AlwaysSensor = false;
                OptionsPanel.AlwaysSensorArgForTest = "on";
                OptionsPanel.AlwaysSensorFlagForTest = false;
                host = new GameObject("Always sensor cli options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string initial), Is.True);
                Assert.That(initial, Does.Contain("(command line)"));
                Assert.That(initial, Does.Contain("Always on"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Sensor", out _, out bool cliGreyed), Is.True);
                Assert.That(cliGreyed, Is.True, "--always-sensor=on greys the row");

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1), Is.True);
                Assert.That(UserSettings.Current.AlwaysSensor, Is.False,
                    "CLI override prevents overwriting saved setting");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string afterClick), Is.True);
                Assert.That(afterClick, Does.Contain("Always on"));
            }
            finally
            {
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                UserSettings.Current.AlwaysSensor = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Bare --always-sensor flag pins the row Always on without mutating saved preference.
            host = null;
            view = null;
            try
            {
                UserSettings.Current.AlwaysSensor = false;
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = true;
                host = new GameObject("Always sensor bare flag options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string flagText), Is.True);
                Assert.That(flagText, Does.Contain("(command line)"));
                Assert.That(flagText, Does.Contain("Always on"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Sensor", out _, out bool flagGreyed), Is.True);
                Assert.That(flagGreyed, Is.True, "bare --always-sensor greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1), Is.True);
                Assert.That(UserSettings.Current.AlwaysSensor, Is.False,
                    "bare --always-sensor flag keeps saved Off unchanged");
            }
            finally
            {
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                UserSettings.Current.AlwaysSensor = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Explicit --always-sensor=off overrides a saved Always on preference.
            host = null;
            view = null;
            try
            {
                UserSettings.Current.AlwaysSensor = true;
                OptionsPanel.AlwaysSensorArgForTest = "off";
                OptionsPanel.AlwaysSensorFlagForTest = false;
                host = new GameObject("Always sensor cli off options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string offText), Is.True);
                Assert.That(offText, Does.Contain("(command line)"));
                Assert.That(offText, Does.Contain("Off"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GamePage, "Sensor", out _, out bool offGreyed), Is.True);
                Assert.That(offGreyed, Is.True, "--always-sensor=off greys the row");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1), Is.True);
                Assert.That(UserSettings.Current.AlwaysSensor, Is.True,
                    "--always-sensor=off keeps saved Always on unchanged");
            }
            finally
            {
                OptionsPanel.AlwaysSensorArgForTest = null;
                OptionsPanel.AlwaysSensorFlagForTest = false;
                UserSettings.Current.AlwaysSensor = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void AlwaysSensorSteadyFrameAllocatesNothing()
        {
            var raw = BuildRecord(
                targetHelp: new byte[] { 0x61, 0x62, 0x63 },
                targetStatuses: new[] { new byte[] { 0x50, 0x51 } });
            var st = new SensorState();
            Assert.IsTrue(st.Parse(raw, raw.Length));
            bool active = false;
            string hp = "";
            Allocations.None("AlwaysSensor.Active + SensorState.Parse + SensorModel.TargetHpText steady frame", () =>
            {
                active = AlwaysSensor.Active;
                st.Parse(raw, raw.Length);
                hp = SensorModel.TargetHpText(st, 20);
            });
            Assert.AreEqual("HP 1400 / 1800", hp);
            Assert.That(active, Is.EqualTo(AlwaysSensor.Active));
        }

        // ---- lane B319: the overkill threshold ----

        private static (SensorView view, VisualElement helpBox) NewView()
        {
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            return (new SensorView(new VisualElement(), helpBox, helpLabel, false), helpBox);
        }

        [Test]
        public void OverkillWordsUnpackWithTheNoOverkillFlag()
        {
            var raw = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagShowInfo | SensorState.FlagScanOpen,
                targetOverkill: 1234,
                scanOverkill: 56_789,
                flags2: SensorState.FlagNoOverkill);
            var st = new SensorState();
            Assert.IsTrue(st.Parse(raw, raw.Length));
            Assert.AreEqual((1234, 56_789), (st.TargetOverkill, st.ScanOverkill));
            Assert.IsTrue(st.NoOverkill, "bit 0 of the second flags byte: the battle has no overkills");

            var otherBits = BuildRecord(targetOverkill: 1, flags2: 0xfe);
            Assert.IsTrue(st.Parse(otherBits, otherBits.Length));
            Assert.AreEqual((1, 0), (st.TargetOverkill, st.ScanOverkill));
            Assert.IsFalse(st.NoOverkill, "no other bit of the second flags byte means NO_OVERKILL");

            var bad = (byte[])raw.Clone();
            bad[0] = (byte)'X';
            Assert.IsFalse(st.Parse(bad, bad.Length));
            Assert.AreEqual((0, 0), (st.TargetOverkill, st.ScanOverkill), "a refused buffer clears the thresholds");
            Assert.IsFalse(st.NoOverkill);
        }

        [Test]
        public void ASensorBufferFromBeforeTheOverkillWordsIsRefusedWhole()
        {
            // an older library writes a 52-byte header: nothing after its reserved word
            var old = BuildRecord(targetHelp: new byte[] { 0x61 });
            var raw = new byte[SensorState.HeaderBytes];
            Array.Copy(old, raw, raw.Length);
            BitConverter.GetBytes((ushort)52).CopyTo(raw, 6);
            var st = new SensorState();
            Assert.IsFalse(st.Parse(raw, raw.Length), "a 52-byte header has no overkill words: refused, not guessed at");
            Assert.IsFalse(st.ShowInfo, "nothing of a refused buffer is trusted, the HP neither");
            Assert.AreEqual(0, st.TargetOverkill);

            var current = BuildRecord(targetOverkill: 1234, targetHelp: new byte[] { 0x61, 0x62 });
            Assert.IsFalse(st.Parse(current, SensorState.HeaderBytes - 1), "a buffer shorter than the header is refused");
            Assert.AreEqual(0, st.TargetOverkill);
            Assert.IsFalse(st.Parse(current, current.Length + 1), "a length past the buffer is refused");
            Assert.AreEqual(0, st.TargetOverkill);

            // a longer header (a later lane's) is read: the payload follows the length the header gives, not 61
            var longer = new byte[SensorState.HeaderBytes + 4 + 2];
            Array.Copy(current, longer, SensorState.HeaderBytes);
            BitConverter.GetBytes((ushort)(SensorState.HeaderBytes + 4)).CopyTo(longer, 6);
            longer[SensorState.HeaderBytes + 4] = 0x61;
            longer[SensorState.HeaderBytes + 5] = 0x62;
            Assert.IsTrue(st.Parse(longer, longer.Length));
            Assert.AreEqual(1234, st.TargetOverkill);
            CollectionAssert.AreEqual(new byte[] { 0x61, 0x62 }, st.TargetHelp, "payload starts at the header length");
        }

        [Test]
        public void OverkillLinePrintsTheNumberAsTheHpDoesAndNothingForNone()
        {
            Assert.AreEqual("Overkill 1234", SensorModel.FormatOverkill(1234));
            Assert.AreEqual("Overkill 1000", SensorModel.FormatOverkill(1000), "four digits: plain, as the HP line");
            Assert.AreEqual("Overkill 12345", SensorModel.FormatOverkill(12_345), "five digits: no separator, as the HP line");
            Assert.AreEqual("Overkill 99999", SensorModel.FormatOverkill(99_999));
            Assert.AreEqual("Overkill 1", SensorModel.FormatOverkill(1));
            Assert.AreEqual("", SensorModel.FormatOverkill(0), "a threshold of 0: no line");
            Assert.AreEqual("", SensorModel.FormatOverkill(-1), "below 0: no line");
            Assert.AreEqual("1234", SensorModel.FormatNumber(1234));
            Assert.AreEqual("HP 1234 / 99999", SensorModel.FormatHp(1234, 99_999), "HP and overkill share one number format");
        }

        [Test]
        public void AimingBoxShowsTheOverkillLineWhereTheHpShows()
        {
            var (view, helpBox) = NewView();
            var text = new FFXU.Runtime.UI.UiText();
            var st = new SensorState();
            var row = helpBox.Q(className: "sensor-overkill");
            Assert.IsNotNull(row, "the Sensor strip has its overkill row");
            var tag = (Label)helpBox.Q(className: "sensor-overkill-tag");
            var val = (Label)helpBox.Q(className: "sensor-overkill-val");
            Assert.AreSame(helpBox.Q(className: "sensor-meta")[0], row, "it is the strip's first row");

            // with Sensor: the line
            var shown = BuildRecord(targetOverkill: 1234);
            Assert.IsTrue(st.Parse(shown, shown.Length));
            view.ClearTargetHelp();
            Assert.IsTrue(view.RenderTargetHelp(text, st));
            Assert.AreEqual("Overkill 1234", view.ShownOverkill);
            Assert.AreEqual(DisplayStyle.Flex, row.style.display.value);
            Assert.AreEqual(("Overkill", "1234"), (tag.text, val.text));

            // without Sensor, hidden from Sensor, party aim, or multi-target aim: nothing, as the HP
            byte noSensor = SensorState.FlagInBattle | SensorState.FlagHelpEnabled;
            byte veiled = SensorState.FlagInBattle | SensorState.FlagPartySensor | SensorState.FlagTargetHidden | SensorState.FlagHelpEnabled;
            byte partyOrGroup = SensorState.FlagInBattle | SensorState.FlagPartySensor | SensorState.FlagHelpEnabled;
            foreach (var (flags, actor, leaked) in new[] {
                (noSensor, (byte)20, 0),
                (veiled, (byte)20, 0),
                (partyOrGroup, (byte)0, 777),
                (partyOrGroup, (byte)0xff, 999),
            })
            {
                var hidden = BuildRecord(flags: flags, targetActor: actor, targetHp: 0, targetMaxHp: 0, targetOverkill: leaked);
                Assert.IsTrue(st.Parse(hidden, hidden.Length));
                view.ClearTargetHelp();
                Assert.IsFalse(view.RenderTargetHelp(text, st), $"actor={actor} flags={flags}: nothing shown");
                Assert.AreEqual("", view.ShownOverkill);
                Assert.AreEqual(DisplayStyle.None, row.style.display.value);
            }

            // Sensor info that shows, and a fiend with no threshold (NO_OVERKILL or 0): no overkill row,
            // and when there are no affinities/statuses/help either, no phantom empty box appears
            var noneEmpty = BuildRecord(
                targetOverkill: 0, flags2: SensorState.FlagNoOverkill,
                targetWeak: 0, targetAbsorb: 0, targetImmune: 0);
            Assert.IsTrue(st.Parse(noneEmpty, noneEmpty.Length));
            Assert.IsTrue(st.NoOverkill);
            view.ClearTargetHelp();
            Assert.IsFalse(view.RenderTargetHelp(text, st), "NO_OVERKILL with no other content: no empty box");
            Assert.AreEqual("", view.ShownOverkill);
            Assert.AreEqual(DisplayStyle.None, row.style.display.value);
            Assert.AreEqual(("", ""), (tag.text, val.text));

            // NO_OVERKILL with affinities still shows the box, with the overkill row hidden (even if a stale
            // threshold were packed)
            var noneWithWeak = BuildRecord(
                targetOverkill: 1234, flags2: SensorState.FlagNoOverkill,
                targetWeak: SensorState.ElemFire, targetAbsorb: 0, targetImmune: 0);
            Assert.IsTrue(st.Parse(noneWithWeak, noneWithWeak.Length));
            Assert.IsTrue(view.RenderTargetHelp(text, st));
            Assert.AreEqual("", view.ShownOverkill);
            Assert.AreEqual(DisplayStyle.None, row.style.display.value);

            // another fiend's threshold replaces it; leaving the aim hides the row and shows nothing
            var other = BuildRecord(targetOverkill: 99999);
            Assert.IsTrue(st.Parse(other, other.Length));
            Assert.IsTrue(view.RenderTargetHelp(text, st));
            Assert.AreEqual("Overkill 99999", view.ShownOverkill);
            Assert.AreEqual(DisplayStyle.Flex, row.style.display.value);
            view.ClearTargetHelp();
            Assert.AreEqual("", view.ShownOverkill);
            Assert.AreEqual(DisplayStyle.None, row.style.display.value);
        }

        [Test]
        public void ScanPopupShowsTheOverkillNextToStrAndMagicForAMonsterWithAThreshold()
        {
            var (view, _) = NewView();
            var text = new FFXU.Runtime.UI.UiText { DecodeOverrideForTest = (_, _) => "Dingo" };
            var s = new Snapshot { World = new World { Battle = true } };
            var st = new SensorState();
            byte open = SensorState.FlagInBattle | SensorState.FlagScanOpen;
            var raw = BuildRecord(flags: open, targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0,
                targetImmune: 0, scanActor: 20, scanState: 4, scanName: new byte[] { 0x56 }, scanOverkill: 1500);
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.RenderScan(s, text, st);
            Assert.IsTrue(view.ScanShown);
            Assert.AreEqual("Overkill 1500", view.ShownScanOverkill);
            var stats = view.ScanPanel.Query(className: "scan-stat").ToList();
            Assert.AreEqual(3, stats.Count, "STR, MAG and overkill");
            Assert.AreEqual(DisplayStyle.Flex, stats[2].style.display.value);

            // a party member has no overkill; a battle without overkills shows none either
            raw = BuildRecord(flags: open, targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0,
                targetImmune: 0, scanActor: 0, scanState: 4, scanName: new byte[] { 0x57 });
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.RenderScan(s, text, st);
            Assert.AreEqual("", view.ShownScanOverkill, "a party member: no stat");
            Assert.AreEqual(DisplayStyle.None, stats[2].style.display.value);

            raw = BuildRecord(flags: open, targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0,
                targetImmune: 0, scanActor: 20, scanState: 4, scanName: new byte[] { 0x56 }, flags2: SensorState.FlagNoOverkill);
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.RenderScan(s, text, st);
            Assert.AreEqual("", view.ShownScanOverkill, "NO_OVERKILL: no stat");
            Assert.AreEqual(DisplayStyle.None, stats[2].style.display.value);
        }

        [Test]
        public void OverkillSteadyAimFrameAllocatesNothing()
        {
            var (view, _) = NewView();
            var text = new FFXU.Runtime.UI.UiText();
            var st = new SensorState();

            // the line built, then the aim held: every frame re-renders with the same numbers
            var raw = BuildRecord(targetOverkill: 1234);
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.ClearTargetHelp();
            Assert.IsTrue(view.RenderTargetHelp(text, st), "the first frame draws the line");
            Allocations.None("SensorState.Parse + SensorView.RenderTargetHelp with the overkill line, steady aim frame", () =>
            {
                st.Parse(raw, raw.Length);
                view.RenderTargetHelp(text, st);
            });
            Assert.AreEqual("Overkill 1234", view.ShownOverkill);

            // and with NO_OVERKILL (hidden overkill row)
            var none = BuildRecord(targetOverkill: 0, flags2: SensorState.FlagNoOverkill);
            Assert.IsTrue(st.Parse(none, none.Length));
            view.ClearTargetHelp();
            Assert.IsTrue(view.RenderTargetHelp(text, st));
            Allocations.None("SensorView.RenderTargetHelp with NO_OVERKILL, steady aim frame", () =>
            {
                st.Parse(none, none.Length);
                view.RenderTargetHelp(text, st);
            });
            Assert.AreEqual("", view.ShownOverkill);

            // steady Scan popup frame with overkill allocates nothing either
            var scanText = new FFXU.Runtime.UI.UiText { DecodeOverrideForTest = (_, _) => "Larva" };
            var snap = new Snapshot { World = new World { Battle = true } };
            var scanRaw = BuildRecord(
                flags: SensorState.FlagInBattle | SensorState.FlagScanOpen,
                targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0, targetImmune: 0,
                scanActor: 20, scanState: 4, scanName: new byte[] { 0x56 }, scanOverkill: 924);
            Assert.IsTrue(st.Parse(scanRaw, scanRaw.Length));
            view.RenderScan(snap, scanText, st);
            Allocations.None("SensorState.Parse + SensorView.RenderScan with overkill, steady frame", () =>
            {
                st.Parse(scanRaw, scanRaw.Length);
                view.RenderScan(snap, scanText, st);
            });
            Assert.AreEqual("Overkill 924", view.ShownScanOverkill);
        }

        [Test]
        public void KernelOverkillReadsTheMonsterRecordsStatOverkill()
        {
            // the enemy editor's record keys its values "group.field": the kernel monster stat is "stats.overkill"
            Assert.AreEqual(188, SensorSelfTest.KernelOverkill(
                "{\"id\":9,\"values\":{\"name\":\"Dingo\",\"stats.hp\":125,\"stats.overkill\":188}}", out string note));
            Assert.AreEqual("", note);

            Assert.IsNull(SensorSelfTest.KernelOverkill("{\"values\":{\"name\":\"Dingo\",\"stats.hp\":125}}", out note),
                "a record without the value");
            StringAssert.Contains("no overkill value", note);
            Assert.IsNull(SensorSelfTest.KernelOverkill("{\"values\":{\"stats.overkill\":\"many\"}}", out note),
                "the value must be a whole number");
            Assert.IsNull(SensorSelfTest.KernelOverkill("no kernel record for monster 9", out note),
                "the reader's error text is not a record");
            StringAssert.StartsWith("unreadable", note);

            // the real record the self-test holds the line against (monster 9, the fiend of its battle), when the
            // game's files are here
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("FFX_GAME_DIR not available in this test environment");
            string mods = Path.Combine(Path.GetTempPath(), "ffxu-sensor-" + Guid.NewGuid().ToString("N"));
            try
            {
                string json = FfxGame.EditorMonsterGet(gameDir!, mods, "en", 9);
                int? overkill = SensorSelfTest.KernelOverkill(json, out note);
                Assert.IsNotNull(overkill, note);
                Assert.Greater(overkill!.Value, 0, "the fiend's record holds an overkill threshold");
                // read straight off the reader's own text, so the parse is not checked against itself
                StringAssert.Contains("\"stats.overkill\":" + overkill.Value, json);
            }
            finally
            {
                if (Directory.Exists(mods)) Directory.Delete(mods, true);
            }
        }

        // ---- lane B387: the Scan window's X ----

        private static (SensorView view, SensorState st, Snapshot s) ScanParts(bool classic)
        {
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(new VisualElement(), helpBox, helpLabel, classic);
            return (view, new SensorState(), new Snapshot { World = new World { Battle = true } });
        }

        private static (SensorView view, SensorState st, Snapshot s) ScanWindow(bool classic)
        {
            var (view, st, s) = ScanParts(classic);
            ShowScan(view, st, s, 4, Time.realtimeSinceStartupAsDouble);
            return (view, st, s);
        }

        /// <summary>
        /// The game's Scan window in <paramref name="state"/> of its own state machine (0: closed), rendered once at
        /// <paramref name="now"/> (the clock the X's close is timed on).
        /// </summary>
        private static void ShowScan(SensorView view, SensorState st, Snapshot s, short state, double now)
        {
            byte flags = SensorState.FlagInBattle;
            if (state != 0) flags |= SensorState.FlagScanOpen;
            var raw = BuildRecord(flags: flags, targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0,
                targetImmune: 0, scanActor: 20, scanState: state, scanName: new byte[] { 0x56 });
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.RenderScanAt(s, new FFXU.Runtime.UI.UiText { DecodeOverrideForTest = (_, _) => "Dingo" }, st, now);
        }

        /// <summary>A left click as the button's Clickable delivers it (no panel in EditMode to dispatch one).</summary>
        private static void Click(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(EventBase) }, null);
            Assert.That(invoke, Is.Not.Null, "Clickable.Invoke(EventBase)");
            using (var click = ClickEvent.GetPooled())
            {
                click.target = button;
                invoke.Invoke(button.clickable, new object[] { click });
            }
        }

        [Test]
        public void ScanWindowHasAnXAtTheTopRightThatTapsTheConfirmWhichClosesIt()
        {
            SensorView.ScanCloseClicks = 0;
            SensorView.LastScanCloseTap = -1;
            var (view, _, _) = ScanWindow(classic: false);
            Assert.IsTrue(view.ScanShown);
            var x = view.ScanPanel.Q<Button>("scan-close");
            Assert.IsNotNull(x, "the Scan window has an X");
            var head = view.ScanPanel.Q(className: "scan-head");
            Assert.IsNotNull(head, "the window's head row");
            Assert.AreSame(head, x.parent, "the X stands in the head row, at the top of the window");
            Assert.AreSame(x, head[head.childCount - 1], "the last child of the row: its right end");
            Assert.AreEqual("×", x.text);
            Assert.IsTrue(x.ClassListContains("scan-close"));
            Assert.IsFalse(x.focusable, "it never takes the focus from the game");
            Assert.AreEqual(PickingMode.Position, x.pickingMode, "it takes its click itself, none falls through to the battle");

            Click(x);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "the click is answered");
            Assert.AreEqual(GameInput.ConfirmAction, SensorView.LastScanCloseTap,
                "with the game's Confirm (C), the key that closes the window; the footer says \"Confirm to close\"");
        }

        [Test]
        public void ScanXIsInBothLooksIsStyledAndStaysQuietWhileTheWindowIsDown()
        {
            // EditMode has no panel to resolve a stylesheet, so the rules are read from the source
            string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-battle.uss"));
            StringAssert.Contains("Button.scan-close {", uss,
                "the X has its own rule, type-qualified so it wins over Unity's default button");
            StringAssert.Contains("Button.scan-close:hover", uss);
            StringAssert.Contains(".scan-classic Button.scan-close {", uss, "and a Classic one");

            var (view, st, s) = ScanWindow(classic: true);
            var x = view.ScanPanel.Q<Button>("scan-close");
            Assert.IsNotNull(x, "the Classic window has the X too");
            Assert.IsFalse(x.focusable);

            SensorView.ScanCloseClicks = 0;
            SensorView.LastScanCloseTap = -1;
            byte closed = SensorState.FlagInBattle;
            var raw = BuildRecord(flags: closed, targetActor: 0xff, targetHp: 0, targetMaxHp: 0, targetWeak: 0, targetAbsorb: 0,
                targetImmune: 0, scanActor: 20, scanState: 4, scanName: new byte[] { 0x56 });
            Assert.IsTrue(st.Parse(raw, raw.Length));
            view.RenderScan(s, new FFXU.Runtime.UI.UiText { DecodeOverrideForTest = (_, _) => "Dingo" }, st);
            Assert.IsFalse(view.ScanShown, "the window is down");
            view.ClickScanClose();
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "nothing was tapped: there is no window to close");
            Assert.AreEqual(-1, SensorView.LastScanCloseTap);
        }

        // ---- lane B387 review: the X sends one Confirm per showing of the window, where the game reads it ----
        //
        // The game's Scan window has a state machine of its own (TOBtlCtrlLibraWindow): 2 slides it in (20 frames) and 3
        // is one update, neither reads a key; 4 is the only state that reads Confirm; 5 and 6 slide it out. The window is
        // up for FFXU from 2 to 6, so the X can be clicked while the game drops the key, and again once it is closing.
        // The times below are the clock the X's close is timed on (ClickScanCloseAt, RenderScanAt).

        [Test]
        public void ScanXSendsOneConfirmPerShowingOfTheWindow()
        {
            SensorView.ScanCloseClicks = 0;
            var (view, st, s) = ScanParts(classic: false);
            ShowScan(view, st, s, 4, 10.0);
            view.ClickScanCloseAt(10.0);
            view.ClickScanCloseAt(10.1); // a double click: the second lands while the window still slides out
            Assert.AreEqual(1, SensorView.ScanCloseClicks,
                "one Confirm closes the window; a second would be left for whatever the battle shows after it");

            ShowScan(view, st, s, 5, 10.15); // the game slides the window out: it is still up, the X with it
            view.ClickScanCloseAt(10.2);
            ShowScan(view, st, s, 6, 10.25);
            view.ClickScanCloseAt(10.3);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "and none while it slides out");

            ShowScan(view, st, s, 0, 10.4);
            ShowScan(view, st, s, 4, 11.0);
            view.ClickScanCloseAt(11.0);
            Assert.AreEqual(2, SensorView.ScanCloseClicks, "the window's next showing is the X's to close again");

            // still listening a second after the X's Confirm: that tap never reached the game (the window lost the focus
            // in between, which clears queued taps), so the X answers again
            ShowScan(view, st, s, 4, 11.5);
            view.ClickScanCloseAt(11.5);
            Assert.AreEqual(2, SensorView.ScanCloseClicks, "within that second the X stays quiet");
            ShowScan(view, st, s, 4, 12.0);
            view.ClickScanCloseAt(12.0);
            Assert.AreEqual(3, SensorView.ScanCloseClicks, "after it the X answers again");
        }

        [Test]
        public void ScanXClickedWhileTheWindowSlidesInIsAnsweredWhenTheGameReadsConfirm()
        {
            SensorView.ScanCloseClicks = 0;
            SensorView.LastScanCloseTap = -1;
            var (view, st, s) = ScanParts(classic: false);
            ShowScan(view, st, s, 2, 20.0);
            Assert.IsTrue(view.ScanShown, "the window is up while the game slides it in");
            view.ClickScanCloseAt(20.0);
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "the game drops a Confirm while the window slides in: none is sent");
            ShowScan(view, st, s, 3, 20.4);
            view.ClickScanCloseAt(20.4);
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "a second early click changes nothing");

            ShowScan(view, st, s, 4, 20.45);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "the game reads Confirm from here: the click is answered");
            Assert.AreEqual(GameInput.ConfirmAction, SensorView.LastScanCloseTap, "with the game's own Confirm");
            ShowScan(view, st, s, 4, 20.5);
            view.ClickScanCloseAt(20.5);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "and that is the showing's one close, early clicks included");
        }

        [Test]
        public void ScanXStaysQuietWhileTheWindowSlidesOutAfterAKeyClosedIt()
        {
            SensorView.ScanCloseClicks = 0;
            var (view, st, s) = ScanParts(classic: true);
            ShowScan(view, st, s, 5, 30.0); // Confirm on the keyboard: the game slides the window out, the X is still up
            view.ClickScanCloseAt(30.0);
            ShowScan(view, st, s, 6, 30.1);
            view.ClickScanCloseAt(30.1);
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "nothing to close: a Confirm now would be left for the battle menu");

            ShowScan(view, st, s, 0, 30.2);
            ShowScan(view, st, s, 4, 31.0);
            view.ClickScanCloseAt(31.0);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "the window's next showing is closed by the X");
        }

        [Test]
        public void AnEarlyClickOnTheScanXIsNotKeptForTheNextShowingOfTheWindow()
        {
            SensorView.ScanCloseClicks = 0;
            var (view, st, s) = ScanParts(classic: false);

            // asked while sliding in; a key closed the window before the game read a key
            ShowScan(view, st, s, 2, 40.0);
            view.ClickScanCloseAt(40.0);
            ShowScan(view, st, s, 5, 40.3);
            ShowScan(view, st, s, 0, 40.4);
            ShowScan(view, st, s, 4, 41.0);
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "nothing was asked of this showing");

            // asked in state 3; the window closed and came back between two frames (the state only rises within a showing)
            ShowScan(view, st, s, 3, 41.1);
            view.ClickScanCloseAt(41.1);
            ShowScan(view, st, s, 2, 41.2);
            ShowScan(view, st, s, 4, 41.3);
            Assert.AreEqual(0, SensorView.ScanCloseClicks, "the click was for the showing before");
        }

        [Test]
        public void TheScanXsButtonDoubleClickTapsConfirmOnce()
        {
            // the button's own path (its Clickable, the real clock): the same one close per showing
            SensorView.ScanCloseClicks = 0;
            var (view, _, _) = ScanWindow(classic: false);
            var x = view.ScanPanel.Q<Button>("scan-close");
            Click(x);
            Click(x);
            Assert.AreEqual(1, SensorView.ScanCloseClicks, "two clicks on the button, one Confirm");
        }
    }
}
