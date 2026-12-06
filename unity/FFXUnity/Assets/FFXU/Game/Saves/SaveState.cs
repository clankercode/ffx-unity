// SPDX-License-Identifier: MIT OR Apache-2.0
// Offsets from ffx-rust 0bdfabe4: docs/formats/save.md ("The game state block", "ply_save") and
// ffx-state/src/read.rs (`save`, the fields the game-state API's Save exposes).
using System;
using System.Buffers.Binary;
using System.IO;

namespace FFXU.Game.Saves
{
    /// <summary>
    /// The game state block (<c>g_SaveData</c>, <c>0x68c0</c> bytes in a PC save at <c>+0x40</c>): read only, offsets
    /// relative to the block. These are the fields the native snapshot's <c>Save</c> and <c>World</c> carry too, so a
    /// decode from a save file can be compared with the game's memory after the load.
    /// </summary>
    public readonly ref struct SaveState
    {
        /// <summary>The block's length in a PC save and in the game's memory.</summary>
        public const int Size = SaveFile.StateSize;
        /// <summary>The block's length in a developer save (the PC block without its unchecked 0x408-byte tail).</summary>
        public const int ViewerSize = SaveFile.StateSize - SaveFile.TailLength;
        public const int TimeOffset = 0xbc, GilOffset = 0x3d48, FrontlineOffset = 0x3d58, BacklineOffset = 0x3d5b;
        public const int SharedCommandsOffset = 0x3d6c, ItemIdsOffset = 0x3ecc, ItemCountsOffset = 0x40cc, ItemSlots = 256;
        public const int KeyItemsOffset = 0x448c, PlyOffset = 0x55cc, PlySize = 0x94, PlyCount = 18;
        public const int NamesOffset = 0x634c, NameSize = 20, ScenarioOffset = 0xbec;
        public const int FrontlineLength = 3, BacklineLength = 17, KeyItemsLength = 16, SharedCommandsLength = 56;

        private readonly ReadOnlySpan<byte> _b;

        /// <summary>Reads a block of at least <see cref="ViewerSize"/> bytes (a PC block, a developer save's or memory).</summary>
        public SaveState(ReadOnlySpan<byte> block)
        {
            if (block.Length < ViewerSize) throw new InvalidDataException($"a save state block needs 0x{ViewerSize:x} bytes, not 0x{block.Length:x}");
            _b = block;
        }

        public ushort Map => U16(0);
        public ushort PreviousMap => U16(2);
        public byte Entrance => _b[0x0c];
        /// <summary>The map and entrance the game goes to after a load (<c>+0xba</c>, <c>+0xb8</c>; a developer save's start).</summary>
        public ushort ReturnMap => U16(0xba);
        public ushort ReturnEntrance => U16(0xb8);
        public ushort Scenario => U16(ScenarioOffset);
        public uint PlayTime => U32(TimeOffset);
        public uint Gil => U32(GilOffset);
        public ReadOnlySpan<byte> Frontline => _b.Slice(FrontlineOffset, FrontlineLength);
        public ReadOnlySpan<byte> Backline => _b.Slice(BacklineOffset, BacklineLength);
        public ReadOnlySpan<byte> KeyItems => _b.Slice(KeyItemsOffset, KeyItemsLength);
        public ReadOnlySpan<byte> SharedCommands => _b.Slice(SharedCommandsOffset, SharedCommandsLength);
        /// <summary>Atel's variable storage 0 (from <c>+0x1ec</c>; <see cref="SaveFields"/> offsets index it).</summary>
        public ReadOnlySpan<byte> ScriptStorage => _b[SaveFile.ScriptStorageOffset..];
        public ushort ItemId(int slot) => U16(ItemIdsOffset + 2 * Slot(slot));
        public byte ItemCount(int slot) => _b[ItemCountsOffset + Slot(slot)];
        public Ply Character(int index) =>
            index >= 0 && index < PlyCount ? new Ply(_b.Slice(PlyOffset + PlySize * index, PlySize)) : throw new ArgumentOutOfRangeException(nameof(index));
        /// <summary>Character <paramref name="index"/>'s name in the game's encoding, without its 0.</summary>
        public ReadOnlySpan<byte> Name(int index)
        {
            if (index < 0 || index >= PlyCount) throw new ArgumentOutOfRangeException(nameof(index));
            var raw = _b.Slice(NamesOffset + NameSize * index, NameSize);
            int end = raw.IndexOf((byte)0);
            return end < 0 ? raw : raw[..end];
        }

        private static int Slot(int slot) => slot >= 0 && slot < ItemSlots ? slot : throw new ArgumentOutOfRangeException(nameof(slot));
        private ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_b[at..]);
        private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_b[at..]);

        /// <summary>One character's record (<c>ply_save</c>, <c>0x94</c> bytes).</summary>
        public readonly ref struct Ply
        {
            private readonly ReadOnlySpan<byte> _p;
            internal Ply(ReadOnlySpan<byte> record) => _p = record;
            public uint TotalAp => U32(0x14);
            public uint Ap => U32(0x18);
            public uint Hp => U32(0x1c);
            public uint Mp => U32(0x20);
            public uint MaxHp => U32(0x24);
            public uint MaxMp => U32(0x28);
            public bool Joined => (_p[0x2c] & 1) != 0;
            public byte Weapon => _p[0x2d];
            public byte Armour => _p[0x2e];
            public ReadOnlySpan<byte> Stats => _p.Slice(0x2f, 8);
            public byte OverdriveMode => _p[0x38];
            public byte LimitCharge => _p[0x39];
            public byte LimitChargeMax => _p[0x3a];
            public byte SphereLevels => _p[0x3b];
            public ReadOnlySpan<byte> Commands => _p.Slice(0x3e, 12);
            public uint OverdriveModes => U32(0x88);
            private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_p[at..]);
        }
    }

    /// <summary>
    /// A developer save (<c>ffx_data/gamedata/ps3data/savesforviewer/1</c>..<c>110</c> in the archive,
    /// <c>0x64f8</c> bytes): the PC save's 0x40-byte header and its state block without the 0x408-byte tail.
    /// <c>TkDebugLoadViewerSave</c> (<c>0x008b55e0</c>) copies the block to <c>g_SaveData</c> and jumps to its
    /// return map and entrance (save <c>0x97</c> excepted: it is not in the archive).
    /// </summary>
    public sealed class ViewerSave
    {
        public const int FileSize = SaveFile.StateOffset + SaveState.ViewerSize;
        /// <summary>The archive path of developer save <paramref name="n"/> (1..110).</summary>
        public static string ArchivePath(int n) => n is >= 1 and <= 110
            ? $"ffx_data/gamedata/ps3data/savesforviewer/{n}" : throw new ArgumentOutOfRangeException(nameof(n));

        private readonly byte[] _bytes;
        private ViewerSave(byte[] bytes) => _bytes = bytes;

        /// <summary>Reads a developer save by its size: 0x64f8 bytes, or a full 0x6900-byte PC save.</summary>
        public static ViewerSave Parse(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length != FileSize && bytes.Length != SaveFile.FileSize)
                throw new InvalidDataException($"Expected a 0x{FileSize:x}-byte developer save, not 0x{bytes.Length:x}");
            return new ViewerSave(bytes.ToArray());
        }

        public SaveState State => new(_bytes.AsSpan(SaveFile.StateOffset));
        public ReadOnlySpan<byte> Header => _bytes.AsSpan(0, SaveFile.StateOffset);
    }
}
