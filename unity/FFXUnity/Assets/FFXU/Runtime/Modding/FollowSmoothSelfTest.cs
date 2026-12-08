// FFXU (lane B146, follow-smooth): how far what follows a battler on the screen is from where its head is drawn.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B146's check, <c>--selftest-follow-smooth --devsave=N --battle=F,G,N</c>: in the battle, for each
    /// <c>--follow-plan=FPS@SPEED,...</c> step (default <c>90@1,90@2,144@1,144@2</c>) it measures every frame, for each
    /// battler with a head point and a drawn head bone: the screen point the followers use (the Lua follow windows'
    /// <c>ffxu.state.battlers[i].x/y</c>, read from the mods' state after they ran; with mods off, the same shared point,
    /// <see cref="BattlerPoints.Head"/>) against the head drawn this frame (the model's head bone where StateView3D posed
    /// it, plus the game's offset from it at its update), both through this frame's camera: mean and max pixel error, and
    /// how many frames the point stood still while the drawn head moved more than 0.5 px. The game's own point, unblended
    /// (the old followers), is measured beside it. The game's auto-battle keeps the monsters moving. <c>--follow-legacy</c>
    /// makes the followers use the old point (the before run). <c>--follow-clip=DIR</c> records a 60 fps clip of the
    /// first step (frames under DIR, a frames.csv beside them). <c>--follow-cost=S</c> then measures S seconds of the
    /// frame (main-thread work minus present waits, render thread, GPU: mean, p95, p99) at uncapped fps.
    /// <c>--follow-max-px=P</c> (default 2, on the p99 error) and <c>--follow-max-held=H</c> (default 0) are the pass limits.
    /// </summary>
    [DefaultExecutionOrder(210)] // after the mods (150) have placed their windows
    internal sealed class FollowSmoothSelfTest : MonoBehaviour
    {
        private sealed class Track
        {
            public int Frames, Held, HeldOld, Moves;
            public double Sum, Max, SumOld, MaxOld, MoveSum, MoveMax, MoveSumOld, MoveMaxOld;
            public Vector2 LastShown, LastDrawn, LastOld, LastBone;
            public bool Has;
            public readonly List<double> Errs = new List<double>(4096), MoveErrs = new List<double>(4096);
            public uint OffUpdate, PrevOffUpdate;
            public Vector3 Off, PrevOff;
        }

        private readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        private readonly List<string> _lines = new List<string>();
        private bool _measuring;
        private FrameClip? _clip;
        private string _report = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-follow-smooth") || GameHost.Instance == null) return;
            new GameObject("Follow smooth check").AddComponent<FollowSmoothSelfTest>();
        }

        private bool _started;
        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _report = Path.Combine(Paths.Data, "follow-smooth.txt");
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) { SkipMovie(); yield return null; }
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            var parts = (GameSettings.Arg("battle") ?? "34,0,4").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, "--battle=F,G,N"); yield break; }
            if (!host.Game!.RequestBattle(f, g, n)) { Finish(false, "the battle was refused: " + host.Game.LastError); yield break; }
            while (!Late() && !(host.View.Current is { } s && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && StateView3D.Instance.ModelsPending == 0)) yield return null;
            if (Late()) { Finish(false, "the battle never started"); yield break; }
            // the opening camera sweep, then the auto-battle on
            for (double t = Time.realtimeSinceStartupAsDouble + 3; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
            string plan = GameSettings.Arg("follow-plan") ?? "90@1,90@2,144@1,144@2";
            float seconds = GameSettings.Int("follow-seconds", 8);
            string? clipDir = GameSettings.Arg("follow-clip");
            double maxPx = GameSettings.Int("follow-max-px", 2), maxHeld = GameSettings.Int("follow-max-held", 0);
            bool pass = true;
            var why = new StringBuilder();
            _lines.Add($"follow-smooth: battle {f},{g},{n}, followers {(BattlerPoints.Legacy ? "legacy (game point)" : "drawn point")}, "
                + $"mods {(ModRuntime.Instance is { On: true } ? "on" : "off")}, {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}");
            bool first = true;
            foreach (var step in plan.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = step.Split('@');
                if (p.Length != 2 || !int.TryParse(p[0], out int fps) || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float speed))
                { Finish(false, $"--follow-plan: '{step}' is not FPS@SPEED"); yield break; }
                host.Game.SetSpeed(speed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps;
                for (double t = Time.realtimeSinceStartupAsDouble + 1; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                if (first && clipDir != null)
                {
                    // the clip at 60 fps (the owner's clips), its own window before the measured one
                    Application.targetFrameRate = 60;
                    _clip = new FrameClip(Path.GetFullPath(Path.Combine(Paths.Data, clipDir)), 60 * 6);
                    for (double t = Time.realtimeSinceStartupAsDouble + 6; Time.realtimeSinceStartupAsDouble < t && _clip.Frames < 360;)
                    { Fight(host); yield return null; }
                    _clip.Close();
                    double wait = Time.realtimeSinceStartupAsDouble + 10;
                    while (_clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                    _lines.Add($"clip: {_clip.Frames} frames ({_clip.Skipped} skipped) at 60 fps, speed x{speed}, in {clipDir}");
                    _clip = null;
                    Application.targetFrameRate = fps;
                    for (double t = Time.realtimeSinceStartupAsDouble + .5; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                }
                first = false;
                _tracks.Clear();
                int frames = 0, moving = 0;
                long updates0 = host.View.Current is { } c0 ? c0.Update : 0;
                _measuring = true;
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end) { Fight(host); frames++; yield return null; }
                _measuring = false;
                long updates = (host.View.Current is { } c1 ? c1.Update : 0) - updates0;
                int tracked = 0, heldNew = 0, heldOld = 0, samples = 0, moves = 0;
                double sum = 0, max = 0, sumOld = 0, maxOld = 0, mSum = 0, mMax = 0, mSumOld = 0, mMaxOld = 0;
                var errs = new List<double>(8192); var moveErrs = new List<double>(8192);
                foreach (var tr in _tracks.Values)
                {
                    if (tr.Frames == 0) continue;
                    tracked++; samples += tr.Frames; moving += tr.Frames;
                    sum += tr.Sum; max = Math.Max(max, tr.Max); heldNew += tr.Held;
                    sumOld += tr.SumOld; maxOld = Math.Max(maxOld, tr.MaxOld); heldOld += tr.HeldOld;
                    errs.AddRange(tr.Errs); moveErrs.AddRange(tr.MoveErrs);
                    moves += tr.Moves; mSum += tr.MoveSum; mMax = Math.Max(mMax, tr.MoveMax);
                    mSumOld += tr.MoveSumOld; mMaxOld = Math.Max(mMaxOld, tr.MoveMaxOld);
                }
                double mean = samples > 0 ? sum / samples : -1, meanOld = samples > 0 ? sumOld / samples : -1;
                string line = $"{fps} fps x{speed.ToString(CultureInfo.InvariantCulture)}: frames {frames}, game updates {updates}, battlers {tracked}, samples {samples}; "
                    + $"followers mean {F(mean)} px p99 {F(P99(errs))} px max {F(max)} px held {heldNew}; game point mean {F(meanOld)} px max {F(maxOld)} px held {heldOld}; "
                    + $"per-frame motion vs the drawn bone ({moves} moves): followers mean {F(moves > 0 ? mSum / moves : -1)} px p99 {F(P99(moveErrs))} px max {F(mMax)} px, "
                    + $"game point mean {F(moves > 0 ? mSumOld / moves : -1)} px max {F(mMaxOld)} px";
                _lines.Add(line);
                Debug.Log("ffx selftest follow-smooth: " + line);
                if (samples == 0) { pass = false; why.Append($"{step}: nothing measured; "); }
                else if (!BattlerPoints.Legacy && (P99(errs) > maxPx || heldNew > maxHeld))
                { pass = false; why.Append($"{step}: p99 {F(P99(errs))} px (max {F(max)}), held {heldNew}; "); }
            }
            host.Game.SetSpeed(1);
            int costSeconds = GameSettings.Int("follow-cost", 0);
            if (costSeconds > 0) yield return Cost(host, costSeconds);
            Application.targetFrameRate = 60;
            try { File.WriteAllLines(_report, _lines); } catch (IOException) { }
            Finish(pass, (pass ? "followers on the drawn head" : why.ToString()) + $"; report {_report}");
        }

        private void LateUpdate()
        {
            if (_clip != null && GameHost.Instance?.View.Current is { } cs) _clip.Frame(cs.Update);
            if (!_measuring || GameHost.Instance is not { View: { Current: { } s } view } || Ui.Camera is not { } cam) return;
            if (view.Cut || Pause()) { foreach (var t in _tracks.Values) t.Has = false; return; }
            var bv = BattleData.Shared.View;
            var mods = ModRuntime.Instance is { On: true } m ? m.State.Battlers : null;
            float w = cam.pixelWidth, h = cam.pixelHeight;
            for (int i = 0; i < bv.BattlerCount; i++)
            {
                var info = bv.Battlers[i];
                if (!info.HasHead || BattleHudView.ActorOf(s, info.Index) is not { } a) continue;
                int e = BattlerPoints.HeadElement(a.Model);
                if (!StateView3D.DrawnBone(a.Slot, e, out var drawnBone)) continue;
                if (e >= a.Bones.Count || !BattlerPoints.Posed(a.Bones[e].Matrix)) continue;
                // the truth: the head point at its offset from the drawn bone (the offset as the game had it this update)
                var head = GameStateView.FieldPoint(new Vector3(info.HeadX, info.HeadY, info.HeadZ));
                view.FrameOf(a, out var fr);
                bool atBefore = fr.Previous != null && view.Previous is { } ps && view.Current is { } cur && bv.Update == ps.Update && bv.Update != cur.Update;
                var gameBone = atBefore && fr.Previous != null && e < fr.Previous.Bones.Count && BattlerPoints.Posed(fr.Previous.Bones[e].Matrix)
                    ? GameStateView.BonePoint(fr.Previous.World, fr.Previous.Bones[e].Matrix)
                    : GameStateView.BonePoint(a.World, a.Bones[e].Matrix);
                if (!_tracks.TryGetValue(info.Index, out var tr)) _tracks[info.Index] = tr = new Track();
                // the head's offset from its bone turns with the bone: between two updates it is drawn blended, so
                // the truth blends the offsets of the last two updates read at the model's alpha
                var off = head - gameBone;
                if (tr.OffUpdate != bv.Update) { tr.PrevOff = tr.Off; tr.PrevOffUpdate = tr.OffUpdate; tr.Off = off; tr.OffUpdate = bv.Update; }
                if (!atBefore && fr.Previous != null && view.Previous is { } pv && tr.PrevOffUpdate == pv.Update && tr.PrevOffUpdate != 0)
                    off = Vector3.Lerp(tr.PrevOff, off, fr.Alpha);
                var truth = drawnBone + off;
                var tv = cam.WorldToViewportPoint(truth);
                if (tv.z <= 0 || tv.x < 0 || tv.x > 1 || tv.y < 0 || tv.y > 1) continue;
                Vector2 drawn = new Vector2(tv.x * w, (1 - tv.y) * h);
                // what the followers show: the mods' battler point, else the shared point itself
                Vector2 shown;
                if (mods != null && Find(mods, info.Index) is { OnScreen: true } mb) shown = new Vector2(mb.X * w, mb.Y * h);
                else if (BattlerPoints.Head(s, info.Index, out var at) && cam.WorldToViewportPoint(at) is { z: > 0 } sv) shown = new Vector2(sv.x * w, (1 - sv.y) * h);
                else continue;
                var bv2 = cam.WorldToViewportPoint(drawnBone);
                Vector2 bone = new Vector2(bv2.x * w, (1 - bv2.y) * h);
                var ov = cam.WorldToViewportPoint(head);
                Vector2 old = new Vector2(ov.x * w, (1 - ov.y) * h);
                double err = (shown - drawn).magnitude, errOld = (old - drawn).magnitude;
                tr.Errs.Add(err);
                tr.Frames++; tr.Sum += err; tr.Max = Math.Max(tr.Max, err); tr.SumOld += errOld; tr.MaxOld = Math.Max(tr.MaxOld, errOld);
                if (tr.Has)
                {
                    if ((drawn - tr.LastDrawn).magnitude > .5f)
                    {
                        if ((shown - tr.LastShown).magnitude < .05f) tr.Held++;
                        if ((old - tr.LastOld).magnitude < .05f) tr.HeldOld++;
                    }
                    // independent of the head point's offset: how the follower moved this frame against how the drawn
                    // head bone moved on the screen (the camera's own move shows in both)
                    var boneMove = bone - tr.LastBone;
                    double m1 = ((shown - tr.LastShown) - boneMove).magnitude, m0 = ((old - tr.LastOld) - boneMove).magnitude;
                    tr.MoveErrs.Add(m1);
                    tr.Moves++; tr.MoveSum += m1; tr.MoveMax = Math.Max(tr.MoveMax, m1);
                    tr.MoveSumOld += m0; tr.MoveMaxOld = Math.Max(tr.MoveMaxOld, m0);
                }
                tr.LastShown = shown; tr.LastDrawn = drawn; tr.LastOld = old; tr.LastBone = bone; tr.Has = true;
            }
        }

        private static ModBattler? Find(List<ModBattler> list, int index)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Index == index) return list[i];
            return null;
        }

        private static bool Pause() => Ui.Instance is { Pause: { Blocking: true } } || MovieView.Instance is { IsActive: true };

        private static void SkipMovie()
        {
            if (MovieView.Instance is { IsActive: true } movie) movie.Skip();
        }

        private double _lastInput;
        /// <summary>The game's auto-battle fights it, so the monsters keep moving (lane B76's way).</summary>
        private void Fight(GameHost host)
        {
            if (host.View.Current is not { } s || !s.World.Battle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < .55) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        // ---- the cost ------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(GameHost host, int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            var timings = new FrameTiming[1];
            try
            {
                for (double t = Time.realtimeSinceStartupAsDouble + 1.5; Time.realtimeSinceStartupAsDouble < t;) { Fight(host); yield return null; }
                var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                var gpuMs = new List<double>(8192); var modMs = new List<double>(8192);
                int labels = 0;
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    Fight(host);
                    yield return null;
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    double m = Ms(main);
                    if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                    double r = Ms(render);
                    if (r > 0) renderMs.Add(r);
                    double g = Ms(gpu);
                    if (g <= 0)
                    {
                        FrameTimingManager.CaptureFrameTimings();
                        if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                    }
                    if (g > 0) gpuMs.Add(g);
                    if (ModRuntime.Instance is { On: true } mods)
                    {
                        modMs.Add(mods.LastFrameTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                        int on = 0;
                        foreach (var b in mods.State.Battlers) if (b.OnScreen) on++;
                        labels = Math.Max(labels, on);
                    }
                }
                string line = $"cost ({seconds} s uncapped, frames {gap.Count}, battlers on screen {labels}, followers "
                    + $"{(BattlerPoints.Legacy ? "legacy" : "drawn")}): mainWork {Stat(work)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, "
                    + $"mods {Stat(modMs)}; gap {Stat(gap)}";
                _lines.Add(line);
                Debug.Log("ffx selftest follow-smooth: " + line);
            }
            finally
            {
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
            }
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            return $"mean {F3(sum / values.Count)} / p95 {F3(p95)} / p99 {F3(p99)} ms";
        }

        private static double P99(List<double> v)
        {
            if (v.Count == 0) return -1;
            v.Sort();
            return v[Math.Min(v.Count - 1, (int)(v.Count * .99))];
        }

        private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        private static string F3(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);

        private bool _finished;
        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (follow-smooth: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
