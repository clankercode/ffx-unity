// FFXU (lane mp-overdrive, mod API 64): an Overdrive's result as the players of a shared battle send it to each other
// (channel 3). Tidus's, Auron's and Lulu's is a Limit of 22 bytes, Wakka's a Reel of 302; both little-endian. A body comes
// from another player's game, so a reader takes exactly what a mini-game can give and nothing else. The native side checks
// the same again before the game sees it.
using System;
using FFXU.Interop;

namespace FFXU.Modding
{
    /// <summary>Tidus's (0), Auron's (2) or Lulu's (5) result.</summary>
    public struct OverdriveLimit
    {
        /// <summary>The room's number for the battle.</summary>
        public uint Battle;
        public byte Chr;
        /// <summary>The character's how-manieth mini-game of the battle, from 1.</summary>
        public int Seq;
        /// <summary>0 a miss, 1 a hit; Lulu's hits up to 16.</summary>
        public int Count;
        /// <summary>The time left and the limit, in seconds.</summary>
        public float X, Y;
    }

    /// <summary>Wakka's (4) reels.</summary>
    public struct OverdriveReel
    {
        public uint Battle;
        public int Seq;
        /// <summary>Four spins of three (Element, Attack, Status, Aurochs): each 0..10, or all 0xFF when it did not run. The
        /// game fills only the spin of the reels chosen.</summary>
        public byte[] Symbols;
        public float Time, Start;
        /// <summary>The battle's random words as the owner's game had them when the reels stopped.</summary>
        public uint[] Brnd;
    }

    public static class OverdriveSyncCodec
    {
        public const byte LimitKind = 11, ReelKind = 12, Wakka = 4;
        public const int LimitBytes = 22, ReelBytes = 302, MaxCount = 16;
        public const int Symbols = FfxGame.OverdriveSymbols, Words = FfxGame.OverdriveWords;
        private const byte LastSymbol = 10, NoSymbol = 0xFF;

        public static bool HasWindow(int chr) => chr is 0 or 2 or 5;

        /// <summary>Why no mini-game gives <paramref name="l"/>, or null.</summary>
        public static string Refusal(in OverdriveLimit l)
        {
            if (!HasWindow(l.Chr)) return "chr must be 0 (Tidus), 2 (Auron) or 5 (Lulu)";
            if (l.Count < 0 || l.Count > MaxCount) return "count must be 0 to 16";
            return Finite(l.X) && Finite(l.Y) ? null : "x and y must be finite";
        }

        /// <summary>Why no reels give <paramref name="r"/>, or null.</summary>
        public static string Refusal(in OverdriveReel r)
        {
            if (r.Symbols is not { Length: Symbols }) return "the reels have 12 symbols";
            if (r.Brnd is not { Length: Words }) return "the reels have 68 random words";
            int ran = 0;
            for (int spin = 0; spin < Symbols; spin += 3)
            {
                int shown = 0;
                for (int i = spin; i < spin + 3; i++)
                {
                    if (r.Symbols[i] <= LastSymbol) shown++;
                    else if (r.Symbols[i] != NoSymbol) return "a symbol must be 0 to 10, or 255 for a spin that did not run";
                }
                if (shown is 1 or 2) return "a spin has three symbols, or 255 three times when it did not run";
                ran += shown;
            }
            // the reels go on using their spin: 255 there crashed every game that took it
            if (ran == 0) return "one spin at least must have run";
            return Finite(r.Time) && Finite(r.Start) ? null : "time and start must be finite";
        }

        /// <summary>The body, or null with why.</summary>
        public static byte[] Write(in OverdriveLimit l, out string why)
        {
            if ((why = Refusal(l)) != null) return null;
            var b = new byte[LimitBytes];
            Head(b, LimitKind, l.Battle, l.Chr, l.Seq);
            Put(b, 10, (uint)l.Count);
            Put(b, 14, Bits(l.X));
            Put(b, 18, Bits(l.Y));
            return b;
        }

        /// <summary>The body, or null with why.</summary>
        public static byte[] Write(in OverdriveReel r, out string why)
        {
            if ((why = Refusal(r)) != null) return null;
            var b = new byte[ReelBytes];
            Head(b, ReelKind, r.Battle, Wakka, r.Seq);
            r.Symbols.CopyTo(b, 10);
            Put(b, 22, Bits(r.Time));
            Put(b, 26, Bits(r.Start));
            for (int i = 0; i < Words; i++) Put(b, 30 + 4 * i, r.Brnd[i]);
            return b;
        }

        /// <summary>False, with why, for a body no player's game makes.</summary>
        public static bool TryRead(byte[] body, out OverdriveLimit l, out string why)
        {
            l = default;
            if ((why = Shape(body, LimitKind, LimitBytes, "a limit")) != null) return false;
            var read = new OverdriveLimit
            {
                Battle = Get(body, 1), Chr = body[5], Seq = (int)Get(body, 6), Count = (int)Get(body, 10),
                X = Float(Get(body, 14)), Y = Float(Get(body, 18)),
            };
            if ((why = Refusal(read)) != null) return false;
            l = read;
            return true;
        }

        /// <summary>False, with why, for a body no player's game makes.</summary>
        public static bool TryRead(byte[] body, out OverdriveReel r, out string why)
        {
            r = default;
            if ((why = Shape(body, ReelKind, ReelBytes, "a reel")) != null) return false;
            if (body[5] != Wakka) { why = "chr must be 4 (Wakka)"; return false; }
            var read = new OverdriveReel
            {
                Battle = Get(body, 1), Seq = (int)Get(body, 6), Symbols = new byte[Symbols], Brnd = new uint[Words],
                Time = Float(Get(body, 22)), Start = Float(Get(body, 26)),
            };
            Array.Copy(body, 10, read.Symbols, 0, Symbols);
            for (int i = 0; i < Words; i++) read.Brnd[i] = Get(body, 30 + 4 * i);
            if ((why = Refusal(read)) != null) return false;
            r = read;
            return true;
        }

        private static string Shape(byte[] body, byte kind, int length, string what)
        {
            if (body == null || body.Length == 0 || body[0] != kind) return "it is not " + what;
            return body.Length == length ? null : what + " has " + length + " bytes, not " + body.Length;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static uint Bits(float v) => (uint)BitConverter.SingleToInt32Bits(v);
        private static float Float(uint bits) => BitConverter.Int32BitsToSingle((int)bits);

        private static void Head(byte[] b, byte kind, uint battle, byte chr, int seq)
        {
            b[0] = kind;
            Put(b, 1, battle);
            b[5] = chr;
            Put(b, 6, (uint)seq);
        }

        private static void Put(byte[] b, int at, uint v)
        {
            for (int i = 0; i < 4; i++) b[at + i] = (byte)(v >> 8 * i);
        }

        private static uint Get(byte[] b, int at) => b[at] | (uint)b[at + 1] << 8 | (uint)b[at + 2] << 16 | (uint)b[at + 3] << 24;
    }
}
