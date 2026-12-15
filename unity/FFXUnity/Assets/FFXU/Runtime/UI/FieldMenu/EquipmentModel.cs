#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Decodes game IDs and raw strings into display text (decouples <see cref="EquipmentModel"/> from Unity/UiText).</summary>
    public interface IEquipmentTextResolver
    {
        string Kernel(int id);
        string GearName(long record);
        string Member(int index);
        string Raw(byte[] bytes);
    }

    public enum EquipmentBadgeKind : byte
    {
        None = 0,
        Equipped = 1,
        OtherMember = 2,
        Celestial = 3,
        Unequip = 4,
    }

    public enum EquipmentSlotCellKind : byte
    {
        NoSlot = 0,
        EmptySlot = 1,
        Ability = 2,
    }

    public readonly struct EquipmentStatRow
    {
        public readonly string Label;
        public readonly int Current;
        public readonly int Preview;
        public readonly int Delta;
        public readonly int Sign; // -1, 0, +1

        public EquipmentStatRow(string label, int current, int preview)
        {
            Label = label;
            Current = current;
            Preview = preview;
            Delta = preview - current;
            Sign = Delta > 0 ? 1 : Delta < 0 ? -1 : 0;
        }
    }

    public readonly struct EquipmentMemberItem
    {
        public readonly int Pos;
        public readonly byte ChrId;
        public readonly string Name;
        public readonly bool Current;

        public EquipmentMemberItem(int pos, byte chrId, string name, bool current)
        {
            Pos = pos;
            ChrId = chrId;
            Name = name;
            Current = current;
        }
    }

    public sealed class EquipmentSlotSummary
    {
        public int SlotIndex; // 0 Weapon, 1 Armour
        public string KindLabel = "";
        public bool HasGear;
        public string GearName = "";
        public int Slots;
        public int ChoiceCount;
        public bool Focused;
        public bool Open;
        public bool IsCelestial;
        public int Power;
        public int Crit;
        public string FormulaText = "";
        public readonly EquipmentSlotCellKind[] CellKinds = new EquipmentSlotCellKind[EquipmentGear.MaxAbilities];
        public readonly string[] CellTexts = new string[EquipmentGear.MaxAbilities];
    }

    public readonly struct EquipmentListRow
    {
        public readonly int GameIndex;
        public readonly string Name;
        public readonly string SlotDots;
        public readonly string Badge;
        public readonly EquipmentBadgeKind BadgeKind;
        public readonly bool IsCursor;
        public readonly bool IsHovered;
        public readonly bool IsEquippedByCurrent;
        public readonly bool IsEquippedByOther;
        public readonly bool IsUnequip;
        public readonly bool IsCelestial;
        public readonly EquipmentMark Mark;

        public EquipmentListRow(
            int gameIndex,
            string name,
            string slotDots,
            string badge,
            EquipmentBadgeKind badgeKind,
            bool isCursor,
            bool isHovered,
            bool isEquippedByCurrent,
            bool isEquippedByOther,
            bool isUnequip,
            bool isCelestial,
            EquipmentMark mark = EquipmentMark.None)
        {
            GameIndex = gameIndex;
            Name = name;
            SlotDots = slotDots;
            Badge = badge;
            BadgeKind = badgeKind;
            IsCursor = isCursor;
            IsHovered = isHovered;
            IsEquippedByCurrent = isEquippedByCurrent;
            IsEquippedByOther = isEquippedByOther;
            IsUnequip = isUnequip;
            IsCelestial = isCelestial;
            Mark = mark;
        }
    }

    /// <summary>
    /// Pure presentation model for Triangle › Equipment (lane B153): member strip, Weapon/Armour slots, scrollable gear
    /// list, lane B80's <see cref="GearCompareModel"/> comparison, exact stat preview deltas, hover preview override,
    /// and HP/MP drop confirmation dialog.
    /// </summary>
    public sealed class EquipmentModel
    {
        public const int MaxVisibleRows = 7;
        public const int StatRowCount = 10;

        private static readonly string[] StatLabels =
        {
            "Max HP", "Max MP", "Strength", "Defence", "Magic", "Magic Def.", "Agility", "Luck", "Evasion", "Accuracy",
        };

        public bool Visible;
        public byte CurrentPlayer = 0xff;
        public int PlayerPos;
        public bool CanSwitchMember;
        public string MemberName = "";
        public string InventoryText = "";
        public string HpText = "";
        public string MpText = "";
        public int AltMode; // 0 Weapon, 1 Armour
        public bool ListOpen;
        public int ListCursor = -1;
        public int InspectIndex = -1;
        public bool InspectIsHover;
        public int WindowBase;
        public int FitRows = MaxVisibleRows;
        public ListWindow ListWindow;
        public int TotalEntries;
        public int AboveCount;
        public int BelowCount;
        public string ListHeading = "";
        public string EmptyListText = "";
        public string HelpText = "";
        public string HintText = "";

        public readonly List<EquipmentMemberItem> Members = new List<EquipmentMemberItem>(EquipmentState.MaxPlayers);
        public readonly EquipmentSlotSummary WeaponSlot = new EquipmentSlotSummary { SlotIndex = 0, KindLabel = "Weapon" };
        public readonly EquipmentSlotSummary ArmourSlot = new EquipmentSlotSummary { SlotIndex = 1, KindLabel = "Armour" };
        public readonly List<EquipmentListRow> VisibleRows = new List<EquipmentListRow>(MaxVisibleRows);
        public readonly EquipmentStatRow[] StatRows = new EquipmentStatRow[StatRowCount];

        // Lane B80 comparison model (reused directly for abilities, slots, weapon power/crit/formula).
        private readonly GearCompare _rawCompare = new GearCompare();
        public readonly GearCompareModel Compare = new GearCompareModel();
        public bool CompareVisible;
        public string CompareWornName = "";
        public string CompareSelectedName = "";
        public string CompareOwnerBadge = "";
        public bool CompareIsUnequip;
        public readonly string[] CompareWornRows = new string[GearCompareModel.Rows];
        public readonly string[] CompareSelectedRows = new string[GearCompareModel.Rows];
        public string CompareStatsText = "";
        public string CompareFormulaText = "";

        // HP/MP drop confirmation modal (TkMenuCtrlEquip states 21/22).
        public bool DialogOpen;
        public bool DialogIsYesNo;
        public int DialogCursor = 1;
        public string DialogPrompt = "";
        public string DialogYesLabel = "Yes";
        public string DialogNoLabel = "No";

        /// <summary>
        /// Computes a stable change key so <see cref="EquipmentPage"/> skips DOM updates when nothing relevant changed.
        /// </summary>
        public static ulong ChangeKey(EquipmentState s, int hoveredIndex, int scrollOffset, bool classic)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
                Mix(s.Flags);
                Mix(s.CtrlState);
                Mix(s.CurrentPlayer);
                Mix(s.PlayerPos);
                Mix(s.PlayerCount);
                Mix(s.AltMode);
                Mix((ulong)(ushort)s.ListCursor);
                Mix((ulong)(ushort)s.ListFirst);
                Mix(s.ListCount);
                Mix(s.DialogCursor);
                Mix(s.EquipUsed);
                Mix(s.WeaponCount);
                Mix(s.ArmourCount);
                Mix((ulong)(uint)s.Hp);
                Mix((ulong)(uint)s.MaxHp);
                Mix((ulong)(uint)s.Mp);
                Mix((ulong)(uint)s.MaxMp);
                for (int i = 0; i < EquipmentState.StatCount; i++) Mix(s.Stats[i]);
                for (int i = 0; i < s.PlayerCount && i < EquipmentState.MaxPlayers; i++) Mix(s.Players[i]);
                MixGear(s.WornWeapon, ref h);
                MixGear(s.WornArmour, ref h);
                Mix((ulong)s.Entries.Count);
                for (int i = 0; i < s.Entries.Count; i++) MixGear(s.Entries[i], ref h);
                MixBytes(s.Help, ref h);
                MixBytes(s.DialogText, ref h);
                Mix((ulong)(uint)hoveredIndex);
                Mix((ulong)(uint)scrollOffset);
                Mix(classic ? 1UL : 0UL);
                Mix((ulong)Text.ButtonGlyphs.Version);
                Mix((ulong)EquipmentMarksStore.Current.Version);
                Mix((ulong)FfxuKeys.Version);
                return h;
            }
        }

        private static void MixGear(in EquipmentGear g, ref ulong h)
        {
            unchecked
            {
                h ^= g.SlotId; h *= 1099511628211UL;
                h ^= g.EntryFlags; h *= 1099511628211UL;
                h ^= g.GearNameRec; h *= 1099511628211UL;
                h ^= g.EquippedBy; h *= 1099511628211UL;
                h ^= ((ulong)g.Ability0) | ((ulong)g.Ability1 << 16) | ((ulong)g.Ability2 << 32) | ((ulong)g.Ability3 << 48);
                h *= 1099511628211UL;
                h ^= (ulong)(uint)g.PreviewMaxHp; h *= 1099511628211UL;
                h ^= (ulong)(uint)g.PreviewMaxMp; h *= 1099511628211UL;
            }
        }

        private static void MixBytes(byte[]? bytes, ref ulong h)
        {
            if (bytes == null) return;
            unchecked
            {
                h ^= (ulong)bytes.Length; h *= 1099511628211UL;
                for (int i = 0; i < bytes.Length; i++) { h ^= bytes[i]; h *= 1099511628211UL; }
            }
        }

        /// <summary>Builds all display data from <paramref name="state"/>, optional hover index, and scroll offset.</summary>
        public void Build(EquipmentState state, IEquipmentTextResolver text, int hoveredIndex = -1, int scrollOffset = -1,
            EquipmentMarksStore? marks = null)
        {
            Visible = state != null && state.Open && state.CurrentPlayer < 8;
            if (!Visible)
            {
                VisibleRows.Clear();
                Members.Clear();
                CompareVisible = false;
                DialogOpen = false;
                return;
            }

            CurrentPlayer = state!.CurrentPlayer;
            PlayerPos = state.PlayerPos;
            CanSwitchMember = state.CanSwitchMember || (state.PlayerCount > 1 && !state.DialogOpen);
            MemberName = text.Member(CurrentPlayer);
            InventoryText = $"Gear  {state.EquipUsed} / {state.EquipMax}";
            HpText = $"HP  {state.Hp} / {state.MaxHp}";
            MpText = $"MP  {state.Mp} / {state.MaxMp}";
            AltMode = state.AltMode;
            ListOpen = state.ListOpen;
            ListCursor = ListOpen ? state.ListCursor : -1;

            // Member strip (exact L1/R1 order).
            Members.Clear();
            int pCount = Math.Min((int)state.PlayerCount, EquipmentState.MaxPlayers);
            for (int i = 0; i < pCount; i++)
            {
                byte chr = state.Players[i];
                if (chr == 0xff) continue;
                Members.Add(new EquipmentMemberItem(i, chr, text.Member(chr), i == state.PlayerPos));
            }

            // Weapon & Armour slot cards.
            FillSlot(WeaponSlot, state.WornWeapon, state.WeaponCount, AltMode == 0, ListOpen && AltMode == 0, text);
            FillSlot(ArmourSlot, state.WornArmour, state.ArmourCount, AltMode == 1, ListOpen && AltMode == 1, text);

            // Gear list & scroll windowing.
            TotalEntries = state.Entries.Count;
            ListHeading = AltMode == 0 ? "Weapons" : "Armour";
            EmptyListText = AltMode == 0 ? "No weapons available" : "No armour available";

            int validHover = ListOpen && hoveredIndex >= 0 && hoveredIndex < TotalEntries ? hoveredIndex : -1;
            int validCursor = ListOpen && ListCursor >= 0 && ListCursor < TotalEntries ? ListCursor : -1;
            InspectIndex = validHover >= 0 ? validHover : validCursor;
            InspectIsHover = validHover >= 0 && validHover != validCursor;

            int visRows = Math.Clamp(FitRows, 1, MaxVisibleRows);
            int prefFirst = scrollOffset >= 0 ? scrollOffset : (validCursor >= 0 ? Math.Max(0, (int)state.ListFirst) : 0);
            ListWindow = ListWindow.Compute(TotalEntries, 1, visRows, prefFirst, validCursor,
                pinCursor: scrollOffset < 0 && validCursor >= 0);
            int baseRow = ListWindow.FirstLine;
            WindowBase = baseRow;
            AboveCount = ListWindow.AboveLines;
            int visibleCount = ListWindow.ItemCount;
            BelowCount = Math.Max(0, TotalEntries - (baseRow + visibleCount));

            var markStore = marks ?? EquipmentMarksStore.Current;
            VisibleRows.Clear();
            for (int i = 0; i < visibleCount; i++)
            {
                int idx = baseRow + i;
                var g = state.Entries[idx];
                string name = FormatGearName(in g, text);
                string dots = g.IsUnequip ? "" : FormatSlotDots(in g);
                FormatBadge(in g, text, out string badge, out EquipmentBadgeKind badgeKind);
                var rowMark = g.IsUnequip ? EquipmentMark.None : markStore.GetMark(GearIdentity.FromEquipment(in g));
                VisibleRows.Add(new EquipmentListRow(
                    idx, name, dots, badge, badgeKind,
                    isCursor: ListOpen && idx == validCursor,
                    isHovered: ListOpen && idx == validHover,
                    isEquippedByCurrent: g.EquippedByCurrent,
                    isEquippedByOther: g.EquippedByOther,
                    isUnequip: g.IsUnequip,
                    isCelestial: g.IsCelestial,
                    mark: rowMark));
            }

            // Lane B80 Comparison Pane + Stat Preview Deltas.
            BuildCompareAndStats(state, text);

            // Help line & hints.
            HelpText = state.Help.Length > 0 ? text.Raw(state.Help).Trim() : "";
            if (HelpText.Length == 0)
                HelpText = ListOpen
                    ? (AltMode == 0 ? "Choose a weapon to equip." : "Choose armour to equip, or unequip.")
                    : "Choose Weapon or Armour to change equipment.";

            string markKey = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.EquipMark));
            HintText = state.DialogOpen
                ? "↑/↓ Select  ·  Enter Confirm  ·  Esc Cancel"
                : ListOpen
                    ? $"↑/↓ Browse  ·  {markKey} Mark (Sale/Fav)  ·  Hover Compare  ·  Click/Enter Equip  ·  Esc Back"
                    : state.PlayerCount > 1
                        ? "↑/↓ Slot  ·  Click/Enter Open  ·  " + Text.ButtonGlyphs.Label(Text.GameButton.L1) + "/"
                            + Text.ButtonGlyphs.Label(Text.GameButton.R1) + " Member  ·  Esc Back"
                        : "↑/↓ Slot  ·  Click/Enter Open  ·  Esc Back";

            // HP/MP drop confirmation modal.
            DialogOpen = state.DialogOpen;
            DialogIsYesNo = state.DialogIsYesNo;
            DialogCursor = state.DialogCursor;
            if (DialogOpen)
            {
                DialogPrompt = state.DialogText.Length > 0 ? text.Raw(state.DialogText).Trim() : "Change equipment?";
                DialogYesLabel = state.DialogYes.Length > 0 ? text.Raw(state.DialogYes).Trim() : "Yes";
                DialogNoLabel = state.DialogNo.Length > 0 ? text.Raw(state.DialogNo).Trim() : "No";
            }
            else
            {
                DialogPrompt = "";
                DialogYesLabel = "Yes";
                DialogNoLabel = "No";
            }
        }

        private void BuildCompareAndStats(EquipmentState state, IEquipmentTextResolver text)
        {
            var worn = AltMode == 0 ? state.WornWeapon : state.WornArmour;
            bool haveInspect = ListOpen && InspectIndex >= 0 && InspectIndex < state.Entries.Count;
            EquipmentGear inspected = haveInspect ? state.Entries[InspectIndex] : default;

            // Stat preview rows: compare inspected piece's preview stats against current member stats.
            int pHp = haveInspect ? inspected.PreviewMaxHp : state.MaxHp;
            int pMp = haveInspect ? inspected.PreviewMaxMp : state.MaxMp;
            StatRows[0] = new EquipmentStatRow(StatLabels[0], state.MaxHp, pHp);
            StatRows[1] = new EquipmentStatRow(StatLabels[1], state.MaxMp, pMp);
            for (int k = 0; k < EquipmentState.StatCount; k++)
            {
                int cur = state.Stats[k];
                int prev = haveInspect ? inspected.PreviewStat(k) : cur;
                StatRows[2 + k] = new EquipmentStatRow(StatLabels[2 + k], cur, prev);
            }

            // Build lane B80 GearCompare and feed GearCompareModel directly.
            CompareVisible = haveInspect;
            CompareOwnerBadge = "";
            CompareIsUnequip = haveInspect && inspected.IsUnequip;
            if (!haveInspect)
            {
                _rawCompare.Clear();
                Compare.From(_rawCompare);
                CompareWornName = "";
                CompareSelectedName = "";
                CompareStatsText = "";
                CompareFormulaText = "";
                for (int i = 0; i < GearCompareModel.Rows; i++)
                {
                    CompareWornRows[i] = "";
                    CompareSelectedRows[i] = "";
                }
                return;
            }

            _rawCompare.Open = true;
            _rawCompare.Kind = AltMode == 0 ? GearPiece.Weapon : GearPiece.Armor;
            if (worn.Valid)
            {
                _rawCompare.HasWorn = true;
                worn.CopyToBattlePiece(_rawCompare.Worn);
            }
            else if (!inspected.IsUnequip)
            {
                // Empty worn slot vs a real piece: feed an empty worn piece so B80 marks every new ability Added (+).
                _rawCompare.HasWorn = true;
                _rawCompare.Worn.Id = 0xffff;
                _rawCompare.Worn.Kind = _rawCompare.Kind;
                _rawCompare.Worn.Formula = 0;
                _rawCompare.Worn.Power = 0;
                _rawCompare.Worn.Crit = 0;
                _rawCompare.Worn.Slots = 0;
                _rawCompare.Worn.Name = -1;
                for (int i = 0; i < 4; i++) _rawCompare.Worn.Abilities[i] = GearPiece.EmptyAbility;
            }
            else
            {
                _rawCompare.HasWorn = false;
            }

            bool onWorn = worn.Valid && !inspected.IsUnequip
                && (inspected.EquippedByCurrent || inspected.SlotId == worn.SlotId);
            if (!worn.Valid && inspected.IsUnequip) onWorn = true;
            _rawCompare.OnWorn = onWorn;
            _rawCompare.HasSelected = true;
            if (inspected.IsUnequip)
            {
                _rawCompare.Selected.Id = 0xffff;
                _rawCompare.Selected.Kind = GearPiece.Armor;
                _rawCompare.Selected.Formula = 0;
                _rawCompare.Selected.Power = 0;
                _rawCompare.Selected.Crit = 0;
                _rawCompare.Selected.Slots = 0;
                _rawCompare.Selected.Name = -1;
                for (int i = 0; i < 4; i++) _rawCompare.Selected.Abilities[i] = GearPiece.EmptyAbility;
            }
            else
            {
                inspected.CopyToBattlePiece(_rawCompare.Selected);
            }

            Compare.From(_rawCompare);

            CompareWornName = worn.Valid ? FormatGearName(in worn, text) : "(None)";
            CompareSelectedName = Compare.OnWorn
                ? ""
                : inspected.IsUnequip ? "(None — Unequip)" : FormatGearName(in inspected, text);

            if (inspected.EquippedByOther && inspected.EquippedBy < 8)
                CompareOwnerBadge = $"Worn by {text.Member(inspected.EquippedBy)} (swap)";
            else if (inspected.IsCelestial)
                CompareOwnerBadge = "Celestial Weapon";

            for (int i = 0; i < GearCompareModel.Rows; i++)
            {
                CompareWornRows[i] = FormatCompareCell(Compare.Worn[i], text);
                CompareSelectedRows[i] = Compare.OnWorn ? "" : FormatCompareCell(Compare.Selected[i], text);
            }

            string stats = "";
            if (Compare.PowerDiffers) stats = $"Power  {Compare.WornPower} → {Compare.SelectedPower}";
            if (Compare.CritDiffers) stats += (stats.Length > 0 ? "     " : "") + $"Crit  {Compare.WornCrit} → {Compare.SelectedCrit}";
            CompareStatsText = stats;
            CompareFormulaText = Compare.FormulaLine;
        }

        private static void FillSlot(
            EquipmentSlotSummary dst,
            in EquipmentGear gear,
            int choiceCount,
            bool focused,
            bool open,
            IEquipmentTextResolver text)
        {
            dst.HasGear = gear.Valid;
            dst.GearName = gear.Valid ? FormatGearName(in gear, text) : "(None)";
            dst.Slots = gear.Valid ? gear.EffectiveSlots() : 0;
            dst.ChoiceCount = choiceCount;
            dst.Focused = focused;
            dst.Open = open;
            dst.IsCelestial = gear.Valid && gear.IsCelestial;
            dst.Power = gear.Valid ? gear.Power : 0;
            dst.Crit = gear.Valid ? gear.Crit : 0;
            dst.FormulaText = gear.Valid && !gear.IsArmor
                ? GearCompareModel.FormulaWords(gear.Formula) ?? ""
                : "";

            for (int i = 0; i < EquipmentGear.MaxAbilities; i++)
            {
                if (!gear.Valid || i >= dst.Slots)
                {
                    dst.CellKinds[i] = EquipmentSlotCellKind.NoSlot;
                    dst.CellTexts[i] = "";
                    continue;
                }
                ushort ab = gear.Ability(i);
                if (EquipmentGear.IsEmptyAbility(ab))
                {
                    dst.CellKinds[i] = EquipmentSlotCellKind.EmptySlot;
                    dst.CellTexts[i] = "· empty slot";
                }
                else
                {
                    dst.CellKinds[i] = EquipmentSlotCellKind.Ability;
                    dst.CellTexts[i] = AbilityName(ab, text);
                }
            }
        }

        private static string FormatGearName(in EquipmentGear g, IEquipmentTextResolver text)
        {
            if (g.IsUnequip) return "(None — Unequip)";
            if (g.GearNameRec != 0)
            {
                string n = text.GearName(g.GearNameRec);
                if (n.Length > 0) return n;
            }
            return g.Valid ? $"Gear #{g.SlotId & 0xfff}" : "(None)";
        }

        /// <summary>The glyphs of a slot: an ability (filled) and a free slot (hollow).</summary>
        public const char SlotFull = '●', SlotEmpty = '○';

        /// <summary>
        /// A piece's slots as its row's dots: one glyph a slot, the first <paramref name="filled"/> filled and the
        /// rest hollow; nothing for a piece without slots. The battle results screen draws the same dots for the gear
        /// it won (lane B360), so the game has one dot style.
        /// </summary>
        public static string SlotDots(int slots, int filled)
        {
            if (slots <= 0) return "";
            if (slots > EquipmentGear.MaxAbilities) slots = EquipmentGear.MaxAbilities;
            if (filled > slots) filled = slots;
            Span<char> buf = stackalloc char[EquipmentGear.MaxAbilities];
            for (int i = 0; i < slots; i++) buf[i] = i < filled ? SlotFull : SlotEmpty;
            return new string(buf.Slice(0, slots));
        }

        private static string FormatSlotDots(in EquipmentGear g) => SlotDots(g.EffectiveSlots(), g.FilledAbilities());

        private static void FormatBadge(
            in EquipmentGear g,
            IEquipmentTextResolver text,
            out string badge,
            out EquipmentBadgeKind kind)
        {
            if (g.IsUnequip)
            {
                badge = "Unequip";
                kind = EquipmentBadgeKind.Unequip;
                return;
            }
            if (g.EquippedByCurrent)
            {
                badge = "Equipped";
                kind = EquipmentBadgeKind.Equipped;
                return;
            }
            if (g.EquippedByOther && g.EquippedBy < 8)
            {
                badge = text.Member(g.EquippedBy);
                kind = EquipmentBadgeKind.OtherMember;
                return;
            }
            if (g.IsCelestial)
            {
                badge = "Celestial";
                kind = EquipmentBadgeKind.Celestial;
                return;
            }
            badge = "";
            kind = EquipmentBadgeKind.None;
        }

        private static string FormatCompareCell(GearCompareModel.Cell cell, IEquipmentTextResolver text)
        {
            string name = GearPiece.Empty(cell.Ability) ? "" : AbilityName((ushort)cell.Ability, text);
            return cell.Mark switch
            {
                GearCompareModel.Mark.Added => "+ " + name,
                GearCompareModel.Mark.Dropped => "− " + name,
                GearCompareModel.Mark.EmptySlot => "· empty slot",
                GearCompareModel.Mark.NoSlot => "",
                _ => name.Length > 0 ? "  " + name : "",
            };
        }

        private static string AbilityName(ushort id, IEquipmentTextResolver text)
        {
            string n = text.Kernel(id);
            return n.Length > 0 ? n : $"0x{id:x4}";
        }
    }
}
