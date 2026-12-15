#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Active focus zone within FFX's Triangle › Overdrive page (<c>TkMenuCtrlLimit</c>, lane B162).</summary>
    public enum OverdriveFocus : byte
    {
        Transition = 0,
        Bar = 1,
        OverdrivesList = 2,
        ModesList = 3,
    }

    public struct StatusLocalizedName
    {
        public ushort Menu1Id;
        public byte[] Text;
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle › Status page (<c>"FXST"</c> v1, lane B162).
    /// Matches <c>native/include/ffx_unity_status_overdrive.h</c>.
    /// </summary>
    public sealed class StatusPageState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 104;
        public const int GearEntryBytes = 20;
        public const int MaxSubCommands = 48;
        public const int MaxStatusNames = 48;

        public const ushort FlagOpen = 0x0001;
        public const ushort FlagInputReady = 0x0002;
        public const ushort FlagHasWeapon = 0x0004;
        public const ushort FlagHasArmor = 0x0008;
        public const ushort FlagSlvMaxed = 0x0010;
        public const ushort FlagIsAeon = 0x0020;
        public const ushort FlagInSubPage = 0x0040;

        public uint Update;
        public ushort Flags;
        public byte ChrId = 0xff;
        public sbyte SubPage = -1;
        public uint CtrlState;
        public uint MainMask;
        public uint Hp;
        public uint MaxHp;
        public uint BaseMaxHp;
        public uint Mp;
        public uint MaxMp;
        public uint BaseMaxMp;
        public uint TotalAp;
        public uint ApTowardNext;
        public uint NextSlvTotalAp;
        public uint NextSlvRemaining;
        public byte SlvAvailable;
        public byte SlvSpent;
        public byte LimitMode;
        public byte LimitCharge;
        public byte LimitChargeMax;
        public byte MemberCount;
        public byte ElemStrike;
        public byte ElemAbsorb;
        public byte ElemImmune;
        public byte ElemResist;
        public byte ElemWeak;
        public readonly byte[] EffectiveStats = new byte[8];
        public readonly byte[] BaseStats = new byte[8];
        public readonly short[] StatBoostPct = new short[10];
        public ushort AutoStatusPerm;
        public ushort AutoStatusTemp;
        public ushort AutoStatusExtra;
        public ushort ActiveStatusPerm;
        public ushort ActiveStatusTemp;
        public ushort ActiveStatusExtra;
        public ushort SosStatusPerm;
        public ushort SosStatusTemp;
        public ushort SosStatusExtra;
        public ItemsGearEntry Weapon;
        public ItemsGearEntry Armor;
        public readonly byte[] StatusResist = new byte[25];
        public ushort StatusResistExtra;
        public ushort SkillLearned, SkillTotal;
        public ushort SpecialLearned, SpecialTotal;
        public ushort WhiteLearned, WhiteTotal;
        public ushort BlackLearned, BlackTotal;
        public ushort OverdriveLearned, OverdriveTotal;
        public ushort AutoAbilityCount;
        public int SubCommandCount;
        public readonly ushort[] SubCommands = new ushort[MaxSubCommands];
        public byte[] ModeName = Array.Empty<byte>();
        public byte[] WeaponCaption = Array.Empty<byte>();
        public byte[] ArmorCaption = Array.Empty<byte>();
        public byte[] NoneCaption = Array.Empty<byte>();
        public byte[] SubPageTitle = Array.Empty<byte>();
        public int StatusNameCount;
        public readonly StatusLocalizedName[] StatusNames = new StatusLocalizedName[MaxStatusNames];
        public bool IsFallback;

        public bool Open => (Flags & FlagOpen) != 0;
        public bool InputReady => !IsFallback && (Flags & FlagInputReady) != 0;
        public bool HasWeapon => (Flags & FlagHasWeapon) != 0;
        public bool HasArmor => (Flags & FlagHasArmor) != 0;
        public bool SlvMaxed => (Flags & FlagSlvMaxed) != 0;
        public bool IsAeon => (Flags & FlagIsAeon) != 0;
        public bool InSubPage => (Flags & FlagInSubPage) != 0 && SubPage >= 0;

        /// <summary>
        /// Lane B373: <c>TkMenuCtrlStatus</c> waits on the player here (4 the main page, 6/8/10/12/14 the five ability
        /// pages, 16 the extra page). Every other state opens or closes a page for one update and reads as "not in a
        /// sub-page", so a page drawn from it would flash the main body's size.
        /// </summary>
        public bool Settled => IsFallback || CtrlState is 4 or 6 or 8 or 10 or 12 or 14 or 16;

        public void Clear()
        {
            Update = 0; Flags = 0; ChrId = 0xff; SubPage = -1; CtrlState = 0; MainMask = 0;
            Hp = 0; MaxHp = 0; BaseMaxHp = 0; Mp = 0; MaxMp = 0; BaseMaxMp = 0;
            TotalAp = 0; ApTowardNext = 0; NextSlvTotalAp = 0; NextSlvRemaining = 0;
            SlvAvailable = 0; SlvSpent = 0; LimitMode = 0; LimitCharge = 0; LimitChargeMax = 0; MemberCount = 0;
            ElemStrike = 0; ElemAbsorb = 0; ElemImmune = 0; ElemResist = 0; ElemWeak = 0;
            Array.Clear(EffectiveStats, 0, EffectiveStats.Length);
            Array.Clear(BaseStats, 0, BaseStats.Length);
            Array.Clear(StatBoostPct, 0, StatBoostPct.Length);
            AutoStatusPerm = 0; AutoStatusTemp = 0; AutoStatusExtra = 0;
            ActiveStatusPerm = 0; ActiveStatusTemp = 0; ActiveStatusExtra = 0;
            SosStatusPerm = 0; SosStatusTemp = 0; SosStatusExtra = 0;
            Weapon = default; Armor = default;
            Array.Clear(StatusResist, 0, StatusResist.Length);
            StatusResistExtra = 0;
            SkillLearned = 0; SkillTotal = 0; SpecialLearned = 0; SpecialTotal = 0;
            WhiteLearned = 0; WhiteTotal = 0; BlackLearned = 0; BlackTotal = 0;
            OverdriveLearned = 0; OverdriveTotal = 0; AutoAbilityCount = 0;
            SubCommandCount = 0; Array.Clear(SubCommands, 0, SubCommands.Length);
            ModeName = Array.Empty<byte>();
            WeaponCaption = Array.Empty<byte>();
            ArmorCaption = Array.Empty<byte>();
            NoneCaption = Array.Empty<byte>();
            SubPageTitle = Array.Empty<byte>();
            StatusNameCount = 0;
            IsFallback = false;
        }

        public bool Parse(byte[] data, int length)
        {
            if (data == null || length < HeaderBytes || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, length);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'S' || span[3] != (byte)'T')
                return false;
            ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            ushort hdr = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            if (ver != WireVersion || hdr != HeaderBytes) return false;

            IsFallback = false;
            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(12, 2));
            ChrId = span[14];
            SubPage = (sbyte)span[15];
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16, 4));
            MainMask = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20, 4));
            Hp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(24, 4));
            MaxHp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(28, 4));
            BaseMaxHp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(32, 4));
            Mp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(36, 4));
            MaxMp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(40, 4));
            BaseMaxMp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(44, 4));
            TotalAp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(48, 4));
            ApTowardNext = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(52, 4));
            NextSlvTotalAp = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(56, 4));
            NextSlvRemaining = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(60, 4));
            SlvAvailable = span[64];
            SlvSpent = span[65];
            LimitMode = span[66];
            LimitCharge = span[67];
            LimitChargeMax = span[68];
            MemberCount = span[69];
            ElemStrike = span[70];
            ElemAbsorb = span[71];
            ElemImmune = span[72];
            ElemResist = span[73];
            ElemWeak = span[74];
            int subCount = span[75];
            if (subCount > MaxSubCommands) return false;
            for (int i = 0; i < 8; i++) EffectiveStats[i] = span[76 + i];
            for (int i = 0; i < 8; i++) BaseStats[i] = span[84 + i];
            AutoStatusPerm = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(92, 2));
            AutoStatusTemp = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(94, 2));
            AutoStatusExtra = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(96, 2));
            ActiveStatusPerm = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(98, 2));
            ActiveStatusTemp = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(100, 2));
            ActiveStatusExtra = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(102, 2));

            int pos = HeaderBytes;
            const int fixedBody = 20 + 2 * GearEntryBytes + 25 + 2 + 1 + 28;
            if (pos + fixedBody + subCount * 2 > length) return false;

            for (int i = 0; i < 10; i++)
            {
                StatBoostPct[i] = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(pos, 2));
                pos += 2;
            }
            Weapon = ReadGear(span, ref pos);
            Armor = ReadGear(span, ref pos);
            for (int i = 0; i < 25; i++) StatusResist[i] = span[pos++];
            StatusResistExtra = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            int nameCount = span[pos++];
            if (nameCount > MaxStatusNames) return false;

            SkillLearned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SkillTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SpecialLearned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SpecialTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            WhiteLearned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            WhiteTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            BlackLearned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            BlackTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            OverdriveLearned = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            OverdriveTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            AutoAbilityCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SosStatusPerm = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SosStatusTemp = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;
            SosStatusExtra = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2)); pos += 2;

            SubCommandCount = subCount;
            for (int i = 0; i < subCount; i++)
            {
                SubCommands[i] = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2));
                pos += 2;
            }

            if (!WireBytes.Read(span, ref pos, ref ModeName)) return false;
            if (!WireBytes.Read(span, ref pos, ref WeaponCaption)) return false;
            if (!WireBytes.Read(span, ref pos, ref ArmorCaption)) return false;
            if (!WireBytes.Read(span, ref pos, ref NoneCaption)) return false;
            if (!WireBytes.Read(span, ref pos, ref SubPageTitle)) return false;

            StatusNameCount = nameCount;
            for (int i = 0; i < nameCount; i++)
            {
                if (pos + 2 > length) return false;
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2));
                pos += 2;
                byte[] existing = StatusNames[i].Text ?? Array.Empty<byte>();
                if (!WireBytes.Read(span, ref pos, ref existing)) return false;
                StatusNames[i] = new StatusLocalizedName { Menu1Id = id, Text = existing };
            }
            return true;
        }

        public byte[] Encode()
        {
            int subCount = Math.Clamp(SubCommandCount, 0, MaxSubCommands);
            int nameCount = Math.Clamp(StatusNameCount, 0, MaxStatusNames);
            int strBytes = WireBytes.Len(ModeName) + WireBytes.Len(WeaponCaption) + WireBytes.Len(ArmorCaption)
                + WireBytes.Len(NoneCaption) + WireBytes.Len(SubPageTitle);
            for (int i = 0; i < nameCount; i++) strBytes += 2 + WireBytes.Len(StatusNames[i].Text);

            const int fixedBody = 20 + 2 * GearEntryBytes + 25 + 2 + 1 + 28;
            var buf = new byte[HeaderBytes + fixedBody + subCount * 2 + strBytes];
            var span = new Span<byte>(buf);
            span[0] = (byte)'F'; span[1] = (byte)'X'; span[2] = (byte)'S'; span[3] = (byte)'T';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), HeaderBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), Flags);
            span[14] = ChrId;
            span[15] = (byte)SubPage;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), CtrlState);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20, 4), MainMask);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(24, 4), Hp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(28, 4), MaxHp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(32, 4), BaseMaxHp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(36, 4), Mp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(40, 4), MaxMp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(44, 4), BaseMaxMp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(48, 4), TotalAp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(52, 4), ApTowardNext);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(56, 4), NextSlvTotalAp);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(60, 4), NextSlvRemaining);
            span[64] = SlvAvailable; span[65] = SlvSpent;
            span[66] = LimitMode; span[67] = LimitCharge; span[68] = LimitChargeMax; span[69] = MemberCount;
            span[70] = ElemStrike; span[71] = ElemAbsorb; span[72] = ElemImmune; span[73] = ElemResist; span[74] = ElemWeak;
            span[75] = (byte)subCount;
            for (int i = 0; i < 8; i++) span[76 + i] = EffectiveStats[i];
            for (int i = 0; i < 8; i++) span[84 + i] = BaseStats[i];
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(92, 2), AutoStatusPerm);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(94, 2), AutoStatusTemp);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(96, 2), AutoStatusExtra);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(98, 2), ActiveStatusPerm);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(100, 2), ActiveStatusTemp);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(102, 2), ActiveStatusExtra);

            int pos = HeaderBytes;
            for (int i = 0; i < 10; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(pos, 2), StatBoostPct[i]);
                pos += 2;
            }
            WriteGear(span, ref pos, Weapon);
            WriteGear(span, ref pos, Armor);
            for (int i = 0; i < 25; i++) span[pos++] = StatusResist[i];
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), StatusResistExtra); pos += 2;
            span[pos++] = (byte)nameCount;

            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SkillLearned); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SkillTotal); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SpecialLearned); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SpecialTotal); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), WhiteLearned); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), WhiteTotal); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), BlackLearned); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), BlackTotal); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), OverdriveLearned); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), OverdriveTotal); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), AutoAbilityCount); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SosStatusPerm); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SosStatusTemp); pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SosStatusExtra); pos += 2;

            for (int i = 0; i < subCount; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), SubCommands[i]);
                pos += 2;
            }
            WireBytes.Write(span, ref pos, ModeName);
            WireBytes.Write(span, ref pos, WeaponCaption);
            WireBytes.Write(span, ref pos, ArmorCaption);
            WireBytes.Write(span, ref pos, NoneCaption);
            WireBytes.Write(span, ref pos, SubPageTitle);
            for (int i = 0; i < nameCount; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), StatusNames[i].Menu1Id);
                pos += 2;
                WireBytes.Write(span, ref pos, StatusNames[i].Text);
            }
            return buf;
        }

        /// <summary>Populates read-only fallback state from the coarse snapshot if native FXST is unavailable (never drives).</summary>
        public static void PopulateFallback(Snapshot s, StatusPageState dst)
        {
            dst.Clear();
            dst.IsFallback = true;
            dst.Update = s.Update;
            dst.MainMask = s.Menus.MainMask;
            byte id = s.Menus.CurrentPlayer;
            if (id >= s.Save.Members.Count) return;
            var m = s.Save.Members[id];
            dst.Flags = (ushort)(FlagOpen | (id >= 8 ? FlagIsAeon : 0) | (m.SphereLevels >= 99 ? FlagSlvMaxed : 0));
            dst.ChrId = id;
            dst.Hp = m.Hp; dst.MaxHp = m.MaxHp; dst.BaseMaxHp = m.MaxHp;
            dst.Mp = m.Mp; dst.MaxMp = m.MaxMp; dst.BaseMaxMp = m.MaxMp;
            dst.TotalAp = m.Ap;
            dst.SlvAvailable = m.SphereLevels;
            dst.LimitMode = m.OverdriveMode;
            dst.LimitCharge = m.LimitCharge;
            dst.LimitChargeMax = m.LimitChargeMax;
            if (m.Hp == 0) dst.ActiveStatusPerm = 1;
            for (int i = 0; i < 8 && i < m.Stats.Length; i++)
            {
                dst.EffectiveStats[i] = m.Stats[i];
                dst.BaseStats[i] = m.Stats[i];
            }
        }

        public byte[]? FindStatusNameBytes(ushort menu1Id)
        {
            for (int i = 0; i < StatusNameCount; i++)
                if (StatusNames[i].Menu1Id == menu1Id) return StatusNames[i].Text;
            return null;
        }

        private static ItemsGearEntry ReadGear(ReadOnlySpan<byte> span, ref int pos)
        {
            var g = span.Slice(pos, GearEntryBytes);
            pos += GearEntryBytes;
            return new ItemsGearEntry
            {
                SlotId = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(0, 2)),
                Flags = g[2],
                OwnerChr = g[3],
                GearNameRec = BinaryPrimitives.ReadUInt32LittleEndian(g.Slice(4, 4)),
                EquippedBy = g[8],
                Slots = g[9],
                Power = g[10],
                Crit = g[11],
                Ability0 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(12, 2)),
                Ability1 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(14, 2)),
                Ability2 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(16, 2)),
                Ability3 = BinaryPrimitives.ReadUInt16LittleEndian(g.Slice(18, 2)),
            };
        }

        private static void WriteGear(Span<byte> span, ref int pos, ItemsGearEntry gear)
        {
            var g = span.Slice(pos, GearEntryBytes);
            pos += GearEntryBytes;
            BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(0, 2), gear.SlotId);
            g[2] = gear.Flags;
            g[3] = gear.OwnerChr;
            BinaryPrimitives.WriteUInt32LittleEndian(g.Slice(4, 4), gear.GearNameRec);
            g[8] = gear.EquippedBy;
            g[9] = gear.Slots;
            g[10] = gear.Power;
            g[11] = gear.Crit;
            BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(12, 2), gear.Ability0);
            BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(14, 2), gear.Ability1);
            BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(16, 2), gear.Ability2);
            BinaryPrimitives.WriteUInt16LittleEndian(g.Slice(18, 2), gear.Ability3);
        }
    }

    public struct OverdriveModeRecord
    {
        public const byte FlagLearned = 0x01;
        public const byte FlagSelected = 0x02;
        public const byte FlagLearnable = 0x04;

        public byte ModeId;
        public byte Flags;
        public sbyte GameListIndex;
        public ushort Remaining;
        public ushort Required;
        public byte[] Name;
        public byte[] Help;

        public bool Learned => (Flags & FlagLearned) != 0;
        public bool Selected => (Flags & FlagSelected) != 0;
        public bool Learnable => (Flags & FlagLearnable) != 0;
    }

    public struct OverdriveTechRecord
    {
        public const byte KindGap = 0;
        public const byte KindCommand = 1;
        public const byte KindAeon = 2;

        public ushort Id;
        public byte Kind;
        public byte Learned;

        public bool IsLearned => Learned != 0 && Kind != KindGap;
    }

    /// <summary>
    /// Decoded read-only snapshot of FFX's Triangle › Overdrive page (<c>"FXOL"</c> v1, lane B162).
    /// Matches <c>native/include/ffx_unity_status_overdrive.h</c>.
    /// </summary>
    public sealed class OverdriveMenuState
    {
        public const ushort WireVersion = 1;
        public const int HeaderBytes = 48;
        public const int ModeEntryBytes = 8;
        public const int TechEntryBytes = 4;
        public const int MaxModes = 20;
        public const int MaxTechs = 32;

        public const ushort FlagOpen = 0x0001;
        public const ushort FlagInputReady = 0x0002;
        public const ushort FlagListScrolling = 0x0004;
        public const ushort FlagIsAeon = 0x0008;
        public const ushort FlagIsYunaAeons = 0x0010;

        public uint Update;
        public ushort Flags;
        public OverdriveFocus Focus;
        public byte ChrId = 0xff;
        public uint CtrlState;
        public uint MainMask;
        public sbyte BarCursor = -1;
        public byte SelectedMode;
        public byte LimitCharge;
        public byte LimitChargeMax;
        public uint ObtainedModes;
        public short ListCursor = -1;
        public short ListTop;
        public ushort ListVisibleRows = 7;
        public ushort ListTotal;
        public int ModeCount;
        public byte LearnedModeCount;
        public int TechCount;
        public byte MemberCount;
        public readonly OverdriveModeRecord[] Modes = new OverdriveModeRecord[MaxModes];
        public readonly OverdriveTechRecord[] Techs = new OverdriveTechRecord[MaxTechs];
        public readonly byte[][] BarLabels = { Array.Empty<byte>(), Array.Empty<byte>() };
        public byte[] CategoryName = Array.Empty<byte>();
        public byte[] Help = Array.Empty<byte>();
        public bool IsFallback;

        public bool Open => (Flags & FlagOpen) != 0;
        public bool InputReady => !IsFallback && (Flags & FlagInputReady) != 0;
        public bool ListScrolling => (Flags & FlagListScrolling) != 0;
        public bool IsAeon => (Flags & FlagIsAeon) != 0;
        public bool IsYunaAeons => (Flags & FlagIsYunaAeons) != 0;

        public void Clear()
        {
            Update = 0; Flags = 0; Focus = OverdriveFocus.Transition; ChrId = 0xff;
            CtrlState = 0; MainMask = 0; BarCursor = -1; SelectedMode = 0;
            LimitCharge = 0; LimitChargeMax = 0; ObtainedModes = 0;
            ListCursor = -1; ListTop = 0; ListVisibleRows = 7; ListTotal = 0;
            ModeCount = 0; LearnedModeCount = 0; TechCount = 0; MemberCount = 0;
            Array.Clear(Techs, 0, Techs.Length);
            BarLabels[0] = Array.Empty<byte>(); BarLabels[1] = Array.Empty<byte>();
            CategoryName = Array.Empty<byte>(); Help = Array.Empty<byte>();
            IsFallback = false;
        }

        public bool Parse(byte[] data, int length)
        {
            if (data == null || length < HeaderBytes || length > data.Length) return false;
            var span = new ReadOnlySpan<byte>(data, 0, length);
            if (span[0] != (byte)'F' || span[1] != (byte)'X' || span[2] != (byte)'O' || span[3] != (byte)'L')
                return false;
            ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
            ushort hdr = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
            if (ver != WireVersion || hdr != HeaderBytes) return false;

            IsFallback = false;
            Update = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(12, 2));
            Focus = (OverdriveFocus)span[14];
            ChrId = span[15];
            CtrlState = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16, 4));
            MainMask = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20, 4));
            BarCursor = (sbyte)span[24];
            SelectedMode = span[25];
            LimitCharge = span[26];
            LimitChargeMax = span[27];
            ObtainedModes = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(28, 4));
            ListCursor = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(32, 2));
            ListTop = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(34, 2));
            ListVisibleRows = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(36, 2));
            ListTotal = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(38, 2));
            int modeCount = span[40];
            LearnedModeCount = span[41];
            int techCount = span[42];
            MemberCount = span[43];
            if (modeCount > MaxModes || techCount > MaxTechs) return false;

            int pos = HeaderBytes;
            if (pos + modeCount * ModeEntryBytes + techCount * TechEntryBytes > length) return false;

            ModeCount = modeCount;
            for (int i = 0; i < modeCount; i++)
            {
                var e = span.Slice(pos, ModeEntryBytes);
                pos += ModeEntryBytes;
                Modes[i] = new OverdriveModeRecord
                {
                    ModeId = e[0],
                    Flags = e[1],
                    GameListIndex = (sbyte)e[2],
                    Remaining = BinaryPrimitives.ReadUInt16LittleEndian(e.Slice(4, 2)),
                    Required = BinaryPrimitives.ReadUInt16LittleEndian(e.Slice(6, 2)),
                    Name = Modes[i].Name ?? Array.Empty<byte>(),
                    Help = Modes[i].Help ?? Array.Empty<byte>(),
                };
            }
            TechCount = techCount;
            for (int i = 0; i < techCount; i++)
            {
                var e = span.Slice(pos, TechEntryBytes);
                pos += TechEntryBytes;
                Techs[i] = new OverdriveTechRecord
                {
                    Id = BinaryPrimitives.ReadUInt16LittleEndian(e.Slice(0, 2)),
                    Kind = e[2],
                    Learned = e[3],
                };
            }

            if (!WireBytes.Read(span, ref pos, ref BarLabels[0])) return false;
            if (!WireBytes.Read(span, ref pos, ref BarLabels[1])) return false;
            if (!WireBytes.Read(span, ref pos, ref CategoryName)) return false;
            if (!WireBytes.Read(span, ref pos, ref Help)) return false;
            for (int i = 0; i < modeCount; i++)
            {
                var m = Modes[i];
                if (!WireBytes.Read(span, ref pos, ref m.Name)) return false;
                if (!WireBytes.Read(span, ref pos, ref m.Help)) return false;
                Modes[i] = m;
            }
            return true;
        }

        public byte[] Encode()
        {
            int modeCount = Math.Clamp(ModeCount, 0, MaxModes);
            int techCount = Math.Clamp(TechCount, 0, MaxTechs);
            int strBytes = WireBytes.Len(BarLabels[0]) + WireBytes.Len(BarLabels[1])
                + WireBytes.Len(CategoryName) + WireBytes.Len(Help);
            for (int i = 0; i < modeCount; i++)
                strBytes += WireBytes.Len(Modes[i].Name) + WireBytes.Len(Modes[i].Help);

            var buf = new byte[HeaderBytes + modeCount * ModeEntryBytes + techCount * TechEntryBytes + strBytes];
            var span = new Span<byte>(buf);
            span[0] = (byte)'F'; span[1] = (byte)'X'; span[2] = (byte)'O'; span[3] = (byte)'L';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), HeaderBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), Update);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(12, 2), Flags);
            span[14] = (byte)Focus;
            span[15] = ChrId;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), CtrlState);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20, 4), MainMask);
            span[24] = (byte)BarCursor;
            span[25] = SelectedMode;
            span[26] = LimitCharge;
            span[27] = LimitChargeMax;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(28, 4), ObtainedModes);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(32, 2), ListCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(34, 2), ListTop);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(36, 2), ListVisibleRows);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(38, 2), ListTotal);
            span[40] = (byte)modeCount;
            span[41] = LearnedModeCount;
            span[42] = (byte)techCount;
            span[43] = MemberCount;

            int pos = HeaderBytes;
            for (int i = 0; i < modeCount; i++)
            {
                var e = span.Slice(pos, ModeEntryBytes);
                pos += ModeEntryBytes;
                e[0] = Modes[i].ModeId;
                e[1] = Modes[i].Flags;
                e[2] = (byte)Modes[i].GameListIndex;
                e[3] = 0;
                BinaryPrimitives.WriteUInt16LittleEndian(e.Slice(4, 2), Modes[i].Remaining);
                BinaryPrimitives.WriteUInt16LittleEndian(e.Slice(6, 2), Modes[i].Required);
            }
            for (int i = 0; i < techCount; i++)
            {
                var e = span.Slice(pos, TechEntryBytes);
                pos += TechEntryBytes;
                BinaryPrimitives.WriteUInt16LittleEndian(e.Slice(0, 2), Techs[i].Id);
                e[2] = Techs[i].Kind;
                e[3] = Techs[i].Learned;
            }
            WireBytes.Write(span, ref pos, BarLabels[0]);
            WireBytes.Write(span, ref pos, BarLabels[1]);
            WireBytes.Write(span, ref pos, CategoryName);
            WireBytes.Write(span, ref pos, Help);
            for (int i = 0; i < modeCount; i++)
            {
                WireBytes.Write(span, ref pos, Modes[i].Name);
                WireBytes.Write(span, ref pos, Modes[i].Help);
            }
            return buf;
        }

        public static void PopulateFallback(Snapshot s, OverdriveMenuState dst)
        {
            dst.Clear();
            dst.IsFallback = true;
            dst.Update = s.Update;
            dst.MainMask = s.Menus.MainMask;
            byte id = s.Menus.CurrentPlayer;
            if (id >= s.Save.Members.Count) return;
            var m = s.Save.Members[id];
            dst.Flags = (ushort)(FlagOpen | (id >= 8 ? FlagIsAeon : 0) | (id == 1 ? FlagIsYunaAeons : 0));
            dst.ChrId = id;
            dst.SelectedMode = m.OverdriveMode;
            dst.LimitCharge = m.LimitCharge;
            dst.LimitChargeMax = m.LimitChargeMax;
            dst.ObtainedModes = m.OverdriveModes;
            dst.Focus = OverdriveFocus.Bar;
            dst.BarCursor = 1;
            if (id < 8)
            {
                int learnedIdx = 0;
                for (byte k = 0; k < 17; k++)
                {
                    bool learned = (m.OverdriveModes & (1u << k)) != 0;
                    byte mf = 0;
                    if (learned) mf |= OverdriveModeRecord.FlagLearned;
                    if (m.OverdriveMode == k) mf |= OverdriveModeRecord.FlagSelected;
                    dst.Modes[k] = new OverdriveModeRecord
                    {
                        ModeId = k,
                        Flags = mf,
                        GameListIndex = learned ? (sbyte)learnedIdx++ : (sbyte)-1,
                        Remaining = 0,
                        Required = 0xffff,
                        Name = Array.Empty<byte>(),
                        Help = Array.Empty<byte>(),
                    };
                }
                dst.ModeCount = 17;
                dst.LearnedModeCount = (byte)learnedIdx;
            }
        }
    }

    internal static class WireBytes
    {
        internal static int Len(byte[]? b) => 2 + (b?.Length ?? 0);

        internal static bool Read(ReadOnlySpan<byte> span, ref int pos, ref byte[] target)
        {
            if (pos + 2 > span.Length) return false;
            int len = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(pos, 2));
            pos += 2;
            if (pos + len > span.Length) return false;
            if (len == 0)
            {
                if (target.Length != 0) target = Array.Empty<byte>();
                return true;
            }
            bool same = target != null && target.Length == len;
            if (same)
            {
                for (int i = 0; i < len; i++)
                    if (target![i] != span[pos + i]) { same = false; break; }
            }
            if (!same)
            {
                target = new byte[len];
                span.Slice(pos, len).CopyTo(target);
            }
            pos += len;
            return true;
        }

        internal static void Write(Span<byte> span, ref int pos, byte[]? bytes)
        {
            int len = bytes?.Length ?? 0;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(pos, 2), (ushort)len);
            pos += 2;
            if (len > 0)
            {
                new ReadOnlySpan<byte>(bytes!, 0, len).CopyTo(span.Slice(pos, len));
                pos += len;
            }
        }
    }
}
