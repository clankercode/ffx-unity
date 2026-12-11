// FFXU (lane B158, hd-faces): live verification of swapped c00x -> c10x jaw lipsync correlation,
// live cloth/hair transfer, and 60 fps clip/still capture (--selftest-hd-faces).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks.ModelDetail;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Live self-test for lane B158 (<c>--selftest-hd-faces</c>).
    /// <list type="bullet">
    /// <item><c>--hd-faces-seconds=N</c>: observation window in seconds once the room is drawn (default 10).</item>
    /// <item><c>--hd-faces-delay=S</c>: settle delay in seconds before sampling/clipping (default 0.5).</item>
    /// <item><c>--hd-faces-tap=S</c>: tap Confirm every S seconds to advance speech lines (default 0 = off).</item>
    /// <item><c>--hd-faces-walk=S</c>: alternate left/right movement for S seconds in field scenes (default 0 = off).</item>
    /// <item><c>--hd-faces-expect-mouth=c006,...</c>: swapped models required to speak and match low jaw angle (r >= 0.85).</item>
    /// <item><c>--hd-faces-expect-cloth=c006,...</c>: swapped models required to have active live cloth or hair displacement.</item>
    /// <item><c>--hd-faces-shots=DIR</c>: output directory for hero/closed/open PNGs and optional 60 fps clip JPEGs.</item>
    /// <item><c>--hd-faces-clip=S</c>: capture every frame for S seconds at 60 fps cap into <c>DIR/clip/</c>.</item>
    /// <item><c>--hd-faces-warp=MAP,ENTRANCE</c>: after the start room settles, jump there (the room's own event runs),
    /// so a developer save can reach the reported rooms (klyt11 is 45,0; lchb03 is 87,0).</item>
    /// <item><c>--hd-faces-allow-unswapped</c>: permit runs with High-detail Off (for reference captures).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class HdFacesSelfTest : MonoBehaviour
    {
        private const int TitleMap = 23;

        private sealed class ActorTrack
        {
            public readonly ushort Slot;
            public readonly string LowModel;
            public readonly string HighModel;
            public readonly SkeletonRetargetMap Map;
            public Transform? JawTransform;
            public readonly List<float> LowAngles = new();
            public readonly List<float> HighAngles = new();
            public float MaxLow, MaxHigh;
            public int MaxClothSurfaces, MaxClothDisplacements;
            public bool CapturedClosed;
            public float CapturedOpenAngle = -1f;
            public uint LastUpdate = uint.MaxValue;

            public ActorTrack(ushort slot, string lowModel, string highModel, SkeletonRetargetMap map)
            {
                Slot = slot;
                LowModel = lowModel;
                HighModel = highModel;
                Map = map;
            }
        }

        private readonly SelfTestInput _input = new();
        private readonly Dictionary<ushort, ActorTrack> _tracks = new();
        private readonly HashSet<string> _expectMouth = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _expectCloth = new(StringComparer.OrdinalIgnoreCase);
        private string _dir = "";
        private double _seconds = 10.0;
        private double _delay = 0.5;
        private double _tapPeriod;
        private double _walkSeconds;
        private double _clipSeconds;
        private double _clipDelay;
        private string _entryKeys = "";
        private bool _allowUnswapped;
        private int _warpMap = -1, _warpEntrance;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-hd-faces"))
                new GameObject("HD faces check").AddComponent<HdFacesSelfTest>();
        }

        private void Awake()
        {
            _seconds = ParseDouble(GameSettings.Arg("hd-faces-seconds"), 10.0);
            _delay = ParseDouble(GameSettings.Arg("hd-faces-delay"), 0.5);
            _tapPeriod = ParseDouble(GameSettings.Arg("hd-faces-tap"), 0.0);
            _walkSeconds = ParseDouble(GameSettings.Arg("hd-faces-walk"), 0.0);
            _clipSeconds = ParseDouble(GameSettings.Arg("hd-faces-clip"), 0.0);
            _clipDelay = ParseDouble(GameSettings.Arg("hd-faces-clip-delay"), 0.0);
            _entryKeys = GameSettings.Arg("hd-faces-entry-keys") ?? "";
            _allowUnswapped = GameSettings.Flag("hd-faces-allow-unswapped");
            if (GameSettings.Arg("hd-faces-warp") is { Length: > 0 } warp)
            {
                var wp = warp.Split(',');
                if (wp.Length != 2 || !int.TryParse(wp[0], out _warpMap) || !int.TryParse(wp[1], out _warpEntrance))
                    _warpMap = -2;
            }
            ParseList(GameSettings.Arg("hd-faces-expect-mouth"), _expectMouth);
            ParseList(GameSettings.Arg("hd-faces-expect-cloth"), _expectCloth);
            string shotArg = GameSettings.Arg("hd-faces-shots") ?? "";
            if (shotArg.Length > 0)
            {
                _dir = Path.GetFullPath(Path.IsPathRooted(shotArg) ? shotArg : Path.Combine(Paths.Data, shotArg));
                Directory.CreateDirectory(_dir);
            }
        }

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
        }

        private void OnDestroy() => _input.Dispose();

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool pack = GameSettings.Arg("loadpack") != null;

            // 1. Wait for game boot, startup save load, room models, and fade-in.
            while (true)
            {
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    Finish(false, "timed out waiting for room to settle");
                    yield break;
                }
                var host = GameHost.Instance;
                if (host != null && host.Error.Length > 0)
                {
                    Finish(false, host.Error);
                    yield break;
                }
                if (host is { Started: true } && host.View.Current is { } s && StateView3D.Instance is { } world)
                {
                    bool loading = (pack && (host.StartupPackPending || s.World.Map == TitleMap))
                        || world.MapLevel.Length == 0
                        || world.MapLevel != s.World.Level
                        || world.ModelsPending > 0
                        || world.LoadHolding
                        || s.World.MapChange
                        || s.World.SceneLoading
                        || s.World.MapLoading
                        || s.World.AssetsLoading
                        || s.World.CharactersLoading != 0
                        || s.World.Fading;
                    var fx = Effects.EffectsRuntime.Instance;
                    bool faded = fx != null && fx.Fade.OverlayBlackAlpha > 0.05f;
                    if (!loading && !faded && world.Posed.Models > 0)
                        break;
                }
                yield return null;
            }

            if (_warpMap == -2) { Finish(false, "--hd-faces-warp takes MAP,ENTRANCE"); yield break; }
            if (_warpMap >= 0)
            {
                var game = GameHost.Instance!.Game!;
                if (!game.RequestMapJump(_warpMap, _warpEntrance))
                {
                    Finish(false, $"the game refused the jump to map {_warpMap}: {game.LastError}");
                    yield break;
                }
                Log($"warp to map {_warpMap},{_warpEntrance}");
                // The room's own event may take control at once, so only the room and its models are waited for.
                while (true)
                {
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                    {
                        Finish(false, $"timed out waiting for map {_warpMap}");
                        yield break;
                    }
                    var cur = GameHost.Instance?.View.Current;
                    var w = StateView3D.Instance;
                    if (cur != null && w != null && cur.World.Map == _warpMap && !cur.World.MapChange
                        && !cur.World.SceneLoading && !cur.World.MapLoading && !cur.World.AssetsLoading
                        && w.MapLevel == cur.World.Level && w.ModelsPending == 0 && !w.LoadHolding)
                        break;
                    yield return null;
                }
            }

            if (_entryKeys.Length > 0)
            {
                yield return RunEntryKeys(deadline);
                if (_finished) yield break;
                // Wait out any transition fade triggered by entering a cutscene.
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    var h = GameHost.Instance;
                    var cur = h?.View.Current;
                    var w = StateView3D.Instance;
                    if (cur != null && w != null && !cur.World.Fading && !cur.World.MapChange
                        && !cur.World.SceneLoading && !cur.World.MapLoading && w.ModelsPending == 0)
                        break;
                    yield return null;
                }
            }

            if (_delay > 0)
            {
                double settleEnd = Time.realtimeSinceStartupAsDouble + _delay;
                double nextDelayTap = _tapPeriod > 0.0 ? Time.realtimeSinceStartupAsDouble + _tapPeriod : double.MaxValue;
                double delayTapRel = -1.0;
                while (Time.realtimeSinceStartupAsDouble < settleEnd)
                {
                    double tnow = Time.realtimeSinceStartupAsDouble;
                    if (delayTapRel > 0.0 && tnow >= delayTapRel) { _input.Press(); delayTapRel = -1.0; }
                    else if (tnow >= nextDelayTap) { _input.Press(Key.Z); delayTapRel = tnow + 0.12; nextDelayTap = tnow + _tapPeriod; }
                    yield return null;
                }
                _input.Press();
            }

            string level = GameHost.Instance?.View.Current?.World.Level ?? "";
            Log($"settled in {level}; observing {_seconds:F1}s (tap={_tapPeriod:F1}s walk={_walkSeconds:F1}s clip={_clipSeconds:F1}s)");

            if (_dir.Length > 0)
                yield return CaptureStill("hero");

            ClipRecorder? clip = null;
            double clipStart = -1.0;
            double clipEnd = -1.0;
            if (_dir.Length > 0 && _clipSeconds > 0.0)
            {
                string clipDir = Path.Combine(_dir, "clip");
                Directory.CreateDirectory(clipDir);
                clip = new ClipRecorder(clipDir);
                clipStart = Time.realtimeSinceStartupAsDouble + Math.Max(0.0, _clipDelay);
                clipEnd = clipStart + _clipSeconds;
            }

            double obsStart = Time.realtimeSinceStartupAsDouble;
            double obsEnd = obsStart + _seconds;
            double nextTap = _tapPeriod > 0.0 ? obsStart + _tapPeriod : double.MaxValue;
            double tapRelease = -1.0;
            int maxGlobalClothSegs = 0;
            bool needMidShot = _dir.Length > 0;
            double midShotAt = obsStart + _seconds * 0.5;

            while (Time.realtimeSinceStartupAsDouble < obsEnd)
            {
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    Finish(false, "timed out during observation");
                    yield break;
                }

                double now = Time.realtimeSinceStartupAsDouble;
                if (_walkSeconds > 0.0 && now - obsStart < _walkSeconds)
                {
                    int phase = (int)((now - obsStart) / 0.8) % 2;
                    _input.Press(phase == 0 ? Key.LeftArrow : Key.RightArrow);
                }
                else if (tapRelease > 0.0 && now >= tapRelease)
                {
                    _input.Press();
                    tapRelease = -1.0;
                }
                else if (now >= nextTap)
                {
                    _input.Press(Key.Z);
                    tapRelease = now + 0.12;
                    nextTap = now + _tapPeriod;
                }
                else if (_walkSeconds > 0.0 && now - obsStart >= _walkSeconds && tapRelease < 0.0)
                {
                    _input.Press();
                }

                SampleActors(ref maxGlobalClothSegs, out string? pendingShot);

                yield return new WaitForEndOfFrame();

                double frameNow = Time.realtimeSinceStartupAsDouble;
                if (clip != null && frameNow >= clipStart && frameNow <= clipEnd)
                    clip.Frame();

                if (pendingShot != null && _dir.Length > 0)
                    SaveCurrentFrame(pendingShot);

                if (needMidShot && Time.realtimeSinceStartupAsDouble >= midShotAt)
                {
                    needMidShot = false;
                    SaveCurrentFrame("mid");
                }
            }

            _input.Press();

            if (_dir.Length > 0)
                yield return CaptureStill("end");

            if (clip != null)
            {
                yield return clip.Drain();
                Log($"clip saved {clip.Frames} frames to {Path.Combine(_dir, "clip")}");
            }

            Evaluate(maxGlobalClothSegs);
        }

        private void SampleActors(ref int maxGlobalClothSegs, out string? shotName)
        {
            shotName = null;
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            if (host == null || world == null || host.View.Current is not { } snap) return;

            var fx = Effects.EffectsRuntime.Instance;
            if (fx != null)
                maxGlobalClothSegs = Math.Max(maxGlobalClothSegs, fx.Cloth.Shown.Segments);

            for (int i = 0; i < snap.Actors.Count; i++)
            {
                var a = snap.Actors[i];
                if (!a.Drawn || !world.IsModelSwapped(a.Slot)) continue;
                var map = world.ActorRetargetMap(a.Slot);
                if (map == null) continue;

                if (!_tracks.TryGetValue(a.Slot, out var tr))
                {
                    tr = new ActorTrack(a.Slot, a.Model, world.VisualModelName(a.Slot) ?? map.HighModel, map);
                    _tracks[a.Slot] = tr;
                }

                world.ActorClothStats(a.Slot, out int clothSurf, out int clothDisp);
                if (clothSurf > tr.MaxClothSurfaces) tr.MaxClothSurfaces = clothSurf;
                if (clothDisp > tr.MaxClothDisplacements) tr.MaxClothDisplacements = clothDisp;

                if (snap.Update == tr.LastUpdate) continue;
                tr.LastUpdate = snap.Update;

                if (map.HeadLowElement < 0 || map.JawLowElement < 0 || map.JawHighElement < 0) continue;
                if (map.HeadLowElement >= a.Bones.Count || map.JawLowElement >= a.Bones.Count) continue;

                if (tr.JawTransform == null)
                    tr.JawTransform = world.ActorRawBoneTransform(a.Slot, map.JawHighElement);
                if (tr.JawTransform == null || !tr.JawTransform.gameObject.activeInHierarchy) continue;

                Matrix4x4 lowHeadW = StateView3D.GameBone(a, map.HeadLowElement);
                Matrix4x4 lowJawW = StateView3D.GameBone(a, map.JawLowElement);
                Quaternion lowRel = (lowHeadW.inverse * lowJawW).rotation;
                float lowDeg = Quaternion.Angle(map.LowJawRestLocal, lowRel);
                float highDeg = Quaternion.Angle(map.HighJawRestLocal, tr.JawTransform.localRotation);

                if (!float.IsFinite(lowDeg) || !float.IsFinite(highDeg)) continue;
                tr.LowAngles.Add(lowDeg);
                tr.HighAngles.Add(highDeg);
                if (lowDeg > tr.MaxLow) tr.MaxLow = lowDeg;
                if (highDeg > tr.MaxHigh) tr.MaxHigh = highDeg;

                if (_dir.Length > 0 && shotName == null)
                {
                    bool interesting = _expectMouth.Count == 0 || _expectMouth.Contains(tr.LowModel);
                    if (interesting && !snap.World.Fading)
                    {
                        if (!tr.CapturedClosed && lowDeg < 0.8f && (tr.CapturedOpenAngle > 0f || tr.LowAngles.Count >= 45))
                        {
                            tr.CapturedClosed = true;
                            shotName = $"closed_{tr.LowModel}";
                        }
                        else if (lowDeg >= 2.5f && lowDeg > tr.CapturedOpenAngle + 1.0f)
                        {
                            tr.CapturedOpenAngle = lowDeg;
                            shotName = $"open_{tr.LowModel}";
                        }
                    }
                }
            }
        }

        private IEnumerator RunEntryKeys(double deadline)
        {
            // Wait briefly for initial PlayerControl to come up before walking, so we only treat a
            // PlayerControl true -> false transition as a newly triggered cutscene.
            bool hadControl = false;
            double waitCtrlEnd = Time.realtimeSinceStartupAsDouble + 2.0;
            while (Time.realtimeSinceStartupAsDouble < waitCtrlEnd && Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (GameHost.Instance?.View.Current is { } c0 && c0.World.PlayerControl) { hadControl = true; break; }
                yield return null;
            }
            var steps = _entryKeys.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int si = 0; si < steps.Length; si++)
            {
                var parts = steps[si].Trim().Split(':');
                if (parts.Length == 0) continue;
                string cmd = parts[0].Trim().ToLowerInvariant();
                double dur = parts.Length >= 2 ? ParseDouble(parts[1], 1.0) : 1.0;
                var keys = ParseStepKeys(cmd);
                bool stopOnCutscene = cmd != "wait" && cmd != "z";
                Log($"entry step {si + 1}/{steps.Length}: {cmd} for {dur:F2}s (hadControl={hadControl})");
                double stepEnd = Time.realtimeSinceStartupAsDouble + dur;
                while (Time.realtimeSinceStartupAsDouble < stepEnd && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    var cur = GameHost.Instance?.View.Current;
                    if (cur != null && cur.World.PlayerControl) hadControl = true;
                    if (stopOnCutscene && hadControl && cur != null && !cur.World.PlayerControl)
                    {
                        Log($"entry step {cmd}: cutscene triggered (event={cur.World.Event}, map={cur.World.Map})");
                        _input.Press();
                        yield break;
                    }
                    _input.Press(keys);
                    yield return null;
                }
                _input.Press();
                yield return null;
            }
        }

        private static Key[] ParseStepKeys(string cmd) => cmd switch
        {
            "up" => new[] { Key.UpArrow },
            "down" => new[] { Key.DownArrow },
            "left" => new[] { Key.LeftArrow },
            "right" => new[] { Key.RightArrow },
            "upleft" => new[] { Key.UpArrow, Key.LeftArrow },
            "upright" => new[] { Key.UpArrow, Key.RightArrow },
            "downleft" => new[] { Key.DownArrow, Key.LeftArrow },
            "downright" => new[] { Key.DownArrow, Key.RightArrow },
            "z" => new[] { Key.Z },
            _ => Array.Empty<Key>(),
        };

        private void Evaluate(int maxGlobalClothSegs)
        {
            var failures = new List<string>();
            if (_tracks.Count == 0 && !_allowUnswapped)
                failures.Add("no swapped c00x->c10x actors observed");

            var seenModels = new Dictionary<string, ActorTrack>(StringComparer.OrdinalIgnoreCase);
            foreach (var tr in _tracks.Values)
            {
                double r = Pearson(tr.LowAngles, tr.HighAngles);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "actor {0}->{1} slot={2} samples={3} lowMax={4:F2}deg highMax={5:F2}deg r={6:F3} cloth={7}surf+{8}disp eyeFix={9}",
                    tr.LowModel, tr.HighModel, tr.Slot, tr.LowAngles.Count,
                    tr.MaxLow, tr.MaxHigh, r, tr.MaxClothSurfaces, tr.MaxClothDisplacements, tr.Map.EyeballRestFixes));

                if (!seenModels.TryGetValue(tr.LowModel, out var existing) || tr.MaxLow > existing.MaxLow)
                    seenModels[tr.LowModel] = tr;

                // Any swapped actor whose low model spoke (>= 1.5 deg) must move its high jaw coherently.
                if (tr.MaxLow >= 1.5f)
                {
                    if (tr.MaxHigh < 1.0f)
                        failures.Add($"{tr.LowModel}->{tr.HighModel}: low jaw moved {tr.MaxLow:F2}deg but high jaw stayed at {tr.MaxHigh:F2}deg");
                    else if (double.IsNaN(r) || r < 0.85)
                        failures.Add($"{tr.LowModel}->{tr.HighModel}: jaw correlation r={r:F3} < 0.85 (lowMax={tr.MaxLow:F2}, highMax={tr.MaxHigh:F2})");
                }
            }

            foreach (string wanted in _expectMouth)
            {
                if (!seenModels.TryGetValue(wanted, out var tr))
                {
                    failures.Add($"expected speaking model {wanted} was not swapped/observed");
                    continue;
                }
                if (tr.MaxLow < 1.5f)
                    failures.Add($"expected speaking model {wanted} never moved its low jaw (lowMax={tr.MaxLow:F2}deg)");
            }

            foreach (string wanted in _expectCloth)
            {
                if (!seenModels.TryGetValue(wanted, out var tr))
                {
                    failures.Add($"expected cloth model {wanted} was not swapped/observed");
                    continue;
                }
                if (tr.MaxClothSurfaces + tr.MaxClothDisplacements <= 0)
                    failures.Add($"expected live cloth on {wanted}->{tr.HighModel} but 0 surfaces/displacements were active (globalSegs={maxGlobalClothSegs})");
            }

            Log($"summary: swapped={_tracks.Count}, globalClothSegs={maxGlobalClothSegs}, failures={failures.Count}");
            Finish(failures.Count == 0, failures.Count == 0
                ? $"verified {_tracks.Count} swapped actor(s), globalClothSegs={maxGlobalClothSegs}"
                : string.Join("; ", failures));
        }

        private static double Pearson(List<float> xs, List<float> ys)
        {
            int n = Math.Min(xs.Count, ys.Count);
            if (n < 3) return double.NaN;
            double mx = 0, my = 0;
            for (int i = 0; i < n; i++) { mx += xs[i]; my += ys[i]; }
            mx /= n; my /= n;
            double sxx = 0, syy = 0, sxy = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = xs[i] - mx, dy = ys[i] - my;
                sxx += dx * dx; syy += dy * dy; sxy += dx * dy;
            }
            if (sxx < 1e-8 || syy < 1e-8) return double.NaN;
            return sxy / Math.Sqrt(sxx * syy);
        }

        private IEnumerator CaptureStill(string name)
        {
            yield return new WaitForEndOfFrame();
            SaveCurrentFrame(name);
        }

        private void SaveCurrentFrame(string name)
        {
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                File.WriteAllBytes(Path.Combine(_dir, name + ".png"), shot.EncodeToPNG());
            }
            finally
            {
                Destroy(shot);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-hd-faces: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.0f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private static void Log(string msg) => Debug.Log("ffx selftest hd-faces: " + msg);

        private static double ParseDouble(string? s, double fallback) =>
            !string.IsNullOrEmpty(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static void ParseList(string? s, HashSet<string> into)
        {
            if (string.IsNullOrEmpty(s)) return;
            foreach (var p in s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                into.Add(p.Trim());
        }

        private sealed class ClipRecorder
        {
            private readonly string _dir;
            private int _frame, _pending;
            public int Frames => _frame;
            public ClipRecorder(string dir) { _dir = dir; }

            public void Frame()
            {
                if (_pending > 24) return;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, $"{_frame++:0000}.jpg");
                System.Threading.Interlocked.Increment(ref _pending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }

            public IEnumerator Drain()
            {
                double end = Time.realtimeSinceStartupAsDouble + 15.0;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < end) yield return null;
            }
        }
    }
}
