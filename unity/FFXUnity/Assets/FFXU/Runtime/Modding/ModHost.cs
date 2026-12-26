// FFXU (lane B62, lua-mods): loads Lua mods into sandboxes and runs their handlers.
// Lane B91 (lua-api-2): API version 2 (ModHost.Api2.cs): windows built from Lua, key binds, more state and events,
// ffxu.store kept across reloads, and bundled mods (a second folder under the player's).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>The events a mod can handle (<c>ffxu.on(name, fn)</c>), in the API's names.</summary>
    public enum ModEvent
    {
        Update, Frame, MapLoaded, BattleStart, BattleEnd, MenuOpened,
        // API 2 (lane B91)
        Turn, Damage, RoomEnter, LookChanged, MenuOpen, MenuClose, ItemGot, Key,
        // API 6 (lane B172)
        Motion,
        // API 9 (lane B248)
        Lightning,
        // API 10 (lane B270)
        RageLearnt, EnemiesChanged,
        // API 13 (lane B291; API 12 is lane B290's)
        CapturesChanged,
        // API 17 (lane B355)
        AirshipChanged,
        // API 18 (lane B365)
        PrimersScanned, PrimersChanged,
        // API 28 (lane B421)
        MixUsed, MixChanged,
        // API 31 (lane B432); the third came with API 70 (lane mp-autobattle-step-aside), for every mod that can take over
        AutoBattleTurn, AutoBattleChanged, AutoBattleSuspended,
        // API 33 (lane B449; 32 is lane B412's)
        EquipMarkChanged,
        // API 35 (lane B422; 34 is lane B445, room-flags)
        PartyChanged,
        // API 38 (lane B483; 36-37 are lanes B434/B436)
        LeaderChanged,
        // API 41 (lane B473; 39 B484 and 40 B487 are other lanes')
        ArenaRegionChanged,
        // API 46 (lane B516; 43-45 are other lanes')
        MagicUrn,
        // API 51 (lane B524)
        LoopChanged,
        // API 56 (lane B595)
        NetState,
        // API 59 (lane B599)
        SceneChanged,
        // API 63 (lane B614)
        EncounterRoll,
        // API 65 (lane B609)
        PlaceChanged,
    }

    /// <summary>What a mod can ask of FFXU. The runtime implements it on the game; the tests record the calls.</summary>
    public interface IModServices
    {
        /// <summary>A line for the player log, from the mod (or about it when <paramref name="error"/>).</summary>
        void Log(string modId, string text, bool error);
        /// <summary>A toast over the game.</summary>
        void Toast(string modId, string text, bool error);
        /// <summary>The mod's overlay panel; a null title removes it.</summary>
        void SetPanel(string modId, string title, IReadOnlyList<string> lines);
        /// <summary>The game speed (×0.25 to ×16, lane B318). Null when done, else why not.</summary>
        string RequestSpeed(double speed);
        /// <summary>Holds (or lets go of) the game for <paramref name="owner"/>. Null when done, else why not.</summary>
        string RequestPause(object owner, bool on);
        /// <summary>A quick save. Null when it started, else why not.</summary>
        string RequestQuickSave();
        /// <summary>Lane B91: binds <paramref name="key"/> (an Input System key name) to the mod's action
        /// <paramref name="name"/>, listed on Settings › Controls as <paramref name="label"/> under the mod's name. Null when
        /// bound, else why not (a key FFXU or the game uses, an unknown key).</summary>
        string BindKey(string modId, string modName, string name, string key, string label);
        /// <summary>Lane B91: the mod's key binds go (it stopped or reloads).</summary>
        void ReleaseKeys(string modId);
        /// <summary>Lane B134 (API 3): reads a monster record as UTF-8 JSON (null when unavailable).</summary>
        string ReadMonsterJson(int id);
        /// <summary>Lane B134 (API 3): registers a live file override for <paramref name="archivePath"/> from a validated
        /// file inside the mod's folder. Null on success, else error message.</summary>
        string RegisterFileOverride(string modId, string archivePath, string hostPath);
        /// <summary>Lane B134 (API 3): clears one live file override owned by <paramref name="modId"/>.</summary>
        bool ClearFileOverride(string modId, string archivePath);
        /// <summary>Lane B134 (API 3): clears every live file override owned by <paramref name="modId"/>.</summary>
        void ClearFileOverrides(string modId);
        /// <summary>Lane B138 (API 4): kernel table <paramref name="table"/>'s record <paramref name="id"/> as the game sees it
        /// (editor mod included), as a JSON object of its fields; null with <paramref name="error"/> when unavailable.</summary>
        string ReadKernelJson(string table, int id, out string error);
        /// <summary>Lane B138 (API 4): line <paramref name="key"/> of message document <paramref name="document"/>
        /// (<c>scene:bsil0000</c> …) in the player's language with its codes as tags; null with <paramref name="error"/>.</summary>
        string ReadMessage(string document, string key, out string error);
        /// <summary>Lane B161 (API 5): reads live Remastered fire state (counts, active flags, tuning).</summary>
        ModFireState ReadFireState();
        /// <summary>Lane B180 (API 7): the blitzball record FFXU read last (the radar's), or null when there is none.
        /// The caller only reads it.</summary>
        FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState();
        /// <summary>Lane B211 (API 8): the extra-menus record (Aeons, Customize, the story tutorial) the open page read
        /// last, or null when none of those pages is open. The caller only reads it.</summary>
        FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState();
        /// <summary>Lane B161 (API 5): applies bounded Remastered fire tuning for <paramref name="modId"/>. Null on success.</summary>
        string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null,
            string bladeStyle = null);
        /// <summary>Lane B161 (API 5): clears any Remastered fire tuning owned by <paramref name="modId"/>.</summary>
        void ClearFireTuning(string modId);
        /// <summary>Lane B172 (API 6): reads the clip file of <paramref name="request"/> (already contained in the mod's
        /// folder and size-checked) and registers it for the motion. The registration's id (&gt; 0), or 0 with
        /// <paramref name="error"/> (an unreadable clip, a bone the rig lacks, a motion another mod replaces).</summary>
        int RegisterClipOverride(string modId, ModClipRequest request, out string error);
        /// <summary>Lane B172 (API 6): removes one of <paramref name="modId"/>'s clip registrations.</summary>
        bool ClearClipOverride(string modId, int id);
        /// <summary>Lane B172 (API 6): removes all of <paramref name="modId"/>'s clip registrations (stop, reload).</summary>
        void ClearClipOverrides(string modId);
        /// <summary>Lane B172 (API 6): the canonical bones and sockets the rig map found for <paramref name="model"/>.</summary>
        bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error);
        /// <summary>Lane B172 (API 6): socket <paramref name="name"/> of the character in <paramref name="slot"/>, as drawn this frame.</summary>
        bool ReadSocket(int slot, string name, out ModSocket frame, out string error);
    }

    /// <summary>
    /// The Lua mods of one folder (docs/modding.md): each mod in its own MoonSharp <see cref="Script"/> with the sandboxed
    /// API version 1 (<c>ffxu.*</c>), its handlers called in load order (by id) and within a mod in the order registered,
    /// each call under a time budget (<see cref="ModBudget"/>). A mod that fails (a bad mod.toml, a script error, a call
    /// over its budget) is stopped and keeps its error; the others run on. Main thread only; no Unity types, so the
    /// EditMode tests drive it directly.
    /// </summary>
    public sealed partial class ModHost
    {
        /// <summary>Budgets in milliseconds: loading a mod (its main chunk), a frame handler, any other handler.</summary>
        public static double LoadBudgetMs = 100, FrameBudgetMs = 2, EventBudgetMs = 4;
        /// <summary>How many calls after a (re)load run on the load budget (see <c>Mod.WarmCalls</c>).</summary>
        public const int WarmUpCalls = 3;
        /// <summary>Log lines a mod may write per second (the rest are dropped, with one line saying so).</summary>
        public const int LogLinesPerSecond = 50;
        public const int PanelLines = 16, PanelLineLength = 120, TitleLength = 64, ToastLength = 120;
        /// <summary>
        /// Lane B422: the most characters of a toast kept whole for the Mods page's output box (a toast's own row holds
        /// <see cref="ToastLength"/>).
        /// </summary>
        public const int OutputLength = 2000;
        public const int MaxStringLength = 1 << 20, MaxUnpack = 8192, MaxCallDepth = 32, MaxSortDepth = 4;
        public const string SettingsFile = "settings.toml";

        internal static readonly string[] EventNames =
        {
            "update", "frame", "map_loaded", "battle_start", "battle_end", "menu_opened",
            "turn", "damage", "room_enter", "look_changed", "menu_open", "menu_close", "item_got", "key",
            "motion", "lightning",
            "rage_learnt", "enemies_changed",
            "captures_changed",
            "airship_changed",
            "primers_scanned", "primers_changed",
            "mix_used", "mix_changed",
            "autobattle_turn", "autobattle_changed", "autobattle_suspended",
            "equip_mark_changed",
            "party_changed",
            "leader_changed",
            "arena_region_changed",
            "magic_urn",
            "loop_changed",
            "net_state",
            "scene_changed",
            "encounter_roll",
            "place_changed",
        };
        /// <summary>The first event of API 2: an API 1 mod can't handle it or any after it.</summary>
        private const int FirstApi2Event = (int)ModEvent.Turn;
        /// <summary>The first event of API 6 (lane B172).</summary>
        private const int FirstApi6Event = (int)ModEvent.Motion;
        /// <summary>The first event of API 9 (lane B248).</summary>
        private const int FirstApi9Event = (int)ModEvent.Lightning;
        /// <summary>The first event of API 10 (lane B270).</summary>
        private const int FirstApi10Event = (int)ModEvent.RageLearnt;
        /// <summary>The first event of API 13 (lane B291).</summary>
        private const int FirstApi13Event = (int)ModEvent.CapturesChanged;
        /// <summary>The first event of API 17 (lane B355).</summary>
        private const int FirstApi17Event = (int)ModEvent.AirshipChanged;
        /// <summary>The first event of API 18 (lane B365).</summary>
        private const int FirstApi18Event = (int)ModEvent.PrimersScanned;
        /// <summary>The first event of API 28 (lane B421).</summary>
        private const int FirstApi28Event = (int)ModEvent.MixUsed;
        /// <summary>The first event of API 31 (lane B432).</summary>
        private const int FirstApi31Event = (int)ModEvent.AutoBattleTurn;
        /// <summary>The first event of API 33 (lane B449).</summary>
        private const int FirstApi33Event = (int)ModEvent.EquipMarkChanged;
        /// <summary>Lane B422: the first event of API 35.</summary>
        private const int FirstApi35Event = (int)ModEvent.PartyChanged;
        /// <summary>Lane B483: the first event of API 38.</summary>
        private const int FirstApi38Event = (int)ModEvent.LeaderChanged;
        /// <summary>Lane B473: the first event of API 41 (arena_region_changed).</summary>
        private const int FirstApi41Event = (int)ModEvent.ArenaRegionChanged;
        /// <summary>Lane B516: the first event of API 46 (magic_urn).</summary>
        private const int FirstApi46Event = (int)ModEvent.MagicUrn;
        /// <summary>Lane B524: the first event of API 51 (loop_changed).</summary>
        private const int FirstApi51Event = (int)ModEvent.LoopChanged;
        /// <summary>Lane B595: the first event of API 56 (net_state).</summary>
        private const int FirstApi56Event = (int)ModEvent.NetState;
        /// <summary>Lane B599: the first event of API 59 (scene_changed).</summary>
        private const int FirstApi59Event = (int)ModEvent.SceneChanged;
        /// <summary>Lane B614: the first event of API 63 (encounter_roll).</summary>
        private const int FirstApi63Event = (int)ModEvent.EncounterRoll;
        /// <summary>Lane B609: the first event of API 65 (place_changed).</summary>
        private const int FirstApi65Event = (int)ModEvent.PlaceChanged;
        private const CoreModules Modules = CoreModules.GlobalConsts | CoreModules.TableIterators | CoreModules.Metatables
            | CoreModules.String | CoreModules.Table | CoreModules.Basic | CoreModules.ErrorHandling | CoreModules.Math
            | CoreModules.Bit32 | CoreModules.Coroutine | CoreModules.OS_Time;
        private static readonly Regex ModuleName = new Regex("^[A-Za-z0-9_]+(\\.[A-Za-z0-9_]+)*$", RegexOptions.CultureInvariant);

        // Read-only views: an empty table whose metatable reads through to the data (and is locked).
        private const string Prelude = @"
local setmetatable, error, next, ipairs = setmetatable, error, next, ipairs
return function(t, what)
  return setmetatable({}, {
    __index = t,
    __newindex = function() error(what .. ' is read-only', 2) end,
    __len = function() return #t end,
    __pairs = function() return next, t, nil end,
    __ipairs = function() return ipairs(t) end,
    __metatable = false,
    __ffxu_view = true,
  })
end";
        /// <summary>Lane B596: the prelude's mark on the metatable of a view, which a mod's own locked table doesn't have.</summary>
        internal const string ViewMark = "__ffxu_view";

        public sealed partial class Mod
        {
            public string Id = "", Folder = "", Name = "", Version = "", Description = "";
            public ModManifest Manifest;
            /// <summary>The player's choice (or the manifest's default): run it or not.</summary>
            public bool Enabled;
            /// <summary>Loaded and running (enabled and not failed).</summary>
            public bool Running;
            /// <summary>Lane B134: number of game archive files under <c>files/</c> (or legacy <c>ffx_ps2/</c>/<c>ffx_data/</c>).</summary>
            public int FileCount;
            /// <summary>Lane B134: true when this mod has a Lua entry script (false for pure file mods).</summary>
            public bool HasScript;
            public bool HasFiles => FileCount > 0;
            /// <summary>Why it stopped, or "" (cleared by a reload).</summary>
            public string Error = "";
            /// <summary>Lane B379: its last toast as it was said, before the pickup feed's row cut it (the Mods page's note).</summary>
            public string ToastWhole = "";
            /// <summary>Lane B422: its last toast whole, for the Mods page's output box (at most <see cref="OutputLength"/> characters).</summary>
            public string ToastOutput = "";
            internal Script Script;
            internal readonly ModBudget Budget = new ModBudget();
            /// <summary>Calls left that get the load budget: a mod's first calls after (re)loading also pay one-time
            /// warm-up (the runtime compiling the code paths it takes, the first UI build), which a busy machine can stretch
            /// past an event's few milliseconds. Its instruction cap still applies.</summary>
            internal int WarmCalls = WarmUpCalls;
            /// <summary>
            /// Review B485: how many times the host has run this mod's own code since it loaded: its start-up chunk and
            /// every handler, action, callback, task slice or condition of its that ran. A reader that asks the mod for
            /// something only its code can change (a <c>list</c> row of its settings) asks again only when this moved.
            /// </summary>
            internal long Runs;
            internal readonly List<DynValue>[] Handlers = new List<DynValue>[EventNames.Length];
            internal readonly Dictionary<string, DynValue> Required = new Dictionary<string, DynValue>(StringComparer.Ordinal);
            internal Table State, Room, Leader, PartyData, Lightning, Kimahri, KimahriRages, MagicUrn;
            /// <summary>API 13 (lane B291): ffxu.state.arena and its arrays, ffxu.state.capture and its arrays.</summary>
            internal Table Arena, ArenaCaptures, ArenaAreas, ArenaSpecies, Capture, CaptureMembers, CaptureWeapons;
            internal readonly List<Table> Members = new List<Table>();
            internal readonly ModState Pushed = new ModState();
            internal bool PushedOnce, PauseHeld, HandlersDirty;
            internal DynValue ReadOnly;
            internal int LogSecond = -1, LogLines, SortDepth;
            /// <summary>Lane B433 (frame-telemetry): Stopwatch ticks spent in this mod's Lua handlers/tasks during the current frame (only populated when <c>TelemetryProbe.Active</c>).</summary>
            public long FrameTicks { get; internal set; }
            internal readonly DynValue[] Args0 = new DynValue[0], Args1 = new DynValue[1], Args2 = new DynValue[2], Args3 = new DynValue[3];
            /// <summary>The number of handlers registered now, all events (for the tests).</summary>
            public int HandlerCount { get { int n = 0; foreach (var h in Handlers) if (h != null) foreach (var f in h) if (f != null) n++; return n; } }
        }

        private readonly IModServices _services;
        private readonly ModState _state;
        private readonly List<Mod> _mods = new List<Mod>();
        /// <summary>The folders mods load from, first wins for an id (the player's, then the bundled ones).</summary>
        private readonly List<string> _roots = new List<string>();
        private readonly Func<string, bool?> _choice;
        private Func<double> _clock;

        /// <summary>Goes up whenever a mod is loaded, unloaded, stopped or toggled (the Mods page rebuilds).</summary>
        public int Version { get; private set; }
        public IReadOnlyList<Mod> Mods => _mods;
        public string Folder { get; private set; } = "";
        /// <summary>Every folder mods load from: <see cref="Folder"/> first, then the bundled mods' (lane B91).</summary>
        public IReadOnlyList<string> Roots => _roots;
        public ModState State => _state;

        /// <param name="choice">The player's choice for a mod id: true on, false off, null for its mod.toml's own.</param>
        /// <param name="clock">Seconds, for the log's rate limit (the realtime clock in the game).</param>
        public ModHost(IModServices services, ModState state, Func<string, bool?> choice = null, Func<double> clock = null)
        {
            _services = services;
            _state = state ?? new ModState();
            _markers = new ModMarkerRegistry(_state);
            _choice = choice ?? (_ => null);
            _clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            _markers.Clock = () => _clock(); // lane B602: a marker's ttl
            Clipboard = new ModClipboardGate(Player); // API 66, and the question
            Question = new ModUiConfirm(Player, RunAnswer);
            _battle.Notice = BattleNotice; // lane B611
        }

        public Mod Find(string id)
        {
            foreach (var m in _mods) if (m.Id == id) return m;
            return null;
        }

        /// <summary>Unloads everything, then loads every mod folder of <paramref name="folder"/> in id order, and those of
        /// <paramref name="bundled"/> (FFXU's own mods, lane B91) whose id the player's folder doesn't have.</summary>
        public void LoadAll(string folder, params string[] bundled)
        {
            UnloadAll();
            Folder = folder ?? "";
            _roots.Clear();
            if (Folder.Length != 0) _roots.Add(Folder);
            if (bundled != null) foreach (var b in bundled) if (!string.IsNullOrEmpty(b) && !_roots.Contains(b)) _roots.Add(b);
            var ids = new List<string>();
            foreach (var root in _roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    string id = Path.GetFileName(dir);
                    if (id.StartsWith(".", StringComparison.Ordinal) || ids.Contains(id)) continue;
                    ids.Add(id);
                }
            }
            ids.Sort(StringComparer.Ordinal);
            MigrateRegionWindow(ids);
            foreach (var id in ids) Load(id);
            Version++;
        }

        /// <summary>The folder mod <paramref name="id"/> loads from (the first root that has it), or null.</summary>
        public string RootOf(string id)
        {
            foreach (var root in _roots) if (Directory.Exists(Path.Combine(root, id))) return root;
            return null;
        }

        public void UnloadAll()
        {
            foreach (var m in _mods) Stop(m);
            _mods.Clear();
            EndBattleTail(); // lane B478: no mod is left that saw the battle's end (its review)
            Version++;
        }

        /// <summary>Reads (again) the mod in folder <paramref name="id"/>: the old one is stopped first (its handlers, panel
        /// and pause go), and a folder that is gone takes the mod off the list.</summary>
        public Mod Reload(string id)
        {
            var old = Find(id);
            if (old != null) { Stop(old); _mods.Remove(old); }
            Version++;
            return RootOf(id) != null ? Load(id) : null;
        }

        /// <summary>The player switched a mod on or off (the choice is already where <c>choice</c> reads it): it is loaded
        /// again or stopped at once.</summary>
        public void SetEnabled(string id, bool on)
        {
            var m = Find(id);
            if (m == null) return;
            if (on) { Reload(id); return; }
            Stop(m, keepSettings: true);
            m.Enabled = false;
            m.Error = "";
            Version++;
        }

        private Mod Load(string id)
        {
            var m = new Mod { Id = id, Name = id, Folder = Path.Combine(RootOf(id) ?? Folder, id) };
            m.Bundled = RootOf(id) is string root && root != Folder;
            m.FileCount = Runtime.FileModDiscovery.CountGameFiles(m.Folder);
            int at = 0;
            while (at < _mods.Count && string.CompareOrdinal(_mods[at].Id, id) < 0) at++;
            _mods.Insert(at, m);
            Version++;
            string manifestPath = Path.Combine(m.Folder, ModManifest.FileName);
            if (!File.Exists(manifestPath))
            {
                if (m.HasFiles)
                {
                    // File-only mod without mod.toml (ffx-rust / FFX Studio layout): off until enabled on Settings › Mods.
                    m.Manifest = new ModManifest { Id = id, Name = id, Version = "", Api = 1, Enabled = false };
                    m.Enabled = _choice(id) ?? false;
                    m.HasScript = false;
                    m.Running = m.Enabled;
                    if (m.Running) _services.Log(id, $"file mod {m.Name} ({m.FileCount} file(s))", false);
                    return m;
                }
                m.Enabled = _choice(id) ?? true;
                return Fail(m, "no mod.toml in the folder");
            }
            if (!IsInsideFolder(m.Folder, manifestPath)) { m.Enabled = _choice(id) ?? true; return Fail(m, "mod.toml points outside the mod's folder"); }
            string text;
            try { text = File.ReadAllText(manifestPath); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { m.Enabled = _choice(id) ?? true; return Fail(m, "mod.toml: " + e.Message); }
            m.Manifest = ModManifest.Parse(text, id, out string error);
            if (m.Manifest == null && m.HasFiles && !File.Exists(Path.Combine(m.Folder, ModManifest.DefaultEntry)))
                m.Manifest = ModManifest.ParseFileMod(text, id, out error);
            if (m.Manifest == null) { m.Enabled = _choice(id) ?? true; return Fail(m, error); }
            m.Name = m.Manifest.Name;
            m.Version = m.Manifest.Version;
            m.Description = m.Manifest.Description;
            m.Enabled = _choice(id) ?? m.Manifest.Enabled;
            if (!m.Enabled) return m;
            string defaultEntryPath = Path.Combine(m.Folder, m.Manifest.Entry.Replace('/', Path.DirectorySeparatorChar));
            if (m.HasFiles && !m.Manifest.ExplicitEntry && !File.Exists(defaultEntryPath))
            {
                // Pure file mod (mod.toml + files/, no main.lua): valid without a Lua script.
                m.HasScript = false;
                m.Running = true;
                _services.Log(id, $"file mod {m.Name} ({m.FileCount} file(s))", false);
                return m;
            }
            m.HasScript = true;
            if (!ReadScript(m, m.Manifest.Entry, out string source, out error)) return Fail(m, error);
            Dictionary<string, object> settings;
            try { settings = Settings(m); }
            catch (MiniToml.ParseError e) { return Fail(m, SettingsFile + " " + e.Message); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return Fail(m, SettingsFile + ": " + e.Message); }
            m.Settings = settings;
            try { Sandbox(m, settings); }
            catch (InterpreterException e) { return Fail(m, "sandbox: " + Message(e)); }
            m.Running = true;
            PushState(m);
            DynValue chunk;
            try { chunk = m.Script.LoadString(source, null, id + "/" + m.Manifest.Entry); }
            catch (InterpreterException e) { return Fail(m, Message(e)); }
            Invoke(m, chunk, m.Args0, LoadBudgetMs, "loading");
            m.WarmCalls = WarmUpCalls; // the handlers' first calls, not the load, get the warm-up
            DrainLoopEventAfterLoad(); // lane B524: a loop start/stop during this load fires its loop_changed now
            if (m.Running) _services.Log(id, $"loaded {m.Name} {m.Version} (mod API {m.Manifest.Api})", false);
            return m;
        }

        private Dictionary<string, object> Settings(Mod m)
        {
            var merged = CloneTable(m.Manifest.Settings);
            MergeSavedModSettings(m, merged);
            string path = Path.Combine(m.Folder, SettingsFile);
            if (File.Exists(path))
            {
                if (!IsInsideFolder(m.Folder, path)) throw new IOException("points outside the mod's folder");
                MergeTables(merged, MiniToml.Parse(File.ReadAllText(path)));
            }
            return merged;
        }

        private static Dictionary<string, object> CloneTable(Dictionary<string, object> src)
        {
            var copy = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kv in src)
                copy[kv.Key] = kv.Value is Dictionary<string, object> sub ? CloneTable(sub) : kv.Value;
            return copy;
        }

        private static void MergeTables(Dictionary<string, object> into, Dictionary<string, object> over)
        {
            foreach (var kv in over)
            {
                if (kv.Value is Dictionary<string, object> subOver && into.TryGetValue(kv.Key, out var cur) && cur is Dictionary<string, object> subInto)
                    MergeTables(subInto, subOver);
                else
                    into[kv.Key] = kv.Value;
            }
        }

        private static bool ReadScript(Mod m, string relative, out string source, out string error)
        {
            source = null;
            if (!ModManifest.SafeScriptPath(relative)) { error = $"'{relative}' is not a .lua file inside the mod's folder"; return false; }
            string path = Path.Combine(m.Folder, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) { error = $"{relative} is missing"; return false; }
            if (!IsInsideFolder(m.Folder, path)) { error = $"{relative}: points outside the mod's folder"; return false; }
            try { source = File.ReadAllText(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { error = relative + ": " + e.Message; return false; }
            // text only: never a precompiled chunk (Lua's own or MoonSharp's dump)
            if (source.StartsWith("\u001bLua", StringComparison.Ordinal) || source.StartsWith(MoonSharp.Interpreter.CoreLib.StringModule.BASE64_DUMP_HEADER, StringComparison.Ordinal))
            { error = relative + ": compiled chunks are not loaded, only Lua source"; return false; }
            error = null;
            return true;
        }

        /// <summary>True only when <paramref name="filePath"/> resolves to a real path strictly inside <paramref name="folder"/>,
        /// refusing file or directory symlinks that escape the mod's folder.</summary>
        public static bool IsInsideFolder(string folder, string filePath)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(filePath)) return false;
            if (Path.DirectorySeparatorChar == '/')
            {
                try
                {
                    string realFolder = RealPathUnix(folder);
                    string realFile = RealPathUnix(filePath);
                    if (realFolder == null || realFile == null) return false;
                    if (realFolder.Length > 1 && realFolder[realFolder.Length - 1] == '/')
                        realFolder = realFolder.TrimEnd('/');
                    if (realFolder == "/") return realFile.Length > 1 && realFile[0] == '/';
                    return realFile.Length > realFolder.Length
                        && realFile.StartsWith(realFolder, StringComparison.Ordinal)
                        && realFile[realFolder.Length] == '/';
                }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
                {
                    return NoReparseEscape(folder, filePath);
                }
            }
            return NoReparseEscape(folder, filePath);
        }

        private static bool NoReparseEscape(string folder, string filePath)
        {
            try
            {
                string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string full = Path.GetFullPath(filePath);
                var cmp = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (full.Length <= root.Length || !full.StartsWith(root, cmp) || full[root.Length] != Path.DirectorySeparatorChar)
                    return false;
                string cur = full;
                while (cur.Length > root.Length)
                {
                    if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0) return false;
                    string parent = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(parent) || parent.Length >= cur.Length) break;
                    cur = parent;
                }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                return false;
            }
        }

        private static string RealPathUnix(string path)
        {
            IntPtr real = realpath(path, IntPtr.Zero);
            if (real == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(real); }
            finally { free(real); }
        }

        [DllImport("libc", EntryPoint = "realpath", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr realpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr resolved);
        [DllImport("libc", EntryPoint = "free", ExactSpelling = true)]
        private static extern void free(IntPtr pointer);

        // ---- the sandbox and API version 1 -------------------------------------------------------------------------

        private void Sandbox(Mod m, Dictionary<string, object> settings)
        {
            var script = new Script(Modules);
            script.Options.DebugPrint = s => ModLog(m, s);
            script.Options.MaxStringLength = MaxStringLength;
            script.Options.NativeStepCheck = m.Budget.Check;
            script.Options.MaxCallDepth = MaxCallDepth;
            script.AttachDebugger(m.Budget);
            m.Script = script;
            var g = script.Globals;
            // no garbage collection on demand (a forced full GC is a long frame), no byte-code dumps, no file loading
            g.Remove("collectgarbage");
            if (g.Get("string").Table is Table str)
            {
                str.Remove("dump");
                str.Set("rep", DynValue.NewCallback((c, a) => StringRep(m, c, a), "rep"));
                GuardStringWork(m, str, "upper");
                GuardStringWork(m, str, "lower");
                GuardStringWork(m, str, "reverse");
                GuardStringWork(m, str, "sub");
                GuardStringWork(m, str, "format");
                GuardStringWork(m, str, "gsub");
                GuardStringWork(m, str, "find");
                GuardStringWork(m, str, "match");
                GuardStringWork(m, str, "byte");
                GuardStringWork(m, str, "unicode");
                GuardStringWork(m, str, "contains");
            }
            // rawset and mutating table.* helpers would write past a read-only view's __newindex: refused on protected tables
            var rawset = g.Get("rawset");
            g.Set("rawset", DynValue.NewCallback((c, a) =>
            {
                DenyReadOnly(a[0], "rawset");
                return c.GetScript().Call(rawset, a.GetArray());
            }, "rawset"));
            if (g.Get("table").Table is Table tbl)
            {
                GuardTableMutator(tbl, "insert");
                GuardTableMutator(tbl, "remove");
                var origSort = tbl.Get("sort");
                if (!origSort.IsNil())
                {
                    tbl.Set("sort", DynValue.NewCallback((c, a) =>
                    {
                        DenyReadOnly(a[0], "table.sort");
                        if (a[0].Type == DataType.Table) m.Budget.Charge(a[0].Table.Length);
                        if (m.SortDepth >= MaxSortDepth)
                            throw new ScriptRuntimeException("table.sort: too deeply nested");
                        m.SortDepth++;
                        try { return c.GetScript().Call(origSort, a.GetArray()); }
                        finally { m.SortDepth--; }
                    }, "sort"));
                }
                tbl.Set("concat", DynValue.NewCallback((c, a) => TableConcat(m, c, a), "concat"));
                var origUnpack = tbl.Get("unpack");
                if (!origUnpack.IsNil())
                {
                    var safeUnpack = DynValue.NewCallback((c, a) => TableUnpack(m, origUnpack, c, a), "unpack");
                    tbl.Set("unpack", safeUnpack);
                    if (!g.Get("unpack").IsNil()) g.Set("unpack", safeUnpack);
                }
            }
            g.Set("print", DynValue.NewCallback((c, a) => { ModLog(m, Join(a)); return DynValue.Nil; }, "print"));
            g.Set("require", DynValue.NewCallback((c, a) => Require(m, a), "require"));
            m.Budget.Begin(LoadBudgetMs);
            try { m.ReadOnly = script.Call(script.LoadString(Prelude, null, "ffxu/prelude")); }
            finally { m.Budget.End(); }

            var ffxu = new Table(script);
            ffxu.Set("api", DynValue.NewNumber(ModManifest.CurrentApi));
            ffxu.Set("id", DynValue.NewString(m.Id));
            ffxu.Set("name", DynValue.NewString(m.Name));
            ffxu.Set("version", DynValue.NewString(m.Version));
            // API 40 (lane B487): who made the mod, read-only
            if (m.Manifest.Api >= 40)
            {
                var authors = new Table(script);
                for (int i = 0; i < m.Manifest.Authors.Length; i++) authors.Set(i + 1, DynValue.NewString(m.Manifest.Authors[i]));
                ffxu.Set("authors", ReadOnly(m, authors, "ffxu.authors"));
            }
            ffxu.Set("log", DynValue.NewCallback((c, a) => { ModLog(m, Join(a)); return DynValue.Nil; }, "log"));
            ffxu.Set("on", DynValue.NewCallback((c, a) => On(m, a), "on"));
            ffxu.Set("off", DynValue.NewCallback((c, a) => Off(m, a), "off"));

            m.State = new Table(script);
            m.Room = new Table(script);
            m.Leader = new Table(script);
            m.PartyData = new Table(script);
            m.State.Set("room", ReadOnly(m, m.Room, "ffxu.state.room"));
            // API 9 (lane B248): a mod written for an older API does not see the lightning table
            if (m.Manifest.Api >= 9)
            {
                m.Lightning = new Table(script);
                m.State.Set("lightning", ReadOnly(m, m.Lightning, "ffxu.state.lightning"));
            }
            // API 10 (lane B270): Kimahri's party/battle status and learnt Ronso Rages (absent from older APIs)
            if (m.Manifest.Api >= 10)
            {
                m.Kimahri = new Table(script);
                m.KimahriRages = new Table(script);
                m.Kimahri.Set("rages", ReadOnly(m, m.KimahriRages, "ffxu.state.kimahri.rages"));
                m.State.Set("kimahri", ReadOnly(m, m.Kimahri, "ffxu.state.kimahri"));
            }
            // API 13 (lane B291): the monster arena's captures and list, and the first three's Capture weapons
            if (m.Manifest.Api >= 13) Api13Tables(m, ffxu);
            // API 41 (lane B473): the arena list's monsters and the room's region, set into ffxu.state before it is wrapped
            if (m.Manifest.Api >= 41) Api41Tables(m);
            // API 50 (lane B506): every list row's fiend name, set into ffxu.state.arena before it is wrapped
            if (m.Manifest.Api >= 50) Api50Tables(m);
            // API 46 (lane B516): the Magic Urn battles' live pick and outcome (absent from older APIs)
            if (m.Manifest.Api >= 46)
            {
                m.MagicUrn = new Table(script);
                m.State.Set("magic_urn", ReadOnly(m, m.MagicUrn, "ffxu.state.magic_urn"));
            }
            if (m.Manifest.Api >= 59) Api59Tables(m); // lane B599 (mp-field-read): ffxu.state.scene
            m.State.Set("party", ReadOnly(m, m.PartyData, "ffxu.state.party"));
            m.State.Set("leader", ReadOnly(m, m.Leader, "ffxu.state.leader"));
            ffxu.Set("state", ReadOnly(m, m.State, "ffxu.state"));

            var ui = new Table(script);
            ui.Set("panel", DynValue.NewCallback((c, a) => Panel(m, a), "panel"));
            ui.Set("hide_panel", DynValue.NewCallback((c, a) => { if (m.Manifest.Api >= 2) UiCall(m, "hide_panel"); _services.SetPanel(m.Id, null, null); return DynValue.Nil; }, "hide_panel"));
            ui.Set("toast", DynValue.NewCallback((c, a) =>
            {
                if (m.Manifest.Api >= 2) UiCall(m, "toast");
                string text = a.AsType(0, "toast", DataType.String).String;
                Toast(m, ModToast(m.Name, text), false, Clip(text, OutputLength)); // the whole of it: the output box (lane B422)
                return DynValue.Nil;
            }, "toast"));
            BattlersTables(m); // lanes B91/B92: every mod
            if (m.Manifest.Api >= 2) Api2(m, ffxu, ui); // lane B91
            if (m.Manifest.Api >= 3) Api3(m, ffxu); // lane B134
            if (m.Manifest.Api >= 5) Api5(m, ffxu); // lane B161
            if (m.Manifest.Api >= 6) Api6(m, ffxu); // lane B172
            if (m.Manifest.Api >= 7) Api7(m, ffxu); // lane B180
            if (m.Manifest.Api >= 8) Api8(m, ffxu); // lane B211
            if (m.Manifest.Api >= 12) Api12(m, ffxu); // lane B290
            if (m.Manifest.Api >= 14) Api14(m, ffxu, ui); // lane B320
            if (m.Manifest.Api >= 17) Api17(m, ffxu); // lane B355
            if (m.Manifest.Api >= 18) Api18(m, ffxu); // lane B365
            if (m.Manifest.Api >= 19) Api19(m, ffxu); // lane B371
            if (m.Manifest.Api >= 20) Api20(m, ffxu); // lane B375
            if (m.Manifest.Api >= 22) Api22(m, ffxu); // lane B391
            if (m.Manifest.Api >= 23) Api23(m, ffxu); // lane B396
            if (m.Manifest.Api >= 26) Api26(m, ffxu); // lane B416
            if (m.Manifest.Api >= 27) Api27(m, ffxu); // lane B399 (25 blitz-scorers-cheat, 26 save-editor-1)
            if (m.Manifest.Api >= 28) Api28(m, ffxu, ui); // lane B421
            if (m.Manifest.Api >= 30) Api30(m, ffxu); // lane B431 (29 grant-spheres)
            if (m.Manifest.Api >= 31) Api31(m, ffxu); // lane B432 (smart-autobattle)
            if (m.Manifest.Api >= 32) Api32(m, ffxu); // lane B412 (capture-float)
            if (m.Manifest.Api >= 35) Api35(m, ffxu); // lane B422 (grant-party-window; 34 is B445 room-flags)
            if (m.Manifest.Api >= 37) Api37(m, ffxu); // lane B436 (33 B449's additions are in Api22 and the event gate)
            if (m.Manifest.Api >= 38) Api38(m, ffxu); // lane B483 (walk-model-mod)
            // API 48 (lane B464): the "flow" window item needs nothing registered here; it is gated where a
            // window's items are read (ModHost.Api48.cs), as the table item (API 35) is.
            if (m.Manifest.Api >= 49) Api49(m, ffxu); // lane B400 (completionist: 47 B518, 48 B464; 39-46 are other lanes')
            if (m.Manifest.Api >= 51) Api51(m, ffxu); // lane B524 (auto-run-until: 50 is B506)
            if (m.Manifest.Api >= 52) Api52(m, ffxu); // lane B537 (arena-region-counts)
            // lane B575 (audit-small-fixes): 53 is B564's, inside ffxu.mix; 54 is B580's, inside ffxu.cheats
            if (m.Manifest.Api >= 55) Api55(m, ffxu);
            if (m.Manifest.Api >= 64) Api64(m, ffxu); // lane mp-overdrive (here, clear of the lines the other multiplayer lanes add)
            if (m.Manifest.Api >= 56) Api56(m, ffxu); // lane B595 (mp-net)
            if (m.Manifest.Api >= 57) Api57(m, ffxu); // lane B596 (mp-bytes: 56 is B595 mp-net)
            if (m.Manifest.Api >= 58) Api58(m, ui); // lane B597 (mp-text-input)
            if (m.Manifest.Api >= 61) Api61(m, ffxu); // lane B611 (mp-battle-api)
            if (m.Manifest.Api >= 62) Api62(m, ffxu); // lane B602 (mp-world-marks)
            if (m.Manifest.Api >= 63) Api63(m, ffxu); // lane B614 (mp-encounters)
            if (m.Manifest.Api >= 66) Api66(m, ffxu, ui); // ui-api66
            if (m.Manifest.Api >= 67) Api67(m, ffxu); // lane menu-instant-select
            ffxu.Set("ui", ReadOnly(m, ui, "ffxu.ui"));

            var request = new Table(script);
            request.Set("speed", DynValue.NewCallback((c, a) => Answer(_services.RequestSpeed(a.AsType(0, "speed", DataType.Number).Number)), "speed"));
            request.Set("pause", DynValue.NewCallback((c, a) => Pause(m, a.AsType(0, "pause", DataType.Boolean).Boolean), "pause"));
            request.Set("quick_save", DynValue.NewCallback((c, a) => Answer(_services.RequestQuickSave()), "quick_save"));
            ffxu.Set("request", ReadOnly(m, request, "ffxu.request"));

            var settingsTable = new Table(script);
            foreach (var kv in settings) settingsTable.Set(kv.Key, ToLuaReadOnly(m, kv.Value, "ffxu.settings." + kv.Key));
            m.SettingsData = settingsTable;
            ffxu.Set("settings", ReadOnly(m, settingsTable, "ffxu.settings"));
            g.Set("ffxu", ReadOnly(m, ffxu, "ffxu"));
        }

        private static void DenyReadOnly(DynValue v, string what)
        {
            if (v.Type == DataType.Table && v.Table.MetaTable is Table meta && meta.RawGet("__metatable") != null)
                throw new ScriptRuntimeException($"{what}: the table is read-only");
        }

        private static void GuardTableMutator(Table tbl, string name)
        {
            var original = tbl.Get(name);
            if (original.IsNil()) return;
            tbl.Set(name, DynValue.NewCallback((c, a) =>
            {
                DenyReadOnly(a[0], "table." + name);
                return c.GetScript().Call(original, a.GetArray());
            }, name));
        }

        private DynValue ReadOnly(Mod m, Table data, string what)
        {
            // review B134: from inside a mod's call (ffxu.data.monster) the call's own budget keeps counting; a Begin/End
            // here would reset it and then switch it off, so the rest of that call could loop for ever.
            // Lane B396: the wrapping is FFXU's work, not the mod's: it is credited to the call (ModBudget.BeginHost), so a
            // result of many rows (a scan of 2,000 saves) no longer spends the mod's own milliseconds
            if (m.Budget.Active)
            {
                m.Budget.BeginHost();
                try { return m.Script.Call(m.ReadOnly, DynValue.NewTable(data), DynValue.NewString(what)); }
                finally { m.Budget.EndHost(); }
            }
            m.Budget.Begin(LoadBudgetMs);
            try { return m.Script.Call(m.ReadOnly, DynValue.NewTable(data), DynValue.NewString(what)); }
            finally { m.Budget.End(); }
        }

        private DynValue ToLuaReadOnly(Mod m, object value, string what)
        {
            switch (value)
            {
                case string s: return DynValue.NewString(s);
                case long l: return DynValue.NewNumber(l);
                case double d: return DynValue.NewNumber(d);
                case bool b: return DynValue.NewBoolean(b);
                case List<object> list:
                {
                    var t = new Table(m.Script);
                    for (int i = 0; i < list.Count; i++) t.Set(i + 1, ToLuaReadOnly(m, list[i], what));
                    return ReadOnly(m, t, what);
                }
                case Dictionary<string, object> dict:
                {
                    var t = new Table(m.Script);
                    foreach (var kv in dict) t.Set(kv.Key, ToLuaReadOnly(m, kv.Value, what + "." + kv.Key));
                    return ReadOnly(m, t, what);
                }
                default: return DynValue.Nil;
            }
        }

        private static void GuardStringWork(Mod m, Table str, string name)
        {
            var original = str.Get(name);
            if (original.Type != DataType.ClrFunction) return;
            var fn = original.Callback.ClrCallback;
            str.Set(name, DynValue.NewCallback((c, a) =>
            {
                long chars = 0;
                for (int i = 0; i < a.Count; i++)
                    if (a[i].Type == DataType.String) chars += a[i].String.Length;
                if (chars >= 256) m.Budget.Charge(chars >> 4);
                var res = fn(c, a);
                if (res.Type == DataType.String && res.String.Length >= 256) m.Budget.Charge(res.String.Length >> 4);
                else if (res.Type == DataType.Tuple && res.Tuple.Length > 0 && res.Tuple[0].Type == DataType.String && res.Tuple[0].String.Length >= 256)
                    m.Budget.Charge(res.Tuple[0].String.Length >> 4);
                return res;
            }, name));
        }

        private static DynValue StringRep(Mod m, ScriptExecutionContext c, CallbackArguments a)
        {
            string s = a.AsType(0, "rep", DataType.String).String;
            double n = a.AsType(1, "rep", DataType.Number).Number;
            var sepValue = a.AsType(2, "rep", DataType.String, true);
            string sep = sepValue.IsNil() ? "" : sepValue.String;
            if (double.IsNaN(n)) throw new ScriptRuntimeException("string.rep: count must be a number");
            if (s.Length == 0 && sep.Length == 0 || n < 1) return DynValue.NewString("");
            if (double.IsPositiveInfinity(n)) throw new ScriptRuntimeException("string.rep: the result would be over 1 MiB");
            double size = n * s.Length + (n - 1) * sep.Length;
            if (!(size <= MaxStringLength)) throw new ScriptRuntimeException("string.rep: the result would be over 1 MiB");
            int count = (int)n;
            m.Budget.Charge(Math.Max(count, (long)size >> 4));
            var b = new StringBuilder((int)size);
            for (int i = 0; i < count; i++) { if (i != 0) b.Append(sep); b.Append(s); }
            return DynValue.NewString(b.ToString());
        }

        private static int TableLength(ScriptExecutionContext c, DynValue vlist)
        {
            DynValue meta = c.GetMetamethod(vlist, "__len");
            if (meta == null) return vlist.Table.Length;
            double? len = c.GetScript().Call(meta, vlist).CastToNumber();
            if (len == null) throw new ScriptRuntimeException("object length is not a number");
            return (int)len.Value;
        }

        private static DynValue TableConcat(Mod m, ScriptExecutionContext c, CallbackArguments a)
        {
            DynValue vlist = a.AsType(0, "concat", DataType.Table, false);
            DynValue vsep = a.AsType(1, "concat", DataType.String, true);
            DynValue vstart = a.AsType(2, "concat", DataType.Number, true);
            DynValue vend = a.AsType(3, "concat", DataType.Number, true);
            Table list = vlist.Table;
            string sep = vsep.IsNil() ? "" : vsep.String;
            int start = vstart.IsNilOrNan() ? 1 : (int)vstart.Number;
            int end = vend.IsNilOrNan() ? TableLength(c, vlist) : (int)vend.Number;
            if (end < start) return DynValue.NewString("");
            var sb = new StringBuilder();
            int steps = 0;
            for (int i = start; i <= end; i++)
            {
                if ((++steps & 255) == 0) m.Budget.Check();
                DynValue v = list.Get(i);
                if (v.IsNil() && list.MetaTable != null)
                {
                    DynValue idx = list.MetaTable.Get("__index");
                    if (idx.Type == DataType.Table) v = idx.Table.Get(i);
                    else if (idx.Type == DataType.Function || idx.Type == DataType.ClrFunction) v = c.Call(idx, vlist, DynValue.NewNumber(i));
                }
                if (v.Type != DataType.Number && v.Type != DataType.String)
                    throw new ScriptRuntimeException("invalid value ({1}) at index {0} in table for 'concat'", i, v.Type.ToLuaTypeString());
                string s = v.ToPrintString();
                long add = (i != start ? (long)sep.Length : 0) + s.Length;
                if ((long)sb.Length + add > MaxStringLength)
                    throw new ScriptRuntimeException("table.concat: the result would be over 1 MiB");
                if (add >= 256) m.Budget.Charge(add >> 4);
                if (i != start) sb.Append(sep);
                sb.Append(s);
            }
            return DynValue.NewString(sb.ToString());
        }

        private static DynValue TableUnpack(Mod m, DynValue original, ScriptExecutionContext c, CallbackArguments a)
        {
            DynValue vlist = a.AsType(0, "unpack", DataType.Table, false);
            DynValue vi = a.AsType(1, "unpack", DataType.Number, true);
            DynValue vj = a.AsType(2, "unpack", DataType.Number, true);
            if (!vi.IsNil() && (double.IsNaN(vi.Number) || double.IsInfinity(vi.Number))
                || !vj.IsNil() && (double.IsNaN(vj.Number) || double.IsInfinity(vj.Number)))
                throw new ScriptRuntimeException("table.unpack: index out of range");
            long ii = vi.IsNil() ? 1 : (long)vi.Number;
            long ij = vj.IsNil() ? TableLength(c, vlist) : (long)vj.Number;
            if (ij >= ii && ij - ii + 1 > MaxUnpack)
                throw new ScriptRuntimeException($"table.unpack: too many results to unpack (max {MaxUnpack})");
            if (ij >= ii) m.Budget.Charge(ij - ii + 1);
            return c.GetScript().Call(original, a.GetArray());
        }

        private DynValue Require(Mod m, CallbackArguments a)
        {
            string name = a.AsType(0, "require", DataType.String).String;
            if (!ModuleName.IsMatch(name)) throw new ScriptRuntimeException($"require: '{name}' is not a module name (letters, digits, _ and dots)");
            if (m.Required.TryGetValue(name, out var done))
                return done ?? throw new ScriptRuntimeException($"require: '{name}' requires itself (a loop)");
            string relative = name.Replace('.', '/') + ".lua";
            if (!ReadScript(m, relative, out string source, out string error)) throw new ScriptRuntimeException("require: " + error);
            var chunk = m.Script.LoadString(source, null, m.Id + "/" + relative);
            m.Required[name] = null; // loading: a require of it from inside is a loop
            DynValue result;
            try { result = m.Script.Call(chunk).ToScalar(); }
            catch { m.Required.Remove(name); throw; }
            if (result.IsNil()) result = DynValue.True;
            m.Required[name] = result;
            return result;
        }

        private static int EventIndex(string name)
        {
            for (int i = 0; i < EventNames.Length; i++) if (EventNames[i] == name) return i;
            return -1;
        }

        private DynValue On(Mod m, CallbackArguments a)
        {
            string name = a.AsType(0, "on", DataType.String).String;
            var fn = a[1];
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction) throw new ScriptRuntimeException("ffxu.on: the handler must be a function");
            int e = EventIndex(name);
            if (e < 0) throw new ScriptRuntimeException($"ffxu.on: no event '{name}' (events: {string.Join(", ", EventNames)})");
            // the newest gate first, so the message names the API the event came in
            if (e >= FirstApi65Event && m.Manifest.Api < 65) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 65 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi63Event && m.Manifest.Api < 63) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 63 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi59Event && m.Manifest.Api < 59) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 59 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi56Event && m.Manifest.Api < 56) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 56 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi51Event && m.Manifest.Api < 51) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 51 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi46Event && m.Manifest.Api < 46) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 46 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi41Event && m.Manifest.Api < 41) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 41 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi38Event && m.Manifest.Api < 38) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 38 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi35Event && m.Manifest.Api < 35) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 35 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi33Event && m.Manifest.Api < 33) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 33 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi31Event && m.Manifest.Api < 31) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 31 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi28Event && m.Manifest.Api < 28) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 28 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi18Event && m.Manifest.Api < 18) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 18 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi17Event && m.Manifest.Api < 17) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 17 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi13Event && m.Manifest.Api < 13) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 13 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi10Event && m.Manifest.Api < 10) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 10 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi9Event && m.Manifest.Api < 9) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 9 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi6Event && m.Manifest.Api < 6) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 6 (mod.toml says api = {m.Manifest.Api})");
            if (e >= FirstApi2Event && m.Manifest.Api < 2) throw new ScriptRuntimeException($"ffxu.on: '{name}' is mod API 2 (mod.toml says api = {m.Manifest.Api})");
            (m.Handlers[e] ??= new List<DynValue>()).Add(fn);
            return DynValue.Nil;
        }

        private DynValue Off(Mod m, CallbackArguments a)
        {
            string name = a.AsType(0, "off", DataType.String).String;
            var fn = a[1];
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction) throw new ScriptRuntimeException("ffxu.off: the handler must be a function");
            int e = EventIndex(name);
            if (e < 0) throw new ScriptRuntimeException($"ffxu.off: no event '{name}'");
            var list = m.Handlers[e];
            if (list == null) return DynValue.False;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].Equals(fn)) { list[i] = null; m.HandlersDirty = true; return DynValue.True; }
            return DynValue.False;
        }

        private readonly List<string> _lines = new List<string>();

        private DynValue Panel(Mod m, CallbackArguments a)
        {
            if (m.Manifest.Api >= 2) UiCall(m, "panel");
            string title = Clip(a.AsType(0, "panel", DataType.String).String, TitleLength);
            var body = a[1];
            _lines.Clear();
            int given = 0;
            if (body.Type == DataType.String)
            {
                var lines = body.String.Split('\n');
                given = lines.Length;
                if (given > PanelLines && lines[given - 1].Length == 0) given--; // the text ends with a line's end
                for (int i = 0; i < given && i < PanelLines; i++) _lines.Add(Clip(lines[i], PanelLineLength));
            }
            else if (body.Type == DataType.Table)
            {
                given = body.Table.Length;
                for (int i = 1; i <= given && i <= PanelLines; i++) _lines.Add(Clip(body.Table.Get(i).ToPrintString(), PanelLineLength));
            }
            else if (!body.IsNil()) throw new ScriptRuntimeException("ffxu.ui.panel: the lines must be a table of strings or one string");
            if (given > PanelLines) _lines.Add(CutNote(given - PanelLines, "line", "a panel keeps its first " + PanelLines)); // lane B610
            _services.SetPanel(m.Id, title, _lines);
            return DynValue.Nil;
        }

        private DynValue Pause(Mod m, bool on)
        {
            string refused = _services.RequestPause(m, on);
            if (refused == null) m.PauseHeld = on;
            return Answer(refused);
        }

        private static DynValue Answer(string refused) =>
            refused == null ? DynValue.True : DynValue.NewTuple(DynValue.False, DynValue.NewString(refused));

        /// <summary>Lane B610: what a cap left out, in the words every cap uses (a chart's since B464): "3 more rows are not
        /// shown: a list keeps its first 64."</summary>
        internal static string CutNote(int cut, string what, string keeps) =>
            cut.ToString(System.Globalization.CultureInfo.InvariantCulture) + " more " + what + (cut == 1 ? " is" : "s are") + " not shown: " + keeps + ".";

        /// <summary>
        /// <paramref name="s"/> as at most <paramref name="most"/> characters: whole when it fits, else its first
        /// <paramref name="most"/> - 1 and an ellipsis. Never between the two halves of a sign outside the Basic
        /// Multilingual Plane (an emoji: B379's review): a lone half draws as a broken character. Both halves go.
        /// </summary>
        private static string Clip(string s, int most) =>
            s == null ? "" : s.Length <= most ? s : s.Substring(0, most >= 2 && char.IsLowSurrogate(s[most - 1]) ? most - 2 : most - 1) + "…";

        /// <summary>
        /// The one way the host shows a toast (lane B379): <paramref name="row"/> goes to the pickup feed, cut to its
        /// one row (<see cref="ModToast"/>, <see cref="FitToast"/>), and is remembered as the mod's. When
        /// <paramref name="whole"/> is given (what was said, before the cut), the Esc › Mods page's note shows that
        /// instead: it has the room (lane B290, <see cref="ToastWhole"/>).
        /// </summary>
        private void Toast(Mod m, string row, bool error, string whole = null)
        {
            m.ToastWhole = Clip(whole ?? row, ToastLength);
            m.ToastOutput = Clip(whole ?? row, OutputLength); // lane B422: whole, for the Mods page's output box
            _services.Toast(m.Id, row, error);
        }

        /// <summary>A mod's last toast as it was said, before the pickup feed's row cut it; "" before its first one.</summary>
        public string ToastWhole(string modId) => Find(modId)?.ToastWhole ?? "";

        /// <summary>
        /// Lane B422: a mod's last toast whole, as it was said (at most <see cref="OutputLength"/> characters), for the Mods
        /// page's output box; "" before its first one.
        /// </summary>
        public string ToastOutput(string modId) => Find(modId)?.ToastOutput ?? "";

        private static string Join(CallbackArguments a)
        {
            if (a.Count == 1) return a[0].ToPrintString();
            var b = new StringBuilder();
            for (int i = 0; i < a.Count; i++) { if (i > 0) b.Append('\t'); b.Append(a[i].ToPrintString()); }
            return b.ToString();
        }

        private void ModLog(Mod m, string text)
        {
            int second = (int)_clock();
            if (second != m.LogSecond) { m.LogSecond = second; m.LogLines = 0; }
            if (++m.LogLines > LogLinesPerSecond)
            {
                if (m.LogLines == LogLinesPerSecond + 1) _services.Log(m.Id, $"more than {LogLinesPerSecond} lines this second: the rest are dropped", true);
                return;
            }
            _services.Log(m.Id, Clip(text, 2000), false);
        }

        // ---- running ------------------------------------------------------------------------------------------------

        /// <summary>Whether any running mod handles <paramref name="e"/> (a frame event costs nothing without one).</summary>
        public bool Handles(ModEvent e)
        {
            foreach (var m in _mods) if (m.Running && m.Handlers[(int)e] is { Count: > 0 }) return true;
            return false;
        }

        /// <summary>Whether one mod handles <paramref name="e"/> (the per-mod form of <see cref="Handles"/>).</summary>
        public bool Handles(string modId, ModEvent e)
        {
            var m = Find(modId);
            return m != null && m.Running && m.Handlers[(int)e] is { Count: > 0 };
        }

        public void Fire(ModEvent e) => Fire(e, DynValue.Nil, DynValue.Nil, DynValue.Nil, 0);
        public void Fire(ModEvent e, double a) => Fire(e, DynValue.NewNumber(a), DynValue.Nil, DynValue.Nil, 1);
        public void Fire(ModEvent e, double a, string b) => Fire(e, DynValue.NewNumber(a), DynValue.NewString(b ?? ""), DynValue.Nil, 2);
        public void Fire(ModEvent e, string a) => Fire(e, DynValue.NewString(a ?? ""), DynValue.Nil, DynValue.Nil, 1);
        public void Fire(ModEvent e, string a, string b) =>
            Fire(e, DynValue.NewString(a ?? ""), DynValue.NewString(b ?? ""), DynValue.Nil, 2);
        public void Fire(ModEvent e, bool a) => Fire(e, a ? DynValue.True : DynValue.False, DynValue.Nil, DynValue.Nil, 1);
        public void Fire(ModEvent e, double a, double b, string c) =>
            Fire(e, DynValue.NewNumber(a), DynValue.NewNumber(b), DynValue.NewString(c ?? ""), 3);
        public void Fire(ModEvent e, string a, double b, string c) =>
            Fire(e, DynValue.NewString(a ?? ""), DynValue.NewNumber(b), DynValue.NewString(c ?? ""), 3);
        public void Fire(ModEvent e, double a, double b, double c) =>
            Fire(e, DynValue.NewNumber(a), DynValue.NewNumber(b), DynValue.NewNumber(c), 3);

        private void Fire(ModEvent e, DynValue a, DynValue b, DynValue c, int count)
        {
            // Lane B524: a loop transition owed from an earlier mod call (queued by ffxu.loop start/stop,
            // which run inside a budgeted call) goes out first; DrainLoopEvent clears its own flag before
            // re-entering here, so this cannot recurse.
            if (e != ModEvent.LoopChanged) DrainLoopEvent();
            int index = (int)e;
            double budget = e == ModEvent.Frame ? FrameBudgetMs : EventBudgetMs;
            // Lane B478: the tail opens before any handler runs: a mod words the battle's last capture in battle_end,
            // when the battle's flag is already down
            if (e == ModEvent.BattleEnd) BeginBattleTail();
            else if (e == ModEvent.BattleStart || e == ModEvent.RoomEnter) EndBattleTail();
            string what = EventNames[index];
            for (int i = 0; i < _mods.Count; i++)
            {
                var m = _mods[i];
                var list = m.Handlers[index];
                if (!m.Running || list == null || list.Count == 0) continue;
                PushState(m);
                int modCount = e == ModEvent.BattleEnd && m.Manifest.Api < 2 && count > 1 ? 1 : count;
                var args = modCount == 0 ? m.Args0 : modCount == 1 ? m.Args1 : modCount == 2 ? m.Args2 : m.Args3;
                if (modCount > 0) args[0] = a;
                if (modCount > 1) args[1] = b;
                if (modCount > 2) args[2] = c;
                int n = list.Count; // handlers added during the dispatch run from the next one
                bool emptied = false; // a slot ffxu.off emptied before this dispatch (from any event's handler)
                for (int h = 0; h < n && m.Running; h++)
                    if (list[h] is { } fn) Invoke(m, fn, args, budget, what);
                    else emptied = true;
                DropEmptied(m, list, emptied);
            }
            if (e == ModEvent.BattleEnd) _badges.ClearAll();
            EventFired?.Invoke(e);
        }

        /// <summary>
        /// Drops the slots <c>ffxu.off</c> emptied in this event's handler list. A handler that removes itself does so
        /// behind the dispatch loop (the mod's <c>HandlersDirty</c> flag says so). A handler of another event that
        /// removes one of this event's handlers leaves a null the loop steps over: that is what
        /// <paramref name="emptied"/> counts. (B522 review: the flag is the mod's, not the list's. The other event's
        /// dispatch reset it while the null stayed, so the host went on answering <see cref="Handles"/> with true and
        /// pushing the state to the mod on every update, with no handler to call.)
        /// </summary>
        private static void DropEmptied(Mod m, List<DynValue> list, bool emptied)
        {
            if (emptied || m.HandlersDirty) { list.RemoveAll(x => x == null); m.HandlersDirty = false; }
        }

        private void Invoke(Mod m, DynValue fn, DynValue[] args, double budgetMs, string what) =>
            Ask(m, fn, args, budgetMs, what);

        /// <summary>API 66: <see cref="Invoke"/> for a handler the player caused (a click, a change, a key, a menu row, an answer), and
        /// for nothing else: it may ask a question and copy text (<see cref="ModPlayerHandler"/>).</summary>
        private void InvokeByPlayer(Mod m, DynValue fn, DynValue[] args, string what) =>
            Ask(m, fn, args, EventBudgetMs, what, byPlayer: true);

        /// <summary>
        /// Lane B422: <see cref="Invoke"/> with the handler's answer: its first return value (nil when it gave none, or the
        /// mod stopped on the way; the same failures stop it, under the same budget).
        /// <para>Review B485: a call counts as the mod running (<see cref="Mod.Runs"/>) unless the reader says it must not
        /// (<paramref name="counts"/> false): an ask that cannot change what the mod would answer next time.</para>
        /// <para>API 66: every call is the game's unless its caller says that the player caused it
        /// (<paramref name="byPlayer"/>), also one that a player's handler sets off (an event raised inside a click).</para>
        /// </summary>
        private DynValue Ask(Mod m, DynValue fn, DynValue[] args, double budgetMs, string what, bool counts = true, bool byPlayer = false)
        {
            using var caused = Player.Enter(byPlayer ? m.Id : null);
            if (counts) m.Runs++;
            if (m.WarmCalls > 0) { m.WarmCalls--; budgetMs = Math.Max(budgetMs, LoadBudgetMs); }
            long telemetryStart = FFXU.Runtime.TelemetryProbe.Begin();
            m.Budget.Begin(budgetMs);
            try
            {
                var answer = m.Script.Call(fn, args);
                if (m.Budget.Tripped) Fail(m, Describe(m, null, what));
                else if (m.UiFrame == _frame && m.UiCalls > UiCallsPerFrame)
                    Fail(m, $"{what}: more than {UiCallsPerFrame} UI calls this frame (its UI budget)");
                else return answer.ToScalar();
            }
            catch (InterpreterException e) { Fail(m, Describe(m, e, what)); }
            catch (Exception e) { Fail(m, $"{what}: {e.GetType().Name}: {e.Message}"); }
            finally
            {
                m.Budget.End();
                if (telemetryStart != 0L)
                {
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - telemetryStart;
                    if (dt > 0L) m.FrameTicks += dt;
                }
            }
            return DynValue.Nil;
        }

        /// <summary>Why a call failed. Lane B396: a call stopped for its time budget says so plainly (the page, the toast
        /// and the log lead with <see cref="TookTooLong"/>), and the detail (which call, which budget) follows.</summary>
        private static string Describe(Mod m, InterpreterException e, string what)
        {
            if (!m.Budget.Tripped) return $"{what}: {Message(e)}";
            m.StoppedForBudget = true;
            return $"{TookTooLong} ({what}: over its {m.Budget.BudgetMs:0.#} ms budget)";
        }

        private static string Message(InterpreterException e) => string.IsNullOrEmpty(e.DecoratedMessage) ? e.Message : e.DecoratedMessage;

        private Mod Fail(Mod m, string error)
        {
            Stop(m);
            m.Error = error ?? "failed";
            Version++;
            _services.Log(m.Id, m.Error, true);
            // lane B396: a budget stop is told plainly, the mod's name first; the detail is on the page and in the log
            string whole = m.StoppedForBudget ? $"{m.Name} {TookTooLong}" : $"Mod {m.Name} stopped: {Clip(m.Error, ToastLength)}";
            // The mod's name is the news here (its error is on the Mods page and in the log), so this one is cut where the
            // row ends, name first; a "who: what" toast puts what first (FitToast)
            Toast(m, CutTo(whole, ToastRoom, true), true, whole);
            return m;
        }

        /// <summary>Stops a mod: its handlers, panel and pause go, and its Lua state with them.</summary>
        private void Stop(Mod m, bool keepSettings = false)
        {
            bool was = m.Running || m.Script != null;
            if (m.Script != null && m.Store != null) KeepStore(m);
            StopApi2(m);
            StopApi3(m);
            StopApi5(m);
            StopApi6(m);
            StopApi12(m); // lane B290
            StopApi14(m, keepSettings); // lane B320 / B357
            StopApi20(m); // lane B375
            StopApi21(m); // lane B384
            StopApi22(m); // lane B391
            StopApi23(m); // lane B396
            StopApi28(m); // lane B421
            StopApi30(m); // lane B431
            StopApi31(m); // lane B432
            StopApi35(m); // lane B422
            StopApi37(m); // lane B436
            StopApi38(m); // lane B483
            StopApi49(m); // lane B400 (completionist)
            StopApi41(m); // lane B473
            StopApi50(m); // lane B506
            StopApi51(m); // lane B524
            StopApi64(m); // lane mp-overdrive
            StopApi56(m); // lane B595
            StopApi59(m); // lane B599
            StopApi60(m); // lane B600 (mp-figures)
            StopApi61(m); // lane B611
            StopApi62(m); // lane B602
            StopApi63(m); // lane B614
            StopApi66(m);
            StopApi67(m); // lane menu-instant-select
            StopApi69(m); // lane mp-scene-actors
            m.Running = false;
            for (int i = 0; i < m.Handlers.Length; i++) m.Handlers[i] = null;
            m.Required.Clear();
            m.Members.Clear();
            m.Pushed.Party.Clear();
            m.Pushed.Battlers.Clear();
            m.Pushed.KimahriRages.Clear();
            m.State = m.Room = m.Leader = m.PartyData = m.Lightning = m.Kimahri = m.KimahriRages = m.MagicUrn = null;
            m.Arena = m.ArenaCaptures = m.ArenaAreas = m.ArenaSpecies = m.Capture = m.CaptureMembers = m.CaptureWeapons = null;
            m.ReadOnly = null;
            m.Script = null;
            m.PushedOnce = false;
            if (m.PauseHeld) { _services.RequestPause(m, false); m.PauseHeld = false; }
            if (was) _services.SetPanel(m.Id, null, null);
        }

        // ---- ffxu.state ---------------------------------------------------------------------------------------------

        /// <summary>Copies the fields of <see cref="State"/> that changed since the mod last saw them into its tables.</summary>
        private void PushState(Mod m)
        {
            if (!m.Running || m.State == null) return;
            var s = _state;
            var p = m.Pushed;
            bool all = !m.PushedOnce;
            m.PushedOnce = true;
            if (all || p.Map != s.Map)
            {
                p.Map = s.Map;
                var mapVal = DynValue.NewNumber(s.Map);
                m.State.Set("map", mapVal);
                m.Room.Set("id", mapVal);
            }
            if (all || !string.Equals(p.MapName, s.MapName, StringComparison.Ordinal))
            {
                p.MapName = s.MapName;
                var nameVal = DynValue.NewString(s.MapName ?? "");
                m.State.Set("map_name", nameVal);
                m.Room.Set("name", nameVal);
            }
            if (all || !string.Equals(p.Level, s.Level, StringComparison.Ordinal))
            {
                p.Level = s.Level;
                string level = s.Level ?? "";
                m.Room.Set("level", DynValue.NewString(level));
                m.Room.Set("key", DynValue.NewString(ShortLevel(level)));
            }
            if (all || p.Update != s.Update) { p.Update = s.Update; m.State.Set("update", DynValue.NewNumber(s.Update)); }
            if (all || p.GameTime != s.GameTime) { p.GameTime = s.GameTime; m.State.Set("game_time", DynValue.NewNumber(s.GameTime)); }
            if (all || p.Speed != s.Speed) { p.Speed = s.Speed; m.State.Set("speed", DynValue.NewNumber(s.Speed)); }
            Flag(m, all, ref p.Paused, s.Paused, "paused");
            Flag(m, all, ref p.Battle, s.Battle, "battle");
            Flag(m, all, ref p.Movie, s.Movie, "movie");
            Flag(m, all, ref p.Menu, s.Menu, "menu");
            Flag(m, all, ref p.Control, s.Control, "control");
            bool hadLeader = p.HasLeader;
            PushLeader(m, s, p, all); // lane B599: kept numbers, so a walking leader allocates nothing
            p.HasLeader = s.HasLeader;
            for (int i = 0; i < s.Party.Count; i++)
            {
                var now = s.Party[i];
                if (i >= p.Party.Count)
                {
                    var data = new Table(m.Script);
                    m.Members.Add(data);
                    p.Party.Add(default);
                    m.PartyData.Set(i + 1, ReadOnly(m, data, "ffxu.state.party[" + (i + 1) + "]"));
                    Member(m.Members[i], now, default, true);
                }
                else Member(m.Members[i], now, p.Party[i], all);
                p.Party[i] = now;
            }
            while (p.Party.Count > s.Party.Count)
            {
                int last = p.Party.Count - 1;
                m.PartyData.Remove(last + 1);
                m.Members.RemoveAt(last);
                p.Party.RemoveAt(last);
            }
            if (m.Battlers != null) PushBattlers(m, all);
            if (m.Manifest.Api >= 2) PushState2(m, all);
            if (m.Manifest.Api >= 9) PushState9(m, all);
            if (m.Manifest.Api >= 10) PushState10(m, all);
            if (m.Manifest.Api >= 13) PushState13(m, all);
            if (m.Manifest.Api >= 14) PushState14(m, all);
            if (m.Manifest.Api >= 15) PushState15(m, all);
            if (m.Manifest.Api >= 17) PushState17(m, all);
            if (m.Manifest.Api >= 18) PushState18(m, all);
            if (m.Manifest.Api >= 28) Flag(m, all, ref p.MixMenu, s.MixMenu, "mix_menu");
            if (m.Manifest.Api >= 31) PushState31(m, all);
            if (m.Manifest.Api >= 41) PushState41(m, all); // lane B473 (39 is another lane's)
            if (m.Manifest.Api >= 50) PushState50(m, all); // lane B506
            if (m.Manifest.Api >= 46) PushState46(m, all); // lane B516
            if (m.Manifest.Api >= 59) PushState59(m, all, hadLeader); // lane B599
            if (m.Manifest.Api >= 65) PushState65(m, all); // lane B609
            if (m.Manifest.Api >= 6) PushMotions(m, all);
        }

        private static void Member(Table t, ModPartyMember now, ModPartyMember was, bool all)
        {
            if (all || now.Index != was.Index) t.Set("index", DynValue.NewNumber(now.Index));
            if (all || !ReferenceEquals(now.Name, was.Name)) t.Set("name", DynValue.NewString(now.Name ?? ""));
            if (all || now.Hp != was.Hp) t.Set("hp", DynValue.NewNumber(now.Hp));
            if (all || now.MaxHp != was.MaxHp) t.Set("max_hp", DynValue.NewNumber(now.MaxHp));
            if (all || now.Mp != was.Mp) t.Set("mp", DynValue.NewNumber(now.Mp));
            if (all || now.MaxMp != was.MaxMp) t.Set("max_mp", DynValue.NewNumber(now.MaxMp));
        }

        private static void Flag(Mod m, bool all, ref bool was, bool now, string key)
        {
            if (!all && was == now) return;
            was = now;
            m.State.Set(key, now ? DynValue.True : DynValue.False);
        }

        private static readonly char[] PathSeparators = { '/', '\\' };

        private static string ShortLevel(string level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "";
            string trimmed = level.Trim().TrimEnd(PathSeparators);
            int slash = trimmed.LastIndexOfAny(PathSeparators);
            return slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
        }
    }
}
