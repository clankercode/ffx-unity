// FFXU (lane B44, debug-launcher): the debug launcher's entries, added with one call each.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The debug launcher's entries (<c>~</c>, dev builds). A debug feature adds itself with one call, from anywhere,
    /// before or after the launcher is built, as a row is added to the operations menu:
    /// <code>LauncherEntries.Add("room-map", "Room map", "The room from above, its exits and treasure (M).", open);</code>
    /// (<see cref="Toggle"/> for an on/off feature). An entry may say why it can't open now (<c>canOpen</c>).
    /// An entry is an id (adding one again replaces it), a name, a one-line description and what choosing it does. The
    /// launcher closes before it runs the action, so the feature it opens gets the input.
    /// </summary>
    public static class LauncherEntries
    {
        public sealed class Entry
        {
            public string Id = "", Name = "", Description = "";
            public Action Open = () => { };
            /// <summary>Optional: shown after the name (On/Off for a toggle), or null.</summary>
            public Func<string>? State;
            /// <summary>Optional: why the entry can't open now (shown under the list; the launcher stays), or null/"" when
            /// it can.</summary>
            public Func<string?>? CanOpen;
            /// <summary>A toggle: it runs at once and the launcher stays open showing its new <see cref="State"/>.</summary>
            public bool StaysOpen;
        }

        private static readonly List<Entry> List = new List<Entry>();
        public static IReadOnlyList<Entry> Entries => List;
        /// <summary>Goes up when entries are added or removed (an open launcher rebuilds).</summary>
        public static int Version { get; private set; }

        /// <summary>Adds (or replaces, by <paramref name="id"/>) an entry; entries keep the order they were first added.</summary>
        public static Entry Add(string id, string name, string description, Action open, Func<string?>? canOpen = null)
        {
            var entry = new Entry { Id = id ?? "", Name = name ?? "", Description = description ?? "", Open = open ?? (() => { }), CanOpen = canOpen };
            int at = List.FindIndex(e => e.Id == entry.Id);
            if (at >= 0) List[at] = entry;
            else List.Add(entry);
            Version++;
            return entry;
        }

        /// <summary>An on/off entry: choosing it flips <paramref name="get"/> and the launcher stays open.</summary>
        public static Entry Toggle(string id, string name, string description, Func<bool> get, Action<bool> set)
        {
            var entry = Add(id, name, description, () => set(!get()));
            entry.State = () => get() ? "On" : "Off";
            entry.StaysOpen = true;
            return entry;
        }

        /// <summary>Removes an entry (a feature that goes away, and tests).</summary>
        public static void Remove(string id)
        {
            if (List.RemoveAll(e => e.Id == id) > 0) Version++;
        }

        /// <summary>The entry with <paramref name="id"/>, or null.</summary>
        public static Entry? Find(string id) => List.Find(e => e.Id == id);

        /// <summary>The line the launcher shows for an entry: its name, and its state when it has one.</summary>
        public static string Line(Entry e)
        {
            string state;
            try { state = e.State?.Invoke() ?? ""; }
            catch (Exception) { state = "error"; }
            return state.Length > 0 ? e.Name + "  ·  " + state : e.Name;
        }
    }
}
