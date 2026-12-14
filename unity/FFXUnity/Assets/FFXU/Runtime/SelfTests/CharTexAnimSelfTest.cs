// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B324, cid-tears): live self-test for character texture animation overlays (Cid crying in hiku08 and general room census).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B324 (<c>cid-tears</c>): drives the Cid &amp; Yuna cutscene in <c>hiku08</c> (from save 470 via
    /// <c>--loadpack=</c>) or any room (<c>--devsave=N</c>), verifies live character texture animations
    /// (<see cref="CharacterTextureAnimations"/>), and captures aligned Remastered + Classic (+ close-up) screenshots.
    /// <list type="bullet">
    /// <item><c>--selftest-char-texanim</c>: enables this check.</item>
    /// <item><c>--char-texanim-shots=DIR</c>: directory for before/after PNGs.</item>
    /// <item><c>--char-texanim-speed=N</c>: playback speed in target room (default 1, supports 1..4).</item>
    /// <item><c>--char-texanim-capture-frame=F</c>: exact event frame to capture (for A/B <c>--no-char-texanim</c> matching).</item>
    /// <item><c>--char-texanim-end-frame=F</c>: stop after reaching this event frame in <c>hiku08</c> (default 5200).</item>
    /// <item><c>--char-texanim-tag=TAG</c>: filename prefix tag (default <c>after</c>, or <c>before</c> when <c>--no-char-texanim</c>).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(217)]
    internal sealed class CharTexAnimSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c;
        private static readonly int[] Directions = { 0xc8, 0xcd, 0xd0, 0xcb };

        private string? _shotDir;
        private string _tag = "after";
        private double _speed = 1.0;
        private int _captureFrame = -1;
        private int _endFrame = 5200;
        private double _censusSeconds;
        private double _censusStarted = -1;
        private double _benchSeconds;
        private bool _benchStarted;
        private string? _shotModel;
        private bool _shotModelCaptured;
        private bool _overlaysHidden;
        private double _started;
        private double _lastProgressAt;
        private uint _lastUpdate;
        private int _lastEventFrame = -1;
        private bool _done, _busy;
        private bool _inHiku08;
        private bool _capturedMain, _capturedSecondary;
        private double _nextTapAt;
        private uint _lastTapUpdate;
        private int _walkDir = -1;
        private double _walkDirSince;
        private int _walkCycle;

        private readonly Dictionary<ushort, string> _lastLogged = new();
        private readonly HashSet<int> _cidTexIndices = new();
        private readonly HashSet<string> _ctaModelsSeen = new(StringComparer.OrdinalIgnoreCase);
        private int _cidTransitions;
        private int _totalTransitions;
        private int _cidMaxTex = -1;
        private int _cidCryingFrame = -1;
        private int _capturedCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-char-texanim") || GameHost.Instance == null) return;
            var go = new GameObject("CharTexAnim check");
            DontDestroyOnLoad(go);
            go.AddComponent<CharTexAnimSelfTest>();
        }

        private void Awake()
        {
            var dir = GameSettings.Arg("char-texanim-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            if (_shotDir != null) Directory.CreateDirectory(_shotDir);

            _tag = GameSettings.Arg("char-texanim-tag") ?? (CharacterTextureAnimations.Disabled ? "before" : "after");
            if (double.TryParse(GameSettings.Arg("char-texanim-speed") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out double spd) && spd >= 0.5 && spd <= 8.0)
                _speed = spd;
            if (double.TryParse(GameSettings.Arg("char-texanim-census-sec") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out double cs) && cs > 0)
                _censusSeconds = cs;
            if (double.TryParse(GameSettings.Arg("char-texanim-bench-sec") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out double bs) && bs > 0)
                _benchSeconds = bs;
            _shotModel = GameSettings.Arg("char-texanim-shot-model");
            _captureFrame = GameSettings.Int("char-texanim-capture-frame", -1);
            _endFrame = GameSettings.Int("char-texanim-end-frame", 5200);
            _started = _lastProgressAt = Time.realtimeSinceStartupAsDouble;
        }

        private void ReleaseWalk(Interop.FfxGame? game)
        {
            if (_walkDir >= 0 && game != null)
                game.ScanInput(Directions[_walkDir], false);
            _walkDir = -1;
        }

        private void LateUpdate()
        {
            if (_done || _busy || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }

            double now = Time.realtimeSinceStartupAsDouble;
            int timeout = GameSettings.Int("selftest-timeout", 300);
            if (now - _started > timeout)
            {
                Finish(false, $"timed out (inHiku08={_inHiku08}, eventFrame={_lastEventFrame}, cidTex=[{string.Join(",", _cidTexIndices)}], ctaModels={_ctaModelsSeen.Count})");
                return;
            }

            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;

            if (!_overlaysHidden)
            {
                HideOverlays();
                _overlaysHidden = true;
            }

            int eventFrame = (int)s.World.EventFrame;
            if (s.Update != _lastUpdate || eventFrame != _lastEventFrame)
            {
                _lastUpdate = s.Update;
                _lastEventFrame = eventFrame;
                _lastProgressAt = now;
            }
            else if (now - _lastProgressAt > 15.0)
            {
                Finish(false, $"stalled >15s at level={s.World.Level} eventFrame={eventFrame} update={s.Update}");
                return;
            }

            string level = s.World.Level ?? "";

            // Cost benchmark mode (--char-texanim-bench-sec=S): uncapped mainWork / render / gpu / AllocCounter in current room (or hiku08 if save 470).
            if (_benchSeconds > 0 && (level.IndexOf("hiku08", StringComparison.OrdinalIgnoreCase) >= 0 || (level.Length > 0 && level.IndexOf("titl", StringComparison.OrdinalIgnoreCase) < 0 && level.IndexOf("zkrn", StringComparison.OrdinalIgnoreCase) < 0)))
            {
                ReleaseWalk(game);
                if (world.ModelsPending != 0 || world.CharTexAnim.Loading) return;
                if (!_benchStarted)
                {
                    _benchStarted = true;
                    StartCoroutine(RunBench(host, world, level, _benchSeconds));
                }
                return;
            }

            // General room census mode (--char-texanim-census-sec=S): observe CTA in the loaded room in both looks.
            if (_censusSeconds > 0)
            {
                if (level.Length == 0 || level.IndexOf("titl", StringComparison.OrdinalIgnoreCase) >= 0 || world.ModelsPending != 0)
                    return;
                if (_censusStarted < 0)
                {
                    _censusStarted = now;
                    Debug.Log($"ffx selftest char-texanim: census start in {level} (event={s.World.Event}, story={s.World.Story}, actors={s.Actors.Count})");
                }
                if (Math.Abs(game.Speed - _speed) > 0.05) game.SetSpeed(_speed);
                // Switch to Classic halfway through to prove both looks draw cleanly.
                bool wantClassic = (now - _censusStarted) >= _censusSeconds * 0.5;
                if (LiveLook.Classic != wantClassic) LiveLook.Set(wantClassic, "char-texanim-selftest");
                ObserveActors(s, world, eventFrame, out _, out _, out _, out _);
                if (!string.IsNullOrEmpty(_shotModel) && !_shotModelCaptured && !world.CharTexAnim.Loading)
                {
                    for (int i = 0; i < s.Actors.Count; i++)
                    {
                        var a = s.Actors[i];
                        if (string.Equals(a.Model, _shotModel, StringComparison.OrdinalIgnoreCase)
                            && world.CharTexAnim.TryGetSlotSummary(a.Slot, out int mt, out _, out _)
                            && (mt >= 1 || (now - _censusStarted) >= 2.0))
                        {
                            _shotModelCaptured = true;
                            StartCoroutine(CaptureCharacterCloseUps(host, world, a.Slot, _shotModel!, eventFrame, $"tex{mt}"));
                            return;
                        }
                    }
                }
                if (now - _censusStarted >= _censusSeconds)
                    Finish(true, $"census in {level}: transitions={_totalTransitions}; ctaModels=[{string.Join(",", _ctaModelsSeen)}]; shots={_capturedCount}");
                return;
            }

            bool isHiku08 = level.IndexOf("hiku08", StringComparison.OrdinalIgnoreCase) >= 0;

            // Fast-forward and walk through zkrn06 / pre-cutscene FMVs (SNS_jp, SWA_jp) before hiku08.
            if (!isHiku08)
            {
                if (_inHiku08)
                {
                    ReleaseWalk(game);
                    EvaluateAndFinish("left hiku08");
                    return;
                }
                if (Math.Abs(game.Speed - 4.0) > 0.05) game.SetSpeed(4.0);
                if (level.IndexOf("zkrn", StringComparison.OrdinalIgnoreCase) >= 0 && s.World.PlayerControl)
                {
                    // Cycle walk directions (up/right/down/left, 2.5s each) + Confirm tap until the scene triggers.
                    if (_walkDir < 0 || now - _walkDirSince >= 2.5)
                    {
                        if (_walkDir >= 0) game.ScanInput(Directions[_walkDir], false);
                        _walkDir = (_walkDir + 1) % Directions.Length;
                        if (_walkDir == 0) _walkCycle++;
                        if (_walkCycle > 3)
                        {
                            ReleaseWalk(game);
                            Finish(false, $"walked 3 full cycles in {level} without triggering cutscene");
                            return;
                        }
                        _walkDirSince = now;
                        game.ScanInput(Directions[_walkDir], true);
                    }
                    if (now >= _nextTapAt && unchecked(s.Update - _lastTapUpdate) >= 8)
                    {
                        if (SelfTestInput.TapIfIdle(host, Confirm, 2))
                        {
                            _lastTapUpdate = s.Update;
                            _nextTapAt = now + 0.35;
                        }
                    }
                }
                else
                {
                    ReleaseWalk(game);
                    if (!s.World.PlayerControl && s.Messages.Count > 0 && now >= _nextTapAt && unchecked(s.Update - _lastTapUpdate) >= 8)
                    {
                        if (SelfTestInput.TapIfIdle(host, Confirm, 2))
                        {
                            _lastTapUpdate = s.Update;
                            _nextTapAt = now + 0.35;
                        }
                    }
                }
                return;
            }

            ReleaseWalk(game);
            if (!_inHiku08)
            {
                _inHiku08 = true;
                Debug.Log($"ffx selftest char-texanim: entered {level} (event={s.World.Event}, story={s.World.Story}, frame={eventFrame}, speed={_speed:0.##}, disabled={CharacterTextureAnimations.Disabled})");
            }
            if (Math.Abs(game.Speed - _speed) > 0.05) game.SetSpeed(_speed);

            // Inspect all live actors for CTA activity.
            var cta = world.CharTexAnim;
            ObserveActors(s, world, eventFrame, out ushort cidSlot, out bool cidFound, out bool cidHasCta, out int cidMaxTexNow);

            // Capture logic:
            // 1) Explicit --char-texanim-capture-frame=F (used for matched BEFORE run with --no-char-texanim).
            // 2) Auto capture in AFTER run when Cid first hits crying expression (tex >= 6) AND again at a second crying frame if >150 frames later.
            if (cidFound && world.ModelsPending == 0 && !cta.Loading)
            {
                if (_captureFrame >= 0)
                {
                    if (!_capturedMain && eventFrame >= _captureFrame)
                    {
                        _capturedMain = true;
                        StartCoroutine(CaptureMoment(host, world, cidSlot, eventFrame, "main"));
                        return;
                    }
                }
                else if (!CharacterTextureAnimations.Disabled && cidHasCta)
                {
                    if (!_capturedMain && cidMaxTexNow >= 6 && eventFrame >= 100)
                    {
                        _capturedMain = true;
                        StartCoroutine(CaptureMoment(host, world, cidSlot, eventFrame, "cry1"));
                        return;
                    }
                    if (_capturedMain && !_capturedSecondary && cidMaxTexNow >= 6 && IsCidFacingCamera(world, cidSlot))
                    {
                        _capturedSecondary = true;
                        StartCoroutine(CaptureMoment(host, world, cidSlot, eventFrame, "crycam"));
                        return;
                    }
                }
            }

            // Advance dialogue politely while in cutscene so we reach Cid's crying lines without getting stuck on a text box.
            if (!s.World.PlayerControl && s.Messages.Count > 0 && now >= _nextTapAt && unchecked(s.Update - _lastTapUpdate) >= 12)
            {
                if (SelfTestInput.TapIfIdle(host, Confirm, 2))
                {
                    _lastTapUpdate = s.Update;
                    _nextTapAt = now + 0.45;
                }
            }

            if (!string.IsNullOrEmpty(_shotModel) && !_shotModelCaptured && world.ModelsPending == 0 && !cta.Loading)
            {
                for (int i = 0; i < s.Actors.Count; i++)
                {
                    var a = s.Actors[i];
                    if (string.Equals(a.Model, _shotModel, StringComparison.OrdinalIgnoreCase)
                        && cta.TryGetSlotSummary(a.Slot, out int mt, out _, out _)
                        && mt >= 1 && eventFrame >= 100)
                    {
                        _shotModelCaptured = true;
                        StartCoroutine(CaptureCharacterCloseUps(host, world, a.Slot, _shotModel!, eventFrame, $"tex{mt}"));
                        return;
                    }
                }
            }

            // Finish once we pass _endFrame (or captured our matched before-frame) or control returns to the player.
            if ((_captureFrame >= 0 && _capturedMain)
                || eventFrame >= _endFrame
                || (s.World.PlayerControl && eventFrame > 200))
            {
                EvaluateAndFinish($"reached eventFrame={eventFrame} control={s.World.PlayerControl}");
            }
        }

        private void ObserveActors(
            Snapshot s,
            StateView3D world,
            int eventFrame,
            out ushort cidSlot,
            out bool cidFound,
            out bool cidHasCta,
            out int cidMaxTexNow)
        {
            cidSlot = 0;
            cidFound = false;
            cidHasCta = false;
            cidMaxTexNow = -1;
            var cta = world.CharTexAnim;
            var actors = s.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                string model = a.Model ?? "";
                bool isCid = string.Equals(model, "n257", StringComparison.OrdinalIgnoreCase);
                if (isCid) { cidSlot = a.Slot; cidFound = true; }

                if (cta.TryGetSlotSummary(a.Slot, out int maxTex, out int layers, out bool uvMode))
                {
                    _ctaModelsSeen.Add(model);
                    string desc = cta.DescribeSlot(a.Slot);
                    if (!_lastLogged.TryGetValue(a.Slot, out var prev) || prev != desc)
                    {
                        _lastLogged[a.Slot] = desc;
                        _totalTransitions++;
                        Debug.Log($"ffx selftest char-texanim: ef={eventFrame} upd={s.Update} slot={a.Slot} model={model} mot={a.Motion} mf={a.MotionFrame:F1} -> {desc}");
                        if (isCid) _cidTransitions++;
                    }
                    if (isCid)
                    {
                        cidHasCta = true;
                        cidMaxTexNow = maxTex;
                        _cidTexIndices.Add(maxTex);
                        if (maxTex > _cidMaxTex) _cidMaxTex = maxTex;
                        if (maxTex >= 6 && _cidCryingFrame < 0) _cidCryingFrame = eventFrame;
                    }
                }
            }
        }

        private IEnumerator CaptureMoment(GameHost host, StateView3D world, ushort cidSlot, int eventFrame, string label)
        {
            _busy = true;
            var game = host.Game;
            bool wasPaused = game?.IsPaused ?? false;
            game?.SetPaused(true);

            Debug.Log($"ffx selftest char-texanim: capturing moment '{label}' at ef={eventFrame} cidSlot={cidSlot} cta={world.CharTexAnim.DescribeSlot(cidSlot)}");

            // 1. Remastered game camera
            LiveLook.Set(false, "char-texanim-selftest");
            world.CloseUp = null;
            for (int i = 0; i < 4; i++) yield return null;
            yield return SaveShot($"cid-{_tag}-{label}-remastered-f{eventFrame}.png");

            // 2. Classic game camera (same paused frame)
            LiveLook.Set(true, "char-texanim-selftest");
            world.CloseUp = null;
            for (int i = 0; i < 5; i++) yield return null;
            yield return SaveShot($"cid-{_tag}-{label}-classic-f{eventFrame}.png");

            // 3. Remastered close-up on Cid's face
            LiveLook.Set(false, "char-texanim-selftest");
            SetFaceCloseUp(world, cidSlot);
            for (int i = 0; i < 4; i++) yield return null;
            yield return SaveShot($"cid-{_tag}-{label}-closeup-remastered-f{eventFrame}.png");

            // 4. Classic close-up on Cid's face
            LiveLook.Set(true, "char-texanim-selftest");
            SetFaceCloseUp(world, cidSlot);
            for (int i = 0; i < 5; i++) yield return null;
            yield return SaveShot($"cid-{_tag}-{label}-closeup-classic-f{eventFrame}.png");

            // Restore camera, look, and pause state
            world.CloseUp = null;
            LiveLook.Set(false, "char-texanim-selftest");
            for (int i = 0; i < 2; i++) yield return null;
            if (!wasPaused) game?.SetPaused(false);
            _lastProgressAt = Time.realtimeSinceStartupAsDouble;
            _busy = false;
        }

        private IEnumerator CaptureCharacterCloseUps(GameHost host, StateView3D world, ushort slot, string model, int eventFrame, string label)
        {
            _busy = true;
            var game = host.Game;
            bool wasPaused = game?.IsPaused ?? false;
            game?.SetPaused(true);

            Debug.Log($"ffx selftest char-texanim: capturing {model} '{label}' at ef={eventFrame} slot={slot} cta={world.CharTexAnim.DescribeSlot(slot)}");

            LiveLook.Set(false, "char-texanim-selftest");
            SetFaceCloseUp(world, slot);
            for (int i = 0; i < 4; i++) yield return null;
            yield return SaveShot($"{model}-{_tag}-{label}-closeup-remastered-f{eventFrame}.png");

            LiveLook.Set(true, "char-texanim-selftest");
            SetFaceCloseUp(world, slot);
            for (int i = 0; i < 5; i++) yield return null;
            yield return SaveShot($"{model}-{_tag}-{label}-closeup-classic-f{eventFrame}.png");

            world.CloseUp = null;
            LiveLook.Set(false, "char-texanim-selftest");
            for (int i = 0; i < 2; i++) yield return null;
            if (!wasPaused) game?.SetPaused(false);
            _lastProgressAt = Time.realtimeSinceStartupAsDouble;
            _busy = false;
        }

        private static ProfilerRecorder TryRecorder(string name)
        {
            foreach (var cat in new[] { ProfilerCategory.Internal, ProfilerCategory.Render })
            {
                var r = ProfilerRecorder.StartNew(cat, name, 1);
                if (r.Valid) return r;
                r.Dispose();
            }
            return default;
        }

        private static double RecorderMs(ProfilerRecorder r) =>
            r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1.0;

        private static string StatMs(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            for (int i = 0; i < v.Count; i++) sum += v[i];
            double mean = sum / v.Count;
            double p95 = v[Math.Min(v.Count - 1, (int)(v.Count * 0.95))];
            return $"mean={mean:F3}ms p95={p95:F3}ms (n={v.Count})";
        }

        private IEnumerator RunBench(GameHost host, StateView3D world, string level, double seconds)
        {
            _busy = true;
            var game = host.Game;
            if (game != null && Math.Abs(game.Speed - _speed) > 0.05) game.SetSpeed(_speed);
            LiveLook.Set(false, "char-texanim-selftest");
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var main = TryRecorder("CPU Main Thread Frame Time");
            var wait = TryRecorder("CPU Main Thread Present Wait Time");
            var gfxWait = TryRecorder("Gfx.WaitForPresentOnGfxThread");
            var render = TryRecorder("CPU Render Thread Frame Time");
            var gpu = TryRecorder("GPU Frame Time");
            try
            {
                // Warmup 2 seconds so caches/pipelines settle.
                double warmEnd = Time.realtimeSinceStartupAsDouble + 2.0;
                while (Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;

                var gap = new List<double>(4096);
                var work = new List<double>(4096);
                var renderMs = new List<double>(4096);
                var gpuMs = new List<double>(4096);
                bool allocOk = AllocCounter.Available;
                long allocStart = AllocCounter.TotalBytes();
                int activeCtaSlots = 0;

                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    double m = RecorderMs(main);
                    if (m > 0) work.Add(Math.Max(0.0, m - Math.Max(Math.Max(RecorderMs(wait), 0.0), Math.Max(RecorderMs(gfxWait), 0.0))));
                    double r = RecorderMs(render);
                    if (r > 0) renderMs.Add(r);
                    double g = RecorderMs(gpu);
                    if (g > 0) gpuMs.Add(g);
                    if (world.CharTexAnim.ActiveSlotCount > activeCtaSlots)
                        activeCtaSlots = world.CharTexAnim.ActiveSlotCount;
                }
                long allocTotal = allocOk ? AllocCounter.Since(allocStart) : -1;
                string allocStr = allocOk && allocTotal >= 0 && gap.Count > 0
                    ? $"{allocTotal / (double)gap.Count:F1} B/frame ({allocTotal} B total)"
                    : AllocCounter.NotMeasurable;
                string summary = $"bench in {level} ({seconds:F1}s uncapped, cta={(CharacterTextureAnimations.Disabled ? "off" : "on")}, maxActiveSlots={activeCtaSlots}, frames={gap.Count}): "
                    + $"mainWork {StatMs(work)}; render {StatMs(renderMs)}; gpu {StatMs(gpuMs)}; gap {StatMs(gap)}; alloc {allocStr}";
                Finish(true, summary);
            }
            finally
            {
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                _busy = false;
            }
        }

        private IEnumerator SaveShot(string filename)
        {
            yield return new WaitForEndOfFrame();
            if (_shotDir != null)
            {
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    var path = Path.Combine(_shotDir, filename);
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    UnityEngine.Object.Destroy(tex);
                    _capturedCount++;
                    Debug.Log($"ffx selftest char-texanim: saved {path}");
                }
            }
        }

        private static bool IsCidFacingCamera(StateView3D world, ushort slot)
        {
            var cam = UnityEngine.Camera.main;
            var root = world.ActorRoot(slot);
            if (cam == null || root == null) return false;
            Vector3 head = root.position + Vector3.up * 14f;
            if (world.ActorModel(slot) is { } model)
            {
                Bounds bounds = default;
                bool any = false;
                for (int i = 0; i < model.Parts.Count; i++)
                {
                    var r = model.Parts[i].Renderer;
                    if (r == null || !r.enabled) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (any && bounds.size.y > 0.1f)
                    head = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.85f, bounds.center.z);
            }
            Vector3 vp = cam.WorldToViewportPoint(head);
            if (vp.z <= 2f || vp.z > 80f || vp.x < 0.15f || vp.x > 0.85f || vp.y < 0.15f || vp.y > 0.85f)
                return false;
            Vector3 toCam = (cam.transform.position - head).normalized;
            Vector3 front = -root.forward;
            front.y = 0f;
            if (front.sqrMagnitude < 1e-3f) return false;
            front.Normalize();
            return Vector3.Dot(front, toCam) > 0.35f;
        }

        private static void SetFaceCloseUp(StateView3D world, ushort slot)
        {
            var root = world.ActorRoot(slot);
            if (root == null) return;
            Vector3 head = root.position + Vector3.up * 13.5f;
            float dist = 9.5f;
            if (world.ActorModel(slot) is { } model)
            {
                Bounds bounds = default;
                bool any = false;
                for (int i = 0; i < model.Parts.Count; i++)
                {
                    var r = model.Parts[i].Renderer;
                    if (r == null || !r.enabled) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (any && bounds.size.y > 0.1f)
                {
                    head = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.85f, bounds.center.z);
                    dist = Mathf.Clamp(bounds.size.y * 0.48f, 6.5f, 16f);
                }
            }
            // Character front is -root.forward in FFXU.
            Vector3 front = -root.forward;
            front.y = 0f;
            if (front.sqrMagnitude < 1e-3f) front = Vector3.forward;
            front.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, front).normalized;
            Vector3 dir = (front * 0.94f + side * 0.34f).normalized;
            world.CloseUp = (head + dir * dist + Vector3.up * (dist * 0.05f), head);
            world.CloseUpFov = 28f;
        }

        private void EvaluateAndFinish(string reason)
        {
            var sortedTex = new List<int>(_cidTexIndices);
            sortedTex.Sort();
            string summary = $"{reason}; speed={_speed:0.##}x; disabled={CharacterTextureAnimations.Disabled}; cidTransitions={_cidTransitions}; cidMaxTex={_cidMaxTex}; cidCryFrame={_cidCryingFrame}; cidTex=[{string.Join(",", sortedTex)}]; ctaModels=[{string.Join(",", _ctaModelsSeen)}]; shots={_capturedCount}";
            bool ok = CharacterTextureAnimations.Disabled
                ? (_captureFrame < 0 || _capturedMain)
                : (_cidTransitions > 0 && _cidMaxTex >= 2);
            Finish(ok, summary);
        }

        private static void HideOverlays()
        {
            foreach (var o in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (GameHost.Instance?.Game is { } g)
            {
                ReleaseWalk(g);
                g.SetPaused(false);
                g.SetSpeed(1.0);
            }
            if (StateView3D.Instance is { } world) world.CloseUp = null;
            LiveLook.Set(false, "char-texanim-selftest");
            Debug.Log($"ffx selftest char-texanim: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
