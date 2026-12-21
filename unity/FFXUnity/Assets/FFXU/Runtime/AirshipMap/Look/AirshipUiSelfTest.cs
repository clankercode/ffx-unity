// FFXU (lane B463b round 2, airship-map-design): the round-2 pictures (--selftest-airship-ui). Boots a field save,
// jumps to the NavMap room (382) and shoots the game's own screen, then holds the game's overlay and HELP line hidden
// through the core's seams (MapLayers.SetUiOverlayHidden, MessageView.HideMessageWindow) and shoots the bare 3D map.
// Then each take of our screen (AirshipUiScreen) is driven through the same moments on a stepped clock, so every take
// is shot at the same scene, size and instant and only the design differs: idle, a place hovered with the pointer,
// that place chosen, and a 60 fps clip of keys, pointer, click, back and wheel. --airship-ui-cost=N instead measures
// the open screen's frame work against the bare map (main thread minus waits, render thread, GPU; mean, p95, p99).
// Pictures go to --airship-ui-shots=DIR in the run's own folder; nothing read from the game is kept anywhere else.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using Overdrive = FFXU.Runtime.UI.Battle.Overdrive;

namespace FFXU.Runtime.AirshipMapLooks
{
    [DefaultExecutionOrder(1131)]
    internal sealed class AirshipUiSelfTest : MonoBehaviour
    {
        /// <summary>How far (panel units) a hovered place may sit from the resting pointer after a second: a mark's own
        /// size. The view is held on a hover, so only the coast of a move already under way is allowed.</summary>
        private const float HoverDrift = 24f;

        /// <summary>The place every take hovers and chooses in its pictures: Mi'ihen Ruins (index into the places).</summary>
        internal const int ShowPlace = 2;

        private bool _finished, _held;
        private string? _exception;
        private AirshipUiScreen? _screen;
        private float _clock;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-ui"))
                new GameObject("Airship UI self-test").AddComponent<AirshipUiSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            // the steps run under SelfTestSteps: a throw is a FAIL line at once, and the run ends within its time
            int cost = GameSettings.Int("airship-ui-cost", 0);
            int seconds = GameSettings.Int("selftest-timeout", cost > 0 ? 200 + 6 * cost * Math.Max(1, Takes(GameSettings.Arg("airship-ui-takes")).Count) : 200);
            SelfTestSteps.Start(this, Run(), seconds, detail => Finish(false, detail));
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            Hold(false);
            if (_screen != null) Destroy(_screen.gameObject);
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipUi") || stack.Contains("AirshipMapLooks")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        /// <summary>The game's NavMap overlay and its HELP line (window 1) held hidden through the seams, or let go.</summary>
        private void Hold(bool on)
        {
            if (_held == on) return;
            _held = on;
            MapLayers.SetUiOverlayHidden(this, on);
            MessageView.HideMessageWindow(this, AirshipMapBoardHost.HelpWindow, on);
        }

        /// <summary>The takes this run shows: --airship-ui-takes=glass,readout (all by default).</summary>
        internal static List<AirshipUiTake> Takes(string? arg)
        {
            var all = (AirshipUiTake[])Enum.GetValues(typeof(AirshipUiTake));
            var list = new List<AirshipUiTake>(all.Length);
            if (string.IsNullOrWhiteSpace(arg)) { list.AddRange(all); return list; }
            foreach (var part in arg!.Split(','))
                foreach (var t in all)
                    if (string.Equals(part.Trim(), Name(t), StringComparison.OrdinalIgnoreCase) && !list.Contains(t)) list.Add(t);
            return list;
        }

        internal static string Name(AirshipUiTake take) => take.ToString().ToLowerInvariant();

        private static void Say(string what) => Debug.Log("ffx selftest airship-ui: " + what);

        private static double Now => Time.realtimeSinceStartupAsDouble;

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

            HideOverlays();
            string size = Screen.width + "x" + Screen.height;
            int costSeconds = GameSettings.Int("airship-ui-cost", 0);
            var takes = Takes(GameSettings.Arg("airship-ui-takes"));
            if (takes.Count == 0) { Finish(false, "no takes named in --airship-ui-takes"); yield break; }

            if (costSeconds > 0)
            {
                Hold(true);
                var lines = new List<string>();
                yield return Cost(null, costSeconds, lines, false);
                foreach (var take in takes)
                {
                    yield return Cost(take, costSeconds, lines, false);
                    yield return Cost(take, costSeconds, lines, true);
                }
                Hold(false);
                Finish(true, "cost at " + size + ":\n" + string.Join("\n", lines));
                yield break;
            }

            string? shots = GameSettings.Arg("airship-ui-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            LogCamera("game");
            yield return Shot(shots, "game-" + size + ".png");

            Hold(true);
            yield return null;
            yield return null;
            yield return Shot(shots, "bare-" + size + ".png");

            int clipSeconds = GameSettings.Int("airship-ui-clip", 6);
            foreach (var take in takes)
            {
                string name = Name(take);
                if (!Open(take)) yield break;
                var s = _screen!;
                yield return Steps(45);
                // the view eases in on the opening row: the stills and the pointer's aim wait for it to land
                yield return HopLanded();
                yield return ScreenSettled(s);
                Say($"{name}: map marks={s.MapMarkCount} (places={s.Places.Length}) visible labels={s.VisibleLabelCount}");
                if (s.MapMarkCount <= s.Places.Length) { Finish(false, $"{name}: expected marks for story places too ({s.MapMarkCount} <= {s.Places.Length})"); yield break; }
                if (s.VisibleLabelCount <= s.Places.Length) { Finish(false, $"{name}: expected more than {s.Places.Length} visible labels, got {s.VisibleLabelCount}"); yield break; }
                if (!Check(s, name)) yield break;
                yield return Shot(shots, name + "-idle-" + size + ".png");

                // B586: hovering an unselected story place mark on the map highlights its row and brings up its name tag
                int storyMark = -1;
                for (int k = s.Places.Length; k < s.MapMarkCount; k++)
                {
                    if (!s.MarkClear(k)) continue;
                    if (!s.MarkLabelVisible(k)) { storyMark = k; break; }
                    if (storyMark < 0) storyMark = k;
                }
                if (storyMark < 0) { Finish(false, $"{name}: no clear story destination mark on screen to hover"); yield break; }
                Vector2 storyAt = s.MarkAt(storyMark);
                s.PointerMove(storyAt + new Vector2(-36f, 24f));
                yield return Steps(2);
                s.PointerMove(storyAt);
                yield return Steps(40);
                if (s.HoveredMarkIndex != storyMark) { Finish(false, $"{name}: hovering story mark {storyMark} left HoveredMarkIndex={s.HoveredMarkIndex}"); yield break; }
                if (!s.MarkLabelVisible(storyMark)) { Finish(false, $"{name}: hovering story mark {storyMark} did not show its name tag"); yield break; }
                if (!Check(s, name + " hover-story")) yield break;
                yield return Shot(shots, name + "-hover-story-" + size + ".png");

                // B586: wheel over the list scrolls Top, updates highlight to row under pointer, holds on small mouse move, and sounds
                // Reset scroll to the top first (hovering a far story mark may have scrolled the list down).
                s.Wheel(-64);
                yield return ScreenSettled(s);
                Vector2 listSpot = s.RowCentre(3);
                s.PointerMove(listSpot + new Vector2(0f, -20f));
                yield return Steps(2);
                s.PointerMove(listSpot);
                yield return Steps(12);
                int topBefore = s.Cursor.Top;
                int rowBefore = s.Cursor.Index;
                int soundsBefore = s.CursorSoundsPlayed;
                s.Wheel(1); yield return Steps(8);
                s.Wheel(1); yield return Steps(8);
                s.Wheel(1); yield return Steps(8);
                if (s.Cursor.Top != topBefore + 3) { Finish(false, $"{name}: 3 wheel notches moved Top from {topBefore} to {s.Cursor.Top}"); yield break; }
                if (s.Cursor.Index != rowBefore + 3) { Finish(false, $"{name}: wheel over list left Index={s.Cursor.Index}, expected {rowBefore + 3}"); yield break; }
                s.PointerMove(listSpot + new Vector2(2f, 1f));
                yield return Steps(6);
                if (s.Cursor.Index != rowBefore + 3) { Finish(false, $"{name}: small mouse move after wheel reset Index to {s.Cursor.Index}, expected {rowBefore + 3}"); yield break; }
                if (s.CursorSoundsPlayed <= soundsBefore) { Finish(false, $"{name}: wheel row changes played no cursor sound ({s.CursorSoundsPlayed} vs {soundsBefore})"); yield break; }
                Say($"{name}: wheel scrolled Top {topBefore}->{s.Cursor.Top}, highlight {rowBefore}->{s.Cursor.Index}, sounds={s.CursorSoundsPlayed - soundsBefore}, clipReady={AirshipUiCursorSound.ClipReady}");
                yield return Shot(shots, name + "-wheel-" + size + ".png");
                s.Wheel(-3); yield return Steps(12);

                Vector2 at = s.MarkAt(ShowPlace) + new Vector2(3f, 2f);
                s.PointerMove(at + new Vector2(-40f, 30f));
                yield return Steps(2);
                s.PointerMove(at);
                yield return Steps(60);
                int row = s.Places[ShowPlace].Row;
                if (s.Cursor.Index != row) { Finish(false, $"{name}: the pointer on {s.Places[ShowPlace].Name} left the cursor on row {s.Cursor.Index}, not {row}"); yield break; }
                // a hover holds the view: the place stays under a resting pointer (the view does not glide it away)
                float drift = (s.MarkAt(ShowPlace) - at).magnitude;
                Say($"{name}: hover held the place {drift:0.0} units from the pointer");
                if (drift > HoverDrift) { Finish(false, $"{name}: the hovered place slid {drift:0} units from the resting pointer"); yield break; }
                yield return Shot(shots, name + "-hover-" + size + ".png");

                // click where the place stands now, as a player's pointer would
                at = s.MarkAt(ShowPlace) + new Vector2(3f, 2f);
                s.PointerMove(at);
                yield return Steps(1);
                s.Click(at);
                yield return Steps(60);
                if (s.Cursor.Chosen != row) { Finish(false, $"{name}: the click chose row {s.Cursor.Chosen}, not {row}"); yield break; }
                // the pick flies the view in: the still and the label check wait for the view and the labels to rest
                yield return HopLanded();
                yield return ScreenSettled(s);
                if (!Check(s, name + " selected")) yield break;
                yield return Shot(shots, name + "-selected-" + size + ".png");
                Close();

                // every row's name in the readout, on a screen of its own so the shots above keep their list
                if (!Open(take)) yield break;
                bool fits = true;
                yield return NamesFit(_screen!, name, r => fits = r);
                Close();
                if (!fits) yield break;

                if (clipSeconds > 0 && shots != null)
                {
                    if (!Open(take)) yield break;
                    bool ok = true;
                    yield return Clip(_screen!, Path.Combine(shots, name + "-clip-" + size), clipSeconds, r => ok = r);
                    Close();
                    if (!ok) yield break;
                }
            }

            Hold(false);
            UiArt.Release();
            Finish(true, takes.Count + " takes drawn at " + size);
        }

        private bool Open(AirshipUiTake take)
        {
            Close();
            _screen = AirshipUiScreen.Create(take);
            _screen.ReadDevices = false;
            _screen.ShowPointer = true;
            _clock = Time.unscaledTime;
            _screen.Clock = () => _clock;
            if (_screen.Rows.Length == 0) { Finish(false, Name(take) + ": no rows"); return false; }
            return true;
        }

        private void Close()
        {
            if (_screen == null) return;
            Destroy(_screen.gameObject);
            _screen = null;
        }

        /// <summary>Steps until the view's hop holds still (at most 3 s of the screen's clock).</summary>
        private IEnumerator HopLanded()
        {
            for (int i = 0; i < 180; i++)
            {
                var hop = AirshipUiCameraHop.Instance;
                if (hop == null || hop.Settled) yield break;
                yield return Steps(1);
            }
        }

        /// <summary>Steps until the screen's own motion (label swaps, tweens, the ship's tag) is at rest (at most 2 s of
        /// the screen's clock).</summary>
        private IEnumerator ScreenSettled(AirshipUiScreen s)
        {
            for (int i = 0; i < 120; i++)
            {
                if (s.Settled) yield break;
                yield return Steps(1);
            }
        }

        /// <summary><paramref name="n"/> frames with the screen's clock stepped 1/60 s each.</summary>
        private IEnumerator Steps(int n)
        {
            for (int i = 0; i < n; i++)
            {
                _clock += 1f / 60f;
                yield return null;
            }
        }

        /// <summary>The take's geometry in the log, and every shown label on the screen, clear of the take's panels and
        /// of the other labels (a place under a panel or off screen is faded out and not checked).</summary>
        private bool Check(AirshipUiScreen s, string name)
        {
            for (int k = 0; k < s.Places.Length; k++)
            {
                Rect plate = s.PlateRect(k);
                Vector2 at = s.MarkAt(k);
                Say(string.Format(CultureInfo.InvariantCulture,
                    "{0}: place {1} at ({2:F0},{3:F0}) {4} pose {5} plate ({6:F0},{7:F0} {8:F0}x{9:F0})",
                    name, s.Places[k].Name, at.x, at.y, s.MarkClear(k) ? "shown" : "hidden", s.LabelPoseOf(k),
                    plate.x, plate.y, plate.width, plate.height));
            }
            for (int c = 0; c < s.CoverCount; c++)
            {
                Rect r = s.CoverRect(c);
                Say(string.Format(CultureInfo.InvariantCulture, "{0}: panel {1} covers ({2:F0},{3:F0} {4:F0}x{5:F0})",
                    name, c, r.x, r.y, r.width, r.height));
            }
            if (!s.LabelsClear(out string why))
            {
                Finish(false, name + ": " + why);
                return false;
            }
            return true;
        }

        /// <summary>Every row's name fits the readout's width (scaled down where it is long): the cursor visits each
        /// row and the drawn width is checked against the room the take gives the name.</summary>
        private IEnumerator NamesFit(AirshipUiScreen s, string name, Action<bool> done)
        {
            float widest = 0f, smallest = 1f;
            string widestName = "";
            for (int i = 0; i < s.Rows.Length; i++)
            {
                s.Cursor.Hover(i);
                yield return Steps(2);
                float w = s.ReadNameWidth;
                if (w > widest) { widest = w; widestName = s.Rows[i].Name; }
                smallest = Mathf.Min(smallest, s.ReadNameScale);
                if (w > s.ReadNameRoom + 1f)
                {
                    Finish(false, string.Format(CultureInfo.InvariantCulture, "{0}: the readout name '{1}' is {2:F0} px in {3:F0} px",
                        name, s.Rows[i].Name, w, s.ReadNameRoom));
                    done(false);
                    yield break;
                }
            }
            Say(string.Format(CultureInfo.InvariantCulture, "{0}: readout names fit {1:F0} px; widest '{2}' {3:F0} px, smallest scale {4:F2}",
                name, s.ReadNameRoom, widestName, widest, smallest));
            done(true);
        }

        /// <summary>A 60 fps clip of the one script every take plays: keys down four rows, the pointer glides to the
        /// place and hovers it, a click chooses it, back un-chooses, the wheel goes three rows down. The screen's clock
        /// steps 1/60 s per captured frame, so the clip shows the real timings whatever the capture costs.</summary>
        private IEnumerator Clip(AirshipUiScreen s, string dir, int seconds, Action<bool> done)
        {
            var clip = new Overdrive.FrameClip(dir, seconds * 60 + 60);
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var end = new WaitForEndOfFrame();
            var gaps = new List<double>(seconds * 60 + 60);
            int frames = seconds * 60;
            var aim = new Vector2(3f, 2f);
            Vector2 from = s.MarkAt(ShowPlace) + aim + new Vector2(260f, -150f);
            Vector2 listAim = s.RowCentre(3);
            Vector2 listFrom = default;
            int hoverStory = -1;
            for (int f = 0; f < frames; f++)
            {
                if (f > 0) _clock += 1f / 60f;
                switch (f)
                {
                    case 30: case 45: case 60: case 75: s.Step(1); break;
                    // where the place stands now: the view may still be gliding after the key steps
                    case 180: s.Click(s.MarkAt(ShowPlace) + aim); break;
                    case 252:
                        s.BackKey();
                        listFrom = s.MarkAt(ShowPlace) + aim;
                        listAim = s.RowCentre(s.Cursor.Top + 3);
                        break;
                    case 276: s.Wheel(1); break;
                    case 288: s.Wheel(1); break;
                    case 300: s.Wheel(1); break;
                    case 315:
                        for (int k = s.Places.Length; k < s.MapMarkCount; k++)
                            if (s.MarkClear(k)) { hoverStory = k; break; }
                        break;
                }
                // the pointer comes in from open sea and slows onto the place (1.6 s .. 2.6 s)
                if (f >= 96 && f <= 156)
                {
                    float t = (f - 96) / 60f;
                    float e = 1f - (1f - t) * (1f - t) * (1f - t);
                    s.PointerMove(Vector2.Lerp(from, s.MarkAt(ShowPlace) + aim, e));
                }
                // B586: glide pointer onto the list before wheeling so the clip shows list scroll + hover follow
                if (f >= 256 && f <= 272)
                {
                    float t = (f - 256) / 16f;
                    float e = 1f - (1f - t) * (1f - t) * (1f - t);
                    s.PointerMove(Vector2.Lerp(listFrom, listAim, e));
                }
                // B586: glide pointer onto a story destination mark so the clip shows its name tag popping up on hover
                if (hoverStory >= 0 && f >= 316 && f <= 346)
                {
                    float t = (f - 316) / 30f;
                    float e = 1f - (1f - t) * (1f - t) * (1f - t);
                    s.PointerMove(Vector2.Lerp(listAim, s.MarkAt(hoverStory), e));
                }
                yield return end;
                clip.Frame((uint)Time.frameCount);
                gaps.Add(Time.unscaledDeltaTime * 1000.0);
                double waitEnd = Now + 5.0;
                while (clip.Pending > 8 && Now < waitEnd) yield return null;
            }
            double drainEnd = Now + 25.0;
            while (clip.Pending > 0 && Now < drainEnd) yield return null;
            clip.Close();
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            Say(string.Format(CultureInfo.InvariantCulture, "clip {0}: frames={1} skipped={2} refused={3} gap mean={4:F2}ms p99={5:F2}ms",
                dir, clip.Frames, clip.Skipped, clip.Refused, Mean(gaps), Pct(gaps, 0.99)));
            bool ok = clip.Frames >= frames && clip.Skipped == 0;
            if (!ok) Finish(false, "the clip kept " + clip.Frames + " frames of " + frames + " (" + clip.Skipped + " skipped)");
            done(ok);
        }

        /// <summary>One cost phase: the bare map (<paramref name="take"/> null) or that take open, settled or with the
        /// cursor stepping a row every half second.</summary>
        private IEnumerator Cost(AirshipUiTake? take, int seconds, List<string> lines, bool moving)
        {
            Close();
            if (take is { } t)
            {
                _screen = AirshipUiScreen.Create(t);
                _screen.ReadDevices = false;
            }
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
            yield return Pause(1.0);
            int poses0 = _screen != null ? _screen.Poses : 0, dir = 1;
            double start = Now, next = Now + 0.5;
            while (Now - start < seconds)
            {
                if (moving && _screen != null && Now >= next)
                {
                    next = Now + 0.5;
                    if (!_screen.Cursor.Step(dir)) { dir = -dir; _screen.Cursor.Step(dir); }
                }
                yield return null;
                if (recMain.Valid && recMain.LastValue > 0)
                {
                    double waits = (recWaitPresent.Valid ? Math.Max(0L, recWaitPresent.LastValue) : 0L) * 1e-6
                        + (recWaitFps.Valid ? Math.Max(0L, recWaitFps.LastValue) : 0L) * 1e-6;
                    main.Add(Math.Max(0.0, recMain.LastValue * 1e-6 - waits));
                }
                if (recRender.Valid && recRender.LastValue > 0) render.Add(recRender.LastValue * 1e-6);
                if (recGpu.Valid && recGpu.LastValue > 0) gpu.Add(recGpu.LastValue * 1e-6);
            }
            int poses = _screen != null ? _screen.Poses - poses0 : 0;
            Close();
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms p99={6:F3}ms | "
                + "render mean={7:F3}ms p99={8:F3}ms | gpu mean={9:F3}ms p95={10:F3}ms p99={11:F3}ms | poses={12}",
                take == null ? "bare" : Name(take.Value) + (moving ? "-moving" : "-settled"), main.Count, Screen.width, Screen.height,
                Mean(main), Pct(main, 0.95), Pct(main, 0.99), Mean(render), Pct(render, 0.99),
                Mean(gpu), Pct(gpu, 0.95), Pct(gpu, 0.99), poses));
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

        private static void LogCamera(string when)
        {
            var cam = StateView3D.ClassicCamera;
            if (cam == null) { Say(when + ": no game camera"); return; }
            var t = cam.transform;
            Say(string.Format(CultureInfo.InvariantCulture,
                "{0}: camera pos=({1:F2},{2:F2},{3:F2}) euler=({4:F2},{5:F2},{6:F2}) fov={7:F2} rect={8} pixels={9}x{10}",
                when, t.position.x, t.position.y, t.position.z, t.eulerAngles.x, t.eulerAngles.y, t.eulerAngles.z,
                cam.fieldOfView, cam.rect, cam.pixelWidth, cam.pixelHeight));
        }

        /// <summary>The developer overlays (FPS, state, telemetry) would sit over the pictures: off for this run.</summary>
        internal static void HideOverlays()
        {
            foreach (var c in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FpsHud>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FrameTelemetryView>(FindObjectsSortMode.None)) c.enabled = false;
        }

        private IEnumerator Shot(string? dir, string name) => ShotTo(dir, name);

        /// <summary>A PNG of the next drawn frame into <paramref name="dir"/> (nothing when null).</summary>
        internal static IEnumerator ShotTo(string? dir, string name)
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
            UnityEngine.Object.Destroy(rgb);
            UnityEngine.Object.Destroy(rgba);
            Say($"picture {file} ({w}x{h})");
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            Hold(false);
            if (pass) Debug.Log("ffx selftest airship-ui PASS: " + detail);
            else Debug.LogError("ffx selftest airship-ui FAIL: " + detail);
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
