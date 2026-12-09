// FFXU (lane B196, aeon-tutorial): the Aeons and Customize sections and every other option slot, decoded.
#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>One of the game's windows a section waits on (<c>g_TkMenuWindows</c>, see the header).</summary>
    public struct ExtraMenusWindow
    {
        public bool Present;
        /// <summary>The window's answer (<c>+0x45</c>): 0 waiting, &gt;0 picked, &lt;0 cancelled.</summary>
        public sbyte Answer;
        public ushort Rows;
        public short First;
        public short Cursor;
        public uint State;
    }

    /// <summary>One list row: a growth or customize ability (<see cref="FlagItem"/>), or a piece of gear (<see cref="FlagGear"/>).</summary>
    public struct ExtraMenusRow
    {
        public const byte FlagItem = 0x01;
        public const byte FlagGear = 0x02;

        /// <summary>Growth/ability rows: kinds the game draws as learnable (4 / 0xb).</summary>
        public const byte GrowLearnable = 4, GrowLearnt = 5, GrowLocked = 6, GrowShort = 7;
        public const byte KaizouUsable = 0xb, KaizouSame = 0xc, KaizouShort = 0xe, KaizouBlocked = 0xf, KaizouNoSlot = 0x10;

        /// <summary>The command or ability id (kernel), or the gear's save index.</summary>
        public ushort Id;
        public byte Kind;
        public byte Value;
        /// <summary>The item the row costs and how many (<see cref="FlagItem"/>).</summary>
        public ushort Item;
        public byte Need;
        public byte Flags;
        /// <summary>The gear's name record (<see cref="FlagGear"/>): name id, owner, kana.</summary>
        public ushort GearName;
        public byte GearCharacter;
        public byte GearKana;

        public bool HasItem => (Flags & FlagItem) != 0;
        public bool IsGear => (Flags & FlagGear) != 0;
        /// <summary>The gear's record key for <see cref="Interop.FfxGame.WeaponName"/>, or -1.</summary>
        public long GearRecord => IsGear ? GearName | (long)GearCharacter << 16 | (long)(GearKana != 0 ? 1 : 0) << 24 : -1;
    }

    /// <summary>
    /// Decoded read-only snapshot of the Triangle menu's slots without another reader (<c>"FXXM"</c> v1, lane B196):
    /// Aeons (slot 7), Customize (slot 9) and the rest, plus the story tutorial (slot 0x16) that opens them. Matches
    /// <c>native/include/ffx_unity_extra_menus.h</c>. Parses in place; no allocation after construction.
    /// </summary>
    public sealed class ExtraMenusState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 104;
        public const int HelpBytes = 128;
        public const int Labels = 16;
        public const int LabelBytes = 32;
        public const int RowBytes = 12;
        public const int MaxRows = 64;
        public const int Windows = 4;
        public const int WireBytes = HeaderBytes + HelpBytes + Labels * LabelBytes + RowBytes * MaxRows;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagTutorial = 0x02;
        public const ushort FlagKana = 0x04;

        public const byte FocusOther = 0;
        public const byte FocusAeonCommands = 1;
        public const byte FocusAeonStatus = 2;
        public const byte FocusAeonGrowth = 3;
        public const byte FocusAeonStats = 4;
        public const byte FocusCustomizeGear = 5;
        public const byte FocusCustomizeList = 6;
        public const byte FocusAeonList = 7;

        /// <summary>The slots the record names (the game's menu slot numbers, <c>MainMask</c> bits).</summary>
        public const int SlotAeons = 7;
        public const int SlotCustomize = 9;
        public const int SlotTutorial = 0x16;

        /// <summary>Label indices: the 3 aeon command rows, then the 10 stat names.</summary>
        public const int LabelCommands = 0;
        public const int LabelStats = 3;
        public const int Stats = 10;

        /// <summary>Aeon command kinds (<c>0x0186a5b0</c>).</summary>
        public const byte CommandStatus = 0, CommandGrowth = 1, CommandStats = 2;

        public uint Update;
        public ushort Flags;
        public byte Slot;
        public byte Focus;
        public uint Ctrl;
        public uint MainMask;
        public int TutoChoice = -1;
        public uint TutoCtrl;
        public byte Aeon = 0xff;
        public byte AeonCount;
        public byte AeonPos;
        public byte CommandCount;
        public readonly byte[] CommandKinds = new byte[3];
        public uint GrowMask;
        public uint AffordMask;
        public readonly ExtraMenusWindow[] Window = new ExtraMenusWindow[Windows];
        public byte HelpLength;
        public int RowCount;
        public byte LabelCount;
        public ushort RowBase;
        public readonly byte[] Help = new byte[HelpBytes];
        /// <summary>Each label's game-text bytes (up to the first 0) and its length.</summary>
        public readonly byte[][] Label = new byte[Labels][];
        public readonly int[] LabelLength = new int[Labels];
        public readonly ExtraMenusRow[] Rows = new ExtraMenusRow[MaxRows];

        public ExtraMenusState()
        {
            for (int i = 0; i < Labels; i++) Label[i] = new byte[LabelBytes];
            Clear();
        }

        public bool Open => (Flags & FlagOpen) != 0;
        public bool Tutorial => (Flags & FlagTutorial) != 0;
        public bool Kana => (Flags & FlagKana) != 0;

        public void Clear()
        {
            Update = 0; Flags = 0; Slot = 0; Focus = 0; Ctrl = 0; MainMask = 0; TutoChoice = -1; TutoCtrl = 0;
            Aeon = 0xff; AeonCount = 0; AeonPos = 0; CommandCount = 0; GrowMask = 0; AffordMask = 0;
            HelpLength = 0; RowCount = 0; LabelCount = 0; RowBase = 0;
            for (int i = 0; i < 3; i++) CommandKinds[i] = 0xff;
            Array.Clear(Window, 0, Windows);
            Array.Clear(Help, 0, HelpBytes);
            for (int i = 0; i < Labels; i++) { Array.Clear(Label[i], 0, LabelBytes); LabelLength[i] = 0; }
            Array.Clear(Rows, 0, MaxRows);
        }

        /// <summary>Decodes <paramref name="length"/> bytes; false (state cleared) on a short or foreign record.</summary>
        public bool Parse(byte[] b, int length)
        {
            Clear();
            if (b == null || length < WireBytes || b.Length < WireBytes) return false;
            if (b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'X' || b[3] != (byte)'M') return false;
            var s = b.AsSpan();
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(4)) != WireVersion) return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(6)) != WireBytes) return false;
            Update = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(8));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(12));
            Slot = b[14];
            Focus = b[15];
            Ctrl = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(16));
            MainMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(20));
            TutoChoice = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(24));
            TutoCtrl = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(28));
            Aeon = b[32];
            AeonCount = b[33];
            AeonPos = b[34];
            CommandCount = Math.Min(b[35], (byte)3);
            Buffer.BlockCopy(b, 36, CommandKinds, 0, 3);
            GrowMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(40));
            AffordMask = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(44));
            for (int i = 0; i < Windows; i++)
            {
                int at = 48 + 12 * i;
                Window[i] = new ExtraMenusWindow
                {
                    Present = b[at] != 0,
                    Answer = unchecked((sbyte)b[at + 1]),
                    Rows = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 2)),
                    First = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(at + 4)),
                    Cursor = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(at + 6)),
                    State = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(at + 8)),
                };
            }
            HelpLength = Math.Min(b[96], (byte)HelpBytes);
            RowCount = Math.Min((int)b[97], MaxRows);
            LabelCount = Math.Min(b[98], (byte)Labels);
            RowBase = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(100));
            Buffer.BlockCopy(b, HeaderBytes, Help, 0, HelpLength);
            int labels = HeaderBytes + HelpBytes;
            for (int i = 0; i < Labels; i++)
            {
                int at = labels + i * LabelBytes;
                Buffer.BlockCopy(b, at, Label[i], 0, LabelBytes);
                int n = 0;
                while (n < LabelBytes && Label[i][n] != 0) n++;
                LabelLength[i] = n;
            }
            int rows = labels + Labels * LabelBytes;
            for (int i = 0; i < RowCount; i++)
            {
                int at = rows + i * RowBytes;
                Rows[i] = new ExtraMenusRow
                {
                    Id = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at)),
                    Kind = b[at + 2],
                    Value = b[at + 3],
                    Item = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 4)),
                    Need = b[at + 6],
                    Flags = b[at + 7],
                    GearName = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at + 8)),
                    GearCharacter = b[at + 10],
                    GearKana = b[at + 11],
                };
            }
            return true;
        }

        /// <summary>Encodes into the wire record (the checks' fixtures use it).</summary>
        public void Encode(byte[] b)
        {
            if (b == null || b.Length < WireBytes) throw new ArgumentException("buffer too short", nameof(b));
            Array.Clear(b, 0, WireBytes);
            var s = b.AsSpan();
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'X'; b[3] = (byte)'M';
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(4), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(6), WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(8), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(12), Flags);
            b[14] = Slot; b[15] = Focus;
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(16), Ctrl);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(20), MainMask);
            BinaryPrimitives.WriteInt32LittleEndian(s.Slice(24), TutoChoice);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(28), TutoCtrl);
            b[32] = Aeon; b[33] = AeonCount; b[34] = AeonPos; b[35] = CommandCount;
            Buffer.BlockCopy(CommandKinds, 0, b, 36, 3);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(40), GrowMask);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(44), AffordMask);
            for (int i = 0; i < Windows; i++)
            {
                int at = 48 + 12 * i;
                var w = Window[i];
                b[at] = (byte)(w.Present ? 1 : 0);
                b[at + 1] = unchecked((byte)w.Answer);
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 2), w.Rows);
                BinaryPrimitives.WriteInt16LittleEndian(s.Slice(at + 4), w.First);
                BinaryPrimitives.WriteInt16LittleEndian(s.Slice(at + 6), w.Cursor);
                BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at + 8), w.State);
            }
            int help = Math.Min((int)HelpLength, HelpBytes);
            int rowCount = Math.Min(RowCount, MaxRows);
            b[96] = (byte)help; b[97] = (byte)rowCount; b[98] = Math.Min(LabelCount, (byte)Labels);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(100), RowBase);
            Buffer.BlockCopy(Help, 0, b, HeaderBytes, help);
            int labels = HeaderBytes + HelpBytes;
            for (int i = 0; i < Labels; i++)
                Buffer.BlockCopy(Label[i], 0, b, labels + i * LabelBytes, Math.Min(LabelLength[i], LabelBytes - 1));
            int rows = labels + Labels * LabelBytes;
            for (int i = 0; i < rowCount; i++)
            {
                int at = rows + i * RowBytes;
                var r = Rows[i];
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at), r.Id);
                b[at + 2] = r.Kind; b[at + 3] = r.Value;
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 4), r.Item);
                b[at + 6] = r.Need; b[at + 7] = r.Flags;
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at + 8), r.GearName);
                b[at + 10] = r.GearCharacter; b[at + 11] = r.GearKana;
            }
        }

        /// <summary>For the checks: sets label <paramref name="i"/> to raw game-text bytes.</summary>
        public void SetLabel(int i, byte[] text)
        {
            if ((uint)i >= Labels || text == null) return;
            int n = Math.Min(text.Length, LabelBytes - 1);
            Array.Clear(Label[i], 0, LabelBytes);
            Buffer.BlockCopy(text, 0, Label[i], 0, n);
            LabelLength[i] = n;
            if (LabelCount < i + 1) LabelCount = (byte)(i + 1);
        }

        /// <summary>The game's cursor row in the focused window, -1 for none.</summary>
        public int Cursor
        {
            get
            {
                int w = Focus switch
                {
                    FocusAeonCommands => 0,
                    FocusAeonStatus => 1,
                    FocusAeonGrowth => 2,
                    FocusAeonStats => 3,
                    FocusCustomizeGear => 0,
                    FocusCustomizeList => 2,
                    _ => -1,
                };
                if (Focus == FocusAeonList) return AeonCount > 0 ? AeonPos : -1;
                return w >= 0 && Window[w].Present ? Window[w].Cursor : -1;
            }
        }
    }
}
