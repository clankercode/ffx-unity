// FFXU (lane B27, game-frames): what every drawn frame shows of the game's motion, at each game speed and frame cap.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// <c>--selftest-game-frames=DIR --devsave=N</c>: once the field has settled (and after <c>--frames-walk=</c>, the
    /// room animation check's walk, or with <c>--frames-battle=F,G,N</c> in a battle the game's auto-battle fights),
    /// measures every combination of <c>--frames-speeds=1,2,4</c> and <c>--frames-fps=60,120</c> for
    /// <c>--frames-seconds=4</c> each. Per drawn frame, <c>DIR/x{speed}-fps{cap}.csv</c> has the game update drawn and
    /// the blend's alpha, the effect capture drawn (its update and signatures of its positions, UVs and textures), the
    /// camera, the characters' roots and a bone, the map objects' parts, the shaders' game time and the texture
    /// animations' frames. With <c>--frames-clip=N</c> the first N frames of each are kept as JPEG pictures
    /// (<c>DIR/x{speed}-fps{cap}/NNNN.jpg</c>, half size with <c>--frames-clip-scale=2</c>), read back from the GPU
    /// without waiting and encoded on a worker thread, so the clip is real speed. <c>--frames-reload</c> loads the
    /// developer save again before each combination (the same moment of a scene each time). A summary per
    /// combination is logged: updates per drawn frame, and per kind of moving thing the share of drawn frames in which it
    /// stood still while it moved over the frames around.
    /// </summary>
    internal sealed class GameFramesTest : MonoBehaviour
    {
        private string _dir = "";
        private RoomAnimTest? _walker;
        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _pictures = new();
        private readonly AutoResetEvent _wake = new(false);
        private Thread? _encoder;
        private volatile bool _stop;
        private int _pending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-game-frames") is not { Length: > 0 } dir || GameHost.Instance == null) return;
            new GameObject("Game frames check").AddComponent<GameFramesTest>()._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
        }

        private bool _started;
        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private void OnDestroy()
        {
            _stop = true;
            _wake.Set();
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            Directory.CreateDirectory(_dir);
            _encoder = new Thread(Encode) { IsBackground = true, Name = "game-frames pictures" };
            _encoder.Start();
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            yield return Prepare(host, Late);
            if (_error != null) { Finish(false, _error); yield break; }
            if (GameSettings.Arg("frames-plan") is { Length: > 0 } plan)
            {
                yield return RunPlan(host, plan, Late);
                yield break;
            }
            var speeds = Numbers(GameSettings.Arg("frames-speeds") ?? "1,2,4");
            var caps = Numbers(GameSettings.Arg("frames-fps") ?? "60,120");
            float seconds = GameSettings.Int("frames-seconds", 4);
            bool reload = GameSettings.Flag("frames-reload");
            var summary = new StringBuilder();
            bool first = true;
            foreach (double speed in speeds)
                foreach (double cap in caps)
                {
                    if (reload && !first)
                    {
                        if (!host.Game!.RequestDevSave(GameSettings.Int("devsave", 7))) { Finish(false, "the developer save was refused: " + host.Game.LastError); yield break; }
                        for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 1;) yield return null;
                        while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
                        yield return Prepare(host, Late);
                        if (_error != null) { Finish(false, _error); yield break; }
                    }
                    first = false;
                    // a battle asked for: each measurement in a battle of its own (the last one may have ended)
                    if (_battle != null && host.View.Current is { } now && !now.World.Battle)
                    {
                        host.Game!.SetSpeed(1);
                        yield return Prepare(host, Late);
                        if (_error != null) { Finish(false, _error); yield break; }
                    }
                    host.Game!.SetSpeed(speed);
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = cap > 0 ? (int)cap : -1;
                    for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < .75;) { Fight(host); yield return null; }
                    yield return Measure(host, speed, (int)cap, seconds, summary);
                }
            host.Game?.SetSpeed(1);
            for (double t = Time.realtimeSinceStartupAsDouble; _pending > 0 && Time.realtimeSinceStartupAsDouble - t < 60;) yield return null;
            Finish(true, summary.ToString());
        }

        private string? _error;
        private (int Field, int Group, int Formation)? _battle;

        /// <summary>
        /// <c>--frames-plan=1@1@60,7b@1@60,7b@4@60</c>: one measurement per entry, each <c>save[b]@speed@fps</c>, in
        /// one run (the cost run takes the GPU alone once). A save other than the one loaded is loaded first; <c>b</c>
        /// measures in a fresh battle (<c>--frames-battle</c>, else 3,0,0).
        /// </summary>
        private IEnumerator RunPlan(GameHost host, string plan, Func<bool> late)
        {
            var summary = new StringBuilder();
            float seconds = GameSettings.Int("frames-seconds", 4);
            int loaded = GameSettings.Int("devsave", 0);
            foreach (var entry in plan.Split(','))
            {
                // a trailing "@old" measures with B27's fixes off (the before)
                string spec = entry.EndsWith("@old", StringComparison.Ordinal) ? entry.Substring(0, entry.Length - 4) : entry;
                bool old = spec.Length != entry.Length;
                EffectDrawView.NoCursor = EffectDrawView.NoBlend = GameStateView.FixedLimits = old;
                var p = spec.Split('@');
                bool battle = p[0].EndsWith("b", StringComparison.Ordinal);
                if (p.Length != 3 || !int.TryParse(p[0].TrimEnd('b'), out int save)
                    || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double speed)
                    || !int.TryParse(p[2], out int cap)) { Finish(false, $"--frames-plan: '{entry}' is not save[b]@speed@fps"); yield break; }
                host.Game!.SetSpeed(1);
                if (save != loaded || (!battle && host.View.Current is { } inBattle && inBattle.World.Battle))
                {
                    if (!host.Game.RequestDevSave(save)) { Finish(false, $"developer save {save} was refused: {host.Game.LastError}"); yield break; }
                    loaded = save;
                    for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 1;) yield return null;
                    while (!late() && !(Settled(host) && host.View.Current!.World.PlayerControl && !host.View.Current.World.Battle)) yield return null;
                    if (late()) { Finish(false, $"developer save {save} never settled"); yield break; }
                    for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 1;) yield return null;
                }
                if (battle && host.View.Current is { } s && !s.World.Battle)
                {
                    var b = (GameSettings.Arg("frames-battle") ?? "3,0,0").Split(',');
                    _battle = (int.Parse(b[0], CultureInfo.InvariantCulture), int.Parse(b[1], CultureInfo.InvariantCulture), int.Parse(b[2], CultureInfo.InvariantCulture));
                    if (!host.Game.RequestBattle(_battle.Value.Field, _battle.Value.Group, _battle.Value.Formation)) { Finish(false, "the battle was refused: " + host.Game.LastError); yield break; }
                    while (!late() && !(host.View.Current is { } w && w.World.Battle && StateView3D.Instance?.MapLevel == w.World.Level
                        && StateView3D.Instance.ModelsPending == 0)) yield return null;
                    if (late()) { Finish(false, "the battle never started"); yield break; }
                    for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 1.2;) { Fight(host); yield return null; }
                }
                else if (!battle) _battle = null;
                host.Game.SetSpeed(speed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = cap > 0 ? cap : -1;
                for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < .75;) { Fight(host); yield return null; }
                _label = $"save{save}{(battle ? "b" : "")}{(old ? "-old" : "")}-";
                yield return Measure(host, speed, cap, seconds, summary);
            }
            host.Game?.SetSpeed(1);
            for (double t = Time.realtimeSinceStartupAsDouble; _pending > 0 && Time.realtimeSinceStartupAsDouble - t < 60;) yield return null;
            Finish(true, summary.ToString());
        }
        private string _label = "";

        /// <summary>The walk to the room asked for, then the battle asked for, then the wait asked for.</summary>
        private IEnumerator Prepare(GameHost host, Func<bool> late)
        {
            foreach (var step in (GameSettings.Arg("frames-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var targets = new List<int>();
                foreach (var word in step.Split('/')) if (int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)) targets.Add(map);
                if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                _walker ??= RoomAnimTest.Walker(gameObject);
                yield return _walker.Walk(host, targets, late);
                if (_walker.Error != null) { _error = _walker.Error; yield break; }
            }
            // a battle that is ending first runs out, then control comes back to the field
            while (!late() && host.View.Current is { } ending && (ending.World.Battle || !ending.World.PlayerControl || ending.World.MapChange)
                && _battle != null) { Fight(host); yield return null; }
            if (GameSettings.Arg("frames-battle") is { } b && b.Split(',') is { Length: 3 } p
                && int.TryParse(p[0], out int f) && int.TryParse(p[1], out int g) && int.TryParse(p[2], out int n))
            {
                _battle = (f, g, n);
                // lane B300: --party=HEX (eight bytes, the battle party first) sets who fights, as the battle-ui test does
                if (GameSettings.Arg("party") is { Length: 16 } party)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                    Debug.Log(host.Game!.SetBattleParty(bytes) ? $"ffx game-frames: battle party {party}" : "ffx game-frames: --party not written");
                }
                if (!host.Game!.RequestBattle(f, g, n)) { _error = "the battle was refused: " + host.Game.LastError; yield break; }
                while (!late() && !(host.View.Current is { } s && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                    && StateView3D.Instance.ModelsPending == 0)) yield return null;
                if (late()) { _error = "the battle never started"; yield break; }
            }
            float wait = GameSettings.Int("frames-wait-ms", 0) / 1000f;
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < wait;) { Fight(host); yield return null; }
        }

        private double _lastInput;
        /// <summary>In a battle, the game's auto-battle fights it; outside one, a scene's lines are confirmed.</summary>
        private void Fight(GameHost host)
        {
            if (host.View.Current is not { } s) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < .55) return;
            _lastInput = now;
            if (s.World.Battle)
            {
                if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
                else if (!s.Boosters.Powerup && GameSettings.Flag("frames-supercharge")) host.Tap(0x3c); // F2
                else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
            }
            else if (!s.World.PlayerControl && GameSettings.Flag("frames-confirm")) host.TapUpdates(0x1c, 2);
            else if (_battle is { } b && s.World.PlayerControl && GameSettings.Flag("frames-battle-again")) host.Game?.RequestBattle(b.Field, b.Group, b.Formation);
        }

        // ---- one measurement ---------------------------------------------------------------------------------------------

        private sealed class Track
        {
            public readonly string Name;
            public readonly List<Vector3> Values = new();
            public Track(string name) => Name = name;
        }

        private IEnumerator Measure(GameHost host, double speed, int cap, float seconds, StringBuilder summary)
        {
            string name = _label + FormattableString.Invariant($"x{speed:0.##}-fps{cap}");
            int clip = Mathf.Clamp(GameSettings.Int("frames-clip", 0), 0, 1200);
            int scale = Mathf.Clamp(GameSettings.Int("frames-clip-scale", 2), 1, 8);
            // lane B36: --frames-clip-from=N keeps the pictures from drawn frame N on (save 30's rocks fall ~25 s in)
            int clipFrom = Mathf.Max(0, GameSettings.Int("frames-clip-from", 0));
            string clipDir = Path.Combine(_dir, name);
            if (clip > 0) Directory.CreateDirectory(clipDir);
            var csv = new StringBuilder("frame,time,dt,update,previous,decoded,alpha,ticks,capture_update,capture_draws,capture_vertices,capture_centroid_x,capture_centroid_y,capture_centroid_z,capture_uv_sum,capture_texture_hash,ffx_time,tex_frames,camera_x,camera_y,camera_z,actor_x,actor_y,actor_z,bone_x,bone_y,bone_z,objects_moved,objects_shift,cut,actors,blended,ab_off,ab_first,fx_blended,fx_ms,fx_path,host_updates,host_update_ms,game_time\n");
            var draw = EffectsRuntime.Instance?.Draw;
            var world = StateView3D.Instance;
            var anims = new List<TextureAnimations.Animation>();
            if (world?.LayerAnimations is { } l) anims.AddRange(l.Animations);
            if (world?.MapAnimations is { } m) anims.AddRange(m.Animations);
            var tracks = new[] { new Track("camera"), new Track("character"), new Track("bone"), new Track("effect geometry"), new Track("effect uv") };
            var objectsMoved = new List<int>();
            var objectParts = new List<Transform>();
            if (world != null) foreach (var part in world.MapParts) if (part.Meta.ObjId != null) objectParts.Add(part.Renderer.transform);
            var lastObjects = new Vector3[objectParts.Count];
            for (int i = 0; i < objectParts.Count; i++) lastObjects[i] = objectParts[i].position;
            var perFrame = new List<long>();
            var shownCaptures = new HashSet<uint>();
            var shownTex = new List<string>();
            long firstUpdate = host.View.Current?.Update ?? 0, lastUpdate = firstUpdate;
            uint firstCapture = draw?.Capture.Update ?? 0;
            host.Game?.Timing(); // opens the host's timing window for this measurement
            // each frame closes a window of the host's timing: an update's own cost, for a percentile
            var updateMs = new List<double>();
            // the effects' own CPU time a drawn frame (EffectsRuntime: capture, cursor, blend, upload), for the cost check; a
            // frame the effects skip (a level still loading) repeats the last time, which a battle measure never has
            var effectMs = new List<double>();
            // --frames-ab=N: B27's drawing fixes off and on in turn every N drawn frames of this one measurement, the effects'
            // CPU time kept apart for each (the frame after a switch left out), so both sides see the same battle and box
            int abEvery = GameSettings.Int("frames-ab", 0);
            bool abOff = false;
            int sinceSwitch = 1;
            var effectOffMs = new List<double>();
            double busyTotal = 0, updatesTotal = 0, waitTotal = 0, sleepTotal = 0;
            double gameTimeFrom = host.View.Current?.GameTime ?? 0;
            double ticksFrom = LastTicks(host);
            int frames = 0, kept = 0, cuts = 0, actorFrames = 0, blendedFrames = 0;
            long lastCapture = -1, skippedCaptures = 0, madeCaptures = 0, blendedDraws = 0;
            long cutUpdate = -1;
            double start = Time.realtimeSinceStartupAsDouble;
            RenderTexture? rt = null, small = null;
            // lane B36: --frames-movers records every drawn thing's place (GameFramesMovers); --frames-forward=MS holds
            // the up arrow for that long while the player has the control (save 30's short walk to the falling rocks)
            var movers = GameSettings.Flag("frames-movers") ? new GameFramesMovers() : null;
            var retargetSmooth = new Animation.RetargetSmoothness();
            var clipStep = new Animation.ClipStep();  // lane B172: a pack clip's step against the game's
            double forward = GameSettings.Int("frames-forward", 0) / 1000.0;
            bool held = false;
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                Fight(host);
                bool hold = forward > 0 && Time.realtimeSinceStartupAsDouble - start < forward && host.View.Current is { } walking && walking.World.PlayerControl;
                if (hold != held) { held = hold; host.Game?.ScanInput(0xc8, hold); }
                yield return new WaitForEndOfFrame();
                movers?.Frame(host.View, StateView3D.Instance, EffectsRuntime.Instance?.Draw);
                StateView3D.Instance?.SampleRetargetSmoothness(retargetSmooth, host.View, frames);
                StateView3D.Instance?.SampleClipStep(clipStep, host.View, frames);
                // lane B36: this frame's own window of the host's timing, for the cadence of a stretch of the CSV
                double frameUpdates = 0, frameUpdateMs = -1;
                if (host.Game?.Timing() is { } window && Field(window, "updates") is double n && n > 0)
                {
                    frameUpdates = n;
                    if (Field(window, "update_ms") is double cost) { updateMs.Add(cost); frameUpdateMs = cost; }
                    updatesTotal += n;
                    busyTotal += n * (Field(window, "main_busy_ms") ?? 0);
                    waitTotal += n * (Field(window, "main_wait_ms") ?? 0);
                    sleepTotal += n * (Field(window, "main_sleep_ms") ?? 0);
                }
                // the state this frame was drawn in, before the switch below (for the CSV: the A/B split offline)
                bool frameOff = abOff, frameFirst = sinceSwitch == 0;
                float frameFxMs = EffectsRuntime.Instance is { } fxNow && fxNow.EffectCpu.Count > 0 ? fxNow.EffectCpu.Last : 0;
                int frameFxBlended = EffectsRuntime.Instance?.Draw is { } fxDraw ? fxDraw.Blended : 0;
                int frameFxPath = EffectsRuntime.Instance?.Draw is { } fxPathDraw ? fxPathDraw.LastPath : -1;
                if (EffectsRuntime.Instance is { } fx && fx.EffectCpu.Count > 0 && sinceSwitch > 0) (abOff ? effectOffMs : effectMs).Add(fx.EffectCpu.Last);
                if (abEvery > 0 && ++sinceSwitch > abEvery)
                {
                    abOff = !abOff; sinceSwitch = 0;
                    EffectDrawView.NoCursor = EffectDrawView.NoBlend = GameStateView.FixedLimits = abOff;
                }
                var view = host.View;
                var s = view.Current;
                if (s == null) continue;
                long update = s.Update;
                perFrame.Add(update - lastUpdate);
                lastUpdate = update;
                var capture = draw?.Capture;
                // the captures (texture frames) the game made that were never drawn: a step of the drawn one past one
                if (capture != null && capture.Draws.Count > 0)
                {
                    long drawnUpdate = capture.Update;
                    if (lastCapture >= 0 && drawnUpdate > lastCapture + 1 && drawnUpdate - lastCapture <= UpdateCursor.LongGap)
                        skippedCaptures += drawnUpdate - lastCapture - 1;
                    if (lastCapture >= 0 && drawnUpdate > lastCapture && drawnUpdate - lastCapture <= UpdateCursor.LongGap) madeCaptures += drawnUpdate - lastCapture;
                    if (drawnUpdate != lastCapture) blendedDraws += draw!.Blended;
                    lastCapture = drawnUpdate;
                }
                Vector3 centroid = Vector3.zero;
                double uvSum = 0;
                int textureHash = 0;
                if (capture != null)
                {
                    // where the effect is drawn: the blended positions while blending, the capture's otherwise
                    var drawn = draw?.DrawnPositions ?? capture.Positions;
                    for (int i = 0; i < capture.VertexCount; i++) { centroid += drawn[i]; uvSum += capture.Uvs[i].x * 0.7 + capture.Uvs[i].y * 1.3; }
                    if (capture.VertexCount > 0) centroid /= capture.VertexCount;
                    foreach (var d in capture.Draws) textureHash = unchecked(textureHash * 31 + (d.Texture?.GetHashCode() ?? 0));
                    shownCaptures.Add(capture.Update);
                }
                var camera = StateView3D.ClassicCamera;
                Vector3 cam = camera != null ? camera.transform.position : Vector3.zero, actor = Vector3.zero, bone = Vector3.zero;
                foreach (var f in view.Actors())
                {
                    if (!f.Shown || f.Actor.Model.Length == 0) continue;
                    actor = f.Root.Origin;
                    var bones = f.Bones();
                    if (bones.Length > 0) bone = bones[bones.Length - 1];
                    break;
                }
                int actors = 0, blended = 0;
                foreach (var f in view.Actors()) if (f.Shown) { actors++; if (f.Previous != null) blended++; }
                if (view.Cut && update != cutUpdate) { cuts++; cutUpdate = update; }
                actorFrames += actors; blendedFrames += blended;
                int moved = 0;
                float shift = 0;
                for (int i = 0; i < objectParts.Count; i++)
                {
                    if (!objectParts[i]) continue;
                    var p = objectParts[i].position;
                    float d = Vector3.Distance(p, lastObjects[i]);
                    if (d > 1e-4f) { moved++; shift += d; }
                    lastObjects[i] = p;
                }
                objectsMoved.Add(moved);
                tracks[0].Values.Add(cam); tracks[1].Values.Add(actor); tracks[2].Values.Add(bone);
                tracks[3].Values.Add(centroid); tracks[4].Values.Add(new Vector3((float)uvSum, textureHash, 0));
                var texFrames = new StringBuilder();
                foreach (var a in anims) texFrames.Append(texFrames.Length > 0 ? "|" : "").Append(a.Shown);
                shownTex.Add(texFrames.ToString());
                var ticks = TicksAt(host, view);
                csv.Append(frames).Append(',').Append(F(Time.realtimeSinceStartupAsDouble - start)).Append(',').Append(F(Time.unscaledDeltaTime))
                    .Append(',').Append(update).Append(',').Append(view.Previous?.Update ?? 0).Append(',').Append(view.Decoded)
                    .Append(',').Append(F(view.Alpha)).Append(',').Append(ticks is double tk ? F(tk) : "")
                    .Append(',').Append(capture?.Update ?? 0).Append(',').Append(capture?.Draws.Count ?? 0).Append(',').Append(capture?.VertexCount ?? 0)
                    .Append(',').Append(F(centroid.x)).Append(',').Append(F(centroid.y)).Append(',').Append(F(centroid.z))
                    .Append(',').Append(F(uvSum)).Append(',').Append(textureHash)
                    .Append(',').Append(F(Shader.GetGlobalFloat("_ffx_time"))).Append(',').Append(texFrames)
                    .Append(',').Append(F(cam.x)).Append(',').Append(F(cam.y)).Append(',').Append(F(cam.z))
                    .Append(',').Append(F(actor.x)).Append(',').Append(F(actor.y)).Append(',').Append(F(actor.z))
                    .Append(',').Append(F(bone.x)).Append(',').Append(F(bone.y)).Append(',').Append(F(bone.z))
                    .Append(',').Append(moved).Append(',').Append(F(shift))
                    .Append(',').Append(view.Cut ? 1 : 0).Append(',').Append(actors).Append(',').Append(blended)
                    .Append(',').Append(frameOff ? 1 : 0).Append(',').Append(frameFirst ? 1 : 0).Append(',').Append(frameFxBlended).Append(',').Append(F(frameFxMs)).Append(',').Append(frameFxPath)
                    .Append(',').Append(F(frameUpdates)).Append(',').Append(frameUpdateMs >= 0 ? F(frameUpdateMs) : "").Append(',').Append(F(s.GameTime)).Append('\n');
                if (kept < clip && frames >= clipFrom)
                {
                    int w = Screen.width, h = Screen.height;
                    if (rt == null || rt.width != w || rt.height != h)
                    {
                        if (rt != null) { rt.Release(); Destroy(rt); }
                        if (small != null) { small.Release(); Destroy(small); }
                        rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                        small = new RenderTexture(Mathf.Max(w / scale, 1), Mathf.Max(h / scale, 1), 0, RenderTextureFormat.ARGB32);
                    }
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    Graphics.Blit(rt, small);
                    string path = Path.Combine(clipDir, $"{kept:0000}.jpg");
                    int sw = small!.width, sh = small.height;
                    Interlocked.Increment(ref _pending);
                    AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                    {
                        if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                        _pictures.Enqueue((path, r.GetData<byte>().ToArray(), sw, sh));
                        _wake.Set();
                    });
                    kept++;
                }
                frames++;
            }
            if (held) host.Game?.ScanInput(0xc8, false);
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (small != null) { small.Release(); Destroy(small); }
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            File.WriteAllText(Path.Combine(_dir, name + ".csv"), csv.ToString());
            // updates per drawn frame
            var histogram = new SortedDictionary<long, int>();
            foreach (long n in perFrame) histogram[n] = histogram.TryGetValue(n, out int c) ? c + 1 : 1;
            var hist = new StringBuilder();
            foreach (var kv in histogram) hist.Append(hist.Length > 0 ? " " : "").Append(kv.Key).Append(':').Append(kv.Value);
            long updates = lastUpdate - firstUpdate;
            uint captures = (draw?.Capture.Update ?? 0) - firstCapture;
            var line = new StringBuilder(FormattableString.Invariant(
                $" {name}: {frames} frames in {elapsed:F2} s ({frames / elapsed:F1} fps), {updates} game updates ({updates / elapsed:F1}/s), updates per drawn frame {{{hist}}}, {shownCaptures.Count} effect capture(s) drawn of {captures} made, {cuts} cut(s), characters blended in {blendedFrames} of {actorFrames};"));
            line.Append(FormattableString.Invariant($" effect texture frames skipped {skippedCaptures} of {madeCaptures} ({(madeCaptures > 0 ? 100.0 * skippedCaptures / madeCaptures : 0):F0}%), {blendedDraws} draw(s) blended;"));
            foreach (var t in tracks) line.Append(' ').Append(Still(t.Name, t.Values));
            line.Append(' ').Append(StillCount("map objects", objectsMoved)).Append(' ').Append(Changes("texture animation frames", shownTex));
            if (movers != null) line.Append(movers.Write(_dir, name));
            if (retargetSmooth.ActorFrames > 0) line.Append(retargetSmooth.Summary());
            if (clipStep.Frames > 0)
            {
                line.Append(clipStep.Summary());
                File.WriteAllText(Path.Combine(_dir, name + "-clip.csv"), clipStep.Csv.ToString());
            }
            // the host's own view of the same seconds: logic ticks (Sg_MainLoop calls) per update, the update's cost
            double logicTicks = LastTicks(host) - ticksFrom;
            updateMs.Sort();
            double mean = 0;
            foreach (double v in updateMs) mean += v;
            mean = updateMs.Count > 0 ? mean / updateMs.Count : 0;
            double p95 = updateMs.Count > 0 ? updateMs[Mathf.Min(updateMs.Count - 1, (int)(updateMs.Count * .95))] : 0;
            double gameTime = (host.View.Current?.GameTime ?? 0) - gameTimeFrom;
            line.Append(FormattableString.Invariant($" {logicTicks:F0} game ticks ({logicTicks / elapsed:F1}/s, {(updates > 0 ? logicTicks / updates : 0):F2} per update);"));
            effectMs.Sort();
            double fxMean = 0;
            foreach (double v in effectMs) fxMean += v;
            fxMean = effectMs.Count > 0 ? fxMean / effectMs.Count : 0;
            double fxP95 = effectMs.Count > 0 ? effectMs[Mathf.Min(effectMs.Count - 1, (int)(effectMs.Count * .95))] : 0;
            line.Append(FormattableString.Invariant($" effects CPU a frame mean {fxMean:F3} ms p95 {fxP95:F3} ms;"));
            if (abEvery > 0)
            {
                EffectDrawView.NoCursor = EffectDrawView.NoBlend = GameStateView.FixedLimits = false;
                effectOffMs.Sort();
                double offMean = 0;
                foreach (double v in effectOffMs) offMean += v;
                offMean = effectOffMs.Count > 0 ? offMean / effectOffMs.Count : 0;
                double offP95 = effectOffMs.Count > 0 ? effectOffMs[Mathf.Min(effectOffMs.Count - 1, (int)(effectOffMs.Count * .95))] : 0;
                line.Append(FormattableString.Invariant($" A/B every {abEvery} frame(s): fixes on {effectMs.Count} frame(s), off {effectOffMs.Count}, off mean {offMean:F3} ms p95 {offP95:F3} ms, on minus off {fxMean - offMean:+0.000;-0.000;0.000} ms;"));
            }
            line.Append(FormattableString.Invariant($" update_ms mean {mean:F1} p95 {p95:F1} over {updateMs.Count} update(s), main thread per update: busy {(updatesTotal > 0 ? busyTotal / updatesTotal : 0):F1} ms, waiting {(updatesTotal > 0 ? waitTotal / updatesTotal : 0):F1} ms, sleeping {(updatesTotal > 0 ? sleepTotal / updatesTotal : 0):F1} ms;"));
            line.Append(FormattableString.Invariant($" speed asked {host.Game?.Speed:0.##}, running {host.Game?.RunningSpeed:0.##}, game time {gameTime / elapsed:F2} s a second"));
            summary.Append(line).Append(';');
            Debug.Log($"ffx selftest game-frames:{line} ({Path.Combine(_dir, name + ".csv")}, {kept} picture(s))");
        }

        /// <summary>The number after <paramref name="key"/> in the host's timing line (null when absent).</summary>
        internal static double? Field(string line, string key)
        {
            int at = (" " + line).IndexOf(" " + key + " ", StringComparison.Ordinal);
            if (at < 0) return null;
            at += key.Length + 1;
            int end = line.IndexOf(' ', at);
            return double.TryParse(end < 0 ? line.Substring(at) : line.Substring(at, end - at), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        }

        /// <summary>The game's logic ticks (<c>Sg_MainLoop</c> calls) at the newest snapshot the native record holds.</summary>
        private static double LastTicks(GameHost host)
        {
            var t = host.Game?.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        /// <summary>The game ticks drawn (B18's sync record), when the two snapshots are still in it.</summary>
        private static double? TicksAt(GameHost host, GameStateView view)
        {
            if (!GameSettings.Flag("frames-ticks") || host.Game is not { } game || view.Current is not { } c) return null;
            return MediaSelfTest.DrawnTicks(game.State, view.Previous?.Update, c.Update, view.Alpha);
        }

        /// <summary>
        /// A thing that moves over a window of drawn frames but stands still in one of them steps: the share of frames,
        /// among those whose neighbours a few frames either way moved it, in which it did not move at all.
        /// </summary>
        internal static string Still(string name, List<Vector3> values)
        {
            var (still, moving) = StillShare(values, 1e-4f);
            return FormattableString.Invariant($"{name} still in {still} of {moving} moving frame(s) ({(moving > 0 ? 100.0 * still / moving : 0):F0}%),");
        }

        internal static (int Still, int Moving) StillShare(IReadOnlyList<Vector3> values, float epsilon)
        {
            int still = 0, moving = 0;
            const int Window = 3;
            for (int i = Window; i + Window < values.Count; i++)
            {
                // moving over the window: its two ends differ
                if (Vector3.Distance(values[i - Window], values[i + Window]) <= epsilon) continue;
                moving++;
                if (Vector3.Distance(values[i], values[i - 1]) <= epsilon) still++;
            }
            return (still, moving);
        }

        private static string StillCount(string name, List<int> moved)
        {
            int still = 0, moving = 0;
            for (int i = 3; i + 3 < moved.Count; i++)
            {
                if (moved[i - 3] == 0 && moved[i + 3] == 0 && moved[i - 1] == 0 && moved[i + 1] == 0) continue;
                moving++;
                if (moved[i] == 0) still++;
            }
            return FormattableString.Invariant($"{name} still in {still} of {moving} moving frame(s),");
        }

        private static string Changes(string name, List<string> shown)
        {
            int changes = 0;
            for (int i = 1; i < shown.Count; i++) if (shown[i] != shown[i - 1]) changes++;
            return $"{name} changed {changes} time(s)";
        }

        private void Encode()
        {
            while (!_stop)
            {
                _wake.WaitOne(500);
                while (_pictures.TryDequeue(out var p))
                {
                    try
                    {
                        // a render texture read back on an API whose textures start at the top comes upside down
                        if (_flip) FlipRows(p.Pixels, p.Width * 4, p.Height);
                        var jpg = ImageConversion.EncodeArrayToJPG(p.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)p.Width, (uint)p.Height, 0, 90);
                        File.WriteAllBytes(p.Path, jpg);
                    }
                    catch (Exception e) { Debug.LogWarning($"ffx selftest game-frames: {p.Path}: {e.Message}"); }
                    Interlocked.Decrement(ref _pending);
                }
            }
        }

        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;

        internal static void FlipRows(byte[] pixels, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(pixels, top * stride, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom * stride, pixels, top * stride, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom * stride, stride);
            }
        }

        private static List<double> Numbers(string list)
        {
            var values = new List<double>();
            foreach (var w in list.Split(','))
                if (double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) values.Add(v);
            return values;
        }

        private static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        private void Finish(bool pass, string why)
        {
            _stop = true; _wake.Set();
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (game-frames: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
