#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.EquipmentMarks;

namespace FFXU.Runtime.UI.Shop
{
    /// <summary>Decodes game IDs and raw strings into display text (decouples <see cref="ShopModel"/> from Unity/UiText).</summary>
    public interface IShopTextResolver
    {
        string Kernel(int id);
        string KernelHelp(int id);
        string GearName(long record);
        string Member(int index);
        string Raw(byte[] bytes);
    }

    public enum ShopAbilityMark : byte
    {
        NoSlot = 0,
        EmptySlot = 1,
        Same = 2,
        Added = 3,
        Dropped = 4,
    }

    public readonly struct ShopAbilityCell
    {
        public readonly ushort Id;
        public readonly string Name;
        public readonly ShopAbilityMark Mark;

        public ShopAbilityCell(ushort id, string name, ShopAbilityMark mark)
        {
            Id = id;
            Name = name;
            Mark = mark;
        }
    }

    /// <summary>
    /// Equipment comparison between the selected shop/sell piece and what its owner currently wears (aligned with
    /// lane B80's <c>GearCompareModel</c>: abilities added/dropped/kept, empty slots, weapon power/crit/formula).
    /// </summary>
    public sealed class ShopGearCompare
    {
        public const int MaxSlots = 4;

        public bool Valid;
        public bool IsArmor;
        public bool OnWorn;
        public bool OwnerInParty;
        public bool HasWorn;
        public int OwnerChr = -1;
        public string OwnerName = "";
        public string SelectedName = "";
        public string WornName = "";
        public int SelectedPower, WornPower;
        public int SelectedCrit, WornCrit;
        public int SelectedFormula, WornFormula;
        public string? SelectedFormulaText, WornFormulaText;
        public int SelectedSlots, WornSlots;
        public readonly ShopAbilityCell[] WornCells = new ShopAbilityCell[MaxSlots];
        public readonly ShopAbilityCell[] SelectedCells = new ShopAbilityCell[MaxSlots];

        public static bool IsEmptyAbility(ushort id) => id == 0 || id == 0xff || id == 0xffff;

        private static int EffectiveSlots(byte slots, ushort a0, ushort a1, ushort a2, ushort a3)
        {
            int filled = 0;
            if (!IsEmptyAbility(a0)) filled = 1;
            if (!IsEmptyAbility(a1)) filled = 2;
            if (!IsEmptyAbility(a2)) filled = 3;
            if (!IsEmptyAbility(a3)) filled = 4;
            return Math.Min(Math.Max((int)slots, filled), MaxSlots);
        }

        /// <summary>Damage formula in plain words (reuses lane B80's <see cref="Battle.GearCompareModel.FormulaWords"/>); null for standard (1).</summary>
        public static string? FormulaWords(int formula) => Battle.GearCompareModel.FormulaWords(formula);

        public void Populate(in ShopEntry selected, in ShopWornGear worn, IShopTextResolver text)
        {
            Valid = selected.IsGear && !selected.IsEmpty;
            if (!Valid) return;

            IsArmor = selected.IsArmor;
            OwnerChr = selected.OwnerChr < 7 ? selected.OwnerChr : -1;
            OwnerName = OwnerChr >= 0 ? text.Member(OwnerChr) : "";
            OwnerInParty = worn.InParty || worn.HasJoined;
            HasWorn = worn.Valid;
            OnWorn = worn.Valid && selected.Equipped && selected.Id == worn.SlotId;

            SelectedName = selected.GearNameRec != 0 ? text.GearName(selected.GearNameRec) : "";
            WornName = worn.Valid && worn.GearNameRec != 0 ? text.GearName(worn.GearNameRec) : "(None)";

            SelectedPower = selected.Power;
            WornPower = worn.Valid ? worn.Power : 0;
            SelectedCrit = selected.Crit;
            WornCrit = worn.Valid ? worn.Crit : 0;
            SelectedFormula = selected.Formula;
            WornFormula = worn.Valid ? worn.Formula : 0;
            SelectedFormulaText = IsArmor ? null : FormulaWords(SelectedFormula);
            WornFormulaText = IsArmor || !worn.Valid ? null : FormulaWords(WornFormula);
            SelectedSlots = EffectiveSlots(selected.Slots, selected.Ability0, selected.Ability1, selected.Ability2, selected.Ability3);
            WornSlots = worn.Valid ? EffectiveSlots(worn.Slots, worn.Ability0, worn.Ability1, worn.Ability2, worn.Ability3) : 0;

            Span<bool> wornMatched = stackalloc bool[MaxSlots];
            Span<bool> selMatched = stackalloc bool[MaxSlots];
            for (int i = 0; i < SelectedSlots; i++)
            {
                ushort a = selected.Ability(i);
                if (IsEmptyAbility(a)) continue;
                for (int j = 0; j < WornSlots; j++)
                {
                    if (!wornMatched[j] && worn.Ability(j) == a)
                    {
                        wornMatched[j] = true;
                        selMatched[i] = true;
                        break;
                    }
                }
            }

            for (int i = 0; i < MaxSlots; i++)
            {
                if (i >= WornSlots)
                    WornCells[i] = new ShopAbilityCell(0xff, "", ShopAbilityMark.NoSlot);
                else
                {
                    ushort a = worn.Ability(i);
                    if (IsEmptyAbility(a))
                        WornCells[i] = new ShopAbilityCell(0xff, "(empty)", ShopAbilityMark.EmptySlot);
                    else
                        WornCells[i] = new ShopAbilityCell(a, AbilityName(a, text),
                            (OnWorn || wornMatched[i]) ? ShopAbilityMark.Same : ShopAbilityMark.Dropped);
                }

                if (i >= SelectedSlots)
                    SelectedCells[i] = new ShopAbilityCell(0xff, "", ShopAbilityMark.NoSlot);
                else
                {
                    ushort a = selected.Ability(i);
                    if (IsEmptyAbility(a))
                        SelectedCells[i] = new ShopAbilityCell(0xff, "(empty)", ShopAbilityMark.EmptySlot);
                    else
                        SelectedCells[i] = new ShopAbilityCell(a, AbilityName(a, text),
                            (OnWorn || selMatched[i]) ? ShopAbilityMark.Same : ShopAbilityMark.Added);
                }
            }
        }

        private static string AbilityName(ushort id, IShopTextResolver text)
        {
            string name = text.Kernel(id);
            return name.Length > 0 ? name : $"0x{id:x4}";
        }
    }

    public readonly struct ShopRowItem
    {
        public readonly int GameIndex;
        public readonly string Label;
        public readonly string RightMeta;
        public readonly bool Greyed;
        public readonly bool Empty;
        public readonly bool Selected;
        public readonly EquipmentMark Mark;

        public ShopRowItem(int gameIndex, string label, string rightMeta, bool greyed, bool empty, bool selected,
            EquipmentMark mark = EquipmentMark.None)
        {
            GameIndex = gameIndex;
            Label = label;
            RightMeta = rightMeta;
            Greyed = greyed;
            Empty = empty;
            Selected = selected;
            Mark = mark;
        }
    }

    /// <summary>
    /// Pure presentation model computed from <see cref="ShopState"/>. Keeps all formatting, greying, totals,
    /// pagination and comparison logic testable in EditMode and reusable for a future Lua shop view.
    /// </summary>
    public sealed class ShopModel
    {
        public bool Visible;
        public bool IsWeaponShop;
        public ShopPage Page;
        public int ActiveTab;
        public int CommandCursor;
        public bool CommandFocused;
        public bool ListFocused;
        public string Title = "";
        public string RatioBadge = "";
        public string GilText = "";
        public string EquipSlotsText = "";
        public string[] TabLabels = { "Buy", "Sell", "Exit" };
        public string ColumnHeaderLeft = "";
        public string ColumnHeaderRight = "";

        public int Columns = 1;
        public int WindowBase;
        public int WindowCursor = -1;
        public int TotalEntries;
        public int AboveCount;
        public int BelowCount;
        public readonly List<ShopRowItem> Rows = new List<ShopRowItem>(20);
        public readonly List<string> RowLabels = new List<string>(20);
        public readonly List<string> RowCounts = new List<string>(20);
        public readonly List<bool> RowEnabled = new List<bool>(20);
        public readonly List<bool> RowGreyed = new List<bool>(20);
        /// <summary>Lane B121: game item id (0x2000..0x2fff) per visible row in item shops; 0 for weapon shops or empty slots.</summary>
        public readonly List<int> RowItemIds = new List<int>(20);
        /// <summary>Lane B391: equipment mark per visible row (weapon shop sell tab).</summary>
        public readonly List<EquipmentMark> RowMarks = new List<EquipmentMark>(20);
        /// <summary>Lane B391: display order -> game index mapping for the active list (favourites pinned first in weapon sell).</summary>
        public readonly List<int> DisplayToGame = new List<int>(64);
        /// <summary>Lane B391: game index -> display index mapping.</summary>
        public readonly List<int> GameToDisplay = new List<int>(64);
        public bool IsReordered;
        public int SellMarkedCount;
        public long SellMarkedGil;
        public bool SelectedIsFavourite;
        public bool SelectedIsSellable;
        public string EmptyListText = "";

        // Selected item/gear detail pane.
        public bool HasSelection;
        public bool CanConfirmSelected;
        public string ActionButtonLabel = "Buy";
        public string SelectedTitle = "";
        public string SelectedMeta = "";
        public string SelectedWarning = "";
        public readonly ShopGearCompare Compare = new ShopGearCompare();
        public string HelpText = "";

        // Quantity picker modal (item shop BuyQty / SellQty).
        public bool QtyModalOpen;
        public bool QtyIsSell;
        public string QtyTitle = "";
        public string QtyUnitText = "";
        public string QtyValueText = "";
        public string QtyHeldText = "";
        public string QtyTotalText = "";
        public string QtyGilAfterText = "";
        public bool CanDecreaseQty;
        public bool CanIncreaseQty;
        public int QtyCurrent;
        public int QtyMax;
        public int QtyTotal;
        public long QtyGilAfter;

        // Confirm / notice modal (weapon shop BuyConfirm / EquipConfirm / SellConfirm, and Notice).
        public bool DialogModalOpen;
        public bool DialogIsYesNo;
        public int DialogCursor = 1;
        public string DialogPrompt = "";
        public string DialogSummary = "";
        public string DialogYesLabel = "Yes";
        public string DialogNoLabel = "No";

        /// <summary>True when <paramref name="entry"/> qualifies for Sell All Marked (for-sale, sellable, not worn, never favourite).</summary>
        public static bool CanSellMarked(in ShopEntry entry, EquipmentMarksStore? marks)
        {
            if (entry.IsEmpty || !entry.IsGear || !entry.Sellable || entry.Equipped) return false;
            var store = marks ?? EquipmentMarksStore.Current;
            return store.GetMark(GearIdentity.FromShopEntry(in entry)) == EquipmentMark.ForSale;
        }

        /// <summary>Updates this model in place from <paramref name="state"/>.</summary>
        public void Build(ShopState state, IShopTextResolver text, int hoveredIndex = -1, EquipmentMarksStore? marks = null, int pendingRowTarget = -1)
        {
            var markStore = marks ?? EquipmentMarksStore.Current;
            Visible = state.Open && state.Ready && state.Page != ShopPage.Closed;
            IsWeaponShop = state.IsWeaponShop;
            Page = state.Page;
            ActiveTab = state.ActiveTab;
            CommandCursor = state.CmdCursor;
            CommandFocused = state.Page == ShopPage.Command;
            ListFocused = state.Page == ShopPage.BuyList || state.Page == ShopPage.SellList;

            Rows.Clear();
            RowLabels.Clear();
            RowCounts.Clear();
            RowEnabled.Clear();
            RowGreyed.Clear();
            RowItemIds.Clear();
            RowMarks.Clear();
            DisplayToGame.Clear();
            GameToDisplay.Clear();
            IsReordered = false;
            SellMarkedCount = 0;
            SellMarkedGil = 0;
            SelectedIsFavourite = false;
            SelectedIsSellable = false;
            Compare.Valid = false;
            HasSelection = false;
            CanConfirmSelected = false;
            SelectedTitle = "";
            SelectedMeta = "";
            SelectedWarning = "";
            EmptyListText = "";
            QtyModalOpen = false;
            DialogModalOpen = false;

            if (!Visible) return;

            Title = state.IsWeaponShop ? "Weapon & Armour Shop" : "Item Shop";
            RatioBadge = state.ShopRatio != 100 && state.ShopRatio > 0
                ? FormattableString.Invariant($"{state.ShopRatio}% prices")
                : "";
            GilText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", state.Gil);
            EquipSlotsText = state.IsWeaponShop
                ? FormattableString.Invariant($"Gear {state.EquipUsed}/{state.EquipMax}")
                : "";

            string[] defaults = { "Buy", "Sell", "Exit" };
            for (int i = 0; i < 3; i++)
            {
                string decoded = state.CmdLabels[i].Length > 0 ? text.Raw(state.CmdLabels[i]).Trim() : "";
                TabLabels[i] = decoded.Length > 0 ? decoded : defaults[i];
            }

            HelpText = state.Help.Length > 0 ? text.Raw(state.Help).Trim() : "";

            bool sellTab = state.ActiveTab == 1;
            ActionButtonLabel = sellTab ? TabLabels[1] : TabLabels[0];
            if (state.IsWeaponShop)
            {
                ColumnHeaderLeft = sellTab ? "Owned Equipment" : "Equipment";
                ColumnHeaderRight = sellTab ? "Sell Price" : "Price";
            }
            else
            {
                ColumnHeaderLeft = sellTab ? "Inventory" : "Item";
                ColumnHeaderRight = sellTab ? "Held  ·  Sell" : "Held  ·  Price";
            }

            BuildListRows(state, sellTab, text, markStore, pendingRowTarget);
            BuildSelectionDetail(state, sellTab, text, hoveredIndex, markStore, pendingRowTarget);
            BuildModals(state, text);
        }

        private void BuildListRows(ShopState state, bool sellTab, IShopTextResolver text, EquipmentMarksStore markStore, int pendingRowTarget)
        {
            var source = sellTab ? state.Sell : state.Buy;
            int cols = (!state.IsWeaponShop && sellTab) ? 2 : 1;
            Columns = cols;
            TotalEntries = source.Count;

            if (source.Count == 0)
            {
                WindowBase = 0;
                WindowCursor = -1;
                AboveCount = 0;
                BelowCount = 0;
                EmptyListText = sellTab ? "Nothing to sell." : "No stock available.";
                return;
            }

            // Lane B391: in weapon-shop Sell list, count Sell All Marked candidates and pin Favourites to the top.
            bool weaponSell = state.IsWeaponShop && sellTab;
            for (int i = 0; i < source.Count; i++) GameToDisplay.Add(i);
            if (weaponSell)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    var e = source[i];
                    if (e.IsEmpty || !e.IsGear) continue;
                    var mark = markStore.GetMark(GearIdentity.FromShopEntry(in e));
                    if (mark == EquipmentMark.ForSale && e.Sellable && !e.Equipped)
                    {
                        SellMarkedCount++;
                        if (e.Price > 0) SellMarkedGil += e.Price;
                    }
                    if (mark == EquipmentMark.Favourite) DisplayToGame.Add(i);
                }
                for (int i = 0; i < source.Count; i++)
                {
                    var e = source[i];
                    var mark = (!e.IsEmpty && e.IsGear)
                        ? markStore.GetMark(GearIdentity.FromShopEntry(in e))
                        : EquipmentMark.None;
                    if (mark != EquipmentMark.Favourite) DisplayToGame.Add(i);
                }
                for (int d = 0; d < DisplayToGame.Count; d++)
                {
                    int g = DisplayToGame[d];
                    GameToDisplay[g] = d;
                    if (g != d) IsReordered = true;
                }
            }
            else
            {
                for (int i = 0; i < source.Count; i++) DisplayToGame.Add(i);
            }

            int visibleRows = state.ListVisible > 0 ? (int)state.ListVisible : (state.IsWeaponShop ? 9 : 10);
            int cursor = state.ListCursor;
            int visualGameCursor = (IsReordered && ListFocused && pendingRowTarget >= 0 && pendingRowTarget < GameToDisplay.Count)
                ? pendingRowTarget
                : cursor;
            int displayCursor = (visualGameCursor >= 0 && visualGameCursor < GameToDisplay.Count) ? GameToDisplay[visualGameCursor] : -1;

            int start;
            int maxVisibleCells = visibleRows * cols;
            if (IsReordered && displayCursor >= 0)
            {
                // Window around displayCursor so pinned favourites stay at the top and cursor stays in view.
                int winTop = Math.Max(0, displayCursor - (visibleRows / 2));
                if (winTop + visibleRows > source.Count) winTop = Math.Max(0, source.Count - visibleRows);
                start = winTop;
            }
            else
            {
                int topRow = Math.Max(0, (int)state.ListFirst);
                start = topRow * cols;
                if (start >= source.Count) start = Math.Max(0, ((source.Count - 1) / cols) * cols);
            }

            int end = Math.Min(source.Count, start + maxVisibleCells);

            // In the 2-column item sell inventory (112 slots), trim trailing completely-empty rows when the cursor
            // is above them so early-game inventories don't display a wall of blank slots.
            if (cols == 2 && sellTab)
            {
                int lastInteresting = cursor >= start && cursor < end ? cursor : start;
                for (int i = start; i < end; i++)
                    if (!source[i].IsEmpty) lastInteresting = Math.Max(lastInteresting, i);
                int keptRows = Math.Max(1, ((lastInteresting - start) / 2) + 1);
                end = Math.Min(end, start + keptRows * 2);
            }

            WindowBase = start;
            WindowCursor = (ListFocused && displayCursor >= start && displayCursor < end) ? (displayCursor - start) : -1;
            if (cols == 2 && sellTab)
            {
                int above = 0, below = 0;
                for (int i = 0; i < start; i++) if (!source[i].IsEmpty) above++;
                for (int i = end; i < source.Count; i++) if (!source[i].IsEmpty) below++;
                AboveCount = above;
                BelowCount = below;
            }
            else
            {
                AboveCount = start;
                BelowCount = Math.Max(0, source.Count - end);
            }

            for (int d = start; d < end; d++)
            {
                int gameIdx = DisplayToGame[d];
                var entry = source[gameIdx];
                bool isCursor = gameIdx == visualGameCursor && ListFocused;
                if (entry.IsEmpty)
                {
                    Rows.Add(new ShopRowItem(gameIdx, "—", "", greyed: true, empty: true, selected: isCursor));
                    RowLabels.Add("—");
                    RowCounts.Add("");
                    RowEnabled.Add(true);
                    RowGreyed.Add(true);
                    RowItemIds.Add(0);
                    RowMarks.Add(EquipmentMark.None);
                    continue;
                }

                string name = EntryName(entry, text);
                string meta;
                bool greyed;
                EquipmentMark rowMark = EquipmentMark.None;
                if (state.IsWeaponShop)
                {
                    if (sellTab && entry.IsGear)
                        rowMark = markStore.GetMark(GearIdentity.FromShopEntry(in entry));
                    string owner = entry.OwnerChr < 7 ? text.Member(entry.OwnerChr) : "";
                    string tag = entry.Equipped ? "[E] " : "";
                    string display = owner.Length > 0 ? $"{tag}{name}  ({owner})" : $"{tag}{name}";
                    meta = entry.Price > 0
                        ? string.Format(CultureInfo.InvariantCulture, "{0:N0} G", entry.Price)
                        : "—";
                    greyed = sellTab ? !entry.Sellable : !entry.CanBuy;
                    Rows.Add(new ShopRowItem(gameIdx, display, meta, greyed, empty: false, selected: isCursor, mark: rowMark));
                    RowLabels.Add(display);
                    RowCounts.Add(meta);
                    RowItemIds.Add(0);
                    RowMarks.Add(rowMark);
                }
                else
                {
                    string priceStr = string.Format(CultureInfo.InvariantCulture, "{0:N0} G", entry.Price);
                    meta = $"×{entry.Held}   {priceStr}";
                    greyed = sellTab ? !entry.Sellable : !entry.CanBuy;
                    Rows.Add(new ShopRowItem(gameIdx, name, meta, greyed, empty: false, selected: isCursor));
                    RowLabels.Add(name);
                    RowCounts.Add(meta);
                    RowItemIds.Add(entry.Id);
                    RowMarks.Add(EquipmentMark.None);
                }
                RowEnabled.Add(true);
                RowGreyed.Add(greyed);
            }
        }

        private void BuildSelectionDetail(ShopState state, bool sellTab, IShopTextResolver text, int hoveredIndex, EquipmentMarksStore markStore, int pendingRowTarget)
        {
            var source = sellTab ? state.Sell : state.Buy;
            int cursorIdx = (IsReordered && ListFocused && pendingRowTarget >= 0 && pendingRowTarget < source.Count)
                ? pendingRowTarget
                : state.ListCursor;
            if (cursorIdx >= 0 && cursorIdx < source.Count && !source[cursorIdx].IsEmpty)
            {
                var curEntry = source[cursorIdx];
                CanConfirmSelected = ListFocused && (sellTab ? curEntry.Sellable : curEntry.CanBuy);
                SelectedIsSellable = sellTab && curEntry.Sellable && !curEntry.Equipped;
                SelectedIsFavourite = state.IsWeaponShop && sellTab && curEntry.IsGear
                    && markStore.GetMark(GearIdentity.FromShopEntry(in curEntry)) == EquipmentMark.Favourite;
            }

            bool hoverValid = !state.DialogOpen
                && state.Page is ShopPage.BuyList or ShopPage.SellList or ShopPage.Command
                && hoveredIndex >= 0 && hoveredIndex < source.Count && !source[hoveredIndex].IsEmpty;
            int idx = hoverValid ? hoveredIndex : cursorIdx;
            if (idx < 0 || idx >= source.Count)
            {
                // When previewing on Command tab, highlight row 0 if present so the player sees what's in stock.
                if (state.Page == ShopPage.Command && source.Count > 0 && !source[0].IsEmpty) idx = 0;
                else return;
            }
            var entry = source[idx];
            if (entry.IsEmpty) return;

            HasSelection = true;
            SelectedTitle = EntryName(entry, text);

            if (state.IsWeaponShop)
            {
                string kind = entry.IsArmor ? "Armour" : "Weapon";
                string owner = entry.OwnerChr < 7 ? text.Member(entry.OwnerChr) : "Unknown";
                string priceLabel = sellTab ? "Sell" : "Price";
                string priceVal = entry.Price > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", entry.Price)
                    : "Cannot sell";
                SelectedMeta = $"{kind}  ·  For {owner}  ·  {priceLabel}: {priceVal}";

                if (!sellTab)
                {
                    if (!state.HasFreeEquipSlot) SelectedWarning = $"Equipment inventory full ({state.EquipUsed}/{state.EquipMax}).";
                    else if (entry.Price > state.Gil) SelectedWarning = "Not enough gil.";
                }
                else if (!entry.Sellable)
                {
                    if (entry.Equipped) SelectedWarning = "Currently equipped — cannot sell.";
                    else if ((entry.EquipFlags & 0xd) != 0) SelectedWarning = "Special equipment — cannot sell.";
                    else SelectedWarning = "Cannot sell this item.";
                }

                var worn = state.GetWorn(entry.OwnerChr, entry.IsArmor);
                Compare.Populate(entry, worn, text);
            }
            else
            {
                string priceLabel = sellTab ? "Sell price" : "Price";
                string priceVal = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", entry.Price);
                SelectedMeta = $"{priceLabel}: {priceVal}   ·   Held ×{entry.Held} / 99";
                if (!sellTab)
                {
                    if (entry.Held >= 99) SelectedWarning = "Already carrying the maximum (99).";
                    else if (entry.Price > state.Gil) SelectedWarning = "Not enough gil.";
                }
                if (hoverValid && (hoveredIndex != cursorIdx || state.Page == ShopPage.Command) && entry.Id != 0)
                {
                    string hoverHelp = text.KernelHelp(entry.Id).Trim();
                    if (hoverHelp.Length > 0) HelpText = hoverHelp;
                }
            }
        }

        private void BuildModals(ShopState state, IShopTextResolver text)
        {
            if (state.Page == ShopPage.BuyQty || state.Page == ShopPage.SellQty)
            {
                QtyModalOpen = true;
                QtyIsSell = state.Page == ShopPage.SellQty;
                string itemName = state.QtyItemId != 0 ? text.Kernel(state.QtyItemId) : SelectedTitle;
                if (itemName.Length == 0) itemName = $"0x{state.QtyItemId:x4}";
                QtyTitle = QtyIsSell ? $"Sell {itemName}" : $"Buy {itemName}";
                QtyCurrent = Math.Max(1, (int)state.Qty);
                QtyMax = Math.Max(1, (int)state.QtyMax);
                QtyTotal = state.QtyTotal;
                int heldAfter = QtyIsSell
                    ? Math.Max(0, state.QtyOwned - QtyCurrent)
                    : Math.Min(99, state.QtyOwned + QtyCurrent);
                QtyGilAfter = QtyIsSell
                    ? (long)state.Gil + QtyTotal
                    : Math.Max(0L, (long)state.Gil - QtyTotal);
                QtyUnitText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil each", state.QtyUnitPrice);
                QtyValueText = FormattableString.Invariant($"×{QtyCurrent}  (max {QtyMax})");
                QtyHeldText = FormattableString.Invariant($"Held: ×{state.QtyOwned} → ×{heldAfter}");
                QtyTotalText = string.Format(CultureInfo.InvariantCulture, "Total: {0:N0} Gil", QtyTotal);
                QtyGilAfterText = string.Format(CultureInfo.InvariantCulture, "Gil: {0:N0} → {1:N0} Gil", state.Gil, QtyGilAfter);
                CanDecreaseQty = QtyCurrent > 1;
                CanIncreaseQty = QtyCurrent < QtyMax;
            }

            if (state.DialogOpen && (state.Page == ShopPage.BuyConfirm
                || state.Page == ShopPage.EquipConfirm
                || state.Page == ShopPage.SellConfirm
                || state.Page == ShopPage.Notice))
            {
                DialogModalOpen = true;
                DialogIsYesNo = state.DialogIsYesNo;
                DialogCursor = state.DialogCursor;
                string prompt = state.DialogText.Length > 0 ? text.Raw(state.DialogText).Trim() : "";
                if (prompt.Length == 0)
                {
                    prompt = state.Page switch
                    {
                        ShopPage.BuyConfirm => "Buy this?",
                        ShopPage.EquipConfirm => "Equip it now?",
                        ShopPage.SellConfirm => "Sell this?",
                        _ => "Cannot complete action.",
                    };
                }
                DialogPrompt = prompt;

                string yes = state.DialogYes.Length > 0 ? text.Raw(state.DialogYes).Trim() : "";
                string no = state.DialogNo.Length > 0 ? text.Raw(state.DialogNo).Trim() : "";
                DialogYesLabel = yes.Length > 0 ? yes : "Yes";
                DialogNoLabel = no.Length > 0 ? no : "No";

                string gearName = state.QtyGearNameRec != 0 ? text.GearName(state.QtyGearNameRec) : SelectedTitle;
                if (state.Page == ShopPage.BuyConfirm)
                {
                    long after = Math.Max(0L, (long)state.Gil - state.QtyTotal);
                    DialogSummary = string.Format(CultureInfo.InvariantCulture,
                        "{0}   ·   {1:N0} Gil   (Gil: {2:N0} → {3:N0})", gearName, state.QtyTotal, state.Gil, after);
                }
                else if (state.Page == ShopPage.SellConfirm)
                {
                    long after = (long)state.Gil + state.QtyTotal;
                    DialogSummary = string.Format(CultureInfo.InvariantCulture,
                        "{0}   ·   +{1:N0} Gil   (Gil: {2:N0} → {3:N0})", gearName, state.QtyTotal, state.Gil, after);
                }
                else if (state.Page == ShopPage.EquipConfirm)
                {
                    string owner = state.QtyOwnerChr < 7 ? text.Member(state.QtyOwnerChr) : "";
                    DialogSummary = owner.Length > 0 ? $"{gearName} ({owner})" : gearName;
                }
                else
                {
                    DialogSummary = "";
                }
            }
        }

        public static string EntryName(in ShopEntry e, IShopTextResolver text)
        {
            if (e.IsEmpty) return "";
            if (e.IsGear)
            {
                string n = e.GearNameRec != 0 ? text.GearName(e.GearNameRec) : "";
                return n.Length > 0 ? n : $"#{e.Id:x4}";
            }
            string item = text.Kernel(e.Id);
            return item.Length > 0 ? item : $"0x{e.Id:x4}";
        }

        /// <summary>Compact state fingerprint for logging once per meaningful change (ignoring Update and transient animation flags).</summary>
        public static ulong ChangeKey(ShopState s)
        {
            const uint StableFlags = ~(uint)(ShopState.FlagInputReady | ShopState.FlagListScrolling);
            ulong h = 14695981039346656037UL;
            h = Mix(h, s.Flags & StableFlags);
            h = Mix(h, s.ShopId);
            h = Mix(h, (uint)s.ShopRatio);
            h = Mix(h, s.Gil);
            h = Mix(h, (byte)s.Page);
            h = Mix(h, s.ActiveTab);
            h = Mix(h, (ushort)s.CmdCursor);
            h = Mix(h, (ushort)s.ListCursor);
            h = Mix(h, (ushort)s.ListFirst);
            h = Mix(h, s.DialogCursor);
            h = Mix(h, (ushort)s.Qty);
            h = Mix(h, s.QtyOwned);
            h = Mix(h, (uint)s.QtyTotal);
            h = Mix(h, (uint)s.Buy.Count);
            h = Mix(h, (uint)s.Sell.Count);
            h = Mix(h, s.EquipUsed);
            var list = s.ActiveTab == 1 ? s.Sell : s.Buy;
            if (s.ListCursor >= 0 && s.ListCursor < list.Count)
            {
                var cur = list[s.ListCursor];
                h = Mix(h, cur.Id);
                h = Mix(h, cur.Held);
                h = Mix(h, (uint)cur.Price);
                h = Mix(h, cur.Flags);
            }
            h = Mix(h, (ulong)EquipmentMarksStore.Current.Version);
            h = Mix(h, (ulong)FfxuKeys.Version);
            return h;
        }

        /// <summary>Human-readable one-line state summary for the log ("once per change").</summary>
        public static string DescribeChange(ShopState s, IShopTextResolver text)
        {
            if (!s.Open || !s.Ready || s.Page == ShopPage.Closed)
                return FormattableString.Invariant($"closed gil={s.Gil}");
            string kind = s.IsWeaponShop ? "weapon" : "item";
            string tab = s.ActiveTab == 0 ? "Buy" : s.ActiveTab == 1 ? "Sell" : "Exit";
            var list = s.ActiveTab == 1 ? s.Sell : s.Buy;
            string cur = "";
            if (s.ListCursor >= 0 && s.ListCursor < list.Count && !list[s.ListCursor].IsEmpty)
            {
                var e = list[s.ListCursor];
                string name = EntryName(e, text);
                cur = s.IsWeaponShop
                    ? FormattableString.Invariant($" sel='{name}' price={e.Price}")
                    : FormattableString.Invariant($" sel='{name}' price={e.Price} held={e.Held}");
            }
            if (s.Page == ShopPage.BuyQty || s.Page == ShopPage.SellQty)
            {
                string qname = s.QtyItemId != 0 ? text.Kernel(s.QtyItemId) : "";
                return FormattableString.Invariant(
                    $"{kind} shop={s.ShopId} ratio={s.ShopRatio} page={s.Page} item='{qname}' qty={s.Qty}/{s.QtyMax} total={s.QtyTotal} held={s.QtyOwned} gil={s.Gil}");
            }
            if (s.DialogOpen)
            {
                return FormattableString.Invariant(
                    $"{kind} shop={s.ShopId} page={s.Page} dialogCursor={s.DialogCursor} total={s.QtyTotal} gil={s.Gil}");
            }
            return FormattableString.Invariant(
                $"{kind} shop={s.ShopId} ratio={s.ShopRatio} page={s.Page} tab={tab} cmd={s.CmdCursor} cursor={s.ListCursor} buy={s.Buy.Count} sell={s.Sell.Count} gil={s.Gil}{cur}");
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);
    }
}
