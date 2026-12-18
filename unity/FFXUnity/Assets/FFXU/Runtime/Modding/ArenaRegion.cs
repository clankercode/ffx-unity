// FFXU (lane B473, mods-requests-2): mod API 41 — the arena fiends of the region the room lies in. A room's region
// comes from its random encounters (the battle fields the enemy editor reads from the game folder) and from the
// arena's own list (the running game's, once a save is loaded): the Area Conquest area holding most of the room's
// own capturable fiends (lane B506's vote), with every row of that area. The encounters are asked for by the
// map number the game's own encounter lookup rolls by — the later map in g_SaveData, read through
// FfxGame.EncounterMaps — never the room's event map number, a different numbering (lane B535's
// mcfr04: event map 221 keys a woods field the game never rolls there; its jump map 312 is the one it does).
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.UI.Arena;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// The region of a room, as pure functions over what the game gives: the enemy editor's JSON of a map's battle
    /// fields (lane B134's reads) and the arena list (lane B289's table). Nothing here touches the game.
    /// </summary>
    public static class ArenaRegion
    {
        private static readonly int[] None = new int[0];

        /// <summary>The battle fields a map's random encounters roll (<c>current_fields</c> of the fields list), in the
        /// game's order; empty when the JSON does not say.</summary>
        public static int[] CurrentFields(string? fieldsJson)
        {
            try
            {
                if (fieldsJson is null || JObject.Parse(fieldsJson)["current_fields"] is not JArray fields) return None;
                var r = new List<int>(fields.Count);
                foreach (JToken? f in fields) r.Add((int)Number(f));
                return r.ToArray();
            }
            catch (Exception e) when (Bad(e)) { return None; }
        }

        /// <summary>
        /// The battle fields of the room <paramref name="level"/> names, from the whole btl.bin table (lane B506).
        /// btl.bin keys its field rows by the PS2 field name — e.g. <c>mihn00</c>, the front of Mi'ihen Highroad's
        /// level name <c>mihn0000</c> — and its own <c>map</c> bytes are a different numbering than the game's room
        /// ids, so the room is found by name front, never by the map byte. A level that names no row (a town, an
        /// unknown name) or an empty level falls back to <see cref="CurrentFields"/>; empty when the JSON does not say.
        /// </summary>
        public static int[] LevelFields(string? fieldsJson, string? level)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(level)) return CurrentFields(fieldsJson);
                if (fieldsJson is null || JObject.Parse(fieldsJson)["rows"] is not JArray rows) return None;
                // the level name's front, as btl.bin stores it (lowercase ASCII, sometimes shorter than the level);
                // the name carries trailing separators ('/map/mihn/mihn05/'), so they go before the split
                string name = level.Trim().TrimEnd(PathSeparators);
                int slash = name.LastIndexOfAny(PathSeparators);
                if (slash >= 0) name = name.Substring(slash + 1);
                var found = new List<int>();
                foreach (JToken? t in rows)
                {
                    if (t is not JObject row || !(row["name"] is JValue n) || n.Type != JTokenType.String) continue;
                    string field = (n.Value as string ?? "").Trim();
                    if (field.Length == 0 || field.Length > name.Length) continue;
                    if (!name.StartsWith(field, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!(row["id"] is JValue i) || i.Type != JTokenType.Integer) continue;
                    found.Add((int)Number(i));
                }
                if (found.Count > 0) return found.ToArray();
                return CurrentFields(fieldsJson);
            }
            catch (Exception e) when (Bad(e)) { return None; }
        }

        /// <summary>
        /// The battle fields of one map number: every btl.bin row whose own <c>map</c> byte is it (the real game's
        /// numbering, the one the encounter lookup rolls by), in the table's order; empty when the JSON does not say.
        /// This is the read the living game asks for (review B506): the level-name match cannot see rooms the game
        /// rolls from a neighbour's field (mcfr04 rolls mcfr02's field 312), while the jump map is literally the
        /// number the game looks its encounters up by, so a room with encounters always finds its field.
        /// </summary>
        public static int[] MapFields(string? fieldsJson, int map)
        {
            try
            {
                if (fieldsJson is null || JObject.Parse(fieldsJson)["rows"] is not JArray rows) return None;
                var found = new List<int>();
                foreach (JToken? t in rows)
                {
                    if (t is not JObject row || !(row["map"] is JValue m) || m.Type != JTokenType.Integer) continue;
                    if ((int)Number(m) != map) continue;
                    if (!(row["id"] is JValue i) || i.Type != JTokenType.Integer) continue;
                    found.Add((int)Number(i));
                }
                return found.ToArray();
            }
            catch (Exception e) when (Bad(e)) { return None; }
        }

        /// <summary>Directory separators of the level names (the same characters <c>Path</c> splits on).</summary>
        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>
        /// The monsters (their numbers in the kernel's list) a field's random encounters can hold: every monster of
        /// every formation that has a weight, in every group that has a rate, each once and ascending; empty when the
        /// JSON does not say.
        /// </summary>
        public static int[] FieldMonsters(string? fieldJson)
        {
            try
            {
                if (fieldJson is null || JObject.Parse(fieldJson)["groups"] is not JArray groups) return None;
                var r = new SortedSet<int>();
                foreach (JToken? g in groups)
                {
                    if (g is not JObject group || Number(group["rate"]) <= 0 || group["formations"] is not JArray formations) continue;
                    foreach (JToken? f in formations)
                    {
                        if (f is not JObject formation || Number(formation["weight"]) <= 0 || formation["monsters"] is not JArray monsters) continue;
                        // a formation slot can be empty (id null); a monster's id is 0x1000 | its number
                        foreach (JToken? m in monsters)
                        {
                            if (!(m is JObject monster) || !(monster["id"] is JValue id) || id.Type == JTokenType.Null) continue;
                            long number = Number(id) & 0xfff;
                            if (number > 0) r.Add((int)number);
                        }
                    }
                }
                var found = new int[r.Count];
                r.CopyTo(found);
                return found;
            }
            catch (Exception e) when (Bad(e)) { return None; }
        }

        /// <summary>
        /// The region of a room whose random encounters hold <paramref name="roomMonsters"/>: the Area Conquest area
        /// holding the most of the room's own capturable fiends (strict majority; the game attributes every capture
        /// to the fiend's own row, so a straggler of another area must not name the room), and the arena rows of that
        /// area in the list's order. True with area 0 and no rows when none of the room's monsters is an arena fiend
        /// (a town, a boss room); false while the arena's list was not read.
        /// </summary>
        public static bool Resolve(IList<int>? roomMonsters, IList<int>? arenaMonsters, IList<int>? arenaAreas, out int area, out int[] rows)
        {
            var found = new List<int>();
            bool known = ResolveInto(roomMonsters, arenaMonsters, arenaAreas, found, out area);
            rows = found.ToArray();
            return known;
        }

        /// <summary><see cref="Resolve"/> into a list that is cleared first (the tracker's, so a game update allocates nothing).</summary>
        public static bool ResolveInto(IList<int>? roomMonsters, IList<int>? arenaMonsters, IList<int>? arenaAreas, List<int> rows, out int area)
        {
            rows.Clear();
            area = 0;
            if (arenaMonsters == null || arenaAreas == null) return false;
            int n = Math.Min(arenaMonsters.Count, arenaAreas.Count);
            // Each fiend votes its own row's area; the room is named by the strict
            // majority (earlier row wins an exact tie, which the census keeps
            // impossible). A room may roll a straggler of another area — Mi'ihen's
            // mihn04 rolls the Thunder Plains Thunder Flan — and the first row's
            // area would have let that straggler name the whole room (the Lake
            // Macalania agency report's failure class).
            Span<int> votes = stackalloc int[ArenaCapturesState.AreaOriginal];
            bool any = false;
            if (roomMonsters != null)
                for (int row = 0; row < n; row++)
                {
                    int id = arenaMonsters[row], a = arenaAreas[row];
                    if (id <= 0 || a <= 0 || a >= ArenaCapturesState.AreaOriginal) continue; // no fiend, or a creation's area
                    for (int i = 0; i < roomMonsters.Count; i++)
                        if (roomMonsters[i] == id)
                        {
                            votes[a]++;
                            if (votes[a] > votes[area]) area = a;
                            any = true;
                            break;
                        }
                }
            if (!any) return true;
            for (int row = 0; row < n; row++)
                if (arenaAreas[row] == area) rows.Add(row);
            return true;
        }

        /// <summary>
        /// Copies the arena list's own monster per row into the state (the row's place in the list is its number);
        /// true when a row changed, or when the list was not known before (then <see cref="ModState.ArenaMonstersVersion"/>
        /// moved).
        /// </summary>
        public static bool ReadArenaList(ModState state, ArenaCapturesState list)
        {
            var monsters = state.ArenaMonsters;
            bool changed = !state.ArenaMonstersKnown && list.EntryCount > 0;
            for (int i = 0; i < list.EntryCount && i < list.Entries.Length; i++)
            {
                ArenaMonsterEntry e = list.Entries[i];
                if (e.Index >= monsters.Length) continue;
                int id = e.MonsterId & 0xfff;
                if (monsters[e.Index] == id) continue;
                monsters[e.Index] = id;
                changed = true;
            }
            if (list.EntryCount > 0) state.ArenaMonstersKnown = true;
            if (changed) state.ArenaMonstersVersion++;
            return changed;
        }

        /// <summary>A JSON value as a whole number (0 when it is not one): a count, a rate, a weight, an id.</summary>
        private static long Number(JToken? t)
        {
            if (!(t is JValue v)) return 0;
            if (v.Type == JTokenType.Integer) return (long)v;
            return v.Type == JTokenType.Float ? (long)(double)v : 0;
        }

        private static bool Bad(Exception e) => e is JsonException || e is OverflowException || e is FormatException || e is InvalidCastException;

        /// <summary>
        /// API 50 (lane B506): the Monster Arena keeper screens' area labels bound to capture rows — the name the
        /// keeper's own screen shows for each Area Conquest area it lists, with the arena list rows its screen
        /// carries. A label is always one of the game's ten listed areas; the three whose grid cells open no
        /// screen (the game's ids 11, 13 and 14) come in <see cref="Areas"/> (lane B537).
        /// </summary>
        public sealed class ArenaAreaHelp
        {
            /// <summary>The keeper menu's title, as the help project spells it ("Monster Arena").</summary>
            public string Title = "";
            /// <summary>One area label per keeper screen, in the keeper's own order.</summary>
            public readonly List<AreaLabel> Labels = new List<AreaLabel>();
            /// <summary>
            /// Lane B537: the areas no keeper screen lists, each with the game's own name the room census gives it
            /// (its keeper grid cell's word where one names the same place, else the save screen's place name).
            /// </summary>
            public readonly List<AreaName> Areas = new List<AreaName>();

            public sealed class AreaLabel
            {
                /// <summary>The area's name on the keeper's screen.</summary>
                public string Name = "";
                /// <summary>The arena list rows the keeper's screen lists for this area.</summary>
                public int[] Rosters = new int[0];
            }

            public sealed class AreaName
            {
                /// <summary>The Area Conquest area id (2..14).</summary>
                public int Area;
                /// <summary>The area's name in the player's language.</summary>
                public string Name = "";
            }
        }

        /// <summary>
        /// API 50 (lane B506): joins the keeper screens' labels into <paramref name="areaNames"/> (by Area Conquest
        /// area id) through the arena list's own areas: a label names the area its roster rows live in, and the
        /// native tests prove every label's rows agree on one. The room census's names (lane B537,
        /// <see cref="ArenaAreaHelp.Areas"/>) go in first: a keeper label below always wins its own area, and the
        /// census names follow a language change like the labels do. Pure and allocation-free; true when a name
        /// changed, and false when the same help is joined again. Rows the list has not read have area 0 and are
        /// skipped, as are labels the help gives without rows.
        /// </summary>
        public static bool JoinAreaNames(IList<int>? arenaAreas, ArenaAreaHelp? help, string[] areaNames)
        {
            if (arenaAreas == null || help == null) return false;
            bool changed = false;
            foreach (ArenaAreaHelp.AreaName named in help.Areas)
            {
                int namedArea = named.Area;
                if (namedArea <= 0 || namedArea >= areaNames.Length || named.Name.Length == 0) continue;
                // A keeper label owns its area: a census name for it is never written, so joining twice does
                // not flip the label's name away and back.
                if (Labelled(arenaAreas, help, namedArea, areaNames.Length)) continue;
                if (areaNames[namedArea] == named.Name) continue;
                areaNames[namedArea] = named.Name;
                changed = true;
            }
            foreach (ArenaAreaHelp.AreaLabel label in help.Labels)
            {
                int area = 0;
                foreach (int row in label.Rosters)
                {
                    if (row < 0 || row >= arenaAreas.Count) continue;
                    int a = arenaAreas[row];
                    if (a > 0 && a < areaNames.Length) { area = a; break; }
                }
                if (area <= 0 || label.Name.Length == 0 || areaNames[area] == label.Name) continue;
                areaNames[area] = label.Name;
                changed = true;
            }
            return changed;
        }

        /// <summary>Whether one of the help's keeper labels names this Area Conquest area, through the arena list
        /// (a label's rows agree on one area: the native tests prove it for the game's table).</summary>
        private static bool Labelled(IList<int> arenaAreas, ArenaAreaHelp help, int area, int count)
        {
            foreach (ArenaAreaHelp.AreaLabel label in help.Labels)
            {
                foreach (int row in label.Rosters)
                {
                    if (row < 0 || row >= arenaAreas.Count) continue;
                    int a = arenaAreas[row];
                    // the label's own area (its first row that was read): this label's answer, not the next one's
                    if (a > 0 && a < count)
                    {
                        if (a == area) return true;
                        break;
                    }
                }
            }
            return false;
        }
    }

    /// <summary>One read of a room's random encounters.</summary>
    public sealed class ArenaRegionRead
    {
        public int Map;
        /// <summary>False when the game folder could not be read: the region stays unknown in this room.</summary>
        public bool Ok;
        /// <summary>The kernel numbers of the monsters the room's random encounters can hold, ascending.</summary>
        public int[] Monsters = new int[0];
        /// <summary>The monsters' names as the kernel lists them (by number); null when they were not read.</summary>
        public IDictionary<int, string>? Names;
        /// <summary>API 50 (lane B506): the keeper screens' area labels; null when they were not read.</summary>
        public ArenaRegion.ArenaAreaHelp? Help;
    }

    /// <summary>
    /// Follows the region of the room the player is in: asks once per room (on a thread, through the runner) for the
    /// room's random encounters, and finds the region from them and the arena list whenever either side arrives. A
    /// room left before its answer came has its answer dropped; a read that failed leaves the region unknown until
    /// another room is entered. All of it runs on the caller's thread except the read.
    /// </summary>
    public sealed class ArenaRegionTracker
    {
        public interface IReader
        {
            /// <summary>Reads the room's random encounters. <paramref name="map"/> is the map number the game's own
            /// encounter lookup rolls by in this room (the later map in g_SaveData; lane B535), never the room's
            /// event map number. While that number was not read yet the read is asked for by the room's event map
            /// and <paramref name="keyedByJumpMap"/> is false, so <paramref name="level"/> (the
            /// room's level name, lane B506's name-front match) stands in, so the region still settles before the
            /// player is handed control; once the lookup has been asked and found no field for this room the tracker
            /// settles the room known and empty without asking (a town, a boss room).</summary>
            ArenaRegionRead Read(int map, string level, string gameDir, string modsDir, string language, bool keyedByJumpMap = false);
        }

        private readonly Func<Func<ArenaRegionRead>, Task<ArenaRegionRead>> _run;
        private readonly List<int> _rows = new List<int>();
        private Task<ArenaRegionRead>? _task;
        private int _roomMap = -1, _roomKey;
        private bool _roomKnown, _tried, _pending;
        private int[] _monsters = new int[0];
        private IDictionary<int, string>? _names;
        // Lane B506: the name table last pushed into state.ArenaNames (its reference changes when a read brings
        // another language's table), with the list version it was pushed under — so names fill once, not per frame.
        private IDictionary<int, string>? _namesUsed;
        private int _namesVersion;
        // Lane B506: the keeper screens' labels last joined into state.ArenaAreaNames, and whether the join ran
        // with the arena list read (its areas are all 0 before that, so the join waits for it).
        private ArenaRegion.ArenaAreaHelp? _help, _helpUsed;
        private bool _helpKnown;

        /// <param name="run">Runs one read and gives its task (the thread pool; the tests hold the answers back).</param>
        public ArenaRegionTracker(Func<Func<ArenaRegionRead>, Task<ArenaRegionRead>>? run = null)
        {
            _run = run ?? (work => Task.Run(work));
        }

        /// <summary>Whether the region changed since the last call: one <c>arena_region_changed</c> is due.</summary>
        public bool TakePending()
        {
            bool pending = _pending;
            _pending = false;
            return pending;
        }

        /// <summary>Brings <paramref name="state"/>'s region up to date for its map. Call it every game update.</summary>
        public void Read(ModState state, IReader reader, string gameDir, string modsDir, string language) =>
            Read(state, reader, gameDir, modsDir, language, 0, false);

        /// <summary>
        /// <paramref name="encounterMap"/> is the map number the game's encounter lookup rolls by in this room
        /// (review B506 over lane B535's finding), once the runtime read it; 0 = not read yet this room, and the
        /// level-name read stands in. <paramref name="encounterMapKnown"/> says the runtime already asked and
        /// found no encounter field here: the room settles known and empty and asks for nothing more. Once a
        /// jump-map read has landed the level-name answer (if any) is dropped, never mixed in.
        /// </summary>
        public void Read(ModState state, IReader reader, string gameDir, string modsDir, string language, int encounterMap, bool encounterMapKnown)
        {
            int map = state.Map;
            if (map != _roomMap)
            {
                // another room: the old room's region is not this one's, and its answer (if still on its way) is not either
                _task = null;
                _roomMap = map;
                _roomKey = 0;
                _roomKnown = false;
                _tried = false;
                _monsters = new int[0];
                _names = null;
                _namesUsed = null;
                _help = null;
                _helpUsed = null;
            }
            if (_roomKey == 0 && encounterMap > 0)
            {
                // the room's encounter map arrived: a level-name answer is no longer this room's answer. A
                // stand-in read still in flight is dropped (its Map is the event map, never the jump map, so
                // the acceptance below refuses it anyway); an already-landed stand-in region is replaced by
                // re-asking keyed, so the room the game actually rolls in is the one shown.
                _roomKey = encounterMap;
                _task = null;
                _tried = false;
                _roomKnown = false;
                _monsters = new int[0];
                _names = null;
            }
            if (map > 0 && !_roomKnown && !_tried && _task == null)
            {
                string level = state.Level;
                if (encounterMapKnown && _roomKey <= 0)
                {
                    // checked, and no encounter field in this room: known, empty, asked for nothing
                    _roomKey = -1;
                    _tried = true;
                    _roomKnown = true;
                    _monsters = new int[0];
                    _names = null;
                }
                else
                {
                    _tried = true;
                    // The read is asked for by the room's encounter (jump) map when the runtime read it — the
                    // number the game's own encounter lookup rolls by — and by the room's level name before that
                    // (state.Level, captured here). Before control arrives the jump map is unknown, so the
                    // level-name stand-in settles the region first; when the jump map arrives mid-room the
                    // stand-in answer is dropped and only the keyed read counts (see _roomKey above).
                    int key = _roomKey > 0 ? _roomKey : map;
                    try { _task = _run(() => reader.Read(key, level, gameDir, modsDir, language, _roomKey > 0)); Observe(_task); }
                    catch (Exception) { _task = null; } // the read could not be started: unknown in this room
                }
            }
            if (_task is { IsCompleted: true } task)
            {
                _task = null;
                if (task.Status == TaskStatus.RanToCompletion && task.Result is { Ok: true } read && read.Map == (_roomKey > 0 ? _roomKey : map))
                {
                    _roomKnown = true;
                    _monsters = read.Monsters ?? new int[0];
                    _names = read.Names;
                    if (_names == null) _namesUsed = null; // a "no names this time" answer must not leave a stale pushed-table claim
                    _help = read.Help;
                    if (_help == null) _helpUsed = null;
                }
            }
            Resolve(state);
            FillNames(state);
            FillAreas(state);
        }

        /// <summary>
        /// API 50 (lane B506): every arena list row's fiend name into <see cref="ModState.ArenaNames"/>, from the
        /// reader's whole-language name table and the list's own monsters — once per table and per list read, not per
        /// frame. A table the list's version moved for (or a read bringing a new table — the reader keeps the old one
        /// when a room's read fails, so the reference alone does not say) refreshes the region's names too, even when
        /// the list rows did not change: their fallbacks (<c>m123</c>) must follow. Any change makes one
        /// <c>arena_region_changed</c> due, in a region or out of one — the region window's lists rebuild on it.
        /// </summary>
        private void FillNames(ModState state)
        {
            if (_names == null || (_namesUsed == _names && _namesVersion == state.ArenaMonstersVersion)) return;
            _namesUsed = _names;
            _namesVersion = state.ArenaMonstersVersion;
            var names = state.ArenaNames;
            bool changed = false;
            for (int row = 0; row < names.Length; row++)
            {
                string name = NameOf(state, row, "");
                if (names[row] == name) continue;
                names[row] = name;
                changed = true;
            }
            if (changed)
            {
                state.ArenaNamesVersion++;
                _pending = true;
            }
            if (!state.ArenaRegionKnown) return;
            var regionNames = state.ArenaRegionNames;
            var rows = state.ArenaRegionRows;
            bool regionChanged = false;
            for (int i = 0; i < rows.Count && i < regionNames.Count; i++)
            {
                string name = NameOf(state, rows[i], "m" + (rows[i] < state.ArenaMonsters.Length ? state.ArenaMonsters[rows[i]] : 0));
                if (regionNames[i] == name) continue;
                regionNames[i] = name;
                regionChanged = true;
            }
            if (regionChanged)
            {
                state.ArenaRegionVersion++;
                _pending = true;
            }
        }

        /// <summary>The name of the list row <paramref name="row"/> from the name table, or <paramref name="fallback"/>.</summary>
        private string NameOf(ModState state, int row, string fallback)
        {
            int id = row >= 0 && row < state.ArenaMonsters.Length ? state.ArenaMonsters[row] : 0;
            if (id <= 0) return fallback;
            return _names != null && _names.TryGetValue(id, out string? name) && !string.IsNullOrWhiteSpace(name) ? name : fallback;
        }

        /// <summary>
        /// API 50 (lane B506): the keeper screens' labels joined into <see cref="ModState.ArenaAreaNames"/> — once
        /// per labels table (the reference changes when a read brings another language's) and once when the arena
        /// list becomes read (its areas are what the join needs; they are all 0 before that). A change makes one
        /// <c>arena_region_changed</c> due, so the region window's area lists follow.
        /// </summary>
        private void FillAreas(ModState state)
        {
            if (_help == null) return;
            if (_helpUsed == _help && _helpKnown == state.ArenaKnown) return;
            _helpUsed = _help;
            _helpKnown = state.ArenaKnown;
            if (!state.ArenaKnown) return;
            if (ArenaRegion.JoinAreaNames(state.ArenaAreas, _help, state.ArenaAreaNames))
            {
                state.ArenaAreaNamesVersion++;
                _pending = true;
            }
        }

        /// <summary>Forgets the room and makes the region unknown (mods off, or no mod asks for API 41).</summary>
        public void Reset(ModState state)
        {
            if (_roomMap < 0 && _task == null && !state.ArenaRegionKnown && state.ArenaRegionRows.Count == 0 && state.ArenaRegionNames.Count == 0) return;
            _task = null;
            _roomMap = -1;
            _roomKey = 0;
            _roomKnown = false;
            _tried = false;
            _monsters = new int[0];
            _names = null;
            _namesUsed = null;
            _help = null;
            _helpUsed = null;
            state.ArenaRegionKnown = false;
            state.ArenaRegionArea = 0;
            state.ArenaRegionRows.Clear();
            state.ArenaRegionNames.Clear();
            state.ArenaRegionVersion++;
            _pending = false;
        }

        private void Resolve(ModState state)
        {
            _rows.Clear();
            int area = 0;
            bool known = _roomKnown && ArenaRegion.ResolveInto(_monsters, state.ArenaMonstersKnown ? state.ArenaMonsters : null, state.ArenaAreas, _rows, out area);
            var rows = state.ArenaRegionRows;
            bool same = known == state.ArenaRegionKnown;
            if (same && known)
            {
                same = area == state.ArenaRegionArea && rows.Count == _rows.Count;
                for (int i = 0; same && i < _rows.Count; i++) same = rows[i] == _rows[i];
            }
            if (same) return;
            rows.Clear();
            state.ArenaRegionNames.Clear();
            state.ArenaRegionKnown = known;
            state.ArenaRegionArea = known ? area : 0;
            if (known)
                for (int i = 0; i < _rows.Count; i++)
                {
                    int row = _rows[i], id = row < state.ArenaMonsters.Length ? state.ArenaMonsters[row] : 0;
                    rows.Add(row);
                    state.ArenaRegionNames.Add(_names != null && _names.TryGetValue(id, out string? name) && !string.IsNullOrWhiteSpace(name) ? name : "m" + id);
                }
            state.ArenaRegionVersion++;
            _pending = true;
        }

        /// <summary>A read whose answer is dropped with its room, or which fails, has its fault read here: never an unobserved exception.</summary>
        private static void Observe(Task<ArenaRegionRead> task)
        {
            task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    /// <summary>
    /// Reads a room's random encounters with the enemy editor's reads of the game folder (file reads through the
    /// native library, safe off the main thread; the editor itself loads the same way).
    /// </summary>
    public sealed class ArenaRegionReader : ArenaRegionTracker.IReader
    {
        /// <summary>At most this many letters of a fiend's name (the kernel's names are shorter).</summary>
        public const int NameMaxLength = 40;

        private Dictionary<int, string>? _names;
        private string? _namesLanguage;

        /// <summary><paramref name="keyedByJumpMap"/>: <paramref name="map"/> is the number the game's encounter
        /// lookup rolls by in this room (the tracker keyed the read), so the fields are that map's btl.bin rows.
        /// Without it the read is the pre-control stand-in: the level name's front (lane B506), or with no level
        /// the old map-byte <c>current_fields</c> read (a stubbed editor, tests).</summary>
        public ArenaRegionRead Read(int map, string level, string gameDir, string modsDir, string language, bool keyedByJumpMap = false)
        {
            var read = new ArenaRegionRead { Map = map };
            try
            {
                var monsters = new SortedSet<int>();
                // Which fields this room rolls, in order of authority (review B506):
                // 1. the map number the game's own encounter lookup rolls by (map != 0 here means the tracker
                //    keyed the read by it): its btl.bin rows, by their own map byte. This is the game's literal
                //    lookup number, so a room with encounters always finds its field — mcfr04 rolls mcfr02's
                //    (jump map 312 = the mcfr02 field), which no name match can see from mcfr04's level.
                // 2. before control hands that number over, the level name's front (lane B506): btl.bin's rows are
                //    keyed by the PS2 field name, not by the game's room ids. Towns and other no-row levels get
                //    none, because the whole table is read with an empty current set (editor -1).
                // 3. with no level (a stubbed editor, tests): the old map-byte current_fields read.
                // The event map number is never asked for: it is a different numbering that only ever matched
                // towns' coincidences and one wrong woods field.
                // The event map number is never the keyed lookup: it is a different numbering whose only hits were towns'
                // coincidences and one wrong woods field (mcfr04's event map 221 keys kino01, which the game
                // never rolls there). A keyed read asks by the jump map outright — the game's literal lookup
                // number, so a room with encounters always finds its field (mcfr04 rolls mcfr02's field 312,
                // which no level-name match can see from mcfr04's level).
                int[] fields = keyedByJumpMap
                    ? ArenaRegion.MapFields(FfxGame.EditorFieldsList(gameDir, modsDir, language, -1), map)
                    : string.IsNullOrWhiteSpace(level)
                        ? ArenaRegion.CurrentFields(FfxGame.EditorFieldsList(gameDir, modsDir, language, map))
                        : ArenaRegion.LevelFields(FfxGame.EditorFieldsList(gameDir, modsDir, language, -1), level);
                foreach (int field in fields)
                    foreach (int id in ArenaRegion.FieldMonsters(FfxGame.EditorFieldGet(gameDir, modsDir, language, field))) monsters.Add(id);
                var found = new int[monsters.Count];
                monsters.CopyTo(found);
                read.Monsters = found;
                // Lane B506: always, not only when this room has fiends — the whole list's names fill ffxu.state.arena.names
                read.Names = Names(gameDir, modsDir, language);
                // Lane B506: and the keeper screens' area labels (the join names the Areas tab; also always)
                read.Help = Help(gameDir, modsDir, language);
                read.Ok = true;
            }
            catch (Exception)
            {
                read.Ok = false;
                read.Monsters = new int[0];
                read.Names = null;
                read.Help = null;
            }
            return read;
        }

        /// <summary>The kernel's name of every monster in the player's language, by number (kept from room to room).</summary>
        private Dictionary<int, string> Names(string gameDir, string modsDir, string language)
        {
            var cached = _names;
            if (cached != null && _namesLanguage == language) return cached;
            var names = new Dictionary<int, string>();
            try
            {
                if (JObject.Parse(FfxGame.EditorMonstersList(gameDir, modsDir, language))["rows"] is JArray rows)
                    foreach (JToken? r in rows)
                    {
                        if (!(r is JObject row) || !(row["name"] is JValue n) || !(n.Value is string name)) continue;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        name = name.Trim();
                        if (name.Length > NameMaxLength) name = name.Substring(0, NameMaxLength);
                        names[(int)(Number(row["id"]) & 0xfff)] = name;
                    }
            }
            catch (Exception) { return names; } // no names this time: the rows say m123
            _names = names;
            _namesLanguage = language;
            return names;
        }

        private static long Number(JToken? t)
        {
            if (!(t is JValue v)) return 0;
            if (v.Type == JTokenType.Integer) return (long)v;
            return v.Type == JTokenType.Float ? (long)(double)v : 0;
        }

        /// <summary>
        /// Lane B506: the keeper screens' area labels for <paramref name="language"/> (kept from room to room), from
        /// the native arena-help read of the game's help project. Null when the read brings nothing usable: the
        /// areas keep their ids and the join runs again on the next read.
        /// </summary>
        private ArenaRegion.ArenaAreaHelp? Help(string gameDir, string modsDir, string language)
        {
            if (_help != null && _helpLanguage == language) return _help;
            try
            {
                if (JObject.Parse(FfxGame.EditorArenaHelp(gameDir, modsDir, language)) is not JObject root) return null;
                var help = new ArenaRegion.ArenaAreaHelp();
                if (root["title"] is JValue title && title.Value is string t) help.Title = t.Trim();
                if (root["labels"] is JArray labels)
                    foreach (JToken? l in labels)
                    {
                        if (!(l is JObject label)) continue;
                        var area = new ArenaRegion.ArenaAreaHelp.AreaLabel();
                        if (label["name"] is JValue n && n.Value is string name)
                        {
                            name = name.Trim();
                            if (name.Length > NameMaxLength) name = name.Substring(0, NameMaxLength);
                            area.Name = name;
                        }
                        if (label["rosters"] is JArray rosters)
                        {
                            var rows = new List<int>(rosters.Count);
                            foreach (JToken? r in rosters) rows.Add((int)Number(r));
                            area.Rosters = rows.ToArray();
                        }
                        if (area.Name.Length > 0 && area.Rosters.Length > 0) help.Labels.Add(area);
                    }
                // Lane B537: the areas no keeper screen lists, with the name the game's own rooms give them.
                if (root["areas"] is JArray areas)
                    foreach (JToken? a in areas)
                    {
                        if (!(a is JObject entry) || !(entry["name"] is JValue an) || an.Value is not string name) continue;
                        name = name.Trim();
                        int id = (int)Number(entry["area"]);
                        if (name.Length == 0 || id <= 0 || id > ModState.ArenaAreaMax) continue;
                        if (name.Length > NameMaxLength) name = name.Substring(0, NameMaxLength);
                        help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = id, Name = name });
                    }
                if (help.Labels.Count == 0) return null;
                _help = help;
                _helpLanguage = language;
                return help;
            }
            catch (Exception) { return null; } // no keeper screens this time: the areas keep their ids
        }

        private ArenaRegion.ArenaAreaHelp? _help;
        private string? _helpLanguage;
    }
}
