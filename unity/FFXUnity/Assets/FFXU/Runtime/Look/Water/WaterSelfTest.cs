// FFXU (lane R11, water): --selftest-water: the Remastered water live, its switch, its pictures, clips and cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using FFXU.Runtime.Looks.FallingWater;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Water
{
    /// <summary>
    /// Lane R11: <c>--selftest-water</c> (dev builds; the Remastered look). Reaches the room (a save, then
    /// <c>--falling-water-walk</c> / <c>--battle</c> as the falls' check does) and checks the water:
    /// <list type="bullet">
    /// <item>the room's water materials and plane are found; Classic leaves every material without the Remastered
    /// keyword and draws no mirror; Clear sets it; Clear with reflections draws the mirror each frame and hides the
    /// game's own mirrored copy; F7's Classic gives everything back the next frame;</item>
    /// <item>Classic looks the same after the mirror has drawn as before, from the picture itself (a picture taken while no
/// mirror had ever been drawn, and one after, at the same held moment);</item>
/// <item>at ×1, ×2 and ×4 the mirror is drawn on every frame (smooth at every speed).</item>
    /// </list>
    /// <c>--water-shots=DIR</c> keeps a still of each option (<c>DIR/&lt;option&gt;.png</c>: the game's water, two
    /// clarity levels, reflections planar high and low, screen space, and the floor/reflection share views), and with
    /// <c>--water-clip=S</c>, S seconds of 60 fps frames of each (<c>DIR/&lt;option&gt;/0000.jpg</c>).
    /// <c>--water-cost=S</c> measures S seconds of each option uncapped: main-thread work minus its waits, the render
    /// thread and the GPU, mean, p95 and p99 (<c>ffx water cost:</c> lines, <c>DIR/cost.txt</c>). <c>--water-cam=
    /// fx,fy,fz,ax,ay,az</c> puts the camera (else the game's own view; several separated by <c>;</c>). <c>--water-warp=MAP</c>
    /// jumps to another room first, by map number or by its code (<c>lchb02</c>). With <c>--look=classic</c> and
    /// <c>--water-shots</c> it only takes <c>look-classic.png</c>: the game's whole Classic look at that place. Every step
    /// fails after 5 s without progress.
    /// </summary>
    internal sealed class WaterSelfTest : MonoBehaviour
    {
        internal static bool Wanted => BuildFlavor.IsDev && GameSettings.Flag("selftest-water");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!Wanted || GameHost.Instance == null) return;
            WaterRuntime.MirrorHeld = true;
            var go = new GameObject("FFXU water check");
            DontDestroyOnLoad(go);
            go.AddComponent<WaterSelfTest>();
        }

        /// <summary>One option the owner chooses between.</summary>
        internal readonly struct Option
        {
            public readonly string Name;
            public readonly WaterLook Look;
            public readonly WaterReflectionMethod Method;
            public readonly int Quality;
            public readonly bool Clearer;
            public readonly int Debug;
            public readonly float? F0;
            public Option(string name, WaterLook look, WaterReflectionMethod method = WaterReflectionMethod.Planar, int quality = 1,
                bool clearer = false, int debug = 0, float? f0 = null)
            { Name = name; Look = look; Method = method; Quality = quality; Clearer = clearer; Debug = debug; F0 = f0; }
        }

        internal static readonly Option[] Options =
        {
            new Option("classic", WaterLook.Classic),
            new Option("clear", WaterLook.Clear),
            new Option("clearer", WaterLook.Clear, clearer: true),
            new Option("reflections-planar-high", WaterLook.ClearReflections),
            new Option("reflections-planar-low", WaterLook.ClearReflections, quality: 0),
            new Option("reflections-ssr", WaterLook.ClearReflections, WaterReflectionMethod.ScreenSpace),
            // the physical reflectance (0.04) is faint from the game's high cameras: a stronger step for the owner to judge
            new Option("reflections-planar-strong", WaterLook.ClearReflections, f0: .15f),
        };
        /// <summary>Lane B127, cost runs only: the mirror with nothing in it, and High with the visibility test off.</summary>
        private static readonly Option ProbeEmpty = new Option("probe-empty-mirror", WaterLook.ClearReflections);
        private static readonly Option HighNoVis = new Option("reflections-planar-high-novis", WaterLook.ClearReflections);
        private static readonly bool GateDefault = GameSettings.Arg("water-vis")?.ToLowerInvariant() is not ("off" or "0");

        private static readonly Option[] Views =
        {
            new Option("view-floor-share", WaterLook.ClearReflections, debug: 1),
            new Option("view-reflection-share", WaterLook.ClearReflections, debug: 2),
        };

        private bool _started, _done;
        private string? _dir;
        private readonly StringBuilder _report = new StringBuilder();
        private readonly FallingWaterPlace _place = new FallingWaterPlace();
        private string _stage = "start";
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("Water");
        private int _progressVersion;
        private bool _progressSeen;
        private double _stageLimit;

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _host = host;
            if (GameSettings.Arg("water-shots") is { Length: > 0 } shots)
            {
                _dir = Path.GetFullPath(Path.Combine(Paths.Data, shots));
                Directory.CreateDirectory(_dir);
            }
            StartCoroutine(Run(host));
        }

        private void Progress(string stage) { _stage = stage; _stageLimit = 0; _progressVersion++; _progressSeen = true; }
        private void Progress(string stage, double limit) { _stage = stage; _stageLimit = limit; _progressVersion++; _progressSeen = true; }

        private void LateUpdate()
        {
            if (_done || !_progressSeen) return;
            double now = Time.realtimeSinceStartupAsDouble;
            string waiting = $"the water {_stage} step to advance";
            bool stalled = _stageLimit > 0
                ? _stall.Check(now, _stage, _progressVersion, _stageLimit, waiting)
                : _stall.Check(now, _stage, _progressVersion, waiting);
            if (stalled) Finish(false, _stall.Message);
        }

        private void Log(string line)
        {
            _report.AppendLine(line);
            Debug.Log("ffx selftest water: " + line);
        }

        private static void Use(WaterRuntime r, Option o)
        {
            r.Override = o.Look;
            r.MethodOverride = o.Method;
            r.QualityOverride = o.Quality;
            r.ClarityOverride = o.Clearer ? WaterRules.Clarity.Clearer : WaterRules.Clarity.Default;
            r.DebugView = o.Debug;
            r.F0Override = o.F0;
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            Progress("reach", 120);
            yield return _place.Reach(host, gameObject, Late);
            if (_place.Error != null) { Finish(false, _place.Error); yield break; }
            if (GameSettings.Arg("water-warp") is { Length: > 0 } warpArg)
            {
                string? error = null;
                int map = -1;
                yield return Room(warpArg, Late, m => map = m, e => error = e);
                if (error == null) yield return Warp(host, map, Late, e => error = e);
                if (error != null) { Finish(false, $"warp to {warpArg}: {error}"); yield break; }
            }
            var world = StateView3D.Instance;
            // the room shown whole (lane B95): no load hold, the game not loading, every model placed
            while (!Late() && world != null && (world.LoadHolding || world.ModelsPending > 0
                || host.View.Current is not { } now || now.World.MapLoading || now.World.SceneLoading || now.World.MapChange
                || world.MapLevel != now.World.Level))
            { Progress("room-shown"); yield return null; }
            Progress("reached");
            var runtime = WaterRuntime.Instance;
            if (runtime == null || world == null)
            {
                // --look=classic with --selftest-water: the game's whole Classic look at the same place and camera, for the
                // survey's pairs (the water runtime is not installed under the pinned Classic look)
                if (!LiveLook.ClassicOnly) { Finish(false, "no water runtime"); yield break; }
                if (_dir == null) { Finish(false, "the pinned Classic look has nothing to check: give --look=remastered"); yield break; }
                if (world != null && ParseCam(GameSettings.Arg("water-cam")) is { } classicCam) world.CloseUp = classicCam;
                HideUi();
                yield return Frames(20, "classic-look");
                yield return Shot("look-classic");
                Finish(true, "the Classic look: picture");
                yield break;
            }
            if (LiveLook.Classic) { Finish(false, "the run starts in the Classic look: give --look=remastered"); yield break; }
            yield return Frames(4, "scan");
            string room = world.MapLevel.Trim('/').Replace('/', '-');
            if (runtime.Materials == 0) { Finish(false, $"no water materials in {room}"); yield break; }
            var plane = runtime.MirrorPlane;
            Log(FormattableString.Invariant($"{room}: {runtime.Materials} water material(s), plane ")
                + (plane is { } p
                    ? FormattableString.Invariant($"y {p.Height:F1}, {p.Area.width:F0}x{p.Area.height:F0}, {p.Covered:F0} covered")
                    : "none"));
            if (StateView3D.ClassicCamera is { } eye)
            {
                var at = eye.transform.position + eye.transform.forward * 30;
                Log(FormattableString.Invariant($"camera: at {eye.transform.position:F1}, looking at {at:F1}; plane centre ({plane?.Area.center.x:F1}, {plane?.Height:F1}, {plane?.Area.center.y:F1})"));
            }
            // lane B127: --water-census=S: the mirror over one camera path with the visibility test off, then on
            int census = GameSettings.Int("water-census", 0);
            if (census > 0)
            {
                if (plane == null || StateView3D.ClassicCamera == null) { Finish(true, "census: no mirror plane, no mirror (0 frames either way)"); yield break; }
                if (_dir != null) HideUi();
                WaterRuntime.MirrorHeld = false;
                yield return Census(runtime, world, census);
                Finish(true, "census");
                yield break;
            }
            // --water-cam takes one camera, or several separated by ';': the first gives the stills of every option, each
            // further one only the game's water and the planar mirror (to look for a view)
            var cams = ParseCams(GameSettings.Arg("water-cam"));
            if (cams.Count > 0)
            {
                world.CloseUp = cams[0];
                Log(FormattableString.Invariant($"camera: from {cams[0].From:F1} at {cams[0].At:F1}"));
            }
            if (_dir != null) HideUi();

            // ---- Classic before the mirror and after it ---------------------------------------------------------------
            // The first picture is taken while no mirror has ever been drawn in this run (the mirror is held from the
            // start). Then the mirror draws, and Classic must look as before: whatever the mirror, the keyword or a render
            // state it left behind would show here. (The mirror's inverted culling once stayed on for the main camera, and
            // every one-sided face vanished, Classic included; no state check saw it.)
            Use(runtime, Options[0]);
            yield return Frames(3, "classic-first");
            host.View.HoldAtCurrent();
            yield return Frames(2, "classic-first");
            Color32[]? first = null;
            yield return Grab(c => first = c);
            WaterRuntime.MirrorHeld = false;
            // the mirror's own checks (it draws, Classic after it, every speed) run with the visibility test off: they
            // test the mirror wherever the camera is, even where the scene hides the water; the test has its own checks
            runtime.VisibilityGate = false;
            if (plane != null && MirrorWanted(world))
            {
                Use(runtime, Options[3]);
                yield return Frames(20, "mirror-first");
                if (runtime.MirrorFrame < Time.frameCount - 1) { GameStateView.Frozen = false; Finish(false, "the mirror did not draw"); yield break; }
            }
            Use(runtime, Options[0]);
            yield return Frames(3, "classic-again");
            Color32[]? again = null;
            yield return Grab(c => again = c);
            double changed = Changed(first, again);
            bool inverted = GL.invertCulling;
            bool mirrorLeaked = Shader.GetGlobalFloat("_FfxuWaterMirror") > .5f;
            GameStateView.Frozen = false;
            Log(FormattableString.Invariant($"classic after the mirror: {changed:P2} of the picture differs from before it")
                + (inverted ? "; the culling is still inverted" : "")
                + (mirrorLeaked ? "; _FfxuWaterMirror leaked" : ""));
            if (inverted) { Finish(false, "Classic after the mirror: the culling is still inverted"); yield break; }
            if (mirrorLeaked) { Finish(false, "Classic after the mirror: _FfxuWaterMirror is still set"); yield break; }
            if (changed > .04) { Finish(false, FormattableString.Invariant($"Classic after the mirror: {changed:P0} of the picture changed")); yield break; }

            // ---- the switch -------------------------------------------------------------------------------------------
            Use(runtime, Options[0]);
            yield return Frames(3, "classic");
            string? why = Classic(runtime);
            if (why != null) { Finish(false, "Classic: " + why); yield break; }
            Use(runtime, Options[1]);
            yield return Frames(2, "clear");
            if (!AllKeyed(runtime)) { Finish(false, "Clear: a water material lacks the Remastered keyword"); yield break; }
            if (runtime.MirrorFrame >= Time.frameCount - 1) { Finish(false, "Clear: the mirror drew"); yield break; }
            Use(runtime, Options[3]);
            yield return Frames(3, "reflections");
            if (plane != null)
            {
                why = Mirrored(runtime);
                if (why != null) { Finish(false, "Clear with reflections: " + why); yield break; }
                Log(FormattableString.Invariant($"reflections: mirror {runtime.MirrorSize.x}x{runtime.MirrorSize.y}, the game's mirrored parts {runtime.MirroredParts} (hidden {runtime.MirroredHidden})"));
                string? globalsFail = null;
                yield return ProbeMirrorGlobals(runtime, e => globalsFail = e);
                if (globalsFail != null) { Finish(false, "mirror globals: " + globalsFail); yield break; }
            }
            // F7: the live look (the setting stays on reflections)
            runtime.Override = null;
            bool f7Checked = false;
            if (!LiveLook.Set(true, "water selftest")) Log("F7 check skipped: the look is pinned");
            else
            {
                yield return Frames(3, "f7-classic");
                why = Classic(runtime);
                if (why != null) { LiveLook.Set(false, "water selftest"); Finish(false, "F7 Classic: " + why); yield break; }
                LiveLook.Set(false, "water selftest");
                yield return Frames(3, "f7-back");
                if (!AllKeyed(runtime) && runtime.Look != WaterLook.Classic) { Finish(false, "F7 back: the keyword did not come back"); yield break; }
                if (plane != null && runtime.Look == WaterLook.ClearReflections && runtime.Method == WaterReflectionMethod.Planar
                    && BakedHidden(runtime) is { } back)
                { Finish(false, "F7 back: " + back); yield break; }
                f7Checked = true;
                Log("switch: Classic (setting and F7) restores the game's water the next frame, and the look again");
            }

            // ---- every speed: the mirror each frame ---------------------------------------------------------------------
            if (plane != null)
            {
                Use(runtime, Options[3]);
                foreach (double speed in new[] { 1.0, 2.0, 4.0 })
                {
                    host.Game!.SetSpeed(speed);
                    yield return Seconds(.5, $"x{speed}-settle");
                    int frames = 0, drawn = 0;
                    double end = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        frames++;
                        if (runtime.MirrorFrame >= Time.frameCount - 1) drawn++;
                        Progress($"x{speed}");
                    }
                    Log(FormattableString.Invariant($"x{speed}: mirror drawn in {drawn}/{frames} frames"));
                    if (drawn < frames - 1 && MirrorWanted(world)) { Finish(false, FormattableString.Invariant($"x{speed}: the mirror skipped frames")); yield break; }
                }
                host.Game!.SetSpeed(1);
            }

            // ---- lane B127: the mirror only where the water shows ------------------------------------------------------
            bool visChecked = false;
            runtime.VisibilityGate = GateDefault;
            if (plane != null && MirrorWanted(world) && runtime.VisibilityGate && _dir == null)
            {
                string? fail = null;
                yield return Visibility(runtime, world, e => fail = e);
                if (fail != null) { Finish(false, "visibility: " + fail); yield break; }
                visChecked = true;
            }

            // ---- pictures and clips -------------------------------------------------------------------------------------
            int clip = GameSettings.Int("water-clip", 0);
            if (_dir != null)
            {
                bool holdShots = GameSettings.Flag("water-shots-hold");
                if (holdShots)
                {
                    host.View.HoldAtCurrent();
                    yield return Frames(3, "hold-shots");
                }
                for (int ci = 0; ci < Math.Max(1, cams.Count); ci++)
                {
                    if (ci > 0) world.CloseUp = cams[ci];
                    foreach (var o in Options)
                    {
                        bool main = o.Name == Options[0].Name || o.Name == Options[3].Name;
                        if (ci > 0 && !main) continue;
                        Use(runtime, o);
                        yield return holdShots ? Frames(4, "shot-" + o.Name) : Seconds(ci > 0 ? .3 : .6, "shot-" + o.Name);
                        yield return Shot(ci == 0 ? o.Name : $"{o.Name}-cam{ci + 1}");
                        if (clip > 0 && ci == 0) yield return Record(o.Name, clip);
                    }
                    if (ci > 0) Log(FormattableString.Invariant($"camera {ci + 1}: from {cams[ci].From:F1} at {cams[ci].At:F1}"));
                }
                foreach (var o in Views)
                {
                    Use(runtime, o);
                    yield return holdShots ? Frames(3, "shot-" + o.Name) : Seconds(.3, "shot-" + o.Name);
                    yield return Shot(o.Name);
                }
                if (holdShots) GameStateView.Frozen = false;
                runtime.DebugView = 0;
            }

            // ---- the cost ---------------------------------------------------------------------------------------------
            int cost = GameSettings.Int("water-cost", 0);
            if (cost > 0) yield return Cost(runtime, cost);
            Finish(true, "water: switch" + (f7Checked ? ", F7" : "") + ", x1/x2/x4" + (visChecked ? ", visibility" : "")
                + (_dir != null ? ", pictures" : "") + (cost > 0 ? ", cost" : ""));
        }

        // ---- lane B204: live GPU verification of MirrorPass per-camera globals ---------------------------------------

        private IEnumerator ProbeMirrorGlobals(WaterRuntime r, Action<string> fail)
        {
            var cam = StateView3D.ClassicCamera;
            if (cam == null) yield break;
            Vector4[]? sample = null;
            if (!r.RequestMirrorGlobalsProbe(v => sample = v)) yield break;
            for (int f = 0; f < 30 && sample == null; f++)
            {
                Progress("mirror-globals");
                yield return null;
            }
            if (sample == null || sample.Length < 4)
            {
                fail("mirror globals probe readback timed out");
                yield break;
            }
            var scaled = sample[0];
            var screen = sample[1];
            var p2 = sample[2]; // (projSign, near, mipBiasX, orthoW)
            var p3 = sample[3]; // (timeY, zbZ, zbW, mipBiasY)
            var expectedSize = r.MirrorSize;
            float expectedSign = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
            var expectedZb = OffscreenCameraGlobals.ZBufferParamsOf(cam.nearClipPlane, cam.farClipPlane, SystemInfo.usesReversedZBuffer);
            Log(FormattableString.Invariant(
                $"mirror globals: scaled={scaled.x:F0}x{scaled.y:F0} screen={screen.x:F0}x{screen.y:F0} expected={expectedSize.x}x{expectedSize.y} projSign={p2.x:F1} near={p2.y:F3} mipBias=({p2.z:F2},{p3.w:F2}) ortho={p2.w:F1} zb=({p3.y:F4},{p3.z:F4}) time={p3.x:F2}"));
            var errs = new List<string>();
            if (Mathf.Abs(scaled.x - expectedSize.x) > 0.5f || Mathf.Abs(scaled.y - expectedSize.y) > 0.5f)
                errs.Add(FormattableString.Invariant($"_ScaledScreenParams {scaled.x:F0}x{scaled.y:F0} != {expectedSize.x}x{expectedSize.y}"));
            if (Mathf.Abs(screen.x - expectedSize.x) > 0.5f || Mathf.Abs(screen.y - expectedSize.y) > 0.5f)
                errs.Add(FormattableString.Invariant($"_ScreenParams {screen.x:F0}x{screen.y:F0} != {expectedSize.x}x{expectedSize.y}"));
            if (Mathf.Abs(p2.x - expectedSign) > 0.1f)
                errs.Add(FormattableString.Invariant($"_ProjectionParams.x {p2.x:F1} != {expectedSign:F1}"));
            if (Mathf.Abs(p2.y - cam.nearClipPlane) > 0.05f)
                errs.Add(FormattableString.Invariant($"_ProjectionParams.y {p2.y:F3} != {cam.nearClipPlane:F3}"));
            if (Mathf.Abs(p2.z) > 0.01f || Mathf.Abs(p3.w - 1f) > 0.01f)
                errs.Add(FormattableString.Invariant($"_GlobalMipBias ({p2.z:F2},{p3.w:F2}) != (0,1)"));
            if (Mathf.Abs(p2.w) > 0.01f)
                errs.Add(FormattableString.Invariant($"unity_OrthoParams.w {p2.w:F2} != 0"));
            if (Mathf.Abs(p3.y - expectedZb.z) > 0.01f || Mathf.Abs(p3.z - expectedZb.w) > 0.01f)
                errs.Add(FormattableString.Invariant($"_ZBufferParams.zw ({p3.y:F4},{p3.z:F4}) != ({expectedZb.z:F4},{expectedZb.w:F4})"));
            if (errs.Count > 0) fail(string.Join("; ", errs));
        }

        // ---- lane B127: the visibility test, live --------------------------------------------------------------------

        private GameObject? _occluder;

        /// <summary>
        /// An opaque card right in front of the camera, over the whole view (<paramref name="cover"/> 1), the left half
        /// (2), the right half (3), or none (0): it writes depth like any wall, so the water behind it is hidden.
        /// </summary>
        private void Cover(int cover)
        {
            var cam = StateView3D.ClassicCamera;
            if (cover == 0 || cam == null) { if (_occluder != null) _occluder.SetActive(false); return; }
            if (_occluder == null)
            {
                _occluder = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _occluder.name = "FFXU water check: occluder";
                if (_occluder.TryGetComponent<Collider>(out var col)) Destroy(col);
                var shader = Shader.Find("FFXU/Classic/Map");
                if (shader != null) _occluder.GetComponent<Renderer>().sharedMaterial = new Material(shader);
            }
            _occluder.SetActive(true);
            float d = cam.nearClipPlane * 4;
            float h = 2 * d * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) * 1.2f, w = h * cam.aspect * 1.2f;
            var t = _occluder.transform;
            float side = cover == 2 ? -.25f : cover == 3 ? .25f : 0;
            t.SetPositionAndRotation(cam.transform.position + cam.transform.forward * d + cam.transform.right * (side * w),
                cam.transform.rotation);
            t.localScale = new Vector3(cover == 1 ? w : w * .5f, h, 1);
        }

        /// <summary>
        /// The visibility test live: the water hidden (the mirror stops within a few frames), partly hidden (it keeps
        /// drawing while the water still shows) and back (it draws again within a few frames, fading in, never stale).
        /// </summary>
        private IEnumerator Visibility(WaterRuntime r, StateView3D world, Action<string> fail)
        {
            Use(r, Options[3]);
            Cover(0);
            yield return Frames(10, "vis-open");
            float open = r.VisibleShare;
            Log(FormattableString.Invariant($"visibility: open view, water in {open:P1} of the view, {r.VisibilityResults} results"));
            if (r.VisibilityResults == 0) { fail("no visibility results came back"); yield break; }
            if (open < WaterRules.MinScreenCoverage * .5f)
            {
                // the scene itself hides the water here (a deck, a floor): the mirror must have stopped by itself
                yield return Frames(WaterRules.HideAfter + 4, "vis-scene-hidden");
                int drawnHere = 0;
                for (int i = 0; i < 30; i++)
                {
                    yield return null;
                    Progress("vis-scene-hidden");
                    if (r.MirrorFrame >= Time.frameCount - 1) drawnHere++;
                }
                Log(FormattableString.Invariant($"visibility: the scene hides the water ({r.VisibleShare:P1} of the view), the mirror drew in {drawnHere} of 30"));
                if (drawnHere > 0) fail(FormattableString.Invariant($"the scene hides the water but the mirror drew in {drawnHere} of 30 frames"));
                yield break;
            }
            if (!r.VisibilityState.Shown || r.MirrorFrame < Time.frameCount - 1) { fail("the water shows but the mirror did not draw"); yield break; }

            // hidden: the whole view behind a card
            Cover(1);
            int frames = 0, stopAt = -1;
            while (frames < 60)
            {
                yield return null;
                frames++;
                Progress("vis-hidden");
                if (r.HiddenFrame >= Time.frameCount - 1) { stopAt = frames; break; }
            }
            if (stopAt < 0) { fail(FormattableString.Invariant($"hidden: the mirror still drew after {frames} frames (water share {r.VisibleShare:P1})")); yield break; }
            int hiddenDrawn = 0;
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                Progress("vis-hidden-hold");
                if (r.MirrorFrame >= Time.frameCount - 1) hiddenDrawn++;
            }
            Log(FormattableString.Invariant($"visibility: hidden: the mirror stopped after {stopAt} frames, then drew in {hiddenDrawn} of 30 (share {r.VisibleShare:P1})"));
            if (hiddenDrawn > 0) { fail($"hidden: the mirror drew in {hiddenDrawn} of 30 frames"); yield break; }

            // partly hidden: half the view behind the card; where water still shows, the mirror must draw every frame
            bool partChecked = false;
            foreach (int half in new[] { 2, 3 })
            {
                Cover(half);
                yield return Frames(12, "vis-part");
                int drawn = 0, wanted = 0;
                for (int i = 0; i < 30; i++)
                {
                    yield return null;
                    Progress("vis-part");
                    if (r.VisibleShare >= WaterRules.MinScreenCoverage) wanted++;
                    if (r.MirrorFrame >= Time.frameCount - 1) drawn++;
                }
                string which = half == 2 ? "left" : "right";
                Log(FormattableString.Invariant($"visibility: {which} half hidden: water in {r.VisibleShare:P1}, the mirror drew in {drawn} of 30"));
                if (wanted == 30)
                {
                    if (drawn < 30) { fail($"partly hidden ({which}): the water shows but the mirror drew in {drawn} of 30"); yield break; }
                    partChecked = true;
                }
            }
            if (!partChecked) Log("visibility: neither half left enough water in view to check the partial case");

            // back: hide it again, then take the card away
            Cover(1);
            yield return Frames(40, "vis-rehide");
            if (r.HiddenFrame < Time.frameCount - 1) { fail("hidden again: the mirror did not stop"); yield break; }
            Cover(0);
            int back = -1;
            float first = -1;
            var endOfFrame = new WaitForEndOfFrame();
            for (int i = 1; i <= 20; i++)
            {
                yield return endOfFrame;
                Progress("vis-back");
                // never a stale picture: after the frame is drawn, the water's "mirror drawn" flag must say exactly
                // whether the mirror was drawn this frame
                bool drawnNow = r.MirrorFrame == Time.frameCount;
                bool flagged = Shader.GetGlobalVector("_FfxuWaterPlane").y > .5f;
                if (flagged != drawnNow)
                {
                    fail($"back: frame {i}: the water's mirror flag is {(flagged ? "on" : "off")} but the mirror was {(drawnNow ? "" : "not ")}drawn");
                    yield break;
                }
                if (drawnNow && back < 0) { back = i; first = r.MirrorStrength; }
            }
            if (back < 0) { fail("back: the mirror did not draw again within 20 frames"); yield break; }
            yield return Seconds(WaterRules.FadeIn + .1, "vis-fade");
            float full = r.MirrorStrength;
            Log(FormattableString.Invariant($"visibility: back: the mirror drew again after {back} frame(s), strength {first:F2} then {full:F2}"));
            if (first >= .99f) { fail("back: the mirror came back at full strength at once (no fade)"); yield break; }
            if (full < .99f) { fail(FormattableString.Invariant($"back: the fade did not finish ({full:F2})")); yield break; }
        }

        /// <summary>
        /// Lane B127: <c>--water-census=S</c>. The same camera path twice (a full turn about the room's own camera over S
        /// seconds, its pitch kept), first with the visibility test off, then on: frames, mirror frames, frames the test
        /// skipped, and the mirror's own main-thread work per frame (<c>ffx water census:</c> lines).
        /// </summary>
        private IEnumerator Census(WaterRuntime r, StateView3D world, int seconds)
        {
            var cam = StateView3D.ClassicCamera!;
            var from = cam.transform.position;
            var fwd = cam.transform.forward;
            float pitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1, 1));
            float yaw0 = Mathf.Atan2(fwd.x, fwd.z);
            Use(r, Options[3]);
            Log(FormattableString.Invariant($"census: {world.MapLevel}, camera {from:F1}, pitch {pitch * Mathf.Rad2Deg:F0} deg, {seconds} s per pass"));
            foreach (bool gate in new[] { false, true })
            {
                r.VisibilityGate = gate;
                world.CloseUp = (from, from + fwd * 30);
                yield return Seconds(1, "census-settle");
                int frames = 0, drawn = 0, hidden = 0, wanted = 0;
                double ms = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    double t = (Time.realtimeSinceStartupAsDouble - start) / seconds;
                    if (t >= 1) break;
                    float yaw = yaw0 + (float)t * 2 * Mathf.PI;
                    var dir = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
                    world.CloseUp = (from, from + dir * 30);
                    yield return null;
                    frames++;
                    Progress("census");
                    if (r.MirrorFrame >= Time.frameCount - 1) { drawn++; ms += r.MirrorMs; }
                    if (r.HiddenFrame >= Time.frameCount - 1) hidden++;
                    if (r.VisibleShare >= WaterRules.MinScreenCoverage) wanted++;
                }
                string line = FormattableString.Invariant(
                    $"{(gate ? "after" : "before")}: {frames} frames, mirror in {drawn}, skipped as hidden {hidden}, water seen in {wanted}; mirror work {ms / Math.Max(1, frames):F3} ms per frame ({ms / Math.Max(1, drawn):F3} per mirror)");
                Debug.Log("ffx water census: " + world.MapLevel.Trim('/').Replace('/', '-') + " " + line);
                _report.AppendLine("census " + line);
            }
            r.VisibilityGate = GateDefault;
            world.CloseUp = null;
        }

        /// <summary>
        /// <c>--water-warp=MAP</c>: the room graph's jump (the game's own map change at the frame boundary) to another
        /// room with water, e.g. Luca's docks from save 7; then the room settles as after a walk.
        /// </summary>
        private IEnumerator Warp(GameHost host, int map, Func<bool> late, Action<string> fail)
        {
            var game = host.Game!;
            string? check = game.MapJumpRefusal(map, 0);
            while (check == FFXU.Interop.FfxGame.MapJumpChecking && !late()) { Progress("warp-check"); yield return null; check = game.MapJumpRefusal(map, 0); }
            if (!string.IsNullOrEmpty(check)) { fail(check!); yield break; }
            if (!game.RequestMapJump(map, 0)) { fail(game.LastError); yield break; }
            // B309 review: control as before where the room gives it; cutscene rooms (znkd07, bvyt10) go on after the grace
            var gate = new WarpWait.ControlOrGrace();
            while (!late() && !gate.Step(host, map, Time.realtimeSinceStartupAsDouble)) { Progress("warp-settle"); yield return null; }
            double settle = Time.realtimeSinceStartupAsDouble + 3;
            while (Time.realtimeSinceStartupAsDouble < settle) { Progress("warp-settle"); yield return null; }
            if (late()) fail("timed out");
            else Log(FormattableString.Invariant($"warped to map {map} ({host.View.Current?.World.Level})"));
        }

        /// <summary>
        /// A room by the warp argument: its map number (<c>104</c>), or its code or level (<c>lchb02</c>,
        /// <c>/map/lchb/lchb02/</c>) looked up in the room graph's catalogue.
        /// </summary>
        private IEnumerator Room(string arg, Func<bool> late, Action<int> found, Action<string> fail)
        {
            if (int.TryParse(arg, out int map)) { found(map); yield break; }
            var host = GameHost.Instance!;
            if (host.Game is not { } game) { fail("the game is not running"); yield break; }
            string language = host.View.Current is { } snap ? FFXU.Runtime.UI.MessageView.LanguageCode(snap.World.Language) : "us";
            var task = FFXU.Runtime.DebugTools.RoomGraphData.LoadAsync(game, host.GameDirectory ?? Paths.Game, Paths.Data, language);
            while (!task.IsCompleted && !late()) { Progress("warp-lookup"); yield return null; }
            if (!task.IsCompleted) { fail("timed out"); yield break; }
            FFXU.Runtime.DebugTools.RoomNode? room = null;
            try
            {
                room = task.Result.Model.Rooms.FirstOrDefault(r =>
                    string.Equals(r.Code, arg, StringComparison.OrdinalIgnoreCase)
                    || r.Level.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch (Exception e) { fail(e.Message); yield break; }
            if (room == null) { fail($"no field room is named '{arg}'"); yield break; }
            Log($"warp target {arg}: map {room.Map} ({room.Level}, {room.DisplayName})");
            found(room.Map);
        }

        /// <summary>The picture as one colour per 16×16 block: a torch's flame or the water's scroll then hardly moves one.</summary>
        private static Color32[] Blocks()
        {
            var t = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                const int size = 16, area = size * size;
                var px = t.GetPixels32();
                int w = t.width / size, h = t.height / size, stride = t.width;
                var blocks = new Color32[w * h];
                for (int by = 0; by < h; by++)
                    for (int bx = 0; bx < w; bx++)
                    {
                        int r = 0, g = 0, b = 0;
                        for (int y = by * size, yEnd = y + size; y < yEnd; y++)
                            for (int x = bx * size, xEnd = x + size; x < xEnd; x++)
                            {
                                var c = px[y * stride + x];
                                r += c.r; g += c.g; b += c.b;
                            }
                        blocks[by * w + bx] = new Color32((byte)(r / area), (byte)(g / area), (byte)(b / area), 255);
                    }
                return blocks;
            }
            finally { Destroy(t); }
        }

        /// <summary>The share of blocks whose colour moved by more than 32/255 in a channel (1 when the sizes differ).</summary>
        private static double Changed(Color32[]? a, Color32[]? b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 1;
            int moved = 0;
            for (int i = 0; i < a.Length; i++)
            {
                var p = a[i]; var q = b[i];
                int d = Math.Max(Math.Abs(p.r - q.r), Math.Max(Math.Abs(p.g - q.g), Math.Abs(p.b - q.b)));
                if (d > 32) moved++;
            }
            return (double)moved / a.Length;
        }

        private IEnumerator Grab(Action<Color32[]> into)
        {
            yield return new WaitForEndOfFrame();
            into(Blocks());
        }

        /// <summary>Whether the eye is above the plane (the mirror is only drawn then).</summary>
        private static bool MirrorWanted(StateView3D world) =>
            StateView3D.ClassicCamera is { } c && WaterRuntime.Instance?.MirrorPlane is { } p && c.transform.position.y > p.Height + .5f;

        private static bool AllKeyed(WaterRuntime r) => r.KeyedMaterials == r.Materials;

        private static string? Classic(WaterRuntime r)
        {
            if (r.KeyedMaterials != 0) return $"{r.KeyedMaterials} water material(s) keep the Remastered keyword";
            if (r.MirrorFrame >= Time.frameCount - 1) return "the mirror still drew";
            if (r.MirroredHidden != 0) return "the game's mirrored parts are still hidden";
            return null;
        }

        private static string? Mirrored(WaterRuntime r)
        {
            if (!AllKeyed(r)) return "a water material lacks the Remastered keyword";
            if (r.MirrorFrame < Time.frameCount - 1 && StateView3D.Instance is { } w && MirrorWanted(w)) return "the mirror did not draw";
            return BakedHidden(r);
        }

        /// <summary>Lane B296: the game's baked reflection stays drawn under the mirror (hidden only with --water-hide-baked).</summary>
        private static string? BakedHidden(WaterRuntime r)
        {
            int want = WaterRules.HidesBakedReflection(true, WaterRuntime.HideBaked) ? r.MirroredParts : 0;
            return r.MirroredHidden == want ? null
                : $"{r.MirroredHidden} of the game's {r.MirroredParts} mirrored parts hidden (want {want})";
        }

        private static List<(Vector3 From, Vector3 At)> ParseCams(string? arg)
        {
            var cams = new List<(Vector3, Vector3)>();
            if (string.IsNullOrEmpty(arg)) return cams;
            foreach (string one in arg.Split(';'))
                if (ParseCam(one) is { } cam) cams.Add(cam);
            return cams;
        }

        private static (Vector3 From, Vector3 At)? ParseCam(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            var p = arg.Split(',');
            if (p.Length != 6) return null;
            var v = new float[6];
            for (int i = 0; i < 6; i++)
                if (!float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                    return null;
            return (new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]));
        }

        private IEnumerator Frames(int n, string stage)
        {
            for (int i = 0; i < n; i++) { Progress(stage); yield return null; }
        }

        private IEnumerator Seconds(double s, string stage)
        {
            double end = Time.realtimeSinceStartupAsDouble + s;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(stage); yield return null; }
        }

        // ---- the cost -------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(WaterRuntime runtime, int seconds)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var present = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var fpsWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var lines = new List<string>();
            // classic first and last: the drift of the box over the run shows against the two. Lane B127: also the mirror
            // with nothing in it (its camera's fixed cost) and High with the visibility test off (what it costs to run)
            var order = new List<Option>(Options) { ProbeEmpty, HighNoVis, Options[0] };
            try
            {
                foreach (var o in order)
                {
                    Use(runtime, o);
                    runtime.Probe = o.Name == ProbeEmpty.Name ? 1 : 0;
                    runtime.VisibilityGate = o.Name != HighNoVis.Name && GateDefault;
                    yield return Seconds(1.5, "cost-" + o.Name + "-warm");
                    var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var gap = new List<double>(8192);
                    int mirror = 0, hidden = 0, culled = 0;
                    double mirrorMs = 0;
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000);
                        double m = Ms(main);
                        double waits = Math.Max(Math.Max(Ms(present), 0), Math.Max(Ms(gfxWait), 0)) + Math.Max(Ms(fpsWait), 0);
                        if (m > 0) work.Add(Math.Max(0, m - waits));
                        double rt = Ms(render);
                        if (rt > 0) renderMs.Add(rt);
                        double g = Ms(gpu);
                        if (g > 0) gpuMs.Add(g);
                        if (runtime.MirrorFrame >= Time.frameCount - 1) { mirror++; mirrorMs += runtime.MirrorMs; culled += runtime.LowCulled; }
                        if (runtime.HiddenFrame >= Time.frameCount - 1) hidden++;
                        Progress("cost-" + o.Name);
                    }
                    string line = FormattableString.Invariant(
                        $"{o.Name} ({gap.Count} frames, mirror in {mirror}): main work {Stat(work)}; render {Stat(renderMs)}; gpu {Stat(gpuMs)}; gap {Stat(gap)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})")
                        + FormattableString.Invariant($"; hidden {hidden}; mirror call {(mirror > 0 ? mirrorMs / mirror : 0):F3} ms; parts left out {(mirror > 0 ? (double)culled / mirror : 0):F0}");
                    lines.Add(line);
                    Debug.Log("ffx water cost: " + line);
                    _report.AppendLine("cost " + line);
                }
            }
            finally
            {
                runtime.Probe = 0;
                runtime.VisibilityGate = GateDefault;
                foreach (var r in new[] { main, present, gfxWait, fpsWait, render, gpu }) if (r.Valid) r.Dispose();
                Application.targetFrameRate = was;
                QualitySettings.vSyncCount = vsync;
            }
            if (_dir != null) File.WriteAllLines(Path.Combine(_dir, "cost.txt"), lines);
        }

        private static string Stat(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            return FormattableString.Invariant(
                $"mean {sum / v.Count:F3} / p95 {v[Math.Min(v.Count - 1, (int)(v.Count * .95))]:F3} / p99 {v[Math.Min(v.Count - 1, (int)(v.Count * .99))]:F3} ms");
        }

        // ---- pictures -------------------------------------------------------------------------------------------------

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir!, name + ".png"), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            finally { Destroy(rgba); }
            Progress("shot-" + name);
            Log($"picture {name}.png");
        }

        private readonly ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _pictures = new();
        private int _pending;
        private volatile bool _stopWriter;

        /// <summary>Every frame of <paramref name="seconds"/> at a 60 fps cap, half size, written off the main thread.</summary>
        private IEnumerator Record(string name, int seconds)
        {
            string dir = Path.Combine(_dir!, name);
            Directory.CreateDirectory(dir);
            _stopWriter = false;
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                            (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();
            RenderTexture? rt = null, small = null;
            int kept = 0;
            var gaps = new List<double>();
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                yield return new WaitForEndOfFrame();
                gaps.Add(Time.unscaledDeltaTime * 1000);
                int w = Screen.width, h = Screen.height;
                if (rt == null || rt.width != w || rt.height != h)
                {
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    if (small != null) { small.Release(); Destroy(small); }
                    rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                    small = new RenderTexture(Mathf.Max(w / 2, 1), Mathf.Max(h / 2, 1), 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                Graphics.Blit(rt, small);
                string path = Path.Combine(dir, $"{kept:0000}.jpg");
                int sw = small!.width, sh = small.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                {
                    if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                    var data = r.GetData<byte>().ToArray();
                    if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, sw * 4, sh);
                    _pictures.Enqueue((path, data, sw, sh));
                });
                kept++;
                Progress("clip-" + name);
            }
            double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) { Progress("clip-write"); yield return null; }
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (small != null) { small.Release(); Destroy(small); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            gaps.Sort();
            double median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0, p95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * .95)] : 0;
            Log(FormattableString.Invariant($"clip {name}: {kept} frames in {seconds} s, frame gap median {median:F1} ms, p95 {p95:F1} ms"));
        }

        private static void FlipRows(byte[] data, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(data, top * stride, row, 0, stride);
                Buffer.BlockCopy(data, bottom * stride, data, top * stride, stride);
                Buffer.BlockCopy(row, 0, data, bottom * stride, stride);
            }
        }

        private static void HideUi()
        {
            foreach (var d in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None)) d.enabled = false;
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) c.enabled = false;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            StopAllCoroutines();
            _host?.Game?.SetSpeed(1);
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            if (_occluder != null) Destroy(_occluder);
            WaterRuntime.MirrorHeld = false;
            GameStateView.Frozen = false;
            if (WaterRuntime.Instance is { } r)
            {
                r.Override = null; r.MethodOverride = null; r.QualityOverride = null; r.ClarityOverride = null; r.DebugView = 0; r.F0Override = null;
                r.SeaOverride = null; r.Probe = 0; r.VisibilityGate = GateDefault;
            }
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "report.txt"), _report.ToString());
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (water: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
