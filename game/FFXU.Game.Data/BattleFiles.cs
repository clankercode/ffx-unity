// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from ffx-rust 0bdfabe4: ffx-monster/src/lib.rs, ffx-battle/src/formation.rs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace FFXU.Game.Data
{
    public abstract class BattleFile
    {
        private readonly byte[] _bytes;
        private readonly (int Start, int Length)?[] _sections;
        public int SectionCount => _sections.Length;

        private protected BattleFile(ReadOnlySpan<byte> bytes, bool monster)
        {
            if (bytes.Length < 4) throw new InvalidDataException("Truncated battle file");
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            if (count is 0 or > 16 || (monster && count != 8) || 4 + 4 * count > bytes.Length)
                throw new InvalidDataException("Invalid battle file section count");
            _sections = new (int, int)?[count];
            var offsets = new uint[count];
            uint previous = 4 + 4 * count;
            for (int i = 0; i < offsets.Length; i++)
            {
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(4 + 4 * i)..]);
                if (offset == 0) continue;
                if (offset < previous || (monster && offset > bytes.Length))
                    throw new InvalidDataException("Battle sections out of order or out of range");
                previous = offsets[i] = offset;
            }
            for (int i = 0; i < offsets.Length; i++)
            {
                if (offsets[i] == 0) continue;
                uint end = (uint)bytes.Length;
                for (int j = i + 1; j < offsets.Length; j++)
                    if (offsets[j] > offsets[i]) { end = Math.Min(end, offsets[j]); break; }
                int start = (int)Math.Min(offsets[i], (uint)bytes.Length);
                _sections[i] = (start, (int)end - start);
            }
            _bytes = bytes.ToArray();
        }

        public ReadOnlyMemory<byte>? Section(int index)
        {
            if ((uint)index >= (uint)_sections.Length || _sections[index] is not { } section) return null;
            return _bytes.AsMemory(section.Start, section.Length);
        }
    }

    public sealed class MonsterFile : BattleFile
    {
        private MonsterFile(ReadOnlySpan<byte> bytes) : base(bytes, monster: true)
        {
            if (Section(2) is { Length: < 128 } || Section(6) is { Length: < 128 } || Section(4) is { Length: < 0x118 })
                throw new InvalidDataException("Monster stats or spoils section is too short");
        }
        public static MonsterFile Parse(ReadOnlySpan<byte> bytes) => new(bytes);
        public ReadOnlyMemory<byte>? Stats => Section(2)?[..128];
        public ReadOnlyMemory<byte>? StatsCopy => Section(6)?[..128];
        public ReadOnlyMemory<byte>? Spoils => Section(4)?[..0x118];
        public IReadOnlyDictionary<string, object>? ReadStats() => Read(Stats, 20, KernelSchema.MonsterFields);
        public IReadOnlyDictionary<string, object>? ReadSpoils() => Read(Spoils, 0, KernelSchema.SpoilsFields);

        private static IReadOnlyDictionary<string, object>? Read(ReadOnlyMemory<byte>? bytes, int prefix,
            IReadOnlyList<RecordField> fields)
        {
            if (bytes is not { } record) return null;
            var result = new Dictionary<string, object>();
            KernelTable.ReadLayout(record.Span, prefix, fields, result);
            return result;
        }
    }

    public sealed class FormationFile : BattleFile
    {
        private FormationFile(ReadOnlySpan<byte> bytes) : base(bytes, monster: false) { }
        public static FormationFile Parse(ReadOnlySpan<byte> bytes) => new(bytes);
        public ReadOnlyMemory<byte>? Formation
        {
            get
            {
                if (Section(2) is { Length: >= 0x1c } data) return data[..0x1c];
                return null;
            }
        }
        public byte? Footsteps => Formation is { } data ? data.Span[2] : null;
        public byte? Underwater => Formation is { } data ? data.Span[3] : null;
        public IReadOnlyList<ushort?>? MonsterSlots
        {
            get
            {
                if (Formation is not { } data) return null;
                var slots = new ushort?[8];
                for (int i = 0; i < slots.Length; i++)
                {
                    ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[(0x0c + 2 * i)..]);
                    if (id != ushort.MaxValue) slots[i] = id;
                }
                return Array.AsReadOnly(slots);
            }
        }
    }
}
