// FFXU (lane B546, save-in-cutscene): a save made in a cutscene loads at the room's entrance.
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
    /// <c>--selftest-cutscene-save --devsave=6</c> (a fresh <c>--data-dir</c>; the booted developer save is the first
    /// of <c>--cutscene-saves=6,22,71</c>). For each developer save the check waits for its in-engine cutscene, as the
    /// game's own rule names it (save code 7), and makes a save there three ways, loading it after each:
    /// <list type="number">
    /// <item>F6: a quick save, with its toast;</item>
    /// <item>Esc › Saves: Quick save enabled, a quick save through the page, the new row's details and its Load, the
    /// load's question (no quick save promised; where the save resumes), and the load through that question;</item>
    /// <item>F12's Save now: a numbered save.</item>
    /// </list>
    /// Every save must be marked as made in a cutscene and hold the room it was made in. Every load must reach that
    /// room with its story value and party and put it back at its entrance: the room comes up at the event frame it
    /// came up at the first time (not at the scene's), and the scene plays again. No title frame, and no black stall
    /// longer than B95's cap. A developer save with no cutscene (free control as soon as its room is up) is said in
    /// the verdict and not saved in: the rule reads the game, not the list. With no cutscene anywhere the check fails.
    /// <c>--cutscene-save-ways=Key,Page,Now</c> picks the ways; <c>--cutscene-save-shots</c> writes stills to
    /// <c>selftest-shots</c> in the data folder. Logs "ffx selftest: PASS".
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SaveInCutsceneTest : MonoBehaviour
    {
        private enum Phase { Enter, Room, Scene, KeySave, KeySaved, Toast, Menu, ToSaves, PageReady, PageSaved, Prompt, Accept, NowSave, NowSaved, Load, Landed, SceneAgain }
        private enum Way { Key, Page, Now }
        private static readonly Way[] AllWays = { Way.Key, Way.Page, Way.Now };
        private const int TitleMap = 0x17, InACutscene = 7;
        /// <summary>B95's cap on one room load (RoomLoadHold.DefaultLimitSeconds), plus the cover's fade.</summary>
        private const double BlackCap = RoomLoadHold.DefaultLimitSeconds + 1;
        /// <summary>A developer save's room may take this long to come up (a cold start reads the archive).</summary>
        private const double RoomLimit = 120;
        /// <summary>Event frames the room may come up later after a load than the first time (B95's load hold lets go
        /// a few frames apart from run to run). Within this the load put the room back at its entrance.</summary>
        private const int EntranceSlack = 20;
        /// <summary>How long a scene is left to play before its picture and its save: its first line is up by then.</summary>
        private const double SceneSettle = 1;

        private Way[] _ways = AllWays;
        private readonly List<int> _saves = new();
        private readonly List<string> _results = new(), _notes = new();
        /// <summary>Seconds spent in each save code while waiting for a scene: what the game answered.</summary>
        private readonly Dictionary<int, double> _codes = new();
        private readonly SelfTestProgress _stall = new("CutsceneSave");
        private bool _shots, _done, _first = true, _reuse, _fired, _wentDown, _sawTitle;
        private Phase _phase;
        private int _saveIndex, _wayIndex, _notices, _restarts;
        /// <summary>The event frame the room shown came up at; the same for the scene's room the first time (before any
        /// of its saves was loaded); and for the room a load brought back.</summary>
        private int _frameAtRoom = -1, _frameAtEntrance = -1, _frameAtLand = -1;
        /// <summary>The room's event frame at the last update; -1 while no room is shown.</summary>
        private int _lastFrame = -1;
        private uint _frameAtScene, _frameAgain;
        private ushort _map, _story, _roomMap;
        private byte _entrance;
        private double _started, _at, _last, _lastAsk, _roomAt, _sceneAt, _againAt, _promptAt, _blackSince = -1, _longestBlack;
        private string _party = "", _lastQuick = "";
        private SaveEntry? _target;
        private HashSet<string> _stock = new();
        private GameHost? _host;

        private int DevSave => _saves[_saveIndex];
        private Way CurrentWay => _ways[_wayIndex];
        private string Where() => $"developer save {DevSave}, {Name(CurrentWay)}";
        private static string Name(Way way) => way switch { Way.Key => "F6", Way.Page => "Esc › Saves", _ => "F12 Save now" };
        private string Prefix => $"cutscene-save-{DevSave}-{CurrentWay.ToString().ToLowerInvariant()}";

        private double SceneWait => GameSettings.Int("cutscene-save-wait", 60);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-cutscene-save")) new GameObject("Cutscene save check").AddComponent<SaveInCutsceneTest>();
        }

        private void Start()
        {
            _started = _at = _last = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit fresh --data-dir is required"); return; }
            _shots = GameSettings.Flag("cutscene-save-shots");
            foreach (var part in (GameSettings.Arg("cutscene-saves") ?? "6,22,71").Split(','))
            {
                string picked = part.Trim();
                if (!int.TryParse(picked, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n <= 0)
                { Finish(false, $"--cutscene-saves holds '{picked}' (use numbers, as 6,22,71)"); return; }
                if (!_saves.Contains(n)) _saves.Add(n);
            }
            int booted = GameSettings.Int("devsave", 0);
            int at = _saves.IndexOf(booted);
            if (booted <= 0) { Finish(false, $"pass --devsave={_saves[0]} (a developer save with a cutscene, the first of --cutscene-saves)"); return; }
            if (at < 0) { Finish(false, $"developer save {booted} is not in --cutscene-saves ({string.Join(",", _saves)})"); return; }
            if (at > 0) { _saves.RemoveAt(at); _saves.Insert(0, booted); } // the booted one is already loading: it goes first
            if (GameSettings.Arg("cutscene-save-ways") is { Length: > 0 } only)
            {
                var ways = new List<Way>();
                foreach (var part in only.Split(','))
                {
                    if (!Enum.TryParse(part.Trim(), true, out Way way) || ways.Contains(way))
                    { Finish(false, $"--cutscene-save-ways holds '{part.Trim()}' (use Key,Page,Now)"); return; }
                    ways.Add(way);
                }
                _ways = ways.ToArray();
            }
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble, dt = Math.Max(0, now - _last);
            _last = now;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (_host == null)
            {
                _host = host;
                host.Capture(this, true);
                game.SetFocus(true);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            if (host.View.Current is not { } s) return;
            var w = s.World;
            if (now - _started > GameSettings.Int("selftest-timeout", 900))
            { Finish(false, $"timed out in {_phase} at {Describe(s, game, ui)}"); return; }
            if (_stall.Check(now, (int)_phase * 100 + _saveIndex * 10 + (int)CurrentWay, 0, StepLimit(), $"the {_phase} step ({Where()})"))
            { Finish(false, _stall.Message + " at " + Describe(s, game, ui)); return; }
            if (ui.SaveNoticeSeq != _notices)
            {
                _notices = ui.SaveNoticeSeq;
                Debug.Log($"ffx selftest: cutscene save: notice: {ui.SaveNotice}");
            }
            WatchScreen(now, s);
            int code = game.SaveAvailability;
            if (_phase == Phase.Scene)
            {
                if (!_codes.ContainsKey(code)) Debug.Log($"ffx selftest: cutscene save: developer save {DevSave}: save code {code}, {now - _at:F1} s into the wait");
                _codes[code] = (_codes.TryGetValue(code, out double seen) ? seen : 0) + dt;
            }
            bool shown = RoomUp(w);
            bool up = shown && !ui.SaveBusy && !ui.LoadWaiting;
            // A load has left the room it started in once the room is down or its event frame count begins again: the
            // frontend's busy flags clear when the game has taken the load, a few updates before the game moves
            if (_fired)
            {
                if (!shown || _lastFrame >= 0 && w.EventFrame < _lastFrame) _wentDown = true;
                _lastFrame = shown ? (int)w.EventFrame : -1;
            }
            // A room just come up, and the event frame it came up at: B95's hold parks the game update until the room is
            // ready, so it is the same after every load of that room, whoever loaded it
            if (up && w.Map != _roomMap && (_wentDown || !_fired))
            {
                _roomMap = w.Map;
                _roomAt = now;
                _frameAtRoom = (int)w.EventFrame;
                if (_fired) _frameAtLand = _frameAtRoom;
                string how = _fired ? $"{now - _lastAsk:F1} s after the ask" : "not after a load";
                Debug.Log($"ffx selftest: cutscene save: room {w.Map} is up ({how}): story {w.Story}, event frame {_frameAtRoom}, save code {code}");
            }
            double elapsed = now - _at;
            switch (_phase)
            {
                case Phase.Enter when _first:
                    _first = false;
                    Next(Phase.Room, now); break; // the booted developer save is already on its way
                case Phase.Enter when _reuse && up && code == InACutscene:
                    Next(Phase.Scene, now); break; // the scene the last load restarted still plays
                case Phase.Enter when _reuse:
                    // the scene was over before this way could save in it: the developer save is loaded again
                    if (elapsed > 5)
                    {
                        Debug.Log($"ffx selftest: cutscene save: {Where()}: the scene was over before this save (save code {code}): the developer save is loaded again");
                        _reuse = false;
                        _restarts = 0;
                    }
                    break;
                case Phase.Enter when now - _lastAsk < .5:
                    break;
                case Phase.Enter when ui.LoadDevSave(game, DevSave):
                    _lastAsk = now;
                    Fired();
                    Next(Phase.Room, now); break;
                case Phase.Enter when elapsed > 20:
                    Finish(false, $"developer save {DevSave} was not asked (busy {ui.SaveBusy}, waiting {ui.LoadWaiting}, notice \"{ui.SaveNotice}\")");
                    break;
                case Phase.Room when up && _roomMap != 0 && now - _roomAt > 1:
                    if (_sawTitle) { Finish(false, $"developer save {DevSave}: the title showed on the way"); break; }
                    _fired = false; // that load is done (the scene's room may be another one the game jumps to)
                    _codes.Clear();
                    Next(Phase.Scene, now); break;
                case Phase.Scene when code == InACutscene && _sceneAt == 0:
                    _sceneAt = now;
                    if (_reuse) break; // the scene a load restarted: its room, story value and party were checked at the landing
                    (_map, _story, _entrance, _party, _frameAtScene, _frameAtEntrance) = (w.Map, w.Story, w.Entrance, Party(s), w.EventFrame, _frameAtRoom);
                    Debug.Log($"ffx selftest: cutscene save: {Where()}: the scene begins {now - _roomAt:F1} s after its room came up: map {_map}, story {_story}, "
                        + $"entrance {_entrance}, party {_party}, event frame {_frameAtScene} (the room came up at {_frameAtEntrance}), control {w.PlayerControl}; before it: {Codes()}");
                    break;
                case Phase.Scene when _sceneAt != 0 && code != InACutscene:
                    Debug.Log($"ffx selftest: cutscene save: {Where()}: the save code left 7 within a second of the scene (now {code}): waiting for a scene again");
                    _sceneAt = 0;
                    break;
                case Phase.Scene when code == InACutscene && now - _sceneAt >= SceneSettle:
                    Shot(Prefix + "-scene");
                    Next(CurrentWay switch { Way.Key => Phase.KeySave, Way.Page => Phase.Menu, _ => Phase.NowSave }, now); break;
                case Phase.Scene when elapsed > SceneWait:
                    NoScene(w, elapsed); break;
                case Phase.KeySave:
                    if (!InScene(game, now)) break;
                    ui.QuickSaveKey(game); // F6: its own rule first, then the quick save
                    if (!ui.SaveBusy) { Finish(false, $"F6 in the scene: the quick save did not start (notice \"{ui.SaveNotice}\")"); break; }
                    Next(Phase.KeySaved, now); break;
                case Phase.KeySaved when !ui.SaveBusy && elapsed > .3:
                    if (QuickWritten(ui, "F6", elapsed > 3)) Next(Phase.Toast, now);
                    break;
                case Phase.Toast when elapsed > .5:
                    Shot(Prefix + "-toast");
                    Next(Phase.Load, now); break;
                case Phase.Menu:
                    if (!InScene(game, now)) break;
                    ui.Pause.Open(host, game, false);
                    Next(Phase.ToSaves, now); break;
                case Phase.ToSaves when ui.Pause.Blocking && elapsed > .5:
                    if (ui.SavesPageOpen) Next(Phase.PageReady, now);
                    else
                    {
                        ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                        ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    }
                    break;
                case Phase.PageReady when ui.OwnedSaves.Listed && elapsed > .7:
                {
                    var quick = ui.OwnedSaves.ButtonState(5);
                    var latest = ui.OwnedSaves.ButtonState(6);
                    if (quick != ("Quick save", true, true))
                    { Finish(false, $"Esc › Saves in the scene: Quick save reads \"{quick.Text}\" (shown {quick.Shown}, enabled {quick.Enabled})"); break; }
                    bool hasQuick = NewestQuick(ui) != null;
                    if (latest.Shown && latest.Enabled != hasQuick)
                    { Finish(false, $"Esc › Saves in the scene: \"{latest.Text}\" is enabled {latest.Enabled} with {hasQuick} quick save listed"); break; }
                    Debug.Log($"ffx selftest: cutscene save: Esc › Saves in the scene (menu \"{ui.Pause.Screen}\"): Quick save enabled; \"{ui.OwnedSaves.LastSavedText}\"");
                    ui.OwnedSaves.PressForTest(5); // Quick save, as a click
                    if (!ui.SaveBusy) { Finish(false, "Esc › Saves in the scene: Quick save did not start"); break; }
                    Next(Phase.PageSaved, now); break;
                }
                case Phase.PageSaved when !ui.SaveBusy && elapsed > .5 && ui.OwnedSaves.Listed:
                {
                    if (!QuickWritten(ui, "Esc › Saves › Quick save", elapsed > 3)) break;
                    var selected = ui.OwnedSaves.Selected; // the page highlights the row it just wrote
                    if (selected == null || selected.Id != _target!.Id) break;
                    var load = ui.OwnedSaves.ButtonState(0);
                    if (load != ("Load", true, true))
                    { Finish(false, $"Esc › Saves in the scene: the new row's Load reads \"{load.Text}\" (shown {load.Shown}, enabled {load.Enabled})"); break; }
                    string note = ui.OwnedSaves.DetailNoteForTest;
                    if (!ui.OwnedSaves.DetailNoteShown || note != SaveRules.DetailNote(_target))
                    { Finish(false, $"Esc › Saves in the scene: the new row's details read \"{note}\""); break; }
                    Debug.Log($"ffx selftest: cutscene save: Esc › Saves in the scene: Load enabled; details: \"{note}\"");
                    Shot(Prefix + "-page");
                    Next(Phase.Prompt, now); break;
                }
                case Phase.Prompt when ui.OwnedSaves.Confirming:
                {
                    string prompt = ui.OwnedSaves.Prompt;
                    if (!ScenePrompt(prompt, code == InACutscene))
                    { Finish(false, $"Esc › Saves in the scene: the load's question reads \"{prompt}\" (save code {code})"); break; }
                    if (_promptAt == 0) _promptAt = now;
                    if (now - _promptAt < .4) break; // as the page draws it for the player
                    var (heading, note) = SaveRules.SplitPrompt(prompt);
                    Debug.Log($"ffx selftest: cutscene save: UI prompt: \"{heading}\" / \"{note}\"");
                    Shot(Prefix + "-prompt");
                    Next(Phase.Accept, now); break;
                }
                case Phase.Prompt when ui.OwnedSaves.Listed:
                    if (!ui.OwnedSaves.SelectForTest(false, false, _target!.Id)) break;
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true }); // the row's actions, Load first
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true }); // Load asks
                    break;
                case Phase.Accept when elapsed > .4:
                    if (!ui.OwnedSaves.Confirming) { Finish(false, "Esc › Saves in the scene: the question closed before it was answered"); break; }
                    if (!ui.OwnedSaves.ConfirmAccepts) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Right = true, AnyKey = true });
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
                    Fired();
                    Next(Phase.Landed, now); break;
                case Phase.NowSave:
                    if (!InScene(game, now)) break;
                    _stock = Stock(ui);
                    string reply = ui.SaveNow(game);
                    if (!ui.SaveBusy) { Finish(false, $"F12 Save now in the scene: {reply}"); break; }
                    Next(Phase.NowSaved, now); break;
                case Phase.NowSaved when !ui.SaveBusy && elapsed > .3:
                {
                    SaveEntry? fresh = null;
                    int written = 0;
                    foreach (var entry in ui.SaveLibrary.Read())
                    {
                        if (!entry.Stock || entry.Id == "0" || _stock.Contains(Book(entry))) continue;
                        // the list only indexes a numbered save (its name): its details are read as the Saves page reads a slot
                        var page = ui.SaveLibrary.ReadSlotPage(entry.Classic, new[] { int.Parse(entry.Id, CultureInfo.InvariantCulture) }, 0, 1);
                        if (page.Count == 1) fresh = page[0];
                        written++;
                    }
                    if (written != 1 || fresh == null)
                    { Finish(false, $"F12 Save now in the scene: {written} numbered saves appeared (notice \"{ui.SaveNotice}\")"); break; }
                    _target = fresh;
                    if (!fresh.MadeInScene || !fresh.metadata.Contains("\"map\":" + _map.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                    { Finish(false, $"F12 Save now in the scene: {(fresh.Classic ? "Classic" : "Anywhere")} save {fresh.Id} is not marked as made in a cutscene (details \"{fresh.metadata}\")"); break; }
                    Debug.Log($"ffx selftest: cutscene save: F12 Save now in the scene: wrote {(fresh.Classic ? "Classic" : "Anywhere")} save {fresh.Id} (notice \"{ui.SaveNotice}\"); details {fresh.metadata}");
                    Next(Phase.Load, now); break;
                }
                case Phase.Load:
                    if (_target == null || !ui.LoadSave(_target))
                    { Finish(false, $"{Where()}: the load did not start (busy {ui.SaveBusy}, waiting {ui.LoadWaiting})"); break; }
                    Fired();
                    Next(Phase.Landed, now); break;
                case Phase.Landed when up && _wentDown && _frameAtLand >= 0:
                {
                    string party = Party(s);
                    Debug.Log($"ffx selftest: cutscene save: {Where()}: {TargetName()} loaded {elapsed:F1} s after the ask: map {w.Map}, story {w.Story}, party {party}, the room up again at event frame {_frameAtLand} "
                        + $"(at {_frameAtEntrance} the first time); black at most {_longestBlack:F2} s");
                    if (w.Map != _map || w.Story != _story || party != _party)
                    { Finish(false, $"{Where()}: loaded map {w.Map}/{_map}, story {w.Story}/{_story}, party {party}/{_party}"); break; }
                    if (_sawTitle) { Finish(false, $"{Where()}: the title showed on the way"); break; }
                    if (_longestBlack > BlackCap) { Finish(false, $"{Where()}: black for {_longestBlack:F2} s (cap {BlackCap:F0} s)"); break; }
                    _fired = false;
                    _againAt = 0;
                    Next(Phase.SceneAgain, now); break;
                }
                case Phase.SceneAgain when code == InACutscene && _againAt == 0:
                    _frameAgain = w.EventFrame;
                    if (_frameAtLand > _frameAtEntrance + EntranceSlack || _frameAgain > _frameAtScene + EntranceSlack)
                    {
                        Finish(false, $"{Where()}: after the load the room came up at event frame {_frameAtLand} and its scene began at {_frameAgain} "
                            + $"(the first time: {_frameAtEntrance} and {_frameAtScene}): the load did not put the room back at its entrance");
                        break;
                    }
                    _againAt = now;
                    Debug.Log($"ffx selftest: cutscene save: {Where()}: the scene plays again {now - _at:F1} s after the room came up, at event frame {_frameAgain} (it began at {_frameAtScene} the first time)");
                    break;
                case Phase.SceneAgain when code == InACutscene && now - _againAt >= SceneSettle:
                {
                    Shot(Prefix + "-again");
                    string line = $"{Where()}: {TargetName()} made in the scene at map {_map} (entrance {_entrance}, story {_story}, party {_party}, event frame {_frameAtScene}); loaded back to the same room, "
                        + $"story and party, the room up again at event frame {_frameAtLand} (it came up at {_frameAtEntrance} the first time), the scene playing again from event frame {_frameAgain}; no title frame; black at most {_longestBlack:F2} s";
                    _results.Add(line);
                    Debug.Log($"ffx selftest: ok   cutscene save: {line}");
                    if (++_wayIndex < _ways.Length) { _reuse = true; _restarts = 0; Next(Phase.Enter, now); break; }
                    if (++_saveIndex < _saves.Count) { _wayIndex = 0; _reuse = false; _restarts = 0; Next(Phase.Enter, now); break; }
                    Finish(true, Verdict());
                    break;
                }
                case Phase.SceneAgain when elapsed > SceneWait:
                    Finish(false, $"{Where()}: the room's scene did not play again from its entrance: {Describe(s, game, ui)}");
                    break;
            }
        }

        private double StepLimit() => _phase switch
        {
            Phase.Enter => 25,
            Phase.Room => RoomLimit,
            Phase.Scene or Phase.SceneAgain => SceneWait + 10,
            Phase.Landed => 90,
            _ => 30,
        };

        private string TargetName() => _target!.ShortName.Length != 0 ? _target.ShortName : $"{(_target.Classic ? "Classic" : "Anywhere")} save {_target.Id}";

        private string Verdict() => (_results.Count == 1 ? "1 save" : $"{_results.Count} saves") + " made in a cutscene and loaded back at the room's entrance"
            + (_notes.Count == 0 ? "" : "; " + string.Join("; ", _notes));

        /// <summary>The load's question for a save made in a cutscene. While the scene runs no quick save is promised
        /// (the question says what the load leaves); a scene that was over by then asks as any load does. Both end by
        /// saying where the save resumes.</summary>
        private bool ScenePrompt(string prompt, bool inTheScene)
        {
            string name = SaveRules.PromptName(_target!);
            if (inTheScene) return prompt == SaveRules.LoadPrompt(name, false, false, "this cutscene", true)
                || prompt == SaveRules.LoadPrompt(name, false, true, "this cutscene", true);
            return prompt == SaveRules.LoadPrompt(name, false, false, "", true) || prompt == SaveRules.LoadPrompt(name, false, true, "", true)
                || prompt == SaveRules.LoadPrompt(name, true, true, "", true);
        }

        /// <summary>Still in the scene at this moment. Else the save would not be a cutscene's: the scene ended while
        /// the check was busy, so the developer save is loaded again (three times at most).</summary>
        private bool InScene(FfxGame game, double now)
        {
            if (game.SaveAvailability == InACutscene) return true;
            if (++_restarts > 3) { Finish(false, $"{Where()}: the scene ended {(_restarts - 1).ToString(CultureInfo.InvariantCulture)} times before the save (save code {game.SaveAvailability})"); return false; }
            Debug.Log($"ffx selftest: cutscene save: {Where()}: the scene ended before the save (save code {game.SaveAvailability}): starting over");
            _reuse = false;
            Next(Phase.Enter, now);
            return false;
        }

        /// <summary>A developer save with no cutscene in its first seconds: said in the verdict, with what the game answered.</summary>
        private void NoScene(World w, double waited)
        {
            string note = $"developer save {DevSave} (map {w.Map}, story {w.Story}) has no cutscene in its first {waited:F0} s, so none was saved in (save codes seen: {Codes()})";
            _notes.Add(note);
            Debug.Log($"ffx selftest: cutscene save: {note}");
            if (++_saveIndex < _saves.Count) { _wayIndex = 0; _reuse = false; _restarts = 0; Next(Phase.Enter, Time.realtimeSinceStartupAsDouble); return; }
            Finish(_results.Count != 0, Verdict());
        }

        /// <summary>The quick save just written: a new one, in the Anywhere book, for this room, marked as made in a
        /// cutscene, with the toast that says where it loads. False while it is not there yet, and for good once
        /// <paramref name="final"/> (the write had its time).</summary>
        private bool QuickWritten(Ui ui, string what, bool final)
        {
            var entry = NewestQuick(ui);
            if (entry == null || entry.Id == _lastQuick)
            {
                if (final) Finish(false, $"{what} in the scene: no quick save was written (notice \"{ui.SaveNotice}\")");
                return false;
            }
            string toast = SaveRules.QuickSavedNotice(entry);
            if (ui.SaveNotice != toast)
            {
                if (final) Finish(false, $"{what} in the scene: the toast reads \"{ui.SaveNotice}\" (expected \"{toast}\")");
                return false;
            }
            _lastQuick = entry.Id;
            _target = entry;
            if (entry.Classic || !entry.MadeInScene || !entry.metadata.Contains("\"map\":" + _map.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            { Finish(false, $"{what} in the scene: {entry.ShortName} is not marked as made in a cutscene in room {_map} (details \"{entry.metadata}\")"); return false; }
            Debug.Log($"ffx selftest: cutscene save: {what} in the scene: wrote {entry.ShortName}; toast \"{toast}\"; details {entry.metadata}");
            return true;
        }

        /// <summary>The newest quick save, by its Q number and then its time.</summary>
        private static SaveEntry? NewestQuick(Ui ui)
        {
            SaveEntry? newest = null;
            foreach (var entry in ui.SaveLibrary.Read())
                if (!entry.Stock && (newest == null || entry.sequence > newest.sequence
                    || entry.sequence == newest.sequence && SaveLibrary.SavedTicks(entry) > SaveLibrary.SavedTicks(newest))) newest = entry;
            return newest;
        }

        /// <summary>The numbered saves in both books, as "book id".</summary>
        private static HashSet<string> Stock(Ui ui)
        {
            var set = new HashSet<string>();
            foreach (var entry in ui.SaveLibrary.Read()) if (entry.Stock && entry.Id != "0") set.Add(Book(entry));
            return set;
        }

        private static string Book(SaveEntry entry) => (entry.Classic ? "classic " : "anywhere ") + entry.Id;

        /// <summary>A load or a developer save is on its way from here: the screen is watched for a title frame and black stalls.</summary>
        private void Fired()
        {
            _fired = true;
            _wentDown = false;
            _lastFrame = -1;
            _roomMap = 0; // the room is noted again when it comes back
            _frameAtLand = -1;
            _blackSince = -1;
            _longestBlack = 0;
            _sawTitle = false;
        }

        /// <summary>The game's room is shown: not the title, the map loaded, B95's hold let go.</summary>
        private static bool RoomUp(World w) => w.Map != 0 && w.Map != TitleMap && !w.MapLoading && StateView3D.Instance is { } view && view.MapLevel == w.Level && !view.LoadHeld;

        private static string Party(Snapshot s) => s.Save.Frontline.Length == 0 ? "" : BitConverter.ToString(s.Save.Frontline);

        private string Codes()
        {
            var codes = new List<int>(_codes.Keys);
            codes.Sort();
            var parts = new List<string>(codes.Count);
            foreach (int code in codes) parts.Add(FormattableString.Invariant($"{code} for {_codes[code]:F1} s"));
            return parts.Count != 0 ? string.Join(", ", parts) : "none";
        }

        private void Shot(string name)
        {
            if (!_shots) return;
            string dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            Debug.Log($"ffx selftest: cutscene save: picture {name}.png");
        }

        /// <summary>A title frame or a black stall on screen while a load is on its way: the title map shown, or neither
        /// a room, nor the cover, nor a movie's picture.</summary>
        private void WatchScreen(double now, Snapshot s)
        {
            if (!_fired) { _blackSince = -1; return; }
            var world = StateView3D.Instance;
            if (s.World.Map == TitleMap && world != null && world.MapLevel == s.World.Level) _sawTitle = true;
            bool roomShown = world != null && world.MapLevel == s.World.Level && !world.LoadHeld;
            bool cover = LoadingScreen.Instance is { Shown: true } || LoadingScreen.Instance is { Off: true } && LoadCover.Rule.Active;
            bool black = !roomShown && !cover && !(Media.MovieView.Instance is { PictureVisible: true });
            if (!black) { _blackSince = -1; return; }
            if (_blackSince < 0) _blackSince = now;
            _longestBlack = Math.Max(_longestBlack, now - _blackSince);
        }

        private static string Describe(Snapshot s, FfxGame game, Ui ui)
        {
            var w = s.World;
            return $"map {w.Map}, story {w.Story}, control {w.PlayerControl}, loading {w.MapLoading}, change {w.MapChange}, event frame {w.EventFrame}, "
                + $"messages {s.Messages.Count}, save {game.SaveAvailability}, load {game.LoadAvailability}, busy {ui.SaveBusy}, waiting {ui.LoadWaiting}, "
                + $"cover {LoadCover.Rule.Active}, menu \"{ui.Pause.Screen}\", page {ui.SavesPageOpen}";
        }

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: cutscene save: {_phase} -> {phase} ({Where()})");
            _phase = phase;
            _at = now;
            if (phase == Phase.Scene) _sceneAt = 0;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (cutscene save: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
