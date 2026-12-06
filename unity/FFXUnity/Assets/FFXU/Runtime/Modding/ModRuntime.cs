// FFXU (lane B62, lua-mods): runs the Lua mods in the game (state, events, UI, requests, live reload, Mods page).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// The Lua mods in the game (docs/modding.md): loads the mods of <c>&lt;data&gt;/mods</c> (<c>--mods-dir=</c> for
    /// another folder) once the game runs, fills <c>ffxu.state</c> from each new snapshot, raises the events
    /// (<c>update</c> per game update, <c>frame</c> per drawn frame, <c>map_loaded</c>, <c>battle_start</c>,
    /// <c>battle_end</c>, <c>menu_opened</c>), draws the panels and toasts, answers the requests, and reloads a mod whose
    /// files changed at the next frame (a file watcher with a poll every 2 s behind it). Off with <c>--no-mods</c> or the
    /// Mods page's switch; automated runs have it off unless they ask (<see cref="UserSettings.ModsForRun"/>).
    /// </summary>
    [DefaultExecutionOrder(150)] // after the game UI (100) has read the snapshot
    public sealed class ModRuntime : MonoBehaviour, IModServices
    {
        public static ModRuntime Instance { get; private set; }
        /// <summary>Seconds a changed file waits for more changes before its mod reloads (editors save in steps).</summary>
        public const double Debounce = 0.25, PollEvery = 2.0;

        private readonly ModState _state = new ModState();
        private ModHost _host;
        private ModPanels _panels;
        private FileSystemWatcher _watcher;
        private readonly object _changedLock = new object();
        private readonly HashSet<string> _changed = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly List<string> _due = new List<string>();
        private readonly List<string> _order = new List<string>();
        private long _changedAt;
        private double _nextPoll;
        private bool _rescan, _loaded, _on;
        private long _lastUpdate = -1;
        private int _lastMap = -1, _pageVersion = -1;
        private bool _wasBattle, _wasMenu, _readFirst;
        private double _battleStarted;
        private string _mapNameLanguage = "";
        private int _mapNamePlace = int.MinValue;
        private readonly Dictionary<int, string> _placeNames = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _memberNames = new Dictionary<int, string>();
        private readonly Dictionary<int, byte[]> _memberBytes = new Dictionary<int, byte[]>();
        private double _nextPlace;

        /// <summary>The mods' folder for this run.</summary>
        public static string Folder => FolderOverride ?? (GameSettings.Arg("mods-dir") is { Length: > 0 } dir ? Path.GetFullPath(dir) : Path.Combine(Paths.Data, "mods"));
        /// <summary>The self-test's own mods folder (set before the game starts).</summary>
        internal static string FolderOverride;
        /// <summary>The cost run's switch: the loader off whatever the settings say (its mods unloaded).</summary>
        internal static bool ForceOff;
        public ModHost Host => _host;
        public ModState State => _state;
        /// <summary>Mods were loaded in this run (the loader is on).</summary>
        public bool On => _on;
        /// <summary>Reloads done so far (each mod reloaded by a change counts once), for the self-test.</summary>
        public int Reloads { get; private set; }
        /// <summary>The text of a mod's panel, for the self-test.</summary>
        public string PanelText(string id) => _panels?.Text(id);
        /// <summary>Toasts shown, in order, for the self-test.</summary>
        public readonly List<string> Toasts = new List<string>();
        /// <summary>The main-thread time of this component per frame, the last frame (stopwatch ticks), for the cost run.</summary>
        public long LastFrameTicks { get; private set; }
        /// <summary>Bytes this component allocated on the main thread the last frame (-1 where the runtime can't say).</summary>
        public long LastFrameBytes { get; private set; } = -1;
        private static bool _bytesWork = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            var go = new GameObject("FFXU mods");
            DontDestroyOnLoad(go);
            go.AddComponent<ModRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            _host = new ModHost(this, _state, Choice, () => Time.realtimeSinceStartupAsDouble);
            PublishPage();
        }

        private static bool? Choice(string id)
        {
            var s = UserSettings.Current;
            if (Array.IndexOf(s.DisabledMods, id) >= 0) return false;
            if (Array.IndexOf(s.EnabledMods, id) >= 0) return true;
            return null;
        }

        // This run's override, read once (the command line doesn't change; reading it allocates): on whatever the switch
        // says, or on only while the switch is on.
        private static bool? _forcedOn, _allowed;
        /// <summary>Whether the loader runs now: the saved switch with this run's override.</summary>
        private static bool Wanted()
        {
            if (ForceOff) return false;
            _forcedOn ??= UserSettings.ModsForRun(false, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated);
            _allowed ??= UserSettings.ModsForRun(true, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated);
            return _forcedOn.Value || _allowed.Value && UserSettings.Current.Mods;
        }

        private void LateUpdate()
        {
            long bytes = Bytes();
            long began = Stopwatch.GetTimestamp();
            try { Tick(); }
            catch (Exception e) { Debug.LogException(e); }
            LastFrameTicks = Stopwatch.GetTimestamp() - began;
            LastFrameBytes = bytes < 0 ? -1 : Bytes() - bytes;
        }

        private void Tick()
        {
            if (_pageVersion != _host.Version) PublishPage();
            bool wanted = Wanted();
            if (!wanted) { if (_on) TurnOff(); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s) return;
            if (!_on) TurnOn();
            double now = Time.realtimeSinceStartupAsDouble;
            Reload(now);
            bool newUpdate = s.Update != _lastUpdate;
            if (newUpdate || !_readFirst) Read(game, s, now);
            _readFirst = true;
            HidePanels(s);
            if (newUpdate)
            {
                _lastUpdate = s.Update;
                if (_state.Map != _lastMap && !s.World.MapLoading && !s.World.MapChange && s.World.Map != 0)
                {
                    _lastMap = _state.Map;
                    _host.Fire(ModEvent.MapLoaded, _state.Map, _state.MapName);
                }
                if (_state.Battle != _wasBattle)
                {
                    _wasBattle = _state.Battle;
                    if (_state.Battle) { _battleStarted = _state.GameTime; _host.Fire(ModEvent.BattleStart); }
                    else _host.Fire(ModEvent.BattleEnd, Math.Max(0, _state.GameTime - _battleStarted));
                }
                if (_state.Menu != _wasMenu)
                {
                    _wasMenu = _state.Menu;
                    if (_state.Menu) _host.Fire(ModEvent.MenuOpened, MenuName(s));
                }
                _host.Fire(ModEvent.Update);
            }
            if (_host.Handles(ModEvent.Frame)) _host.Fire(ModEvent.Frame, Time.unscaledDeltaTime);
        }

        private static long Bytes()
        {
            if (!_bytesWork) return -1;
            try { return GC.GetAllocatedBytesForCurrentThread(); }
            catch (Exception e) when (e is NotImplementedException || e is NotSupportedException || e is PlatformNotSupportedException) { _bytesWork = false; return -1; }
        }

        private void TurnOn()
        {
            _on = true;
            _loaded = true;
            string folder = Folder;
            Debug.Log($"ffx mods: loading the mods of {folder}");
            _host.LoadAll(folder);
            _state.Update = -1;
            Watch(folder);
            Stamp(folder);
            Debug.Log($"ffx mods: {Running()} of {_host.Mods.Count} running");
        }

        private void TurnOff()
        {
            _on = false;
            _host.UnloadAll();
            StopWatching();
            _panels?.Dispose();
            _panels = null;
            _lastMap = -1;
            _wasBattle = _wasMenu = false;
            Debug.Log("ffx mods: off");
        }

        private int Running()
        {
            int n = 0;
            foreach (var m in _host.Mods) if (m.Running) n++;
            return n;
        }

        private void OnDestroy()
        {
            StopWatching();
            if (_host != null) _host.UnloadAll();
            _panels?.Dispose();
            if (Instance == this) Instance = null;
        }

        // ---- the state --------------------------------------------------------------------------------------------

        private void Read(FfxGame game, Snapshot s, double now)
        {
            var w = s.World;
            string level = w.Level ?? "";
            bool roomChanged = w.Map != _state.Map || !string.Equals(_state.Level, level, StringComparison.Ordinal);
            _state.Update = s.Update;
            _state.GameTime = s.GameTime;
            _state.Map = w.Map;
            _state.Level = level;
            _state.Speed = game.Speed;
            _state.Paused = game.IsPaused || w.Paused;
            _state.Battle = w.Battle;
            _state.Control = w.PlayerControl;
            _state.Movie = Runtime.Media.MovieView.Instance is { IsActive: true };
            _state.Menu = s.Menus.MainMask != 0 || s.Menus.EscMenu || Ui.Instance is { Pause: { Blocking: true } };
            if (roomChanged) _nextPlace = 0;
            MapName(game, w, now);
            Party(game, s);
            Battlers(s);
            _state.HasLeader = false;
            foreach (var a in s.Actors)
                if (a.Player)
                {
                    _state.HasLeader = true;
                    _state.LeaderX = a.Position.x; _state.LeaderY = a.Position.y; _state.LeaderZ = a.Position.z;
                    break;
                }
        }

        /// <summary>The place's name as the save screens and the map show it (asked four times a second at most).</summary>
        private void MapName(FfxGame game, World w, double now)
        {
            if (now < _nextPlace) return;
            _nextPlace = now + .25;
            string language = MessageView.LanguageCode(w.Language);
            if (language != _mapNameLanguage) { _placeNames.Clear(); _memberNames.Clear(); _mapNameLanguage = language; _mapNamePlace = int.MinValue; }
            int place = game.SavePlace;
            if (place == _mapNamePlace) return;
            _mapNamePlace = place;
            if (place <= 0) { _state.MapName = ""; return; }
            if (!_placeNames.TryGetValue(place, out var name))
                _placeNames[place] = name = MessageView.Clean(game.PlaceName(place, language)).Trim();
            _state.MapName = name;
        }

        /// <summary>The front line: in battle the battlers' live HP and MP, else the save's.</summary>
        private void Party(FfxGame game, Snapshot s)
        {
            var save = s.Save;
            int n = 0;
            if (save.Valid)
                foreach (byte index in save.Frontline)
                {
                    if (index >= save.Members.Count) continue;
                    var member = save.Members[index];
                    var p = new ModPartyMember
                    {
                        Index = index, Name = MemberName(game, index, member.Name),
                        Hp = (int)member.Hp, MaxHp = (int)member.MaxHp, Mp = (int)member.Mp, MaxMp = (int)member.MaxMp,
                    };
                    if (s.World.Battle)
                        foreach (var b in s.Battlers)
                            if (b.Exists && b.Index == index) { p.Hp = b.Hp; p.MaxHp = b.MaxHp; p.Mp = b.Mp; p.MaxMp = b.MaxMp; break; }
                    if (n < _state.Party.Count) _state.Party[n] = p; else _state.Party.Add(p);
                    n++;
                }
            if (_state.Party.Count > n) _state.Party.RemoveRange(n, _state.Party.Count - n);
        }

        /// <summary>Lane B92: the battle's active battlers (party, aeons and foes, including minions that clear +0xdd2).</summary>
        private void Battlers(Snapshot s)
        {
            int n = 0;
            var data = BattleData.Shared;
            if (s.World.Battle && data.Available && data.View.InBattle)
            {
                var v = data.View;
                var target = s.Menus.BattleTarget;
                var text = data.Text;
                for (int i = 0; i < v.BattlerCount; i++)
                {
                    var b = v.Battlers[i];
                    if (!b.Monster && !b.Shown) continue;
                    string name = text != null ? data.Name(s, text, b.Index) : "";
                    bool targetable = v.BattleActive && (target.Open
                        ? TargetList.IsTargetable(v, target, s.Battlers, b.Index)
                        : !b.Dead && (b.Monster || b.Shown));
                    var entry = new ModBattler
                    {
                        Index = b.Index,
                        Name = name,
                        Letter = data.Letter(b.Index),
                        Enemy = b.Monster,
                        Dead = b.Dead,
                        Targetable = targetable,
                    };
                    if (n < _state.Battlers.Count) _state.Battlers[n] = entry;
                    else _state.Battlers.Add(entry);
                    n++;
                }
            }
            if (_state.Battlers.Count > n) _state.Battlers.RemoveRange(n, _state.Battlers.Count - n);
        }

        private string MemberName(FfxGame game, int index, byte[] bytes)
        {
            // decoded once per name (the snapshot reuses the array while it is unchanged)
            if (_memberNames.TryGetValue(index, out var name) && _memberBytes.TryGetValue(index, out var was) && ReferenceEquals(was, bytes)) return name;
            name = bytes.Length == 0 ? "" : MessageView.Clean(game.DecodeText(bytes, _mapNameLanguage.Length == 0 ? "en" : _mapNameLanguage)).Trim();
            _memberNames[index] = name;
            _memberBytes[index] = bytes;
            return name;
        }

        private static string MenuName(Snapshot s) =>
            Ui.Instance is { Pause: { Blocking: true } } ? "pc" : s.Menus.EscMenu ? "esc" : "main";

        private void HidePanels(Snapshot s)
        {
            if (_panels == null) return;
            bool hidden = _state.Menu || _state.Movie || Runtime.RoomMap.MapView.Active || StateOverlay.FullOpen
                || GameHost.Instance?.Game?.SaveScreen > 0 || Ui.Instance is { NameEntry: { Open: true } };
            _panels.Hide(hidden);
        }

        // ---- live reload ------------------------------------------------------------------------------------------

        private void Watch(string folder)
        {
            StopWatching();
            try
            {
                Directory.CreateDirectory(folder);
                _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                _watcher.Changed += OnChanged;
                _watcher.Created += OnChanged;
                _watcher.Deleted += OnChanged;
                _watcher.Renamed += (o, e) => { OnChanged(o, e); Mark(e.OldFullPath); };
                _watcher.Error += (o, e) => { lock (_changedLock) _rescan = true; };
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is PlatformNotSupportedException)
            {
                // inotify's watch limit, a folder we can't read: the poll still sees changes, every 2 s
                Debug.LogWarning($"ffx mods: no file watcher ({e.GetType().Name}: {e.Message}); polling every {PollEvery} s");
                _watcher = null;
            }
        }

        private void StopWatching()
        {
            if (_watcher == null) return;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }

        // On the watcher's thread: only the mod's id is noted; the main thread reloads.
        private void OnChanged(object sender, FileSystemEventArgs e) => Mark(e.FullPath);

        private void Mark(string path)
        {
            string id = ModOf(path);
            if (id == null) return;
            lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
        }

        /// <summary>The mod folder a path is in (its first part under the mods folder), or null.</summary>
        private string ModOf(string path)
        {
            string folder = _host.Folder;
            if (string.IsNullOrEmpty(path) || folder.Length == 0 || !path.StartsWith(folder, StringComparison.Ordinal)) return null;
            string rest = path.Substring(folder.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int cut = rest.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            string id = cut < 0 ? rest : rest.Substring(0, cut);
            return id.Length == 0 || id.StartsWith(".", StringComparison.Ordinal) ? null : id;
        }

        /// <summary>The poll: each mod folder's newest file time and file count (a change in either is a change).</summary>
        private void Stamp(string folder)
        {
            if (!Directory.Exists(folder)) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dir in Directory.GetDirectories(folder))
            {
                string id = Path.GetFileName(dir);
                if (id.StartsWith(".", StringComparison.Ordinal)) continue;
                seen.Add(id);
                long stamp = FolderStamp(dir);
                if (_stamps.TryGetValue(id, out long was) && was != stamp) lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
                if (!_stamps.ContainsKey(id) && _loaded && _host.Find(id) == null) lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
                _stamps[id] = stamp;
            }
            foreach (var m in _host.Mods)
                if (!seen.Contains(m.Id)) lock (_changedLock) { _changed.Add(m.Id); _changedAt = Stopwatch.GetTimestamp(); }
        }

        /// <summary>Order-independent hash of every file's relative path, size and write time under <paramref name="dir"/>,
        /// so the 2 s poll catches renames (e.g. mod.toml) and same-tick writes without following symlinked directories.</summary>
        public static long FolderStamp(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            ulong mix = 0;
            long count = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0)
                {
                    string current = stack.Pop();
                    foreach (var f in Directory.EnumerateFiles(current))
                    {
                        count++;
                        var info = new FileInfo(f);
                        ulong h = 14695981039346656037UL;
                        int start = Math.Min(f.Length, dir.Length);
                        for (int i = start; i < f.Length; i++) h = (h ^ f[i]) * 1099511628211UL;
                        h = (h ^ (ulong)info.Length) * 1099511628211UL;
                        h = (h ^ (ulong)info.LastWriteTimeUtc.Ticks) * 1099511628211UL;
                        mix ^= h;
                    }
                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(sub);
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return (long)(mix ^ (ulong)count * 7919UL);
        }

        private void Reload(double now)
        {
            if (now >= _nextPoll)
            {
                _nextPoll = now + PollEvery;
                Stamp(_host.Folder);
            }
            _due.Clear();
            lock (_changedLock)
            {
                if (_rescan) { _rescan = false; foreach (var m in _host.Mods) _changed.Add(m.Id); }
                if (_changed.Count == 0) return;
                if ((Stopwatch.GetTimestamp() - _changedAt) / (double)Stopwatch.Frequency < Debounce) return;
                _due.AddRange(_changed);
                _changed.Clear();
            }
            _due.Sort(StringComparer.Ordinal);
            foreach (var id in _due)
            {
                string dir = Path.Combine(_host.Folder, id);
                if (_host.Find(id) == null && !Directory.Exists(dir)) continue;
                if (!ModManifest.ValidId(id) && _host.Find(id) == null && !File.Exists(Path.Combine(dir, ModManifest.FileName))) continue;
                _stamps[id] = FolderStamp(dir);
                var m = _host.Reload(id);
                Reloads++;
                if (m == null) { _stamps.Remove(id); Debug.Log($"ffx mods: {id} removed"); }
                else Debug.Log($"ffx mods: {id} reloaded ({(m.Running ? "running" : m.Error.Length != 0 ? "error: " + m.Error : "off")})");
            }
        }

        /// <summary>The Mods page's Reload button: every mod, from disk.</summary>
        public void ReloadAll()
        {
            if (!_on) return;
            _host.LoadAll(_host.Folder);
            _stamps.Clear();
            Stamp(_host.Folder);
            Reloads++;
            Debug.Log($"ffx mods: reloaded all; {Running()} of {_host.Mods.Count} running");
        }

        // ---- IModServices ------------------------------------------------------------------------------------------

        public void Log(string modId, string text, bool error)
        {
            if (error) Debug.LogWarning($"[mod {modId}] {text}");
            else Debug.Log($"[mod {modId}] {text}");
        }

        public void Toast(string modId, string text, bool error)
        {
            Toasts.Add(text);
            if (Toasts.Count > 64) Toasts.RemoveAt(0);
            if (Ui.Instance?.Pickups is { } feed)
                feed.Add(error ? (byte)10 : (byte)1, 0, 1, text, Time.realtimeSinceStartupAsDouble);
        }

        public void SetPanel(string modId, string title, IReadOnlyList<string> lines)
        {
            if (title == null && _panels == null) return;
            _panels ??= new ModPanels();
            _order.Clear();
            foreach (var m in _host.Mods) _order.Add(m.Id);
            _panels.Set(modId, title, lines, _order);
        }

        public string RequestSpeed(double speed)
        {
            if (GameHost.Instance?.Game is not { } game) return "the game is not running";
            if (double.IsNaN(speed) || speed < 0.25 || speed > 8) return "the speed must be from 0.25 to 8";
            int index = UserSettings.SpeedIndex(speed);
            double chosen = UserSettings.Speeds[index];
            game.SetSpeed(chosen);
            // as the speed keys do: the Game page shows it and it is saved
            if (Ui.Instance?.Pause?.Options is { } options) options.SetSpeed(chosen);
            return null;
        }

        private readonly Dictionary<object, PauseHolds.Owner> _pauseOwners = new Dictionary<object, PauseHolds.Owner>();

        public string RequestPause(object owner, bool on)
        {
            if (GameHost.Instance is not { Started: true } host) return "the game is not running";
            if (!on)
            {
                if (!_pauseOwners.TryGetValue(owner, out var held)) return null;
                host.HoldPause(held, false, out bool releaseRefused);
                if (!releaseRefused) _pauseOwners.Remove(owner);
                return releaseRefused ? (host.Game?.LastError is { Length: > 0 } why ? why : "the game refused") : null;
            }
            if (!_pauseOwners.TryGetValue(owner, out var token))
                _pauseOwners[owner] = token = new PauseHolds.Owner(owner is ModHost.Mod mod ? "mod " + mod.Id : "mod");
            host.HoldPause(token, true, out bool refused);
            if (refused)
            {
                host.HoldPause(token, false);
                _pauseOwners.Remove(owner);
                return host.Game?.LastError is { Length: > 0 } why ? why : "the game refused";
            }
            return null;
        }

        public string RequestQuickSave()
        {
            if (GameHost.Instance?.Game is not { } game || Ui.Instance is not { } ui) return "the game is not running";
            if (!UserSettings.Current.AnywhereSaves) return "Save anywhere is off";
            if (ui.SaveBusy) return "a save or load is already in progress";
            string reason = Runtime.Saves.SaveRules.SaveReason(game.SaveAvailability);
            if (reason.Length != 0) return reason;
            ui.SaveHere(game);
            return null;
        }

        // ---- the Mods page -----------------------------------------------------------------------------------------

        private readonly Dictionary<string, string> _notes = new Dictionary<string, string>(StringComparer.Ordinal);

        private void PublishPage()
        {
            _pageVersion = _host.Version;
            var rows = new List<ModsPage.Row>();
            foreach (var m in _host.Mods)
            {
                var mod = m;
                string id = m.Id;
                rows.Add(new ModsPage.Row
                {
                    Name = $"{m.Name}  {m.Version}",
                    Read = () => mod.Error.Length != 0 ? "Error" : mod.Enabled ? (mod.Running ? "On" : "On · next start") : "Off",
                    Change = _ => Toggle(id),
                    Note = () =>
                    {
                        if (mod.Error.Length == 0) return null;
                        if (!_notes.TryGetValue(id, out var note) || note.Length != 12 + mod.Error.Length || !note.EndsWith(mod.Error, StringComparison.Ordinal))
                            _notes[id] = note = "Last error: " + mod.Error;
                        return note;
                    },
                });
            }
            rows.Add(new ModsPage.Row { Name = "Reload all mods", Read = () => _on ? "Reload" : "Mods are off", Change = _ => ReloadAll() });
            rows.Add(new ModsPage.Row
            {
                Name = "Mods folder",
                Read = () => "Open",
                Change = _ =>
                {
                    try { Directory.CreateDirectory(Folder); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                    Application.OpenURL("file://" + Folder);
                },
            });
            int running = Running();
            string status = !_on ? $"Mods are off for this run{(GameSettings.Flag("no-mods") ? " (--no-mods)" : UserSettings.Automated && UserSettings.Current.Mods ? " (an automated run)" : "")}."
                : _host.Mods.Count == 0 ? $"No mods in {Folder}. A mod is a folder with mod.toml and Lua scripts (docs/modding.md)."
                : $"{running} of {_host.Mods.Count} mods running, from {Folder}. A changed file reloads its mod.";
            ModsPage.Set(rows, status);
        }

        private void Toggle(string id)
        {
            var m = _host.Find(id);
            if (m == null) return;
            bool on = !m.Enabled; // a mod stopped by an error is still "on": a step turns it off (Reload tries it again)
            var s = UserSettings.Current;
            s.EnabledMods = Without(s.EnabledMods, id);
            s.DisabledMods = Without(s.DisabledMods, id);
            bool manifestDefault = m.Manifest?.Enabled ?? true;
            if (on != manifestDefault)
            {
                if (on) s.EnabledMods = With(s.EnabledMods, id);
                else s.DisabledMods = With(s.DisabledMods, id);
            }
            try { s.Save(Paths.Data); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning($"ffx mods: could not save settings ({e.GetType().Name})"); }
            if (_on) _host.SetEnabled(id, on);
            else m.Enabled = on;
            Debug.Log($"ffx mods: {id} {(on ? "on" : "off")}");
            PublishPage();
        }

        private static string[] Without(string[] list, string id)
        {
            if (Array.IndexOf(list, id) < 0) return list;
            var l = new List<string>(list);
            l.RemoveAll(x => x == id);
            return l.ToArray();
        }

        private static string[] With(string[] list, string id)
        {
            var l = new List<string>(list) { id };
            l.Sort(StringComparer.Ordinal);
            return l.ToArray();
        }
    }
}
