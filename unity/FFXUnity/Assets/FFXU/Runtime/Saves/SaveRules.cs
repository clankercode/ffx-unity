#nullable enable
using System;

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

        /// <summary>Saving: free control in the field or on the world map only (code 1).</summary>
        internal static string SaveReason(int saveAvailability) => saveAvailability switch
        {
            1 => "",
            3 => "Not in battle",
            4 => "Not on the title screen",
            0 => "Not available yet",
            _ => "Not during a cutscene",
        };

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
            internal ActionState Load, Keep, Rename, Pin, Delete, QuickSave, LoadLatest;
        }

        private static string With(string text, string reason) => reason.Length == 0 ? text : $"{text} · {reason}";

        /// <summary>
        /// The rules of addendum 2, item 3. Load and Quick save depend on the place (they carry the reason when off).
        /// Keep as a save is for the autosave and quick saves; Rename for everything but the autosave; Pin for quick
        /// saves; Delete for everything but the autosave. Browsing, keeping, renaming and deleting work everywhere.
        /// With Anywhere saves off (a pure run) Quick save and Keep as a save are not shown; the list and Load stay.
        /// </summary>
        /// <param name="entry">The highlighted save, or null (an empty list, or a row still being read).</param>
        /// <param name="hasQuick">There is a quick save to load.</param>
        internal static PageActions Actions(SaveEntry? entry, bool hasQuick, string loadReason, string saveReason, bool anywhereOn)
        {
            bool whole = entry is { Damaged: false };
            bool autosave = entry is { Stock: true, Id: "0" };
            bool quick = entry is { Stock: false };
            return new PageActions
            {
                Load = new ActionState(With("Load", loadReason), true, whole && loadReason.Length == 0),
                Keep = new ActionState("Keep as a save", anywhereOn, whole && (quick || autosave)),
                Rename = new ActionState("Rename", true, whole && !autosave),
                Pin = new ActionState(entry is { Stock: false, Kept: true } ? "Unpin" : "Pin", true, quick),
                Delete = new ActionState("Delete", true, entry != null && !autosave),
                QuickSave = new ActionState(With("Quick save", saveReason), anywhereOn, saveReason.Length == 0),
                LoadLatest = new ActionState(With("Load the latest quick save", loadReason), true, hasQuick && loadReason.Length == 0),
            };
        }

        /// <summary>Updates the game may run while it is held without that being play: each request made from the
        /// open menu (a save, a load, a parameter change) releases one update, and two seconds of play (60 updates)
        /// make no progress worth a save.</summary>
        internal const long ProgressUpdates = 60;

        /// <summary>Whether the game was played since its last save or load. <paramref name="savedAtUpdate"/> below 0:
        /// nothing was saved or loaded in this session.</summary>
        internal static bool Unsaved(long update, long savedAtUpdate) => savedAtUpdate < 0 || update - savedAtUpdate > ProgressUpdates;

        /// <summary>"Undo a load": a load from the Esc menu first keeps the current progress as a quick save, when
        /// Anywhere saves are on, saving is allowed here and there is progress to keep.</summary>
        internal static bool KeepsProgress(bool anywhereOn, int saveAvailability, bool unsaved) =>
            anywhereOn && saveAvailability == 1 && unsaved;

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

        /// <summary>The quick-save toast and status message ("Quick saved: Q-24").</summary>
        internal static string QuickSavedNotice(SaveEntry entry) =>
            entry.ShortName.Length != 0 ? $"Quick saved: {entry.ShortName}" : "Saved here.";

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

        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved) => LoadPrompt(name, keepsProgress, unsaved, "");

        /// <summary>
        /// The load's question. <paramref name="leaves"/> (lane B148, <see cref="LoadRoute.Leaves"/>): what the load ends
        /// ("this cutscene", "this battle"); there no quick save can be made, so none is promised, and the progress since
        /// the last save is lost.
        /// </summary>
        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved, string leaves) =>
            leaves.Length != 0 ? $"Load {name}? Leaves {leaves}; progress since your last save is lost."
            : keepsProgress ? $"Load {name}? Your current progress is kept as a quick save first."
            : unsaved ? $"Load {name}? Unsaved progress will be lost."
            : $"Load {name}? Nothing has changed since your last save.";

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
