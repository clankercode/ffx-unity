#nullable enable
using System;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>One row of the sphere grid's open list panel (12 bytes in the game's panel record).</summary>
    internal sealed class SphereGridPanelEntry
    {
        /// <summary>The entry's first word (a command id on the ability lists, 0 on the item list).</summary>
        internal uint A;
        /// <summary>The entry's second word: a menu-text id on the Move/Use and confirmation panels, an item id on
        /// the sphere list, id - 0x3000 on the ability lists.</summary>
        internal uint B;
        internal bool Locked;
        internal int NameLength;
        /// <summary>The row's name in the game's encoding (the menu-text panels only; decode with
        /// <see cref="UiText.Raw(byte[])"/>).</summary>
        internal readonly byte[] Name = new byte[SphereGridPanel.NameBytes];
    }

    /// <summary>
    /// The sphere grid's zoom, open list panel and help line of one update, as the native library reads them from the
    /// game's own records ("FXSG", <c>native/include/ffx_unity_sphere_grid.h</c>). The game reads the pad and works
    /// the panel; FFXU only draws this.
    /// </summary>
    internal sealed class SphereGridPanel
    {
        internal const int Bytes = 4096, MaxEntries = 64, NameBytes = 22, HelpBytes = 128;
        internal const int EntriesAt = 176, EntryBytes = 32, HelpAt = 40;
        internal const short CommandPanel = 7, ItemsPanel = 8, ConfirmPanel = 0xb;

        internal uint Update;
        internal bool Open;
        internal byte Zoom;
        internal short Panel = -1;
        internal uint Handler;
        internal bool Shown;
        internal byte Flags, Columns;
        internal short Rows, Cursor, First, Count;
        internal ushort Scroll;
        internal int EntryCount;
        internal ushort ChrNode;
        internal int HelpLength;
        internal readonly byte[] Help = new byte[HelpBytes];
        internal readonly SphereGridPanelEntry[] Entries;

        internal SphereGridPanel()
        {
            Entries = new SphereGridPanelEntry[MaxEntries];
            for (int i = 0; i < Entries.Length; i++) Entries[i] = new SphereGridPanelEntry();
        }

        /// <summary>Reads an "FXSG" record; false (and closed) for anything else.</summary>
        internal bool Parse(byte[] b, int length)
        {
            Open = false;
            if (length < Bytes || b.Length < Bytes
                || b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'S' || b[3] != (byte)'G')
                return false;
            if (BitConverter.ToUInt16(b, 4) != 1 || BitConverter.ToUInt16(b, 6) < Bytes) return false;
            Update = BitConverter.ToUInt32(b, 8);
            Open = b[12] != 0;
            Zoom = b[13];
            Panel = BitConverter.ToInt16(b, 14);
            Handler = BitConverter.ToUInt32(b, 16);
            Shown = b[20] != 0;
            Flags = b[21];
            Columns = b[22];
            Rows = BitConverter.ToInt16(b, 24);
            Cursor = BitConverter.ToInt16(b, 26);
            First = BitConverter.ToInt16(b, 28);
            Count = BitConverter.ToInt16(b, 30);
            Scroll = BitConverter.ToUInt16(b, 32);
            EntryCount = Math.Min((int)BitConverter.ToUInt16(b, 34), MaxEntries);
            HelpLength = Math.Min((int)BitConverter.ToUInt16(b, 36), HelpBytes);
            ChrNode = BitConverter.ToUInt16(b, 38);
            Array.Copy(b, HelpAt, Help, 0, HelpBytes);
            for (int i = 0; i < MaxEntries; i++)
            {
                var e = Entries[i];
                e.A = 0; e.B = 0; e.Locked = false; e.NameLength = 0;
                if (i >= EntryCount) continue;
                int at = EntriesAt + i * EntryBytes;
                e.A = BitConverter.ToUInt32(b, at);
                e.B = BitConverter.ToUInt32(b, at + 4);
                e.Locked = b[at + 8] != 0;
                e.NameLength = Math.Min((int)b[at + 9], NameBytes);
                Array.Copy(b, at + 10, e.Name, 0, NameBytes);
            }
            return true;
        }

        internal void Close() => Open = false;

        /// <summary><c>AbmapZoomScale()</c>: 1, 0.5, 0.25, 0.125 for levels 0..3, 1 otherwise.</summary>
        internal static float ZoomScale(int level) => level switch
        {
            0 => 1f,
            1 => 0.5f,
            2 => 0.25f,
            3 => 0.125f,
            _ => 1f,
        };
    }
}