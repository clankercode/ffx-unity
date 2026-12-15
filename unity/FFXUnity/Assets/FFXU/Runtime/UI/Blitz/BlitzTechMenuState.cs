// FFXU (lane B389, blitz-tech-menu): decoded read-only state of bltz0200's Set Techs menu ("FXBT" v1, 172 bytes).
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// Decoded read-only snapshot of <c>bltz0200</c>'s Set Techs menu (<c>ffxu_blitz_tech_menu</c>,
    /// <c>native/include/ffx_unity_blitz.h</c>): chosen slot/player, current HP (after passive tech costs), base HP,
    /// three key techniques, up to five equipped slots, learned/uncovered bitmasks, technique HP costs, page, edit
    /// slot, and window 4 cursor. Decoded in place with zero heap allocation after construction.
    /// </summary>
    public sealed class BlitzTechMenuState
    {
        public const ushort WireVersion = 1;
        public const int WireBytes = 172;
        public const int KeyTechCount = 3;
        public const int MaxEquipped = 5;
        public const int TechCostCount = 61;
        public const int PageSize = 30;
        public const int GridChoiceCount = 32;
        public const int DropTechRow = 30;
        public const int PageToggleRow = 31;

        public const byte FlagActive = 0x01;
        public const byte FlagGridOpen = 0x02;
        public const byte FlagSlotsOpen = 0x04;
        public const byte FlagPage2 = 0x08;

        public uint Update;
        public byte Flags;
        public byte Slot = 0xff;
        public byte Player = 0xff;
        public byte EditSlot = 0xff;
        public byte Page;
        public byte SlotCount;
        public sbyte Cursor = -1;
        public short BaseHp;
        public short CurrentHp;
        public readonly byte[] KeyTechs = new byte[KeyTechCount];
        public readonly byte[] Equipped = new byte[MaxEquipped];
        public uint LearnedPage1;
        public uint LearnedPage2;
        public uint UncoveredPage1;
        public uint UncoveredPage2;
        public readonly short[] TechCosts = new short[TechCostCount];

        /// <summary>FNV-1a content hash excluding <see cref="Update"/>, so UI skips work on identical frames.</summary>
        public ulong ContentSignature { get; private set; }

        public BlitzTechMenuState() { Clear(); }

        public bool Active => (Flags & FlagActive) != 0 && Player < 60;
        public bool GridOpen => Active && (Flags & FlagGridOpen) != 0;
        public bool SlotsOpen => Active && (Flags & FlagSlotsOpen) != 0;
        public bool IsPage2 => (Flags & FlagPage2) != 0 || Page != 0;

        public int TechIdForCell(int cellIndex) =>
            (uint)cellIndex < PageSize ? (IsPage2 ? PageSize : 0) + cellIndex + 1 : 0;

        public bool IsLearned(int techId)
        {
            if (techId >= 1 && techId <= PageSize) return (LearnedPage1 & (1u << techId)) != 0;
            if (techId > PageSize && techId <= 60) return (LearnedPage2 & (1u << (techId - PageSize))) != 0;
            return false;
        }

        public bool IsUncovered(int techId)
        {
            if (techId >= 1 && techId <= PageSize) return (UncoveredPage1 & (1u << techId)) != 0;
            if (techId > PageSize && techId <= 60) return (UncoveredPage2 & (1u << (techId - PageSize))) != 0;
            return false;
        }

        public int EquippedSlotOf(int techId)
        {
            if (techId <= 0) return -1;
            int count = Math.Min((int)SlotCount, MaxEquipped);
            for (int i = 0; i < count; i++)
                if (Equipped[i] == techId) return i;
            return -1;
        }

        public bool IsEquipped(int techId) => EquippedSlotOf(techId) >= 0;

        public bool IsKeyTech(int techId)
        {
            if (techId <= 0) return false;
            for (int i = 0; i < KeyTechCount; i++)
                if (KeyTechs[i] == techId) return true;
            return false;
        }

        public short CostOf(int techId) =>
            (uint)techId < TechCostCount ? TechCosts[techId] : (short)0;

        /// <summary>
        /// Techniques whose HP cost is deducted upfront from current HP (<c>v61</c>) when equipped in
        /// <c>bltz0200</c> (<c>l2092..l2120</c>, <c>l2165..l2201</c>).
        /// </summary>
        public static bool IsPassiveHpCostTech(int techId) =>
            techId == 50 || techId == 52 || techId == 53 || techId == 54 || techId == 56 || techId == 57;

        public bool ExceedsHpToEquip(int techId)
        {
            if (!IsPassiveHpCostTech(techId)) return false;
            int newCost = CostOf(techId);
            int oldId = EditSlot < MaxEquipped ? Equipped[EditSlot] : 0;
            int oldCost = IsPassiveHpCostTech(oldId) ? CostOf(oldId) : 0;
            return CurrentHp < (newCost - oldCost);
        }

        public int LearnedCount()
        {
            int n = 0;
            for (int id = 1; id <= 60; id++)
                if (IsLearned(id) || IsEquipped(id)) n++;
            return n;
        }

        public void Clear()
        {
            Update = 0;
            Flags = 0;
            Slot = 0xff;
            Player = 0xff;
            EditSlot = 0xff;
            Page = 0;
            SlotCount = 0;
            Cursor = -1;
            BaseHp = 0;
            CurrentHp = 0;
            Array.Clear(KeyTechs, 0, KeyTechCount);
            Array.Clear(Equipped, 0, MaxEquipped);
            LearnedPage1 = 0;
            LearnedPage2 = 0;
            UncoveredPage1 = 0;
            UncoveredPage2 = 0;
            Array.Clear(TechCosts, 0, TechCostCount);
            ContentSignature = 0;
        }

        /// <summary>
        /// Decodes <paramref name="buffer"/>'s first <paramref name="length"/> bytes; returns false (and clears)
        /// when not a complete v1 <c>"FXBT"</c> record.
        /// </summary>
        public bool Decode(byte[] buffer, int length)
        {
            if (buffer == null || length < WireBytes || buffer.Length < WireBytes
                || buffer[0] != (byte)'F' || buffer[1] != (byte)'X' || buffer[2] != (byte)'B' || buffer[3] != (byte)'T')
            {
                Clear();
                return false;
            }
            var b = new ReadOnlySpan<byte>(buffer, 0, WireBytes);
            if (BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(4)) != WireVersion
                || BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(6)) != WireBytes)
            {
                Clear();
                return false;
            }
            Update = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(8));
            Flags = b[12];
            Slot = b[13];
            Player = b[14];
            EditSlot = b[15];
            Page = b[16];
            SlotCount = (byte)Math.Min((int)b[17], MaxEquipped);
            Cursor = unchecked((sbyte)b[18]);
            BaseHp = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(20));
            CurrentHp = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(22));
            for (int i = 0; i < KeyTechCount; i++) KeyTechs[i] = b[24 + i];
            for (int i = 0; i < MaxEquipped; i++) Equipped[i] = b[27 + i];
            LearnedPage1 = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(32));
            LearnedPage2 = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(36));
            UncoveredPage1 = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(40));
            UncoveredPage2 = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(44));
            for (int i = 0; i < TechCostCount; i++)
                TechCosts[i] = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(48 + 2 * i));

            // FNV-1a over payload bytes 12..170 (excluding Update so idle frames keep the same signature)
            ulong hash = 14695981039346656037UL;
            for (int i = 12; i < 170; i++)
            {
                hash ^= b[i];
                hash *= 1099511628211UL;
            }
            ContentSignature = hash;
            return true;
        }
    }
}
