// FFXU (lane B290, mod-actions): the actions mods add to the Esc menu's Mods page, filled by the mod loader.
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI
{
    /// <summary>One collapsible section a mod declared (<c>ffxu.menu.section</c>, mod API 16; <see cref="Locked"/> API 26).</summary>
    public sealed class ModActionSection
    {
        public string Id = "", Label = "", Description = "";
        public bool Collapsed;
        /// <summary>API 26 (B415/B416 rule): true while a cheat-only section is locked because "Allow cheat mods" is off.</summary>
        public bool Locked;
    }

    /// <summary>One inline button inside a button row (<c>ffxu.menu.row</c>, mod API 16).</summary>
    public sealed class ModActionButton
    {
        public string Id = "", Label = "", Description = "";
        /// <summary>Runs the button action now (main thread). Null when it ran, else why not.</summary>
        public Func<string> Run = () => null;
    }

    /// <summary>One action or inline button row a mod added (<c>ffxu.menu.action</c> / <c>ffxu.menu.row</c>).</summary>
    public sealed class ModAction
    {
        public string Id = "", Label = "", Description = "", SectionId = "";
        /// <summary>Runs the action now (main thread, for single-action rows). Null when it ran, else why not.</summary>
        public Func<string> Run = () => null;
        /// <summary>Inline buttons (non-empty for a button row; empty for a single-action row).</summary>
        public readonly List<ModActionButton> Buttons = new List<ModActionButton>();
        /// <summary>How many runnable actions this entry represents.</summary>
        public int ActionCount => Buttons.Count > 0 ? Buttons.Count : 1;
        /// <summary>Mod API 35 (<c>ffxu.menu.toggle</c>, lane B422): a checkbox row. Confirm runs it and flips <see cref="Checked"/>.</summary>
        public bool Toggle;
        /// <summary>The checkbox's state (<c>checked</c> when it was registered; the handler's answer after each run).</summary>
        public bool Checked;
    }

    /// <summary>One line of a mod's output box (lane B422): what one of its actions said, and whether it went wrong.</summary>
    public readonly struct ModOutputLine
    {
        public readonly string Text;
        public readonly bool Error;

        public ModOutputLine(string text, bool error) { Text = text ?? ""; Error = error; }
    }

    /// <summary>One filter match (either a single action or one button of a button row).</summary>
    public readonly struct ModActionMatch
    {
        public readonly ModActionGroup Group;
        public readonly ModAction Action;
        public readonly ModActionButton Button;
        public readonly string DisplayLabel;
        public readonly string Description;

        public ModActionMatch(ModActionGroup group, ModAction action, ModActionButton button, string displayLabel, string description)
        {
            Group = group;
            Action = action;
            Button = button;
            DisplayLabel = displayLabel;
            Description = description;
        }

        public Func<string> Run => Button != null ? Button.Run : Action.Run;
        public string ActionLabel => Button != null ? $"{Action.Label}: {Button.Label}" : Action.Label;
    }

    /// <summary>One mod's actions and sections, as the Mods page lists them.</summary>
    public sealed class ModActionGroup
    {
        public string ModId = "", Name = "";
        public readonly List<ModActionSection> Sections = new List<ModActionSection>();
        public readonly List<ModAction> Actions = new List<ModAction>();

        /// <summary>Total runnable actions across plain rows and button rows.</summary>
        public int ActionCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Actions.Count; i++) n += Actions[i].ActionCount;
                return n;
            }
        }

        internal string SectionLabel(string sectionId)
        {
            if (string.IsNullOrEmpty(sectionId)) return "";
            for (int i = 0; i < Sections.Count; i++)
                if (Sections[i].Id == sectionId) return Sections[i].Label;
            return "";
        }

        internal bool IsSectionLocked(string sectionId)
        {
            if (string.IsNullOrEmpty(sectionId)) return false;
            for (int i = 0; i < Sections.Count; i++)
                if (Sections[i].Id == sectionId) return Sections[i].Locked;
            return false;
        }
    }

    /// <summary>
    /// What the Esc menu's Mods page (and Settings › Mods › Mod actions) lists: one group per mod that has actions, in
    /// name order. The loader (the <c>FFXU.Modding</c> assembly) sets them; the page knows nothing else about mods, as
    /// with <see cref="ModsPage"/>. Main thread only. Nothing here runs while the page is shut.
    /// </summary>
    public static class ModActions
    {
        private static readonly List<ModActionGroup> List = new List<ModActionGroup>();
        public static IReadOnlyList<ModActionGroup> Groups => List;
        /// <summary>Goes up when the groups change (an open page rebuilds).</summary>
        public static int Version { get; private set; }
        /// <summary>Every runnable action of every group (each button in a button row counts as one).</summary>
        public static int Count { get; private set; }
        /// <summary>The last action's outcome ("" none), shown under the page's list; <see cref="NoteVersion"/> goes up with it.</summary>
        public static string Note { get; private set; } = "";
        public static int NoteVersion { get; private set; }

        /// <summary>
        /// Lane B422 (the Mods page's output box): the most lines a mod's page keeps, and the most characters a line holds
        /// (a line past that is cut there, marked with "…"; a toast's one row holds 120).
        /// </summary>
        public const int OutputLines = 8, OutputLineLength = 2000;
        private static readonly Dictionary<string, List<ModOutputLine>> Output = new Dictionary<string, List<ModOutputLine>>(StringComparer.Ordinal);
        private static readonly List<string> Dropped = new List<string>();
        private static readonly List<ModOutputLine> NoOutput = new List<ModOutputLine>();
        /// <summary>Goes up when any mod's output changed (an open page draws its box again).</summary>
        public static int OutputVersion { get; private set; }

        /// <summary>Replaces every group; a group with no actions is left out, and so is the output of a mod no longer listed.</summary>
        public static void Set(IEnumerable<ModActionGroup> groups)
        {
            List.Clear();
            Count = 0;
            if (groups != null)
                foreach (var g in groups)
                {
                    if (g == null || g.Actions.Count == 0) continue;
                    List.Add(g);
                    Count += g.ActionCount;
                }
            List.Sort((a, b) =>
            {
                int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.CompareOrdinal(a.ModId, b.ModId);
            });
            if (Output.Count > 0)
            {
                Dropped.Clear();
                foreach (string modId in Output.Keys)
                {
                    bool listed = false;
                    for (int i = 0; i < List.Count; i++) if (List[i].ModId == modId) { listed = true; break; }
                    if (!listed) Dropped.Add(modId);
                }
                foreach (string modId in Dropped) Output.Remove(modId);
                if (Dropped.Count > 0) OutputVersion++;
            }
            Version++;
        }

        /// <summary>Adds a line to mod <paramref name="modId"/>'s output, the newest last, keeping the last <see cref="OutputLines"/>.</summary>
        public static void AddOutput(string modId, string text, bool error)
        {
            if (string.IsNullOrEmpty(modId)) return;
            if (!Output.TryGetValue(modId, out var lines)) Output[modId] = lines = new List<ModOutputLine>(OutputLines);
            lines.Add(new ModOutputLine(Cut(text, OutputLineLength), error));
            if (lines.Count > OutputLines) lines.RemoveRange(0, lines.Count - OutputLines);
            OutputVersion++;
        }

        /// <summary>
        /// Puts <paramref name="text"/> where the line the mod's action just said with <see cref="AddOutput"/> was (one line
        /// for one action: the action said something, then failed; the reason is the fuller line).
        /// </summary>
        public static void ReplaceLastOutput(string modId, string text, bool error)
        {
            if (!string.IsNullOrEmpty(modId) && Output.TryGetValue(modId, out var lines) && lines.Count > 0)
            {
                lines[lines.Count - 1] = new ModOutputLine(Cut(text, OutputLineLength), error);
                OutputVersion++;
            }
            else AddOutput(modId, text, error);
        }

        /// <summary>Mod <paramref name="modId"/>'s output lines, the newest last (empty when it said nothing).</summary>
        public static IReadOnlyList<ModOutputLine> OutputOf(string modId) =>
            !string.IsNullOrEmpty(modId) && Output.TryGetValue(modId, out var lines) ? lines : (IReadOnlyList<ModOutputLine>)NoOutput;

        /// <summary>Empties mod <paramref name="modId"/>'s output (the box's Clear).</summary>
        public static void ClearOutput(string modId)
        {
            if (string.IsNullOrEmpty(modId) || !Output.TryGetValue(modId, out var lines) || lines.Count == 0) return;
            lines.Clear();
            OutputVersion++;
        }

        /// <summary>The first <paramref name="most"/> characters, ending "…" when something was left out (never inside a pair).</summary>
        private static string Cut(string s, int most)
        {
            s ??= "";
            if (s.Length <= most) return s;
            int at = most - 1;
            if (at > 0 && char.IsLowSurrogate(s[at])) at--;
            return s.Substring(0, at) + "…";
        }

        public static void SetNote(string note)
        {
            note ??= "";
            if (note == Note) return;
            Note = note;
            NoteVersion++;
        }

        /// <summary>
        /// The actions whose mod name, section, label or description holds every word of <paramref name="filter"/>
        /// (any case), in group order, into <paramref name="into"/> (cleared first). An empty filter matches nothing.
        /// </summary>
        public static void Filter(IReadOnlyList<ModActionGroup> groups, string filter, List<(ModActionGroup Group, ModAction Action)> into)
        {
            into.Clear();
            if (groups == null || string.IsNullOrWhiteSpace(filter)) return;
            var words = filter.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var g in groups)
                foreach (var a in g.Actions)
                {
                    if (g.IsSectionLocked(a.SectionId)) continue;
                    string sec = g.SectionLabel(a.SectionId);
                    bool all = true;
                    foreach (var w in words)
                        if (!MatchesAction(g, a, sec, w)) { all = false; break; }
                    if (all) into.Add((g, a));
                }
        }

        /// <summary>
        /// Button-aware filter for <see cref="ModActionsView"/>: flattens matching buttons of button rows so each
        /// matching button is directly runnable in the filter list (including items inside collapsed sections).
        /// </summary>
        public static void FilterItems(IReadOnlyList<ModActionGroup> groups, string filter, List<ModActionMatch> into)
        {
            into.Clear();
            if (groups == null || string.IsNullOrWhiteSpace(filter)) return;
            var words = filter.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var g in groups)
                foreach (var a in g.Actions)
                {
                    if (g.IsSectionLocked(a.SectionId)) continue;
                    string sec = g.SectionLabel(a.SectionId);
                    if (a.Buttons.Count == 0)
                    {
                        bool all = true;
                        foreach (var w in words)
                            if (!Has(g.Name, w) && !Has(g.ModId, w) && !Has(sec, w) && !Has(a.Label, w) && !Has(a.Description, w))
                            { all = false; break; }
                        if (all) into.Add(new ModActionMatch(g, a, null, g.Name + "  ›  " + a.Label, a.Description));
                    }
                    else
                    {
                        foreach (var b in a.Buttons)
                        {
                            string desc = string.IsNullOrEmpty(b.Description) ? a.Description : b.Description;
                            bool all = true;
                            foreach (var w in words)
                                if (!Has(g.Name, w) && !Has(g.ModId, w) && !Has(sec, w)
                                    && !Has(a.Label, w) && !Has(a.Description, w)
                                    && !Has(b.Label, w) && !Has(b.Description, w))
                                { all = false; break; }
                            if (all)
                                into.Add(new ModActionMatch(g, a, b, g.Name + "  ›  " + a.Label + ": " + b.Label, desc));
                        }
                    }
                }
        }

        /// <summary>True when <paramref name="filter"/> matches at least one action hidden inside a locked (cheats-off) section.</summary>
        internal static bool HasLockedMatch(IReadOnlyList<ModActionGroup> groups, string filter)
        {
            if (groups == null || string.IsNullOrWhiteSpace(filter)) return false;
            var words = filter.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var g in groups)
                foreach (var a in g.Actions)
                {
                    if (!g.IsSectionLocked(a.SectionId)) continue;
                    string sec = g.SectionLabel(a.SectionId);
                    bool all = true;
                    foreach (var w in words)
                        if (!MatchesAction(g, a, sec, w)) { all = false; break; }
                    if (all) return true;
                }
            return false;
        }

        private static bool MatchesAction(ModActionGroup g, ModAction a, string sec, string w)
        {
            if (Has(g.Name, w) || Has(g.ModId, w) || Has(sec, w) || Has(a.Label, w) || Has(a.Description, w)) return true;
            for (int i = 0; i < a.Buttons.Count; i++)
                if (Has(a.Buttons[i].Label, w) || Has(a.Buttons[i].Description, w)) return true;
            return false;
        }

        private static bool Has(string text, string word) => text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Tests: back to nothing.</summary>
        internal static void ResetForTest()
        {
            List.Clear(); Count = 0; Note = ""; Version++; NoteVersion++;
            Output.Clear(); Dropped.Clear(); OutputVersion++;
        }
    }
}
