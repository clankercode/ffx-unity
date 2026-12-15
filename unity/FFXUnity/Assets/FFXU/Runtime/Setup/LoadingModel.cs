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

        /// <summary>Whether <paramref name="kind"/> <paramref name="name"/> is listed and not finished.</summary>
        public bool Unfinished(string kind, string name)
        {
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (_rows[i].kind == kind && _rows[i].name == name) return !_rows[i].Finished;
            return false;
        }
    }

    /// <summary>
    /// Which rows of one source belong to a wait: those not finished when it began (a prefetch still importing) and
    /// every row added since. A row finished before the wait is not listed, though the ring keeps it after an
    /// unfinished one (the rings move a row to its new state in place).
    /// </summary>
    public sealed class WaitScope
    {
        private readonly HashSet<long> _open = new();
        private long _next;

        public void Begin(IReadOnlyList<RecentImport> rows)
        {
            _open.Clear();
            _next = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Finished) _open.Add(rows[i].seq);
                _next = Math.Max(_next, rows[i].seq + 1);
            }
        }

        public bool Includes(RecentImport row) => row.seq >= _next || _open.Contains(row.seq);
    }

    /// <summary>
    /// One wait's files from both sources, the native imports and the library's <see cref="LoadLog"/>, oldest change
    /// first. The two number their rows apart, so each row is stamped when the screen first sees it in its state
    /// (read every <see cref="LoadingView"/> refresh, a fifth of a second): "newest first" then holds across both. A
    /// model Unity reads after its native import is listed once, at Unity's state.
    /// </summary>
    public sealed class LoadingWait
    {
        private readonly WaitScope _native = new(), _unity = new();
        private readonly Dictionary<(bool Unity, long Seq), (string State, long Stamp)> _seen = new();
        private readonly HashSet<(string Kind, string Name)> _read = new();
        private readonly List<(long Stamp, RecentImport Row)> _stamped = new();
        private readonly List<RecentImport> _rows = new();
        private long _clock;
        private static readonly Comparison<(long Stamp, RecentImport Row)> ByStamp = (a, b) => a.Stamp.CompareTo(b.Stamp);

        public void Begin(IReadOnlyList<RecentImport> native, IReadOnlyList<RecentImport> unity)
        {
            _native.Begin(native);
            _unity.Begin(unity);
            _seen.Clear();
            _clock = 0;
        }

        /// <summary>The wait's rows now (each source oldest first), oldest change first.</summary>
        public IReadOnlyList<RecentImport> Rows(IReadOnlyList<RecentImport> native, IReadOnlyList<RecentImport> unity)
        {
            _stamped.Clear();
            _read.Clear();
            for (int i = 0; i < unity.Count; i++) if (_unity.Includes(unity[i])) _read.Add((unity[i].kind, unity[i].name));
            // rows first seen together: the native imports before Unity's reads (Unity reads a model once imported)
            for (int i = 0; i < native.Count; i++)
                if (_native.Includes(native[i]) && !_read.Contains((native[i].kind, native[i].name))) Stamp(false, native[i]);
            for (int i = 0; i < unity.Count; i++) if (_unity.Includes(unity[i])) Stamp(true, unity[i]);
            _stamped.Sort(ByStamp);
            _rows.Clear();
            for (int i = 0; i < _stamped.Count; i++) _rows.Add(_stamped[i].Row);
            return _rows;
        }

        private void Stamp(bool unity, RecentImport row)
        {
            var key = (unity, row.seq);
            if (!_seen.TryGetValue(key, out var seen) || seen.State != row.state) _seen[key] = seen = (row.state, ++_clock);
            _stamped.Add((seen.Stamp, row));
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

        /// <param name="rows">The wait's rows, oldest change first (<see cref="LoadingWait.Rows"/>).</param>
        public static Lists Split(IReadOnlyList<RecentImport> rows, int loadingRoom, int loadedRoom)
        {
            var loading = new List<RecentImport>();
            var loaded = new List<RecentImport>();
            int moreLoading = 0, moreLoaded = 0;
            // in progress, newest first; finished, newest first
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                if (row.Finished) { if (loaded.Count < loadedRoom) loaded.Add(row); else moreLoaded++; }
                else if (row.state == "running") { if (loading.Count < loadingRoom) loading.Add(row); else moreLoading++; }
            }
            // then the queue, next first
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Finished || row.state == "running") continue;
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
        public Entry? Pick(Func<string, bool> loaded) => Pick(loaded, null);

        /// <summary>As <see cref="Pick(Func{string, bool})"/>, skipping <paramref name="except"/> (the one already on screen).</summary>
        public Entry? Pick(Func<string, bool> loaded, string? except) => Best(except, loaded, null);

        /// <summary>
        /// As <see cref="Pick(Func{string, bool}, string)"/>, for the models <paramref name="library"/> holds. It takes
        /// the library itself, not a lambda over it: a lambda in a caller's method takes what it uses into a closure,
        /// which C# makes on every call, and <c>LoadingView</c> asks on every frame of the loading screen (176 B a
        /// frame; lane B378).
        /// </summary>
        public Entry? PickHeld(ClassicLibrary library, string? except = null) => Best(except, null, library);

        /// <summary>
        /// The best entry that <paramref name="loaded"/> says the library holds, or that <paramref name="library"/> holds
        /// itself: exactly one of the two is given.
        /// </summary>
        private Entry? Best(string? except, Func<string, bool>? loaded, ClassicLibrary? library)
        {
            Entry? best = null;
            int bestRank = -1;
            foreach (var e in _entries)
            {
                if (except != null && e.Model == except) continue;
                int rank = e.Weapon ? (e.Name.Length > 0 ? 2 : 1) : 0;
                if (rank > bestRank || rank == bestRank && e.Seen > best!.Seen)
                {
                    if (library != null ? library.Held("chr", e.Model) != null : loaded!(e.Model)) { best = e; bestRank = rank; }
                }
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

    /// <summary>
    /// Decides whether <see cref="LoadingScreen"/> should count a wait on the current frame (lane B106).
    /// The loading screen shows only when the player would otherwise look at a frozen or empty world between two
    /// rooms: never while the welcome, a movie, or the battle results screen (including its closing backdrop fade)
    /// covers the screen, and never when returning from a battle arena (<c>/btlmap/</c>) back to the same field room
    /// (<c>/map/</c>) shown before the battle (victory, flee, or a battle-end cutscene in the same room). Real room
    /// changes (a door, a warp, a save load, a story battle leading to a different room, or game over to a cold room)
    /// still wait once no covering screen is up. The return to the pre-battle room is let off only for
    /// <see cref="ReturnGrace"/> of uncovered time: a restore that runs on (a slow import, a room-load hold, a save of
    /// the same room loaded from a battle) counts as a wait after that, so the screen still comes up instead of a
    /// frozen battle frame.
    /// </summary>
    public sealed class LoadingWaitRule
    {
        /// <summary>Uncovered seconds a return to the pre-battle room may take before it counts as a wait.</summary>
        public const double ReturnGrace = 0.5;
        private string _preBattleField = "";
        private double _returnSince = -1;

        /// <summary>The field room remembered from before the current or most recent battle, if any.</summary>
        public string PreBattleField => _preBattleField;

        /// <summary>Clears remembered pre-battle and return-grace state (e.g. when the game stops).</summary>
        public void Reset()
        {
            _preBattleField = "";
            _returnSince = -1;
        }

        public static bool IsBattleLevel(string? level) =>
            !string.IsNullOrEmpty(level) && level.StartsWith("/btlmap/", StringComparison.OrdinalIgnoreCase);

        public static bool IsFieldLevel(string? level) =>
            !string.IsNullOrEmpty(level) && level.StartsWith("/map/", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Evaluates whether the loading screen should wait on this frame and updates the remembered pre-battle field.
        /// </summary>
        public bool ShouldWait(
            string? shownLevel,
            string? targetLevel,
            bool isMapLevel,
            bool inBattle,
            bool resultsCovering,
            bool setupCovering,
            bool movieCovering,
            double now = 0)
        {
            string shown = shownLevel ?? "";
            string target = targetLevel ?? "";
            bool same = shown == target;

            // Remember the field room shown outside battle so returning to that same room never flashes.
            // A battle arena or an active battle never overwrites the remembered pre-battle field.
            if (same && !inBattle && IsFieldLevel(shown))
                _preBattleField = shown;

            if (same || !isMapLevel || setupCovering || movieCovering || resultsCovering)
            {
                _returnSince = -1;
                return false;
            }

            // Returning from a battle arena back to the same field room: victory (even if results closed early at
            // high speed), flee (no results screen), or a battle-end cutscene in the same room. Only for a short
            // uncovered time: a restore that runs on is a real wait.
            if (IsBattleLevel(shown) && IsFieldLevel(target) && _preBattleField.Length > 0 && target == _preBattleField)
            {
                if (_returnSince < 0) _returnSince = now;
                return now - _returnSince >= ReturnGrace;
            }

            _returnSince = -1;
            return true;
        }
    }
}
