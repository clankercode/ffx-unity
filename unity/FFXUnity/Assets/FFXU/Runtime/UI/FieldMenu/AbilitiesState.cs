#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>One row of the game's Abilities list (<c>g_TkMenuItemList</c> plus its command record).</summary>
    public struct AbilitiesRow
    {
        public const byte FlagUsable = 0x01;
        /// <summary>Command record <c>+0x22</c> bit 6: usable outside battle on the party; bit 7 on aeons.</summary>
        public const byte CommandParty = 0x40;
        public const byte CommandAeons = 0x80;

        public ushort Id;
        public byte Flags;
        public byte Mp;
        public byte Category;
        public byte CommandFlags;
        public byte Recovery;

        public bool Usable => (Flags & FlagUsable) != 0;
        /// <summary>The game lets the menu use it on someone (white magic such as Cure, Esuna, Life).</summary>
        public bool FieldUse => (CommandFlags & (CommandParty | CommandAeons)) != 0;
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle › Abilities page (<c>"FXAB"</c> v1, lane B152), matching
    /// <c>native/include/ffx_unity_abilities.h</c>. Parses in place; no allocation after construction.
    /// </summary>
    public sealed class AbilitiesState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 80;
        public const int HelpBytes = 128;
        public const int RowBytes = 8;
        public const int MaxRows = 128;
        public const int MaxPlayers = 8;
        public const int MaxSummons = 16;
        public const int WireBytes = HeaderBytes + HelpBytes + RowBytes * MaxRows;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagListReady = 0x02;
        public const ushort FlagTargetOpen = 0x04;
        public const ushort FlagTargetReady = 0x08;
        public const ushort FlagSingleTarget = 0x10;
        public const ushort FlagAeons = 0x20;

        /// <summary><c>TkMenuCtrlAbility</c> state: the list waits for input.</summary>
        public const uint CtrlList = 4;

        /// <summary>Command categories (record <c>+0x18</c>) the page groups into tabs.</summary>
        public const byte CategoryBlack = 1;
        public const byte CategoryWhite = 2;
        public const byte CategorySkill = 3;
        public const byte CategorySpecial = 14;

        public uint Update;
        public ushort Flags;
        public byte Chr = 0xff;
        public byte Members;
        public ushort Mp;
        public ushort MaxMp;
        public uint CtrlState;
        public int CursorRow = -1;
        public byte Column;
        public byte VisibleLines;
        public int TopLine;
        public ushort Lines;
        public int RowCount;
        public int TargetCursor = -1;
        /// <summary>What the cast restores (<c>0x0186a392</c>): 0 HP, 1 MP, 2 both, 3 any target.</summary>
        public byte TargetKind;
        public ushort TargetMask;
        public ushort Command;
        public byte HelpLength;
        public byte TargetCount;
        public byte PlayerPos;

        public readonly byte[] Players = new byte[MaxPlayers];
        public readonly byte[] Summons = new byte[MaxSummons];
        public readonly byte[] Help = new byte[HelpBytes];
        public readonly AbilitiesRow[] Rows = new AbilitiesRow[MaxRows];

        public AbilitiesState() => Clear();

        public bool Open => (Flags & FlagOpen) != 0;
        public bool ListReady => (Flags & FlagListReady) != 0;
        public bool TargetOpen => (Flags & FlagTargetOpen) != 0;
        public bool TargetReady => (Flags & FlagTargetReady) != 0;
        public bool TargetSingle => (Flags & FlagSingleTarget) != 0;
        public bool TargetAeons => (Flags & FlagAeons) != 0;
        /// <summary>The game takes a pad press now (the list or the target window waits).</summary>
        public bool InputReady => ListReady || TargetReady;

        /// <summary>The list entry under the cursor (column + 2 × row), -1 for none.</summary>
        public int Cursor => CursorRow < 0 || RowCount == 0 ? -1 : Math.Min(CursorRow * 2 + Column, RowCount - 1);

        public bool IsTargetValid(int row) => (uint)row < 16u && (TargetMask & (1 << row)) != 0;

        public void Clear()
        {
            Update = 0; Flags = 0; Chr = 0xff; Members = 0; Mp = 0; MaxMp = 0; CtrlState = 0;
            CursorRow = -1; Column = 0; VisibleLines = 0; TopLine = 0; Lines = 0; RowCount = 0;
            TargetCursor = -1; TargetKind = 0; TargetMask = 0; Command = 0; HelpLength = 0; TargetCount = 0;
            PlayerPos = 0;
            for (int i = 0; i < MaxPlayers; i++) Players[i] = 0xff;
            for (int i = 0; i < MaxSummons; i++) Summons[i] = 0xff;
            Array.Clear(Help, 0, HelpBytes);
            Array.Clear(Rows, 0, MaxRows);
        }

        /// <summary>Decodes <paramref name="length"/> bytes; false (state cleared) on a short or foreign record.</summary>
        public bool Parse(byte[] b, int length)
        {
            Clear();
            if (b == null || length < WireBytes || b.Length < WireBytes) return false;
            if (b[0] != (byte)'F' || b[1] != (byte)'X' || b[2] != (byte)'A' || b[3] != (byte)'B') return false;
            var s = b.AsSpan();
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(4)) != WireVersion) return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(6)) != WireBytes) return false;
            Update = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(8));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(12));
            Chr = b[14];
            Members = Math.Min(b[15], (byte)MaxPlayers);
            Mp = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(16));
            MaxMp = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(18));
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(20));
            CursorRow = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(24));
            Column = (byte)(b[26] != 0 ? 1 : 0);
            VisibleLines = b[27];
            TopLine = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(28));
            Lines = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(30));
            RowCount = Math.Min((int)BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(32)), MaxRows);
            TargetCursor = (sbyte)b[34];
            TargetKind = b[35];
            TargetMask = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(36));
            Command = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(38));
            HelpLength = Math.Min(b[40], (byte)HelpBytes);
            TargetCount = Math.Min(b[41], (byte)16);
            PlayerPos = Math.Min(b[42], (byte)(MaxPlayers - 1));
            Buffer.BlockCopy(b, 48, Players, 0, MaxPlayers);
            Buffer.BlockCopy(b, 56, Summons, 0, MaxSummons);
            Buffer.BlockCopy(b, HeaderBytes, Help, 0, HelpLength);
            for (int i = 0; i < RowCount; i++)
            {
                int at = HeaderBytes + HelpBytes + i * RowBytes;
                Rows[i] = new AbilitiesRow
                {
                    Id = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(at)),
                    Flags = b[at + 2],
                    Mp = b[at + 3],
                    Category = b[at + 4],
                    CommandFlags = b[at + 5],
                    Recovery = b[at + 6],
                };
            }
            return true;
        }

        /// <summary>Encodes into the wire record (the checks' fixtures and the staged self-test use it).</summary>
        public void Encode(byte[] b)
        {
            if (b == null || b.Length < WireBytes) throw new ArgumentException("buffer too short", nameof(b));
            Array.Clear(b, 0, WireBytes);
            var s = b.AsSpan();
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'A'; b[3] = (byte)'B';
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(4), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(6), WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(8), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(12), Flags);
            b[14] = Chr; b[15] = Members;
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(16), Mp);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(18), MaxMp);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(20), CtrlState);
            BinaryPrimitives.WriteInt16LittleEndian(s.Slice(24), (short)CursorRow);
            b[26] = Column; b[27] = VisibleLines;
            BinaryPrimitives.WriteInt16LittleEndian(s.Slice(28), (short)TopLine);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(30), Lines);
            int rows = Math.Min(RowCount, MaxRows);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(32), (ushort)rows);
            b[34] = unchecked((byte)(sbyte)TargetCursor);
            b[35] = TargetKind;
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(36), TargetMask);
            BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(38), Command);
            int help = Math.Min((int)HelpLength, HelpBytes);
            b[40] = (byte)help; b[41] = TargetCount; b[42] = PlayerPos;
            Buffer.BlockCopy(Players, 0, b, 48, MaxPlayers);
            Buffer.BlockCopy(Summons, 0, b, 56, MaxSummons);
            Buffer.BlockCopy(Help, 0, b, HeaderBytes, help);
            for (int i = 0; i < rows; i++)
            {
                int at = HeaderBytes + HelpBytes + i * RowBytes;
                var r = Rows[i];
                BinaryPrimitives.WriteUInt16LittleEndian(s.Slice(at), r.Id);
                b[at + 2] = r.Flags; b[at + 3] = r.Mp; b[at + 4] = r.Category;
                b[at + 5] = r.CommandFlags; b[at + 6] = r.Recovery;
            }
        }

        public void CopyFrom(AbilitiesState o)
        {
            Update = o.Update; Flags = o.Flags; Chr = o.Chr; Members = o.Members; Mp = o.Mp; MaxMp = o.MaxMp;
            CtrlState = o.CtrlState; CursorRow = o.CursorRow; Column = o.Column; VisibleLines = o.VisibleLines;
            TopLine = o.TopLine; Lines = o.Lines; RowCount = o.RowCount; TargetCursor = o.TargetCursor;
            TargetKind = o.TargetKind; TargetMask = o.TargetMask; Command = o.Command; HelpLength = o.HelpLength;
            TargetCount = o.TargetCount; PlayerPos = o.PlayerPos;
            Array.Copy(o.Players, Players, MaxPlayers);
            Array.Copy(o.Summons, Summons, MaxSummons);
            Array.Copy(o.Help, Help, HelpBytes);
            Array.Copy(o.Rows, Rows, MaxRows);
        }
    }
}
