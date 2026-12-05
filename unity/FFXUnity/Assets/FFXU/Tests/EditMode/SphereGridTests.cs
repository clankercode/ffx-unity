using System;
using System.Linq;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B32: the sphere grid's native panel record and its C# reader.</summary>
    public sealed class SphereGridTests
    {
        private static byte[] Record()
        {
            var b = new byte[SphereGridPanel.Bytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'S'; b[3] = (byte)'G';
            Put16(b, 4, 1);
            Put16(b, 6, SphereGridPanel.Bytes);
            Put32(b, 8, 0x01020304);
            b[12] = 1;
            b[13] = 2;
            Put16(b, 14, unchecked((ushort)7));
            Put32(b, 16, 0x00a56330);
            b[20] = 1; b[21] = 3; b[22] = 1;
            Put16(b, 24, unchecked((ushort)6));
            Put16(b, 26, unchecked((ushort)4));
            Put16(b, 28, unchecked((ushort)3));
            Put16(b, 30, unchecked((ushort)12));
            Put16(b, 32, 0);
            Put16(b, 34, 2);
            Put16(b, 36, 9);
            Put16(b, 38, 5);
            var help = System.Text.Encoding.ASCII.GetBytes("Node help");
            Array.Copy(help, 0, b, SphereGridPanel.HelpAt, help.Length);
            // Row 0: command/menu id 0x1f, no lock, name "Move".
            int at = SphereGridPanel.EntriesAt;
            Put32(b, at, 0x11);
            Put32(b, at + 4, 0x1f);
            b[at + 8] = 0;
            var move = System.Text.Encoding.ASCII.GetBytes("Move");
            b[at + 9] = (byte)move.Length;
            Array.Copy(move, 0, b, at + 10, move.Length);
            // Row 1: item/menu id 0x1e, locked.
            at += SphereGridPanel.EntryBytes;
            Put32(b, at, 0x22);
            Put32(b, at + 4, 0x1e);
            b[at + 8] = 1;
            return b;
        }

        private static void Put16(byte[] b, int at, int value) => Array.Copy(BitConverter.GetBytes((ushort)value), 0, b, at, 2);
        private static void Put32(byte[] b, int at, uint value) => Array.Copy(BitConverter.GetBytes(value), 0, b, at, 4);

        [Test]
        public void PanelReadsZoomGeometryRowsAndHelp()
        {
            var panel = new SphereGridPanel();
            Assert.That(panel.Parse(Record(), SphereGridPanel.Bytes), Is.True);
            Assert.That(panel.Update, Is.EqualTo(0x01020304));
            Assert.That(panel.Open, Is.True);
            Assert.That(panel.Zoom, Is.EqualTo(2));
            Assert.That(panel.Panel, Is.EqualTo(7));
            Assert.That(panel.Handler, Is.EqualTo(0x00a56330));
            Assert.That(panel.Shown, Is.True);
            Assert.That(panel.Flags, Is.EqualTo(3));
            Assert.That(panel.Columns, Is.EqualTo(1));
            Assert.That((panel.Rows, panel.Cursor, panel.First, panel.Count), Is.EqualTo(((short)6, (short)4, (short)3, (short)12)));
            Assert.That(panel.ChrNode, Is.EqualTo(5));
            Assert.That(panel.EntryCount, Is.EqualTo(2));
            Assert.That((panel.Entries[0].A, panel.Entries[0].B, panel.Entries[0].Locked), Is.EqualTo((0x11u, 0x1fu, false)));
            Assert.That((panel.Entries[1].A, panel.Entries[1].B, panel.Entries[1].Locked), Is.EqualTo((0x22u, 0x1eu, true)));
            Assert.That(panel.Entries[0].NameLength, Is.EqualTo(4));
            Assert.That(System.Text.Encoding.ASCII.GetString(panel.Entries[0].Name, 0, panel.Entries[0].NameLength), Is.EqualTo("Move"));
            Assert.That(panel.Entries[1].NameLength, Is.Zero);
            Assert.That(panel.HelpLength, Is.EqualTo(9));
            Assert.That(System.Text.Encoding.ASCII.GetString(panel.Help, 0, panel.HelpLength), Is.EqualTo("Node help"));
        }

        [Test]
        public void PanelRejectsOtherRecordsAndClampsCounts()
        {
            var panel = new SphereGridPanel();
            var bad = Record();
            bad[0] = (byte)'X';
            Assert.That(panel.Parse(bad, bad.Length), Is.False);
            Assert.That(panel.Open, Is.False);

            var b = Record();
            Put16(b, 34, 1000);
            Put16(b, 36, 1000);
            Assert.That(panel.Parse(b, b.Length), Is.True);
            Assert.That(panel.EntryCount, Is.EqualTo(SphereGridPanel.MaxEntries));
            Assert.That(panel.HelpLength, Is.EqualTo(SphereGridPanel.HelpBytes));
        }

        [Test]
        public void PanelNameSourcesFollowTheGamesPanelKinds()
        {
            Assert.That(Enumerable.Range(0, 12).Where(SphereGridPanel.MenuTextPanel), Is.EqualTo(new[] { 6, 7, 9, 10, 11 }));
            Assert.That(Enumerable.Range(0, 12).Where(SphereGridPanel.AbilityPanel), Is.EqualTo(new[] { 2, 3, 4, 5 }));
        }

        [Test]
        public void ZoomScaleMatchesTheGamesTable() =>
            Assert.That(new[] { 0, 1, 2, 3, 4, -1 }.Select(SphereGridPanel.ZoomScale),
                Is.EqualTo(new[] { 1f, 0.5f, 0.25f, 0.125f, 1f, 1f }));

    }
}