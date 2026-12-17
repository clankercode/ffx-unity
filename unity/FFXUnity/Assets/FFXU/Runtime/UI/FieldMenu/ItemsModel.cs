#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Text resolver for <see cref="ItemsModel"/> so EditMode tests run without a live game.</summary>
    public interface IItemsTextResolver
    {
        string Raw(byte[] bytes);
        string Kernel(int id);
        string KernelHelp(int id);
        string GearName(long record);
        string Member(int chrId);
        int IconOf(int itemId);
    }

    public readonly struct ItemsBarTab
    {
        public readonly int Index;
        public readonly string Label;
        public readonly bool Enabled;
        public readonly bool Selected;
        public readonly bool Focused;

        public ItemsBarTab(int index, string label, bool enabled, bool selected, bool focused)
        {
            Index = index;
            Label = label;
            Enabled = enabled;
            Selected = selected;
            Focused = focused;
        }
    }

    public readonly struct ItemsSortChoice
    {
        public readonly int Index;
        public readonly string Label;
        public readonly bool Selected;
        public readonly bool Focused;

        public ItemsSortChoice(int index, string label, bool selected, bool focused)
        {
            Index = index;
            Label = label;
            Selected = selected;
            Focused = focused;
        }
    }

    public readonly struct ItemsGridCell
    {
        public readonly int FlatIndex;
        public readonly ushort ItemId;
        public readonly string Name;
        public readonly string CountText;
        public readonly int IconIndex;
        public readonly bool Empty;
        public readonly bool Greyed;
        public readonly bool Selected;
        public readonly bool Picked;

        public ItemsGridCell(
            int flatIndex,
            ushort itemId,
            string name,
            string countText,
            int iconIndex,
            bool empty,
            bool greyed,
            bool selected,
            bool picked)
        {
            FlatIndex = flatIndex;
            ItemId = itemId;
            Name = name;
            CountText = countText;
            IconIndex = iconIndex;
            Empty = empty;
            Greyed = greyed;
            Selected = selected;
            Picked = picked;
        }
    }

    public readonly struct ItemsGearRow
    {
        public readonly int RowIndex;
        public readonly string Name;
        public readonly string Owner;
        public readonly string KindBadge;
        public readonly string AbilitiesSummary;
        public readonly bool Empty;
        public readonly bool Equipped;
        public readonly bool Selected;
        public readonly bool Picked;

        public ItemsGearRow(
            int rowIndex,
            string name,
            string owner,
            string kindBadge,
            string abilitiesSummary,
            bool empty,
            bool equipped,
            bool selected,
            bool picked)
        {
            RowIndex = rowIndex;
            Name = name;
            Owner = owner;
            KindBadge = kindBadge;
            AbilitiesSummary = abilitiesSummary;
            Empty = empty;
            Equipped = equipped;
            Selected = selected;
            Picked = picked;
        }
    }

    public readonly struct ItemsTargetEntry
    {
        public readonly int RowIndex;
        public readonly byte ChrId;
        public readonly string Name;
        public readonly uint Hp;
        public readonly uint MaxHp;
        public readonly uint Mp;
        public readonly uint MaxMp;
        public readonly float HpFill;
        public readonly float MpFill;
        public readonly bool Valid;
        public readonly bool Selected;
        public readonly bool Ko;

        public ItemsTargetEntry(
            int rowIndex,
            byte chrId,
            string name,
            uint hp,
            uint maxHp,
            uint mp,
            uint maxMp,
            bool valid,
            bool selected)
        {
            RowIndex = rowIndex;
            ChrId = chrId;
            Name = name;
            Hp = hp;
            MaxHp = maxHp;
            Mp = mp;
            MaxMp = maxMp;
            HpFill = maxHp > 0 ? Math.Clamp((float)hp / maxHp, 0f, 1f) : 0f;
            MpFill = maxMp > 0 ? Math.Clamp((float)mp / maxMp, 0f, 1f) : 0f;
            Valid = valid;
            Selected = selected;
            Ko = hp == 0 && maxHp > 0;
        }
    }

    /// <summary>
    /// Pure presentation model for FFX's Triangle › Items page (lane B151).
    /// Transforms an <see cref="ItemsState"/> snapshot into top-bar tabs, sort choices, visible two-column item or
    /// key-item cells, gear sort rows, target select rows, scroll metadata, focus badges, and localized help text.
    /// </summary>
    public sealed class ItemsModel
    {
        public const int MaxVisibleTwoColRows = 10;
        public const int MaxVisibleTwoColCells = MaxVisibleTwoColRows * 2;
        public const int MaxVisibleGearRows = 9;
        public const int DefaultTargetVisibleLines = 5;

        private static readonly string[] DefaultBarLabels = { "Use", "Sort", "Sort Equipment", "Key Items" };
        private static readonly string[] DefaultSortLabels = { "Manual", "Auto" };

        public bool Visible { get; private set; }
        public ItemsFocus Focus { get; private set; }
        public ItemsListView ListView { get; private set; }
        public bool BarFocused { get; private set; }
        public bool SortOpen { get; private set; }
        public bool SortFocused { get; private set; }
        public bool ListFocused { get; private set; }
        public bool TargetOpen { get; private set; }
        public bool TargetFocused { get; private set; }
        public bool TargetSingle { get; private set; }
        public bool TargetAeons { get; private set; }
        public bool SubMenuOpen { get; private set; }

        public string Title { get; private set; } = "Items";
        public string StatusBadge { get; private set; } = "";
        public string Prompt { get; private set; } = "";
        public string EmptyMessage { get; private set; } = "";
        public string ScrollText { get; private set; } = "";
        public float ScrollFraction { get; private set; }
        public float ScrollThumbFraction { get; private set; } = 1f;
        public bool ShowScrollBar { get; private set; }
        public string HelpLine { get; private set; } = "";
        public string Hint { get; private set; } = "";
        public string BackLabel { get; private set; } = "Back";

        public string TargetHeader { get; private set; } = "";
        public string TargetItemName { get; private set; } = "";
        public int TargetItemIcon { get; private set; } = -1;
        public string TargetItemCount { get; private set; } = "";
        public string TargetSubPrompt { get; private set; } = "";
        public int TargetFitLines = DefaultTargetVisibleLines;
        public int TargetTotal { get; private set; }
        public ListWindow TargetWindow { get; private set; }
        public string TargetScrollText { get; private set; } = "";

        public int FitTwoColLines = MaxVisibleTwoColRows;
        public int FitGearLines = MaxVisibleGearRows;
        public ListWindow ListWindow { get; private set; }
        public int NonEmptyCount { get; private set; }
        public int ListTop { get; private set; }
        public int ListTotal { get; private set; }
        public int ListRows { get; private set; }
        public int ListVisibleRows { get; private set; }

        public readonly List<ItemsBarTab> BarTabs = new(ItemsState.MaxBarEntries);
        public readonly List<ItemsSortChoice> SortChoices = new(ItemsState.MaxSortEntries);
        public readonly List<ItemsGridCell> GridCells = new(MaxVisibleTwoColCells);
        public readonly List<ItemsGearRow> GearRows = new(MaxVisibleGearRows);
        public readonly List<ItemsTargetEntry> Targets = new(ItemsState.MaxTargets);

        public void Build(
            ItemsState state,
            Snapshot? snapshot,
            IItemsTextResolver text,
            int listScrollOverride = -1,
            int targetScrollOverride = -1,
            int hoveredFlatIndex = -1)
        {
            BarTabs.Clear();
            SortChoices.Clear();
            GridCells.Clear();
            GearRows.Clear();
            Targets.Clear();

            if (state == null || !state.Open || state.SubMenuOpen)
            {
                Visible = false;
                SubMenuOpen = state?.SubMenuOpen == true;
                ListWindow = default;
                TargetWindow = default;
                TargetTotal = 0;
                TargetScrollText = "";
                return;
            }

            Visible = true;
            SubMenuOpen = false;
            Focus = state.Focus;
            ListView = state.ListView;
            BarFocused = state.Focus == ItemsFocus.Bar;
            SortOpen = state.SortOpen;
            SortFocused = state.Focus == ItemsFocus.SortMenu;
            ListFocused = state.Focus is ItemsFocus.ItemListUse or ItemsFocus.ItemListSort
                or ItemsFocus.GearListSort or ItemsFocus.KeyItems;
            TargetOpen = state.TargetOpen;
            TargetFocused = state.Focus == ItemsFocus.TargetSelect;
            TargetSingle = state.TargetSingle;
            TargetAeons = state.TargetAeons;

            // ---- Top bar (Use / Sort / Sort Equipment / Key Items) ----
            int barCount = state.BarCount > 0 ? state.BarCount : DefaultBarLabels.Length;
            for (int i = 0; i < barCount; i++)
            {
                string label = i < state.BarLabels.Length ? text.Raw(state.BarLabels[i]).Trim() : "";
                if (label.Length == 0 && i < DefaultBarLabels.Length) label = DefaultBarLabels[i];
                bool enabled = state.BarCount > 0 ? state.IsBarEntryEnabled(i) : (i != 3 || state.KeyItemsEnabled);
                bool selected = state.BarCursor == i;
                BarTabs.Add(new ItemsBarTab(i, label, enabled, selected, BarFocused && selected));
            }

            // ---- Sort sub-menu (Manual / Auto) ----
            if (SortOpen)
            {
                int sortCount = state.SortCount > 0 ? state.SortCount : DefaultSortLabels.Length;
                for (int i = 0; i < sortCount; i++)
                {
                    string label = i < state.SortLabels.Length ? text.Raw(state.SortLabels[i]).Trim() : "";
                    if (label.Length == 0 && i < DefaultSortLabels.Length) label = DefaultSortLabels[i];
                    bool selected = state.SortCursor == i;
                    SortChoices.Add(new ItemsSortChoice(i, label, selected, SortFocused && selected));
                }
            }

            // ---- Main list (Items, Key Items, or Equipment) via shared ListWindow ----
            ListTotal = Math.Max(0, state.ListTotal);
            int maxCap = ListView == ItemsListView.Gear
                ? Math.Clamp(FitGearLines, 1, MaxVisibleGearRows)
                : Math.Clamp(FitTwoColLines, 1, MaxVisibleTwoColRows);
            int desiredVis = state.ListVisibleRows > 0
                ? Math.Clamp(state.ListVisibleRows, 1, maxCap)
                : maxCap;

            int selectedKernelId = 0;
            if (ListView == ItemsListView.Gear)
            {
                BuildGearList(state, text, desiredVis, listScrollOverride);
            }
            else
            {
                selectedKernelId = BuildTwoColList(state, text, desiredVis, listScrollOverride);
            }

            // ---- Scroll bar metrics ----
            ShowScrollBar = ListWindow.CanScroll && EmptyMessage.Length == 0;
            ScrollFraction = ListWindow.ScrollFraction;
            ScrollThumbFraction = ListWindow.ThumbFraction;
            ScrollText = EmptyMessage.Length == 0 ? ListWindow.AlwaysItemRangeText() : "";

            // ---- Target select (windowed via shared ListWindow so >5 aeons scroll cleanly) ----
            if (TargetOpen)
            {
                BuildTargets(state, text, targetScrollOverride);
                if (state.TargetItemId != 0) selectedKernelId = state.TargetItemId;
            }
            else
            {
                TargetHeader = "";
                TargetItemName = "";
                TargetItemIcon = -1;
                TargetItemCount = "";
                TargetSubPrompt = "";
                TargetTotal = 0;
                TargetWindow = default;
                TargetScrollText = "";
            }

            // ---- Help line (hovered item preview first when not choosing a target, else live game help / kernel fallback) ----
            string hoverHelp = "";
            if (!TargetOpen && ListView != ItemsListView.Gear && hoveredFlatIndex >= 0
                && hoveredFlatIndex < Math.Min(state.ListTotal, ItemsState.MaxItems))
            {
                var hoveredEntry = state.Items[hoveredFlatIndex];
                if (!hoveredEntry.Empty && hoveredEntry.Id != 0)
                    hoverHelp = text.KernelHelp(hoveredEntry.Id).Trim();
            }
            string rawHelp = state.Help.Length > 0 ? text.Raw(state.Help).Trim() : "";
            if (rawHelp.Length == 0 && selectedKernelId != 0)
                rawHelp = text.KernelHelp(selectedKernelId).Trim();
            HelpLine = hoverHelp.Length > 0 ? hoverHelp : rawHelp;

            // ---- Titles, badges, prompts, and Back label ----
            Title = "Items";
            StatusBadge = ListView switch
            {
                ItemsListView.KeyItems => $"{NonEmptyCount} key item{(NonEmptyCount == 1 ? "" : "s")}",
                ItemsListView.Gear => $"{NonEmptyCount} gear",
                _ => $"{NonEmptyCount} item{(NonEmptyCount == 1 ? "" : "s")}",
            };

            Prompt = BuildPrompt(state);
            BackLabel = BackButtonLabel(state);
            Hint = BuildHint(state);
        }

        private int BuildTwoColList(ItemsState state, IItemsTextResolver text, int visibleRows, int scrollOverride)
        {
            bool isKeyItems = ListView == ItemsListView.KeyItems;
            bool isManualSort = state.Focus == ItemsFocus.ItemListSort;
            int total = Math.Min(state.ListTotal, ItemsState.MaxItems);
            int nonEmpty = 0;
            for (int i = 0; i < total; i++)
            {
                if (!state.Items[i].Empty) nonEmpty++;
            }
            NonEmptyCount = nonEmpty;

            int prefFirst = scrollOverride >= 0 ? scrollOverride : Math.Max(0, state.ListTop);
            int cursor = ListFocused ? state.ListCursor : -1;
            ListWindow = ListWindow.Compute(total, 2, visibleRows, prefFirst, cursor, pinCursor: scrollOverride < 0);
            ListRows = state.ListRows > 0 ? Math.Max(state.ListRows, ListWindow.TotalLines) : ListWindow.TotalLines;
            ListVisibleRows = ListWindow.VisibleLines;
            ListTop = ListWindow.FirstLine;

            if (nonEmpty == 0 && !isManualSort)
            {
                EmptyMessage = isKeyItems ? "No key items" : "No items";
                return 0;
            }
            EmptyMessage = "";

            int firstFlat = ListWindow.FirstItem;
            int maxCells = ListWindow.ItemCount;
            int selectedId = 0;

            for (int c = 0; c < maxCells; c++)
            {
                int flat = firstFlat + c;
                if (flat >= total) break;
                var entry = state.Items[flat];
                bool empty = entry.Empty;
                bool selected = ListFocused && state.ListCursor == flat;
                bool picked = isManualSort && state.PickCount == 1 && state.ListPicked == flat;

                string name = "";
                string countText = "";
                int icon = -1;
                bool greyed = false;

                if (!empty)
                {
                    name = text.Kernel(entry.Id);
                    if (!isKeyItems)
                    {
                        countText = $"×{entry.Count}";
                        icon = text.IconOf(entry.Id);
                        greyed = !isManualSort && state.Focus == ItemsFocus.ItemListUse && !entry.IsUsable;
                    }
                    if (selected) selectedId = entry.Id;
                }
                else if (isManualSort)
                {
                    name = "—";
                    greyed = true;
                }

                GridCells.Add(new ItemsGridCell(flat, entry.Id, name, countText, icon, empty, greyed, selected, picked));
            }
            return selectedId;
        }

        private void BuildGearList(ItemsState state, IItemsTextResolver text, int visibleRows, int scrollOverride)
        {
            bool isManualSort = state.Focus == ItemsFocus.GearListSort;
            int total = Math.Min(state.ListTotal, ItemsState.MaxGear);
            int nonEmpty = 0;
            for (int i = 0; i < total; i++)
            {
                if (state.Gear[i].Occupied) nonEmpty++;
            }
            NonEmptyCount = nonEmpty;

            int prefFirst = scrollOverride >= 0 ? scrollOverride : Math.Max(0, state.ListTop);
            int cursor = ListFocused ? state.ListCursor : -1;
            ListWindow = ListWindow.Compute(total, 1, visibleRows, prefFirst, cursor, pinCursor: scrollOverride < 0);
            ListRows = state.ListRows > 0 ? Math.Max(state.ListRows, ListWindow.TotalLines) : ListWindow.TotalLines;
            ListVisibleRows = ListWindow.VisibleLines;
            ListTop = ListWindow.FirstLine;

            if (nonEmpty == 0 && !isManualSort)
            {
                EmptyMessage = "No equipment";
                return;
            }
            EmptyMessage = "";

            for (int r = 0; r < ListWindow.ItemCount; r++)
            {
                int idx = ListWindow.FirstItem + r;
                if (idx >= total) break;
                var g = state.Gear[idx];
                bool empty = !g.Occupied;
                bool selected = ListFocused && state.ListCursor == idx;
                bool picked = isManualSort && state.PickCount == 1 && state.ListPicked == idx;

                string name = empty ? "—" : (g.GearNameRec != 0 ? text.GearName(g.GearNameRec) : $"Gear #{idx}");
                string owner = !empty && g.OwnerChr < 18 ? text.Member(g.OwnerChr) : "";
                string kind = empty ? "" : (g.IsArmor ? "ARM" : "WPN");
                string abilities = empty ? "" : FormatGearAbilities(g, text);

                GearRows.Add(new ItemsGearRow(idx, name, owner, kind, abilities, empty, g.Equipped, selected, picked));
            }
        }

        private static string FormatGearAbilities(in ItemsGearEntry g, IItemsTextResolver text)
        {
            int slots = Math.Min((int)g.Slots, 4);
            if (slots <= 0) return "";
            Span<ushort> ids = stackalloc ushort[4];
            ids[0] = g.Ability0;
            ids[1] = g.Ability1;
            ids[2] = g.Ability2;
            ids[3] = g.Ability3;

            var parts = new List<string>(slots);
            int emptySlots = 0;
            for (int i = 0; i < slots; i++)
            {
                ushort a = ids[i];
                if (a == 0 || a == 0xff || a == 0xffff)
                {
                    emptySlots++;
                    continue;
                }
                string n = text.Kernel(a);
                if (n.Length > 0) parts.Add(n);
            }
            if (emptySlots > 0) parts.Add($"+{emptySlots} empty");
            return string.Join(" · ", parts);
        }

        private void BuildTargets(ItemsState state, IItemsTextResolver text, int targetScrollOverride)
        {
            ushort itemId = state.TargetItemId;
            TargetItemName = itemId != 0 ? text.Kernel(itemId) : "Item";
            TargetItemIcon = itemId != 0 ? text.IconOf(itemId) : -1;
            int remaining = FindItemCount(state, itemId);
            TargetItemCount = remaining > 0 ? $"×{remaining}" : "";
            TargetHeader = state.TargetAeons ? "Use on Aeon" : "Use on Party";
            TargetSubPrompt = state.TargetSingle
                ? (state.TargetAeons ? "Choose an aeon" : "Choose a party member")
                : (state.TargetMask != 0 ? "Applies to all valid members · Confirm to use" : "No member needs this item");

            int count = Math.Min(state.TargetCount, ItemsState.MaxTargets);
            TargetTotal = count;
            int vis = Math.Clamp(TargetFitLines, 1, ItemsState.MaxTargets);
            int prefFirst = targetScrollOverride >= 0 ? targetScrollOverride : TargetWindow.FirstLine;
            int cursor = state.TargetSingle ? state.TargetCursor : -1;
            TargetWindow = ListWindow.Compute(count, 1, vis, prefFirst, cursor,
                pinCursor: targetScrollOverride < 0 && state.TargetSingle);
            TargetScrollText = TargetWindow.ItemRangeText();

            int start = TargetWindow.FirstItem;
            int end = Math.Min(count, start + TargetWindow.ItemCount);
            for (int i = start; i < end; i++)
            {
                var t = state.Targets[i];
                bool valid = state.IsTargetValid(i);
                bool selected = TargetFocused && (state.TargetSingle ? state.TargetCursor == i : valid);
                string name = text.Member(t.ChrId);
                Targets.Add(new ItemsTargetEntry(i, t.ChrId, name, t.Hp, t.MaxHp, t.Mp, t.MaxMp, valid, selected));
            }
        }

        private static int FindItemCount(ItemsState state, ushort itemId)
        {
            if (itemId == 0 || state.ListView != ItemsListView.Items) return 0;
            int total = Math.Min(state.ListTotal, ItemsState.MaxItems);
            if (state.ListCursor >= 0 && state.ListCursor < total && state.Items[state.ListCursor].Id == itemId)
                return state.Items[state.ListCursor].Count;
            for (int i = 0; i < total; i++)
                if (state.Items[i].Id == itemId && state.Items[i].Count > 0) return state.Items[i].Count;
            return 0;
        }

        /// <summary>
        /// Back button label matching the game's exact single-Back destination so no Back press ever appears silent.
        /// </summary>
        public static string BackButtonLabel(ItemsState state) => state.Focus switch
        {
            ItemsFocus.Bar => "Close",
            ItemsFocus.ItemListUse => "Top Bar",
            ItemsFocus.KeyItems => "Top Bar",
            ItemsFocus.SortMenu => "Top Bar",
            ItemsFocus.ItemListSort => state.PickCount == 1 ? "Drop Pick" : "Sort Menu",
            ItemsFocus.GearListSort => state.PickCount == 1 ? "Drop Pick" : "Sort Menu",
            ItemsFocus.TargetSelect => "Cancel",
            _ => "Back",
        };

        /// <summary>
        /// Exact number of Back presses needed to close the Items page from the current game focus state.
        /// </summary>
        public static int BackPressesToClose(ItemsState state) => state.Focus switch
        {
            ItemsFocus.Bar => 1,
            ItemsFocus.ItemListUse => 2,
            ItemsFocus.KeyItems => 2,
            ItemsFocus.SortMenu => 2,
            ItemsFocus.TargetSelect => 3,
            ItemsFocus.ItemListSort => state.PickCount == 1 ? 4 : 3,
            ItemsFocus.GearListSort => state.PickCount == 1 ? 4 : 3,
            _ => 0,
        };

        private static string BuildPrompt(ItemsState state) => state.Focus switch
        {
            ItemsFocus.Bar => "Top bar focused · Back closes Items",
            ItemsFocus.ItemListUse => "Select an item to use",
            ItemsFocus.SortMenu => state.SortIsGear ? "Sort equipment · Manual or Auto" : "Sort items · Manual or Auto",
            ItemsFocus.ItemListSort => state.PickCount == 1 ? "Select destination slot to swap" : "Select an item slot to move",
            ItemsFocus.GearListSort => state.PickCount == 1 ? "Select destination slot to swap" : "Select equipment to move",
            ItemsFocus.KeyItems => "Key items",
            ItemsFocus.TargetSelect => state.TargetSingle ? "Select a target" : "Confirm to use on party",
            _ => "",
        };

        private static string BuildHint(ItemsState state) => state.Focus switch
        {
            ItemsFocus.Bar => "[←]/[→] Choose tab · Confirm opens · Back closes Items",
            ItemsFocus.ItemListUse => "[Arrows]/Wheel browse · Confirm uses · Back moves to Top Bar",
            ItemsFocus.SortMenu => "[←]/[→] Manual or Auto · Confirm acts · Back returns to Top Bar",
            ItemsFocus.ItemListSort => state.PickCount == 1
                ? "[Arrows]/Click destination · Confirm swaps · Back drops pick"
                : "[Arrows]/Click slot · Confirm grabs · Back returns to Sort Menu",
            ItemsFocus.GearListSort => state.PickCount == 1
                ? "[Arrows]/Click destination · Confirm swaps · Back drops pick"
                : "[Arrows]/Click gear · Confirm grabs · Back returns to Sort Menu",
            ItemsFocus.KeyItems => "[Arrows]/Wheel inspect · Back returns to Top Bar",
            ItemsFocus.TargetSelect => "[↑]/[↓] Choose target · Confirm uses · Back returns to list",
            _ => "",
        };

        /// <summary>Fast fingerprint to skip DOM updates when nothing on the Items page changed.</summary>
        public static ulong ChangeKey(
            ItemsState state,
            Snapshot? snapshot,
            bool classic,
            int listScrollOverride = -1,
            int targetScrollOverride = -1,
            int hoveredFlatIndex = -1)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }

                Mix(classic ? 1UL : 0UL);
                Mix((ulong)(listScrollOverride + 2));
                Mix((ulong)(targetScrollOverride + 2));
                Mix((ulong)(hoveredFlatIndex + 2));
                Mix(state.Flags);
                Mix((ulong)state.Focus);
                Mix((ulong)state.ListView);
                Mix(state.CtrlState);
                Mix(state.BarCount);
                Mix((ulong)(state.BarCursor + 2));
                Mix(state.SortCount);
                Mix((ulong)(state.SortCursor + 2));
                Mix((ulong)state.ListTotal);
                Mix((ulong)state.ListRows);
                Mix((ulong)(state.ListTop + 4));
                Mix((ulong)state.ListVisibleRows);
                Mix((ulong)(state.ListCursor + 4));
                Mix((ulong)(state.ListPicked + 4));
                Mix(state.PickCount);
                Mix((ulong)state.TargetCount);
                Mix((ulong)(state.TargetCursor + 4));
                Mix(state.TargetMask);
                Mix(state.TargetItemId);
                Mix(state.TargetUseKind);
                Mix(state.KeyItemCounter);
                Mix((ulong)state.Help.Length);
                for (int i = 0; i < state.Help.Length; i++) Mix(state.Help[i]);

                if (state.ListView == ItemsListView.Gear)
                {
                    int vis = Math.Min(state.ListVisibleRows > 0 ? state.ListVisibleRows : MaxVisibleGearRows, MaxVisibleGearRows);
                    int start = Math.Max(0, state.ListTop);
                    int end = Math.Min(state.ListTotal, start + vis);
                    for (int i = start; i < end; i++)
                    {
                        var g = state.Gear[i];
                        Mix(g.SlotId);
                        Mix(g.Flags);
                        Mix(g.OwnerChr);
                        Mix(g.GearNameRec);
                        Mix(g.Slots);
                        Mix(g.Ability0);
                        Mix(g.Ability1);
                        Mix(g.Ability2);
                        Mix(g.Ability3);
                    }
                }
                else
                {
                    int vis = Math.Min(state.ListVisibleRows > 0 ? state.ListVisibleRows : MaxVisibleTwoColRows, MaxVisibleTwoColRows);
                    int start = Math.Max(0, state.ListTop) * 2;
                    int end = Math.Min(state.ListTotal, start + vis * 2);
                    for (int i = start; i < end; i++)
                    {
                        var it = state.Items[i];
                        Mix(it.Id);
                        Mix(it.Count);
                        Mix(it.Usable);
                    }
                }

                for (int i = 0; i < state.TargetCount && i < ItemsState.MaxTargets; i++)
                {
                    var t = state.Targets[i];
                    Mix(t.ChrId);
                    Mix(t.Hp);
                    Mix(t.MaxHp);
                    Mix(t.Mp);
                    Mix(t.MaxMp);
                }

                if (snapshot != null) Mix(snapshot.World.Language);
                return h;
            }
        }

        public static string Describe(ItemsState s) =>
            $"focus={s.Focus} ctrl={s.CtrlState} view={s.ListView} bar={s.BarCursor} sort={s.SortCursor} " +
            $"top={s.ListTop} cur={s.ListCursor} pick={s.ListPicked} target={s.TargetCursor} mask=0x{s.TargetMask:x} ready={s.InputReady}";
    }
}
