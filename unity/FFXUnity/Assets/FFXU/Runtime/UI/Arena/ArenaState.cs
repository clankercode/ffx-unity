#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>One visible record on the active <c>sa_menu</c> / Monster Arena page (<c>"FXAR"</c> v1).</summary>
    public sealed class ArenaItem
    {
        public const byte FlagIsTarget = 0x01;
        public const byte FlagFocusable = 0x02;
        public const byte FlagHasFrame = 0x04;
        public const byte FlagHasDigit = 0x08;
        public const byte FlagDigitGold = 0x10;
        public const byte FlagFromDialog = 0x20;
        public const byte FlagDimmed = 0x40;
        public const byte FlagCanExit = 0x80;

        public const byte KindText = 0;
        public const byte KindValue = 3;
        public const byte KindPicture = 6;

        public const short NavNone = -1;
        public const short NavOtherPage = -2;

        public ushort RecIndex;
        public byte Kind;
        public byte Flags;
        public short X, Y, BaseX, BaseY;
        public byte DigitMode;
        public short CaptureIndex = -1;
        public int DigitValue;
        public short MonsterId = -1;
        /// <summary>0=U, 1=D, 2=L, 3=R, 4=Confirm(0x20), 5=Sq, 6=Tr, 7=Cancel(0x40).</summary>
        public readonly short[] Nav = new short[8];
        public byte[] Text = Array.Empty<byte>();

        public bool IsTarget => (Flags & FlagIsTarget) != 0;
        public bool Focusable => (Flags & FlagFocusable) != 0;
        public bool HasFrame => (Flags & FlagHasFrame) != 0;
        public bool HasDigit => (Flags & FlagHasDigit) != 0;
        public bool DigitGold => (Flags & FlagDigitGold) != 0;
        public bool FromDialog => (Flags & FlagFromDialog) != 0;
        public bool Dimmed => (Flags & FlagDimmed) != 0;
        public bool CanExit => (Flags & FlagCanExit) != 0;
        public bool IsPicture => Kind == KindPicture;
        public int PictureId => Kind == KindPicture ? DigitValue : -1;
        public int PictureWidth => Kind == KindPicture ? BaseX : 0;
        public int PictureHeight => Kind == KindPicture ? BaseY : 0;
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's <c>sa_menu</c> / Monster Arena screen (<c>MainMask</c> bit 11, slot
    /// <c>0xb</c>, <c>"FXAR"</c> v1, lane B289). Matches <c>native/include/ffx_unity_arena.h</c>.
    /// </summary>
    public sealed class ArenaState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 48;
        public const int ItemPrefixBytes = 40;
        public const int MenuBit = 11;
        public const uint MenuMask = 1u << MenuBit;

        public const uint SbinHelp = 5;
        public const uint SbinMonsterArena = 8;
        public const uint SbinSphereMonitor = 11;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagReady = 0x02;
        public const ushort FlagBusy = 0x04;
        public const ushort FlagDialogOpen = 0x08;
        public const ushort FlagArenaUnlocked = 0x10;
        public const ushort FlagIsMonsterArena = 0x20;
        public const ushort FlagTargetCanBack = 0x40;
        public const ushort FlagTargetCanExit = 0x80;
        public const ushort FlagTargetHasPrev = 0x100;
        public const ushort FlagTargetHasNext = 0x200;

        public ushort Flags;
        public uint Update;
        public uint Sbin;
        public uint Gil;
        public uint Page;
        public uint PageCount;
        public short TargetRec = -1;
        public uint CtrlState;
        public uint Mode;
        public byte UnlockQuest;
        public byte EventBits;
        public readonly List<ArenaItem> Items = new List<ArenaItem>(64);

        public bool Open => (Flags & FlagOpen) != 0;
        public bool Ready => (Flags & FlagReady) != 0;
        public bool Busy => (Flags & FlagBusy) != 0;
        public bool DialogOpen => (Flags & FlagDialogOpen) != 0;
        public bool ArenaUnlocked => (Flags & FlagArenaUnlocked) != 0;
        public bool IsMonsterArena => (Flags & FlagIsMonsterArena) != 0;
        public bool IsSphereMonitor => Sbin == SbinSphereMonitor;
        public bool IsHelp => Sbin == SbinHelp;
        public bool TargetCanBack => (Flags & FlagTargetCanBack) != 0;
        public bool TargetCanExit => (Flags & FlagTargetCanExit) != 0;
        public bool TargetHasPrev => (Flags & FlagTargetHasPrev) != 0;
        public bool TargetHasNext => (Flags & FlagTargetHasNext) != 0;

        public void Clear()
        {
            Flags = 0;
            Update = 0;
            Sbin = 0;
            Gil = 0;
            Page = 0;
            PageCount = 0;
            TargetRec = -1;
            CtrlState = 0;
            Mode = 0;
            UnlockQuest = 0;
            EventBits = 0;
            Items.Clear();
        }

        public bool Decode(ReadOnlySpan<byte> data)
        {
            if (data.Length < HeaderBytes) return false;
            if (data[0] != (byte)'F' || data[1] != (byte)'X' || data[2] != (byte)'A' || data[3] != (byte)'R') return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2)) != WireVersion) return false;

            Flags = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
            Update = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8, 4));
            Sbin = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12, 4));
            Gil = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16, 4));
            Page = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(20, 4));
            PageCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(24, 4));
            TargetRec = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(28, 2));
            int itemCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(30, 2));
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(32, 4));
            Mode = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(36, 4));
            UnlockQuest = data[40];
            EventBits = data[41];

            Items.Clear();
            int off = HeaderBytes;
            for (int i = 0; i < itemCount; i++)
            {
                if (off + ItemPrefixBytes > data.Length) { Items.Clear(); return false; }
                int tlen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(off + 38, 2));
                if (off + ItemPrefixBytes + tlen > data.Length) { Items.Clear(); return false; }

                var item = new ArenaItem
                {
                    RecIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(off, 2)),
                    Kind = data[off + 2],
                    Flags = data[off + 3],
                    X = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 4, 2)),
                    Y = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 6, 2)),
                    BaseX = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 8, 2)),
                    BaseY = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 10, 2)),
                    DigitMode = data[off + 12],
                    CaptureIndex = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 14, 2)),
                    DigitValue = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(off + 16, 4)),
                    MonsterId = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 20, 2)),
                };
                for (int d = 0; d < 8; d++)
                    item.Nav[d] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(off + 22 + d * 2, 2));

                if (tlen > 0)
                {
                    item.Text = new byte[tlen];
                    data.Slice(off + ItemPrefixBytes, tlen).CopyTo(item.Text);
                }
                Items.Add(item);
                off += ItemPrefixBytes + tlen;
            }
            return true;
        }

        public ArenaItem? FindByRec(int recIndex)
        {
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].RecIndex == recIndex) return Items[i];
            return null;
        }

        /// <summary>Stable FNV-1a hash of the UI-relevant state (excluding <see cref="Update"/>).</summary>
        public ulong ChangeKey()
        {
            ulong h = 14695981039346656037ul;
            void Mix(ulong v) { h ^= v; h *= 1099511628211ul; }
            Mix(Flags); Mix(Sbin); Mix(Gil); Mix(Page); Mix(PageCount);
            Mix((ushort)TargetRec); Mix(CtrlState); Mix(Mode); Mix(UnlockQuest); Mix(EventBits);
            Mix((ulong)Items.Count);
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                Mix(it.RecIndex); Mix(it.Kind); Mix(it.Flags);
                Mix((ushort)it.X); Mix((ushort)it.Y);
                Mix(it.DigitMode); Mix((uint)it.DigitValue);
                Mix((ushort)it.CaptureIndex); Mix((ushort)it.MonsterId);
                for (int d = 0; d < 8; d++) Mix((ushort)it.Nav[d]);
                Mix((ulong)it.Text.Length);
                for (int b = 0; b < it.Text.Length; b++) Mix(it.Text[b]);
            }
            return h;
        }
    }
}
