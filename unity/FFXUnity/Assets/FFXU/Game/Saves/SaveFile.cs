// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from ffx-rust 0bdfabe4: docs/formats/save.md and ffx-harness/src/saves.rs.
using System;
using System.Buffers.Binary;
using System.IO;

namespace FFXU.Game.Saves
{
    /// <summary>A Steam HD Remaster save. Unknown bytes are preserved, including the unchecked tail.</summary>
    public sealed class SaveFile
    {
        public const int FileSize = 0x6900;
        public const int StateOffset = 0x40;
        public const int StateSize = 0x68c0;
        public const int ScriptStorageOffset = 0x1ec;
        public const int TailLength = 0x408;
        private const int CrcLength = 0x64b8, CrcWordOffset = 0x64f4, CrcHalfOffset = 0x1a;
        private static readonly ushort[] CrcTable = MakeCrcTable();
        private readonly byte[] _bytes;
        private SaveFile(byte[] bytes) => _bytes = bytes;

        /// <summary>Reads the PC format by size; check <see cref="HasValidChecksum"/> separately.</summary>
        public static SaveFile Parse(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length != FileSize) throw new InvalidDataException("Expected a 0x6900-byte FFX PC save");
            return new SaveFile(bytes.ToArray());
        }
        public static SaveFile Read(Stream source)
        {
            var bytes = new byte[FileSize];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int got = source.Read(bytes, offset, bytes.Length - offset);
                if (got == 0) throw new InvalidDataException("Truncated FFX PC save");
                offset += got;
            }
            if (source.ReadByte() != -1) throw new InvalidDataException("Trailing data after FFX PC save");
            return new SaveFile(bytes);
        }

        public ReadOnlySpan<byte> Header => _bytes.AsSpan(0, StateOffset);
        public ReadOnlySpan<byte> State => _bytes.AsSpan(StateOffset, StateSize);
        public ReadOnlySpan<byte> ScriptStorage => State[ScriptStorageOffset..];
        public ReadOnlySpan<byte> Tail => State[^TailLength..];
        /// <summary>The state block's named fields (<see cref="SaveState"/>).</summary>
        public SaveState Fields => new(State);
        public uint Counter => U32(0);
        public ReadOnlySpan<byte> PartyPreview => Header.Slice(5, 7);
        public byte Language => Header[0x0c];
        public uint PlayTime => U32(0x10);
        public uint Gil => U32(0x14);
        public ushort Location => U16(0x18);
        public ushort Version => U16(0x1c);
        public ReadOnlySpan<byte> PlayerName
        {
            get
            {
                var name = Header[0x20..];
                int end = name.IndexOf((byte)0);
                return end < 0 ? name : name[..end];
            }
        }
        public ushort Map => U16(StateOffset);
        public ushort PreviousMap => U16(StateOffset + 2);
        public byte Entrance => State[0x0c];
        public ushort ReturnMap => U16(StateOffset + 0xba);
        public ushort ReturnEntrance => U16(StateOffset + 0xb8);
        public ushort StoryProgress => U16(StateOffset + ScriptStorageOffset + SaveFields.StoryProgress);
        public ushort HeaderChecksum => U16(CrcHalfOffset);
        public uint StateChecksum => U32(CrcWordOffset);
        public ushort ComputedChecksum
        {
            get
            {
                ushort crc = 0xffff;
                for (int i = StateOffset; i < StateOffset + CrcLength; i++)
                {
                    byte value = i >= CrcWordOffset ? (byte)0 : _bytes[i];
                    crc = unchecked((ushort)((crc << 8) ^ CrcTable[(crc >> 8) ^ value]));
                }
                return unchecked((ushort)~crc);
            }
        }
        public bool HasValidChecksum => HeaderChecksum == StateChecksum && HeaderChecksum == ComputedChecksum;

        public byte[] ToArray() => (byte[])_bytes.Clone();
        public void Write(Stream destination) => destination.Write(_bytes, 0, _bytes.Length);

        private ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(offset));
        private uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(offset));
        private static ushort[] MakeCrcTable()
        {
            var table = new ushort[256];
            // TkCRC leaves the last entry zero, unlike standard CRC-16/CCITT-FALSE.
            for (int i = 0; i < 255; i++)
            {
                int value = i << 8;
                for (int bit = 0; bit < 8; bit++) value = (value << 1) ^ ((value & 0x8000) == 0 ? 0 : 0x1021);
                table[i] = unchecked((ushort)value);
            }
            return table;
        }
    }
}
