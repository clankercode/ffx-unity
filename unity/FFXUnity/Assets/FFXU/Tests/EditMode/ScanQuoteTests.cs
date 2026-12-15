// FFXU (lane B424, battle-ui-small): EditMode tests ensuring MessageView.Clean / Rich and SensorView Scan
// rendering preserve native display-decoded opening quotes (U+201C / U+201D from message_text::display) without
// double-converting explicit curly closing quotes (slot 0x65) or non-Western quotes.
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
        public void MessageCleanAndRichDoNotDoubleConvertExplicitClosingQuotes()
        {
            // Native message_text::display (lane B16b) turns only Western slot 0x0c (straight quote) by context,
            // intentionally preserving explicit curly closing quotes (slot 0x65, U+201D) and non-Western quotes
            // (tested in native/ffx-unity-core/src/message_text/tests.rs:371-374: "\u201d \u201c").
            // MessageView.Clean / Rich run AFTER native decoding and must NOT double-convert those preserved U+201D
            // quotes into U+201C.
            Assert.That(MessageView.Clean("\u201d \u201c"), Is.EqualTo("\u201d \u201c"),
                "explicit curly closing quote U+201D preserved by native must not be turned into U+201C");
            Assert.That(MessageView.Rich("\u201d \u201c"), Is.EqualTo("\u201d \u201c"),
                "MessageView.Rich must not double-convert explicit U+201D");
            Assert.That(MessageView.Clean("Say \u201dkeep\u201d"), Is.EqualTo("Say \u201dkeep\u201d"),
                "already-decoded text with U+201D after space must not be altered by C# markup pass");

            // Opening/closing quotes already turned by native display decode, colour codes, and apostrophes pass through cleanly.
            const string decodedRikku = "She affectionately calls Yuna \u201cYunie\u201d as a nickname.";
            Assert.That(MessageView.Clean(decodedRikku), Is.EqualTo(decodedRikku));
            Assert.That(MessageView.Rich(decodedRikku), Is.EqualTo(decodedRikku));
            Assert.That(MessageView.Clean("Say {0a:41}\u201chello\u201d"), Is.EqualTo("Say \u201chello\u201d"));
            Assert.That(MessageView.Clean("don\u2019t run \u2019em"), Is.EqualTo("don\u2019t run \u2019em"));
        }

        [Test]
        public void ScanCardPreservesNativeOpeningQuotesInRikkuDescription()
        {
            var root = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var scanLayer = new VisualElement();
            root.Add(scanLayer);

            var sensorView = new SensorView(root, helpBox, helpLabel, false, scanLayer);

            // Build a minimal valid FXSN record with ScanOpen=true and Rikku's native display-decoded description.
            byte[] nameBytes = Encoding.ASCII.GetBytes("Rikku");
            byte[] helpBytes = Encoding.UTF8.GetBytes("She affectionately calls Yuna \u201cYunie\u201d as a nickname.");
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
