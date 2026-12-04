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
        /// <summary>Loading: free control in the field or on the world map, or the title (code 1).</summary>
        internal static string LoadReason(int loadAvailability) => loadAvailability switch
        {
            1 => "",
            3 => "Not in battle",
            5 => "Not while the map is changing",
            6 => "The title is not ready yet",
            0 => "Not available yet",
            _ => "Not during a cutscene",
        };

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

        internal static string BeforeLoadingLabel(string name) => SaveLibrary.CleanLabel(SaveLibrary.UndoLabel + name);

        internal static string LoadPrompt(string name, bool keepsProgress, bool unsaved) =>
            keepsProgress ? $"Load {name}? Your current progress is kept as a quick save first."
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
    }
}
