// FFXU (lane B154, blitz-ui; v2 lane B180, blitz-ui-3; v3 lane B362, blitz-sleep-marker): the decoded match record.
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// A blitzball match as the game holds it (<c>"FXBZ"</c> v3, <c>native/include/ffx_unity_blitz.h</c>): the score,
    /// the clock, the holder, the decision bytes and every swimmer's and the ball's position; since v2 every
    /// swimmer's facing, the pass menu's target, the holder's techniques and the team menus' stats (bltz0200);
    /// since v3 (lane B362) every swimmer's status and sleep ticks. Decoded in place: no allocation after construction.
    /// </summary>
    public sealed class BlitzState
    {
        public const ushort WireVersion = 3;
        public const int WireBytes = 848;
        public const int Slots = 16;
        public const int Stats = 4;
        /// <summary>The holder's equipped techniques at most (the game keeps 5 a player).</summary>
        public const int MaxTechs = 5;
        /// <summary>The team menus' stat rows: <see cref="SetupStat"/>.</summary>
        public const int SetupStats = 8;
        public const int Windows = 8;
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
        /// <summary>The team menus (bltz0200): only the set-up block is set.</summary>
        public const ushort FlagSetUp = 0x40;
        /// <summary>Window 0 shows the Action Commands for a holder of ours.</summary>
        public const ushort FlagActionMenu = 0x80;
        /// <summary>Window 0 shows "Pass to:"; <see cref="PassTarget"/> is the swimmer its cursor is on.</summary>
        public const ushort FlagPassMenu = 0x100;

        public const byte TechAffordable = 0x01;
        public const byte TechShoot = 0x02;
        public const byte TechPass = 0x04;
        /// <summary><see cref="Status"/>: the game has the swimmer asleep (a sleep tech landed; he wakes when his
        /// ticks run out).</summary>
        public const byte StatusAsleep = 0x01;

        /// <summary>Lane B368: <see cref="Movement"/> values (<c>bltz0000</c> v215 / <c>bltz0002</c> v213).</summary>
        public const byte MovementAuto = 0;
        public const byte MovementManualA = 1;
        public const byte MovementManualB = 2;

        /// <summary>The team menus' stat rows, in the record's order (the game's Team Data panel draws them so).</summary>
        public enum SetupStat { HP = 0, SP = 1, EN = 2, AT = 3, PA = 4, BL = 5, SH = 6, CA = 7 }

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
        // v2
        public byte PassTarget = 0xff;
        public sbyte PassCursor = -1;
        public readonly byte[] PassCandidates = new byte[4];
        public ushort YawMask;
        /// <summary>Each swimmer's facing (radians, the field's actor yaw: heading (cos, sin) on (x, z)).</summary>
        public readonly float[] Yaw = new float[Slots];
        public short HolderHp, PassBase, ShootBase;
        public byte TechCount, Barred;
        public readonly byte[] TechId = new byte[MaxTechs], TechFlags = new byte[MaxTechs];
        public readonly short[] TechCost = new short[MaxTechs];
        public byte Marker = 0xff;
        public readonly byte[] Player = new byte[Slots], Mark = new byte[Slots];
        public readonly short[] Setup = new short[SetupStats * Slots];
        public readonly byte[] WindowMessage = new byte[Windows];
        // lane B283 (auto Tech Copy): this run's counts and the window now (bytes 788..800)
        public ushort TechCopyChances, TechCopyPresses, TechCopyCopied, TechCopyMissed;
        /// <summary>The last result's technique (dictionary 27, 0 none) and learner (dictionary 26, 0xff none).</summary>
        public byte TechCopyLastTech, TechCopyLastPlayer = 0xff;
        /// <summary>0x01 the window is open, 0x02 FFXU holds Confirm, 0x04 auto Tech Copy is on.</summary>
        public byte TechCopyFlags;
        /// <summary>The window's half (1 first, 2 second: the only one a press can work in, 3 over).</summary>
        public byte TechCopyPhase;
        // lane B362 (v3): bytes 800..848
        /// <summary>Each swimmer's status bits (<see cref="StatusAsleep"/>).</summary>
        public readonly byte[] Status = new byte[Slots];
        /// <summary>Each swimmer's ticks left asleep (800 when a sleep tech lands), 0 awake.</summary>
        public readonly ushort[] Sleep = new ushort[Slots];
        // lane B368: runtime camera yaw from the game's Snapshot.Camera (not part of the wire record)
        /// <summary>
        /// The blitz camera's ground-plane forward yaw (radians, <c>atan2(target.z - eye.z, target.x - eye.x)</c>,
        /// matching <see cref="Yaw"/>), or <c>float.NaN</c> when unavailable. Updated on each match update alongside
        /// <see cref="Decode"/> so both <see cref="BlitzRadar"/> and Lua (<c>ffxu.blitz.state().camera_yaw</c>) read it.
        /// </summary>
        public float CameraYaw = float.NaN;

        public BlitzState() { Clear(); }

        public bool Active => (Flags & FlagActive) != 0;
        public bool MenuUp => (Flags & FlagMenu) != 0;
        public bool HasBall => (Flags & FlagBall) != 0;
        public bool Tutorial => (Flags & FlagTutorial) != 0;
        public bool SetUp => (Flags & FlagSetUp) != 0;
        public bool PassMenu => (Flags & FlagPassMenu) != 0;
        public bool ActionMenu => (Flags & FlagActionMenu) != 0;
        public bool HasYaw(int slot) => (uint)slot < Slots && (YawMask & (1 << slot)) != 0;
        /// <summary>The game has the swimmer asleep: the radar darkens his marker until he wakes.</summary>
        public bool Asleep(int slot) => (uint)slot < Slots && (Status[slot] & StatusAsleep) != 0;
        /// <summary>Lane B368: whether <see cref="CameraYaw"/> holds a finite camera-forward angle.</summary>
        public bool HasCameraYaw => !float.IsNaN(CameraYaw) && !float.IsInfinity(CameraYaw);
        public short SetupOf(SetupStat stat, int slot) =>
            (uint)slot < Slots ? Setup[(int)stat * Slots + slot] : (short)0;
        /// <summary>The message window <paramref name="window"/> shows, -1 none.</summary>
        public int MessageIn(int window) => (uint)window < Windows && WindowMessage[window] != 0xff ? WindowMessage[window] : -1;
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
            PassTarget = 0xff; PassCursor = -1; YawMask = 0; HolderHp = PassBase = ShootBase = 0; TechCount = Barred = 0;
            Marker = 0xff;
            for (int i = 0; i < PassCandidates.Length; i++) PassCandidates[i] = 0xff;
            Array.Clear(Yaw, 0, Slots);
            Array.Clear(TechId, 0, MaxTechs); Array.Clear(TechFlags, 0, MaxTechs); Array.Clear(TechCost, 0, MaxTechs);
            for (int i = 0; i < Slots; i++) { Player[i] = 0xff; Mark[i] = 0xff; }
            Array.Clear(Setup, 0, Setup.Length);
            for (int i = 0; i < Windows; i++) WindowMessage[i] = 0xff;
            TechCopyChances = TechCopyPresses = TechCopyCopied = TechCopyMissed = 0;
            TechCopyLastTech = 0; TechCopyLastPlayer = 0xff; TechCopyFlags = 0; TechCopyPhase = 0;
            Array.Clear(Status, 0, Slots); Array.Clear(Sleep, 0, Slots);
            CameraYaw = float.NaN;
        }

        /// <summary>
        /// Decodes <paramref name="buffer"/>'s first <paramref name="length"/> bytes; false (and cleared) when it isn't a
        /// whole v3 record.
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
            PassTarget = b[384];
            PassCursor = unchecked((sbyte)b[385]);
            for (int i = 0; i < 4; i++) PassCandidates[i] = b[386 + i];
            TechCount = (byte)Math.Min((int)b[390], MaxTechs);
            Barred = b[391];
            YawMask = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(392));
            for (int s = 0; s < Slots; s++) Yaw[s] = ReadF(b, 396 + 4 * s);
            HolderHp = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(460));
            PassBase = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(462));
            ShootBase = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(464));
            for (int i = 0; i < MaxTechs; i++)
            {
                int at = 468 + 4 * i;
                TechId[i] = b[at];
                TechFlags[i] = b[at + 1];
                TechCost[i] = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(at + 2));
            }
            Marker = b[488];
            for (int s = 0; s < Slots; s++) { Player[s] = b[492 + s]; Mark[s] = b[508 + s]; }
            for (int i = 0; i < Setup.Length; i++) Setup[i] = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(524 + 2 * i));
            for (int w = 0; w < Windows; w++) WindowMessage[w] = b[780 + w];
            TechCopyChances = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(788));
            TechCopyPresses = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(790));
            TechCopyCopied = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(792));
            TechCopyMissed = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(794));
            TechCopyLastTech = b[796];
            TechCopyLastPlayer = b[797];
            TechCopyFlags = b[798];
            TechCopyPhase = b[799];
            // lane B362 (v3): bytes 800..848
            for (int s = 0; s < Slots; s++)
            {
                Status[s] = b[800 + s];
                Sleep[s] = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(816 + 2 * s));
            }
            // Runtime-only field (not in wire record): never keep a stale yaw across transitions (e.g. match -> team menus).
            CameraYaw = float.NaN;
            return true;
        }

        private static float ReadF(ReadOnlySpan<byte> b, int at) =>
            BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(b.Slice(at)));
    }
}
