// FFXU (lane C2, atel-vm): the C# Atel VM's own copy of the game memory it runs on.
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace FFXU.Game.Atel.Vm
{
    /// <summary>
    /// The memory the C# VM runs on: its own copy of the game's 32-bit address space, in 64-byte lines that are
    /// filled on first use. The VM's state (ctrl works, workers, stacks, levels, signal nodes, variables, the script
    /// blocks) lives in it at the addresses the game uses, so it maps one to one onto the native game's memory.
    /// <para>
    /// A line the VM touches and does not hold yet is <em>missing</em>: <see cref="Fill"/> supplies its bytes (the
    /// seed, from the game at the frame boundary or from the native log). Without a supplier a missing read fails
    /// with <see cref="MissingMemoryException"/>; the VM never invents a byte.
    /// </para>
    /// <para>
    /// Every write the VM makes marks its line dirty, so the shadow can compare exactly the bytes an update wrote
    /// with the game's.
    /// </para>
    /// </summary>
    public sealed class AtelMemory
    {
        public const int LineBits = 6;
        public const int LineSize = 1 << LineBits;
        private const uint LineMask = LineSize - 1;

        private readonly Dictionary<uint, byte[]> _lines = new();
        private readonly HashSet<uint> _dirty = new();
        /// <summary>Per dirty line, the bytes written (bit k: byte k), since <see cref="ClearDirty"/>.</summary>
        private readonly Dictionary<uint, ulong> _written = new();
        private readonly HashSet<uint> _read = new();

        /// <summary>Supplies a missing line (its address, a <see cref="LineSize"/>-byte buffer to fill); false when it
        /// cannot. Null: every missing read fails.</summary>
        public Func<uint, byte[], bool>? Fill { get; set; }

        /// <summary>Whether reads are recorded (<see cref="ReadLines"/>), for the shadow's view of what an update used.</summary>
        public bool TrackReads { get; set; }

        /// <summary>Lines the VM wrote since <see cref="ClearDirty"/>.</summary>
        public IReadOnlyCollection<uint> DirtyLines => _dirty;
        /// <summary>Lines the VM read since <see cref="ClearDirty"/> (with <see cref="TrackReads"/>).</summary>
        public IReadOnlyCollection<uint> ReadLines => _read;
        /// <summary>Lines held.</summary>
        public int LineCount => _lines.Count;

        public static uint LineOf(uint addr) => addr & ~LineMask;

        /// <summary>Copies <paramref name="data"/> into memory at <paramref name="addr"/> without marking it dirty
        /// (the seed, or bytes the game changed outside the VM).</summary>
        public void Load(uint addr, ReadOnlySpan<byte> data)
        {
            int i = 0;
            while (i < data.Length)
            {
                uint a = addr + (uint)i;
                uint line = LineOf(a);
                int off = (int)(a - line);
                int n = Math.Min(LineSize - off, data.Length - i);
                if (!_lines.TryGetValue(line, out var b))
                {
                    b = new byte[LineSize];
                    if (n < LineSize && !TryFill(line, b))
                        Array.Clear(b, 0, LineSize);
                    _lines[line] = b;
                }
                data.Slice(i, n).CopyTo(b.AsSpan(off, n));
                i += n;
            }
        }

        /// <summary>Whether the line at <paramref name="addr"/> is held.</summary>
        public bool Has(uint addr) => _lines.ContainsKey(LineOf(addr));

        /// <summary>Drops every line (a re-seed).</summary>
        public void Clear()
        {
            _lines.Clear();
            _dirty.Clear();
            _written.Clear();
            _read.Clear();
        }

        /// <summary>Drops the lines in <c>[addr, addr + len)</c> (a block the game freed).</summary>
        public void Forget(uint addr, uint len)
        {
            for (uint l = LineOf(addr); l < addr + len && l >= LineOf(addr); l += LineSize)
                _lines.Remove(l);
        }

        public void ClearDirty()
        {
            _dirty.Clear();
            _written.Clear();
            _read.Clear();
        }

        /// <summary>The bytes of <paramref name="line"/> written since <see cref="ClearDirty"/> (bit k: byte k).</summary>
        public ulong WrittenMask(uint line) => _written.TryGetValue(line, out var m) ? m : 0;

        private void MarkWritten(uint addr, int n)
        {
            uint line = LineOf(addr);
            int off = (int)(addr & LineMask);
            ulong bits = n >= 64 ? ulong.MaxValue : ((1UL << n) - 1) << off;
            _written[line] = WrittenMask(line) | bits;
        }

        /// <summary>A held line's bytes (null when not held), for comparisons.</summary>
        public byte[]? Line(uint line) => _lines.TryGetValue(line, out var b) ? b : null;

        private bool TryFill(uint line, byte[] b) => Fill != null && Fill(line, b);

        private byte[] LineFor(uint addr, bool write)
        {
            uint line = LineOf(addr);
            if (!_lines.TryGetValue(line, out var b))
            {
                b = new byte[LineSize];
                if (!TryFill(line, b)) throw new MissingMemoryException(addr);
                _lines[line] = b;
            }
            if (write) _dirty.Add(line);
            else if (TrackReads) _read.Add(line);
            return b;
        }

        public void ReadBytes(uint addr, Span<byte> out_)
        {
            int i = 0;
            while (i < out_.Length)
            {
                uint a = addr + (uint)i;
                var b = LineFor(a, false);
                int off = (int)(a & LineMask);
                int n = Math.Min(LineSize - off, out_.Length - i);
                b.AsSpan(off, n).CopyTo(out_.Slice(i, n));
                i += n;
            }
        }

        public void WriteBytes(uint addr, ReadOnlySpan<byte> data)
        {
            int i = 0;
            while (i < data.Length)
            {
                uint a = addr + (uint)i;
                var b = LineFor(a, true);
                int off = (int)(a & LineMask);
                int n = Math.Min(LineSize - off, data.Length - i);
                data.Slice(i, n).CopyTo(b.AsSpan(off, n));
                MarkWritten(a, n);
                i += n;
            }
        }

        public byte U8(uint addr) => LineFor(addr, false)[addr & LineMask];

        public ushort U16(uint addr)
        {
            if ((addr & LineMask) <= LineMask - 1)
                return BinaryPrimitives.ReadUInt16LittleEndian(LineFor(addr, false).AsSpan((int)(addr & LineMask)));
            Span<byte> t = stackalloc byte[2];
            ReadBytes(addr, t);
            return BinaryPrimitives.ReadUInt16LittleEndian(t);
        }

        public uint U32(uint addr)
        {
            if ((addr & LineMask) <= LineMask - 3)
                return BinaryPrimitives.ReadUInt32LittleEndian(LineFor(addr, false).AsSpan((int)(addr & LineMask)));
            Span<byte> t = stackalloc byte[4];
            ReadBytes(addr, t);
            return BinaryPrimitives.ReadUInt32LittleEndian(t);
        }

        public sbyte I8(uint addr) => unchecked((sbyte)U8(addr));
        public int I32(uint addr) => unchecked((int)U32(addr));

        public void W8(uint addr, byte v)
        {
            LineFor(addr, true)[addr & LineMask] = v;
            MarkWritten(addr, 1);
        }

        public void W16(uint addr, ushort v)
        {
            Span<byte> t = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(t, v);
            WriteBytes(addr, t);
        }

        public void W32(uint addr, uint v)
        {
            Span<byte> t = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(t, v);
            WriteBytes(addr, t);
        }
    }

    /// <summary>The VM read memory it was never given (a seed gap): the address, never a guessed value.</summary>
    public sealed class MissingMemoryException : Exception
    {
        public uint Address { get; }
        public MissingMemoryException(uint address) : base($"no seed for memory at 0x{address:x8}") => Address = address;
    }
}
