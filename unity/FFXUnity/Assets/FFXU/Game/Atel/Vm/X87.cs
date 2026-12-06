// FFXU (lane C2, atel-vm): the arithmetic of the Atel interpreter on plain values, with the x87's float rules.
// Follows ffx-rust's `ffx-script` (`src/vm/exec.rs`, `src/vm/mod.rs`) and `ffx-bridge` (`src/x87.rs`),
// MIT OR Apache-2.0 (see THIRD-PARTY-NOTICES.md).
#nullable enable
using System;

namespace FFXU.Game.Atel.Vm
{
    /// <summary>
    /// The interpreter's arithmetic as the game computes it: integer operations wrap, floats are <c>f32</c> bits
    /// computed on the x87 (a NaN operand propagates as the x87 does, the larger significand winning; an invalid
    /// operation gives the default NaN), conversions truncate as <c>_ftol2_sse</c>. Floats are passed as their bits so
    /// that no NaN payload is touched by the runtime's own float handling.
    /// </summary>
    public static class X87
    {
        /// <summary>The x87's default NaN (an invalid operation's result).</summary>
        public const uint DefaultNan = 0xffc00000;
        public const uint One = 0x3f800000;
        public const uint MinusOne = 0xbf800000;

        public static float F(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));
        public static uint Bits(float f) => unchecked((uint)BitConverter.SingleToInt32Bits(f));

        public static bool IsNan(uint bits) => (bits & 0x7f800000) == 0x7f800000 && (bits & 0x007fffff) != 0;

        /// <summary>An <c>f32</c> after an x87 <c>fld</c>/<c>fstp</c> round trip: signalling NaNs come back quiet.</summary>
        public static uint ThroughX87(uint bits) => IsNan(bits) ? bits | 0x00400000 : bits;

        /// <summary><c>cvttsd2si</c> of an <c>f64</c>: truncation toward zero, <c>0x80000000</c> for NaN and out of range.</summary>
        public static uint Cvttsd2si(double x)
        {
            if (double.IsNaN(x) || x >= 2147483648.0 || x <= -2147483649.0) return 0x80000000;
            return unchecked((uint)(int)Math.Truncate(x));
        }

        /// <summary><c>_ftol2_sse</c> on an <c>f32</c>.</summary>
        public static uint Ftol(uint bits) => IsNan(bits) ? 0x80000000 : Cvttsd2si(F(bits));

        /// <summary><c>fstp m32</c> of an x87 value: rounded to nearest; a NaN keeps its sign and top significand bits.</summary>
        public static uint Store(double x)
        {
            if (double.IsNaN(x))
            {
                ulong b = unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
                uint frac = (uint)((b & 0x000fffffffffffffUL) >> 29);
                uint sign = (uint)(b >> 63) << 31;
                return sign | 0x7fc00000 | frac;
            }
            return Bits((float)x);
        }

        /// <summary>The NaN an x87 operation on <paramref name="a"/> and <paramref name="b"/> gives when either is
        /// NaN (quieted): the one NaN, or of two the larger significand, the positive one on a tie.</summary>
        public static bool Nan(uint a, uint b, out uint result)
        {
            bool na = IsNan(a), nb = IsNan(b);
            if (!na && !nb) { result = 0; return false; }
            if (na && !nb) { result = a | 0x00400000; return true; }
            if (!na) { result = b | 0x00400000; return true; }
            uint ma = (a | 0x00400000) & 0x007fffff, mb = (b | 0x00400000) & 0x007fffff;
            result = (ma > mb || (ma == mb && a >> 31 == 0) ? a : b) | 0x00400000;
            return true;
        }

        /// <summary>An x87 binary operation on two <c>f32</c>, stored as <c>f32</c>. The x87 at 53 bits then
        /// <c>fstp</c> rounds <c>+ - * /</c> of <c>f32</c> values the same as one correct rounding, which is what
        /// computing in <c>double</c> and narrowing once gives.</summary>
        public static uint Binary(uint a, uint b, char op)
        {
            if (Nan(a, b, out uint n)) return n;
            double x = F(a), y = F(b);
            double r = op switch
            {
                '+' => x + y,
                '-' => x - y,
                '*' => x * y,
                '/' => x / y,
                _ => throw new ArgumentOutOfRangeException(nameof(op)),
            };
            return double.IsNaN(r) ? DefaultNan : Bits((float)r);
        }

        /// <summary>Opcodes <c>14</c>-<c>17</c> on floats.</summary>
        public static uint FloatBinary(byte op, uint a, uint b) => op switch
        {
            0x14 => Binary(a, b, '+'),
            0x15 => Binary(a, b, '-'),
            0x16 => Binary(a, b, '*'),
            0x17 => Binary(a, b, '/'),
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };

        /// <summary>Opcode <c>1a</c>: times -1.0 (a NaN keeps its sign).</summary>
        public static uint Negate(uint a) => Binary(a, MinusOne, '*');

        /// <summary>Whether the x87 found <c>x &gt;= 1.0</c> (ordered).</summary>
        public static bool AtLeastOne(uint x) => !IsNan(x) && F(x) >= 1.0f;

        /// <summary>A float comparison: the original tests <c>==</c>, <c>&gt;</c> and <c>&gt;=</c> and inverts for the
        /// others, so <c>!=</c>, <c>&lt;=</c> and <c>&lt;</c> are true when either is NaN.</summary>
        public static bool FloatCompare(byte op, uint ab, uint bb)
        {
            bool nan = IsNan(ab) || IsNan(bb);
            float a = F(ab), b = F(bb);
            bool eq = !nan && a == b, gt = !nan && a > b, ge = !nan && a >= b;
            return op switch
            {
                0x06 => eq,
                0x07 => !eq,
                0x08 or 0x0a => gt,
                0x0d or 0x0f => !gt,
                0x0c or 0x0e => ge,
                0x09 or 0x0b => !ge,
                _ => throw new ArgumentOutOfRangeException(nameof(op)),
            };
        }

        /// <summary>An integer comparison (<c>06</c>-<c>0f</c>), <c>a</c> pushed first.</summary>
        public static bool IntCompare(byte op, uint a, uint b)
        {
            int sa = unchecked((int)a), sb = unchecked((int)b);
            return op switch
            {
                0x06 => a == b,
                0x07 => a != b,
                0x08 => a > b,
                0x0d => a <= b,
                0x0c => a >= b,
                0x09 => a < b,
                0x0a => sa > sb,
                0x0f => sa <= sb,
                0x0e => sa >= sb,
                0x0b => sa < sb,
                _ => throw new ArgumentOutOfRangeException(nameof(op)),
            };
        }

        /// <summary>An integer binary opcode: <c>03</c> or, <c>04</c> xor, <c>05</c> and, <c>12</c>/<c>13</c> shifts (by
        /// <c>b</c> mod 32), <c>14</c>-<c>18</c> add, sub, mul, div, mod. Division by zero and <c>int.MinValue / -1</c>
        /// fault, as the original's <c>idiv</c> does.</summary>
        public static uint IntBinary(byte op, uint a, uint b)
        {
            int sa = unchecked((int)a), sb = unchecked((int)b);
            switch (op)
            {
                case 0x03: return a | b;
                case 0x04: return a ^ b;
                case 0x05: return a & b;
                case 0x12: return a << (int)(b & 31);
                case 0x13: return unchecked((uint)(sa >> (int)(b & 31)));
                case 0x14: return unchecked(a + b);
                case 0x15: return unchecked(a - b);
                case 0x16: return unchecked(a * b);
                case 0x17:
                case 0x18:
                    if (sb == 0 || (sa == int.MinValue && sb == -1))
                        throw new AtelFaultException($"script integer division {sa} by {sb}: the original's idiv faults");
                    return unchecked((uint)(op == 0x17 ? sa / sb : sa % sb));
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        /// <summary>The bit tests: <c>10</c> (bit <c>b</c> of <c>a</c> set), <c>11</c> (clear).</summary>
        public static bool BitTest(byte op, uint a, uint b)
        {
            bool set = (a & (1u << (int)(b & 31))) != 0;
            return op == 0x10 ? set : !set;
        }

        /// <summary>A stack slot read as an integer (<c>AtelPopStackInteger</c>).</summary>
        public static uint SlotInt(byte kind, uint raw) => kind == StackLayout.Int ? raw : Ftol(raw);

        /// <summary>A stack slot read as <c>f32</c> bits (<c>AtelPopStackFloat</c>).</summary>
        public static uint SlotFloat(byte kind, uint raw) =>
            kind == StackLayout.Float ? ThroughX87(raw) : Bits((float)unchecked((int)raw));

        /// <summary>A variable's element as an integer (<c>AtelGetValueInteger</c>).</summary>
        public static uint ValueInt(uint kind, uint raw) => kind switch
        {
            VarLayout.U8 => raw & 0xff,
            VarLayout.I8 => unchecked((uint)(int)(sbyte)(byte)raw),
            VarLayout.U16 => raw & 0xffff,
            VarLayout.I16 => unchecked((uint)(int)(short)(ushort)raw),
            VarLayout.U32 or VarLayout.I32 => raw,
            VarLayout.F32 => Ftol(raw),
            _ => 0,
        };

        /// <summary>A variable's element as <c>f32</c> bits (<c>AtelGetValueFloat</c>).</summary>
        public static uint ValueFloat(uint kind, uint raw) => kind switch
        {
            VarLayout.U8 => Bits((byte)raw),
            VarLayout.I8 => Bits((sbyte)(byte)raw),
            VarLayout.U16 => Bits((ushort)raw),
            VarLayout.I16 => Bits((short)(ushort)raw),
            VarLayout.U32 => Bits((float)(double)raw),
            VarLayout.I32 => Bits((float)unchecked((int)raw)),
            VarLayout.F32 => ThroughX87(raw),
            _ => 0,
        };

        /// <summary>What storing <paramref name="value"/> into a variable of type <paramref name="kind"/> writes
        /// (<c>AtelSetValueInteger</c>): false for types that store nothing. With <paramref name="clamp"/> narrow types
        /// saturate; without, they keep the low bytes.</summary>
        public static bool StoreInt(uint kind, int value, bool clamp, out uint bytes, out int width)
        {
            int Sat(int lo, int hi) => clamp ? Math.Min(Math.Max(value, lo), hi) : value;
            switch (kind)
            {
                case VarLayout.U8: bytes = unchecked((uint)Sat(0, 0xff)) & 0xff; width = 1; return true;
                case VarLayout.I8: bytes = unchecked((uint)Sat(-0x80, 0x7f)) & 0xff; width = 1; return true;
                case VarLayout.U16: bytes = unchecked((uint)Sat(0, 0xffff)) & 0xffff; width = 2; return true;
                case VarLayout.I16: bytes = unchecked((uint)Sat(-0x8000, 0x7fff)) & 0xffff; width = 2; return true;
                case VarLayout.U32:
                case VarLayout.I32: bytes = unchecked((uint)value); width = 4; return true;
                case VarLayout.F32: bytes = Bits((float)value); width = 4; return true;
                default: bytes = 0; width = 0; return false;
            }
        }

        /// <summary>What storing the <c>f32</c> <paramref name="bits"/> writes (<c>AtelSetValueFloat</c>).</summary>
        public static bool StoreFloat(uint kind, uint bits, bool clamp, out uint bytes, out int width)
        {
            if (kind == VarLayout.F32) { bytes = ThroughX87(bits); width = 4; return true; }
            return StoreInt(kind, unchecked((int)Ftol(bits)), clamp, out bytes, out width);
        }
    }

    /// <summary>The original faults here (an <c>idiv</c> by zero): the game would stop.</summary>
    public sealed class AtelFaultException : Exception
    {
        public AtelFaultException(string message) : base(message) { }
    }
}
