// FFXU (lane B463b, airship-map-design): the stage-1 looks' pictures (--selftest-airship-looks).
// Boots a field save, jumps to the NavMap room (382: where the game draws Spira's world-map mesh), reads the island
// from it in memory, and for each look (--airship-looks=paper,vellum,chart; all by default) builds the diorama with the
// same four places and takes, at the window's size: an overview with every label idle, then the same view with one
// place hovered and another selected (--airship-looks-shots=DIR). --airship-looks-clip=S adds an S-second 60 fps clip
// per look: idle, hover a place, select it (the camera eases in), back out (<shots>/<look>-clip/, frames.csv's first line
// says whether to flip). --airship-looks-cost=S times each look's open screen against the stage hidden, S seconds each
// (main-thread work less waits, render thread, GPU: mean/p95/p99). --airship-looks-seam instead opens each look on
// B463a's own screen (AirshipMapView, through LookSeam) with every place: seam-<look>-{idle,states,selected}-<size>.png.
// Nothing read from the game is written anywhere but the pictures in the run's own folder.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.AirshipMap;
using Unity.Profiling;
using UnityEngine;
using Overdrive = FFXU.Runtime.UI.Battle.Overdrive;

namespace FFXU.Runtime.AirshipMapLooks
{
    [DefaultExecutionOrder(1131)]
    internal sealed class AirshipLookSelfTest : MonoBehaviour
    {
        private const double StepLimit = 8.0;
        /// <summary>The places every look shows: Besaid Falls, Sanubia Sands, Mi'ihen Ruins, Omega Ruins (bits).</summary>
        internal static readonly int[] PlaceBits = { 7, 10, 8, 2 };
        /// <summary>Which of them the "states" still hovers and selects.</summary>
        internal const int HoverPlace = 1, SelectPlace = 3;

        private bool _finished, _stepOk;
        private string? _exception;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-looks"))
                new GameObject("Airship looks self-test").AddComponent<AirshipLookSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipLook") || stack.Contains("AirshipMapLooks") || message.Contains("AirshipLook")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        private static void Say(string what) => Debug.Log("ffx selftest airship-looks: " + what);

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

        private IEnumerator Pause(double seconds)
        {
            double until = Now + seconds;
            while (Now < until) yield return null;
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange;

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

            // the NavMap room, where the game's own world-map mesh is loaded (the island every look draws)
            int map = AirshipMapData.NavMapRoom;
            var game = GameHost.Instance!.Game!;
            if (!game.RequestMapJump(map, 0)) { Finish(false, $"jump to {map} refused: {game.LastError}"); yield break; }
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

            float t0 = Time.realtimeSinceStartup;
            int grid = Mathf.Clamp(GameSettings.Int("airship-looks-grid", 512), 128, 1024);
            var field = LookField.FromLive(grid, out string detail);
            Say(string.Format(CultureInfo.InvariantCulture, "field: {0} ({1:F0} ms)", detail, (Time.realtimeSinceStartup - t0) * 1000f));
            if (field == null)
            {
                if (!GameSettings.Flag("airship-looks-synthetic")) { Finish(false, "the island could not be read: " + detail); yield break; }
                field = LookField.Synthetic(grid);
                Say("field: the synthetic island (asked for with --airship-looks-synthetic)");
            }

            HideOverlays();
            var looks = Looks(GameSettings.Arg("airship-looks"));
            if (looks.Count == 0) { Finish(false, "--airship-looks named no known look"); yield break; }
            string? shots = GameSettings.Arg("airship-looks-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            int clipSeconds = Math.Min(GameSettings.Int("airship-looks-clip", 0), 12);
            int costSeconds = Math.Min(GameSettings.Int("airship-looks-cost", 0), 20);
            string size = Screen.width + "x" + Screen.height;
            // the room as the game draws it, for the gallery's reference (never a look)
            yield return Shot(shots, "game-room-" + size + ".png");

            if (GameSettings.Flag("airship-looks-seam"))
            {
                yield return SeamShots(looks, field, shots, size);
                if (!_finished)
                    Finish(true, string.Format(CultureInfo.InvariantCulture, "{0} looks drawn on the map's seam at {1}", looks.Count, size));
                yield break;
            }

            var stageView = LookStage.Create();
            yield return null;
            var cost = new List<string>();
            if (costSeconds > 0)
            {
                yield return Cost(stageView, null, costSeconds, cost);
                if (_finished) yield break;
            }
            foreach (var design in looks)
            {
                t0 = Time.realtimeSinceStartup;
                stageView.Show(design, field, Places());
                Say(string.Format(CultureInfo.InvariantCulture, "look {0}: built in {1:F0} ms, overview distance {2:F1}",
                    design.Id, (Time.realtimeSinceStartup - t0) * 1000f, stageView.Cam != null ? stageView.Cam.transform.position.magnitude : 0f));
                yield return WaitUntil(() => stageView.Shown, "look " + design.Id + " to be shown");
                if (!_stepOk) yield break;
                yield return Pause(0.6);
                if (!CheckStage(stageView, design)) yield break;
                yield return Shot(shots, design.Id + "-idle-" + size + ".png");

                // the same view, one place hovered and another selected; then the labels' contrast as drawn
                stageView.SetState(HoverPlace, 1);
                stageView.SetState(SelectPlace, 3);
                yield return Pause(LookDesign.SelectIn + 0.35);
                yield return Shot(shots, design.Id + "-states-" + size + ".png");
                for (int s = 0; s < 4; s++)
                    Say(string.Format(CultureInfo.InvariantCulture, "look {0}: state {1} contrast {2:F2}", design.Id, s, design.Contrast(s)));

                if (clipSeconds > 0 && shots != null)
                {
                    yield return Clip(stageView, Path.Combine(shots, design.Id + "-clip-" + size), clipSeconds);
                    if (_finished) yield break;
                }
                if (costSeconds > 0)
                {
                    // the open screen as it mostly is (the view still, the selection stepping place to place), then the
                    // worst case: the camera never at rest (easing between the board and a place, back to back)
                    for (int i = 0; i < stageView.Places.Length; i++) stageView.SetState(i, 0, snap: true);
                    stageView.Overview(snap: true);
                    yield return Cost(stageView, design, costSeconds, cost, moving: false);
                    if (_finished) yield break;
                    stageView.Overview(snap: true);
                    yield return Cost(stageView, design, costSeconds, cost, moving: true);
                    if (_finished) yield break;
                    stageView.Overview(snap: true);
                }
            }
            stageView.Hide();
            foreach (var line in cost) Say(line);
            Destroy(stageView.gameObject);
            Finish(true, string.Format(CultureInfo.InvariantCulture, "{0} looks drawn at {1} from the {2} island ({3:P1} land)",
                looks.Count, size, field.FromGame ? "game's" : "synthetic", field.LandShare));
        }

        /// <summary>
        /// --airship-looks-seam: each look on B463a's own screen (AirshipMapView) through <see cref="LookSeam.For"/>, with
        /// the live world (every place, the save's found mask). Pictures: the overview idle; one place hovered and another
        /// active (the camera eased to it); that place confirmed. A fresh view per look (the core builds its scene once).
        /// </summary>
        private IEnumerator SeamShots(List<LookDesign> looks, LookField field, string? shots, string size)
        {
            foreach (var design in looks)
            {
                var go = new GameObject("Airship map view (look " + design.Id + ")");
                var view = go.AddComponent<AirshipMapView>();
                yield return null;
                var world = AirshipMapData.BuildWorldLive();
                int first = -1, second = -1;
                for (int i = 0; i < world.Places.Length; i++)
                {
                    if (!world.Places[i].Found) continue;
                    if (first < 0) first = i;
                    else if (second < 0) second = i;
                }
                float t0 = Time.realtimeSinceStartup;
                if (!view.Open(world, LookSeam.For(design, field)))
                {
                    Finish(false, "look " + design.Id + ": the map's view would not open");
                    yield break;
                }
                Say(string.Format(CultureInfo.InvariantCulture, "seam {0}: opened in {1:F0} ms, {2} places, found {3} and {4}",
                    design.Id, (Time.realtimeSinceStartup - t0) * 1000f, world.Places.Length, first, second));
                yield return WaitUntil(() => view.StageShown, "look " + design.Id + " on the map's view");
                if (!_stepOk) yield break;
                yield return Pause(0.8);
                yield return Shot(shots, "seam-" + design.Id + "-idle-" + size + ".png");

                if (first >= 0 && second >= 0)
                {
                    view.SetHoverForTest(first);
                    view.SetActive(second);
                    yield return WaitUntil(() => view.CameraSettled(), "the camera on " + world.Places[second].Id);
                    if (!_stepOk) yield break;
                    yield return Pause(0.5);
                    yield return Shot(shots, "seam-" + design.Id + "-states-" + size + ".png");
                    view.SetHoverForTest(-1);
                    view.Confirm();
                    yield return Pause(LookDesign.SelectIn + 0.4);
                    yield return Shot(shots, "seam-" + design.Id + "-selected-" + size + ".png");
                }
                // where each label ended (and how faded): the occlusion and crowding read the core's greybox heights
                for (int i = 0; i < world.Places.Length; i++)
                {
                    var r = view.DrawnScreenRect(i);
                    var l = view.Labels[i];
                    Say(string.Format(CultureInfo.InvariantCulture,
                        "seam {0}: place {1} ({2}) found {3} state {4} alpha {5:F2} crowded {6} rect {7}",
                        design.Id, world.Places[i].Id, world.Places[i].Name, world.Places[i].Found, l.State, l.Alpha, l.Crowded,
                        r is { } rr ? string.Format(CultureInfo.InvariantCulture, "({0:F0},{1:F0} {2:F0}x{3:F0})", rr.x, rr.y, rr.width, rr.height) : "hidden"));
                }
                view.Close();
                Destroy(go);
                yield return null;
                yield return null;
            }
        }

        internal static List<LookDesign> Looks(string? arg)
        {
            var list = new List<LookDesign>();
            if (string.IsNullOrWhiteSpace(arg))
            {
                list.AddRange(LookDesign.All());
                return list;
            }
            foreach (var id in arg!.Split(','))
                if (LookDesign.ById(id.Trim()) is { } d) list.Add(d);
            return list;
        }

        /// <summary>The four places with their names from the game's text (ids when the text is not there).</summary>
        private static List<LookPlace> Places()
        {
            var list = new List<LookPlace>();
            foreach (int bit in PlaceBits)
            {
                foreach (var fact in AirshipMapData.Destinations)
                {
                    if (fact.Bit != bit || fact.IsPassword) continue;
                    string name = AirshipMapData.NameForBit?.Invoke(bit) ?? "";
                    list.Add(new LookPlace
                    {
                        Id = fact.Id,
                        Name = string.IsNullOrEmpty(name) ? fact.Id : name,
                        Uv = AirshipMapMath.SearchToUv(fact.SearchX, fact.SearchY),
                    });
                }
            }
            return list;
        }

        /// <summary>The developer overlays (FPS, state, telemetry) would sit over the pictures: off for this run.</summary>
        private static void HideOverlays()
        {
            foreach (var c in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FpsHud>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FrameTelemetryView>(FindObjectsSortMode.None)) c.enabled = false;
        }

        /// <summary>The stage's texture is the screen's size with MSAA, every place's label anchor is on screen and inside
        /// the board's frame, and no two labels' anchors sit on top of each other.</summary>
        private bool CheckStage(LookStage stage, LookDesign design)
        {
            var rt = stage.Target;
            Say(string.Format(CultureInfo.InvariantCulture, "look {0}: texture {1} msaa {2} format {3}", design.Id,
                rt != null ? rt.width + "x" + rt.height : "none", rt != null ? rt.antiAliasing : 0, rt != null ? rt.graphicsFormat.ToString() : "-"));
            if (rt == null || rt.width != Screen.width || rt.height != Screen.height) { Finish(false, "the stage texture is not the screen's size"); return false; }
            var cam = stage.Cam!;
            for (int i = 0; i < stage.Places.Length; i++)
            {
                var p = cam.WorldToScreenPoint(stage.Places[i].Anchor);
                Say(string.Format(CultureInfo.InvariantCulture, "look {0}: place {1} ({2}) at ({3:F0},{4:F0}) ground y {5:F2} land {6}",
                    design.Id, stage.Places[i].Id, stage.Places[i].Name, p.x, Screen.height - p.y, stage.Places[i].Ground.y,
                    stage.Field!.IsLand(stage.Places[i].Uv)));
                if (p.z <= 0f || p.x < 0f || p.y < 0f || p.x > Screen.width || p.y > Screen.height)
                {
                    Finish(false, "look " + design.Id + ": place " + stage.Places[i].Id + " is off screen");
                    return false;
                }
            }
            return true;
        }

        private IEnumerator Clip(LookStage stage, string dir, int seconds)
        {
            var clip = new Overdrive.FrameClip(dir, seconds * 60 + 60);
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            // the stage's motion runs on a clock this clip steps 1/60 s per captured frame: every clip is 60 fps of the
            // real timings whatever the capture costs on the box (round 1: 1440p ran at ~29 fps and kept 155 of 300)
            float clock = Time.unscaledTime;
            stage.Clock = () => clock;
            for (int i = 0; i < stage.Places.Length; i++) stage.SetState(i, 0, snap: true);
            stage.Overview(snap: true);
            var end = new WaitForEndOfFrame();
            var gaps = new List<double>(seconds * 60 + 60);
            int frames = seconds * 60, step = 0;
            // a beat idle, hover the place, select it (the camera eases in), hold, then back out to the board
            double[] at = { 0.5, 1.5, 3.4 };
            for (int f = 0; f < frames; f++)
            {
                double t = f / 60.0;
                clock = (float)(clock + (f == 0 ? 0.0 : 1.0 / 60.0));
                if (step < at.Length && t >= at[step])
                {
                    switch (step)
                    {
                        case 0: stage.SetState(HoverPlace, 1); break;
                        case 1: stage.SetState(HoverPlace, 3); stage.Focus(HoverPlace, snap: false); break;
                        default: stage.SetState(HoverPlace, 0); stage.Overview(snap: false); break;
                    }
                    step++;
                }
                yield return end;
                clip.Frame((uint)Time.frameCount);
                gaps.Add(Time.unscaledDeltaTime * 1000.0);
                // the writer is behind: let it catch up with the stage's clock held (no frame is ever skipped)
                double waitEnd = Now + 5.0;
                while (clip.Pending > 8 && Now < waitEnd) yield return null;
            }
            double drainEnd = Now + 25.0;
            while (clip.Pending > 0 && Now < drainEnd) yield return null;
            clip.Close();
            stage.Clock = null;
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            Say(string.Format(CultureInfo.InvariantCulture, "clip {0}: frames={1} skipped={2} refused={3} gap mean={4:F2}ms p99={5:F2}ms",
                dir, clip.Frames, clip.Skipped, clip.Refused, Mean(gaps), Pct(gaps, 0.99)));
            if (clip.Frames < frames || clip.Skipped > 0)
                Finish(false, "the clip kept " + clip.Frames + " frames of " + frames + " (" + clip.Skipped + " skipped)");
        }

        /// <summary>One cost phase: the stage hidden (<paramref name="design"/> null) or showing that look, with the
        /// selection stepping place to place each second.</summary>
        private IEnumerator Cost(LookStage stage, LookDesign? design, int seconds, List<string> lines, bool moving = false)
        {
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var main = new List<double>(8192);
            var render = new List<double>(8192);
            var gpu = new List<double>(8192);
            var gap = new List<double>(8192);
            yield return Pause(1.0);
            double start = Now, next = Now + 1.0, nextMove = Now;
            int sel = 0, drawn0 = stage.DrawnFrames;
            bool atPlace = false;
            while (Now - start < seconds)
            {
                if (design != null && Now >= next && stage.Places.Length > 0)
                {
                    next = Now + 1.0;
                    stage.SetState(sel % stage.Places.Length, 0);
                    sel++;
                    stage.SetState(sel % stage.Places.Length, 3);
                }
                if (moving && design != null && Now >= nextMove && stage.Places.Length > 0)
                {
                    nextMove = Now + LookDesign.CameraMove;
                    if (atPlace) stage.Overview(snap: false);
                    else stage.Focus(sel % stage.Places.Length, snap: false);
                    atPlace = !atPlace;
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
            for (int i = 0; i < stage.Places.Length; i++) stage.SetState(i, 0, snap: true);
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms p99={6:F3}ms | "
                + "render mean={7:F3}ms p99={8:F3}ms | gpu mean={9:F3}ms p95={10:F3}ms p99={11:F3}ms | "
                + "frame_gap mean={12:F3}ms p99={13:F3}ms | stage_draws={14}",
                design == null ? "hidden" : moving ? design.Id + "-moving" : design.Id, gap.Count, Screen.width, Screen.height,
                Mean(main), Pct(main, 0.95), Pct(main, 0.99), Mean(render), Pct(render, 0.99),
                Mean(gpu), Pct(gpu, 0.95), Pct(gpu, 0.99), Mean(gap), Pct(gap, 0.99),
                design != null ? stage.DrawnFrames - drawn0 : 0));
            Say(lines[lines.Count - 1]);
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
            if (pass) Debug.Log("ffx selftest airship-looks PASS: " + detail);
            else Debug.LogError("ffx selftest airship-looks FAIL: " + detail);
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
