// FFXU (lane B596, mp-bytes): binary data for Lua mods (mod API 57, ffxu.bytes). A byte string is a Lua string whose
// characters are bytes, 0 to 255 (MoonSharp's strings are UTF-16, so nothing enforces it: a character above 255 is
// an error here, never cut to its low byte). Everything is little-endian. No MoonSharp or Unity in the two buffers.
using System;
using System.Globalization;
using System.Text;

namespace FFXU.Modding
{
    /// <summary>Byte strings: checks and conversions shared by <c>ffxu.bytes</c>.</summary>
    public static class ModBytes
    {
        /// <summary>The most bytes a writer holds, and the longest byte string these calls take or give (1 MiB, the
        /// sandbox's own string cap).</summary>
        public const int MaxBytes = 1 << 20;

        // Invalid input decodes to an error, not to U+FFFD: a peer's broken text must be seen as broken.
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        // Encoding is lenient: half a surrogate pair (a name cut in the middle of an emoji) becomes U+FFFD.
        private static readonly UTF8Encoding LenientUtf8 = new UTF8Encoding(false, false);

        /// <summary>The index of the first character of <paramref name="s"/> that is not a byte, or -1.</summary>
        public static int FirstNonByte(string s)
        {
            for (int i = 0; i < s.Length; i++) if (s[i] > 255) return i;
            return -1;
        }

        /// <summary>The bytes of a byte string already checked with <see cref="FirstNonByte"/>.</summary>
        public static byte[] ToArray(string s)
        {
            var b = new byte[s.Length];
            for (int i = 0; i < b.Length; i++) b[i] = (byte)s[i];
            return b;
        }

        /// <summary>The byte string of <paramref name="count"/> bytes.</summary>
        public static string ToText(byte[] bytes, int start, int count) =>
            count == 0 ? "" : string.Create(count, (bytes, start), (span, from) =>
            {
                for (int i = 0; i < span.Length; i++) span[i] = (char)from.bytes[from.start + i];
            });

        /// <summary>Text as UTF-8 bytes; half a surrogate pair becomes U+FFFD, so the result is always valid UTF-8.</summary>
        public static byte[] EncodeUtf8(string text) => LenientUtf8.GetBytes(text);

        /// <summary>Text from UTF-8 bytes; false when they are not valid UTF-8 (overlong forms and surrogates too).</summary>
        public static bool TryDecodeUtf8(byte[] bytes, out string text)
        {
            try { text = StrictUtf8.GetString(bytes); return true; }
            catch (ArgumentException) { text = ""; return false; } // DecoderFallbackException is one
        }

        /// <summary>FNV-1a, 32 bits: each byte is xored in, then the hash is multiplied by the prime.</summary>
        public const uint FnvBasis = 0x811C9DC5, FnvPrime = 0x01000193;

        /// <summary>FNV-1a 32 of a checked byte string, going on from <paramref name="hash"/>.</summary>
        public static uint Fnv1a(string bytes, uint hash = FnvBasis)
        {
            unchecked { foreach (char c in bytes) hash = (hash ^ (byte)c) * FnvPrime; }
            return hash;
        }

        /// <summary>A checked byte string as lowercase hex.</summary>
        public static string Hex(string bytes) => string.Create(bytes.Length * 2, bytes, (span, from) =>
        {
            const string digits = "0123456789abcdef";
            for (int i = 0; i < from.Length; i++)
            {
                span[i * 2] = digits[(byte)from[i] >> 4];
                span[i * 2 + 1] = digits[from[i] & 15];
            }
        });

        public static int HexDigit(char c) =>
            c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

        /// <summary>The byte string of pairs of hex digits (either case, nothing between them), or null.</summary>
        public static string Unhex(string hex)
        {
            if (hex.Length % 2 != 0) return null;
            foreach (char c in hex) if (HexDigit(c) < 0) return null;
            return string.Create(hex.Length / 2, hex, (span, from) =>
            {
                for (int i = 0; i < span.Length; i++) span[i] = (char)(HexDigit(from[i * 2]) << 4 | HexDigit(from[i * 2 + 1]));
            });
        }

        /// <summary>A u64 from 1 to 20 decimal digits and nothing else (no sign, space or exponent).</summary>
        public static bool TryParseU64(string text, out ulong value)
        {
            value = 0;
            if (text.Length > 20) return false;
            foreach (char c in text) if (c < '0' || c > '9') return false; // TryParse alone passes over NULs at the end
            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>A growing little-endian buffer of at most <see cref="ModBytes.MaxBytes"/>. A write that would pass the
    /// cap returns false and writes nothing.</summary>
    public sealed class ByteWriter
    {
        private byte[] _bytes = new byte[64];

        public int Length { get; private set; }

        private bool Reserve(int more)
        {
            if (more > ModBytes.MaxBytes - Length) return false;
            int need = Length + more;
            if (need > _bytes.Length) Array.Resize(ref _bytes, Math.Min(ModBytes.MaxBytes, Math.Max(need, _bytes.Length * 2)));
            return true;
        }

        /// <summary>The low <paramref name="size"/> bytes of <paramref name="bits"/>, lowest first (1 to 8).</summary>
        public bool Put(ulong bits, int size)
        {
            if (!Reserve(size)) return false;
            for (int i = 0; i < size; i++) _bytes[Length + i] = (byte)(bits >> (8 * i));
            Length += size;
            return true;
        }

        /// <summary>A byte string already checked with <see cref="ModBytes.FirstNonByte"/>.</summary>
        public bool PutText(string bytes)
        {
            if (!Reserve(bytes.Length)) return false;
            for (int i = 0; i < bytes.Length; i++) _bytes[Length + i] = (byte)bytes[i];
            Length += bytes.Length;
            return true;
        }

        public bool PutArray(byte[] bytes)
        {
            if (!Reserve(bytes.Length)) return false;
            Buffer.BlockCopy(bytes, 0, _bytes, Length, bytes.Length);
            Length += bytes.Length;
            return true;
        }

        /// <summary>A u16 length and the bytes, or nothing at all when the two don't both fit.</summary>
        public bool PutPrefixed16(byte[] bytes)
        {
            if (bytes.Length > ushort.MaxValue || !Reserve(2 + bytes.Length)) return false;
            return Put((ulong)bytes.Length, 2) && PutArray(bytes);
        }

        public string Text() => ModBytes.ToText(_bytes, 0, Length);
    }

    /// <summary>
    /// Reads a byte string (checked by the caller) from the front. The first read that asks for more than is left fails:
    /// <see cref="Ok"/> goes false and stays so, that read and every later one give 0 or "", and <see cref="Left"/> is 0,
    /// so a loop on it ends. <see cref="Position"/> stays where the failed read began.
    /// </summary>
    public sealed class ByteReader
    {
        private readonly string _bytes;

        public ByteReader(string bytes) { _bytes = bytes; }

        public bool Ok { get; private set; } = true;
        public int Position { get; private set; }
        public int Left => Ok ? _bytes.Length - Position : 0;

        public void Fail() => Ok = false;

        private bool Has(double count)
        {
            // a count can come from the data or from a mod's arithmetic: negative, a fraction and NaN fail like a short read
            if (Ok && count >= 0 && count <= Left && count == Math.Floor(count)) return true;
            Ok = false;
            return false;
        }

        /// <summary>The next <paramref name="size"/> bytes (1 to 8), lowest first; 0 when they aren't there.</summary>
        public ulong Get(int size)
        {
            if (!Has(size)) return 0;
            ulong bits = 0;
            for (int i = 0; i < size; i++) bits |= (ulong)(byte)_bytes[Position + i] << (8 * i);
            Position += size;
            return bits;
        }

        /// <summary>The next <paramref name="count"/> bytes as a byte string; "" when they aren't there.</summary>
        public string Bytes(double count)
        {
            if (!Has(count)) return "";
            string s = _bytes.Substring(Position, (int)count);
            Position += (int)count;
            return s;
        }

        public bool Skip(double count)
        {
            if (!Has(count)) return false;
            Position += (int)count;
            return true;
        }

        /// <summary>The next <paramref name="count"/> bytes as UTF-8 text. Bytes that aren't valid UTF-8 fail the reader.</summary>
        public string Utf8(double count)
        {
            int at = Position;
            string raw = Bytes(count);
            if (!Ok) return "";
            if (ModBytes.TryDecodeUtf8(ModBytes.ToArray(raw), out string text)) return text;
            Position = at;
            Ok = false;
            return "";
        }

        /// <summary>How many bytes <see cref="Prefixed16"/> would read as text: 0 when they aren't there.</summary>
        public int PrefixedLength
        {
            get
            {
                if (Left < 2) return 0;
                int n = (byte)_bytes[Position] | (byte)_bytes[Position + 1] << 8;
                return n <= Left - 2 ? n : 0;
            }
        }

        /// <summary>UTF-8 text behind its u16 length (<see cref="ByteWriter.PutPrefixed16"/>).</summary>
        public string Prefixed16()
        {
            int at = Position;
            int n = (int)Get(2);
            string text = Utf8(n);
            if (!Ok) Position = at;
            return text;
        }
    }
}
