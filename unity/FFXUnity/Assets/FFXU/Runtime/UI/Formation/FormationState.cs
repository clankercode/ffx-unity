#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.Formation
{
    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle-menu Formation page (<c>"FXFM"</c> v1, lane B117).
    /// Zero-allocation in-place decoder matching <c>native/include/ffx_unity_formation.h</c>.
    /// </summary>
    public sealed class FormationState
    {
        public const ushort WireVersion = 1;
        public const int WireBytes = 192;
        public const int MaxRows = 8;
        public const int HelpBytes = 128;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagInputReady = 0x02;
        public const ushort FlagPickingSecond = 0x04;

        /// <summary><c>ply_save + 0x2c</c> bit 0 (<c>MsGetSavePlyJoin</c>): currently in the party and selectable.</summary>
        public const byte PlyFlagJoin = 0x01;
        /// <summary><c>ply_save + 0x2c</c> bit 2 (<c>MsGetSavePlyFix</c>): story-locked (cannot leave or swap).</summary>
        public const byte PlyFlagFix = 0x04;
        /// <summary><c>ply_save + 0x2c</c> bit 4 (<c>MsGetSavePlyJoined</c>): has joined the party.</summary>
        public const byte PlyFlagJoined = 0x10;

        public uint Update;
        public ushort Flags;
        public byte ListMax;
        public byte ListMax2;
        public byte PartyMask;
        public byte HelpLength;
        public uint CtrlState;
        public int SwapFrom = -1;
        public int SwapTo = -1;

        public readonly byte[] Players = new byte[MaxRows];
        public readonly byte[] MemberFlags = new byte[MaxRows];
        public readonly byte[] Help = new byte[HelpBytes];

        public FormationState()
        {
            Clear();
        }

        public bool Open => (Flags & FlagOpen) != 0;
        public bool InputReady => (Flags & FlagInputReady) != 0;
        public bool PickingSecond => (Flags & FlagPickingSecond) != 0 && SwapTo >= 0;
        public int RowCount => ListMax2;
        public int ActiveCount => Math.Min((int)PartyMask, (int)ListMax2);
        public int ReserveCount => Math.Max(0, (int)ListMax2 - ActiveCount);
        public int ActiveCursor => PickingSecond ? SwapTo : SwapFrom;
        public int PendingPick => PickingSecond ? SwapFrom : -1;

        public bool IsJoinable(int row) =>
            (uint)row < ListMax2 && (MemberFlags[row] & PlyFlagJoin) != 0;

        public bool IsStoryFixed(int row) =>
            (uint)row < ListMax2 && (MemberFlags[row] & PlyFlagFix) != 0;

        public bool IsLocked(int row) =>
            (uint)row < ListMax2 && (row >= ListMax || !IsJoinable(row) || IsStoryFixed(row));

        public void Clear()
        {
            Update = 0;
            Flags = 0;
            ListMax = 0;
            ListMax2 = 0;
            PartyMask = 0;
            HelpLength = 0;
            CtrlState = 0;
            SwapFrom = -1;
            SwapTo = -1;
            for (int i = 0; i < MaxRows; i++)
            {
                Players[i] = 0xff;
                MemberFlags[i] = 0;
            }
            Array.Clear(Help, 0, Help.Length);
        }

        public void CopyFrom(FormationState src)
        {
            Update = src.Update;
            Flags = src.Flags;
            ListMax = src.ListMax;
            ListMax2 = src.ListMax2;
            PartyMask = src.PartyMask;
            HelpLength = src.HelpLength;
            CtrlState = src.CtrlState;
            SwapFrom = src.SwapFrom;
            SwapTo = src.SwapTo;
            Array.Copy(src.Players, Players, MaxRows);
            Array.Copy(src.MemberFlags, MemberFlags, MaxRows);
            Array.Copy(src.Help, Help, HelpBytes);
        }

        /// <summary>Decodes an <c>"FXFM"</c> v1 record in place with zero allocation.</summary>
        public bool Parse(byte[] data, int length)
        {
            if (data == null || length < WireBytes || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, WireBytes);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'F' || span[3] != (byte)'M')
                return false;
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            ushort bytes = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            if (version != WireVersion || bytes != WireBytes) return false;

            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(12, 2));
            byte rawListMax = span[14];
            byte rawListMax2 = span[15];
            byte rawPartyMask = span[16];
            byte rawHelpLen = span[17];

            ListMax2 = rawListMax2 > MaxRows ? (byte)MaxRows : rawListMax2;
            ListMax = rawListMax > ListMax2 ? ListMax2 : rawListMax;
            byte maxActive = ListMax2 < 3 ? ListMax2 : (byte)3;
            PartyMask = rawPartyMask > maxActive ? maxActive : rawPartyMask;
            HelpLength = rawHelpLen > HelpBytes ? (byte)HelpBytes : rawHelpLen;

            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20, 4));
            SwapFrom = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(24, 4));
            SwapTo = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(28, 4));

            for (int i = 0; i < MaxRows; i++)
            {
                Players[i] = span[32 + i];
                MemberFlags[i] = span[40 + i];
            }
            if (HelpLength > 0)
                span.Slice(64, HelpLength).CopyTo(Help);
            if (HelpLength < HelpBytes)
                Array.Clear(Help, HelpLength, HelpBytes - HelpLength);
            return true;
        }

        /// <summary>Encodes this state into a 192-byte <c>"FXFM"</c> v1 record (for EditMode tests).</summary>
        public int Encode(byte[] dest)
        {
            if (dest == null || dest.Length < WireBytes) return 0;
            Array.Clear(dest, 0, WireBytes);
            var span = new Span<byte>(dest, 0, WireBytes);
            span[0] = (byte)'F';
            span[1] = (byte)'X';
            span[2] = (byte)'F';
            span[3] = (byte)'M';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), WireBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), Flags);
            span[14] = ListMax;
            span[15] = ListMax2;
            span[16] = PartyMask;
            byte helpLen = HelpLength > HelpBytes ? (byte)HelpBytes : HelpLength;
            span[17] = helpLen;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20, 4), CtrlState);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), SwapFrom);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), SwapTo);
            for (int i = 0; i < MaxRows; i++)
            {
                span[32 + i] = Players[i];
                span[40 + i] = MemberFlags[i];
            }
            if (helpLen > 0)
                new ReadOnlySpan<byte>(Help, 0, helpLen).CopyTo(span.Slice(64, helpLen));
            return WireBytes;
        }
    }
}
