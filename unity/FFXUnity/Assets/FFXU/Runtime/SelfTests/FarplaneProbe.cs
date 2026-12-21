// FFXU (lane B249 farplane-look): a dev probe for a field room reached with --loadpack: its field pyreflies, traced and
// photographed from a fixed camera. Dev builds only.
//
//   --farplane-probe=DIR                    (under the data folder) where the files go
//   --farplane-cam=fx,fy,fz,ax,ay,az[,fov]  a fixed camera: where it stands and what it looks at (default: the game's)
//   --farplane-trace=S                      seconds of trace once the room has the player's control (default 12)
//   --farplane-event=ik/ikai0101:1000       a cutscene instead: holds at that frame of that event (the game's camera)
//
// DIR/flies.tsv: one row per tracked fly per game update (the card's place, the fly's, its speed, its width, the
// nearest drawn actor and its distance, the camera's distance and the fly's width in pixels). DIR/groups.tsv: the
// capture's pyrefly draws per key (head quads, trail quads, how far apart the heads are). DIR/actors.txt: the actors
// and the camera. DIR/<look>.png: the held frame; with FFXU's pyreflies on, DIR/cards.png is the same frame with the
// game's own cards. It passes when the room was reached and leaves with code 0.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks.Fire;
using UnityEngine;
using Unity.Profiling;

namespace FFXU.Runtime
{
    internal sealed class FarplaneProbe : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private readonly struct GroupKey
        {
            public readonly string Id;
            public readonly uint Hi;
            public GroupKey(string id, uint hi) { Id = id; Hi = hi; }
        }
        private sealed class Group { public int Head, Trail; public float Width, MinWidth = float.MaxValue; public readonly List<Vector3> Heads = new(); }

        private string _dir = "";
        private float _trace = 12f;
        private (Vector3 From, Vector3 At)? _cam;
        private float _fov = 30f;
        private string? _event;
        private uint _eventFrame;
        private int _warpMap = -1, _warpEnt;
        private bool _noControl;
        private float _dwell;
        private readonly StringBuilder _rows = new(), _groups = new();
        private readonly Dictionary<GroupKey, Group> _acc = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? dir = GameSettings.Arg("farplane-probe");
            if (!BuildFlavor.IsDev || string.IsNullOrEmpty(dir)) return;
            var p = new GameObject("Farplane probe").AddComponent<FarplaneProbe>();
            p._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            if (float.TryParse(GameSettings.Arg("farplane-trace"), NumberStyles.Float, CultureInfo.InvariantCulture, out float t) && t > 0) p._trace = t;
            if (float.TryParse(GameSettings.Arg("farplane-dwell"), NumberStyles.Float, CultureInfo.InvariantCulture, out float dw) && dw > 0) p._dwell = dw;
            p._noControl = GameSettings.Flag("farplane-no-control");
            p.ReadWarp();
            p.ReadWalk();
            p.ReadEvent();
            string[]? cam = GameSettings.Arg("farplane-cam")?.Split(',');
            if (cam == null || cam.Length < 6) return;
            var f = new float[cam.Length];
            bool ok = true;
            for (int i = 0; i < cam.Length; i++) ok &= float.TryParse(cam[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]);
            if (!ok) return;
            p._cam = (new Vector3(f[0], f[1], f[2]), new Vector3(f[3], f[4], f[5]));
            if (cam.Length >= 7 && f[6] >= 10f && f[6] <= 120f) p._fov = f[6];
        }

        private Vector2 _walk;
        private bool _walking;
        private double _walkLogAt;

        /// <summary><c>--farplane-walk=x,z</c>: walks the leader there with the game's stick, in the fixed camera's frame
        /// (an Anywhere save loaded with --loadpack starts at the room's entrance; the owner stood elsewhere).</summary>
        private void ReadWalk()
        {
            string[]? w = GameSettings.Arg("farplane-walk")?.Split(',');
            if (w == null || w.Length < 2) return;
            if (float.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && float.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
            { _walk = new Vector2(x, z); _walking = true; }
        }

        private void ReadWarp()
        {
            string[]? w = GameSettings.Arg("farplane-warp")?.Split(':');
            if (w == null || w.Length == 0) return;
            if (int.TryParse(w[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int map) && map >= 0)
            {
                _warpMap = map;
                if (w.Length >= 2 && int.TryParse(w[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ent)) _warpEnt = ent;
            }
        }

        private void ReadEvent()
        {
            string[]? e = GameSettings.Arg("farplane-event")?.Split(':');
            if (e == null || e.Length < 2) return;
            if (uint.TryParse(e[1], NumberStyles.Float, CultureInfo.InvariantCulture, out uint frame)) { _event = e[0]; _eventFrame = frame; }
        }

        private static Vector3 Leader(GameHost host)
        {
            foreach (var f in host.View.Actors()) if (f.Actor.Player) return f.Root.Origin;
            return Vector3.zero;
        }

        /// <summary>
        /// Walks the leader to <c>--farplane-walk=x,z</c> (a snapshot position: Unity x and z are the field's): on the game's
        /// own walk mesh when click-to-move holds one, else with the game's stick.
        /// </summary>
        private IEnumerator Walk(GameHost host, string level)
        {
            string? capped = null; // lane B588: not while a room hold stops the game; the cap fails the probe
            yield return WarpWait.UntilGameRunning(host, why => capped = why);
            if (capped != null) { Log("FAIL: walk: " + capped); SelfTestExit.Quit(1); yield break; }
            double began = Time.realtimeSinceStartupAsDouble;
            string end = "given up";
            // review (B249): Unity space is the field's (x, -y, z) (actors.txt vs the leader's root), not a mirrored x
            Vector3 start = Leader(host);
            Vector3 goal = new Vector3(_walk.x, start.y, _walk.y);
            var ctrl = ClickToMoveController.Instance;
            bool started = false;
            if (ctrl != null)
            {
                ctrl.WarmUpNow();
                for (double until = Time.realtimeSinceStartupAsDouble + 10; !ctrl.HasNav && Time.realtimeSinceStartupAsDouble < until;)
                    yield return null;
            }
            if (ctrl != null && ctrl.HasNav && ctrl.Nav!.NearestOpenPoint(goal, 60f, out Vector3 open, out int tri))
                started = ctrl.StartWalkToWorldPoint(open, tri);
            Log($"walk to {_walk.x:F1},{_walk.y:F1}: click-to-move started {started}");
            bool paused = false;
            double held = 0;
            while (true)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                Vector3 p = Leader(host);
                float dx = _walk.x - p.x, dz = _walk.y - p.z, dist = Mathf.Sqrt(dx * dx + dz * dz);
                var here = host.View.Current;
                if (here == null || here.World.Level != level) { end = "the room changed"; break; }
                // review (B249): 300 s of walking; the time the game holds the control does not count
                if (now - began - held > 300) { end = "given up"; break; }
                // review (B249): the room's entry scene takes the control for minutes; wait it out, then walk again
                if (!here.World.PlayerControl || Leader(host) == Vector3.zero)
                {
                    held += Time.unscaledDeltaTime;
                    GameInput.SyntheticStick = Vector2.zero;
                    if (!paused) Log($"walk: the game took the control at event frame {here.World.EventFrame}; waiting");
                    paused = true;
                    continue;
                }
                if (paused)
                {
                    paused = false;
                    Log($"walk: control back at event frame {here.World.EventFrame}");
                    started = ctrl != null && ctrl.HasNav && ctrl.Nav!.NearestOpenPoint(goal, 60f, out Vector3 open2, out int tri2)
                        && ctrl.StartWalkToWorldPoint(open2, tri2);
                }
                if (dist < 1.5f) { end = "arrived"; break; }
                // the walk mesh's nearest open point can sit short of the owner's spot: close enough when the walk ended there
                if (dist < 3f && ctrl != null && !ctrl.IsWalking && now - began > 5) { end = "near"; break; }
                if (now >= _walkLogAt)
                {
                    _walkLogAt = now + 10;
                    Log($"walk: at ({p.x:F1}, {p.z:F1}), {dist:F1} to go, click-to-move {(ctrl != null && ctrl.IsWalking ? "walking" : "idle")}");
                }
                // a click-to-move walk that stopped short hands over to the stick
                if (started && ctrl != null && !ctrl.IsWalking) started = false;
                if (!started)
                {
                    // the goal's direction in the game camera's frame
                    var camera = StateView3D.ClassicCamera;
                    Vector2 forward = camera != null ? CameraMath.Flat(camera.transform.forward) : Vector2.zero;
                    Vector2 right = camera != null ? CameraMath.Flat(camera.transform.right) : Vector2.zero;
                    if (forward != Vector2.zero && right != Vector2.zero)
                        GameInput.SyntheticStick = ClickToMoveMath.StickForDirection(new Vector2(dx / dist, dz / dist), dist, forward, right, false);
                }
            }
            GameInput.SyntheticStick = Vector2.zero;
            _walking = false;
            Vector3 at = Leader(host);
            Log($"walk to {_walk.x:F1},{_walk.y:F1}: {end} at ({at.x:F2}, {at.y:F2}, {at.z:F2})");
            for (int i = 0; i < 90; i++) yield return null;
        }

        private void Start() => StartCoroutine(Run());

        private static void Log(string s) => Debug.Log("ffxu farplane-probe: " + s);
        private static string F(float x) => x.ToString("F3", CultureInfo.InvariantCulture);
        private static string V(Vector3 v) => F(v.x) + "\t" + F(v.y) + "\t" + F(v.z);

        private static bool Settled(GameHost host)
        {
            var s = host.View.Current;
            var w = StateView3D.Instance;
            return s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                && s.World.Level.StartsWith("/map/", StringComparison.Ordinal) && s.World.Map != TitleMap;
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h0 || h0.StartupPackPending || h0.View.Current == null
                || FireRuntime.Instance?.FieldPyreflies == null || EffectsRuntime.Instance?.Draw == null)) yield return null;
            var host = GameHost.Instance!;
            var world = StateView3D.Instance;
            // the room the save stands in, with the player's control and every model placed
            while (!Late())
            {
                var w = host.View.Current;
                if (w != null && Settled(host))
                {
                    if (_warpMap >= 0) break;
                    if (_noControl) break;
                    if (_event == null || _walking) { if (w.World.PlayerControl) break; }
                    else if (w.World.Event == _event)
                    {
                        if (w.World.EventFrame >= _eventFrame && w.World.EventFrame <= _eventFrame + 40u) break;
                        if (w.World.EventFrame > _eventFrame + 40u)
                        {
                            Log($"FAIL: event {_event} is past frame {_eventFrame} (at {w.World.EventFrame})");
                            SelfTestExit.Quit(1);
                            yield break;
                        }
                    }
                }
                yield return null;
            }
            if (_warpMap >= 0 && !Late())
            {
                double ctrl = Time.realtimeSinceStartupAsDouble + 12;
                string? refusal = null;
                bool checkedRefusal = false;
                while (!Late() && Time.realtimeSinceStartupAsDouble < ctrl)
                {
                    if (host.View.Current is { } cs && cs.World.PlayerControl)
                    {
                        refusal = host.Game!.MapJumpRefusal(_warpMap, _warpEnt);
                        checkedRefusal = true;
                        if (string.IsNullOrEmpty(refusal)) break;
                        bool transient = refusal == FFXU.Interop.FfxGame.MapJumpChecking
                            || refusal.IndexOf("paused", StringComparison.OrdinalIgnoreCase) >= 0
                            || refusal.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!transient) break;
                    }
                    yield return null;
                }
                if (!checkedRefusal) refusal = host.Game!.MapJumpRefusal(_warpMap, _warpEnt);
                if (!string.IsNullOrEmpty(refusal)) { Log($"FAIL: warp {_warpMap}:{_warpEnt} refused: {refusal}"); SelfTestExit.Quit(1); yield break; }
                string? err = null;
                yield return FireCensusSelfTest.WarpToMap(host, _warpMap, _warpEnt, Late, e => err = e);
                if (err != null) { Log($"FAIL: warp {_warpMap}:{_warpEnt}: {err}"); SelfTestExit.Quit(1); yield break; }
                while (!Late())
                {
                    var w = host.View.Current;
                    if (w != null && w.World.Map == _warpMap && Settled(host))
                    {
                        if (_noControl) break;
                        if (_event == null || _walking) { if (w.World.PlayerControl) break; }
                        else if (w.World.Event == _event && w.World.EventFrame >= _eventFrame) break;
                    }
                    yield return null;
                }
                if (Late()) { Log($"FAIL: timed out waiting after warp {_warpMap}:{_warpEnt}"); SelfTestExit.Quit(1); yield break; }
            }
            var s = host.View.Current;
            if (s == null || world == null) { Log("FAIL: no field with the player's control"); SelfTestExit.Quit(1); yield break; }
            Directory.CreateDirectory(_dir);
            if (_dwell > 0f)
                for (double dw0 = Time.realtimeSinceStartupAsDouble; !Late() && Time.realtimeSinceStartupAsDouble - dw0 < _dwell;)
                    yield return null;
            for (int i = 0; i < 10; i++) yield return null;
            bool walked = _walking;
            // review (B249): walk in the game's own camera; the stick and click-to-move steer by the drawn camera
            if (_walking) yield return Walk(host, s.World.Level);
            if (_cam is { } c) { world.CloseUpFov = _fov; world.CloseUp = c; }
            // with a walk the event frame is waited for afterwards (the game reaches it once the leader stands there)
            if (walked && _event != null)
            {
                double until = Time.realtimeSinceStartupAsDouble + 150;
                while (!Late() && Time.realtimeSinceStartupAsDouble < until)
                {
                    var w = host.View.Current;
                    if (w != null && w.World.Event == _event && w.World.EventFrame >= _eventFrame) break;
                    yield return null;
                }
                var w1 = host.View.Current;
                Log(w1 != null ? $"event {w1.World.Event} at frame {w1.World.EventFrame}" : "no field");
            }
            s = host.View.Current;
            if (s == null) { SelfTestExit.Quit(1); yield break; }
            var cam0 = StateView3D.ClassicCamera;
            Log($"room {s.World.Level} (map {s.World.Map}) at update {s.Update}: {FireRuntime.Instance!.FieldPyreflies!.Describe()}; camera "
                + (cam0 != null ? V(cam0.transform.position) + " / " + F(cam0.transform.eulerAngles.x) + "," + F(cam0.transform.eulerAngles.y) + "," + F(cam0.transform.eulerAngles.z) : "none"));

            _rows.Append("upd\tframe\tslot\thi32\tfly\tcard\tspeed\twidth\talpha\tmiss\thue\tnear\tdist\tdcam\tsx\tsy\tpxw\n");
            _groups.Append("upd\tprogram\thi32\thead\ttrail\tspread\twidth\tminwidth\tscattered\tcentre\n");
            uint lastUpdate = uint.MaxValue;
            double flushAt = 0;
            for (double t0 = Time.realtimeSinceStartupAsDouble; !Late() && Time.realtimeSinceStartupAsDouble - t0 < _trace;)
            {
                yield return null;
                s = host.View.Current;
                if (s == null || s.Update == lastUpdate) continue;
                lastUpdate = s.Update;
                Trace(s);
                if (Time.realtimeSinceStartupAsDouble >= flushAt)
                {
                    flushAt = Time.realtimeSinceStartupAsDouble + 3;
                    File.WriteAllText(Path.Combine(_dir, "flies.tsv"), _rows.ToString());
                    File.WriteAllText(Path.Combine(_dir, "groups.tsv"), _groups.ToString());
                }
            }

            // held: the actors, a picture, and with FFXU's pyreflies on the same frame with the game's own cards
            bool paused = host.Game.SetPaused(true);
            for (int i = 0; i < 6; i++) yield return null;
            s = host.View.Current;
            if (s == null) { SelfTestExit.Quit(1); yield break; }
            WriteActors(Path.Combine(_dir, "actors.txt"), s);
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            yield return Shot(Path.Combine(_dir, look + ".png"));
            if (ActorFadeDepth.Active > 0)
            {
                // the same held frame with the depth pre-pass suspended (lane B249): what the front-surface rule changes
                ActorFadeDepth.Suspend = true;
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(Path.Combine(_dir, look + "-nodepth.png"));
                ActorFadeDepth.Suspend = false;
            }
            if (GameSettings.Flag("farplane-xray"))
            {
                // review (B249): the faded actors' clones drawn over everything (ZTest Always): is a faded actor
                // hidden by the depth of what is in front of him, or not drawn at all?
                var xray = new List<(Material M, float Z)>();
                var view = StateView3D.Instance;
                if (view != null)
                    foreach (var r in view.GetComponentsInChildren<Renderer>(false))
                        foreach (var m in r.sharedMaterials)
                            if (m != null && m.name.EndsWith("(actor fade)", StringComparison.Ordinal) && m.HasProperty("_ZTest"))
                            { xray.Add((m, m.GetFloat("_ZTest"))); m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always); }
                Log($"x-ray: {xray.Count} fade material(s) drawn with ZTest Always");
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(Path.Combine(_dir, look + "-xray.png"));
                foreach (var (m, z) in xray) if (m != null) m.SetFloat("_ZTest", z);
                for (int i = 0; i < 2; i++) yield return null;
                // the 2D layers' depth writes off instead: is it a painted layer's depth that hides a faded actor?
                if (view != null && view.MapLayersForChecks.HasLayers)
                {
                    var writes = new List<(Material M, float Z)>();
                    foreach (var m in view.MapLayersForChecks.LayerMaterials()) { writes.Add((m, m.GetFloat("_ZWrite"))); m.SetFloat("_ZWrite", 0f); }
                    for (int i = 0; i < 4; i++) yield return null;
                    yield return Shot(Path.Combine(_dir, look + "-layers-nodepth.png"));
                    foreach (var (m, z) in writes) if (m != null) m.SetFloat("_ZWrite", z);
                    for (int i = 0; i < 2; i++) yield return null;
                }
            }
            bool on = !Looks.LiveLook.Classic && EffectReplacements.Master && EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting);
            if (on && PyreSmoke.FarFlyFade && EffectReplacements.Find(EffectReplacements.DeathKey) is PyreSmoke smoke)
            {
                // review (B249): the same held frame with the far-fly rule off (--no-far-fly-fade's look)
                PyreSmoke.FarFlyFade = false;
                smoke.RebuildPlaced();
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(Path.Combine(_dir, look + "-nofarfade.png"));
                PyreSmoke.FarFlyFade = true;
                smoke.RebuildPlaced();
                for (int i = 0; i < 4; i++) yield return null;
            }
            if (on)
            {
                EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
                EffectsRuntime.Instance!.Draw!.RequestRebuild();
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(Path.Combine(_dir, "cards.png"));
                EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
                EffectsRuntime.Instance!.Draw!.RequestRebuild();
            }
            if (paused) host.Game.SetPaused(false);
            File.WriteAllText(Path.Combine(_dir, "flies.tsv"), _rows.ToString());
            File.WriteAllText(Path.Combine(_dir, "groups.tsv"), _groups.ToString());
            Log($"PASS: {look}, pyreflies {(on ? "on" : "the game's cards")}, {FireRuntime.Instance!.FieldPyreflies!.Describe()}");

            // the cost of the held view once the trace's own work is over: the frames of the trace's seconds, unpaused
            CostBegin();
            for (double c0 = Time.realtimeSinceStartupAsDouble; !Late() && Time.realtimeSinceStartupAsDouble - c0 < _trace;)
            {
                yield return null;
                CostSample();
            }
            CostLog();
            yield return null;
            SelfTestExit.Quit(0);
        }

        // ---- cost (lane B249): the held view's frames, cited as the benches cite theirs ------------------------------------
        private readonly List<double> _costMain = new(2048), _costRender = new(2048), _costGpu = new(2048);
        private ProfilerRecorder _costRecMain, _costRecPresent, _costRecGfx, _costRecFps, _costRecRender, _costRecGpu;
        private long _costGcAt;

        private static ProfilerRecorder CostRecorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name, 1); }
            catch { return default; }
        }

        private void CostBegin()
        {
            _costRecMain = CostRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            _costRecPresent = CostRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            _costRecGfx = CostRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _costRecFps = CostRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            _costRecRender = CostRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _costRecGpu = CostRecorder(ProfilerCategory.Render, "GPU Frame Time");
            _costGcAt = GC.GetAllocatedBytesForCurrentThread();
        }

        private static double CostMs(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        /// <summary>One frame: the main thread's work without its waits, the render thread and the GPU, in ms.</summary>
        private void CostSample()
        {
            double main = CostMs(_costRecMain), present = CostMs(_costRecPresent), gfx = CostMs(_costRecGfx), fps = CostMs(_costRecFps);
            if (main > 0) _costMain.Add(Math.Max(0, main - (Math.Max(present, gfx) + fps)));
            double render = CostMs(_costRecRender), gpu = CostMs(_costRecGpu);
            if (render > 0) _costRender.Add(render);
            if (gpu > 0) _costGpu.Add(gpu);
        }

        private static string CostMeanP95P99(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            var sorted = values.ToArray();
            Array.Sort(sorted);
            double mean = 0;
            foreach (var v in sorted) mean += v;
            return $"{mean / sorted.Length:F2} / {sorted[(int)(0.95 * (sorted.Length - 1))]:F2} / {sorted[(int)(0.99 * (sorted.Length - 1))]:F2}";
        }

        private void CostLog()
        {
            int frames = Math.Max(_costMain.Count, 1);
            Log($"cost over {_costMain.Count} frame(s) of the held view (mean / p95 / p99, ms): main work {CostMeanP95P99(_costMain)}; "
                + $"render thread {CostMeanP95P99(_costRender)}; GPU {CostMeanP95P99(_costGpu)}; GC {(GC.GetAllocatedBytesForCurrentThread() - _costGcAt) / (double)frames:F0} B/frame");
        }

        private void Trace(Snapshot s)
        {
            var tracker = FireRuntime.Instance!.FieldPyreflies!.Tracker;
            var cam = StateView3D.ClassicCamera;
            float pxPerUnit = cam != null ? Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) : 0f;
            for (int i = 0; i < tracker.Capacity; i++)
            {
                ref readonly var t = ref tracker.Slot(i);
                if (!t.Active) continue;
                string near = "-";
                float dist = float.MaxValue;
                for (int a = 0; a < s.Actors.Count; a++)
                {
                    var actor = s.Actors[a];
                    if (!GameStateView.Drawn(actor)) continue;
                    float d = Vector3.Distance(t.LastRenderPos, actor.Position);
                    if (d < dist) { dist = d; near = actor.Model; }
                }
                float dcam = 0, sx = -1, sy = -1, pxw = 0;
                if (cam != null)
                {
                    Vector3 v = cam.WorldToViewportPoint(t.LastRenderPos);
                    dcam = Vector3.Dot(t.LastRenderPos - cam.transform.position, cam.transform.forward);
                    sx = v.x * Screen.width;
                    sy = (1f - v.y) * Screen.height;
                    pxw = dcam > 0.01f ? t.HeadWidth * pxPerUnit / dcam : 0f;
                }
                _rows.Append(s.Update).Append('\t').Append(Time.frameCount).Append('\t').Append(i).Append('\t').Append(t.Hi32.ToString("X8"))
                    .Append('\t').Append(V(t.LastRenderPos)).Append('\t').Append(V(t.CurPos)).Append('\t').Append(F(t.Velocity.magnitude))
                    .Append('\t').Append(F(t.HeadWidth)).Append('\t').Append(F(t.CurAlpha)).Append('\t').Append(t.MissingUpdates)
                    .Append('\t').Append(F(t.Hue)).Append('\t').Append(near).Append('\t').Append(dist < float.MaxValue ? F(dist) : "-")
                    .Append('\t').Append(F(dcam)).Append('\t').Append(F(sx)).Append('\t').Append(F(sy)).Append('\t').Append(F(pxw)).Append('\n');
            }

            // the capture's pyrefly draws per key
            var draw = EffectsRuntime.Instance!.Draw!;
            var frame = draw.Capture;
            string map = FieldPyreflyArt.MapCodeOf(s.World.Level) ?? "";
            _acc.Clear();
            var draws = frame.Draws;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassDtt || visible <= 0 || d.IndexCount < 6 || d.LineList) continue;
                var kind = FieldPyreflyArt.Classify(map, d.Texture);
                if (kind == FieldPyreflyArt.Kind.Other) continue;
                string? id = draw.IdOf(i);
                if (id == null || !FieldPyreflyArt.IsFieldProgram(id)) continue;
                var key = new GroupKey(id, (uint)(d.Key >> 32));
                if (!_acc.TryGetValue(key, out var g)) { g = new Group(); _acc[key] = g; }
                int quads = d.IndexCount / 6;
                if (kind == FieldPyreflyArt.Kind.Wisp) { g.Trail += quads; continue; }
                g.Head += quads;
                for (int q = 0; q < quads; q++)
                {
                    int b = d.IndexFirst + q * 6;
                    if (b + 6 > frame.Indices.Length) break;
                    // the draw's indices are local to its vertices (d.First), as the tracker reads them
                    Vector3 c = Vector3.zero, lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                    int n = 0;
                    for (int k = 0; k < 6; k++)
                    {
                        int localIdx = frame.Indices[b + k];
                        if ((uint)localIdx >= (uint)visible) continue;
                        int v = d.First + localIdx;
                        if ((uint)v >= (uint)frame.Positions.Length || !EffectDrawView.ValidPoint(frame.Positions[v])) continue;
                        var p = frame.Positions[v];
                        c += p; n++; lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    }
                    if (n == 0) continue;
                    g.Heads.Add(c / n);
                    float w = (hi - lo).magnitude * 0.70710678f;
                    g.Width = Mathf.Max(g.Width, w);
                    g.MinWidth = Mathf.Min(g.MinWidth, w);
                }
            }
            foreach (var kv in _acc)
            {
                var g = kv.Value;
                float spread = 0;
                Vector3 mid = Vector3.zero;
                for (int a = 0; a < g.Heads.Count; a++)
                {
                    mid += g.Heads[a];
                    for (int b = a + 1; b < g.Heads.Count; b++) spread = Mathf.Max(spread, Vector3.Distance(g.Heads[a], g.Heads[b]));
                }
                if (g.Heads.Count > 0) mid /= g.Heads.Count;
                Vector3 bl = Vector3.positiveInfinity, bh = Vector3.negativeInfinity;
                foreach (var h in g.Heads) { bl = Vector3.Min(bl, h); bh = Vector3.Max(bh, h); }
                bool scattered = g.Heads.Count > 1 && PyreflyCardTracker.ScatteredHeads(bh - bl, g.Width);
                _groups.Append(s.Update).Append('\t').Append(kv.Key.Id).Append('\t').Append(kv.Key.Hi.ToString("X8")).Append('\t')
                    .Append(g.Head).Append('\t').Append(g.Trail).Append('\t').Append(F(spread)).Append('\t').Append(F(g.Width))
                    .Append('\t').Append(F(g.Heads.Count > 0 ? g.MinWidth : 0)).Append('\t').Append(scattered ? 1 : 0)
                    .Append('\t').Append(V(mid)).Append('\n');
            }
        }

        private static void WriteActors(string path, Snapshot s)
        {
            var sb = new StringBuilder();
            sb.Append("level ").Append(s.World.Level).Append(" map ").Append(s.World.Map).Append(" update ").Append(s.Update).Append('\n');
            var cam = StateView3D.ClassicCamera;
            if (cam != null)
                sb.Append("camera ").Append(cam.transform.position.ToString("F3")).Append(" euler ").Append(cam.transform.eulerAngles.ToString("F3"))
                    .Append(" fov ").Append(cam.fieldOfView.ToString("F2")).Append(" near ").Append(cam.nearClipPlane).Append(" far ")
                    .Append(cam.farClipPlane).Append(" screen ").Append(Screen.width).Append('x').Append(Screen.height).Append('\n');
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                sb.Append("actor ").Append(a.Slot).Append(' ').Append(a.Model).Append(" id ").Append(a.Id).Append(" kind ").Append(a.Kind)
                    .Append(" at ").Append(a.Position.ToString("F3")).Append(" yaw ").Append(a.Yaw.ToString("F3")).Append(" hidden ").Append(a.Hidden)
                    .Append(" alpha ").Append(a.Alpha.ToString("F3")).Append(" drawn ").Append(GameStateView.Drawn(a)).Append('\n');
            }
            if (cam != null) DumpRenderers(sb, cam, s);
            if (StateView3D.Instance is { } v3 && v3.MapLayersForChecks.HasLayers) sb.Append(v3.MapLayersForChecks.DescribeLayers());
            File.WriteAllText(path, sb.ToString());
        }

        /// <summary>Each drawn actor's renderers: on screen where (viewport 0..1), and the materials they draw with.</summary>
        private static void DumpRenderers(StringBuilder sb, UnityEngine.Camera cam, Snapshot s)
        {
            // the state view's model roots ("Actor <model>", children of StateView3D), drawn or not (world = the field's x, -y, z)
            var roots = new List<Transform>();
            var view = StateView3D.Instance;
            if (view != null)
                for (int c = 0; c < view.transform.childCount; c++)
                    if (view.transform.GetChild(c).name.StartsWith("Actor ", StringComparison.Ordinal)) roots.Add(view.transform.GetChild(c));
            foreach (var t in roots)
            {
                int all = 0, on = 0, vis = 0;
                foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    all++;
                    if (r.enabled && r.gameObject.activeInHierarchy) on++;
                    if (r.isVisible) vis++;
                }
                sb.Append("  model-root ").Append(t.name).Append(" world ").Append(t.position.ToString("F2")).Append(" scale ").Append(t.lossyScale.x.ToString("F2"))
                    .Append(": ").Append(all).Append(" renderer(s), ").Append(on).Append(" on, ").Append(vis).Append(" visible").Append('\n');
            }
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (!GameStateView.Drawn(a)) continue;
                int shown = 0;
                foreach (var t in roots)
                {
                    // the state view names a model's root "Actor <model>" (StateView3D)
                    if (!t.gameObject.activeInHierarchy || !(t.name == "Actor " + a.Model || t.name.StartsWith("Actor " + a.Model + " ", StringComparison.Ordinal))) continue;
                    foreach (var r in t.GetComponentsInChildren<Renderer>(false))
                    {
                        var b = r.bounds;
                        float x0 = 9, y0 = 9, x1 = -9, y1 = -9, zmin = 9, zmax = -9;
                        for (int c = 0; c < 8; c++)
                        {
                            Vector3 v = cam.WorldToViewportPoint(b.center + Vector3.Scale(b.extents,
                                new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                            x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
                            zmin = Mathf.Min(zmin, v.z); zmax = Mathf.Max(zmax, v.z);
                        }
                        sb.Append("  renderer ").Append(t.name).Append('/').Append(r.name).Append(" on ").Append(r.enabled && r.gameObject.activeInHierarchy)
                            .Append(" vis ").Append(r.isVisible).Append(" view x ").Append(x0.ToString("F3")).Append("..").Append(x1.ToString("F3"))
                            .Append(" y ").Append(y0.ToString("F3")).Append("..").Append(y1.ToString("F3")).Append(" z ").Append(zmin.ToString("F1")).Append("..").Append(zmax.ToString("F1"));
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m == null) { sb.Append(" [null]"); continue; }
                            var sh = m.shader;
                            sb.Append(" [").Append(m.name).Append(" | ").Append(sh != null ? sh.name : "-").Append(" q ").Append(m.renderQueue)
                                .Append(" src ").Append(m.HasProperty(BlendSrc) ? m.GetFloat(BlendSrc).ToString("F0") : "?")
                                .Append(" dst ").Append(m.HasProperty(BlendDst) ? m.GetFloat(BlendDst).ToString("F0") : "?")
                                .Append(" zw ").Append(m.HasProperty(ZWrite) ? m.GetFloat(ZWrite).ToString("F0") : "?")
                                .Append(" a ").Append(m.HasProperty(ActorAlpha) ? m.GetFloat(ActorAlpha).ToString("F2") : "-")
                                .Append(" fd ").Append(m.HasProperty(FaderOn) ? m.GetFloat(FaderOn).ToString("F0") : "-").Append(']');
                        }
                        sb.Append('\n');
                        shown++;
                    }
                }
                sb.Append("  actor ").Append(a.Model).Append(": ").Append(shown).Append(" renderer(s), event ").Append(s.World.Event).Append(' ').Append(s.World.EventFrame).Append('\n');
            }
        }

        private static readonly int BlendSrc = Shader.PropertyToID("_SrcBlend"), BlendDst = Shader.PropertyToID("_DstBlend"),
            ZWrite = Shader.PropertyToID("_ZWrite"), ActorAlpha = Shader.PropertyToID("_ActorAlpha"), FaderOn = Shader.PropertyToID("_FaderDepthOn");

        private static IEnumerator Shot(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(tex.GetPixels32());
            rgb.Apply();
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(tex);
        }
    }
}
