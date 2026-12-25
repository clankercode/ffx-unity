#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.Saves
{
    /// <summary>
    /// What the Saves page allows where (lane B14, addendum 2), from the game's own answers: the native
    /// <c>ffxu_save_availability</c> and <c>ffxu_load_availability</c> (see <c>FfxGame.SaveAvailability</c>). An empty
    /// reason means allowed; otherwise the action is shown disabled with the reason. No Unity types: testable.
    /// </summary>
    internal static class SaveRules
    {
        /// <summary>Loading (lane B148, load anywhere): allowed everywhere a load can be made safely: free control, the
        /// title, a cutscene, dialogue, a movie or a menu (the load takes control), a battle (left first) and a map
        /// change (waited out). Refused while the game's own save screen is open, during name entry, a blitzball match,
        /// a battle's game over, or before the game runs.</summary>
        internal static string LoadReason(int loadAvailability) => LoadRoute.Refusal(loadAvailability);

        /// <summary>Saving: free control in the field or on the world map (code 1), or a cutscene in a playable room
        /// (code 7, lane B546), whose save is packed from the live state and loads at the room's entrance. The rest
        /// say what blocks: a battle, the title, a plain movie (<paramref name="movie"/>: its picture is on screen, the
        /// test the load's prompt makes), the game's own save screen, name entry, a blitzball match and a battle's game
        /// over (the loader's own reasons, lane B148), and anything else that owns the screen (a menu, a map change, a
        /// screen fade, a mini-game, the opening): not right now.</summary>
        internal static string SaveReason(int saveAvailability, bool movie = false) => saveAvailability switch
        {
            1 or 7 => "",
            3 => "Not in battle",
            4 => "Not on the title screen",
            0 => "Not available yet",
            2 when movie => "Not during a movie",
            8 or 9 or 10 or 11 => LoadRoute.Refusal(saveAvailability),
            _ => "Not right now",
        };

        /// <summary>Whether a save can be made here: F6, F12's Save now, the Saves page's Quick save and the Quit page's
        /// "Quick save and quit" all ask this rule.</summary>
        internal static bool CanSave(int saveAvailability, bool movie = false) => SaveReason(saveAvailability, movie).Length == 0;

        /// <summary>"Loading is off here: not in battle."</summary>
        internal static string Refusal(string what, string reason) =>
            reason.Length == 0 ? "" : $"{what} is off here: {char.ToLowerInvariant(reason[0])}{reason.Substring(1)}.";

        /// <summary>One button of the Saves page.</summary>
        internal struct ActionState
        {
            internal string Text;
            internal bool Shown, Enabled;
            internal ActionState(string text, bool shown, bool enabled) { Text = text; Shown = shown; Enabled = enabled; }
        }

        /// <summary>The Saves page's buttons for the highlighted save and the place the player is in.</summary>
        internal struct PageActions
        {
            internal ActionState Load, Keep, Rename, Pin, Delete, QuickSave, LoadLatest, Note;
        }

        private static string With(string text, string reason) => reason.Length == 0 ? text : $"{text} · {reason}";

        /// <summary>
        /// The rules of addendum 2, item 3. Load and Quick save depend on the place (they carry the reason when off).
        /// Keep as a save is for the autosave and quick saves; Rename for everything but the autosave; Pin for quick
        /// saves; Delete for everything but the autosave. Browsing, keeping, renaming and deleting work everywhere.
        /// With Anywhere saves off (a pure run) Quick save and Keep as a save are not shown; the list and Load stay.
        /// A note (lane B473) is for everything but the autosave and a damaged slot, as a name is. A quick save with
        /// a note is pinned by it: Pin then reads "Pinned" and waits until the note is cleared.
        /// </summary>
        /// <param name="entry">The highlighted save, or null (an empty list, or a row still being read).</param>
        /// <param name="hasQuick">There is a quick save to load.</param>
        internal static PageActions Actions(SaveEntry? entry, bool hasQuick, string loadReason, string saveReason, bool anywhereOn)
        {
            bool whole = entry is { Damaged: false };
            bool autosave = entry is { Stock: true, Id: "0" };
            bool quick = entry is { Stock: false };
            bool noted = entry != null && entry.Note.Length > 0;
            return new PageActions
            {
                Load = new ActionState(With("Load", loadReason), true, whole && loadReason.Length == 0),
                Keep = new ActionState("Keep as a save", anywhereOn, whole && (quick || autosave)),
                Rename = new ActionState("Rename", true, whole && !autosave),
                Pin = new ActionState(!quick ? "Pin" : noted ? "Pinned" : entry!.Kept ? "Unpin" : "Pin", true, quick && !noted),
                Delete = new ActionState("Delete", true, entry != null && !autosave),
                QuickSave = new ActionState(With("Quick save", saveReason), anywhereOn, saveReason.Length == 0),
                LoadLatest = new ActionState(With("Load the latest quick save", loadReason), true, hasQuick && loadReason.Length == 0),
                Note = new ActionState(noted ? "Edit note" : "Note", true, whole && !autosave),
            };
        }

        /// <summary>How a save is named in its note's question: "Q-23" for a quick save with a number, else its
        /// label ("Save 4", or the name the player gave).</summary>
        private static string NoteName(SaveEntry entry) => entry.ShortName.Length != 0 ? entry.ShortName : entry.Label;

        /// <summary>
        /// The note box's question (lane B473). The first note says what a note does; an empty box later clears it,
        /// and the question says what becomes of the save's pin then.
        /// </summary>
        internal static string NotePrompt(SaveEntry entry)
        {
            string name = NoteName(entry);
            if (entry.Note.Length == 0)
                return entry.Stock ? $"A note for {name}? It is shown under the name."
                    : $"A note for {name}? It is shown under the name, and a save with a note never rotates out.";
            if (entry.Stock) return $"Change the note on {name}? An empty box clears it.";
            return entry.Kept
                ? $"Change the note on {name}? An empty box clears it; the save stays pinned."
                : $"Change the note on {name}? An empty box clears it; the save then rotates again unless you pin it.";
        }

        /// <summary>The status line once a note was saved or cleared: what became of the save. It names the save by
        /// its own number ("Q-23", "Save 4"), never by a name the player typed: the status line takes rich text.</summary>
        internal static string NoteNotice(SaveEntry entry, bool cleared)
        {
            string name = entry.ShortName.Length != 0 ? entry.ShortName : entry.Stock ? (entry.Id == "0" ? "Autosave" : "Save " + entry.Id) : "This save";
            if (cleared)
                return entry.Stock ? $"{name}: note removed."
                    : entry.Kept ? $"{name}: note removed. It stays pinned."
                    : $"{name}: note removed. It rotates again unless you pin it.";
            return entry.Stock ? $"{name}: noted." : $"{name}: noted. It never rotates out.";
        }

        /// <summary>Updates the game may run while it is held without that being play: each request made from the
        /// open menu (a save, a load, a parameter change) releases one update, and two seconds of play (60 updates)
        /// make no progress worth a save.</summary>
        internal const long ProgressUpdates = 60;

        /// <summary>Whether the game was played since its last save or load. <paramref name="savedAtUpdate"/> below 0:
        /// nothing was saved or loaded in this session.</summary>
        internal static bool Unsaved(long update, long savedAtUpdate) => savedAtUpdate < 0 || update - savedAtUpdate > ProgressUpdates;

        /// <summary>"Undo a load": a load from the Esc menu first keeps the current progress as a quick save, when
        /// Anywhere saves are on, saving is allowed here and there is progress to keep. Not while the save is
        /// <paramref name="borrowed"/> (lane B601): the live block is another player's, and the refused save would
        /// refuse the load.</summary>
        internal static bool KeepsProgress(bool anywhereOn, int saveAvailability, bool unsaved, bool borrowed = false) =>
            anywhereOn && saveAvailability == 1 && unsaved && !borrowed;

        /// <summary>Whether a quick save has a label other than the default "Quick save" (renamed or "Before loading …").</summary>
        internal static bool HasQuickLabel(SaveEntry entry) =>
            !entry.Stock && !string.IsNullOrEmpty(entry.Label) && entry.Label != SaveLibrary.QuickLabel;

        /// <summary>How a save is named in dialogs and prompts: "Q-23", "Q-23 (Before the trial)", "Save 2", "Before Sin",
        /// or "Quick save" for a legacy quick save with no sequence.</summary>
        internal static string DisplayName(SaveEntry entry)
        {
            if (entry.ShortName.Length != 0)
                return HasQuickLabel(entry) ? $"{entry.ShortName} ({entry.Label})" : entry.ShortName;
            return entry.Label;
        }

        /// <summary>The row heading in the save list: for quick saves with a Q number, "Q-23  ·  &lt;label or place&gt;";
        /// otherwise "&lt;label&gt;  ·  &lt;place&gt;".</summary>
        internal static string RowHeading(SaveEntry entry, string location)
        {
            if (entry.Damaged) return $"{DisplayName(entry)}  ·  Damaged";
            if (entry.ShortName.Length != 0)
                return HasQuickLabel(entry) ? $"{entry.ShortName}  ·  {entry.Label}" : $"{entry.ShortName}  ·  {location}";
            return $"{entry.Label}  ·  {location}";
        }

        /// <summary>The row subtitle's save-kind prefix: "Save N  ·  " for a named numbered save, "Quick save  ·  " only
        /// for a legacy quick save that has a custom label and no Q number; empty when the heading already has the Q number.</summary>
        internal static string RowKindPrefix(SaveEntry entry)
        {
            if (entry.Stock) return entry.Named ? $"Save {entry.Id}  ·  " : "";
            if (entry.ShortName.Length != 0) return "";
            return entry.Label != SaveLibrary.QuickLabel ? "Quick save  ·  " : "";
        }

        /// <summary>The details pane's save kind: "Anywhere quick save Q-23", "Classic autosave", "Anywhere save 2".</summary>
        internal static string DetailKind(SaveEntry entry)
        {
            string book = entry.Classic ? "Classic" : "Anywhere";
            if (!entry.Stock) return entry.ShortName.Length != 0 ? $"{book} quick save {entry.ShortName}" : $"{book} quick save";
            return entry.Id == "0" ? $"{book} autosave" : $"{book} save {entry.Id}";
        }

        /// <summary>The details pane's note under the save (lane B546): a save made in a cutscene says so and where it
        /// loads; any other Anywhere save loads at the room's entrance; a Classic save has no note.</summary>
        internal static string DetailNote(SaveEntry entry) => entry.Classic ? ""
            : entry.MadeInScene ? "Made in a cutscene: it loads at the room’s entrance, where the scene starts over."
            : "Loads at the room’s entrance.";

        /// <summary>What the details pane says about where the save loads (lane B546): <see cref="DetailNote"/>.</summary>
        internal const string SceneNote = "The save resumes at the room’s entrance.";

        /// <summary>Whether a save's metadata (the native pack's JSON, kept verbatim) says it was made in a cutscene
        /// (<c>"scene":true</c>, lane B546). Read by hand: one key, no parser, and a save from before the lane has no
        /// such key.</summary>
        internal static bool MadeInScene(string metadata)
        {
            if (string.IsNullOrEmpty(metadata)) return false;
            int i = metadata.IndexOf("\"scene\"", StringComparison.Ordinal);
            if (i < 0) return false;
            for (i += 7; i < metadata.Length && (metadata[i] == ' ' || metadata[i] == '\t'); i++) { }
            if (i >= metadata.Length || metadata[i] != ':') return false;
            for (i++; i < metadata.Length && (metadata[i] == ' ' || metadata[i] == '\t'); i++) { }
            return i < metadata.Length && string.CompareOrdinal(metadata, i, "true", 0, 4) == 0;
        }

        /// <summary>The quick-save toast and status message ("Quick saved: Q-24"). A save made in a cutscene says where
        /// it loads (lane B546).</summary>
        internal static string QuickSavedNotice(SaveEntry entry)
        {
            string notice = entry.ShortName.Length != 0 ? $"Quick saved: {entry.ShortName}" : "Saved here.";
            return entry.MadeInScene ? $"{notice}  ·  {SceneNote}" : notice;
        }

        /// <summary>How a save is named inside a load confirmation prompt.</summary>
        internal static string PromptName(SaveEntry entry)
        {
            if (entry is { Stock: true, Id: "0" }) return "the autosave";
            if (entry.ShortName.Length != 0) return DisplayName(entry);
            return entry.Label == SaveLibrary.QuickLabel ? "this quick save" : $"“{entry.Label}”";
        }

        internal static string BeforeLoadingLabel(string name) => SaveLibrary.CleanLabel(SaveLibrary.UndoLabel + name);

        internal static string BeforeLoadingLabel(SaveEntry entry)
        {
            string target = entry.ShortName.Length != 0
                ? (entry.undo || !HasQuickLabel(entry) ? entry.ShortName : DisplayName(entry))
                : entry.Label;
            return BeforeLoadingLabel(target);
        }

        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved) => LoadPrompt(name, keepsProgress, unsaved, "", false);

        internal const string NoChangesNote = "Nothing has changed since your last save.";

        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved, string leaves) => LoadPrompt(name, keepsProgress, unsaved, leaves, false);

        /// <summary>
        /// The load's question. <paramref name="leaves"/> (lane B148, <see cref="LoadRoute.Leaves"/>): what the load ends
        /// ("this cutscene", "this battle"); there no quick save can be made, so none is promised, and the progress since
        /// the last save is lost. <paramref name="scene"/> (lane B546): the save was made in a cutscene, so it resumes at
        /// the room's entrance; the question ends by saying so.
        /// </summary>
        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved, string leaves, bool scene)
        {
            string question = leaves.Length != 0 ? $"Load {name}? Leaves {leaves}; progress since your last save is lost."
                : keepsProgress ? $"Load {name}? Your current progress is kept as a quick save first."
                : unsaved ? $"Load {name}? Unsaved progress will be lost."
                : $"Load {name}? {NoChangesNote}";
            return scene ? $"{question} {SceneNote}" : question;
        }

        /// <summary>Splits a confirmation prompt into its heading question and smaller note line (lane B390).</summary>
        internal static (string Heading, string Note) SplitPrompt(string text)
        {
            if (string.IsNullOrEmpty(text)) return ("", "");
            int sep = text.LastIndexOf("? ", StringComparison.Ordinal);
            if (sep < 0) return (text, "");
            return (text.Substring(0, sep + 1), text.Substring(sep + 2).Trim());
        }

        /// <summary>Whether double-clicking a save row loads at once with no popup (lane B390): title screen Load, or
        /// a Saves-page load whose prompt note says there is no unsaved progress (a save made in a cutscene adds where
        /// it resumes, lane B546). Never true on the Save screen.</summary>
        internal static bool InstantDoubleClickLoad(bool menuMode, bool saving, string prompt)
        {
            if (saving) return false;
            if (!menuMode) return true;
            if (string.IsNullOrEmpty(prompt)) return false;
            var (_, note) = SplitPrompt(prompt);
            return note.StartsWith(NoChangesNote, StringComparison.OrdinalIgnoreCase)
                || note.IndexOf("no unsaved progress", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The "kind" of a load: the game then stands where a save does, but nothing was saved.</summary>
        internal const string LoadedKind = "loaded";

        /// <summary>The Saves page's quiet line, in game time: "Last saved 12 min ago (quick save)". The kinds are
        /// "autosave", "quick save", "sphere save" and "save" (one made or kept by FFXU); after a load with no save
        /// since, the line counts from the load.</summary>
        internal static string LastSaved(long playSeconds, long savedAtPlay, string kind)
        {
            if (savedAtPlay < 0 || playSeconds < 0) return "Not saved yet in this session";
            long minutes = Math.Max(0, playSeconds - savedAtPlay) / 60;
            string ago = minutes == 0 ? "less than a minute ago" : minutes < 60 ? $"{minutes} min ago" : $"{minutes / 60} h {minutes % 60} min ago";
            return kind == LoadedKind ? $"Loaded a save {ago}, not saved since" : $"Last saved {ago} ({kind})";
        }

        internal const string AutosaveKind = "autosave";

        /// <summary>
        /// One order for every save list (lane B187, the owner, 2026-12-10: "older quicksaves appear above newer slot
        /// saves"): newest first by the time the save was written, quick saves and numbered saves (the autosave
        /// included) mixed. Ties: a quick save before a numbered save, quick saves by their Q number (higher first),
        /// numbered saves by their slot (higher first), so the order never depends on the input's order.
        /// Returns rows: <c>~q</c> (below 0) for <paramref name="quick"/>[q], <c>i</c> for <paramref name="slots"/>[i].
        /// </summary>
        internal static List<int> NewestFirst(IReadOnlyList<SaveEntry> quick, IReadOnlyList<(int Slot, long Ticks)> slots)
        {
            var rows = new List<int>(quick.Count + slots.Count);
            var ticks = new long[quick.Count];
            for (int q = 0; q < quick.Count; q++) { ticks[q] = SaveLibrary.SavedTicks(quick[q]); rows.Add(~q); }
            for (int i = 0; i < slots.Count; i++) rows.Add(i);
            rows.Sort((a, b) =>
            {
                long ta = a < 0 ? ticks[~a] : slots[a].Ticks, tb = b < 0 ? ticks[~b] : slots[b].Ticks;
                if (ta != tb) return tb.CompareTo(ta);
                if ((a < 0) != (b < 0)) return a < 0 ? -1 : 1;
                if (a < 0)
                {
                    var qa = quick[~a]; var qb = quick[~b];
                    if (qa.sequence != qb.sequence) return qb.sequence.CompareTo(qa.sequence);
                    return string.CompareOrdinal(qb.id, qa.id);
                }
                return slots[b].Slot.CompareTo(slots[a].Slot);
            });
            return rows;
        }

        /// <summary>
        /// The book a numbered save (a save sphere, F12's Save now) writes to (lane B187). The save screen lets the player
        /// pick either book whatever the last load was (the owner, 2026-12-10: "once i load a save from 'Anywhere', I
        /// can't choose to save it as a classic save anymore, even from a save sphere"); it opens on the book the game
        /// is in. An overwrite always keeps the overwritten save's own book (<paramref name="overwriteClassic"/>);
        /// otherwise <paramref name="chosen"/> is the tab picked on screen (true Classic), or null for none (F12).
        /// </summary>
        internal static bool NumberedSaveClassic(bool anywhereActive, bool? chosen, bool? overwriteClassic = null) =>
            overwriteClassic ?? chosen ?? !anywhereActive;
    }

    /// <summary>
    /// When the game was last saved or loaded in this session (the Saves page's "Last saved" line, and whether a load
    /// first keeps the progress). Fed once a frame by <see cref="Tick"/> with the game's update count and play time.
    /// The autosave counts for the line but never as kept progress: the room a load enters writes the autosave
    /// again, so it is no copy of the progress a load would throw away.
    /// </summary>
    internal sealed class SaveProgress
    {
        // a load is on its way: 1 asked, 2 the game left the place it was in; it counts as kept once the player has
        // control again (the updates of the map load are not play)
        private int _loadStage;
        private long _loadAtUpdate, _keptAtUpdate = -1;
        private bool _savedSinceLoad;
        internal long Update { get; private set; }
        internal long Play { get; private set; } = -1;
        internal long SavedAtPlay { get; private set; } = -1;
        internal string Kind { get; private set; } = "";
        /// <summary>Changes with every save or load recorded (a cache of the "Last saved" line checks it).</summary>
        internal int Changes { get; private set; }
        /// <summary>Whether the game was played since its last save that a load would not overwrite, or its last load.</summary>
        internal bool Unsaved => _loadStage == 0 && SaveRules.Unsaved(Update, _keptAtUpdate);

        /// <summary>One frame: the game's update count, its play time (below 0: unknown) and whether the player has
        /// control in a settled place.</summary>
        internal void Tick(long update, long play, bool control)
        {
            Update = update;
            if (play >= 0) Play = play;
            if (_loadStage == 1 && (!control || Update - _loadAtUpdate > 150)) _loadStage = 2;
            else if (_loadStage == 2 && control)
            {
                // the loaded save stands where it was: nothing is unsaved until the game is played
                _loadStage = 0;
                _keptAtUpdate = Update;
                if (!_savedSinceLoad) Saved(SaveRules.LoadedKind, -1);
            }
        }

        /// <summary>A save was written (or a load ended): its kind and the play time it holds (below 0: now).</summary>
        internal void Saved(string kind, long playSeconds)
        {
            Kind = kind;
            ++Changes;
            _savedSinceLoad |= kind != SaveRules.LoadedKind;
            SavedAtPlay = playSeconds >= 0 ? playSeconds : Play;
            if (kind != SaveRules.AutosaveKind) _keptAtUpdate = Update;
        }

        internal void LoadQueued() { _loadStage = 1; _loadAtUpdate = Update; _savedSinceLoad = false; }
    }
}
