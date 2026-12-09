#nullable enable
using System;
using System.Buffers.Binary;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>What the game is asking for (lane B150).</summary>
    public enum PickerMode : byte
    {
        None = 0,
        /// <summary>The main menu's member select (<c>TkMenuCtrlMain</c> states 6/7).</summary>
        Select = 1,
        /// <summary>The Items/Abilities target window (<c>0x0186a39c</c>).</summary>
        Target = 2,
        /// <summary>A member page (Abilities, Equipment, Status, Overdrive): L1/R1 switch the member.</summary>
        Page = 3,
    }

    /// <summary>
    /// The decoded <c>"FXPP"</c> v2 record (<c>native/include/ffx_unity_party_picker.h</c>, lane B150): read in place,
    /// no allocation. Also decodes v1 (64 bytes) with zeroed weapon/armour models.
    /// </summary>
    public sealed class PartyPickerState
    {
        public const ushort WireVersionV1 = 1;
        public const int WireBytesV1 = 64;
        public const ushort WireVersion = 2;
        public const int WireBytes = 96;
        public const int MaxRows = 8;
        public const byte FlagInputReady = 0x01;
        public const byte FlagSingle = 0x02;
        public const byte FlagAeons = 0x04;
        /// <summary><c>ply_save + 0x2c</c> bit 0: in the party (can be chosen).</summary>
        public const byte PlyFlagJoin = 0x01;

        public uint Update;
        public PickerMode Mode;
        public byte Flags;
        public byte Rows;
        public byte Selectable;
        public byte PartyMask;
        public int Cursor = -1;
        public ushort Option;
        public uint CtrlState;
        public ushort TargetMask;
        public readonly byte[] Players = new byte[MaxRows];
        public readonly byte[] MemberFlags = new byte[MaxRows];
        public readonly ushort[] Models = new ushort[MaxRows];
        /// <summary>Equipped weapon 3D model ids (<c>0x4000 | n</c>, 0 none).</summary>
        public readonly ushort[] WeaponModels = new ushort[MaxRows];
        /// <summary>Equipped armour 3D model ids (<c>0x4000 | n</c>, 0 none).</summary>
        public readonly ushort[] ArmourModels = new ushort[MaxRows];

        public PartyPickerState() { Clear(); }

        public bool Open => Mode != PickerMode.None;
        public bool InputReady => (Flags & FlagInputReady) != 0;
        public bool Single => (Flags & FlagSingle) != 0;
        public bool Aeons => (Flags & FlagAeons) != 0;

        public void Clear()
        {
            Update = 0; Mode = PickerMode.None; Flags = 0; Rows = 0; Selectable = 0; PartyMask = 0; Cursor = -1;
            Option = 0; CtrlState = 0; TargetMask = 0;
            for (int i = 0; i < MaxRows; i++)
            {
                Players[i] = 0xff; MemberFlags[i] = 0; Models[i] = 0;
                WeaponModels[i] = 0; ArmourModels[i] = 0;
            }
        }

        /// <summary>Decodes <paramref name="b"/> (its first <paramref name="length"/> bytes); false (and cleared) if it is not a v1/v2 record.</summary>
        public bool Decode(byte[] b, int length)
        {
            if (b == null || length < WireBytesV1 || b.Length < WireBytesV1 || b[0] != 'F' || b[1] != 'X' || b[2] != 'P' || b[3] != 'P'
                || b[12] > (byte)PickerMode.Page)
            {
                Clear();
                return false;
            }
            ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(4));
            ushort bytes = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(6));
            bool isV2 = ver == WireVersion && bytes == WireBytes && length >= WireBytes && b.Length >= WireBytes;
            bool isV1 = ver == WireVersionV1 && bytes == WireBytesV1;
            if (!isV1 && !isV2)
            {
                Clear();
                return false;
            }
            Update = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
            Mode = (PickerMode)b[12];
            Flags = b[13];
            Rows = Math.Min(b[14], (byte)MaxRows);
            Selectable = Math.Min(b[15], Rows);
            PartyMask = Math.Min(b[16], (byte)3);
            Cursor = (sbyte)b[17];
            if (Cursor < 0 || Cursor >= Rows) Cursor = -1;
            Option = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(18));
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20));
            TargetMask = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(24));
            for (int i = 0; i < MaxRows; i++)
            {
                bool used = i < Rows;
                Players[i] = used ? b[28 + i] : (byte)0xff;
                MemberFlags[i] = used ? b[36 + i] : (byte)0;
                Models[i] = used ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(44 + 2 * i)) : (ushort)0;
                WeaponModels[i] = used && isV2 ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(64 + 2 * i)) : (ushort)0;
                ArmourModels[i] = used && isV2 ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(80 + 2 * i)) : (ushort)0;
            }
            return true;
        }

        /// <summary>Whether row <paramref name="row"/> can be chosen, as the game decides (it refuses the others).</summary>
        public bool CanChoose(int row)
        {
            if ((uint)row >= Rows) return false;
            return Mode switch
            {
                PickerMode.Select => row < Selectable,
                PickerMode.Target => Single && (TargetMask & (1 << (row & 31))) != 0,
                PickerMode.Page => row < Selectable,
                _ => false,
            };
        }

        private static readonly System.Collections.Generic.Dictionary<ushort, string> ModelNameCache = new(16);

        /// <summary>A model id as its file name (<c>0x0001</c> → <c>c001</c>; kind in the top four bits). Cached (zero alloc after first lookup).</summary>
        public static string ModelName(ushort id)
        {
            if (id == 0) return "";
            if (ModelNameCache.TryGetValue(id, out var cached)) return cached;
            int kind = id >> 12;
            char k = kind switch { 0 => 'c', 1 => 'm', 2 => 'n', 3 => 's', 4 => 'w', 5 => 'f', 6 => 'k', _ => '?' };
            if (k == '?') return "";
            string name = $"{k}{id & 0xfff:000}";
            if (ModelNameCache.Count >= 64) ModelNameCache.Clear();
            ModelNameCache[id] = name;
            return name;
        }
    }
}
