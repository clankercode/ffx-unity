// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from ffx-rust 0bdfabe4: ffx-kernel/src/{table,record,export}.rs.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Game.Atel.Text;

namespace FFXU.Game.Data
{
    /// <summary>Segmented kernel table with independent record IDs and a shared string area.</summary>
    public sealed class KernelTable
    {
        private readonly byte[] _bytes;
        private readonly int _strings;
        public IReadOnlyList<Segment> Segments { get; }
        public sealed class Segment
        {
            public ushort First { get; }
            public ushort Last { get; }
            public ushort RecordSize { get; }
            internal int Offset { get; }
            internal Segment(ushort first, ushort last, ushort size, int offset)
                => (First, Last, RecordSize, Offset) = (first, last, size, offset);
        }

        private KernelTable(byte[] bytes, Segment[] segments, int strings)
            => (_bytes, Segments, _strings) = (bytes, Array.AsReadOnly(segments), strings);

        public static KernelTable Parse(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 8) throw new InvalidDataException("Truncated kernel table header");
            int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
            int expected = 8 + 12 * count;
            if (count == 0 || expected > bytes.Length) throw new InvalidDataException("Invalid kernel segment count");
            var segments = new Segment[count];
            for (int i = 0; i < count; i++)
            {
                var head = bytes.Slice(8 + 12 * i, 12);
                ushort first = BinaryPrimitives.ReadUInt16LittleEndian(head);
                ushort last = BinaryPrimitives.ReadUInt16LittleEndian(head[2..]);
                ushort size = BinaryPrimitives.ReadUInt16LittleEndian(head[4..]);
                int length = BinaryPrimitives.ReadUInt16LittleEndian(head[6..]);
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
                if (size == 0 || last < first || (long)size * (last - first + 1) != length ||
                    offset != expected || length > bytes.Length - expected)
                    throw new InvalidDataException($"Invalid kernel segment {i}");
                segments[i] = new Segment(first, last, size, expected);
                expected += length;
            }
            return new KernelTable(bytes.ToArray(), segments, expected);
        }

        public IEnumerable<ushort> Ids
        {
            get
            {
                foreach (var segment in Segments)
                    for (int id = segment.First; id <= segment.Last; id++) yield return (ushort)id;
            }
        }

        public ReadOnlyMemory<byte>? Record(ushort id)
        {
            foreach (var segment in Segments)
                if (id >= segment.First && id <= segment.Last)
                    return _bytes.AsMemory(segment.Offset + (id - segment.First) * segment.RecordSize, segment.RecordSize);
            return null;
        }

        public (ushort Offset, ushort Aux)? StringReference(ushort id, int field)
        {
            if (Record(id) is not ReadOnlyMemory<byte> record || field < 0 || field >= record.Length / 4) return null;
            var pair = record.Span.Slice(4 * field, 4);
            return (BinaryPrimitives.ReadUInt16LittleEndian(pair), BinaryPrimitives.ReadUInt16LittleEndian(pair[2..]));
        }

        public ReadOnlyMemory<byte>? String(ushort id, int field)
        {
            if (StringReference(id, field) is not { } pair || pair.Offset > _bytes.Length - _strings) return null;
            var rest = _bytes.AsMemory(_strings + pair.Offset);
            int end = rest.Span.IndexOf((byte)0);
            return end < 0 ? rest : rest[..end];
        }

        public IReadOnlyDictionary<string, object> ReadRecord(ushort id, KernelSchema schema, Charset charset)
        {
            var record = Record(id) ?? throw new ArgumentOutOfRangeException(nameof(id));
            if (record.Length != schema.RecordSize) throw new InvalidDataException($"Wrong record size for {schema.Name}");
            var fields = new Dictionary<string, object> { ["id"] = (long)id };
            for (int i = 0; i < schema.StringFields.Count; i++)
                fields.Add(schema.StringFields[i], charset.Decode(String(id, i).GetValueOrDefault().Span));
            ReadLayout(record.Span, schema.StringFields.Count * 4, schema.Fields, fields);
            return fields;
        }

        internal static void ReadLayout(ReadOnlySpan<byte> record, int prefix, IReadOnlyList<RecordField> schema,
            Dictionary<string, object> fields)
        {
            var used = new bool[record.Length];
            Array.Fill(used, true, 0, prefix);
            foreach (var field in schema)
            {
                var value = record.Slice(field.Offset, field.Size);
                long number = field.Size switch
                {
                    1 => value[0],
                    2 => BinaryPrimitives.ReadUInt16LittleEndian(value),
                    4 => BinaryPrimitives.ReadUInt32LittleEndian(value),
                    _ => throw new InvalidOperationException("Unsupported field width"),
                };
                fields.Add(field.Name, number);
                Array.Fill(used, true, field.Offset, field.Size);
            }
            for (int end = 0; end < used.Length;)
            {
                if (used[end]) { end++; continue; }
                int start = end++;
                while (end < used.Length && !used[end]) end++;
                fields.Add("bytes_" + start.ToString("x2", CultureInfo.InvariantCulture),
                    BitConverter.ToString(record[start..end].ToArray()).Replace('-', ' ').ToLowerInvariant());
            }
        }
    }
}
