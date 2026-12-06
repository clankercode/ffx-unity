// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from ffx-rust 0bdfabe4: ffx-battle/src/encounters.rs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FFXU.Game.Data
{
    public sealed class EncounterTable
    {
        public const string ArchivePath = "ffx_ps2/ffx/master/jppc/battle/kernel/btl.bin";
        public sealed class Field
        {
            public short Map { get; }
            public string Name { get; }
            public int Block { get; }
            public ushort FirstFormation { get; }
            internal Field(short map, string name, int block, ushort first)
                => (Map, Name, Block, FirstFormation) = (map, name, block, first);
        }
        public sealed class Group
        {
            public ushort BattleMap { get; }
            public byte Rate { get; }
            public IReadOnlyList<Formation> Formations { get; }
            internal Group(ushort map, byte rate, Formation[] formations)
                => (BattleMap, Rate, Formations) = (map, rate, Array.AsReadOnly(formations));
        }
        public readonly struct Formation
        {
            public byte Id { get; }
            public byte Weight { get; }
            public byte CurrentWeight { get; }
            internal Formation(byte id, byte weights)
                => (Id, Weight, CurrentWeight) = (id, (byte)(weights & 15), (byte)(weights >> 4));
        }

        public uint Version { get; }
        public IReadOnlyList<Field> Fields { get; }
        public IReadOnlyList<IReadOnlyList<Group>> Blocks { get; }
        private EncounterTable(uint version, Field[] fields, List<IReadOnlyList<Group>> blocks)
            => (Version, Fields, Blocks) = (version, Array.AsReadOnly(fields), blocks.AsReadOnly());

        /// <summary>
        /// The formation file <c>MsBattleExe</c> loads for field <paramref name="field"/> (its index in <see cref="Fields"/>,
        /// as <c>ffxu_request_battle</c> takes it), group and formation: <c>&lt;owner&gt;_&lt;id:00&gt;</c>, the owner being the
        /// first field with the same block (<c>battle/btl/&lt;name&gt;/&lt;name&gt;.bin</c>). Null when any index is out of range.
        /// </summary>
        public string? FormationFile(int field, int group, int formation)
        {
            if ((uint)field >= (uint)Fields.Count) return null;
            var f = Fields[field];
            var groups = Blocks[f.Block];
            if ((uint)group >= (uint)groups.Count || (uint)formation >= (uint)groups[group].Formations.Count) return null;
            Field? owner = null;
            foreach (var o in Fields) if (o.Block == f.Block) { owner = o; break; }
            return $"{owner!.Name}_{groups[group].Formations[formation].Id:00}";
        }

        /// <summary>The archive path of formation file <paramref name="name"/> (<c>cdsp00_00</c>).</summary>
        public static string FormationPath(string name) => $"ffx_ps2/ffx/master/jppc/battle/btl/{name}/{name}.bin";

        public static EncounterTable Parse(ReadOnlySpan<byte> bytes)
        {
            const int fieldsAt = 16, fieldLength = 14;
            if (bytes.Length < fieldsAt || U32(bytes, 4) != fieldsAt) throw Invalid("header");
            uint blocksAt = U32(bytes, 8), end = U32(bytes, 12);
            if (blocksAt < fieldsAt || (blocksAt - fieldsAt) % fieldLength != 0 || blocksAt > end || end > bytes.Length)
                throw Invalid("table offsets");
            var encoding = Encoding.UTF8;
            var fields = new Field[(blocksAt - fieldsAt) / fieldLength];
            var data = bytes[(int)blocksAt..(int)end];
            var indices = new Dictionary<int, (int Index, int First)>();
            var blocks = new List<IReadOnlyList<Group>>();
            int cursor = 0, formationCount = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                var entry = bytes.Slice(fieldsAt + i * fieldLength, fieldLength);
                int offset = U16(entry, 2);
                if (!indices.TryGetValue(offset, out var block))
                {
                    if (offset != cursor) throw Invalid("blocks out of order");
                    block = (blocks.Count, formationCount);
                    indices.Add(offset, block);
                    blocks.Add(ParseBlock(data, ref cursor, out int count));
                    formationCount += count;
                }
                ushort first = U16(entry, 4);
                if (first != block.First) throw Invalid("first formation is not a running total");
                var name = entry[6..];
                int nul = name.IndexOf((byte)0);
                if (nul >= 0) name = name[..nul];
                fields[i] = new Field(unchecked((short)U16(entry, 0)), encoding.GetString(name), block.Index, first);
            }
            if (cursor != data.Length) throw Invalid("blocks do not fill the table");
            return new EncounterTable(U32(bytes, 0), fields, blocks);
        }

        private static IReadOnlyList<Group> ParseBlock(ReadOnlySpan<byte> data, ref int at, out int count)
        {
            if (data.Length - at < 2) throw Invalid("truncated block");
            byte storedCount = data[at++];
            var groups = new Group[data[at++]];
            count = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                if (data.Length - at < 5) throw Invalid("truncated group");
                int n = data[at];
                ushort map = U16(data, at + 1);
                byte rate = data[at + 3], total = data[at + 4];
                at += 5;
                if (data.Length - at < n * 2) throw Invalid("truncated formations");
                var formations = new Formation[n];
                int weight = 0;
                for (int j = 0; j < n; j++)
                {
                    formations[j] = new Formation(data[at], data[at + 1]);
                    weight += formations[j].Weight;
                    at += 2;
                }
                if (total != weight) throw Invalid("invalid group weight total");
                count += n;
                groups[i] = new Group(map, rate, formations);
            }
            if (storedCount != (count & 255)) throw Invalid("invalid block formation count");
            return Array.AsReadOnly(groups);
        }

        private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
        private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
        private static InvalidDataException Invalid(string detail) => new($"Malformed encounter table: {detail}");
    }
}
