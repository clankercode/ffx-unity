// FFXU (lane B424, battle-ui-small): EditMode tests ensuring every FFXU text path (including Scan descriptions,
// Sensor help, UiText.Raw, MessageView.Clean and MessageView.Rich) applies the game's context-based opening-quote
// rule so straight double quotes from the Western table open with U+201C (“) and close with U+201D (”).
#nullable enable
using System;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ScanQuoteTests
    {
        [Test]
        public void MessageCleanAndRichTurnOpeningDoubleQuotesByContext()
        {
            // Rikku's Scan description (owner report 2026-12-16_0018_nagi00_a):
            // Western charset decodes straight quote (0x0c) as U+201D on both ends unless turned by context.
            const string rawRikku = "She affectionately calls Yuna \u201dYunie\u201d as a nickname.";
            const string wantRikku = "She affectionately calls Yuna \u201cYunie\u201d as a nickname.";
            Assert.That(MessageView.Clean(rawRikku), Is.EqualTo(wantRikku));
            Assert.That(MessageView.Rich(rawRikku), Is.EqualTo(wantRikku));

            // Start of line, after newline, after opening bracket, after colour code.
            Assert.That(MessageView.Clean("\u201dSin\u201d?"), Is.EqualTo("\u201cSin\u201d?"));
            Assert.That(MessageView.Clean("A:\n\u201dx\u201d (\u201dy\u201d)"), Is.EqualTo("A:\n\u201cx\u201d (\u201cy\u201d)"));
            Assert.That(MessageView.Clean("Say {0a:41}\u201dhello\u201d"), Is.EqualTo("Say \u201chello\u201d"));

            // Apostrophes and already-correct quotes remain untouched.
            Assert.That(MessageView.Clean("don\u2019t run \u2019em"), Is.EqualTo("don\u2019t run \u2019em"));
            Assert.That(MessageView.Clean(wantRikku), Is.EqualTo(wantRikku), "idempotent on already-turned text");
        }

        [Test]
        public void ScanCardTurnsOpeningQuoteInRikkuDescription()
        {
            var root = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var scanLayer = new VisualElement();
            root.Add(scanLayer);

            var sensorView = new SensorView(root, helpBox, helpLabel, false, scanLayer);

            // Build a minimal valid FXSN record with ScanOpen=true and Rikku's description payload.
            byte[] nameBytes = Encoding.ASCII.GetBytes("Rikku");
            byte[] helpBytes = Encoding.UTF8.GetBytes("She affectionately calls Yuna \u201dYunie\u201d as a nickname.");
            var record = BuildScanRecord(nameBytes, helpBytes);
            var sensor = new SensorState();
            Assert.That(sensor.Parse(record, record.Length), Is.True);
            Assert.That(sensor.ScanOpen, Is.True);

            var text = new UiText
            {
                DecodeOverrideForTest = (bytes, _) => Encoding.UTF8.GetString(bytes),
            };
            text.Bind(null, 1);

            var snap = new Snapshot { Update = 10 };
            snap.World.Battle = true;
            sensorView.RenderScanAt(snap, text, sensor, now: 1.0);

            var scanHelp = scanLayer.Q<Label>(className: "scan-help");
            Assert.That(scanHelp, Is.Not.Null);
            Assert.That(scanHelp!.text, Is.EqualTo("She affectionately calls Yuna \u201cYunie\u201d as a nickname."));
        }

        private static byte[] BuildScanRecord(byte[] scanName, byte[] scanHelp)
        {
            // Layout matches SensorState.Parse ("FXSN" v1/v2 header + payload: targetHelp, scanName, scanHelp, targetStatuses, scanImmunities).
            int header = SensorState.HeaderBytes;
            int total = header + scanName.Length + scanHelp.Length;
            var buf = new byte[total];
            BitConverter.GetBytes(SensorState.Magic).CopyTo(buf, 0);
            BitConverter.GetBytes((ushort)SensorState.SupportedVersion).CopyTo(buf, 4);
            BitConverter.GetBytes((ushort)header).CopyTo(buf, 6);
            BitConverter.GetBytes(1u).CopyTo(buf, 8);
            buf[12] = SensorState.FlagInBattle | SensorState.FlagScanOpen;
            buf[13] = 0xff; // no target aimed
            buf[29] = 6;    // Rikku actor index
            BitConverter.GetBytes(3830u).CopyTo(buf, 32);
            BitConverter.GetBytes(7660u).CopyTo(buf, 36);
            buf[46] = (byte)scanName.Length;
            BitConverter.GetBytes((ushort)scanHelp.Length).CopyTo(buf, 48);
            Array.Copy(scanName, 0, buf, header, scanName.Length);
            Array.Copy(scanHelp, 0, buf, header + scanName.Length, scanHelp.Length);
            return buf;
        }
    }
}
