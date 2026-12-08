#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>One weapon, armour, or unequip row decoded from <c>"FXEQ"</c> v1 (lane B153).</summary>
    public struct EquipmentGear
    {
        public const int WireBytes = 40;
        public const int MaxAbilities = 4;
        public const int StatCount = 8;

        public const byte FlagValid = 0x01;
        public const byte FlagIsArmor = 0x02;
        public const byte FlagEquippedByCurrent = 0x04;
        public const byte FlagEquippedByOther = 0x08;
        public const byte FlagUnequip = 0x10;
        public const byte FlagCelestial = 0x20;

        public ushort SlotId;
        public byte EntryFlags;
        public byte EquipFlags;
        public uint GearNameRec;
        public byte OwnerChr;
        public byte EquippedBy;
        public byte Formula;
        public byte Power;
        public byte Crit;
        public byte Slots;
        public ushort Ability0, Ability1, Ability2, Ability3;
        public int PreviewMaxHp;
        public int PreviewMaxMp;
        public byte PreviewStat0, PreviewStat1, PreviewStat2, PreviewStat3;
        public byte PreviewStat4, PreviewStat5, PreviewStat6, PreviewStat7;

        public bool Valid => (EntryFlags & FlagValid) != 0;
        public bool IsArmor => (EntryFlags & FlagIsArmor) != 0;
        public bool EquippedByCurrent => (EntryFlags & FlagEquippedByCurrent) != 0;
        public bool EquippedByOther => (EntryFlags & FlagEquippedByOther) != 0;
        public bool IsUnequip => (EntryFlags & FlagUnequip) != 0;
        public bool IsCelestial => (EntryFlags & FlagCelestial) != 0;

        public ushort Ability(int i) => i switch
        {
            0 => Ability0,
            1 => Ability1,
            2 => Ability2,
            3 => Ability3,
            _ => 0xff,
        };

        public byte PreviewStat(int i) => i switch
        {
            0 => PreviewStat0,
            1 => PreviewStat1,
            2 => PreviewStat2,
            3 => PreviewStat3,
            4 => PreviewStat4,
            5 => PreviewStat5,
            6 => PreviewStat6,
            7 => PreviewStat7,
            _ => 0,
        };

        public void SetPreviewStats(byte s0, byte s1, byte s2, byte s3, byte s4, byte s5, byte s6, byte s7)
        {
            PreviewStat0 = s0; PreviewStat1 = s1; PreviewStat2 = s2; PreviewStat3 = s3;
            PreviewStat4 = s4; PreviewStat5 = s5; PreviewStat6 = s6; PreviewStat7 = s7;
        }

        public static bool IsEmptyAbility(ushort id) => id == 0 || id == 0xff || id == 0xffff;

        public int FilledAbilities()
        {
            int n = 0;
            for (int i = 0; i < MaxAbilities; i++)
                if (!IsEmptyAbility(Ability(i))) n++;
            return n;
        }

        public int EffectiveSlots()
        {
            int last = 0;
            for (int i = 0; i < MaxAbilities; i++)
                if (!IsEmptyAbility(Ability(i))) last = i + 1;
            int s = Math.Max((int)Slots, last);
            return s > MaxAbilities ? MaxAbilities : s;
        }

        /// <summary>Copies this piece into a lane B80 <see cref="GearPiece"/> for <see cref="GearCompareModel"/>.</summary>
        public void CopyToBattlePiece(GearPiece dst)
        {
            dst.Id = SlotId;
            dst.Kind = IsArmor ? GearPiece.Armor : GearPiece.Weapon;
            dst.Formula = Formula;
            dst.Power = Power;
            dst.Crit = Crit;
            dst.Slots = EffectiveSlots();
            dst.Name = GearNameRec != 0 ? (long)GearNameRec : -1L;
            dst.Abilities[0] = Ability0;
            dst.Abilities[1] = Ability1;
            dst.Abilities[2] = Ability2;
            dst.Abilities[3] = Ability3;
        }

        public static EquipmentGear Read(ReadOnlySpan<byte> s) => new EquipmentGear
        {
            SlotId = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(0, 2)),
            EntryFlags = s[2],
            EquipFlags = s[3],
            GearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(4, 4)),
            OwnerChr = s[8],
            EquippedBy = s[9],
            Formula = s[10],
            Power = s[11],
            Crit = s[12],
            Slots = s[13],
            Ability0 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(14, 2)),
            Ability1 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(16, 2)),
            Ability2 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(18, 2)),
            Ability3 = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(20, 2)),
            PreviewMaxHp = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(24, 4)),
            PreviewMaxMp = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(28, 4)),
            PreviewStat0 = s[32],
            PreviewStat1 = s[33],
            PreviewStat2 = s[34],
            PreviewStat3 = s[35],
            PreviewStat4 = s[36],
            PreviewStat5 = s[37],
            PreviewStat6 = s[38],
            PreviewStat7 = s[39],
        };

        public void Write(Span<byte> d)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(0, 2), SlotId);
            d[2] = EntryFlags;
            d[3] = EquipFlags;
            BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(4, 4), GearNameRec);
            d[8] = OwnerChr;
            d[9] = EquippedBy;
            d[10] = Formula;
            d[11] = Power;
            d[12] = Crit;
            d[13] = Slots;
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(14, 2), Ability0);
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(16, 2), Ability1);
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(18, 2), Ability2);
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(20, 2), Ability3);
            BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(22, 2), 0);
            BinaryPrimitives.WriteInt32LittleEndian(d.Slice(24, 4), PreviewMaxHp);
            BinaryPrimitives.WriteInt32LittleEndian(d.Slice(28, 4), PreviewMaxMp);
            d[32] = PreviewStat0;
            d[33] = PreviewStat1;
            d[34] = PreviewStat2;
            d[35] = PreviewStat3;
            d[36] = PreviewStat4;
            d[37] = PreviewStat5;
            d[38] = PreviewStat6;
            d[39] = PreviewStat7;
        }
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle-menu Equipment page (<c>"FXEQ"</c> v1, lane B153).
    /// Separate from UI drawing so EditMode tests and a future Lua UI mod can read the same state model directly.
    /// </summary>
    public sealed class EquipmentState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 72;
        public const int MaxPlayers = 8;
        public const int MaxEntries = 201;
        public const int StatCount = 8;

        public const ushort FlagOpen = 0x01;
        public const ushort FlagListOpen = 0x02;
        public const ushort FlagInputReady = 0x04;
        public const ushort FlagListScrolling = 0x08;
        public const ushort FlagDialogOpen = 0x10;
        public const ushort FlagDialogYesNo = 0x20;
        public const ushort FlagCanSwitchMember = 0x40;

        public ushort Flags;
        public uint Update;
        public uint CtrlState;
        public byte CurrentPlayer = 0xff;
        public byte PlayerPos;
        public byte PlayerCount;
        public byte AltMode; // 0 Weapon, 1 Armour
        public short ListCursor = -1;
        public short ListFirst;
        public ushort ListVisible = 5;
        public ushort ListCount;
        public ushort DialogCursor = 1;
        public ushort EquipUsed;
        public ushort EquipMax = 200;
        public ushort WeaponCount;
        public ushort ArmourCount;
        public readonly byte[] Players = new byte[MaxPlayers];
        public int Hp, MaxHp, Mp, MaxMp;
        public readonly byte[] Stats = new byte[StatCount];
        public EquipmentGear WornWeapon;
        public EquipmentGear WornArmour;
        public byte[] Help = Array.Empty<byte>();
        public byte[] DialogText = Array.Empty<byte>();
        public byte[] DialogYes = Array.Empty<byte>();
        public byte[] DialogNo = Array.Empty<byte>();
        public readonly List<EquipmentGear> Entries = new List<EquipmentGear>(32);

        public bool Open => (Flags & FlagOpen) != 0;
        public bool ListOpen => (Flags & FlagListOpen) != 0;
        public bool InputReady => (Flags & FlagInputReady) != 0;
        public bool ListScrolling => (Flags & FlagListScrolling) != 0;
        public bool DialogOpen => (Flags & FlagDialogOpen) != 0;
        public bool DialogIsYesNo => (Flags & FlagDialogYesNo) != 0;
        public bool CanSwitchMember => (Flags & FlagCanSwitchMember) != 0;

        public EquipmentState()
        {
            Clear();
        }

        public void Clear()
        {
            Flags = 0;
            Update = 0;
            CtrlState = 0;
            CurrentPlayer = 0xff;
            PlayerPos = 0;
            PlayerCount = 0;
            AltMode = 0;
            ListCursor = -1;
            ListFirst = 0;
            ListVisible = 5;
            ListCount = 0;
            DialogCursor = 1;
            EquipUsed = 0;
            EquipMax = 200;
            WeaponCount = 0;
            ArmourCount = 0;
            for (int i = 0; i < MaxPlayers; i++) Players[i] = 0xff;
            Hp = MaxHp = Mp = MaxMp = 0;
            Array.Clear(Stats, 0, StatCount);
            WornWeapon = default;
            WornArmour = default;
            Help = Array.Empty<byte>();
            DialogText = Array.Empty<byte>();
            DialogYes = Array.Empty<byte>();
            DialogNo = Array.Empty<byte>();
            Entries.Clear();
        }

        public void CopyFrom(EquipmentState src)
        {
            Flags = src.Flags;
            Update = src.Update;
            CtrlState = src.CtrlState;
            CurrentPlayer = src.CurrentPlayer;
            PlayerPos = src.PlayerPos;
            PlayerCount = src.PlayerCount;
            AltMode = src.AltMode;
            ListCursor = src.ListCursor;
            ListFirst = src.ListFirst;
            ListVisible = src.ListVisible;
            ListCount = src.ListCount;
            DialogCursor = src.DialogCursor;
            EquipUsed = src.EquipUsed;
            EquipMax = src.EquipMax;
            WeaponCount = src.WeaponCount;
            ArmourCount = src.ArmourCount;
            Array.Copy(src.Players, Players, MaxPlayers);
            Hp = src.Hp;
            MaxHp = src.MaxHp;
            Mp = src.Mp;
            MaxMp = src.MaxMp;
            Array.Copy(src.Stats, Stats, StatCount);
            WornWeapon = src.WornWeapon;
            WornArmour = src.WornArmour;
            Help = src.Help;
            DialogText = src.DialogText;
            DialogYes = src.DialogYes;
            DialogNo = src.DialogNo;
            Entries.Clear();
            Entries.AddRange(src.Entries);
        }

        public bool Parse(byte[] data, int length)
        {
            int minBytes = HeaderBytes + 2 * EquipmentGear.WireBytes + 8;
            if (data == null || length < minBytes || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, length);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'E' || span[3] != (byte)'Q')
                return false;
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            if (version != WireVersion) return false;

            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(12, 4));
            CurrentPlayer = span[16];
            PlayerPos = span[17];
            PlayerCount = Math.Min(span[18], (byte)MaxPlayers);
            AltMode = span[19] != 0 ? (byte)1 : (byte)0;
            ListCursor = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(20, 2));
            ListFirst = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(22, 2));
            ListVisible = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(24, 2));
            ListCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(26, 2));
            DialogCursor = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(28, 2));
            EquipUsed = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(30, 2));
            EquipMax = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(32, 2));
            WeaponCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(34, 2));
            ArmourCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(36, 2));
            int entryCount = Math.Min((int)BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(38, 2)), MaxEntries);
            for (int i = 0; i < MaxPlayers; i++) Players[i] = span[40 + i];
            Hp = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(48, 4));
            MaxHp = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(52, 4));
            Mp = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(56, 4));
            MaxMp = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(60, 4));
            for (int i = 0; i < StatCount; i++) Stats[i] = span[64 + i];

            int off = HeaderBytes;
            WornWeapon = EquipmentGear.Read(span.Slice(off, EquipmentGear.WireBytes));
            off += EquipmentGear.WireBytes;
            WornArmour = EquipmentGear.Read(span.Slice(off, EquipmentGear.WireBytes));
            off += EquipmentGear.WireBytes;

            if (!ReadBytes(span, ref off, ref Help)
                || !ReadBytes(span, ref off, ref DialogText)
                || !ReadBytes(span, ref off, ref DialogYes)
                || !ReadBytes(span, ref off, ref DialogNo))
            {
                Clear();
                return false;
            }

            if (off + (long)entryCount * EquipmentGear.WireBytes > length)
            {
                Clear();
                return false;
            }
            Entries.Clear();
            for (int i = 0; i < entryCount; i++)
            {
                Entries.Add(EquipmentGear.Read(span.Slice(off, EquipmentGear.WireBytes)));
                off += EquipmentGear.WireBytes;
            }
            return true;
        }

        /// <summary>Encodes this state into <c>"FXEQ"</c> v1 bytes (used by EditMode tests).</summary>
        public byte[] Encode()
        {
            int entryCount = Math.Min(Entries.Count, MaxEntries);
            int total = HeaderBytes + 2 * EquipmentGear.WireBytes
                + 2 + Help.Length + 2 + DialogText.Length + 2 + DialogYes.Length + 2 + DialogNo.Length
                + entryCount * EquipmentGear.WireBytes;
            var buf = new byte[total];
            var span = buf.AsSpan();
            span[0] = (byte)'F'; span[1] = (byte)'X'; span[2] = (byte)'E'; span[3] = (byte)'Q';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), Update);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12, 4), CtrlState);
            span[16] = CurrentPlayer;
            span[17] = PlayerPos;
            span[18] = PlayerCount;
            span[19] = AltMode;
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(20, 2), ListCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(22, 2), ListFirst);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(24, 2), ListVisible);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(26, 2), ListCount);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(28, 2), DialogCursor);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(30, 2), EquipUsed);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(32, 2), EquipMax);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34, 2), WeaponCount);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(36, 2), ArmourCount);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(38, 2), (ushort)entryCount);
            for (int i = 0; i < MaxPlayers; i++) span[40 + i] = Players[i];
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(48, 4), Hp);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(52, 4), MaxHp);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(56, 4), Mp);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(60, 4), MaxMp);
            for (int i = 0; i < StatCount; i++) span[64 + i] = Stats[i];

            int off = HeaderBytes;
            WornWeapon.Write(span.Slice(off, EquipmentGear.WireBytes));
            off += EquipmentGear.WireBytes;
            WornArmour.Write(span.Slice(off, EquipmentGear.WireBytes));
            off += EquipmentGear.WireBytes;

            WriteBytes(span, ref off, Help);
            WriteBytes(span, ref off, DialogText);
            WriteBytes(span, ref off, DialogYes);
            WriteBytes(span, ref off, DialogNo);

            for (int i = 0; i < entryCount; i++)
            {
                Entries[i].Write(span.Slice(off, EquipmentGear.WireBytes));
                off += EquipmentGear.WireBytes;
            }
            return buf;
        }

        private static bool ReadBytes(ReadOnlySpan<byte> span, ref int off, ref byte[] target)
        {
            if (off + 2 > span.Length) return false;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(off, 2));
            off += 2;
            if (off + n > span.Length) return false;
            if (n == 0)
            {
                if (target.Length != 0) target = Array.Empty<byte>();
                return true;
            }
            if (target.Length == n && span.Slice(off, n).SequenceEqual(target))
            {
                off += n;
                return true;
            }
            target = span.Slice(off, n).ToArray();
            off += n;
            return true;
        }

        private static void WriteBytes(Span<byte> span, ref int off, byte[] src)
        {
            int n = src != null ? Math.Min(src.Length, ushort.MaxValue) : 0;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off, 2), (ushort)n);
            off += 2;
            if (n > 0)
            {
                src.AsSpan(0, n).CopyTo(span.Slice(off, n));
                off += n;
            }
        }
    }
}
