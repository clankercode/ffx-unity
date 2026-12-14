// FFXU (lane B148, load-anywhere): load a save from every place the Esc menu opens.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-load-anywhere --devsave=7</c> (a save that starts in the field, a fresh <c>--data-dir</c>): makes a
    /// quick save in the field (save A), then loads it from each blocked place, through the same path the Saves page
    /// takes (<see cref="Ui.LoadSave"/>: read, leave a battle first, wait out a map change, the loading cover):
    /// <list type="number">
    /// <item>a cutscene: developer save 22 (Luca, a movie then a scene), loaded as soon as its event runs;</item>
    /// <item>dialogue waiting: developer save 6 (Besaid arrival), loaded while a message window is open;</item>
    /// <item>a movie: developer save 22 again, loaded while the movie's picture is on screen;</item>
    /// <item>the field menu: save A's field, the game's main menu opened with Triangle;</item>
    /// <item>a battle: <c>--battle=</c> (default 8,0,4) asked in save A's field, loaded once its commands show;</item>
    /// <item>a map change: developer save 71 asked, loaded on the frame the jump is queued.</item>
    /// </list>
    /// Each load must reach save A's map with its story value and party, with no title frame and no black stall longer
    /// than B95's cap, and a second load straight after must work. Then ten loads in a row from a cutscene must leave
    /// memory, effects, screen filters and the game's sound where they were (a leak check). Logs "ffx selftest: PASS".
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class LoadAnywhereTest : MonoBehaviour
    {
        private enum Phase { Boot, Saving, Arrange, Settle, ShotHome, ShotPage, ShotPrompt, ShotConfirm, Loading, Again, AgainLoading, Repeat, RepeatLoading, Done }
        private enum Place { Cutscene, Dialogue, Movie, FieldMenu, Battle, MapChange, Title }
        private static readonly Place[] AllPlaces = { Place.Cutscene, Place.Dialogue, Place.Movie, Place.FieldMenu, Place.Battle, Place.MapChange };
        /// <summary>The places to load from: all, or <c>--load-anywhere-places=FieldMenu,Battle</c> (a retry of some).</summary>
        private Place[] Places = AllPlaces;
        private bool _shots, _noRepeat, _tookCoverShot;
        private const int TitleMap = 0x17, OpeningMap = 0x15d, StartScan = 0x30, Triangle = 0x2f, Repeats = 10;
        /// <summary>The most resident memory may grow over loads 2-10 (nine round trips through a cutscene): about
        /// 20 MB a load, well above allocator noise; a load that kept its map, movie or effects would go over it.</summary>
        private const double LeakLimitMb = 180;
        /// <summary>B95's cap on one room load (RoomLoadHold.DefaultLimitSeconds), plus the cover's fade.</summary>
        private const double BlackCap = RoomLoadHold.DefaultLimitSeconds + 1;
        private Phase _phase;
        private int _place, _repeat, _notices;
        private double _started, _at, _controlSince, _blackSince = -1, _longestBlack, _lastTap;
        private bool _done, _sawTitle, _armed, _fired, _sawLeave;
        private SaveEntry? _target;
        private ushort _map, _story;
        private uint _gil, _playTime;
        private int _music;
        private string _party = "";
        private FfxGame? _game;
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("LoadAnywhere");
        private readonly List<string> _results = new();
        private Probe _before;
        private (int Code, string Leaves) _armedAt;

        private struct Probe
        {
            public double ResidentMb, UnityMb, ManagedMb;
            public int Effects, Filters, Music;
            public override string ToString() => FormattableString.Invariant(
                $"resident {ResidentMb:F1} MB, Unity {UnityMb:F1} MB, managed {ManagedMb:F1} MB, effects {Effects}, filters {Filters}, music {Music}");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-load-anywhere")) new GameObject("Load anywhere check").AddComponent<LoadAnywhereTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit fresh --data-dir is required"); return; }
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=N (a save that starts in the field)"); return; }
            if (Directory.Exists(Path.Combine(Paths.Data, "anywhere"))) Finish(false, "the data folder already holds saves: use a fresh one");
            _shots = GameSettings.Flag("load-anywhere-shots");
            _noRepeat = GameSettings.Flag("load-anywhere-no-repeat");
            if (GameSettings.Arg("load-anywhere-places") is { Length: > 0 } only)
            {
                var picked = new List<Place>();
                foreach (var name in only.Split(','))
                    if (Enum.TryParse(name.Trim(), true, out Place p)) picked.Add(p);
                    else { Finish(false, $"unknown place '{name}' (use {string.Join(",", AllPlaces)},Title)"); return; }
                Places = picked.ToArray();
            }
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (_host == null)
            {
                _host = host; _game = game;
                host.Capture(this, true);
                game.SetFocus(true);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            if (host.View.Current is not { } s) return;
            var w = s.World;
            if (now - _started > GameSettings.Int("selftest-timeout", 900))
            { Finish(false, $"timed out in {_phase} at {Describe(s, game, ui)}"); return; }
            if (_stall.Check(now, (int)_phase * 100 + _place * 10 + _repeat % 10, 0, StepLimit(), $"the {_phase} step ({Name()})"))
            { Finish(false, _stall.Message + " at " + Describe(s, game, ui)); return; }
            if (ui.SaveNoticeSeq != _notices)
            {
                _notices = ui.SaveNoticeSeq;
                Debug.Log($"ffx selftest: load anywhere: notice: {ui.SaveNotice}");
                if (_phase is Phase.Loading or Phase.AgainLoading or Phase.RepeatLoading
                    && !ui.SaveNotice.StartsWith("Loaded", StringComparison.Ordinal) && !ui.SaveNotice.StartsWith("Saved", StringComparison.Ordinal))
                { Finish(false, $"{Name()}: the load was refused: {ui.SaveNotice}"); return; }
            }
            if (game.LoadAvailability == 3 && ui.LoadWaiting) _sawLeave = true;
            WatchScreen(now, s, ui);
            bool field = w.PlayerControl && !w.Battle && !w.MapLoading && !w.MapChange && StateView3D.Instance?.MapLevel == w.Level;
            if (!field) _controlSince = 0; else if (_controlSince == 0) _controlSince = now;
            bool settled = field && now - _controlSince > 2 && !ui.SaveBusy && !LoadCover.Rule.Active;
            double elapsed = now - _at;
            switch (_phase)
            {
                case Phase.Boot when settled && game.SaveAvailability == 1:
                    ui.SaveHere(game);
                    if (!ui.SaveBusy) { Finish(false, $"the quick save did not start: {game.LastError}"); return; }
                    Next(Phase.Saving, now); break;
                case Phase.Saving when !ui.SaveBusy && elapsed > .5:
                    _target = ui.SaveLibrary.Read().Find(e => !e.Stock);
                    if (_target == null) { Finish(false, "the quick save was not written"); return; }
                    (_map, _story, _party, _gil, _playTime, _music) = (w.Map, w.Story, Party(s), s.Save.Gil, s.Save.PlayTime, s.Effects.Music);
                    Debug.Log($"ffx selftest: load anywhere: save A is {_target.ShortName}: map {_map}, story {_story}, party {_party}, gil {_gil}, play {_playTime}s, music {_music}");
                    Next(Phase.Arrange, now); break;
                case Phase.Arrange:
                    if (!Arrange(game, ui, now)) return;
                    Next(Phase.Settle, now); break;
                case Phase.Settle:
                    if (!Ready(s, game, ui, now)) { if (elapsed > 90) Finish(false, $"{Name()}: the place never came: {Describe(s, game, ui)}; input: {host.InputState()}"); break; }
                    if (_shots && _place == 0 && Places[_place] != Place.Title)
                    {
                        bool menu = s.Menus.MainMask != 0 || s.Menus.EscMenu;
                        _armedAt = (game.LoadAvailability, LoadRoute.Leaves(game.LoadAvailability, Media.MovieView.Instance is { PictureVisible: true }, menu));
                        ui.Pause.Open(host, game, false);
                        Next(Phase.ShotHome, now); break;
                    }
                    Load(game, ui, s, now, Phase.Loading); break;
                case Phase.ShotHome when ui.Pause.Blocking && elapsed > .5:
                    if (!ui.SavesPageOpen)
                    {
                        ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                        ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    }
                    if (!ui.SavesPageOpen) { Finish(false, $"ShotHome did not open Saves (screen '{ui.Pause.Screen}')"); return; }
                    Next(Phase.ShotPage, now); break;
                case Phase.ShotPage when ui.OwnedSaves.Listed && elapsed > .7:
                    if (!ui.OwnedSaves.SelectForTest(false, false, "")) break;
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    if (!ui.OwnedSaves.Confirming) { Finish(false, $"ShotPage did not open confirmation prompt (status '{ui.OwnedSaves.Status}')"); return; }
                    Debug.Log($"ffx selftest: load anywhere: UI prompt: \"{ui.OwnedSaves.Prompt}\"");
                    Next(Phase.ShotPrompt, now); break;
                case Phase.ShotPrompt when elapsed > .4:
                    Shot("load-anywhere-prompt");
                    Next(Phase.ShotConfirm, now); break;
                case Phase.ShotConfirm when elapsed > .2:
                    _tookCoverShot = false;
                    if (!ui.OwnedSaves.ConfirmAccepts) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Right = true, AnyKey = true });
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    _fired = true;
                    Next(Phase.Loading, now); break;
                case Phase.Loading:
                    if (_shots && !_tookCoverShot && LoadingScreen.Instance is { Shown: true, Alpha: >= 0.99f })
                    {
                        _tookCoverShot = true;
                        Shot("load-anywhere-cover");
                    }
                    if (!Loaded(s, settled)) break;
                    if (!Check(s, game, "first load")) return;
                    if (_shots && _place == 0) Shot("load-anywhere-loaded");
                    Next(Phase.Again, now); break;
                case Phase.Again:
                    Load(game, ui, s, now, Phase.AgainLoading); break;
                case Phase.AgainLoading when Loaded(s, settled) && elapsed > 1:
                    if (!Check(s, game, "second load")) return;
                    _results.Add($"{Name()}: code {_armedAt.Code} \"{_armedAt.Leaves}\"{(_sawLeave ? ", battle left" : "")}, longest black {_longestBlack:F2} s");
                    Debug.Log($"ffx selftest: ok   {Name()}: loaded from code {_armedAt.Code} (prompt: \"{SaveRules.LoadPrompt("A", false, true, _armedAt.Leaves)}\"), "
                        + $"then again; longest black {_longestBlack:F2} s{(_sawLeave ? "; the battle was left first" : "")}");
                    _longestBlack = 0; _sawLeave = false; _sawTitle = false;
                    if (++_place < Places.Length) { Next(Phase.Arrange, now); break; }
                    if (_noRepeat) { Finish(true, string.Join(" | ", _results)); return; }
                    _repeat = 0; Next(Phase.Repeat, now); break;
                case Phase.Repeat:
                    if (!ui.LoadDevSave(game, 22)) break; // a cutscene each time: the heaviest place to leave
                    Next(Phase.RepeatLoading, now); _armed = true; break;
                case Phase.RepeatLoading when _armed:
                    if (!Away(w) || !w.MapChange && w.EventFrame < 5 || ui.LoadWaiting || LoadCover.Rule.Active) break;
                    _armed = false;
                    Load(game, ui, s, now, Phase.RepeatLoading); break;
                case Phase.RepeatLoading when !_armed && Loaded(s, settled):
                    if (!Check(s, game, $"load {_repeat + 1} of {Repeats}")) return;
                    // the baseline is the first round trip's end: the places before it and that trip read what a load
                    // reads once (maps, movies, battle data, caches); what grows over the rest is what each load keeps
                    if (_repeat == 0) { GC.Collect(); _before = Measure(s); }
                    Debug.Log(FormattableString.Invariant($"ffx selftest: load anywhere: after load {_repeat + 1}: {Measure(s)}"));
                    if (++_repeat < Repeats) { Next(Phase.Repeat, now); break; }
                    LeakCheck(s);
                    return;
            }
        }

        private double StepLimit() => _phase switch
        {
            Phase.Boot => SelfTestProgress.BootStallSeconds,
            Phase.Saving => 15,
            Phase.Settle => 95,
            Phase.Loading or Phase.AgainLoading or Phase.RepeatLoading => 70,
            Phase.Repeat => 30,
            _ => 30,
        };

        private string Name() => _phase is Phase.Repeat or Phase.RepeatLoading ? $"repeat {_repeat + 1}" : Places[Math.Min(_place, Places.Length - 1)].ToString();

        /// <summary>Takes the game to the place to load from (from save A's field, settled).</summary>
        private bool Arrange(FfxGame game, Ui ui, double now)
        {
            switch (Places[_place])
            {
                case Place.Cutscene or Place.Movie: return Dev(game, ui, 22);
                case Place.Dialogue: return Dev(game, ui, 6);
                case Place.MapChange: return Dev(game, ui, 71);
                case Place.FieldMenu: return true;
                case Place.Title:
                    if (!game.SavesTestHook(1)) { Finish(false, $"title jump refused: {game.LastError}"); return false; }
                    return true;
                case Place.Battle:
                    var parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int m))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); return false; }
                    if (!game.RequestBattle(f, g, m)) { Finish(false, $"the battle was not queued: {game.LastError}"); return false; }
                    return true;
            }
            return false;
        }

        private bool Dev(FfxGame game, Ui ui, int n)
        {
            if (ui.LoadDevSave(game, n)) return true;
            Finish(false, $"developer save {n} was not asked (busy {ui.SaveBusy})");
            return false;
        }

        /// <summary>Whether the place to load from is here now.</summary>
        private bool Ready(Snapshot s, FfxGame game, Ui ui, double now)
        {
            var w = s.World;
            if (ui.LoadWaiting || LoadCover.Rule.Active && Places[_place] != Place.MapChange) return false;
            switch (Places[_place])
            {
                case Place.Cutscene:
                    return Away(w) && !w.PlayerControl && !w.MapChange && w.EventFrame > 10 && game.LoadAvailability == 7;
                case Place.Dialogue:
                    return Away(w) && s.Messages.Count > 0 && game.LoadAvailability is 7 or 1;
                case Place.Movie:
                    return Away(w) && Media.MovieView.Instance is { PictureVisible: true } && game.LoadAvailability is 7 or 5;
                case Place.FieldMenu:
                    if (s.Menus.MainMask != 0) return game.LoadAvailability is 7 or 1;
                    // as FormationSelfTest opens it: a tap over two game updates, again every 1.5 s until it shows
                    if (now - _at > 1 && now - _lastTap > 1.5 && SelfTestInput.TapIfIdle(_host!, Triangle)) _lastTap = now;
                    return false;
                case Place.Battle:
                    // the battle shown and the game saying so (its intro messages may still run: the route is the same)
                    return w.Battle && StateView3D.Instance?.MapLevel == w.Level && game.LoadAvailability == 3 && now - _at > 3;
                case Place.MapChange:
                    // the developer save's jump is queued (or its new map not started): code 5 is the place
                    return game.LoadAvailability == 5 || w.MapChange;
                case Place.Title:
                    if (w.Map == TitleMap && game.LoadAvailability == 1) return true;
                    if (w.Map == OpeningMap && now - _lastTap > 1.0 && SelfTestInput.TapIfIdle(_host!, StartScan))
                    {
                        _lastTap = now;
                    }
                    return false;
            }
            return false;
        }

        private void Load(FfxGame game, Ui ui, Snapshot s, double now, Phase next)
        {
            bool menu = s.Menus.MainMask != 0 || s.Menus.EscMenu;
            // the place's own code and prompt: the first load (the second starts from save A's field)
            if (next != Phase.AgainLoading)
                _armedAt = (game.LoadAvailability, LoadRoute.Leaves(game.LoadAvailability, Media.MovieView.Instance is { PictureVisible: true }, menu));
            if (_target == null || !ui.LoadSave(_target)) { Finish(false, $"{Name()}: the load did not start (busy {ui.SaveBusy})"); return; }
            Debug.Log($"ffx selftest: load anywhere: {Name()}: load from code {_armedAt.Code} at map {s.World.Map}, event frame {s.World.EventFrame}");
            _fired = true;
            Next(next, now);
        }

        private bool Loaded(Snapshot s, bool settled) => _fired && settled && !Away(s.World);

        /// <summary>The game is not at save A's place: another map, or the same map at another story value (developer
        /// save 6 starts on save A's map).</summary>
        private bool Away(World w) => w.Map != _map || w.Story != _story;

        /// <summary>The loaded game is save A's: its map, story value, party, gil, play time, music, and no leftover UI.</summary>
        private bool Check(Snapshot s, FfxGame game, string what)
        {
            _fired = false;
            var w = s.World;
            string party = Party(s);
            if (w.Map != _map || w.Story != _story || party != _party || s.Save.Gil != _gil)
            { Finish(false, $"{Name()} {what}: map {w.Map}/{_map}, story {w.Story}/{_story}, party {party}/{_party}, gil {s.Save.Gil}/{_gil}"); return false; }
            if (s.Save.PlayTime < _playTime || s.Save.PlayTime > _playTime + 15)
            { Finish(false, $"{Name()} {what}: play time {s.Save.PlayTime}s (save A {_playTime}s)"); return false; }
            if (s.Messages.Count != 0)
            { Finish(false, $"{Name()} {what}: {s.Messages.Count} message window(s) survived load"); return false; }
            if (s.Menus.MainMask != 0)
            { Finish(false, $"{Name()} {what}: game menu mask 0x{s.Menus.MainMask:x} survived load"); return false; }
            if (s.Effects.Music != _music)
            { Finish(false, $"{Name()} {what}: music {s.Effects.Music} (save A {_music})"); return false; }
            if (_sawTitle && Places[Math.Min(_place, Places.Length - 1)] != Place.Title)
            { Finish(false, $"{Name()} {what}: the title showed on the way"); return false; }
            if (_longestBlack > BlackCap) { Finish(false, $"{Name()} {what}: black for {_longestBlack:F2} s (cap {BlackCap:F0} s)"); return false; }
            if (GameAudio.LoadDucked) { Finish(false, $"{Name()} {what}: the game's sound is still ducked after the load"); return false; }
            if (Media.MovieView.Instance is { Playing: true })
            { Finish(false, $"{Name()} {what}: a movie is still open after the load ({Media.MovieView.Instance.MovieName})"); return false; }
            return true;
        }

        private static void Shot(string name)
        {
            string dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: load anywhere: picture {name}.png");
        }

        /// <summary>A title frame or a black stall on screen: the title map shown, or neither a room nor the cover up.</summary>
        private void WatchScreen(double now, Snapshot s, Ui ui)
        {
            if (!_fired && _phase != Phase.RepeatLoading) { _blackSince = -1; return; }
            if (s.World.Map == TitleMap && StateView3D.Instance?.MapLevel == s.World.Level) _sawTitle = true;
            var world = StateView3D.Instance;
            bool roomShown = world != null && world.MapLevel == s.World.Level && !world.LoadHeld;
            bool cover = LoadingScreen.Instance is { Shown: true } || LoadingScreen.Instance is { Off: true } && LoadCover.Rule.Active;
            bool movie = Media.MovieView.Instance is { PictureVisible: true };
            bool black = !roomShown && !cover && !movie;
            if (!black) { _blackSince = -1; return; }
            if (_blackSince < 0) _blackSince = now;
            _longestBlack = Math.Max(_longestBlack, now - _blackSince);
        }

        private void LeakCheck(Snapshot s)
        {
            GC.Collect();
            var after = Measure(s);
            Debug.Log($"ffx selftest: load anywhere: after load 1 {_before}");
            Debug.Log($"ffx selftest: load anywhere: after load {Repeats} {after}");
            double grown = after.ResidentMb - _before.ResidentMb, managed = after.ManagedMb - _before.ManagedMb;
            var problems = new List<string>();
            if (grown > LeakLimitMb) problems.Add(FormattableString.Invariant($"resident memory grew {grown:F0} MB over loads 2-{Repeats}"));
            if (managed > 64) problems.Add(FormattableString.Invariant($"managed memory grew {managed:F0} MB"));
            if (after.Effects > _before.Effects) problems.Add($"effects running {after.Effects} (were {_before.Effects})");
            if (after.Filters > _before.Filters) problems.Add($"screen filters active {after.Filters} (were {_before.Filters})");
            if (after.Music != _before.Music) problems.Add($"music {after.Music} (was {_before.Music})");
            if (GameAudio.LoadDucked) problems.Add("the game's sound left ducked");
            if (problems.Count > 0) { Finish(false, $"after {Repeats} loads: {string.Join("; ", problems)}"); return; }
            _results.Add(FormattableString.Invariant($"{Repeats} loads in a row: resident {grown:+0.0;-0.0} MB and managed {managed:+0.0;-0.0} MB over loads 2-{Repeats}, no effects/filters/music left"));
            Finish(true, string.Join(" | ", _results));
        }

        private static Probe Measure(Snapshot s)
        {
            long rss = 0;
            try
            {
                foreach (var line in File.ReadAllLines("/proc/self/status"))
                    if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                        rss = long.Parse(line.Substring(6).Trim().Split(' ')[0], CultureInfo.InvariantCulture) * 1024;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
            int filters = 0;
            foreach (var f in s.Effects.Filters) if (f.Active) filters++;
            const double Mb = 1024.0 * 1024.0;
            return new Probe
            {
                ResidentMb = rss / Mb,
                UnityMb = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / Mb,
                ManagedMb = GC.GetTotalMemory(false) / Mb,
                Effects = s.Effects.Running.Count,
                Filters = filters,
                Music = s.Effects.Music,
            };
        }

        private static string Party(Snapshot s) => s.Save.Frontline.Length == 0 ? "" : BitConverter.ToString(s.Save.Frontline);

        private static string Describe(Snapshot s, FfxGame game, Ui ui)
        {
            var w = s.World;
            return $"map {w.Map}, story {w.Story}, control {w.PlayerControl}, battle {w.Battle}, change {w.MapChange}, loading {w.MapLoading}, "
                + $"event frame {w.EventFrame}, messages {s.Messages.Count}, menu {s.Menus.MainMask:x}, load {game.LoadAvailability}, "
                + $"busy {ui.SaveBusy}, waiting {ui.LoadWaiting}, cover {LoadCover.Rule.Active}";
        }

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: load anywhere: {_phase} -> {phase} ({Name()})");
            _phase = phase;
            _at = now;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (load anywhere: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
