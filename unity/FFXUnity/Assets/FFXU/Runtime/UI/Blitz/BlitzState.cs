// FFXU (lane B154, blitz-ui): the decoded blitzball match record.
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// A blitzball match as the game holds it (<c>"FXBZ"</c> v1, <c>native/include/ffx_unity_blitz.h</c>): the score,
    /// the clock, the holder, the decision bytes and every swimmer's and the ball's position. Decoded in place: no
    /// allocation after construction.
    /// </summary>
    public sealed class BlitzState
    {
        public const ushort WireVersion = 1;
        public const int WireBytes = 384;
        public const int Slots = 16;
        public const int Stats = 4;
        /// <summary>
        /// Slots 0-7 are the player's team (the Aurochs in the story match), 8-15 the opponents. <see cref="ScoreA"/> is the
        /// player's team's score and <see cref="ScoreB"/> the opponents' (live: the Goers' goal raised B); the game's own
        /// HUD shows the opponents' number first.
        /// </summary>
        public const int TeamSize = 8;

        public const ushort FlagActive = 0x01;
        public const ushort FlagMenu = 0x02;
        public const ushort FlagHalfEnd = 0x04;
        public const ushort FlagLaterMatch = 0x08;
        public const ushort FlagBall = 0x10;
        /// <summary>The Luca tutorial (bltz0005): six swimmers, no score, clock or menu.</summary>
        public const ushort FlagTutorial = 0x20;

        public uint Update;
        public ushort Flags;
        public byte Holder = 0xff;
        public byte SlotBase;
        public byte ScoreA, ScoreB;
        public byte Movement;
        public byte Met;
        public int Clock, HalfLength;
        public sbyte Breakthrough = -1, Action = -1, PassTo = -1;
        public int AimX, AimY, Keeper;
        public ushort SlotMask;
        public float BallX, BallY, BallZ;
        public readonly float[] X = new float[Slots], Y = new float[Slots], Z = new float[Slots];
        public readonly short[] Stat = new short[Stats * Slots];

        public bool Active => (Flags & FlagActive) != 0;
        public bool MenuUp => (Flags & FlagMenu) != 0;
        public bool HasBall => (Flags & FlagBall) != 0;
        public bool Tutorial => (Flags & FlagTutorial) != 0;
        public bool HolderKnown => Holder < Slots;
        public bool HolderIsOurs => Holder < TeamSize;
        public bool HasSlot(int slot) => (uint)slot < Slots && (SlotMask & (1 << slot)) != 0;
        public short StatOf(int stat, int slot) => (uint)stat < Stats && (uint)slot < Slots ? Stat[stat * Slots + slot] : (short)0;

        /// <summary>
        /// Seconds left in the half, -1 when the half length is unknown. The clock counts seconds up (the game's TIME box
        /// shows it as m:ss; live: clock 186 of 300 with TIME 03:06).
        /// </summary>
        public int SecondsLeft => HalfLength > 0 ? Math.Max(0, HalfLength - Clock) : -1;

        public void Clear()
        {
            Update = 0; Flags = 0; Holder = 0xff; SlotBase = 0; ScoreA = ScoreB = 0; Movement = 0; Met = 0;
            Clock = HalfLength = 0; Breakthrough = Action = PassTo = -1; AimX = AimY = Keeper = 0; SlotMask = 0;
            BallX = BallY = BallZ = 0;
            Array.Clear(X, 0, Slots); Array.Clear(Y, 0, Slots); Array.Clear(Z, 0, Slots);
            Array.Clear(Stat, 0, Stat.Length);
        }

        /// <summary>
        /// Decodes <paramref name="buffer"/>'s first <paramref name="length"/> bytes; false (and cleared) when it isn't a
        /// whole v1 record.
        /// </summary>
        public bool Decode(byte[] buffer, int length)
        {
            if (buffer == null || length < WireBytes || buffer.Length < WireBytes
                || buffer[0] != (byte)'F' || buffer[1] != (byte)'X' || buffer[2] != (byte)'B' || buffer[3] != (byte)'Z')
            {
                Clear();
                return false;
            }
            var b = new ReadOnlySpan<byte>(buffer, 0, WireBytes);
            if (BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(4)) != WireVersion
                || BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(6)) != WireBytes)
            {
                Clear();
                return false;
            }
            Update = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(8));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(12));
            Holder = b[14];
            SlotBase = b[15];
            ScoreA = b[16];
            ScoreB = b[17];
            Movement = b[18];
            Met = b[19];
            Clock = BinaryPrimitives.ReadInt32LittleEndian(b.Slice(20));
            HalfLength = BinaryPrimitives.ReadInt32LittleEndian(b.Slice(24));
            Breakthrough = unchecked((sbyte)b[28]);
            Action = unchecked((sbyte)b[29]);
            PassTo = unchecked((sbyte)b[30]);
            AimX = BinaryPrimitives.ReadInt32LittleEndian(b.Slice(32));
            AimY = BinaryPrimitives.ReadInt32LittleEndian(b.Slice(36));
            Keeper = BinaryPrimitives.ReadInt32LittleEndian(b.Slice(40));
            SlotMask = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(44));
            BallX = ReadF(b, 48); BallY = ReadF(b, 52); BallZ = ReadF(b, 56);
            for (int s = 0; s < Slots; s++)
            {
                int at = 60 + 12 * s;
                X[s] = ReadF(b, at); Y[s] = ReadF(b, at + 4); Z[s] = ReadF(b, at + 8);
            }
            for (int i = 0; i < Stat.Length; i++) Stat[i] = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(256 + 2 * i));
            return true;
        }

        private static float ReadF(ReadOnlySpan<byte> b, int at) =>
            BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(b.Slice(at)));
    }
}
