#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// One file the loading screen lists: a row of <c>ffxu_classic_recent</c> (the native imports), or of the
    /// library's own <see cref="LoadLog"/> (a model's textures read in Unity, kind <c>texture</c>).
    /// </summary>
    [Serializable]
    public sealed class RecentImport
    {
        public long seq;
        public string kind = "", name = "", state = "";

        public bool Finished => state is "done" or "failed";

        /// <summary>The kind as a person reads it: map, map layers, character, weapon, object, motion, texture.</summary>
        public string KindLabel => kind switch
        {
            "texture" => "texture",
            "map" => "map",
            "map2d" => "map layers",
            "chr-motions" => "motion",
            "chr" when name.Length > 0 => name[0] switch
            {
                'c' => "character",
                'm' => "monster",
                'n' => "character",
                's' => "aeon",
                'w' => "weapon",
                'f' => "object",
                'k' => "skeleton",
                _ => "character",
            },
            _ => kind,
        };

        /// <summary>
        /// The game path, short: <c>/map/bsil/bsil02/</c> as <c>map/bsil/bsil02</c>, a model as <c>chr/w041</c>, a
        /// texture without its archive folder and extension (<c>map/bsil/bsil06/tex/15616_19</c>).
        /// </summary>
        public string Path => kind switch
        {
            "map" or "map2d" => name.Trim('/'),
            "texture" => TexturePath(name),
            _ => "chr/" + name,
        };

        private static string TexturePath(string name)
        {
            var path = name.StartsWith("PS3Data/", StringComparison.OrdinalIgnoreCase) ? name.Substring(8) : name;
            return path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - 4) : path;
        }
    }

    [Serializable]
    internal sealed class RecentImports { public RecentImport[] rows = Array.Empty<RecentImport>(); }

    /// <summary>
    /// The library's own reads for the loading screen (Unity's side of a load: a model's textures decoded on the main
    /// thread once the native import is done), as <see cref="RecentImport"/> rows, oldest first. Bounded; main thread.
    /// </summary>
    public sealed class LoadLog
    {
        public const int Kept = 256;
        private readonly List<RecentImport> _rows = new();
        private long _seq;
        public IReadOnlyList<RecentImport> Rows => _rows;
        /// <summary>Counts up with every change (the screen reads the rows again only then).</summary>
        public long Version { get; private set; }

        /// <summary>
        /// Records <paramref name="kind"/> <paramref name="name"/> reaching <paramref name="state"/> (asked, running,
        /// done, failed). A file asked again after it finished (another map's shared texture) is listed anew.
        /// </summary>
        public void Note(string kind, string name, string state)
        {
            Version++;
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                var row = _rows[i];
                if (row.kind != kind || row.name != name) continue;
                if (!row.Finished || state is "done" or "failed") { row.state = state; return; }
                _rows.RemoveAt(i);
                break;
            }
            if (_rows.Count == Kept) _rows.RemoveAt(0);
            _rows.Add(new RecentImport { seq = ++_seq, kind = kind, name = name, state = state });
        }

        /// <summary>Whether <paramref name="kind"/> <paramref name="name"/> is listed from <paramref name="since"/> on.</summary>
        public bool Has(string kind, string name, long since)
        {
            for (int i = _rows.Count - 1; i >= 0 && _rows[i].seq >= since; i--)
                if (_rows[i].kind == kind && _rows[i].name == name) return true;
            return false;
        }

        /// <summary>Whether <paramref name="kind"/> <paramref name="name"/> is listed and not finished.</summary>
        public bool Unfinished(string kind, string name)
        {
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (_rows[i].kind == kind && _rows[i].name == name) return !_rows[i].Finished;
            return false;
        }
    }

    /// <summary>
    /// What "Preparing the next area" lists for one wait: the files not finished, those in progress first (newest
    /// first), then those queued in the order they will be read; then the finished ones newest first. Each group is
    /// cut to what fits, with an "and N more".
    /// </summary>
    public static class LoadingList
    {
        public readonly struct Lists
        {
            public readonly IReadOnlyList<RecentImport> Loading, Loaded;
            public readonly int MoreLoading, MoreLoaded;
            public Lists(IReadOnlyList<RecentImport> loading, int moreLoading, IReadOnlyList<RecentImport> loaded, int moreLoaded)
                => (Loading, MoreLoading, Loaded, MoreLoaded) = (loading, moreLoading, loaded, moreLoaded);
        }

        /// <summary>
        /// Where a wait begins in <paramref name="rows"/> (oldest first): the first row not finished yet, else the
        /// sequence number after the last.
        /// </summary>
        public static long Since(IReadOnlyList<RecentImport> rows)
        {
            for (int i = 0; i < rows.Count; i++) if (!rows[i].Finished) return rows[i].seq;
            return rows.Count == 0 ? 0 : rows[rows.Count - 1].seq + 1;
        }

        /// <param name="rows">The wait's rows, each source oldest first.</param>
        /// <param name="since">Rows before this sequence number belong to earlier waits.</param>
        public static Lists Split(IReadOnlyList<RecentImport> rows, long since, int loadingRoom, int loadedRoom)
        {
            var loading = new List<RecentImport>();
            var loaded = new List<RecentImport>();
            int moreLoading = 0, moreLoaded = 0;
            // in progress, newest first; finished, newest first
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                if (row.seq < since) continue;
                if (row.Finished) { if (loaded.Count < loadedRoom) loaded.Add(row); else moreLoaded++; }
                else if (row.state == "running") { if (loading.Count < loadingRoom) loading.Add(row); else moreLoading++; }
            }
            // then the queue, next first
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.seq < since || row.Finished || row.state == "running") continue;
                if (loading.Count < loadingRoom) loading.Add(row); else moreLoading++;
            }
            return new Lists(loading, moreLoading, loaded, moreLoaded);
        }
    }

    /// <summary>
    /// What the showcase may turn: the weapons and objects (<c>w</c>, <c>f</c>) seen in the latest shown rooms, each
    /// with its name in the game's text when it is a party member's weapon. People, monsters and aeons are not kept
    /// (the brief: a weapon, armour or object). Bounded; the oldest seen drop off.
    /// </summary>
    public sealed class ShowcaseMemory
    {
        public const int Kept = 16;

        public sealed class Entry
        {
            public string Model = "", Name = "";
            public bool Weapon;
            internal long Seen;
        }

        private readonly List<Entry> _entries = new();
        private long _clock;
        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>
        /// Notes a shown room's actors. <paramref name="weaponName"/> (a party member's index to the name of the
        /// weapon they hold) is asked for each weapon whose owner is known, so call this now and then, not per frame.
        /// </summary>
        public void Note(IReadOnlyList<Actor> actors, Func<int, string> weaponName)
        {
            _clock++;
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (actor.Model.Length < 2 || actor.Model[0] is not ('w' or 'f')) continue;
                Entry? entry = null;
                for (int k = 0; k < _entries.Count; k++) if (_entries[k].Model == actor.Model) { entry = _entries[k]; break; }
                if (entry == null)
                {
                    if (_entries.Count == Kept) _entries.Remove(Oldest());
                    _entries.Add(entry = new Entry { Model = actor.Model, Weapon = actor.Model[0] == 'w' });
                }
                // a weapon's name follows its owner's gear (several weapons share a model)
                if (entry.Weapon && Owner(actor, actors) is var owner and >= 0 && weaponName(owner) is { Length: > 0 } name) entry.Name = name;
                entry.Seen = _clock;
            }
        }

        private Entry Oldest()
        {
            var oldest = _entries[0];
            foreach (var e in _entries) if (e.Seen < oldest.Seen) oldest = e;
            return oldest;
        }

        /// <summary>
        /// The model to turn, of those <paramref name="loaded"/> says the library holds: a named weapon, then any
        /// weapon, then an object, each the latest seen; null when none is.
        /// </summary>
        public Entry? Pick(Func<string, bool> loaded)
        {
            Entry? best = null;
            int bestRank = -1;
            foreach (var e in _entries)
            {
                int rank = e.Weapon ? (e.Name.Length > 0 ? 2 : 1) : 0;
                if ((rank > bestRank || rank == bestRank && e.Seen > best!.Seen) && loaded(e.Model)) { best = e; bestRank = rank; }
            }
            return best;
        }

        /// <summary>
        /// The party member whose weapon <paramref name="weapon"/> is: the actor it is bound to is <c>c00N</c>, member
        /// N - 1. -1 when the weapon is not a party member's.
        /// </summary>
        public static int Owner(Actor weapon, IReadOnlyList<Actor> actors)
        {
            if (weapon.Model.Length == 0 || weapon.Model[0] != 'w' || weapon.Parent < 0) return -1;
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (actor.Slot == weapon.Parent && actor.Model.Length == 4 && actor.Model[0] == 'c'
                    && int.TryParse(actor.Model.AsSpan(1), out int number) && number is >= 1 and <= 18)
                    return number - 1;
            }
            return -1;
        }
    }
}
