#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Text resolver for Status and Overdrive models (pure interface for EditMode tests).</summary>
    public interface IStatusOverdriveText
    {
        string Raw(byte[] bytes);
        string KernelName(int id);
        string KernelHelp(int id);
        string Member(Snapshot? s, int index);
        string GearName(uint gearNameRec);
    }

    public enum ElementAffinity : byte
    {
        Neutral = 0,
        Weak = 1,
        Resist = 2,
        Immune = 3,
        Absorb = 4,
    }

    public struct StatusStatRow
    {
        public int Index;
        public string Name;
        public string ShortName;
        public byte Effective;
        public byte BaseValue;
        public int BonusDelta;
        public short BoostPct;
        public float FillRatio;
        public string BonusText;
        public bool HasBonus;
    }

    public struct StatusElementChip
    {
        public int Index;
        public string Name;
        public string CssClass;
        public ElementAffinity Affinity;
        public bool Strike;
        public string Label;
    }

    public struct StatusBadge
    {
        public ushort Menu1Id;
        public string Name;
        public string Tag;
        public string CssClass;
    }

    public struct StatusGearModel
    {
        public bool Present;
        public string Caption;
        public string Name;
        public byte Slots;
        public byte Power;
        public byte Crit;
        public string[] Abilities;
        public int AbilityCount;
    }

    public struct StatusSubCommandEntry
    {
        public ushort Id;
        public string Name;
        public string Help;
    }

    /// <summary>
    /// Transforms a <see cref="StatusPageState"/> snapshot into grouped stats with bonuses, elemental affinities,
    /// active/auto/SOS statuses, status immunities/wards, weapon & armour cards, AP/S.Lv progress, and learned
    /// abilities counts / active sub-page entries (lane B162).
    /// </summary>
    public sealed class StatusPageModel
    {
        public string MemberName = "";
        public string Title = "Status";
        public byte ChrId = 0xff;
        public bool IsAeon;
        public bool InSubPage;
        public sbyte SubPage = -1;
        public string SubPageTitle = "";

        public uint Hp, MaxHp, BaseMaxHp;
        public uint Mp, MaxMp, BaseMaxMp;
        public short HpBoostPct, MpBoostPct;
        public string HpText = "", MpText = "";
        public string HpBonusText = "", MpBonusText = "";
        public float HpRatio, MpRatio;

        public uint TotalAp, ApTowardNext, NextSlvTotalAp, NextSlvRemaining;
        public byte SlvAvailable, SlvSpent;
        public bool SlvMaxed;
        public string SlvText = "", TotalApText = "", NextApText = "";
        public float NextApRatio;

        public byte LimitCharge, LimitChargeMax;
        public float LimitRatio;
        public bool LimitFull;
        public string ModeName = "";
        public string LimitText = "";

        public readonly StatusStatRow[] Stats = new StatusStatRow[8];
        public readonly List<StatusElementChip> Elements = new(5);
        public readonly List<StatusBadge> CurrentStatuses = new(16);
        public readonly List<StatusBadge> Immunities = new(24);
        public StatusGearModel Weapon;
        public StatusGearModel Armor;

        public string AbilitiesSummary = "";
        public readonly List<StatusSubCommandEntry> SubCommands = new(StatusPageState.MaxSubCommands);
        public string Hint = "";
        public string BackLabel = "Back";
        public string ActionLabel = "";

        /// <summary>
        /// Computes an element's defensive affinity following FFX's precedence (<c>ffx-battle/src/damage.rs</c>):
        /// Weak &gt; Absorb &gt; Immune &gt; Resist (Half) &gt; Neutral.
        /// </summary>
        public static ElementAffinity ResolveElementAffinity(byte weak, byte resist, byte immune, byte absorb, int bit)
        {
            byte mask = (byte)(1 << bit);
            if ((weak & mask) != 0) return ElementAffinity.Weak;
            if ((absorb & mask) != 0) return ElementAffinity.Absorb;
            if ((immune & mask) != 0) return ElementAffinity.Immune;
            if ((resist & mask) != 0) return ElementAffinity.Resist;
            return ElementAffinity.Neutral;
        }

        public void Build(StatusPageState s, Snapshot? snap, IStatusOverdriveText text)
        {
            ChrId = s.ChrId;
            IsAeon = s.IsAeon;
            InSubPage = s.InSubPage;
            SubPage = s.SubPage;
            MemberName = s.ChrId < 18 ? text.Member(snap, s.ChrId) : "";
            Title = string.IsNullOrEmpty(MemberName) ? "Status" : $"Status  /  {MemberName}";

            // HP & MP with equipment boosts
            Hp = s.Hp; MaxHp = s.MaxHp; BaseMaxHp = s.BaseMaxHp;
            Mp = s.Mp; MaxMp = s.MaxMp; BaseMaxMp = s.BaseMaxMp;
            HpBoostPct = s.StatBoostPct[8];
            MpBoostPct = s.StatBoostPct[9];
            HpText = $"{Hp:N0} / {MaxHp:N0}";
            MpText = $"{Mp:N0} / {MaxMp:N0}";
            HpRatio = MaxHp > 0 ? Math.Clamp((float)Hp / MaxHp, 0f, 1f) : 0f;
            MpRatio = MaxMp > 0 ? Math.Clamp((float)Mp / MaxMp, 0f, 1f) : 0f;
            HpBonusText = FormatPoolBonus(MaxHp, BaseMaxHp, HpBoostPct);
            MpBonusText = FormatPoolBonus(MaxMp, BaseMaxMp, MpBoostPct);

            // AP & S.Lv
            TotalAp = s.TotalAp;
            ApTowardNext = s.ApTowardNext;
            NextSlvTotalAp = s.NextSlvTotalAp;
            NextSlvRemaining = s.NextSlvRemaining;
            SlvAvailable = s.SlvAvailable;
            SlvSpent = s.SlvSpent;
            SlvMaxed = s.SlvMaxed;
            SlvText = IsAeon ? "—" : (SlvMaxed ? $"{SlvAvailable} (MAX)" : SlvAvailable.ToString());
            TotalApText = IsAeon ? "—" : $"{TotalAp:N0}";
            NextApText = IsAeon ? "—" : (SlvMaxed ? "MAX" : (NextSlvTotalAp > 0 ? $"{NextSlvRemaining:N0}" : "—"));
            NextApRatio = (!IsAeon && !SlvMaxed && NextSlvTotalAp > 0)
                ? Math.Clamp((float)ApTowardNext / NextSlvTotalAp, 0f, 1f)
                : (SlvMaxed ? 1f : 0f);

            // Overdrive gauge & mode
            LimitCharge = s.LimitCharge;
            LimitChargeMax = s.LimitChargeMax;
            LimitRatio = LimitChargeMax > 0 ? Math.Clamp((float)LimitCharge / LimitChargeMax, 0f, 1f) : 0f;
            LimitFull = LimitChargeMax > 0 && LimitCharge >= LimitChargeMax;
            LimitText = LimitChargeMax > 0 ? $"{LimitCharge}/{LimitChargeMax}" : "—";
            if (IsAeon)
            {
                ModeName = "—";
            }
            else
            {
                string rawMode = text.Raw(s.ModeName);
                ModeName = string.IsNullOrEmpty(rawMode) ? StatusOverdriveTheme.OverdriveModeName(s.LimitMode) : rawMode;
            }

            // 8 stats with level-free base & equipment bonus
            for (int i = 0; i < 8; i++)
            {
                byte eff = s.EffectiveStats[i];
                byte bas = s.BaseStats[i];
                int delta = eff - bas;
                short pct = s.StatBoostPct[i];
                string bonus = "";
                bool hasBonus = delta != 0 || pct != 0;
                if (delta > 0 && pct > 0) bonus = $"+{delta} (+{pct}%)";
                else if (delta > 0) bonus = $"+{delta}";
                else if (delta < 0) bonus = $"{delta}";
                else if (pct > 0) bonus = $"+{pct}%";

                Stats[i] = new StatusStatRow
                {
                    Index = i,
                    Name = StatusOverdriveTheme.StatNames[i],
                    ShortName = StatusOverdriveTheme.StatShortNames[i],
                    Effective = eff,
                    BaseValue = bas,
                    BonusDelta = delta,
                    BoostPct = pct,
                    FillRatio = Math.Clamp(eff / (float)StatusOverdriveTheme.StatMax, 0f, 1f),
                    BonusText = bonus,
                    HasBonus = hasBonus,
                };
            }

            // Elemental affinities (Fire, Ice, Lightning, Water; include Holy when non-neutral or strike)
            Elements.Clear();
            for (int i = 0; i < 5; i++)
            {
                var aff = ResolveElementAffinity(s.ElemWeak, s.ElemResist, s.ElemImmune, s.ElemAbsorb, i);
                bool strike = (s.ElemStrike & (1 << i)) != 0;
                if (i == 4 && aff == ElementAffinity.Neutral && !strike) continue;
                Elements.Add(new StatusElementChip
                {
                    Index = i,
                    Name = StatusOverdriveTheme.ElementNames[i],
                    CssClass = StatusOverdriveTheme.ElementClasses[i],
                    Affinity = aff,
                    Strike = strike,
                    Label = FormatElementLabel(aff, strike),
                });
            }

            // Current statuses (Active, Auto, SOS)
            CurrentStatuses.Clear();
            CollectStatusMask(s, text, s.ActiveStatusPerm, 0x1006, 12, "Active", "so-badge-active", CurrentStatuses);
            CollectStatusMask(s, text, s.ActiveStatusTemp, 0x1012, 13, "Active", "so-badge-active", CurrentStatuses);
            CollectStatusMask(s, text, s.ActiveStatusExtra, 0x1020, 15, "Active", "so-badge-active", CurrentStatuses);
            CollectStatusMask(s, text, s.AutoStatusPerm, 0x1006, 12, "Auto", "so-badge-auto", CurrentStatuses);
            CollectStatusMask(s, text, s.AutoStatusTemp, 0x1012, 13, "Auto", "so-badge-auto", CurrentStatuses);
            CollectStatusMask(s, text, s.AutoStatusExtra, 0x1020, 15, "Auto", "so-badge-auto", CurrentStatuses);
            CollectStatusMask(s, text, s.SosStatusPerm, 0x1006, 12, "SOS", "so-badge-sos", CurrentStatuses);
            CollectStatusMask(s, text, s.SosStatusTemp, 0x1012, 13, "SOS", "so-badge-sos", CurrentStatuses);
            CollectStatusMask(s, text, s.SosStatusExtra, 0x1020, 15, "SOS", "so-badge-sos", CurrentStatuses);

            // Status immunities & wards from armour
            Immunities.Clear();
            for (int i = 0; i < 25; i++)
            {
                byte r = s.StatusResist[i];
                if (r == 0) continue;
                ushort menu1Id = (ushort)(i < 12 ? 0x1006 + i : 0x1012 + (i - 12));
                bool immune = r >= 254;
                Immunities.Add(new StatusBadge
                {
                    Menu1Id = menu1Id,
                    Name = ResolveStatusName(s, text, menu1Id),
                    Tag = immune ? "Immune" : $"{r}%",
                    CssClass = immune ? "so-badge-immune" : "so-badge-ward",
                });
            }
            for (int i = 0; i < 15; i++)
            {
                if ((s.StatusResistExtra & (1 << i)) == 0) continue;
                ushort menu1Id = (ushort)(0x1020 + i);
                Immunities.Add(new StatusBadge
                {
                    Menu1Id = menu1Id,
                    Name = ResolveStatusName(s, text, menu1Id),
                    Tag = "Immune",
                    CssClass = "so-badge-immune",
                });
            }

            // Weapon & Armour
            string wCap = text.Raw(s.WeaponCaption);
            string aCap = text.Raw(s.ArmorCaption);
            string noneCap = text.Raw(s.NoneCaption);
            if (string.IsNullOrEmpty(wCap)) wCap = "Weapon";
            if (string.IsNullOrEmpty(aCap)) aCap = "Armor";
            if (string.IsNullOrEmpty(noneCap)) noneCap = "None";

            Weapon = BuildGear(s.HasWeapon, s.Weapon, wCap, noneCap, text);
            Armor = BuildGear(s.HasArmor, s.Armor, aCap, noneCap, text);

            // Learned abilities summary
            AbilitiesSummary = s.SkillTotal + s.SpecialTotal + s.WhiteTotal + s.BlackTotal > 0
                ? $"Skill {s.SkillLearned}/{s.SkillTotal}  ·  Special {s.SpecialLearned}/{s.SpecialTotal}  ·  White {s.WhiteLearned}/{s.WhiteTotal}  ·  Black {s.BlackLearned}/{s.BlackTotal}  ·  Overdrives {s.OverdriveLearned}/{s.OverdriveTotal}"
                : $"Auto-Abilities {s.AutoAbilityCount}  ·  Overdrives {s.OverdriveLearned}/{s.OverdriveTotal}";

            // Sub-page commands (pages 0..4 opened by Confirm)
            SubCommands.Clear();
            if (InSubPage)
            {
                string rawSub = text.Raw(s.SubPageTitle);
                SubPageTitle = !string.IsNullOrEmpty(rawSub)
                    ? rawSub
                    : (SubPage >= 0 && SubPage < StatusOverdriveTheme.SubPageTitles.Length
                        ? StatusOverdriveTheme.SubPageTitles[SubPage]
                        : $"Page {SubPage + 1}");
                for (int i = 0; i < s.SubCommandCount && i < StatusPageState.MaxSubCommands; i++)
                {
                    ushort id = s.SubCommands[i];
                    if (id == 0) continue;
                    string nm = text.KernelName(id);
                    if (string.IsNullOrEmpty(nm)) nm = $"#{id:X4}";
                    SubCommands.Add(new StatusSubCommandEntry
                    {
                        Id = id,
                        Name = nm,
                        Help = text.KernelHelp(id),
                    });
                }
                ActionLabel = SubPage < 4 ? "Next Page ›" : "Main Status ›";
                BackLabel = "Back to Status";
                Hint = "[Enter] / Confirm: Next ability page   ·   [Esc] / Back: Return to Status";
            }
            else
            {
                SubPageTitle = "";
                ActionLabel = IsAeon ? "" : "Abilities ›";
                BackLabel = "Back";
                Hint = s.MemberCount > 1
                    ? "[L1] / [R1] or click strip: Switch member   ·   [R]: Rename   ·   [Enter]: Learned abilities   ·   [Esc]: Back"
                    : "[R]: Rename   ·   [Enter]: Learned abilities   ·   [Esc]: Back";
            }
        }

        public static ulong ChangeKey(StatusPageState s, Snapshot? snap, bool classic, bool compact)
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, s.Flags);
            Mix(ref h, s.ChrId);
            Mix(ref h, (uint)(s.SubPage + 2));
            Mix(ref h, s.CtrlState);
            Mix(ref h, s.Hp); Mix(ref h, s.MaxHp); Mix(ref h, s.BaseMaxHp);
            Mix(ref h, s.Mp); Mix(ref h, s.MaxMp); Mix(ref h, s.BaseMaxMp);
            Mix(ref h, s.TotalAp); Mix(ref h, s.ApTowardNext); Mix(ref h, s.NextSlvTotalAp); Mix(ref h, s.NextSlvRemaining);
            Mix(ref h, s.SlvAvailable); Mix(ref h, s.SlvSpent);
            Mix(ref h, s.LimitMode); Mix(ref h, s.LimitCharge); Mix(ref h, s.LimitChargeMax);
            Mix(ref h, s.MemberCount);
            Mix(ref h, s.ElemStrike); Mix(ref h, s.ElemAbsorb); Mix(ref h, s.ElemImmune);
            Mix(ref h, s.ElemResist); Mix(ref h, s.ElemWeak);
            for (int i = 0; i < 8; i++) { Mix(ref h, s.EffectiveStats[i]); Mix(ref h, s.BaseStats[i]); }
            for (int i = 0; i < 10; i++) Mix(ref h, (ushort)s.StatBoostPct[i]);
            Mix(ref h, s.AutoStatusPerm); Mix(ref h, s.AutoStatusTemp); Mix(ref h, s.AutoStatusExtra);
            Mix(ref h, s.ActiveStatusPerm); Mix(ref h, s.ActiveStatusTemp); Mix(ref h, s.ActiveStatusExtra);
            Mix(ref h, s.SosStatusPerm); Mix(ref h, s.SosStatusTemp); Mix(ref h, s.SosStatusExtra);
            Mix(ref h, s.Weapon.GearNameRec); Mix(ref h, s.Weapon.Ability0); Mix(ref h, s.Weapon.Ability1);
            Mix(ref h, s.Weapon.Ability2); Mix(ref h, s.Weapon.Ability3);
            Mix(ref h, s.Armor.GearNameRec); Mix(ref h, s.Armor.Ability0); Mix(ref h, s.Armor.Ability1);
            Mix(ref h, s.Armor.Ability2); Mix(ref h, s.Armor.Ability3);
            for (int i = 0; i < 25; i++) Mix(ref h, s.StatusResist[i]);
            Mix(ref h, s.StatusResistExtra);
            Mix(ref h, s.SkillLearned); Mix(ref h, s.SpecialLearned); Mix(ref h, s.WhiteLearned);
            Mix(ref h, s.BlackLearned); Mix(ref h, s.OverdriveLearned); Mix(ref h, (uint)s.SubCommandCount);
            for (int i = 0; i < s.SubCommandCount; i++) Mix(ref h, s.SubCommands[i]);
            Mix(ref h, (uint)s.StatusNameCount);
            Mix(ref h, (uint)(s.ModeName?.Length ?? 0));
            Mix(ref h, classic ? 1u : 0u);
            Mix(ref h, compact ? 1u : 0u);
            Mix(ref h, snap != null ? (uint)snap.World.Language : 0u);
            MixMemberName(ref h, snap, s.ChrId);
            return h;
        }

        internal static void MixMemberName(ref ulong h, Snapshot? snap, byte chrId)
        {
            if (snap == null || chrId >= snap.Save.Members.Count) { Mix(ref h, 0u); return; }
            var bytes = snap.Save.Members[chrId].Name;
            if (bytes == null) { Mix(ref h, 0u); return; }
            Mix(ref h, (uint)bytes.Length);
            for (int i = 0; i < bytes.Length; i++) Mix(ref h, bytes[i]);
        }

        private static StatusGearModel BuildGear(bool present, ItemsGearEntry g, string caption, string noneCap, IStatusOverdriveText text)
        {
            var ab = new string[4];
            int count = 0;
            if (!present || !g.Occupied)
            {
                return new StatusGearModel
                {
                    Present = false,
                    Caption = caption,
                    Name = noneCap,
                    Abilities = ab,
                };
            }
            string name = text.GearName(g.GearNameRec);
            if (string.IsNullOrEmpty(name)) name = g.IsArmor ? "Armor" : "Weapon";
            ushort[] raw = { g.Ability0, g.Ability1, g.Ability2, g.Ability3 };
            for (int i = 0; i < 4; i++)
            {
                if (raw[i] == 0 || raw[i] == 0xff) continue;
                string an = text.KernelName(raw[i]);
                ab[count++] = string.IsNullOrEmpty(an) ? $"#{raw[i]:X4}" : an;
            }
            byte slots = Math.Max(g.Slots, (byte)count);
            return new StatusGearModel
            {
                Present = true,
                Caption = caption,
                Name = name,
                Slots = slots > 4 ? (byte)4 : slots,
                Power = g.Power,
                Crit = g.Crit,
                Abilities = ab,
                AbilityCount = count,
            };
        }

        private static string FormatPoolBonus(uint eff, uint bas, short pct)
        {
            long delta = (long)eff - bas;
            if (delta > 0 && pct > 0) return $"+{delta:N0} (+{pct}%)";
            if (delta > 0) return $"+{delta:N0}";
            if (pct > 0) return $"+{pct}%";
            return "";
        }

        private static string FormatElementLabel(ElementAffinity aff, bool strike)
        {
            string def = aff switch
            {
                ElementAffinity.Weak => "Weak",
                ElementAffinity.Resist => "Half",
                ElementAffinity.Immune => "Immune",
                ElementAffinity.Absorb => "Absorb",
                _ => "—",
            };
            if (strike) return aff == ElementAffinity.Neutral ? "Strike" : $"Strike · {def}";
            return def;
        }

        private static void CollectStatusMask(
            StatusPageState s, IStatusOverdriveText text, ushort mask, ushort baseId, int count,
            string tag, string css, List<StatusBadge> dst)
        {
            if (mask == 0) return;
            for (int i = 0; i < count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                ushort id = (ushort)(baseId + i);
                dst.Add(new StatusBadge
                {
                    Menu1Id = id,
                    Name = ResolveStatusName(s, text, id),
                    Tag = tag,
                    CssClass = css,
                });
            }
        }

        private static string ResolveStatusName(StatusPageState s, IStatusOverdriveText text, ushort menu1Id)
        {
            var raw = s.FindStatusNameBytes(menu1Id);
            if (raw != null && raw.Length > 0)
            {
                string decoded = text.Raw(raw);
                if (!string.IsNullOrEmpty(decoded)) return decoded;
            }
            return StatusOverdriveTheme.StatusName(menu1Id);
        }

        private static void Mix(ref ulong h, uint v) { h ^= v; h *= 1099511628211UL; }
    }

    public struct OverdriveModeItem
    {
        public byte ModeId;
        public string Name;
        public string Help;
        public bool Learned;
        public bool Selected;
        public bool Focused;
        public bool Learnable;
        public sbyte GameListIndex;
        public ushort Done;
        public ushort Required;
        public ushort Remaining;
        public float ProgressRatio;
        public string ProgressText;
    }

    public struct OverdriveTechItem
    {
        public int FlatIndex;
        public ushort Id;
        public string Name;
        public string Help;
        public bool Learned;
        public bool IsAeon;
        public bool Focused;
    }

    /// <summary>
    /// Transforms an <see cref="OverdriveMenuState"/> snapshot into tabs, Overdrive gauge header, full Overdrive mode
    /// list (learned, selected, progress toward learning), Overdrive techniques / Yuna's Aeons list, and localized help.
    /// </summary>
    public sealed class OverdrivePageModel
    {
        public string MemberName = "";
        public string Title = "Overdrive";
        public string CategoryName = "";
        public byte ChrId = 0xff;
        public bool IsAeon;
        public bool IsYunaAeons;
        public OverdriveFocus Focus;

        public byte LimitCharge, LimitChargeMax;
        public float LimitRatio;
        public bool LimitFull;
        public string LimitText = "";
        public string SelectedModeName = "";
        public string ModeCountBadge = "";

        public readonly string[] TabLabels = { "Overdrives", "Overdrive Modes" };
        public int ActiveTab;
        public bool BarFocused;
        public bool ModesFocused;
        public bool TechsFocused;

        public readonly List<OverdriveModeItem> Modes = new(OverdriveMenuState.MaxModes);
        public readonly List<OverdriveTechItem> Techs = new(OverdriveMenuState.MaxTechs);

        public string HelpLine = "";
        public string Hint = "";
        public string BackLabel = "Back";

        public void Build(OverdriveMenuState s, Snapshot? snap, IStatusOverdriveText text, int inspectedModeId = -1, int hoveredTechIndex = -1)
        {
            ChrId = s.ChrId;
            IsAeon = s.IsAeon;
            IsYunaAeons = s.IsYunaAeons;
            Focus = s.Focus;
            MemberName = s.ChrId < 18 ? text.Member(snap, s.ChrId) : "";
            Title = string.IsNullOrEmpty(MemberName) ? "Overdrive" : $"Overdrive  /  {MemberName}";

            string cat = text.Raw(s.CategoryName);
            CategoryName = string.IsNullOrEmpty(cat) ? StatusOverdriveTheme.OverdriveCategory(s.ChrId) : cat;

            LimitCharge = s.LimitCharge;
            LimitChargeMax = s.LimitChargeMax;
            LimitRatio = LimitChargeMax > 0 ? Math.Clamp((float)LimitCharge / LimitChargeMax, 0f, 1f) : 0f;
            LimitFull = LimitChargeMax > 0 && LimitCharge >= LimitChargeMax;
            LimitText = LimitChargeMax > 0 ? $"{LimitCharge} / {LimitChargeMax}" : "—";

            string t0 = text.Raw(s.BarLabels[0]);
            string t1 = text.Raw(s.BarLabels[1]);
            TabLabels[0] = string.IsNullOrEmpty(t0) ? "Overdrives" : t0;
            TabLabels[1] = string.IsNullOrEmpty(t1) ? "Overdrive Modes" : t1;

            BarFocused = s.Focus == OverdriveFocus.Bar;
            TechsFocused = s.Focus == OverdriveFocus.OverdrivesList;
            ModesFocused = s.Focus == OverdriveFocus.ModesList;
            ActiveTab = ModesFocused ? 1 : (TechsFocused ? 0 : (s.BarCursor == 1 ? 1 : 0));

            SelectedModeName = IsAeon ? "—" : StatusOverdriveTheme.OverdriveModeName(s.SelectedMode);
            Modes.Clear();
            string focusedModeHelp = "";
            string inspectedModeHelp = "";
            int totalModes = Math.Min(s.ModeCount, OverdriveMenuState.MaxModes);
            for (int i = 0; i < totalModes; i++)
            {
                var r = s.Modes[i];
                string nm = text.Raw(r.Name);
                if (string.IsNullOrEmpty(nm)) nm = StatusOverdriveTheme.OverdriveModeName(r.ModeId);
                string hp = text.Raw(r.Help);

                if (r.Selected) SelectedModeName = nm;

                bool focused = ModesFocused && r.Learned && r.GameListIndex >= 0 && r.GameListIndex == s.ListCursor;
                ushort req = r.Required;
                ushort rem = r.Remaining;
                ushort done = 0;
                float ratio = 0f;
                string progText;
                if (r.Learned)
                {
                    ratio = 1f;
                    done = req != 0xffff ? req : (ushort)0;
                    progText = r.Selected ? "Equipped" : "Learned";
                }
                else if (r.Learnable && req > 0 && req != 0xffff)
                {
                    done = rem <= req ? (ushort)(req - rem) : (ushort)0;
                    ratio = Math.Clamp((float)done / req, 0f, 1f);
                    progText = $"{done}/{req}";
                }
                else
                {
                    progText = "Locked";
                }

                if (focused && !string.IsNullOrEmpty(hp)) focusedModeHelp = hp;
                if (r.ModeId == inspectedModeId && !string.IsNullOrEmpty(hp))
                    inspectedModeHelp = r.Learned ? hp : $"{nm} ({progText}): {hp}";

                Modes.Add(new OverdriveModeItem
                {
                    ModeId = r.ModeId,
                    Name = nm,
                    Help = hp,
                    Learned = r.Learned,
                    Selected = r.Selected,
                    Focused = focused,
                    Learnable = r.Learnable,
                    GameListIndex = r.GameListIndex,
                    Done = done,
                    Required = req,
                    Remaining = rem,
                    ProgressRatio = ratio,
                    ProgressText = progText,
                });
            }
            ModeCountBadge = IsAeon ? "Aeon" : $"{s.LearnedModeCount} / {Math.Max(totalModes, 17)} Modes";

            Techs.Clear();
            string focusedTechHelp = "";
            string hoveredTechHelp = "";
            int totalTechs = Math.Min(s.TechCount, OverdriveMenuState.MaxTechs);
            for (int i = 0; i < totalTechs; i++)
            {
                var t = s.Techs[i];
                bool focused = TechsFocused && i == s.ListCursor;
                string nm;
                string hp = "";
                if (!t.IsLearned)
                {
                    nm = "—";
                }
                else if (t.Kind == OverdriveTechRecord.KindAeon)
                {
                    nm = text.Member(snap, t.Id);
                }
                else
                {
                    nm = text.KernelName(t.Id);
                    if (string.IsNullOrEmpty(nm)) nm = $"#{t.Id:X4}";
                    hp = text.KernelHelp(t.Id);
                }
                if (focused && !string.IsNullOrEmpty(hp)) focusedTechHelp = hp;
                if (i == hoveredTechIndex && t.IsLearned && !string.IsNullOrEmpty(hp)) hoveredTechHelp = hp;
                Techs.Add(new OverdriveTechItem
                {
                    FlatIndex = i,
                    Id = t.Id,
                    Name = nm,
                    Help = hp,
                    Learned = t.IsLearned,
                    IsAeon = t.Kind == OverdriveTechRecord.KindAeon,
                    Focused = focused,
                });
            }

            string gameHelp = text.Raw(s.Help);
            HelpLine = !string.IsNullOrEmpty(inspectedModeHelp) ? inspectedModeHelp
                : (!string.IsNullOrEmpty(hoveredTechHelp) ? hoveredTechHelp
                : (!string.IsNullOrEmpty(focusedModeHelp) ? focusedModeHelp
                : (!string.IsNullOrEmpty(focusedTechHelp) ? focusedTechHelp
                : gameHelp)));

            BackLabel = Focus is OverdriveFocus.ModesList or OverdriveFocus.OverdrivesList ? "Back to Tabs" : "Back";
            Hint = Focus switch
            {
                OverdriveFocus.ModesList => "Click a learned mode or press [Enter] to equip   ·   [L1] / [R1]: Member   ·   [Esc]: Tabs",
                OverdriveFocus.OverdrivesList => "[Arrows]: Browse Overdrives   ·   [L1] / [R1]: Member   ·   [Esc]: Tabs",
                _ => "Click Overdrive Modes or any learned mode to equip   ·   [L1] / [R1]: Member   ·   [Esc]: Close",
            };
        }

        public static ulong ChangeKey(OverdriveMenuState s, Snapshot? snap, bool classic, bool compact, int inspectedModeId, int hoveredTechIndex = -1)
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, s.Flags);
            Mix(ref h, (uint)s.Focus);
            Mix(ref h, s.ChrId);
            Mix(ref h, s.CtrlState);
            Mix(ref h, (uint)(s.BarCursor + 2));
            Mix(ref h, s.SelectedMode);
            Mix(ref h, s.LimitCharge);
            Mix(ref h, s.LimitChargeMax);
            Mix(ref h, s.ObtainedModes);
            Mix(ref h, (uint)(s.ListCursor + 2));
            Mix(ref h, (uint)(s.ListTop + 2));
            Mix(ref h, s.ListTotal);
            Mix(ref h, (uint)s.ModeCount);
            Mix(ref h, s.LearnedModeCount);
            Mix(ref h, (uint)s.TechCount);
            for (int i = 0; i < s.ModeCount && i < OverdriveMenuState.MaxModes; i++)
            {
                Mix(ref h, s.Modes[i].ModeId);
                Mix(ref h, s.Modes[i].Flags);
                Mix(ref h, s.Modes[i].Remaining);
                Mix(ref h, s.Modes[i].Required);
            }
            for (int i = 0; i < s.TechCount && i < OverdriveMenuState.MaxTechs; i++)
            {
                Mix(ref h, s.Techs[i].Id);
                Mix(ref h, s.Techs[i].Learned);
            }
            Mix(ref h, (uint)(s.Help?.Length ?? 0));
            if (s.Help != null && s.Help.Length > 0)
            {
                Mix(ref h, s.Help[0]);
                Mix(ref h, s.Help[s.Help.Length - 1]);
            }
            Mix(ref h, classic ? 1u : 0u);
            Mix(ref h, compact ? 1u : 0u);
            Mix(ref h, snap != null ? (uint)snap.World.Language : 0u);
            Mix(ref h, (uint)(inspectedModeId + 2));
            Mix(ref h, (uint)(hoveredTechIndex + 2));
            StatusPageModel.MixMemberName(ref h, snap, s.ChrId);
            return h;
        }

        private static void Mix(ref ulong h, uint v) { h ^= v; h *= 1099511628211UL; }
    }
}
