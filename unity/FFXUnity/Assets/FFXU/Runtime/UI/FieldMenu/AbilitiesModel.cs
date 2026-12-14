#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>The text the Abilities page needs, so its model can be built in a test without the game.</summary>
    public interface IAbilitiesText
    {
        /// <summary>A kernel id's name; <paramref name="fallback"/> when the game has none.</summary>
        string Kernel(int id, string fallback);
        /// <summary>A kernel id's help line (the game's own description), "" when it has none.</summary>
        string KernelHelp(int id);
        /// <summary>Game-encoded text (the help window's bytes).</summary>
        string Raw(byte[] bytes, int length);
        /// <summary>A party member's or aeon's name by character id.</summary>
        string Member(int chr);
    }

    /// <summary>One category tab: FFXU's grouping of the game's single list by command record <c>+0x18</c>.</summary>
    public readonly struct AbilitiesTab
    {
        public readonly int Category;
        public readonly string Label;
        public readonly int First;
        public readonly int Count;
        public readonly bool Active;

        public AbilitiesTab(int category, string label, int first, int count, bool active)
        {
            Category = category; Label = label; First = first; Count = count; Active = active;
        }
    }

    /// <summary>One drawn list cell (the game's entry index, name, MP and greying).</summary>
    public readonly struct AbilitiesCell
    {
        public readonly int Index;
        public readonly string Name;
        public readonly string MpText;
        public readonly bool Greyed;
        public readonly bool Selected;
        public readonly bool FieldUse;

        public AbilitiesCell(int index, string name, string mpText, bool greyed, bool selected, bool fieldUse)
        {
            Index = index; Name = name; MpText = mpText; Greyed = greyed; Selected = selected; FieldUse = fieldUse;
        }
    }

    /// <summary>One target row (party member or aeon) with HP/MP and the game's own "can be cast on" bit.</summary>
    public readonly struct AbilitiesTarget
    {
        public readonly int Row;
        public readonly string Name;
        public readonly uint Hp, MaxHp, Mp, MaxMp;
        public readonly bool Valid;
        public readonly bool Selected;

        public AbilitiesTarget(int row, string name, uint hp, uint maxHp, uint mp, uint maxMp, bool valid, bool selected)
        {
            Row = row; Name = name; Hp = hp; MaxHp = maxHp; Mp = mp; MaxMp = maxMp; Valid = valid; Selected = selected;
        }

        public float HpFill => MaxHp > 0 ? Math.Clamp((float)Hp / MaxHp, 0f, 1f) : 0f;
        public float MpFill => MaxMp > 0 ? Math.Clamp((float)Mp / MaxMp, 0f, 1f) : 0f;
        public bool Ko => MaxHp > 0 && Hp == 0;
    }

    /// <summary>
    /// What the Abilities page shows, built from one <see cref="AbilitiesState"/> (pure: state, snapshot and text in).
    /// The game's page is one two-column list; the tabs are FFXU's grouping of it (a tab click walks the game's cursor
    /// to the category's first row), and the description is the game's help line for the row under the cursor.
    /// </summary>
    public sealed class AbilitiesModel
    {
        public const int Columns = 2;
        public const int MaxVisibleLines = 12;
        public const int DefaultVisibleLines = 8;
        public const int MaxTargets = 16;
        public const int DefaultTargetVisibleLines = 5;

        /// <summary>The kernel command names the game's own menus use for the categories.</summary>
        public const int NameSkill = 0x3113, NameSpecial = 0x3114, NameBlack = 0x3115, NameWhite = 0x3116;

        public bool Visible { get; private set; }
        public string Title { get; private set; } = "Abilities";
        public string MemberName { get; private set; } = "";
        public string MemberMp { get; private set; } = "";
        public float MemberMpFill { get; private set; }
        public string MemberPosition { get; private set; } = "";
        public bool CanSwitchMember { get; private set; }
        public string Prompt { get; private set; } = "";
        public string EmptyMessage { get; private set; } = "";
        public bool ListFocused { get; private set; }

        public ListWindow ListWindow { get; private set; }
        public int FirstLine { get; private set; }
        public int VisibleLines { get; private set; } = DefaultVisibleLines;
        /// <summary>
        /// The most lines the page's list has room for at the current size (the page measures it; the game's own count
        /// is kept when it fits). A short window (4:3 with lane B150's strip on top) draws fewer lines around the cursor.
        /// </summary>
        public int FitLines = MaxVisibleLines;
        public int TotalLines { get; private set; }
        public bool ShowScrollBar => ListWindow.CanScroll;
        public float ScrollFraction => ListWindow.ScrollFraction;
        public float ScrollThumbFraction => ListWindow.ThumbFraction;
        public string ScrollText { get; private set; } = "";

        public string DetailName { get; private set; } = "";
        public string DetailMeta { get; private set; } = "";
        public string DetailUse { get; private set; } = "";
        public string Description { get; private set; } = "";
        public bool DetailNotEnoughMp { get; private set; }

        public bool TargetOpen { get; private set; }
        public bool TargetFocused { get; private set; }
        public bool TargetSingle { get; private set; }
        public bool TargetAeons { get; private set; }
        public string TargetHeader { get; private set; } = "";
        public string TargetSubPrompt { get; private set; } = "";
        public int TargetFitLines = DefaultTargetVisibleLines;
        public int TargetTotal { get; private set; }
        public ListWindow TargetWindow { get; private set; }
        public string TargetScrollText { get; private set; } = "";

        public string Hint { get; private set; } = "";
        public string BackLabel { get; private set; } = "Back";

        public readonly List<AbilitiesTab> Tabs = new(8);
        public readonly List<AbilitiesCell> Cells = new(MaxVisibleLines * Columns);
        public readonly List<AbilitiesTarget> Targets = new(MaxTargets);

        /// <summary>The tab a command category falls under (anything not black, white, skill or special is "other").</summary>
        public static int TabOf(int category) => category switch
        {
            AbilitiesState.CategoryBlack => AbilitiesState.CategoryBlack,
            AbilitiesState.CategoryWhite => AbilitiesState.CategoryWhite,
            AbilitiesState.CategorySkill => AbilitiesState.CategorySkill,
            AbilitiesState.CategorySpecial => AbilitiesState.CategorySpecial,
            _ => 0,
        };

        public static string TabLabel(int tab, IAbilitiesText text) => tab switch
        {
            AbilitiesState.CategoryBlack => text.Kernel(NameBlack, "Black Magic"),
            AbilitiesState.CategoryWhite => text.Kernel(NameWhite, "White Magic"),
            AbilitiesState.CategorySkill => text.Kernel(NameSkill, "Skill"),
            AbilitiesState.CategorySpecial => text.Kernel(NameSpecial, "Special"),
            _ => "Other",
        };

        /// <summary>The first list entry under <paramref name="tab"/> (-1 none).</summary>
        public static int FirstOfTab(AbilitiesState s, int tab)
        {
            for (int i = 0; i < s.RowCount; i++)
                if (TabOf(s.Rows[i].Category) == tab) return i;
            return -1;
        }

        public void Build(
            AbilitiesState s,
            Snapshot? snapshot,
            IAbilitiesText text,
            int listScrollOverride = -1,
            int targetScrollOverride = -1,
            int hoveredIndex = -1)
        {
            Tabs.Clear(); Cells.Clear(); Targets.Clear();
            Visible = s.Open;
            if (!Visible)
            {
                ListWindow = default;
                TargetWindow = default;
                TargetTotal = 0;
                TargetScrollText = "";
                return;
            }

            // ---- member ----
            CanSwitchMember = s.Members > 1;
            MemberName = s.Chr != 0xff ? text.Member(s.Chr) : "";
            MemberMp = $"MP {s.Mp}/{s.MaxMp}";
            MemberMpFill = s.MaxMp > 0 ? Math.Clamp((float)s.Mp / s.MaxMp, 0f, 1f) : 0f;
            MemberPosition = s.Members > 1 ? $"{s.PlayerPos + 1}/{s.Members}" : "";

            // ---- tabs, in the order the game's list first shows each category ----
            int cursor = s.Cursor;
            int cursorTab = cursor >= 0 ? TabOf(s.Rows[cursor].Category) : -1;
            Span<int> seen = stackalloc int[5];
            int seenCount = 0;
            for (int i = 0; i < s.RowCount; i++)
            {
                int tab = TabOf(s.Rows[i].Category);
                bool known = false;
                for (int k = 0; k < seenCount; k++) if (seen[k] == tab) { known = true; break; }
                if (known) continue;
                seen[seenCount++] = tab;
                int count = 0;
                for (int j = i; j < s.RowCount; j++) if (TabOf(s.Rows[j].Category) == tab) count++;
                Tabs.Add(new AbilitiesTab(tab, TabLabel(tab, text), i, count, tab == cursorTab));
                if (seenCount == seen.Length) break;
            }

            // ---- list window (shared ListWindow: cursor-pinned unless scrolled via scrollbar) ----
            TargetOpen = s.TargetOpen;
            TargetFocused = s.TargetOpen;
            ListFocused = !s.TargetOpen;
            int lines = s.VisibleLines > 0 ? s.VisibleLines : DefaultVisibleLines;
            int visLines = Math.Clamp(lines, 1, Math.Clamp(FitLines, 1, MaxVisibleLines));
            int prefFirst = listScrollOverride >= 0 ? listScrollOverride : s.TopLine;
            ListWindow = ListWindow.Compute(s.RowCount, Columns, visLines, prefFirst, cursor, pinCursor: listScrollOverride < 0);
            TotalLines = ListWindow.TotalLines;
            VisibleLines = ListWindow.VisibleLines;
            FirstLine = ListWindow.FirstLine;
            ScrollText = ListWindow.LineRangeText();
            int start = ListWindow.FirstItem, end = Math.Min(s.RowCount, ListWindow.FirstItem + ListWindow.ItemCount);
            for (int i = start; i < end; i++)
            {
                var r = s.Rows[i];
                Cells.Add(new AbilitiesCell(i, text.Kernel(r.Id, $"0x{r.Id:x4}"), r.Mp > 0 ? r.Mp.ToString() : "",
                    !r.Usable, i == cursor, r.FieldUse));
            }
            EmptyMessage = s.RowCount == 0 ? $"{(MemberName.Length > 0 ? MemberName : "This member")} has no abilities yet." : "";

            // ---- the hovered row (while not picking a target), else the row under the cursor ----
            bool isHoverDetail = !s.TargetOpen && hoveredIndex >= 0 && hoveredIndex < s.RowCount;
            int detailRow = -1;
            if (isHoverDetail)
            {
                detailRow = hoveredIndex;
            }
            else
            {
                ushort detailId = s.TargetOpen && s.Command != 0 ? s.Command : (cursor >= 0 ? s.Rows[cursor].Id : (ushort)0);
                if (detailId != 0)
                    for (int i = 0; i < s.RowCount; i++) if (s.Rows[i].Id == detailId) { detailRow = i; break; }
            }
            if (detailRow >= 0)
            {
                var r = s.Rows[detailRow];
                DetailName = text.Kernel(r.Id, $"0x{r.Id:x4}");
                DetailMeta = r.Mp > 0 ? $"{TabLabel(TabOf(r.Category), text)} · MP {r.Mp}" : TabLabel(TabOf(r.Category), text);
                DetailNotEnoughMp = r.FieldUse && r.Mp > s.Mp;
                DetailUse = !r.FieldUse ? "Battle only"
                    : DetailNotEnoughMp ? "Not enough MP"
                    : r.Usable ? "Can be used now" : "No one needs it now";
                Description = isHoverDetail && detailRow != cursor ? text.KernelHelp(r.Id) : Describe(s, r.Id, text);
            }
            else
            {
                DetailName = ""; DetailMeta = ""; DetailUse = ""; DetailNotEnoughMp = false;
                Description = s.HelpLength > 0 ? text.Raw(s.Help, s.HelpLength) : "";
            }

            // ---- target select (windowed so >5 aeons scroll cleanly around the cursor) ----
            TargetSingle = s.TargetSingle;
            TargetAeons = s.TargetAeons;
            if (TargetOpen)
            {
                TargetHeader = s.TargetAeons ? "Cast on an aeon" : "Cast on the party";
                TargetSubPrompt = s.TargetSingle
                    ? (s.TargetMask != 0 ? "Choose who to cast it on" : "No one can be cast on")
                    : (s.TargetMask != 0 ? "Casts on every member who needs it" : "No one needs it");
                Span<int> validRows = stackalloc int[MaxTargets];
                Span<byte> validChrs = stackalloc byte[MaxTargets];
                int n = Math.Min((int)s.TargetCount, MaxTargets);
                int count = 0;
                int cursorSlot = -1;
                for (int i = 0; i < n; i++)
                {
                    byte chr = s.TargetAeons ? s.Summons[i] : (i < AbilitiesState.MaxPlayers ? s.Players[i] : (byte)0xff);
                    if (chr == 0xff) continue;
                    if (s.TargetSingle && s.TargetCursor == i) cursorSlot = count;
                    validRows[count] = i;
                    validChrs[count] = chr;
                    count++;
                }
                TargetTotal = count;
                int targetVis = Math.Clamp(TargetFitLines, 1, MaxTargets);
                int prefTargetFirst = targetScrollOverride >= 0 ? targetScrollOverride : TargetWindow.FirstLine;
                TargetWindow = ListWindow.Compute(count, 1, targetVis, prefTargetFirst, cursorSlot,
                    pinCursor: targetScrollOverride < 0 && s.TargetSingle);
                TargetScrollText = TargetWindow.ItemRangeText();
                int tStart = TargetWindow.FirstItem;
                int tEnd = Math.Min(count, tStart + TargetWindow.ItemCount);
                for (int k = tStart; k < tEnd; k++)
                {
                    int i = validRows[k];
                    byte chr = validChrs[k];
                    uint hp = 0, maxHp = 0, mp = 0, maxMp = 0;
                    if (snapshot != null && chr < snapshot.Save.Members.Count)
                    {
                        var m = snapshot.Save.Members[chr];
                        hp = m.Hp; maxHp = m.MaxHp; mp = m.Mp; maxMp = m.MaxMp;
                    }
                    bool valid = s.IsTargetValid(i);
                    bool selected = s.TargetSingle ? s.TargetCursor == i : valid;
                    Targets.Add(new AbilitiesTarget(i, text.Member(chr), hp, maxHp, mp, maxMp, valid, selected));
                }
            }
            else
            {
                TargetHeader = ""; TargetSubPrompt = "";
                TargetTotal = 0;
                TargetWindow = default;
                TargetScrollText = "";
            }

            Prompt = TargetOpen ? (s.TargetSingle ? "Select a target" : "Confirm to cast")
                : s.RowCount == 0 ? "" : "Choose an ability";
            string memberKeys = Text.ButtonGlyphs.Label(Text.GameButton.L1) + "/"
                + Text.ButtonGlyphs.Label(Text.GameButton.R1);
            Hint = TargetOpen
                ? "↑/↓ choose · Confirm casts · Back returns to the list"
                : CanSwitchMember ? "Arrows move · Confirm uses · " + memberKeys + " member · Back"
                : "Arrows move · Confirm uses · Back";
            BackLabel = TargetOpen ? "Cancel" : "Back";
        }

        /// <summary>
        /// The game's description of command <paramref name="id"/>: its kernel help line (what the game's help window
        /// shows for the row), else the help window's own bytes.
        /// </summary>
        public static string Describe(AbilitiesState s, int id, IAbilitiesText text)
        {
            string help = text.KernelHelp(id);
            if (help.Length > 0) return help;
            return s.HelpLength > 0 ? text.Raw(s.Help, s.HelpLength) : "";
        }

        /// <summary>A key of everything drawn, so the page rebuilds only when it changes.</summary>
        public static ulong ChangeKey(AbilitiesState s, Snapshot? snapshot, bool classic,
            string? language = null, int glyphVersion = 0, int listScrollOverride = -1, int targetScrollOverride = -1,
            int hoveredIndex = -1)
        {
            ulong h = 1469598103934665603UL;
            void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
            Mix(classic ? 1UL : 0UL);
            Mix((ulong)glyphVersion);
            Mix((ulong)(listScrollOverride + 2));
            Mix((ulong)(targetScrollOverride + 2));
            Mix((ulong)(hoveredIndex + 2));
            if (language != null) for (int i = 0; i < language.Length; i++) Mix(language[i]);
            Mix(s.Flags); Mix(s.Chr); Mix(s.Members); Mix(s.Mp); Mix(s.MaxMp); Mix(s.CtrlState);
            Mix((ulong)(s.CursorRow + 2)); Mix(s.Column); Mix(s.VisibleLines); Mix((ulong)(s.TopLine + 2)); Mix((ulong)s.RowCount);
            Mix((ulong)(s.TargetCursor + 2)); Mix(s.TargetMask); Mix(s.Command); Mix(s.TargetCount); Mix(s.PlayerPos);
            Mix(s.HelpLength);
            for (int i = 0; i < s.HelpLength; i++) Mix(s.Help[i]);
            for (int i = 0; i < s.RowCount; i++)
            {
                var r = s.Rows[i];
                Mix(r.Id); Mix(r.Flags); Mix(r.Mp); Mix(r.Category); Mix(r.CommandFlags);
            }
            if (s.TargetOpen)
            {
                int n = Math.Min((int)s.TargetCount, MaxTargets);
                for (int i = 0; i < n; i++)
                {
                    byte chr = s.TargetAeons ? s.Summons[i] : (i < AbilitiesState.MaxPlayers ? s.Players[i] : (byte)0xff);
                    Mix(chr);
                    if (snapshot != null && chr < snapshot.Save.Members.Count)
                    {
                        var m = snapshot.Save.Members[chr];
                        Mix(m.Hp); Mix(m.MaxHp); Mix(m.Mp); Mix(m.MaxMp);
                    }
                }
            }
            return h;
        }

        public static string Describe(AbilitiesState s) =>
            $"chr={s.Chr} members={s.Members} mp={s.Mp}/{s.MaxMp} ctrl={s.CtrlState} rows={s.RowCount} cur={s.Cursor} "
            + $"top={s.TopLine} lines={s.VisibleLines} target={s.TargetCursor} mask=0x{s.TargetMask:x} "
            + $"cmd=0x{s.Command:x4} list={s.ListReady} tready={s.TargetReady}";
    }
}
