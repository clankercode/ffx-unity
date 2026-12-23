// FFXU (lane B596, mp-bytes): raw deflate (RFC 1951) for ffxu.bytes. Written from the RFC.
//
// Compressing is System.IO.Compression.DeflateStream: zlib in Mono and in IL2CPP's own runtime library. Expanding is the
// decoder below, because DeflateStream cannot keep the promise a peer's data needs: it stops at the end of the stream
// without saying where that was (trailing bytes pass unseen), and reports a stream cut short as a short result.
using System;
using System.IO;
using System.IO.Compression;

namespace FFXU.Modding
{
    /// <summary>One raw deflate stream to or from bytes.</summary>
    public static class ModDeflate
    {
        // the stream of no bytes at all: one final block with the fixed codes, holding only its end
        private static readonly byte[] Nothing = { 3, 0 };

        public static byte[] Deflate(byte[] data)
        {
            // Mono's zlib glue writes no stream at all when nothing went in
            if (data.Length == 0) return (byte[])Nothing.Clone();
            using var packed = new MemoryStream(data.Length / 2 + 16);
            using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, true)) deflate.Write(data, 0, data.Length);
            return packed.ToArray();
        }

        /// <summary>
        /// Expands exactly one stream that uses every byte of <paramref name="packed"/> into at most <paramref name="max"/>
        /// bytes. Null when it can't, with <paramref name="why"/>. It stops at the first byte over the cap, so a small
        /// stream that expands to gigabytes costs no more than the cap; and at a stream of blocks that hold next to nothing,
        /// which the cap would never stop.
        /// </summary>
        public static byte[] Inflate(byte[] packed, int max, out string why) => Inflate(packed, max, out why, out _, out _);

        /// <summary>The same, telling what it did, refused or not: the bytes it wrote and the blocks it began.</summary>
        public static byte[] Inflate(byte[] packed, int max, out string why, out int written, out int blocks)
        {
            var i = new Inflater(packed, max);
            why = i.Run();
            written = i.Written;
            blocks = i.Blocks;
            return why == null ? i.Result() : null;
        }

        private sealed class Inflater
        {
            private const int MaxBits = 15, FastBits = 9, FewFastBits = 7; // the second for the small codes
            private const string EndsEarly = "the stream ends early", Bad = "not a deflate stream", TooLong = "over the cap",
                Hollow = "too many blocks for its data";

            // What a block costs before its first byte: one with codes of its own reads and builds two tables, 2 to 4 us, and
            // counts as 512 of the others. A stream may spend FreeWork, and 2 more for each byte it wrote. That covers an
            // encoder that flushes after every byte (2 blocks a byte, fixed codes), 64 blocks with codes of their own for
            // free, and one more for every 256 bytes: an encoder makes more only when it is flushed that often. The worst
            // such stream of 64 KiB takes about 1.5 ms, 3 ms when the stream itself is longer than what it holds; an
            // ordinary one 0.5 ms.
            private const long OwnCodesWork = 512, FreeWork = 32768, WorkPerByte = 2;

            // lengths 3-258 (codes 257-285) and distances 1-32768 (codes 0-29): base values and extra bits, RFC 1951 3.2.5
            private static readonly ushort[] LengthBase =
                { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
            private static readonly byte[] LengthExtra =
                { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
            private static readonly ushort[] DistanceBase =
            {
                1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193,
                12289, 16385, 24577,
            };
            private static readonly byte[] DistanceExtra =
                { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
            private static readonly byte[] LengthOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

            /// <summary>A canonical Huffman code: symbols in code order, how many of each length, and a table that gives a
            /// short code's symbol from the next bits at once.</summary>
            private sealed class Code
            {
                public readonly ushort[] Count = new ushort[MaxBits + 1], Symbol = new ushort[288];
                public readonly ushort[] Fast; // symbol << 4 | length; 0 is no short code
                private readonly int _fastBits;
                private readonly int[] _offset = new int[MaxBits + 2], _next = new int[MaxBits + 2]; // Build's own

                public Code(int fastBits)
                {
                    _fastBits = fastBits;
                    Fast = new ushort[1 << fastBits];
                }

                /// <summary>Builds the code from its symbols' lengths. How many codes of the longest length go unused: 0 is
                /// a complete code, below 0 more symbols than codes.</summary>
                public int Build(byte[] lengths, int start, int n)
                {
                    Array.Clear(Count, 0, Count.Length);
                    Array.Clear(Fast, 0, Fast.Length);
                    for (int s = 0; s < n; s++) Count[lengths[start + s]]++;
                    int left = 1;
                    for (int len = 1; len <= MaxBits; len++)
                    {
                        left = (left << 1) - Count[len];
                        if (left < 0) return left;
                    }
                    int[] offset = _offset, next = _next;
                    ushort[] fast = Fast;
                    offset[1] = next[1] = 0;
                    for (int len = 1; len <= MaxBits; len++)
                    {
                        offset[len + 1] = offset[len] + Count[len];
                        next[len + 1] = (next[len] + Count[len]) << 1;
                    }
                    for (int s = 0; s < n; s++)
                    {
                        int len = lengths[start + s];
                        if (len == 0) continue;
                        Symbol[offset[len]++] = (ushort)s;
                        int code = next[len]++;
                        if (len > _fastBits) continue;
                        // codes come highest bit first, the bit buffer lowest first
                        ushort entry = (ushort)(s << 4 | len);
                        for (int at = Reversed[code] >> (FastBits - len); at < fast.Length; at += 1 << len) fast[at] = entry;
                    }
                    return left;
                }
            }

            // the FastBits bits of a number in the other order (before the fixed codes, whose building reads it)
            private static readonly ushort[] Reversed = ReversedBits();

            private static ushort[] ReversedBits()
            {
                var all = new ushort[1 << FastBits];
                for (int i = 1; i < all.Length; i++) all[i] = (ushort)(all[i >> 1] >> 1 | (i & 1) << (FastBits - 1));
                return all;
            }

            // the codes of every fixed block (RFC 1951 3.2.6): built once, only read after that
            private static readonly Code FixedSymbols = FixedCode(288, s => s < 144 ? 8 : s < 256 ? 9 : s < 280 ? 7 : 8);
            private static readonly Code FixedDistances = FixedCode(30, s => 5);

            private static Code FixedCode(int n, Func<int, int> length)
            {
                var lengths = new byte[n];
                for (int s = 0; s < n; s++) lengths[s] = (byte)length(s);
                var code = new Code(FastBits);
                code.Build(lengths, 0, n);
                return code;
            }

            private readonly byte[] _in;
            private readonly int _max;
            private byte[] _out;
            private int _at, _length, _bitCount;
            private uint _bits;
            private readonly Code _symbols = new Code(FastBits), _distances = new Code(FewFastBits), _orders = new Code(FewFastBits);
            private readonly byte[] _lengths = new byte[320];

            public Inflater(byte[] packed, int max)
            {
                _in = packed;
                _max = max;
                _out = new byte[Math.Min(max, Math.Max(256, packed.Length * 4))];
            }

            public int Written => _length;
            public int Blocks { get; private set; }

            public byte[] Result()
            {
                if (_out.Length != _length) Array.Resize(ref _out, _length);
                return _out;
            }

            /// <summary>Null when the whole input was one stream that fitted, else why not.</summary>
            public string Run()
            {
                bool last;
                long work = 0;
                do
                {
                    int head = Take(3);
                    if (head < 0) return EndsEarly;
                    last = (head & 1) != 0;
                    Blocks++;
                    work += head >> 1 == 2 ? OwnCodesWork : 1;
                    if (work > FreeWork + WorkPerByte * _length) return Hollow;
                    string why;
                    switch (head >> 1)
                    {
                        case 0: why = Stored(); break;
                        case 1: why = Block(FixedSymbols, FixedDistances); break;
                        case 2: why = ReadCodes() ?? Block(_symbols, _distances); break;
                        default: return Bad;
                    }
                    if (why != null) return why;
                } while (!last);
                // whole bytes still in the bit buffer were never the stream's
                return _at - _bitCount / 8 == _in.Length ? null : "there is data after the stream";
            }

            private void Fill()
            {
                while (_bitCount <= 24 && _at < _in.Length)
                {
                    _bits |= (uint)_in[_at++] << _bitCount;
                    _bitCount += 8;
                }
            }

            /// <summary>The next <paramref name="n"/> bits (0 to 13), or -1 when the input has fewer.</summary>
            private int Take(int n)
            {
                if (_bitCount < n) Fill();
                if (_bitCount < n) return -1;
                int v = (int)(_bits & ((1u << n) - 1));
                _bits >>= n;
                _bitCount -= n;
                return v;
            }

            /// <summary>The next symbol, -1 when the input ends inside it, -2 when no symbol has that code.</summary>
            private int Decode(Code c)
            {
                if (_bitCount < MaxBits) Fill();
                ushort[] table = c.Fast;
                int fast = table[_bits & (uint)(table.Length - 1)];
                int length = fast & 15;
                if (length != 0 && length <= _bitCount)
                {
                    _bits >>= length;
                    _bitCount -= length;
                    return fast >> 4;
                }
                int code = 0, first = 0, index = 0;
                for (int len = 1; len <= MaxBits; len++)
                {
                    if (len > _bitCount) return -1;
                    code |= (int)(_bits >> (len - 1)) & 1;
                    int count = c.Count[len];
                    if (code - count < first)
                    {
                        _bits >>= len;
                        _bitCount -= len;
                        return c.Symbol[index + (code - first)];
                    }
                    index += count;
                    first = (first + count) << 1;
                    code <<= 1;
                }
                return -2;
            }

            private bool Room(int more)
            {
                if (more > _max - _length) return false;
                if (_length + more > _out.Length)
                    Array.Resize(ref _out, (int)Math.Min(_max, Math.Max(_length + more, _out.Length * 2L)));
                return true;
            }

            private string Stored()
            {
                int drop = _bitCount & 7; // the block starts at the next byte
                _bits >>= drop;
                _bitCount -= drop;
                _at -= _bitCount / 8; // give the buffer's whole bytes back
                _bits = 0;
                _bitCount = 0;
                if (_in.Length - _at < 4) return EndsEarly;
                int n = _in[_at] | _in[_at + 1] << 8;
                if (n != (~(_in[_at + 2] | _in[_at + 3] << 8) & 0xFFFF)) return Bad;
                _at += 4;
                if (_in.Length - _at < n) return EndsEarly;
                if (!Room(n)) return TooLong;
                Buffer.BlockCopy(_in, _at, _out, _length, n);
                _at += n;
                _length += n;
                return null;
            }

            private string ReadCodes()
            {
                int head = Take(5), distances = Take(5), orders = Take(4);
                if (head < 0 || distances < 0 || orders < 0) return EndsEarly;
                int symbols = head + 257;
                distances += 1;
                if (symbols > 286 || distances > 30) return Bad;
                Array.Clear(_lengths, 0, 19);
                for (int i = 0; i < orders + 4; i++)
                {
                    int n = Take(3);
                    if (n < 0) return EndsEarly;
                    _lengths[LengthOrder[i]] = (byte)n;
                }
                if (_orders.Build(_lengths, 0, 19) != 0) return Bad;
                for (int i = 0; i < symbols + distances;)
                {
                    int s = Decode(_orders);
                    if (s < 0) return s == -1 ? EndsEarly : Bad;
                    if (s < 16) { _lengths[i++] = (byte)s; continue; }
                    if (s == 16 && i == 0) return Bad; // repeats the length before, and there is none
                    byte value = s == 16 ? _lengths[i - 1] : (byte)0;
                    int extra = s == 16 ? Take(2) : s == 17 ? Take(3) : Take(7);
                    if (extra < 0) return EndsEarly;
                    int times = extra + (s == 18 ? 11 : 3);
                    if (i + times > symbols + distances) return Bad;
                    while (times-- > 0) _lengths[i++] = value;
                }
                if (_lengths[256] == 0) return Bad; // a block that could not end
                // an incomplete code is allowed only where it is one code of one bit (RFC 3.2.7), or no distances at all
                int left = _distances.Build(_lengths, symbols, distances);
                if (left < 0 || left > 0 && distances - _distances.Count[0] != 0 && !OneBit(_distances, distances)) return Bad;
                left = _symbols.Build(_lengths, 0, symbols);
                return left < 0 || left > 0 && !OneBit(_symbols, symbols) ? Bad : null;
            }

            private static bool OneBit(Code c, int n) => c.Count[1] == 1 && n - c.Count[0] == 1;

            private string Block(Code symbols, Code distances)
            {
                while (true)
                {
                    int s = Decode(symbols);
                    if (s < 0) return s == -1 ? EndsEarly : Bad;
                    if (s < 256)
                    {
                        if (!Room(1)) return TooLong;
                        _out[_length++] = (byte)s;
                        continue;
                    }
                    if (s == 256) return null;
                    s -= 257;
                    if (s >= LengthBase.Length) return Bad;
                    int extra = Take(LengthExtra[s]);
                    if (extra < 0) return EndsEarly;
                    int n = LengthBase[s] + extra;
                    int d = Decode(distances);
                    if (d < 0) return d == -1 ? EndsEarly : Bad;
                    if (d >= DistanceBase.Length) return Bad;
                    extra = Take(DistanceExtra[d]);
                    if (extra < 0) return EndsEarly;
                    int back = DistanceBase[d] + extra;
                    if (back > _length) return Bad; // before the first byte
                    if (!Room(n)) return TooLong;
                    for (int from = _length - back; n > 0; n--) _out[_length++] = _out[from++]; // may overlap itself
                }
            }
        }
    }
}
