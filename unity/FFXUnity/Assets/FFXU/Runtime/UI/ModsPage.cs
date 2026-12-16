// FFXU (lane B62, lua-mods; lane B357, mods-ui): the cards and rows of Settings › Mods, filled by the mod loader (FFXU.Modding).
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// What Settings › Mods lists below its own "Lua mods" / "Mod actions" / "Allow cheat mods" controls: one
    /// <see cref="ModCard"/> per mod (checkbox, name, version, optional description, error state, collapsible settings)
    /// and the loader's footer action rows (Reload all mods, Mods folder). The loader (<c>FFXU.Modding</c>) fills them;
    /// the options page draws them and knows nothing else about mods, so the core never depends on the loader.
    /// Read on the main thread only.
    /// </summary>
    public static class ModsPage
    {
        public enum SettingKind : byte { Bool, Choice, Int, List }

        /// <summary>One line of a List setting (lane B485, mod API 42): its text, and whether it is found.</summary>
        public struct ModSettingRow
        {
            public string Text;
            public bool Found;
        }

        /// <summary>
        /// What a List setting's <see cref="ModSetting.ReadList"/> last gave: its lines (<see cref="Rows"/>; empty when
        /// there are none, and then <see cref="Note"/> says why, as the row's own line) and its <see cref="Summary"/>, the
        /// short text at the right of the label ("" for none).
        /// </summary>
        public struct ModSettingList
        {
            public ModSettingRow[] Rows;
            public string Note;
            public string Summary;

            /// <summary>
            /// Review B485: whether this and <paramref name="other"/> show the same lines: the same rows (each its text
            /// and whether it is found), note and summary. The same array and the same strings are told apart at
            /// once, so a reader that gives them again while the lines are the same costs a card nothing.
            /// </summary>
            public bool SameLinesAs(in ModSettingList other)
            {
                if (!ReferenceEquals(Rows, other.Rows))
                {
                    var x = Rows;
                    var y = other.Rows;
                    if (x == null || y == null || x.Length != y.Length) return false;
                    for (int i = 0; i < x.Length; i++)
                        if (x[i].Found != y[i].Found || !string.Equals(x[i].Text, y[i].Text, StringComparison.Ordinal))
                            return false;
                }
                return string.Equals(Note, other.Note, StringComparison.Ordinal)
                    && string.Equals(Summary, other.Summary, StringComparison.Ordinal);
            }
        }

        public sealed class ModSetting
        {
            public string Key = "";
            public string Label = "";
            public string Description = "";
            public SettingKind Kind;
            /// <summary>Choice labels (for Choice) or Off/On labels (for Bool).</summary>
            public string[] Labels = Array.Empty<string>();
            /// <summary>Reads the active choice index (Bool: 0=Off, 1=On; Choice: 0..N-1).</summary>
            public Func<int> ReadIndex = () => 0;
            /// <summary>Applies a chosen index directly.</summary>
            public Action<int> WriteIndex = _ => { };
            /// <summary>Reads the formatted text value (used by Int steppers and tests).</summary>
            public Func<string> ReadText = () => "";
            /// <summary>Steps by -1 or +1.</summary>
            public Action<int> Step = _ => { };
            /// <summary>
            /// Lane B485 (mod API 42), a List row: reads its lines, its note and its summary together. Nothing is chosen on
            /// it, so <see cref="ReadIndex"/>, <see cref="WriteIndex"/> and <see cref="Step"/> are never called.
            /// It is read each time its card is synced. Review B485: the card keeps what it drew while two reads
            /// give the same lines (<see cref="ModSettingList.SameLinesAs"/>): give the same rows and strings again
            /// while the lines are the same, and a sync that changes nothing builds nothing.
            /// </summary>
            public Func<ModSettingList> ReadList;
        }

        public sealed class ModCard
        {
            public string Id = "";
            public string Name = "";
            public string Version = "";
            /// <summary>Lane B487: "by A, B" from mod.toml, or "" for no author.</summary>
            public string By = "";
            public string Description = "";
            /// <summary>True when the mod's checkbox is checked (enabled).</summary>
            public Func<bool> IsEnabled = () => false;
            /// <summary>True when the mod is currently running.</summary>
            public Func<bool> IsRunning = () => false;
            /// <summary>Optional compact status tag on the card header (e.g. file counts or "next start"), or null/"".</summary>
            public Func<string> StatusBadge;
            /// <summary>The mod's last error (cached string), or null/"" when healthy.</summary>
            public Func<string> Error;
            /// <summary>Toggles the mod on/off in place (must not bump <see cref="Version"/>).</summary>
            public Action Toggle = () => { };
            /// <summary>Declared settings for this mod (empty when the mod declares none).</summary>
            public IReadOnlyList<ModSetting> Settings = Array.Empty<ModSetting>();
            /// <summary>Goes up when this card's own metadata or <see cref="Settings"/> list changes in place.</summary>
            public int SettingsRevision;
        }

        public sealed class Row
        {
            public string Name = "";
            /// <summary>The value as shown ("On", "Off", "Error", "Reload", "Open").</summary>
            public Func<string> Read = () => "";
            /// <summary>One step back (-1) or forward (+1); a button takes either.</summary>
            public Action<int> Change = _ => { };
            /// <summary>A line under the row (a mod's last error), or null for none. Return a cached string: it is
            /// read every frame the page is open.</summary>
            public Func<string> Note;
        }

        private static readonly List<ModCard> CardList = new List<ModCard>();
        private static readonly List<Row> FooterList = new List<Row>();
        private static readonly List<Row> List = new List<Row>();

        public static IReadOnlyList<ModCard> Cards => CardList;
        public static IReadOnlyList<Row> FooterRows => FooterList;
        public static IReadOnlyList<Row> Rows => List;

        /// <summary>A line at the top of the page (how many mods, the folder), or "" for none. Cached by the loader.</summary>
        public static string Status { get; private set; } = "";
        /// <summary>Goes up only when the set of mods (or footer rows) changes: the page reconciles cards and animates the difference.</summary>
        public static int Version { get; private set; }
        /// <summary>Goes up when an existing card's state or settings change in place (does NOT bump <see cref="Version"/>).</summary>
        public static int CardStateVersion { get; private set; }

        /// <summary>Replaces the mod cards, footer action rows, and status line (called when the set of mods changes).</summary>
        public static void SetCards(IEnumerable<ModCard> cards, IEnumerable<Row> footerRows, string status)
        {
            CardList.Clear();
            FooterList.Clear();
            List.Clear();
            if (cards != null) CardList.AddRange(cards);
            if (footerRows != null) FooterList.AddRange(footerRows);
            Status = status ?? "";
            Version++;
            CardStateVersion++;
        }

        /// <summary>Notifies an open Mods page that one or more existing cards updated their state or settings in place.</summary>
        public static void NotifyCardStateChanged()
        {
            CardStateVersion++;
        }

        /// <summary>Legacy flat-row setter (kept for older callers and tests).</summary>
        public static void Set(IEnumerable<Row> rows, string status)
        {
            CardList.Clear();
            FooterList.Clear();
            List.Clear();
            if (rows != null) List.AddRange(rows);
            Status = status ?? "";
            Version++;
            CardStateVersion++;
        }

        /// <summary>Only the status line (the cards stay; does NOT bump <see cref="Version"/>).</summary>
        public static void SetStatus(string status)
        {
            if (status == Status) return;
            Status = status ?? "";
            CardStateVersion++;
        }
    }
}
