// FFXU (lane B59, intro-fire): self-test, still/60fps clip capture, and exclusive GPU cost benchmark
// for the opening black fade + credits, sped-up fire smoothness, Remastered fire look, and opening pyreflies.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class IntroFireSelfTest : MonoBehaviour
    {
        private const int CampfireMap = 0x15d;
        private const int TitleMap = 0x17;
        private const int ConfirmKey = 0x1c;
        private const int UpKey = 0xc8;
        private const int StartKey = 0x30;

        private string? _outDir;
        private string? _clipMode;
        private string? _benchFile;
        private string? _pyreflyBenchFile;
        private string? _dumpCardsFile;
        private bool _logoProbe;
        private bool _done;

        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _queue =
            new ConcurrentQueue<(string, byte[], int, int)>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        private Thread? _encoder;
        private volatile bool _stop;
        private int _pending;
        private readonly PyreflyCardTracker.TrackedSnapshot[] _snapBuf = new PyreflyCardTracker.TrackedSnapshot[PyreflyCardTracker.MaxTracked];
        private readonly PyreflyCardTracker.ObservedCard[] _cardBuf = new PyreflyCardTracker.ObservedCard[PyreflyCardTracker.MaxObserved];
        private readonly PyreflyCardTracker _scratchExtractor = new PyreflyCardTracker();

        internal static void Install(FireRuntime runtime)
        {
            string? dir = GameSettings.Arg("selftest-intro-fire");
            string? bench = GameSettings.Arg("intro-fire-bench");
            string? pyreflyBench = GameSettings.Arg("intro-pyrefly-bench");
            string? dumpCards = GameSettings.Arg("intro-dump-cards");
            bool logo = GameSettings.Flag("intro-logo-probe");
            if (string.IsNullOrEmpty(dir) && string.IsNullOrEmpty(bench) && string.IsNullOrEmpty(pyreflyBench) && string.IsNullOrEmpty(dumpCards) && !logo) return;
            var test = runtime.gameObject.AddComponent<IntroFireSelfTest>();
            test._outDir = string.IsNullOrEmpty(dir) ? null : Path.GetFullPath(Path.Combine(Paths.Data, dir));
            test._clipMode = GameSettings.Arg("intro-clip-mode");
            test._benchFile = string.IsNullOrEmpty(bench) ? null : Path.GetFullPath(Path.Combine(Paths.Data, bench));
            test._pyreflyBenchFile = string.IsNullOrEmpty(pyreflyBench) ? null : Path.GetFullPath(Path.Combine(Paths.Data, pyreflyBench));
            test._dumpCardsFile = string.IsNullOrEmpty(dumpCards) ? null : Path.GetFullPath(Path.Combine(Paths.Data, dumpCards));
            test._logoProbe = logo;
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy()
        {
            _stop = true;
            _wake.Set();
        }

        private static void HideHudOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        internal static bool CampfireInFrame(FireRuntime fireRt, out Vector3 vp)
        {
            vp = default;
            var cam = StateView3D.ClassicCamera;
            if (cam == null) return false;
            Vector3 at;
            if (fireRt.Fire != null && fireRt.Fire.TryGetCampfire(out var measured))
                at = measured + Vector3.up * 5f;
            else
                at = new Vector3(-5.5f, 5.5f, 22f);
            vp = cam.WorldToViewportPoint(at);
            return vp.z > 5f && vp.z < 180f && vp.x > 0.15f && vp.x < 0.85f && vp.y > 0.10f && vp.y < 0.85f;
        }

        /// <summary>
        /// Advances from loopdemo (0x15d) -> Title (0x17) -> New Game -> znkd0600 (0x15d, party around the campfire).
        /// Matches MediaSelfTest.FromTitle without touching any save file.
        /// </summary>
        internal static IEnumerator EnterNewGameCampfire(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            bool leftInitial = false;
            bool sawTitle = false;
            double nextTap = 0;
            int heldKey = 0;
            double releaseAt = 0;

            try
            {
                while (!late())
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (heldKey != 0 && now >= releaseAt)
                    {
                        host.Game!.ScanInput(heldKey, false);
                        heldKey = 0;
                    }
                    var s = host.View.Current;
                    var w = StateView3D.Instance;
                    if (s == null) { yield return null; continue; }

                    if (s.World.Level != "/map/znkd/znkd06/") leftInitial = true;
                    if (s.World.Map == TitleMap || s.World.Level.Contains("/titl/")) sawTitle = true;

                    // Once back on /map/znkd/znkd06/ after New Game selection (znkd0600, map 132 / 0x84),
                    // stop tapping and wait for the campfire to come into frame.
                    if (leftInitial && sawTitle && s.World.Level == "/map/znkd/znkd06/" && !s.World.MapChange
                        && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                    {
                        if (heldKey != 0) { host.Game!.ScanInput(heldKey, false); heldKey = 0; }
                        Debug.Log($"ffxu intro-fire: reached New Game {s.World.Level} (map={s.World.Map}) at ef={s.World.EventFrame}, waiting for campfire in frame");
                        break;
                    }

                    if (now >= nextTap && heldKey == 0)
                    {
                        if (!leftInitial && s.World.Level == "/map/znkd/znkd06/")
                            heldKey = StartKey;
                        else if (s.World.Map == TitleMap && UI.Ui.Instance?.Messages.TitleChoices is { Cursor: >= 0 } title)
                            heldKey = title.Cursor == 0 ? ConfirmKey : UpKey;
                        else
                            heldKey = ConfirmKey;
                        host.Game!.ScanInput(heldKey, true);
                        releaseAt = now + 0.18;
                        nextTap = now + 0.55;
                    }
                    yield return null;
                }
            }
            finally
            {
                if (heldKey != 0) host.Game?.ScanInput(heldKey, false);
            }

            if (late()) yield break;

            // Wait until the black fade clears and the campfire is clearly framed in front of the camera.
            double logAt = 0;
            while (!late())
            {
                var s = host.View.Current!;
                bool clear = effects.Fade.OverlayBlackAlpha <= 0.02f && !effects.Filter.Visible && !effects.Fade.Visible;
                bool inFrame = CampfireInFrame(fireRt, out var vp);
                if (Time.realtimeSinceStartupAsDouble >= logAt)
                {
                    logAt = Time.realtimeSinceStartupAsDouble + 2.0;
                    Debug.Log($"ffxu intro-fire: waiting campfire map={s.World.Map} ef={s.World.EventFrame} clear={clear} ui2dA={effects.Fade.OverlayBlackAlpha:F2} filt={effects.Filter.Visible} active={fireRt.Fire?.ActiveFires} inFrame={inFrame} vp=({vp.x:F2},{vp.y:F2},d={vp.z:F1})");
                }
                if (clear && s.World.EventFrame >= 60 && inFrame)
                {
                    Debug.Log($"ffxu intro-fire: campfire in frame at map={s.World.Map} ef={s.World.EventFrame} vp=({vp.x:F2},{vp.y:F2},d={vp.z:F1})");
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 220);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            while (!Late() && (GameHost.Instance is not { Started: true } h || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Late()) { Finish(false, "game never started"); yield break; }

            HideHudOverlays();
            if (_outDir != null) Directory.CreateDirectory(_outDir);

            // Wait for initial map 0x15d (loopdemo) to load and settle.
            while (!Late())
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Map == CampfireMap && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                    break;
                yield return null;
            }
            if (Late()) { Finish(false, $"never reached map 0x15d (at map {host.View.Current?.World.Map})"); yield break; }

            var effects = EffectsRuntime.Instance;
            var fireRt = FireRuntime.Instance;
            if (effects == null || fireRt == null) { Finish(false, "EffectsRuntime or FireRuntime missing"); yield break; }

            // Mode A: Exclusive GPU cost benchmark on the New Game campfire scene (fire + party in view).
            if (!string.IsNullOrEmpty(_benchFile))
            {
                yield return EnterNewGameCampfire(host, effects, fireRt, Late);
                if (Late()) { Finish(false, "never reached New Game campfire for benchmark"); yield break; }
                yield return RunBench(host, fireRt);
                Finish(true, $"bench written to {_benchFile}");
                yield break;
            }

            // Mode A2: Exclusive unpaused GPU cost benchmark for opening pyreflies (classic vs remastered).
            if (!string.IsNullOrEmpty(_pyreflyBenchFile))
            {
                yield return RunPyreflyBench(host, effects, fireRt, Late);
                if (Late()) { Finish(false, "timed out during pyrefly benchmark"); yield break; }
                Finish(true, $"pyrefly bench written to {_pyreflyBenchFile}");
                yield break;
            }

            // Mode B: 60 fps clip capture (fire x1/x2 on New Game campfire, or opening pyreflies on loopdemo/campfire).
            if (!string.IsNullOrEmpty(_clipMode))
            {
                _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "intro-fire clip encoder" };
                _encoder.Start();
                if (_clipMode == "fire")
                    yield return CaptureFireClips(host, effects, fireRt, Late);
                else if (_clipMode == "pyreflies")
                    yield return CapturePyrefliesClip(host, effects, fireRt, Late);
                else
                {
                    Finish(false, $"unknown --intro-clip-mode={_clipMode}");
                    yield break;
                }
                double drainEnd = Time.realtimeSinceStartupAsDouble + 60.0;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
                Finish(true, $"clip mode {_clipMode} complete in {_outDir}");
                yield break;
            }

            // Mode B2: Standalone card capture dump (when --intro-dump-cards is given without clip mode).
            if (!string.IsNullOrEmpty(_dumpCardsFile))
            {
                yield return DumpCardsStandalone(host, effects, fireRt, Late);
                if (Late()) { Finish(false, "timed out dumping opening pyrefly cards"); yield break; }
                Finish(true, $"card dump written to {_dumpCardsFile}");
                yield break;
            }

            // Mode D (lane B395): log the opening logo's draws and count near-white frames. No pictures.
            if (_logoProbe)
            {
                yield return ProbeLogo(host, effects, Late);
                yield break;
            }

            // Mode C: Stills verification (loopdemo black + halfway fade, then New Game campfire before/after).
            yield return CaptureStills(host, effects, fireRt, Late);
        }

        private IEnumerator CaptureStills(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            // 1. Black overlay + title-card credits (loopdemo EF >= 55 while OverlayBlackAlpha >= 0.95).
            while (!late())
            {
                var s = host.View.Current!;
                if (s.World.EventFrame >= 55 && effects.Fade.OverlayBlackAlpha >= 0.95f && effects.Fade.Ui2dDrawCount >= 2 && (fireRt.Ui2d?.FramesDrawn ?? 0) >= 3)
                    break;
                yield return null;
            }
            if (late()) { Finish(false, $"black+credits never appeared (ef={host.View.Current?.World.EventFrame}, alpha={effects.Fade.OverlayBlackAlpha:F2})"); yield break; }
            Color32 blackMean = default;
            uint efBlack = host.View.Current!.World.EventFrame;
            yield return CapturePng("01-black-credits.png", c => blackMean = c);
            Debug.Log($"ffxu intro-fire: 01-black-credits ef={efBlack} alpha={effects.Fade.OverlayBlackAlpha:F3} ui2d={effects.Fade.Ui2dDrawCount} mean={blackMean.r}/{blackMean.g}/{blackMean.b}");

            // 2. Halfway faded black overlay (OverlayBlackAlpha ~ 0.50).
            while (!late())
            {
                var s = host.View.Current!;
                if (s.World.EventFrame >= 280 && effects.Fade.OverlayBlackAlpha > 0.35f && effects.Fade.OverlayBlackAlpha <= 0.54f)
                    break;
                yield return null;
            }
            if (late()) { Finish(false, $"halfway fade never reached (ef={host.View.Current?.World.EventFrame}, alpha={effects.Fade.OverlayBlackAlpha:F2})"); yield break; }
            Color32 halfMean = default;
            uint efHalf = host.View.Current!.World.EventFrame;
            yield return CapturePng("02-halfway-fade.png", c => halfMean = c);
            Debug.Log($"ffxu intro-fire: 02-halfway-fade ef={efHalf} alpha={effects.Fade.OverlayBlackAlpha:F3} ui2d={effects.Fade.Ui2dDrawCount} mean={halfMean.r}/{halfMean.g}/{halfMean.b}");

            // 2b. Verify 1:1 opening pyrefly placement against live game cards while loopdemo pyreflies are active.
            string pyreSummary = "pyreflies=classic";
            if (EffectReplacements.Master && EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting) && PyreSmoke.Available && fireRt.Pyreflies != null)
            {
                while (!late() && host.View.Current!.World.EventFrame < 440)
                    yield return null;
                if (late()) { Finish(false, $"never reached ef=440 for opening pyreflies check (ef={host.View.Current?.World.EventFrame})"); yield break; }

                bool pyreOk = false;
                yield return VerifyOpeningPyreflies(effects, fireRt, late, (ok, summary) => { pyreOk = ok; pyreSummary = summary; });
                if (!pyreOk) { Finish(false, pyreSummary); yield break; }
            }

            // 3. Enter New Game (znkd0600, map 0x15d) so the party gathered around the campfire is front and center.
            yield return EnterNewGameCampfire(host, effects, fireRt, late);
            if (late()) { Finish(false, "never reached New Game campfire in frame"); yield break; }

            // Let the shot settle ~2 seconds into the iconic party-around-campfire composition.
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 2.0;) yield return null;

            uint efCamp = host.View.Current!.World.EventFrame;

            // Fire OFF (--fire=off before picture): wait for >= 2 fresh captures so EffectDrawView draws classic znkd06-fp0.
            yield return ApplyFireState(host, effects, fireRt, fireOn: false);
            Debug.Log($"ffxu intro-fire: before capture ef={host.View.Current!.World.EventFrame} fireOn={FireLook.On} {fireRt.Fire?.Describe()}");
            Color32 fireBefore = default;
            yield return CapturePng("03-fire-before.png", c => fireBefore = c);

            // Fire ON (Remastered campfire + warm firelight): wait for >= 2 fresh captures so EffectDrawView skips classic znkd06-fp0 and FireReplacement is active.
            yield return ApplyFireState(host, effects, fireRt, fireOn: true);
            Debug.Log($"ffxu intro-fire: after capture ef={host.View.Current!.World.EventFrame} fireOn={FireLook.On} {fireRt.Fire?.Describe()}");
            Color32 fireAfter = default;
            yield return CapturePng("04-fire-after.png", c => fireAfter = c);

            FireLook.Override = null;
            host.Game!.SetPaused(false);

            bool blackIsDark = (blackMean.r + blackMean.g + blackMean.b) / 3 < 30;
            bool halfIsBrighter = (halfMean.r + halfMean.g + halfMean.b) > (blackMean.r + blackMean.g + blackMean.b) + 3;
            bool fireDrawn = (fireRt.Fire?.FlamePassFrames ?? 0) > 0 && (fireRt.Fire?.LightPassFrames ?? 0) > 0;
            Debug.Log($"ffxu intro-fire: stills summary efCamp={efCamp} blackMean={blackMean.r}/{blackMean.g}/{blackMean.b} halfMean={halfMean.r}/{halfMean.g}/{halfMean.b} fireBefore={fireBefore.r}/{fireBefore.g}/{fireBefore.b} fireAfter={fireAfter.r}/{fireAfter.g}/{fireAfter.b} flamePasses={fireRt.Fire?.FlamePassFrames} lightPasses={fireRt.Fire?.LightPassFrames}");

            if (!blackIsDark) { Finish(false, $"black overlay was not dark (mean={blackMean.r}/{blackMean.g}/{blackMean.b})"); yield break; }
            if (!fireDrawn) { Finish(false, "Remastered fire passes did not draw"); yield break; }
            Finish(true, $"black ef={efBlack} dark={blackIsDark}, halfway ef={efHalf} brighter={halfIsBrighter}, {pyreSummary}, campfire ef={efCamp} passes={fireRt.Fire?.FlamePassFrames}/{fireRt.Fire?.LightPassFrames}");
        }

        private IEnumerator VerifyOpeningPyreflies(EffectsRuntime effects, FireRuntime fireRt, Func<bool> late, Action<bool, string> onDone)
        {
            var pyreflies = fireRt.Pyreflies!;
            // Wait up to 4s for live cards to be ingested.
            double waitEnd = Time.realtimeSinceStartupAsDouble + 4.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < waitEnd && pyreflies.LiveCardCount == 0)
                yield return null;

            if (late() || pyreflies.LiveCardCount == 0)
            {
                onDone(false, $"opening pyreflies saw no live cards (live={pyreflies.LiveCardCount}, active={pyreflies.ActiveFlyCount})");
                yield break;
            }

            var distances = new List<double>(512);
            int samples = 0;
            int minCards = int.MaxValue, maxCards = 0;
            int minFlies = int.MaxValue, maxFlies = 0;
            int maxDiff = 0;
            int nanCount = 0;
            int lastRev = -1;

            double tEnd = Time.realtimeSinceStartupAsDouble + 1.5;
            while (!late() && Time.realtimeSinceStartupAsDouble < tEnd)
            {
                int rev = effects.Draw.Revision;
                if (rev != lastRev)
                {
                    lastRev = rev;
                    int liveCards = pyreflies.CopyObservedCards(_cardBuf);
                    int activeFlies = pyreflies.CopyTrackedSnapshot(_snapBuf);
                    if (liveCards > 0)
                    {
                        samples++;
                        if (liveCards < minCards) minCards = liveCards;
                        if (liveCards > maxCards) maxCards = liveCards;
                        if (activeFlies < minFlies) minFlies = activeFlies;
                        if (activeFlies > maxFlies) maxFlies = activeFlies;
                        int diff = Math.Abs(activeFlies - liveCards);
                        if (diff > maxDiff) maxDiff = diff;

                        for (int f = 0; f < activeFlies; f++)
                        {
                            var fp = _snapBuf[f].FlyPos;
                            if (!EffectDrawView.ValidPoint(fp) || float.IsNaN(_snapBuf[f].FlyAlpha))
                                nanCount++;
                        }

                        for (int c = 0; c < liveCards; c++)
                        {
                            var cp = _cardBuf[c].HeadPos;
                            double best = double.MaxValue;
                            for (int f = 0; f < activeFlies; f++)
                            {
                                var fp = _snapBuf[f].FlyPos;
                                if (!EffectDrawView.ValidPoint(fp)) continue;
                                double d = Vector3.Distance(cp, fp);
                                if (d < best) best = d;
                            }
                            if (best < double.MaxValue) distances.Add(best);
                            else distances.Add(999.0);
                        }
                    }
                }
                yield return null;
            }

            distances.Sort();
            double medDist = distances.Count > 0 ? distances[distances.Count / 2] : 999.0;
            double p95Dist = distances.Count > 0 ? distances[Math.Min(distances.Count - 1, (int)(distances.Count * 0.95))] : 999.0;
            double maxDist = distances.Count > 0 ? distances[distances.Count - 1] : 999.0;
            long passFrames = (EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke)?.PassFrames ?? 0;

            string summary = string.Format(CultureInfo.InvariantCulture,
                "pyreflies samples={0} cards={1}..{2} flies={3}..{4} maxDiff={5} distMed={6:F3}u distP95={7:F3}u distMax={8:F3}u nan={9} passFrames={10}",
                samples, minCards == int.MaxValue ? 0 : minCards, maxCards,
                minFlies == int.MaxValue ? 0 : minFlies, maxFlies,
                maxDiff, medDist, p95Dist, maxDist, nanCount, passFrames);
            Debug.Log($"ffxu intro-fire: verify {summary}");

            bool ok = samples >= 10
                && maxCards > 0
                && maxDiff <= 2
                && medDist <= 0.6
                && maxDist <= 2.0
                && nanCount == 0
                && passFrames > 0;
            onDone(ok, ok ? summary : $"opening pyreflies check failed ({summary})");
        }

        private static IEnumerator ApplyFireState(GameHost host, EffectsRuntime effects, FireRuntime fireRt, bool fireOn)
        {
            FireLook.Override = fireOn;
            EffectReplacements.SetEnabled(FireLook.Setting, fireOn);
            host.Game!.SetPaused(false);
            int rev0 = effects.Draw.Revision;
            double deadline = Time.realtimeSinceStartupAsDouble + 3.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                bool revReady = effects.Draw.Revision >= rev0 + 3;
                bool activeReady = !fireOn || (fireRt.Fire?.ActiveFires ?? 0) > 0;
                if (revReady && activeReady) break;
                yield return null;
            }
            host.Game.SetPaused(true);
            for (int i = 0; i < 4; i++) yield return null;
        }

        private IEnumerator CaptureFireClips(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            yield return EnterNewGameCampfire(host, effects, fireRt, late);
            if (late()) { Finish(false, "timed out reaching New Game campfire for clips"); yield break; }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            int framesPerClip = GameSettings.Int("intro-clip-frames", 240); // 4 seconds at 60 fps
            int scale = Math.Max(1, GameSettings.Int("intro-clip-scale", 1));

            host.Game!.SetSpeed(1.0);
            for (int i = 0; i < 30; i++) yield return null;
            yield return RecordFrames(Path.Combine(_outDir!, "fire-x1"), framesPerClip, scale);

            host.Game.SetSpeed(2.0);
            for (int i = 0; i < 15; i++) yield return null;
            yield return RecordFrames(Path.Combine(_outDir!, "fire-x2"), framesPerClip, scale);

            host.Game.SetSpeed(1.0);
        }

        private IEnumerator CapturePyrefliesClip(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            int startEf = GameSettings.Int("intro-clip-start-ef", 440);
            int framesPerClip = GameSettings.Int("intro-clip-frames", 300); // 5 seconds at 60 fps
            int scale = Math.Max(1, GameSettings.Int("intro-clip-scale", 1));
            bool newGame = GameSettings.Flag("intro-from-newgame");

            if (newGame)
            {
                yield return EnterNewGameCampfire(host, effects, fireRt, late);
                if (late()) { Finish(false, "timed out reaching New Game campfire for pyreflies clip"); yield break; }
            }
            else
            {
                while (!late() && host.View.Current!.World.EventFrame < (uint)startEf)
                    yield return null;
                if (late()) { Finish(false, $"timed out waiting for ef={startEf}"); yield break; }
            }

            uint actualEf = host.View.Current!.World.EventFrame;
            Debug.Log($"ffxu intro-fire: recording pyreflies clip at ef={actualEf}, pyrefliesOn={EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting)}, fireOn={FireLook.On}");
            StreamWriter? cardWriter = null;
            StreamWriter? frameWriter = null;
            int lastRev = -1;
            int dumpedCaps = 0;
            try
            {
                if (!string.IsNullOrEmpty(_dumpCardsFile))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_dumpCardsFile)!);
                    cardWriter = new StreamWriter(_dumpCardsFile, false, Encoding.UTF8);
                    frameWriter = new StreamWriter(_dumpCardsFile + ".frames.jsonl", false, Encoding.UTF8);
                }
                yield return RecordFrames(Path.Combine(_outDir!, "pyreflies"), framesPerClip, scale, f =>
                {
                    if (cardWriter == null) return;
                    var draw = effects.Draw;
                    var snap = host.View.Current;
                    var cam = StateView3D.ClassicCamera;
                    if (draw != null && draw.Revision != lastRev && snap != null)
                    {
                        lastRev = draw.Revision;
                        WriteCardCaptureLine(cardWriter, draw, snap, cam);
                        dumpedCaps++;
                    }
                    if (frameWriter != null && draw != null && snap != null)
                        WriteClipFrameLine(frameWriter, f, draw, host.View, snap, cam, fireRt);
                });
            }
            finally
            {
                cardWriter?.Dispose();
                frameWriter?.Dispose();
            }
            if (!string.IsNullOrEmpty(_dumpCardsFile))
                Debug.Log($"ffxu intro-fire: dumped {dumpedCaps} card captures to {_dumpCardsFile}");
            Debug.Log($"ffxu intro-fire: finished pyreflies clip at ef={host.View.Current!.World.EventFrame}");
        }

        private IEnumerator DumpCardsStandalone(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            int startEf = GameSettings.Int("intro-clip-start-ef", 440);
            int maxCaptures = GameSettings.Int("intro-dump-captures", 240);
            bool newGame = GameSettings.Flag("intro-from-newgame");
            if (newGame)
            {
                yield return EnterNewGameCampfire(host, effects, fireRt, late);
                if (late()) yield break;
            }
            else
            {
                while (!late() && host.View.Current!.World.EventFrame < (uint)startEf)
                    yield return null;
                if (late()) yield break;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_dumpCardsFile!)!);
            using var writer = new StreamWriter(_dumpCardsFile!, false, Encoding.UTF8);
            int lastRev = -1;
            int count = 0;
            uint startEfActual = host.View.Current!.World.EventFrame;
            Debug.Log($"ffxu intro-fire: dumping up to {maxCaptures} captures from ef={startEfActual} to {_dumpCardsFile}");
            while (!late() && count < maxCaptures)
            {
                var draw = effects.Draw;
                var snap = host.View.Current;
                if (draw != null && snap != null && draw.Revision != lastRev)
                {
                    lastRev = draw.Revision;
                    WriteCardCaptureLine(writer, draw, snap, StateView3D.ClassicCamera);
                    count++;
                }
                yield return null;
            }
            Debug.Log($"ffxu intro-fire: dumped {count} captures to {_dumpCardsFile} (end ef={host.View.Current!.World.EventFrame})");
        }

        private static bool IsPyreflyCardDraw(string? id, string? tex)
        {
            if (id != null)
            {
                for (int i = 0; i < OpeningPyreflies.Keys.Length; i++)
                    if (string.Equals(id, OpeningPyreflies.Keys[i], StringComparison.Ordinal)) return true;
            }
            return tex != null && tex.IndexOf("14592_19_0_0_512_256", StringComparison.Ordinal) >= 0;
        }

        private static float SafeJsonFloat(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;

        private static void WriteCameraJson(StringBuilder sb, Camera? cam)
        {
            if (cam == null) { sb.Append("null"); return; }
            var p = cam.transform.position;
            var f = cam.transform.forward;
            var u = cam.transform.up;
            var r = cam.transform.right;
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "{{\"pos\":[{0:F4},{1:F4},{2:F4}],\"fwd\":[{3:F5},{4:F5},{5:F5}],\"up\":[{6:F5},{7:F5},{8:F5}],\"right\":[{9:F5},{10:F5},{11:F5}],\"fov\":{12:F3},\"aspect\":{13:F4}",
                p.x, p.y, p.z, f.x, f.y, f.z, u.x, u.y, u.z, r.x, r.y, r.z, cam.fieldOfView, cam.aspect));
            sb.Append('}');
        }

        private void WriteClipFrameLine(StreamWriter w, int frameIdx, EffectDrawView draw, GameStateView view, FFXU.Api.Snapshot snap, Camera? cam, FireRuntime fireRt)
        {
            var sb = new StringBuilder(512);
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "{{\"frame\":{0},\"rev\":{1},\"update\":{2},\"map\":{3},\"ef\":{4},\"t\":{5:F4},\"alpha\":{6:F4},\"cut\":{7},\"pyre\":\"{8}\",\"cam\":",
                frameIdx, draw.Revision, draw.Capture.Update, snap.World.Map, snap.World.EventFrame,
                Time.realtimeSinceStartupAsDouble, view.Alpha, view.Cut ? "true" : "false",
                (fireRt.Pyreflies?.Describe() ?? "").Replace("\"", "'")));
            WriteCameraJson(sb, cam);

            int flyCount = fireRt.Pyreflies != null ? fireRt.Pyreflies.CopyTrackedSnapshot(_snapBuf) : 0;
            sb.Append(",\"flies\":[");
            for (int i = 0; i < flyCount; i++)
            {
                if (i > 0) sb.Append(',');
                var p = _snapBuf[i].FlyPos;
                if (EffectDrawView.ValidPoint(p))
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F3},{1:F3},{2:F3},{3:F3}]", p.x, p.y, p.z, SafeJsonFloat(_snapBuf[i].FlyAlpha)));
                else
                    sb.Append("null");
            }
            sb.Append(']');

            int cardCount;
            if (fireRt.Pyreflies != null && fireRt.Pyreflies.LiveCardCount > 0)
                cardCount = fireRt.Pyreflies.CopyObservedCards(_cardBuf);
            else
            {
                _scratchExtractor.Extract(draw.Capture, draw.IdOf);
                cardCount = _scratchExtractor.CopyObservedCards(_cardBuf);
            }
            sb.Append(",\"cards\":[");
            for (int i = 0; i < cardCount; i++)
            {
                if (i > 0) sb.Append(',');
                var p = _cardBuf[i].HeadPos;
                if (EffectDrawView.ValidPoint(p))
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F3},{1:F3},{2:F3},{3:F3}]", p.x, p.y, p.z, SafeJsonFloat(_cardBuf[i].Alpha)));
                else
                    sb.Append("null");
            }
            sb.Append("]}");
            w.WriteLine(sb.ToString());
        }

        private static void WriteCardCaptureLine(StreamWriter w, EffectDrawView draw, FFXU.Api.Snapshot snap, Camera? cam) =>
            WriteCardCaptureLine(w, draw.Capture, draw.IdOf, draw.Revision, snap.World.Map, snap.World.EventFrame, Time.realtimeSinceStartupAsDouble, cam);

        internal static void WriteCardCaptureLine(TextWriter w, EffectDrawView.Frame frame, Func<int, string?> idOf, int revision, int map, uint eventFrame, double t, Camera? cam)
        {
            var sb = new StringBuilder(4096);
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "{{\"rev\":{0},\"update\":{1},\"map\":{2},\"ef\":{3},\"t\":{4:F4},\"cam\":",
                revision, frame.Update, map, eventFrame, t));
            WriteCameraJson(sb, cam);
            sb.Append(",\"draws\":[");
            bool firstDraw = true;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                string? id = idOf(i);
                if (!IsPyreflyCardDraw(id, d.Texture)) continue;
                if (!firstDraw) sb.Append(',');
                firstDraw = false;
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "{{\"drawIdx\":{0},\"id\":\"{1}\",\"key\":{2},\"flags\":{3},\"tex\":\"{4}\",\"pass\":{5},\"line\":{6},\"verts\":{7},\"idxCount\":{8},\"indices\":[",
                    i, id ?? "", d.Key, d.Flags, (d.Texture ?? "").Replace("\\", "/").Replace("\"", "'"),
                    d.Pass, d.LineList ? "true" : "false", d.Vertices, d.IndexCount));
                int idxEnd = Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length);
                for (int k = d.IndexFirst; k < idxEnd; k++)
                {
                    if (k > d.IndexFirst) sb.Append(',');
                    sb.Append(frame.Indices[k]);
                }
                sb.Append("],\"pos\":[");
                int vEnd = Math.Min(d.First + d.Vertices, frame.Positions.Length);
                for (int v = d.First; v < vEnd; v++)
                {
                    if (v > d.First) sb.Append(',');
                    var p = frame.Positions[v];
                    if (EffectDrawView.ValidPoint(p))
                        sb.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F3},{1:F3},{2:F3}]", p.x, p.y, p.z));
                    else
                        sb.Append("null");
                }
                sb.Append("],\"col\":[");
                int cEnd = Math.Min(vEnd, frame.Colours.Length);
                for (int v = d.First; v < cEnd; v++)
                {
                    if (v > d.First) sb.Append(',');
                    var c = frame.Colours[v];
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F3},{1:F3},{2:F3},{3:F3}]",
                        SafeJsonFloat(c.r), SafeJsonFloat(c.g), SafeJsonFloat(c.b), SafeJsonFloat(c.a)));
                }
                sb.Append("],\"uv\":[");
                int uvEnd = Math.Min(vEnd, frame.Uvs.Length);
                for (int v = d.First; v < uvEnd; v++)
                {
                    if (v > d.First) sb.Append(',');
                    var uv = frame.Uvs[v];
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "[{0:F4},{1:F4}]",
                        SafeJsonFloat(uv.x), SafeJsonFloat(uv.y)));
                }
                sb.Append("]}");
            }
            sb.Append("]}");
            w.WriteLine(sb.ToString());
        }

        // The one shared cumulative counter (B133): Boehm's running total in players, the editor's own in the editor;
        // -1 where a build has no source.
        private static long AllocatedBytes() => AllocCounter.TotalBytes();

        private IEnumerator RunPyreflyBench(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            int startEf = GameSettings.Int("intro-clip-start-ef", 440);
            bool newGame = GameSettings.Flag("intro-from-newgame");
            bool singlePhase = GameSettings.Flag("intro-bench-single");
            if (newGame)
            {
                yield return EnterNewGameCampfire(host, effects, fireRt, late);
                if (late()) yield break;
            }
            else
            {
                while (!late() && host.View.Current!.World.EventFrame < (uint)startEf)
                    yield return null;
                if (late()) yield break;
            }

            // lane B202 (--intro-jobs-ab): the opening's flies held paused, drawn by PyreSmoke's managed and Burst builds
            if (GameSettings.Flag("intro-jobs-ab") && EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting))
            {
                // a second with the flies out, then hold
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.0;) yield return null;
                host.Game!.SetPaused(true);
                // let in-flight game updates and camera interpolation settle before the A/B pair (as FxSelfTest does)
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 0.6;) yield return null;
                string stem = Path.Combine(Path.GetDirectoryName(_pyreflyBenchFile!)!, "opening-ab");
                bool abOk = false; string abLine = "";
                yield return PyreSmoke.JobsAb(stem, (ok, line) => { abOk = ok; abLine = line; });
                host.Game.SetPaused(false);
                Debug.Log($"ffxu intro-fire: jobs A/B {abLine}");
                if (!abOk) { Finish(false, "jobs A/B: " + abLine); yield break; }
            }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            float seconds = GameSettings.Int("intro-bench-seconds", 6);
            bool savedRemasteredPyreflies = UserSettings.Current.RemasteredPyreflies;

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            var phases = singlePhase
                ? new[] { (EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting) ? "pyreflies_remastered" : "pyreflies_classic", EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting)) }
                : new[] { ("pyreflies_classic", false), ("pyreflies_remastered", true), ("pyreflies_classic_again", false) };

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "  \"gpu\": \"{0}\", \"api\": \"{1}\", \"width\": {2}, \"height\": {3}, \"new_game\": {4},\n  \"phases\": [\n",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, Screen.width, Screen.height, newGame ? "true" : "false"));

            var mainSamples = new List<double>(4096);
            var renderSamples = new List<double>(4096);
            var gpuSamples = new List<double>(4096);
            var wallSamples = new List<double>(4096);

            double[] gpuMeans = new double[phases.Length];
            double[] mainMeans = new double[phases.Length];
            double[] renderMeans = new double[phases.Length];
            double[] wallMeans = new double[phases.Length];
            double[] gcBytesPerFrame = new double[phases.Length];

            try
            {
                for (int p = 0; p < phases.Length; p++)
                {
                    if (!singlePhase)
                    {
                        UserSettings.Current.RemasteredPyreflies = phases[p].Item2;
                        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, phases[p].Item2);
                    }
                    // 1.5s warmup while the game runs unpaused
                    for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;)
                        yield return null;

                    mainSamples.Clear();
                    renderSamples.Clear();
                    gpuSamples.Clear();
                    wallSamples.Clear();
                    int frames = 0;
                    uint efStart = host.View.Current!.World.EventFrame;
                    long gcBefore = AllocatedBytes();
                    double start = Time.realtimeSinceStartupAsDouble;
                    while (Time.realtimeSinceStartupAsDouble - start < seconds)
                    {
                        yield return null;
                        frames++;
                        wallSamples.Add(Time.unscaledDeltaTime * 1000.0);
                        if (recMain.Valid && recMain.LastValue > 0)
                        {
                            double mainMs = recMain.LastValue * 1e-6;
                            double waitP = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                            double waitF = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                            mainSamples.Add(Math.Max(0.0, mainMs - waitP - waitF));
                        }
                        if (recRender.Valid && recRender.LastValue > 0)
                            renderSamples.Add(recRender.LastValue * 1e-6);
                        if (recGpu.Valid && recGpu.LastValue > 0)
                            gpuSamples.Add(recGpu.LastValue * 1e-6);
                    }
                    long gcAfter = AllocatedBytes();
                    uint efEnd = host.View.Current!.World.EventFrame;

                    Stats(mainSamples, out double mMean, out double mP95, out double mP99);
                    Stats(renderSamples, out double rMean, out double rP95, out double rP99);
                    Stats(gpuSamples, out double gMean, out double gP95, out double gP99);
                    Stats(wallSamples, out double wMean, out double wP95, out double wP99);
                    double gcBpf = gcBefore >= 0 && gcAfter >= gcBefore && frames > 0 ? (double)(gcAfter - gcBefore) / frames : -1.0;
                    mainMeans[p] = mMean;
                    renderMeans[p] = rMean;
                    gpuMeans[p] = gMean;
                    wallMeans[p] = wMean;
                    gcBytesPerFrame[p] = gcBpf;
                    string desc = (fireRt.Pyreflies?.Describe() ?? "").Replace("\"", "'");

                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        "    {{\"phase\": \"{0}\", \"ef_start\": {1}, \"ef_end\": {2}, \"frames\": {3}, \"pyreflies\": \"{4}\", \"gc_bytes_per_frame\": {5:F1}, \"main_work_ms\": {{\"mean\": {6:F4}, \"p95\": {7:F4}, \"p99\": {8:F4} }}, \"render_ms\": {{\"mean\": {9:F4}, \"p95\": {10:F4}, \"p99\": {11:F4} }}, \"gpu_ms\": {{\"mean\": {12:F4}, \"p95\": {13:F4}, \"p99\": {14:F4} }}, \"wall_ms\": {{\"mean\": {15:F4}, \"p95\": {16:F4}, \"p99\": {17:F4} }} }}{18}\n",
                        phases[p].Item1, efStart, efEnd, frames, desc, gcBpf,
                        mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99, wMean, wP95, wP99,
                        p + 1 < phases.Length ? "," : ""));
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffxu intro-pyrefly bench {0} (ef={1}..{2}, {3}): frames={4} gc={5:F1}B/f mainWork={6:F3}/{7:F3}/{8:F3}ms render={9:F3}/{10:F3}/{11:F3}ms gpu={12:F3}/{13:F3}/{14:F3}ms wall={15:F3}/{16:F3}ms (mean/p95/p99)",
                        phases[p].Item1, efStart, efEnd, desc, frames, gcBpf, mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99, wMean, wP95));
                }
            }
            finally
            {
                UserSettings.Current.RemasteredPyreflies = savedRemasteredPyreflies;
            }

            sb.Append("  ]");
            if (phases.Length == 3)
            {
                double baseMain = 0.5 * (mainMeans[0] + mainMeans[2]);
                double baseRender = 0.5 * (renderMeans[0] + renderMeans[2]);
                double baseGpu = 0.5 * (gpuMeans[0] + gpuMeans[2]);
                double gcDelta = gcBytesPerFrame[0] >= 0 && gcBytesPerFrame[1] >= 0 && gcBytesPerFrame[2] >= 0
                    ? gcBytesPerFrame[1] - 0.5 * (gcBytesPerFrame[0] + gcBytesPerFrame[2])
                    : -1.0;
                sb.Append(",\n  \"delta_remastered_minus_classic\": ");
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "{{\"main_work_ms\": {0:F4}, \"render_ms\": {1:F4}, \"gpu_ms\": {2:F4}, \"gc_bytes_per_frame\": {3:F1}",
                    mainMeans[1] - baseMain, renderMeans[1] - baseRender, gpuMeans[1] - baseGpu, gcDelta));
                sb.Append('}');
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffxu intro-pyrefly bench delta (remastered - avg(classic)): mainWork={0:+0.000;-0.000}ms render={1:+0.000;-0.000}ms gpu={2:+0.000;-0.000}ms gc={3:+0.0;-0.0}B/f",
                    mainMeans[1] - baseMain, renderMeans[1] - baseRender, gpuMeans[1] - baseGpu, gcDelta));
            }
            sb.Append("\n}\n");

            Directory.CreateDirectory(Path.GetDirectoryName(_pyreflyBenchFile!)!);
            File.WriteAllText(_pyreflyBenchFile!, sb.ToString());
        }

        private IEnumerator RecordFrames(string dir, int count, int scale, Action<int>? onFrame = null)
        {
            Directory.CreateDirectory(dir);
            RenderTexture? rt = null;
            RenderTexture? small = null;
            double t0 = Time.realtimeSinceStartupAsDouble;
            try
            {
                for (int f = 0; f < count; f++)
                {
                    yield return new WaitForEndOfFrame();
                    onFrame?.Invoke(f);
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
                    string path = Path.Combine(dir, $"{f:0000}.jpg");
                    int sw = small!.width, sh = small.height;
                    Interlocked.Increment(ref _pending);
                    AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                    {
                        if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                        _queue.Enqueue((path, r.GetData<byte>().ToArray(), sw, sh));
                        _wake.Set();
                    });
                }
            }
            finally
            {
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (small != null) { small.Release(); Destroy(small); }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - t0;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffxu intro-fire: recorded {0} frames to {1} in {2:F2}s ({3:F1} fps)", count, dir, elapsed, count / Math.Max(elapsed, 1e-4)));
        }

        private IEnumerator CapturePng(string name, Action<Color32> onMean)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var px = tex.GetPixels32();
            int w = tex.width, h = tex.height;
            long r = 0, g = 0, b = 0, n = 0;
            for (int y = h / 10; y < h * 9 / 10; y += 2)
                for (int x = w / 10; x < w * 9 / 10; x += 2)
                {
                    var c = px[y * w + x];
                    r += c.r; g += c.g; b += c.b; n++;
                }
            onMean(n > 0 ? new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255) : default);
            if (_outDir != null)
            {
                var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
                rgb.SetPixels32(px);
                rgb.Apply();
                File.WriteAllBytes(Path.Combine(_outDir, name), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            Destroy(tex);
        }

        private IEnumerator RunBench(GameHost host, FireRuntime fireRt)
        {
            // Settle 2 seconds into the campfire view before benchmarking.
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 2.0;) yield return null;

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            float seconds = GameSettings.Int("intro-bench-seconds", 6);

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            // lane B65: "Render Thread" (Internal) gave no samples (render=-1 in B59's bench); this counter does
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            // lane B65: the campfire's light pass at several reaches (--intro-bench-reaches, default 56 = the old pass, and
            // the new default); each delta is against the mean of the two fire_off phases
            var phaseList = new List<(string Name, bool FireOn, float Reach)> { ("fire_off", false, 0f) };
            foreach (var r in (GameSettings.Arg("intro-bench-reaches") ?? $"56,{FireReplacement.CampfireLightReach:0}").Split(','))
                if (float.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out float reach) && reach > 0f)
                    phaseList.Add(($"fire_on_reach{reach:0}", true, reach));
            phaseList.Add(("fire_off_again", false, 0f));
            var phases = phaseList.ToArray();

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "  \"gpu\": \"{0}\", \"api\": \"{1}\", \"width\": {2}, \"height\": {3},\n  \"phases\": [\n",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, Screen.width, Screen.height));

            var mainSamples = new List<double>(4096);
            var renderSamples = new List<double>(4096);
            var gpuSamples = new List<double>(4096);

            double[] gpuMeans = new double[phases.Length];
            double[] mainMeans = new double[phases.Length];
            double[] renderMeans = new double[phases.Length];

            var effects = EffectsRuntime.Instance!;
            for (int p = 0; p < phases.Length; p++)
            {
                FireReplacement.BenchLightReach = phases[p].Reach;
                yield return ApplyFireState(host, effects, fireRt, phases[p].FireOn);
                // 1.5s warmup
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;)
                    yield return null;

                mainSamples.Clear();
                renderSamples.Clear();
                gpuSamples.Clear();
                int frames = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frames++;
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double mainMs = recMain.LastValue * 1e-6;
                        double waitP = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double waitF = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainSamples.Add(Math.Max(0.0, mainMs - waitP - waitF));
                    }
                    if (recRender.Valid && recRender.LastValue > 0)
                        renderSamples.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0)
                        gpuSamples.Add(recGpu.LastValue * 1e-6);
                }

                Stats(mainSamples, out double mMean, out double mP95, out double mP99);
                Stats(renderSamples, out double rMean, out double rP95, out double rP99);
                Stats(gpuSamples, out double gMean, out double gP95, out double gP99);
                mainMeans[p] = mMean;
                renderMeans[p] = rMean;
                gpuMeans[p] = gMean;

                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"phase\": \"{0}\", \"frames\": {1}, \"main_work_ms\": {{\"mean\": {2:F4}, \"p95\": {3:F4}, \"p99\": {4:F4} }}, \"render_ms\": {{\"mean\": {5:F4}, \"p95\": {6:F4}, \"p99\": {7:F4} }}, \"gpu_ms\": {{\"mean\": {8:F4}, \"p95\": {9:F4}, \"p99\": {10:F4} }} }}{11}\n",
                    phases[p].Name, frames, mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99, p + 1 < phases.Length ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffxu intro-fire bench {0}: frames={1} mainWork={2:F3}/{3:F3}/{4:F3}ms render={5:F3}/{6:F3}/{7:F3}ms gpu={8:F3}/{9:F3}/{10:F3}ms (mean/p95/p99)",
                    phases[p].Name, frames, mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99));
            }

            FireReplacement.BenchLightReach = 0f;
            int last = phases.Length - 1;
            double baseMain = 0.5 * (mainMeans[0] + mainMeans[last]);
            double baseRender = 0.5 * (renderMeans[0] + renderMeans[last]);
            double baseGpu = 0.5 * (gpuMeans[0] + gpuMeans[last]);
            sb.Append("  ],\n  \"deltas\": [\n");
            for (int p = 1; p < last; p++)
            {
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"phase\": \"{0}\", \"main_work_ms\": {1:F4}, \"render_ms\": {2:F4}, \"gpu_ms\": {3:F4} }}{4}\n",
                    phases[p].Name, mainMeans[p] - baseMain, renderMeans[p] - baseRender, gpuMeans[p] - baseGpu, p + 1 < last ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffxu intro-fire bench delta ({0} - avg(fire_off)): mainWork={1:+0.000;-0.000}ms render={2:+0.000;-0.000}ms gpu={3:+0.000;-0.000}ms",
                    phases[p].Name, mainMeans[p] - baseMain, renderMeans[p] - baseRender, gpuMeans[p] - baseGpu));
            }
            sb.Append("  ]\n}\n");

            Directory.CreateDirectory(Path.GetDirectoryName(_benchFile!)!);
            File.WriteAllText(_benchFile!, sb.ToString());
            FireLook.Override = null;
            host.Game.SetPaused(false);
        }

        private static void Stats(List<double> samples, out double mean, out double p95, out double p99)
        {
            if (samples.Count == 0) { mean = p95 = p99 = -1; return; }
            samples.Sort();
            double sum = 0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            mean = sum / samples.Count;
            p95 = samples[Math.Min(samples.Count - 1, (int)(samples.Count * 0.95))];
            p99 = samples[Math.Min(samples.Count - 1, (int)(samples.Count * 0.99))];
        }

        private void EncodeLoop()
        {
            while (!_stop || !_queue.IsEmpty)
            {
                _wake.WaitOne(250);
                while (_queue.TryDequeue(out var item))
                {
                    try
                    {
                        if (_flip) FlipRows(item.Pixels, item.Width * 4, item.Height);
                        var jpg = ImageConversion.EncodeArrayToJPG(item.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)item.Width, (uint)item.Height, 0, 92);
                        File.WriteAllBytes(item.Path, jpg);
                    }
                    catch (Exception e) { Debug.LogWarning($"ffxu intro-fire: {item.Path}: {e.Message}"); }
                    Interlocked.Decrement(ref _pending);
                }
            }
        }

        private static void FlipRows(byte[] pixels, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(pixels, top * stride, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom * stride, pixels, top * stride, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom * stride, stride);
            }
        }

        /// <summary>Lane B395: on the opening (map 0x15d) log each Ui2d and FrameBuffer draw while the logo can be up,
        /// and count frames whose centre band is near white. The owner's flash is one white frame behind the logo.</summary>
        private IEnumerator ProbeLogo(GameHost host, EffectsRuntime effects, Func<bool> late)
        {
            // The owner's flash is one frame, 5-10 s after the logo starts fading in. At 120 fps that is past
            // event frame 220, so the window is the whole opening on this map, and an opaque blend is logged
            // again when it returns (a one-frame One/Zero draw is the suspect).
            int white = 0, frames = 0, logged = 0, opaque = 0;
            uint lastOpaqueEf = uint.MaxValue;
            double beat = 0;
            var seen = new System.Collections.Generic.HashSet<string>();
            while (!late() && frames < 2400)
            {
                var s = host.View.Current;
                if (s == null || s.World.Map != CampfireMap) { yield return null; continue; }
                frames++;
                uint ef = s.World.EventFrame;
                var frame = effects.Draw != null ? effects.Draw.Capture : null;
                if (frame != null && ef >= 20 && ef <= 900)
                {
                    int opaqueHere = 0;
                    for (int i = 0; i < frame.Draws.Count; i++)
                    {
                        var d = frame.Draws[i];
                        bool ui2d = d.Pass == ScreenFadeView.PassUi2d;
                        bool fb = EffectDrawView.IsFrameBuffer(d.Texture);
                        if (!ui2d && !fb) continue;
                        byte b0 = 0, b1 = 0;
                        if (d.BlendAt >= 0 && frame.Blends != null && d.BlendAt + 1 < frame.Blends.Length)
                        {
                            b0 = frame.Blends[d.BlendAt];
                            b1 = frame.Blends[d.BlendAt + 1];
                        }
                        if (b0 == 0 && d.BlendAt >= 0) opaqueHere++;
                        string key = d.Pass + ":" + d.Texture + ":" + d.Flags.ToString("x") + ":" + d.Technique + ":" + d.BlendAt + ":" + b0;
                        if (!seen.Add(key) || logged > 80) continue;
                        logged++;
                        float minA = 1f, maxA = 0f, maxRgb = 0f;
                        int end = System.Math.Min(d.First + d.VisibleVertices, frame.Colours.Length);
                        for (int v = d.First; v < end; v++)
                        {
                            var c = frame.Colours[v];
                            if (c.a < minA) minA = c.a;
                            if (c.a > maxA) maxA = c.a;
                            float rgb = c.r > c.g ? c.r : c.g;
                            if (c.b > rgb) rgb = c.b;
                            if (rgb > maxRgb) maxRgb = rgb;
                        }
                        Debug.Log("ffx logo probe: ef " + ef + " pass " + d.Pass + " tex " + d.Texture
                            + " flags 0x" + d.Flags.ToString("x") + " tech " + d.Technique + " blendAt " + d.BlendAt
                            + " b0 " + b0 + " b1 " + b1 + " verts " + d.VisibleVertices
                            + " alpha " + minA.ToString("F2") + ".." + maxA.ToString("F2") + " maxRgb " + maxRgb.ToString("F2"));
                    }
                    if (opaqueHere > 0 && ef != lastOpaqueEf)
                    {
                        lastOpaqueEf = ef;
                        opaque++;
                        Debug.Log("ffx logo probe opaque: ef " + ef + " draws " + opaqueHere);
                    }
                }
                yield return new WaitForEndOfFrame();
                if (frames % 5 == 0)
                {
                    int band = WhiteBand();
                    if (band != 0)
                    {
                        white++;
                        Debug.Log("ffx logo probe white: ef " + ef + " frames " + frames);
                    }
                }
                if (Time.realtimeSinceStartupAsDouble >= beat)
                {
                    beat = Time.realtimeSinceStartupAsDouble + 2.0;
                    Debug.Log("ffx logo probe beat: ef " + ef + " frames " + frames + " white " + white + " lines " + logged);
                }
                yield return null;
            }
            bool pass = frames > 30;
            Finish(pass, "logo probe frames " + frames + " white-band " + white + " draw-lines " + logged + " opaque-efs " + opaque);
        }

        /// <summary>1 when the centre band of the backbuffer is near white, else 0. Logged, not pictured.</summary>
        private static int WhiteBand()
        {
            if (Screen.width < 16 || Screen.height < 9) return 0;
            var rt = RenderTexture.GetTemporary(160, 90, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            var read = RenderTexture.GetTemporary(16, 9, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(rt, read);
            var prev = RenderTexture.active;
            RenderTexture.active = read;
            var tex = new Texture2D(16, 9, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 16, 9), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            RenderTexture.ReleaseTemporary(read);
            var px = tex.GetPixels32();
            UnityEngine.Object.Destroy(tex);
            int white = 0, n = 0;
            for (int y = 3; y <= 5; y++)
                for (int x = 4; x <= 11; x++)
                {
                    var c = px[y * 16 + x];
                    n++;
                    if (c.r > 230 && c.g > 230 && c.b > 230) white++;
                }
            return white * 2 >= n ? 1 : 0;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _stop = true;
            _wake.Set();
            Debug.Log($"ffx selftest intro-fire: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
