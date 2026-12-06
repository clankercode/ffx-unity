#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.Shop
{
    /// <summary>Active sub-page of a game shop (matches <c>native/include/ffx_unity_shop.h</c>).</summary>
    public enum ShopPage : byte
    {
        Closed = 0,
        Command = 1,
        BuyList = 2,
        SellList = 3,
        BuyQty = 4,
        SellQty = 5,
        BuyConfirm = 6,
        EquipConfirm = 7,
        SellConfirm = 8,
        Notice = 9,
    }

    /// <summary>Party member's currently worn weapon or armour, for weapon-shop comparison.</summary>
    public struct ShopWornGear
    {
        public bool Valid;
        public byte JoinFlags;
        public ushort SlotId;
        public uint GearNameRec;
        public byte Formula;
        public byte Power;
        public byte Crit;
        public byte Slots;
        public ushort Ability0, Ability1, Ability2, Ability3;

        /// <summary>Character is currently in the active/reserve party (<c>ply_save + 0x2c</c> bit 0).</summary>
        public bool InParty => (JoinFlags & 1) != 0;
        /// <summary>Character has joined the party (<c>ply_save + 0x2c</c> bit 4).</summary>
        public bool HasJoined => (JoinFlags & 0x10) != 0;

        public ushort Ability(int i) => i switch
        {
            0 => Ability0,
            1 => Ability1,
            2 => Ability2,
            3 => Ability3,
            _ => 0xff,
        };
    }

    /// <summary>One buy-stock or sell-inventory row decoded from <c>"FXSH"</c>.</summary>
    public struct ShopEntry
    {
        public const byte FlagCanBuy = 0x01;
        public const byte FlagIsGear = 0x02;
        public const byte FlagIsArmor = 0x04;
        public const byte FlagEquipped = 0x08;
        public const byte FlagSellable = 0x10;
        public const byte FlagEmpty = 0x20;

        public ushort Id;
        public byte Flags;
        public byte Held;
        public int Price;
        public uint GearNameRec;
        public byte OwnerChr;
        public byte EquippedBy;
        public byte Formula;
        public byte Power;
        public byte Crit;
        public byte Slots;
        public ushort EquipFlags;
        public ushort Ability0, Ability1, Ability2, Ability3;

        public bool CanBuy => (Flags & FlagCanBuy) != 0;
        public bool IsGear => (Flags & FlagIsGear) != 0;
        public bool IsArmor => (Flags & FlagIsArmor) != 0;
        public bool Equipped => (Flags & FlagEquipped) != 0;
        public bool Sellable => (Flags & FlagSellable) != 0;
        public bool IsEmpty => (Flags & FlagEmpty) != 0;

        public ushort Ability(int i) => i switch
        {
            0 => Ability0,
            1 => Ability1,
            2 => Ability2,
            3 => Ability3,
            _ => 0xff,
        };
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's active item or weapon/armour shop (<c>"FXSH"</c> v1, lane B102).
    /// Separate from UI drawing so a future Lua UI mod (B91) can read the same state model directly.
    /// </summary>
    public sealed class ShopState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 80;
        public const int WornSlots = 14;
        public const int WornBytes = 20;
        public const int EntryBytes = 28;
        public const uint WeaponShopMask = 0x1000u;
        public const uint ItemShopMask = 0x2000u;
        public const uint ShopMask = WeaponShopMask | ItemShopMask;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagWeaponShop = 0x02;
        public const ushort FlagReady = 0x04;
        public const ushort FlagInputReady = 0x08;
        public const ushort FlagFreeEquipSlot = 0x10;
        public const ushort FlagDialogOpen = 0x20;
        public const ushort FlagDialogYesNo = 0x40;
        public const ushort FlagListScrolling = 0x80;

        public ushort Flags;
        public uint Update;
        public uint ShopId;
        public int ShopRatio = 100;
        public uint Gil;
        public uint CtrlState;
        public ShopPage Page;
        public byte ActiveTab;
        public sbyte CmdAnswer;
        public byte ListColumns = 1;
        public short CmdCursor;
        public short ListCursor = -1;
        public short ListFirst;
        public ushort ListVisible;
        public ushort ListCount;
        public ushort EquipUsed;
        public ushort EquipMax = 200;
        public ushort DialogCursor = 1;
        public short Qty;
        public short QtyMax;
        public ushort QtyOwned;
        public ushort QtyItemId;
        public int QtyUnitPrice;
        public int QtyTotal;
        public uint QtyGearNameRec;
        public byte QtyOwnerChr = 0xff;
        public byte CompareChr = 0xff;

        public readonly ShopWornGear[] Worn = new ShopWornGear[WornSlots];
        public byte[] Help = Array.Empty<byte>();
        public readonly byte[][] CmdLabels = { Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>() };
        public byte[] DialogText = Array.Empty<byte>();
        public byte[] DialogYes = Array.Empty<byte>();
        public byte[] DialogNo = Array.Empty<byte>();
        public readonly List<ShopEntry> Buy = new List<ShopEntry>(16);
        public readonly List<ShopEntry> Sell = new List<ShopEntry>(64);

        public bool Open => (Flags & FlagOpen) != 0;
        public bool IsWeaponShop => (Flags & FlagWeaponShop) != 0;
        public bool Ready => (Flags & FlagReady) != 0;
        public bool InputReady => (Flags & FlagInputReady) != 0;
        public bool HasFreeEquipSlot => (Flags & FlagFreeEquipSlot) != 0;
        public bool DialogOpen => (Flags & FlagDialogOpen) != 0;
        public bool DialogIsYesNo => (Flags & FlagDialogYesNo) != 0;
        public bool ListScrolling => (Flags & FlagListScrolling) != 0;

        public void Clear()
        {
            Flags = 0;
            Update = 0;
            ShopId = 0;
            ShopRatio = 100;
            Gil = 0;
            CtrlState = 0;
            Page = ShopPage.Closed;
            ActiveTab = 0;
            CmdAnswer = 0;
            ListColumns = 1;
            CmdCursor = 0;
            ListCursor = -1;
            ListFirst = 0;
            ListVisible = 0;
            ListCount = 0;
            EquipUsed = 0;
            EquipMax = 200;
            DialogCursor = 1;
            Qty = 0;
            QtyMax = 0;
            QtyOwned = 0;
            QtyItemId = 0;
            QtyUnitPrice = 0;
            QtyTotal = 0;
            QtyGearNameRec = 0;
            QtyOwnerChr = 0xff;
            CompareChr = 0xff;
            Array.Clear(Worn, 0, Worn.Length);
            Help = Array.Empty<byte>();
            CmdLabels[0] = Array.Empty<byte>();
            CmdLabels[1] = Array.Empty<byte>();
            CmdLabels[2] = Array.Empty<byte>();
            DialogText = Array.Empty<byte>();
            DialogYes = Array.Empty<byte>();
            DialogNo = Array.Empty<byte>();
            Buy.Clear();
            Sell.Clear();
        }

        /// <summary>Copies all decoded fields from <paramref name="src"/> (used by EditMode/UI staging tests).</summary>
        public void CopyFrom(ShopState src)
        {
            Flags = src.Flags;
            Update = src.Update;
            ShopId = src.ShopId;
            ShopRatio = src.ShopRatio;
            Gil = src.Gil;
            CtrlState = src.CtrlState;
            Page = src.Page;
            ActiveTab = src.ActiveTab;
            CmdAnswer = src.CmdAnswer;
            ListColumns = src.ListColumns;
            CmdCursor = src.CmdCursor;
            ListCursor = src.ListCursor;
            ListFirst = src.ListFirst;
            ListVisible = src.ListVisible;
            ListCount = src.ListCount;
            EquipUsed = src.EquipUsed;
            EquipMax = src.EquipMax;
            DialogCursor = src.DialogCursor;
            Qty = src.Qty;
            QtyMax = src.QtyMax;
            QtyOwned = src.QtyOwned;
            QtyItemId = src.QtyItemId;
            QtyUnitPrice = src.QtyUnitPrice;
            QtyTotal = src.QtyTotal;
            QtyGearNameRec = src.QtyGearNameRec;
            QtyOwnerChr = src.QtyOwnerChr;
            CompareChr = src.CompareChr;
            Array.Copy(src.Worn, Worn, WornSlots);
            Help = src.Help;
            CmdLabels[0] = src.CmdLabels[0];
            CmdLabels[1] = src.CmdLabels[1];
            CmdLabels[2] = src.CmdLabels[2];
            DialogText = src.DialogText;
            DialogYes = src.DialogYes;
            DialogNo = src.DialogNo;
            Buy.Clear();
            Buy.AddRange(src.Buy);
            Sell.Clear();
            Sell.AddRange(src.Sell);
        }

        /// <summary>Gets party member <paramref name="chr"/>'s worn weapon (<paramref name="armor"/>=false) or armour.</summary>
        public ShopWornGear GetWorn(int chr, bool armor)
        {
            if (chr < 0 || chr >= 7) return default;
            return Worn[chr * 2 + (armor ? 1 : 0)];
        }

        /// <summary>Decodes an <c>"FXSH"</c> v1 record in place. Returns false on truncated or invalid input.</summary>
        public bool Parse(byte[] data, int length)
        {
            if (data == null || length < HeaderBytes + WORN_TOTAL_BYTES || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, length);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'S' || span[3] != (byte)'H')
                return false;
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            if (version != WireVersion) return false;

            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            ShopId = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12, 4));
            ShopRatio = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(16, 4));
            Gil = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20, 4));
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(24, 4));
            Page = (ShopPage)span[28];
            ActiveTab = span[29];
            CmdAnswer = unchecked((sbyte)span[30]);
            ListColumns = span[31] == 0 ? (byte)1 : span[31];
            CmdCursor = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(32, 2));
            ListCursor = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(34, 2));
            ListFirst = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(36, 2));
            ListVisible = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(38, 2));
            ListCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(40, 2));
            EquipUsed = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(42, 2));
            EquipMax = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(44, 2));
            DialogCursor = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(46, 2));
            Qty = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(48, 2));
            QtyMax = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(50, 2));
            QtyOwned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(52, 2));
            QtyItemId = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(54, 2));
            QtyUnitPrice = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(56, 4));
            QtyTotal = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(60, 4));
            QtyGearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(64, 4));
            QtyOwnerChr = span[68];
            CompareChr = span[69];
            int buyCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(70, 2));
            int sellCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(72, 2));

            int off = HeaderBytes;
            for (int i = 0; i < WornSlots; i++)
            {
                Worn[i] = new ShopWornGear
                {
                    Valid = span[off] != 0,
                    JoinFlags = span[off + 1],
                    SlotId = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off + 2, 2)),
                    GearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(off + 4, 4)),
                    Formula = span[off + 8],
                    Power = span[off + 9],
                    Crit = span[off + 10],
                    Slots = span[off + 11],
                    Ability0 = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off + 12, 2)),
                    Ability1 = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off + 14, 2)),
                    Ability2 = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off + 16, 2)),
                    Ability3 = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off + 18, 2)),
                };
                off += WornBytes;
            }

            if (!ReadBytes(span, ref off, ref Help)) { Clear(); return false; }
            for (int i = 0; i < 3; i++)
                if (!ReadBytes(span, ref off, ref CmdLabels[i])) { Clear(); return false; }
            if (!ReadBytes(span, ref off, ref DialogText)) { Clear(); return false; }
            if (!ReadBytes(span, ref off, ref DialogYes)) { Clear(); return false; }
            if (!ReadBytes(span, ref off, ref DialogNo)) { Clear(); return false; }

            if (off + (long)(buyCount + sellCount) * EntryBytes > length) { Clear(); return false; }
            Buy.Clear();
            for (int i = 0; i < buyCount; i++)
            {
                Buy.Add(ReadEntry(span.Slice(off, EntryBytes)));
                off += EntryBytes;
            }
            Sell.Clear();
            for (int i = 0; i < sellCount; i++)
            {
                Sell.Add(ReadEntry(span.Slice(off, EntryBytes)));
                off += EntryBytes;
            }
            return true;
        }

        private const int WORN_TOTAL_BYTES = WornSlots * WornBytes;

        private static bool ReadBytes(ReadOnlySpan<byte> span, ref int off, ref byte[] target)
        {
            if (off + 2 > span.Length) return false;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off, 2));
            off += 2;
            if (off + n > span.Length) return false;
            if (n == 0)
            {
                if (target.Length != 0) target = Array.Empty<byte>();
                return true;
            }
            if (target.Length == n && span.Slice(off, n).SequenceEqual(target))
            {
                off += n;
                return true;
            }
            target = span.Slice(off, n).ToArray();
            off += n;
            return true;
        }

        private static ShopEntry ReadEntry(ReadOnlySpan<byte> s) => new ShopEntry
        {
            Id = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(0, 2)),
            Flags = s[2],
            Held = s[3],
            Price = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(4, 4)),
            GearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(8, 4)),
            OwnerChr = s[12],
            EquippedBy = s[13],
            Formula = s[14],
            Power = s[15],
            Crit = s[16],
            Slots = s[17],
            EquipFlags = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(18, 2)),
            Ability0 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(20, 2)),
            Ability1 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(22, 2)),
            Ability2 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(24, 2)),
            Ability3 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(26, 2)),
        };
    }
}
