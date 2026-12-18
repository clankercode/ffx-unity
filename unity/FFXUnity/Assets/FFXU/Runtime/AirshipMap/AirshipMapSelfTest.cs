// FFXU (lane B463a, airship-world-map): greybox self-test (--selftest-airship-map).
// Boots any field save, opens the 3D world-map screen over it, activates and hovers every place in
// turn, confirms one (Selected state + PlaceConfirmed), and checks with numbers: every found label's
// screen rect lies on screen with alpha settled, no two found labels overlap unresolved (crowded
// only after the shift budget), the terrain source is logged, and each step fails fast (~5 s stall).
// Stills land in --airship-map-shots=DIR; --airship-map-cost=S then times the screen closed against open, S seconds
// each (main-thread work less waits, render thread, GPU: mean/p95/p99). The game lock-step (driving the game's own
// list on map 382) is step 3 of METHOD.md and gets its own checks there; this test proves the greybox mechanics.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using Unity.Profiling;
using UnityEngine;
using Overdrive = FFXU.Runtime.UI.Battle.Overdrive;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1130)]
    internal sealed class AirshipMapSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private bool _finished;
        private bool _stepOk; // result of the last WaitUntil (iterators cannot take ref parameters)

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-map"))
                new GameObject("Airship map self-test").AddComponent<AirshipMapSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        // A throw inside Run() ends the coroutine without a verdict, so the run would hang to its time limit: the
        // log callback only notes an AirshipMap exception and the next Update fails the run (no quit inside a callback).
        private string? _exception;

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipMap") || message.Contains("AirshipMap")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        private static void Say(string what) => Debug.Log("ffx selftest airship-map: " + what);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private IEnumerator WaitUntil(Func<bool> ok, string what)
        {
            _stepOk = false;
            double began = Now;
            while (!ok())
            {
                if (Now - began > StepLimit) { Finish(false, "stalled waiting for " + what); yield break; }
                yield return null;
            }
            _stepOk = true;
        }

        private IEnumerator Run()
        {
            double deadline = Now + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                if (Now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (Ready()) { if (readySince < 0) readySince = Now; } else readySince = -1;
                if (readySince >= 0 && Now - readySince > 1.2) break;
                yield return null;
            }
            if (AirshipMapView.Instance == null) { Finish(false, "AirshipMapView is not installed"); yield break; }
            var view = AirshipMapView.Instance;

            // --airship-map-warp=MAP[,ENT]: jump first (382 = the NavMap room, where Spira's mesh is drawn) so the
            // live terrain read has the game's world map to sample.
            if (GameSettings.Arg("airship-map-warp") is { Length: > 0 } warp)
            {
                string[] parts = warp.Split(',');
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)
                    || (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                { Finish(false, "--airship-map-warp takes MAP[,ENTRANCE]"); yield break; }
                int ent = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
                var game = GameHost.Instance!.Game!;
                if (!game.RequestMapJump(map, ent)) { Finish(false, $"jump to {map},{ent} refused: {game.LastError}"); yield break; }
                double settledSince = -1, warpDeadline = Now + 60.0;
                while (true)
                {
                    if (Now > warpDeadline) { Finish(false, $"map {map} never settled after the jump"); yield break; }
                    var cur = GameHost.Instance.View.Current;
                    var stage = StateView3D.Instance;
                    bool there = cur != null && cur.World.Map == map && !cur.World.MapChange && !cur.World.SceneLoading
                        && stage != null && stage.MapLevel == cur.World.Level && stage.ModelsPending == 0;
                    if (there) { if (settledSince < 0) settledSince = Now; } else settledSince = -1;
                    if (settledSince >= 0 && Now - settledSince > 2.0) break;
                    yield return null;
                }
                Say($"warped to map {map},{ent}: parts={StateView3D.Instance?.MapParts?.Count ?? 0}");
            }
            if (StateView3D.Instance?.MapParts is { Count: > 0 } stageParts && GameSettings.Flag("airship-map-probe"))
                AirshipMapData.LogParts(stageParts);

            // --airship-map-unlock-all: every discoverable destination found, in this run's memory only (the cheat call
            // the airship helper uses; nothing is saved), so one developer save gives the some-found and all-found stills.
            if (GameSettings.Flag("airship-map-unlock-all"))
            {
                var game = GameHost.Instance!.Game!;
                int before = game.AirshipDestinations();
                long ticket = game.UnlockAirshipDestinations(FfxGame.AirshipDiscoverableMask);
                if (ticket <= 0) { Finish(false, "unlock-all refused: " + game.LastError); yield break; }
                yield return WaitUntil(() => game.AirshipDestinations() == (int)FfxGame.AirshipDiscoverableMask, "the unlock-all ticket");
                if (!_stepOk) yield break;
                Say($"unlock-all: mask 0x{before:x3} -> 0x{game.AirshipDestinations():x3}");
            }
            // --airship-map-mask=0xNNN: exactly these discoverable places found (the developer clear, then the unlock),
            // in this run's memory only, for the some-found still from a save that has all of them (developer save 108).
            else if (ParseMask(GameSettings.Arg("airship-map-mask")) is uint want)
            {
                var game = GameHost.Instance!.Game!;
                int before = game.AirshipDestinations();
                if (game.DevClearAirshipDestinations() <= 0) { Finish(false, "mask: the developer clear was refused"); yield break; }
                yield return WaitUntil(() => game.AirshipDestinations() == 0, "the developer clear");
                if (!_stepOk) yield break;
                if (want != 0)
                {
                    long ticket = game.UnlockAirshipDestinations(want);
                    if (ticket <= 0) { Finish(false, "mask: unlock refused: " + game.LastError); yield break; }
                    yield return WaitUntil(() => game.AirshipDestinations() == (int)want, "the mask's unlock ticket");
                    if (!_stepOk) yield break;
                }
                Say($"mask: 0x{before:x3} -> 0x{game.AirshipDestinations():x3}");
            }

            // --airship-map-lockstep (with --airship-map-board, warped to 382): the board against the game's own list.
            if (GameSettings.Flag("airship-map-lockstep"))
            {
                yield return RunLockStep(view, ShotsDir());
                if (!_finished) Finish(false, "the lock-step run ended without a verdict");
                yield break;
            }

            // Open with the offline test world when asked (--airship-map-offline), else the live read.
            bool offline = GameSettings.Flag("airship-map-offline");
            bool opened = offline
                ? view.Open(AirshipMapData.TestWorld(), AirshipMapLook.Greybox())
                : view.OpenLive();
            if (!opened) { Finish(false, "view.Open returned false"); yield break; }
            yield return WaitUntil(() => view.IsOpen && view.FramesOpen > 2, "the map view to draw");
            if (!_stepOk) yield break;
            var world = view.World!;
            Say(string.Format(CultureInfo.InvariantCulture,
                "open: places={0} fromGame={1} seaLevel={2:F2} screen={3}x{4}",
                world.Places.Length, world.FromGame, world.SeaLevel, Screen.width, Screen.height));

            string? shots = ShotsDir();

            // Step H: the screen opens on the whole map (every place framed with its label); the stage is drawn into a
            // texture shown as the layer's opaque backdrop, and the layer sits over the game's UI (its list screen and
            // help line) and under FFXU's front tier.
            yield return Settle(view, "the opening overview");
            if (!_stepOk) yield break;
            if (!StageCheck(view)) yield break;
            Say(string.Format(CultureInfo.InvariantCulture, "open overview: distance={0:F1} in-overview={1}",
                view.CameraDistance, view.InOverview));
            yield return Shot(shots, "airship-map-overview.png");

            int foundCount = 0;
            for (int i = 0; i < world.Places.Length; i++)
                if (world.Places[i].Found) foundCount++;
            if (foundCount == 0) { Finish(false, "no found places to exercise"); yield break; }

            // Overlap census, on the overview frame the still above shows: every found label pair must be disjoint or the
            // lower one flagged crowded, and every found label must be on screen there. Each label's rect is logged from
            // this one frame, so the still's numbers (rects, overlaps, places on screen) can be rechecked
            // (census-check.py). The drawn rect of each label (its element's laid-out box, back in screen px) must be the
            // rect the layout asked for: panel units are not pixels (step H).
            int unresolved = 0, onScreen = 0;
            for (int i = 0; i < world.Places.Length; i++)
            {
                var l = view.Labels[i];
                Rect r = l.ScreenRect;
                bool on = OnScreen(r);
                if (world.Places[i].Found && on) onScreen++;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "census label {0} (id={1} found={2}) rect=({3:F0},{4:F0} {5:F0}x{6:F0}) state={7} alpha={8:F2} crowded={9} onscreen={10}",
                    i, world.Places[i].Id, world.Places[i].Found, r.x, r.y, r.width, r.height, l.State, l.Alpha,
                    l.Crowded, on));
            }
            for (int i = 0; i < world.Places.Length; i++)
            for (int j = i + 1; j < world.Places.Length; j++)
            {
                if (!world.Places[i].Found || !world.Places[j].Found) continue;
                var a = view.Labels[i]; var b = view.Labels[j];
                if (a.ScreenRect.Overlaps(b.ScreenRect) && !a.Crowded && !b.Crowded) unresolved++;
            }
            Say($"overlap census: unresolved={unresolved} found={foundCount} onscreen={onScreen}/{foundCount} "
                + $"screen={Screen.width}x{Screen.height}");
            if (unresolved > 0) { Finish(false, unresolved + " unresolved label overlaps"); yield break; }
            if (onScreen < foundCount)
            {
                Finish(false, $"the overview shows {onScreen} of {foundCount} found labels on screen");
                yield break;
            }
            if (!DrawnMatchesLayout(view, world)) yield break;

            // Activate every found place in turn; let the eased camera and labels settle; record rects.
            int confirmed = -1;
            view.PlaceConfirmed += i => confirmed = i;
            for (int i = 0; i < world.Places.Length; i++)
            {
                var place = world.Places[i];
                if (!place.Found) continue;
                view.SetActive(i);
                var label = view.Labels[i];
                yield return WaitUntil(() =>
                        view.ActiveIndex == i && label.State == AirshipLabelState.Active && label.Alpha > 0.95f,
                    "label " + place.Id + " to settle Active");
                if (!_stepOk) yield break;
                Rect r = label.ScreenRect;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "place {0} (id={1} bit={2} map={3}) rect=({4:F0},{5:F0} {6:F0}x{7:F0}) alpha={8:F2} crowded={9}",
                    i, place.Id, place.Bit, place.Map, r.x, r.y, r.width, r.height, label.Alpha, label.Crowded));
                if (!OnScreen(r))
                {
                    Finish(false, string.Format(CultureInfo.InvariantCulture,
                        "active label for {0} is off screen: ({1:F0},{2:F0} {3:F0}x{4:F0}) on {5}x{6}",
                        place.Id, r.x, r.y, r.width, r.height, Screen.width, Screen.height));
                    yield break;
                }
            }

            // Hover path: the hovered label must reach Hover and grow past an Idle found label (both carry
            // the same camera-distance scale, so the ratio is the look's Hover/Idle size ratio).
            int hoverIdx = -1, idleIdx = -1;
            for (int i = 0; i < world.Places.Length; i++)
            {
                if (!world.Places[i].Found || i == view.ActiveIndex) continue;
                if (hoverIdx < 0) hoverIdx = i;
                else if (idleIdx < 0) idleIdx = i;
            }
            if (hoverIdx >= 0)
            {
                view.SetHoverForTest(hoverIdx);
                var label = view.Labels[hoverIdx];
                var idle = idleIdx >= 0 ? view.Labels[idleIdx] : null;
                yield return WaitUntil(() => label.State == AirshipLabelState.Hover
                        && (idle == null || label.Scale > idle.Scale * 1.05f),
                    "label " + world.Places[hoverIdx].Id + " to settle Hover");
                if (!_stepOk) yield break;
                Say(string.Format(CultureInfo.InvariantCulture, "hover {0}: scale={1:F3} idle={2:F3}",
                    world.Places[hoverIdx].Id, label.Scale, idle?.Scale ?? 0f));
                yield return Shot(shots, "airship-map-hover.png");
            }

            // --airship-map-clip=S (with --airship-map-shots): S seconds (at most 20) of 60 fps frames in <shots>/clip/
            // while the active place steps to the next found one each second, so the eased camera and labels can be
            // watched (ffmpeg -framerate 60 -i clip/%04d.jpg; frames.csv's first line says whether to flip). Recorder:
            // the runtime's shared FrameClip, asked for each frame right after the end of frame (lane B455's rule).
            int clipSeconds = Math.Min(GameSettings.Int("airship-map-clip", 0), 20);
            if (clipSeconds > 0 && shots != null)
            {
                string clipDir = Path.Combine(shots, "clip");
                var clip = new Overdrive.FrameClip(clipDir, clipSeconds * 60 + 60);
                int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                var gaps = new List<double>(clipSeconds * 60 + 60);
                var end = new WaitForEndOfFrame();
                int step = view.ActiveIndex;
                view.ShowOverview(snap: false); // the clip opens on the whole map, then flies place to place
                double start = Now, nextStep = Now + 1.5;
                while (Now - start < clipSeconds)
                {
                    if (Now >= nextStep)
                    {
                        nextStep = Now + 1.0;
                        for (int k = 0; k < world.Places.Length; k++)
                        {
                            step = (step + 1) % world.Places.Length;
                            if (world.Places[step].Found) { view.SetActive(step); break; }
                        }
                    }
                    yield return end;
                    clip.Frame((uint)Time.frameCount);
                    gaps.Add(Time.unscaledDeltaTime * 1000.0);
                }
                double drainEnd = Now + 25.0;
                while (clip.Pending > 0 && Now < drainEnd) yield return null;
                clip.Close();
                Application.targetFrameRate = wasRate;
                QualitySettings.vSyncCount = wasVsync;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "clip {0} frames={1} skipped={2} refused={3} pending={4} gap median={5:F1}ms p95={6:F1}ms",
                    clipDir, clip.Frames, clip.Skipped, clip.Refused, clip.Pending, Pct(gaps, 0.5), Pct(gaps, 0.95)));
                if (clip.Frames == 0 || clip.Refused > 0)
                {
                    Finish(false, $"the clip took {clip.Frames} frames and refused {clip.Refused}");
                    yield break;
                }
            }

            // Confirm the active place: Selected state + the event the lock-step will consume.
            int expect = view.ActiveIndex;
            if (!view.Confirm()) { Finish(false, "Confirm() refused the active place"); yield break; }
            var sel = view.Labels[expect];
            yield return WaitUntil(() => sel.State == AirshipLabelState.Selected && confirmed == expect,
                "the Selected state after Confirm");
            if (!_stepOk) yield break;
            yield return Shot(shots, "airship-map-selected.png");

            view.Close();
            yield return WaitUntil(() => !view.IsOpen, "the view to close");
            if (!_stepOk) yield break;

            // --airship-map-cost=S: the screen's cost, closed against open (the active place moving every second so the
            // camera and labels ease), S seconds each: main-thread work less its waits, render thread, GPU.
            int costSeconds = Math.Min(GameSettings.Int("airship-map-cost", 0), 60);
            if (costSeconds > 0)
            {
                yield return RunCost(view, offline, costSeconds);
                if (_finished) yield break;
            }
            Finish(true, $"greybox mechanics OK: {foundCount} found places, 0 unresolved overlaps, "
                + "terrain source=" + (world.FromGame ? "game" : "procedural-fallback"));
        }

        private static string? ShotsDir() => GameSettings.Arg("airship-map-shots") is { Length: > 0 } d
            ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;

        /// <summary>
        /// Step J, the live lock-step (--airship-map-lockstep with --airship-map-board, on map 382). The game's Confirm opens
        /// its own list; the board (AirshipMapBoardHost) takes it over from B400's NavMap read; then every found place is
        /// picked on the board the way a player does (the view's active place and Confirm), and the lock-step must bring the
        /// game's own cursor to it: the game asks its own question (layer 29) with the read on the picked destination id.
        /// Each question is answered with Cancel, so nothing travels. Fails on a refused pick, a lost question, or a
        /// question about another destination.
        /// </summary>
        private IEnumerator RunLockStep(AirshipMapView view, string? shots)
        {
            var board = AirshipMapBoardHost.Instance;
            if (board == null) { Finish(false, "--airship-map-lockstep needs --airship-map-board"); yield break; }
            var host = GameHost.Instance!;
            var flow = board.Flow;
            Snapshot? Cur() => host.View.Current;
            BoardFacts Facts() => AirshipMapBoardHost.FactsOf(Cur(), AirshipMapBoardHost.NavMapReader);

            // The NavMap's main screen first (its window 1 up), as the game shows it after the jump.
            double until = Now + 20.0;
            while (!WindowOneUp(Cur()) && Now < until) yield return null;
            Say("lockstep: main screen window=" + WindowOneUp(Cur()) + " shown=[" + ShownLayers(Cur()) + "]");
            for (double t = Now + 0.7; Now < t;) yield return null;

            yield return OpenBoard(host, view, flow, Facts, "the first time");
            if (_finished) yield break;
            var world = view.World!;
            var first = AirshipMapBoardHost.ReadGame();
            int found = 0;
            for (int i = 0; i < world.Places.Length; i++) if (world.Places[i].Found) found++;
            Say($"lockstep: board up: read row={first.Row} last={first.LastRow} dest={first.DestId} found={found}");
            yield return Shot(shots, "airship-map-board.png");

            int asked = 0;
            bool shotAsk = false;
            for (int i = 0; i < world.Places.Length; i++)
            {
                var place = world.Places[i];
                if (!place.Found) continue;
                if (flow.Phase != BoardPhase.Board || !view.IsOpen)
                {
                    yield return OpenBoard(host, view, flow, Facts, "before " + place.Id);
                    if (_finished) yield break;
                }
                view.SetActive(i, snap: true);
                double picked = Now;
                if (!view.Confirm()) { Finish(false, "the view refused to confirm " + place.Id); yield break; }
                if (flow.Phase != BoardPhase.Driving && flow.Phase != BoardPhase.GameAsks)
                {
                    Finish(false, $"the board refused the pick of {place.Id} (dest {place.DestId}): phase={flow.Phase} {flow.LastRefusal}");
                    yield break;
                }
                // The game's question about the picked row, or the flow's refusal (cursor never got there / not in the list).
                // The list's own cursor is read on every frame before the question shows: while the game asks, the
                // script's cursor variables hold its two answers, so the last list read is the row Confirm acted on.
                // The flow ends a stalled drive itself (DriveStallSeconds); this bound only catches a flow that never does.
                double limit = Now + NavMapBoardFlow.DriveBoundSeconds(first.LastRow) + NavMapBoardFlow.AskWaitSeconds + 3.0;
                NavMapRead listRead = AirshipMapBoardHost.ReadGame();
                while (Now < limit && !(flow.Phase == BoardPhase.GameAsks && Facts().AskShown)
                       && !(flow.Phase != BoardPhase.Driving && flow.Phase != BoardPhase.GameAsks))
                {
                    yield return null;
                    if (!Facts().AskShown && AirshipMapBoardHost.ReadGame() is { Active: true } r && r.LastRow == first.LastRow)
                        listRead = r;
                }
                var askRead = AirshipMapBoardHost.ReadGame();
                if (!(flow.Phase == BoardPhase.GameAsks && Facts().AskShown))
                {
                    Finish(false, $"{place.Id} (dest {place.DestId}): the game never asked; phase={flow.Phase} "
                        + $"refusal='{flow.LastRefusal}' list row={listRead.Row} dest={listRead.DestId} shown=[{ShownLayers(Cur())}]");
                    yield break;
                }
                Say(string.Format(CultureInfo.InvariantCulture,
                    "lockstep: {0} dest={1} asked after {2:F2}s: list cursor row={3} last={4} dest={5}; "
                    + "while asking the read is row={6} last={7} (the answers)",
                    place.Id, place.DestId, Now - picked, listRead.Row, listRead.LastRow, listRead.DestId,
                    askRead.Row, askRead.LastRow));
                if (!listRead.Active || listRead.DestId != place.DestId)
                {
                    Finish(false, $"{place.Id}: Confirm went in on destination {listRead.DestId}, the board picked {place.DestId}");
                    yield break;
                }
                if (flow.LockStep.RowOf(place.DestId) != listRead.Row)
                {
                    Finish(false, $"{place.Id}: the lock-step forgot row {listRead.Row} while the game asked");
                    yield break;
                }
                asked++;
                if (!shotAsk) { shotAsk = true; yield return Shot(shots, "airship-map-asks.png"); }

                // No: Cancel until the question goes; the flow goes back to the board with the list (or Off, reopened above).
                until = Now + 6.0;
                double nextTap = Now;
                while (Facts().AskShown)
                {
                    if (Now > until) { Finish(false, "the game's question did not go after Cancel"); yield break; }
                    if (Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.CancelScan, 2)) nextTap = Now + 0.65;
                    yield return null;
                }
            }
            Finish(true, $"lock-step: {asked} of {found} board picks brought the game's own cursor to their destination "
                + "(the game asked about each; each answered No)");
        }

        /// <summary>Taps the game's Confirm (spaced, never while its list or question is up) until the board has the list.</summary>
        private IEnumerator OpenBoard(GameHost host, AirshipMapView view, NavMapBoardFlow flow, Func<BoardFacts> facts, string when)
        {
            double until = Now + 25.0, nextTap = Now;
            while (!(flow.Phase == BoardPhase.Board && view.IsOpen))
            {
                var f = facts();
                if (Now > until)
                {
                    var r = AirshipMapBoardHost.ReadGame();
                    Finish(false, $"the board never took the game's list ({when}): list={f.ListShown} ask={f.AskShown} "
                        + $"phase={flow.Phase} read active={r.Active} row={r.Row} dest={r.DestId} "
                        + $"shown=[{ShownLayers(GameHost.Instance?.View.Current)}]");
                    yield break;
                }
                if (f.AskShown)
                {
                    if (Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.CancelScan, 2)) nextTap = Now + 0.65;
                }
                else if (!f.ListShown && Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.ConfirmScan, 2))
                    nextTap = Now + 0.65;
                yield return null;
            }
        }

        private static bool WindowOneUp(Snapshot? s)
        {
            if (s == null) return false;
            foreach (var m in s.Messages)
                if (m.State == 2 && m.Window == 1 && m.Text.Length > 0) return true;
            return false;
        }

        private static string ShownLayers(Snapshot? s)
        {
            if (s == null || !s.Layers.Valid) return "-";
            var sb = new System.Text.StringBuilder();
            foreach (var e in s.Layers.Entries)
                if (e.Scene == s.Layers.Scene && e.Shown) { if (sb.Length > 0) sb.Append(','); sb.Append(e.Id); }
            return sb.ToString();
        }

        private IEnumerator RunCost(AirshipMapView view, bool offline, int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var main = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var gap = new List<double>(4096);

            IEnumerator Phase(string name, bool open)
            {
                main.Clear(); render.Clear(); gpu.Clear(); gap.Clear();
                int step = 0;
                double nextStep = Now + 1.0;
                for (double t0 = Now; Now - t0 < 1.0;) yield return null; // settle
                double start = Now;
                while (Now - start < seconds)
                {
                    if (open && Now >= nextStep && view.World is { } w && w.Places.Length > 0)
                    {
                        nextStep = Now + 1.0;
                        for (int k = 0; k < w.Places.Length; k++)
                        {
                            int i = (++step) % w.Places.Length;
                            if (w.Places[i].Found) { view.SetActive(i); break; }
                        }
                    }
                    yield return null;
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double waits = (recWaitPresent.Valid ? Math.Max(0L, recWaitPresent.LastValue) : 0L) * 1e-6
                            + (recWaitFps.Valid ? Math.Max(0L, recWaitFps.LastValue) : 0L) * 1e-6;
                        main.Add(Math.Max(0.0, recMain.LastValue * 1e-6 - waits));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) render.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpu.Add(recGpu.LastValue * 1e-6);
                }
                Say(string.Format(CultureInfo.InvariantCulture,
                    "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms p99={6:F3}ms | "
                    + "render mean={7:F3}ms p99={8:F3}ms | gpu mean={9:F3}ms p95={10:F3}ms p99={11:F3}ms | "
                    + "frame_gap mean={12:F3}ms p99={13:F3}ms",
                    name, gap.Count, Screen.width, Screen.height,
                    Mean(main), Pct(main, 0.95), Pct(main, 0.99), Mean(render), Pct(render, 0.99),
                    Mean(gpu), Pct(gpu, 0.95), Pct(gpu, 0.99), Mean(gap), Pct(gap, 0.99)));
            }

            yield return Phase("closed", false);
            bool opened = offline ? view.Open(AirshipMapData.TestWorld(), AirshipMapLook.Greybox()) : view.OpenLive();
            if (!opened) { Finish(false, "cost: view.Open returned false"); yield break; }
            yield return WaitUntil(() => view.IsOpen && view.FramesOpen > 2, "the map view to draw (cost)");
            if (!_stepOk) yield break;
            yield return Phase("open", true);
            view.Close();
            yield return WaitUntil(() => !view.IsOpen, "the view to close (cost)");
        }

        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0;
            double sum = 0;
            for (int i = 0; i < v.Count; i++) sum += v[i];
            return sum / v.Count;
        }

        private static double Pct(List<double> v, double p)
        {
            if (v.Count == 0) return 0;
            var copy = new List<double>(v);
            copy.Sort();
            return copy[Mathf.Clamp((int)Math.Ceiling(copy.Count * p) - 1, 0, copy.Count - 1)];
        }

        /// <summary>--airship-map-mask: hex with or without 0x, kept to the discoverable bits; null when absent or
        /// unreadable (then the run keeps the save's own mask).</summary>
        internal static uint? ParseMask(string? arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) return null;
            string s = arg!.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (!uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint m)) return null;
            return m & FfxGame.AirshipDiscoverableMask;
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange;

        /// <summary>The eased camera reaches its targets, then the labels get 0.8 s to ease (rate 10: within 0.04 %).</summary>
        private IEnumerator Settle(AirshipMapView view, string what)
        {
            yield return WaitUntil(() => view.CameraSettled(), "the camera to settle on " + what);
            if (!_stepOk) yield break;
            double until = Now + 0.8;
            while (Now < until) yield return null;
        }

        /// <summary>
        /// Step H: the stage is drawn into its own texture, live and shown on the opaque backdrop, and the screen's layer
        /// sits over the game's UI tier (the safe area, where the game's own list and help line are) and under every
        /// FFXU front layer (Esc menu, toasts, bug report).
        /// </summary>
        private bool StageCheck(AirshipMapView view)
        {
            var layer = view.Layer;
            var root = layer?.parent;
            var rt = view.StageTarget;
            int at = root?.IndexOf(layer) ?? -1, safe = -1, frontBelow = 0, frontAbove = 0;
            if (root != null)
            {
                for (int i = 0; i < root.childCount; i++)
                    if (root[i].name == UI.SafeArea.Name) { safe = i; break; }
                // a front layer between the game's UI and the map would be hidden by it (one under the game's own UI is
                // not the map's to move)
                for (int i = safe + 1; i < root.childCount; i++)
                    if (root[i] != layer && UI.UiOrder.IsFront(root[i]))
                    {
                        if (i < at) frontBelow++;
                        else frontAbove++;
                    }
            }
            Say(string.Format(CultureInfo.InvariantCulture,
                "stage: shown={0} texture={1} msaa={2} format={3} layer-index={4} safe-index={5} front-below={6} front-above={7}",
                view.StageShown, rt != null ? rt.width + "x" + rt.height : "none", rt != null ? rt.antiAliasing : 0,
                rt != null ? rt.graphicsFormat.ToString() : "-", at, safe, frontBelow, frontAbove));
            if (!view.StageShown) { Finish(false, "the stage is not shown from its own texture (the game's UI shows through)"); return false; }
            if (rt == null || rt.width != Screen.width || rt.height != Screen.height)
            {
                Finish(false, "the stage texture is not the screen's size");
                return false;
            }
            if (safe < 0 || at <= safe) { Finish(false, "the map's layer is not over the game's UI (safe area)"); return false; }
            if (frontBelow > 0) { Finish(false, frontBelow + " front-tier layers are under the map's layer"); return false; }
            return true;
        }

        /// <summary>Every shown found label is drawn where the layout put it: its element's laid-out box, back in screen
        /// px, within 3 px of the layout's rect on every edge (one panel unit is up to 1.6 px at large sizes).</summary>
        private bool DrawnMatchesLayout(AirshipMapView view, AirshipMapWorld world)
        {
            float worst = 0f;
            int checkedCount = 0, worstAt = -1;
            for (int i = 0; i < world.Places.Length; i++)
            {
                if (!world.Places[i].Found) continue;
                Rect? drawn = view.DrawnScreenRect(i);
                if (drawn == null) continue;
                Rect want = view.Labels[i].ScreenRect, got = drawn.Value;
                float d = Mathf.Max(Mathf.Max(Mathf.Abs(got.xMin - want.xMin), Mathf.Abs(got.yMin - want.yMin)),
                    Mathf.Max(Mathf.Abs(got.xMax - want.xMax), Mathf.Abs(got.yMax - want.yMax)));
                checkedCount++;
                if (d > worst) { worst = d; worstAt = i; }
            }
            Say(string.Format(CultureInfo.InvariantCulture,
                "drawn-vs-layout: labels={0} worst={1:F1}px at={2} screen={3}x{4}",
                checkedCount, worst, worstAt >= 0 ? world.Places[worstAt].Id : "-", Screen.width, Screen.height));
            if (checkedCount == 0) { Finish(false, "no found label was drawn"); return false; }
            if (worst > 3f)
            {
                Finish(false, string.Format(CultureInfo.InvariantCulture,
                    "label {0} is drawn {1:F1} px from where the layout put it", world.Places[worstAt].Id, worst));
                return false;
            }
            return true;
        }

        private static bool OnScreen(Rect r)
        {
            const float slack = 40f;
            return r.width > 0f && r.height > 0f
                && r.xMin >= -slack && r.yMin >= -slack
                && r.xMax <= Screen.width + slack && r.yMax <= Screen.height + slack;
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            int w = rgba.width, h = rgba.height;
            var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
            rgb.SetPixels32(rgba.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(rgba);
            Say($"picture {file} ({w}x{h})");
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log("ffx selftest airship-map PASS: " + detail);
            else Debug.LogError("ffx selftest airship-map FAIL: " + detail);
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
