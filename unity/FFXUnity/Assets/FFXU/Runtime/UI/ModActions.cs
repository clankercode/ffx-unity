// FFXU (lane B290, mod-actions): the actions mods add to the Esc menu's Mods page, filled by the mod loader.
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI
{
    /// <summary>One action a mod added (<c>ffxu.menu.action</c>, mod API 12).</summary>
    public sealed class ModAction
    {
        public string Id = "", Label = "", Description = "";
        /// <summary>Runs the action now (main thread). Null when it ran, else why not (shown under the list).</summary>
        public Func<string> Run = () => null;
    }

    /// <summary>One mod's actions, as the Mods page lists them.</summary>
    public sealed class ModActionGroup
    {
        public string ModId = "", Name = "";
        public readonly List<ModAction> Actions = new List<ModAction>();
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
        /// <summary>Every action of every group.</summary>
        public static int Count { get; private set; }
        /// <summary>The last action's outcome ("" none), shown under the page's list; <see cref="NoteVersion"/> goes up with it.</summary>
        public static string Note { get; private set; } = "";
        public static int NoteVersion { get; private set; }

        /// <summary>Replaces every group; a group with no actions is left out.</summary>
        public static void Set(IEnumerable<ModActionGroup> groups)
        {
            List.Clear();
            Count = 0;
            if (groups != null)
                foreach (var g in groups)
                {
                    if (g == null || g.Actions.Count == 0) continue;
                    List.Add(g);
                    Count += g.Actions.Count;
                }
            List.Sort((a, b) =>
            {
                int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.CompareOrdinal(a.ModId, b.ModId);
            });
            Version++;
        }

        public static void SetNote(string note)
        {
            note ??= "";
            if (note == Note) return;
            Note = note;
            NoteVersion++;
        }

        /// <summary>
        /// The actions whose mod name, label or description holds every word of <paramref name="filter"/> (any case),
        /// in group order, into <paramref name="into"/> (cleared first). An empty filter matches nothing.
        /// </summary>
        public static void Filter(IReadOnlyList<ModActionGroup> groups, string filter, List<(ModActionGroup Group, ModAction Action)> into)
        {
            into.Clear();
            if (groups == null || string.IsNullOrWhiteSpace(filter)) return;
            var words = filter.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var g in groups)
                foreach (var a in g.Actions)
                {
                    bool all = true;
                    foreach (var w in words)
                        if (!Has(g.Name, w) && !Has(a.Label, w) && !Has(a.Description, w) && !Has(g.ModId, w)) { all = false; break; }
                    if (all) into.Add((g, a));
                }
        }

        private static bool Has(string text, string word) => text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Tests: back to nothing.</summary>
        internal static void ResetForTest() { List.Clear(); Count = 0; Note = ""; Version++; NoteVersion++; }
    }
}
