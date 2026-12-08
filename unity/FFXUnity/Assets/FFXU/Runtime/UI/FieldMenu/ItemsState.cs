#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Active focus zone within FFX's Triangle › Items page (<c>TkMenuCtrlItem</c>, lane B151).</summary>
    public enum ItemsFocus : byte
    {
        Transition = 0,
        Bar = 1,
        ItemListUse = 2,
        SortMenu = 3,
        ItemListSort = 4,
        GearListSort = 5,
        KeyItems = 6,
        TargetSelect = 7,
        SubMenu = 8,
    }

    /// <summary>Which list window is displayed beneath the Items top bar.</summary>
    public enum ItemsListView : byte
    {
        Items = 0,
        Gear = 1,
        KeyItems = 2,
    }

    public struct ItemsTargetRow
    {
        public byte ChrId;
        public byte MemberFlags;
        public uint Hp;
        public uint MaxHp;
        public uint Mp;
        public uint MaxMp;
    }

    public struct ItemsListEntry
    {
        public ushort Id;
        public byte Count;
        public byte Usable;

        public bool Empty => Id == 0 || Count == 0;
        public bool IsUsable => !Empty && Usable != 0;
    }

    public struct ItemsGearEntry
    {
        public const byte FlagOccupied = 0x01;
        public const byte FlagArmor = 0x02;
        public const byte FlagEquipped = 0x04;

        public ushort SlotId;
        public byte Flags;
        public byte OwnerChr;
        public uint GearNameRec;
        public byte EquippedBy;
        public byte Slots;
        public byte Power;
        public byte Crit;
        public ushort Ability0;
        public ushort Ability1;
        public ushort Ability2;
        public ushort Ability3;

        public bool Occupied => (Flags & FlagOccupied) != 0;
        public bool IsArmor => (Flags & FlagArmor) != 0;
        public bool Equipped => (Flags & FlagEquipped) != 0;
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle › Items page (<c>"FXIT"</c> v1, lane B151).
    /// Matches <c>native/include/ffx_unity_items.h</c> and decodes in place with zero per-frame allocations.
    /// </summary>
    public sealed class ItemsState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 64;
        public const int TargetBytes = 20;
        public const int ItemEntryBytes = 4;
        public const int GearEntryBytes = 20;
        public const int MaxBarEntries = 4;
        public const int MaxSortEntries = 2;
        public const int MaxItems = 128;
        public const int MaxGear = 200;
        public const int MaxTargets = 10;

        public const ushort FlagOpen = 0x0001;
        public const ushort FlagInputReady = 0x0002;
        public const ushort FlagListScrolling = 0x0004;
        public const ushort FlagSortOpen = 0x0008;
        public const ushort FlagSortIsGear = 0x0010;
        public const ushort FlagTargetOpen = 0x0020;
        public const ushort FlagTargetAeons = 0x0040;
        public const ushort FlagTargetSingle = 0x0080;
        public const ushort FlagKeyItemsEnabled = 0x0100;
        public const ushort FlagSubMenuOpen = 0x0200;

        public uint Update;
        public ushort Flags;
        public ItemsFocus Focus;
        public ItemsListView ListView;
        public uint CtrlState;
        public byte BarCount;
        public int BarCursor = -1;
        public byte SortCount;
        public int SortCursor = -1;
        public int ListTotal;
        public int ListRows;
        public int ListTop;
        public int ListVisibleRows = 10;
        public int ListCursor = -1;
        public int ListPicked = -1;
        public byte ListColumns = 2;
        public byte PickCount;
        public int TargetCount;
        public int TargetCursor = -1;
        public ushort TargetMask;
        public ushort TargetItemId;
        public byte TargetUseKind;
        public ushort KeyItemCounter;
        public uint MainMask;

        public readonly ItemsTargetRow[] Targets = new ItemsTargetRow[MaxTargets];
        public readonly ItemsListEntry[] Items = new ItemsListEntry[MaxItems];
        public readonly ItemsGearEntry[] Gear = new ItemsGearEntry[MaxGear];
        public readonly byte[][] BarLabels = { Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>() };
        public readonly byte[][] SortLabels = { Array.Empty<byte>(), Array.Empty<byte>() };
        public byte[] Help = Array.Empty<byte>();

        public bool Open => (Flags & FlagOpen) != 0;
        public bool InputReady => (Flags & FlagInputReady) != 0;
        public bool ListScrolling => (Flags & FlagListScrolling) != 0;
        public bool SortOpen => (Flags & FlagSortOpen) != 0;
        public bool SortIsGear => (Flags & FlagSortIsGear) != 0;
        public bool TargetOpen => (Flags & FlagTargetOpen) != 0;
        public bool TargetAeons => (Flags & FlagTargetAeons) != 0;
        public bool TargetSingle => (Flags & FlagTargetSingle) != 0;
        public bool KeyItemsEnabled => (Flags & FlagKeyItemsEnabled) != 0;
        public bool SubMenuOpen => (Flags & FlagSubMenuOpen) != 0;

        public bool IsBarEntryEnabled(int index) =>
            (uint)index < BarCount && (index != 3 || KeyItemsEnabled);

        public bool IsTargetValid(int row) =>
            (uint)row < (uint)TargetCount && (TargetMask & (1 << (row & 15))) != 0;

        public void Clear()
        {
            Update = 0;
            Flags = 0;
            Focus = ItemsFocus.Transition;
            ListView = ItemsListView.Items;
            CtrlState = 0;
            BarCount = 0;
            BarCursor = -1;
            SortCount = 0;
            SortCursor = -1;
            ListTotal = 0;
            ListRows = 0;
            ListTop = 0;
            ListVisibleRows = 10;
            ListCursor = -1;
            ListPicked = -1;
            ListColumns = 2;
            PickCount = 0;
            TargetCount = 0;
            TargetCursor = -1;
            TargetMask = 0;
            TargetItemId = 0;
            TargetUseKind = 0;
            KeyItemCounter = 0;
            MainMask = 0;
            Array.Clear(Targets, 0, Targets.Length);
            Array.Clear(Items, 0, Items.Length);
            Array.Clear(Gear, 0, Gear.Length);
            for (int i = 0; i < BarLabels.Length; i++) BarLabels[i] = Array.Empty<byte>();
            for (int i = 0; i < SortLabels.Length; i++) SortLabels[i] = Array.Empty<byte>();
            Help = Array.Empty<byte>();
        }

        public void CopyFrom(ItemsState src)
        {
            Update = src.Update;
            Flags = src.Flags;
            Focus = src.Focus;
            ListView = src.ListView;
            CtrlState = src.CtrlState;
            BarCount = src.BarCount;
            BarCursor = src.BarCursor;
            SortCount = src.SortCount;
            SortCursor = src.SortCursor;
            ListTotal = src.ListTotal;
            ListRows = src.ListRows;
            ListTop = src.ListTop;
            ListVisibleRows = src.ListVisibleRows;
            ListCursor = src.ListCursor;
            ListPicked = src.ListPicked;
            ListColumns = src.ListColumns;
            PickCount = src.PickCount;
            TargetCount = src.TargetCount;
            TargetCursor = src.TargetCursor;
            TargetMask = src.TargetMask;
            TargetItemId = src.TargetItemId;
            TargetUseKind = src.TargetUseKind;
            KeyItemCounter = src.KeyItemCounter;
            MainMask = src.MainMask;
            Array.Copy(src.Targets, Targets, MaxTargets);
            Array.Copy(src.Items, Items, MaxItems);
            Array.Copy(src.Gear, Gear, MaxGear);
            for (int i = 0; i < BarLabels.Length; i++) BarLabels[i] = CopyBytes(src.BarLabels[i]);
            for (int i = 0; i < SortLabels.Length; i++) SortLabels[i] = CopyBytes(src.SortLabels[i]);
            Help = CopyBytes(src.Help);
        }

        /// <summary>Decodes an <c>"FXIT"</c> v1 record in place.</summary>
        public bool Parse(byte[] data, int length)
        {
            if (data == null || length < HeaderBytes || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, length);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'I' || span[3] != (byte)'T')
                return false;
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            ushort headerBytes = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            if (version != WireVersion || headerBytes != HeaderBytes) return false;

            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(12, 2));
            Focus = (ItemsFocus)span[14];
            ListView = (ItemsListView)span[15];
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16, 4));
            BarCount = Math.Min(span[20], (byte)MaxBarEntries);
            BarCursor = (sbyte)span[21];
            SortCount = Math.Min(span[22], (byte)MaxSortEntries);
            SortCursor = (sbyte)span[23];
            int entryCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(24, 2));
            ListRows = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(26, 2));
            ListTop = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(28, 2));
            ListVisibleRows = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(30, 2));
            ListCursor = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(32, 2));
            ListPicked = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(34, 2));
            ListColumns = span[36] == 0 ? (byte)2 : span[36];
            PickCount = span[37];
            int targetCount = Math.Min((int)span[38], MaxTargets);
            TargetCursor = (sbyte)span[39];
            TargetMask = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(40, 2));
            TargetItemId = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(42, 2));
            TargetUseKind = span[44];
            KeyItemCounter = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(46, 2));
            MainMask = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(48, 4));

            int pos = HeaderBytes;
            int targetsBytes = targetCount * TargetBytes;
            if (pos + targetsBytes > length) return false;
            TargetCount = targetCount;
            for (int i = 0; i < targetCount; i++)
            {
                var t = span.Slice(pos, TargetBytes);
                Targets[i] = new ItemsTargetRow
                {
                    ChrId = t[0],
                    MemberFlags = t[1],
                    Hp = BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(4, 4)),
                    MaxHp = BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(8, 4)),
                    Mp = BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(12, 4)),
                    MaxMp = BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(16, 4)),
                };
                pos += TargetBytes;
            }

            if (ListView == ItemsListView.Gear)
            {
                int maxCount = Math.Min(entryCount, MaxGear);
                int bytes = entryCount * GearEntryBytes;
                if (pos + bytes > length) return false;
                ListTotal = maxCount;
                for (int i = 0; i < maxCount; i++)
                {
                    var g = span.Slice(pos + i * GearEntryBytes, GearEntryBytes);
                    Gear[i] = new ItemsGearEntry
                    {
                        SlotId = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(0, 2)),
                        Flags = g[2],
                        OwnerChr = g[3],
                        GearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(g.Slice(4, 4)),
                        EquippedBy = g[8],
                        Slots = g[9],
                        Power = g[10],
                        Crit = g[11],
                        Ability0 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(12, 2)),
                        Ability1 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(14, 2)),
                        Ability2 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(16, 2)),
                        Ability3 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(18, 2)),
                    };
                }
                pos += bytes;
            }
            else
            {
                int maxCount = Math.Min(entryCount, MaxItems);
                int bytes = entryCount * ItemEntryBytes;
                if (pos + bytes > length) return false;
                ListTotal = maxCount;
                for (int i = 0; i < maxCount; i++)
                {
                    var it = span.Slice(pos + i * ItemEntryBytes, ItemEntryBytes);
                    Items[i] = new ItemsListEntry
                    {
                        Id = BinaryPrimitives.ReadUInt16LittleEndian(it.Slice(0, 2)),
                        Count = it[2],
                        Usable = it[3],
                    };
                }
                pos += bytes;
            }

            for (int i = 0; i < MaxBarEntries; i++)
            {
                if (!ReadBytes(span, ref pos, ref BarLabels[i])) return false;
            }
            for (int i = 0; i < MaxSortEntries; i++)
            {
                if (!ReadBytes(span, ref pos, ref SortLabels[i])) return false;
            }
            if (!ReadBytes(span, ref pos, ref Help)) return false;
            return true;
        }

        /// <summary>Encodes this state into an <c>"FXIT"</c> v1 byte array (for EditMode tests).</summary>
        public byte[] Encode()
        {
            int targetCount = Math.Clamp(TargetCount, 0, MaxTargets);
            int entryCount = ListView == ItemsListView.Gear
                ? Math.Clamp(ListTotal, 0, MaxGear)
                : Math.Clamp(ListTotal, 0, MaxItems);
            int entryBytes = ListView == ItemsListView.Gear
                ? entryCount * GearEntryBytes
                : entryCount * ItemEntryBytes;
            int stringBytes = 0;
            for (int i = 0; i < MaxBarEntries; i++) stringBytes += 2 + (BarLabels[i]?.Length ?? 0);
            for (int i = 0; i < MaxSortEntries; i++) stringBytes += 2 + (SortLabels[i]?.Length ?? 0);
            stringBytes += 2 + (Help?.Length ?? 0);

            var buf = new byte[HeaderBytes + targetCount * TargetBytes + entryBytes + stringBytes];
            var span = new Span<byte>(buf);
            span[0] = (byte)'F';
            span[1] = (byte)'X';
            span[2] = (byte)'I';
            span[3] = (byte)'T';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), HeaderBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), Flags);
            span[14] = (byte)Focus;
            span[15] = (byte)ListView;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), CtrlState);
            span[20] = Math.Min(BarCount, (byte)MaxBarEntries);
            span[21] = (byte)(sbyte)BarCursor;
            span[22] = Math.Min(SortCount, (byte)MaxSortEntries);
            span[23] = (byte)(sbyte)SortCursor;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(24, 2), (ushort)entryCount);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(26, 2), (ushort)Math.Max(0, ListRows));
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(28, 2), (short)ListTop);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(30, 2), (ushort)Math.Max(0, ListVisibleRows));
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(32, 2), (short)ListCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(34, 2), (short)ListPicked);
            span[36] = ListColumns;
            span[37] = PickCount;
            span[38] = (byte)targetCount;
            span[39] = (byte)(sbyte)TargetCursor;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(40, 2), TargetMask);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(42, 2), TargetItemId);
            span[44] = TargetUseKind;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(46, 2), KeyItemCounter);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(48, 4), MainMask);

            int pos = HeaderBytes;
            for (int i = 0; i < targetCount; i++)
            {
                var t = span.Slice(pos, TargetBytes);
                t[0] = Targets[i].ChrId;
                t[1] = Targets[i].MemberFlags;
                BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(4, 4), Targets[i].Hp);
                BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(8, 4), Targets[i].MaxHp);
                BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(12, 4), Targets[i].Mp);
                BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(16, 4), Targets[i].MaxMp);
                pos += TargetBytes;
            }

            if (ListView == ItemsListView.Gear)
            {
                for (int i = 0; i < entryCount; i++)
                {
                    var g = span.Slice(pos, GearEntryBytes);
                    BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(0, 2), Gear[i].SlotId);
                    g[2] = Gear[i].Flags;
                    g[3] = Gear[i].OwnerChr;
                    BinaryPrimitives.WriteUInt32LittleEndian(g.Slice(4, 4), Gear[i].GearNameRec);
                    g[8] = Gear[i].EquippedBy;
                    g[9] = Gear[i].Slots;
                    g[10] = Gear[i].Power;
                    g[11] = Gear[i].Crit;
                    BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(12, 2), Gear[i].Ability0);
                    BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(14, 2), Gear[i].Ability1);
                    BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(16, 2), Gear[i].Ability2);
                    BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(18, 2), Gear[i].Ability3);
                    pos += GearEntryBytes;
                }
            }
            else
            {
                for (int i = 0; i < entryCount; i++)
                {
                    var it = span.Slice(pos, ItemEntryBytes);
                    BinaryPrimitives.WriteUInt16LittleEndian(it.Slice(0, 2), Items[i].Id);
                    it[2] = Items[i].Count;
                    it[3] = Items[i].Usable;
                    pos += ItemEntryBytes;
                }
            }

            for (int i = 0; i < MaxBarEntries; i++) WriteBytes(span, ref pos, BarLabels[i]);
            for (int i = 0; i < MaxSortEntries; i++) WriteBytes(span, ref pos, SortLabels[i]);
            WriteBytes(span, ref pos, Help);
            return buf;
        }

        private static bool ReadBytes(ReadOnlySpan<byte> span, ref int pos, ref byte[] target)
        {
            if (pos + 2 > span.Length) return false;
            int len = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2));
            pos += 2;
            if (pos + len > span.Length) return false;
            if (len == 0)
            {
                if (target.Length != 0) target = Array.Empty<byte>();
                return true;
            }
            bool same = target.Length == len;
            if (same)
            {
                for (int i = 0; i < len; i++)
                {
                    if (target[i] != span[pos + i]) { same = false; break; }
                }
            }
            if (!same)
            {
                target = new byte[len];
                span.Slice(pos, len).CopyTo(target);
            }
            pos += len;
            return true;
        }

        private static void WriteBytes(Span<byte> span, ref int pos, byte[]? bytes)
        {
            int len = bytes?.Length ?? 0;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), (ushort)len);
            pos += 2;
            if (len > 0)
            {
                new ReadOnlySpan<byte>(bytes!, 0, len).CopyTo(span.Slice(pos, len));
                pos += len;
            }
        }

        private static byte[] CopyBytes(byte[]? src)
        {
            if (src == null || src.Length == 0) return Array.Empty<byte>();
            var dst = new byte[src.Length];
            Array.Copy(src, dst, src.Length);
            return dst;
        }
    }
}
