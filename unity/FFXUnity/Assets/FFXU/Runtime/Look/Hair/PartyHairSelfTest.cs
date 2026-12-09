// FFXU (lane B185, hair): uncapped ABAB cost measurement (--selftest-hair-cost=S) with party on screen.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// <c>--selftest-hair-cost=S --devsave=N --assume-focus [--hair-cost-warp=MAP,ENTRANCE]</c>:
    /// Uncapped ABAB (<c>off-1, on-1, off-2, on-2</c>) cost measurement of Remastered party hair physics on a real GPU
    /// (<c>test-box --exclusive</c>), reporting main-thread work minus waits, render thread, GPU, and frame gap (mean &amp; p95).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class PartyHairSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 12;
        private double _progress;
        private string _where = "starting";
        private bool _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Int("selftest-hair-cost", 0) > 0)
                new GameObject("Party hair cost check").AddComponent<PartyHairSelfTest>();
        }

        private void Start()
        {
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 250;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds)
                {
                    Finish(false, $"stuck {StallSeconds:F0} s at: {_where}");
                    yield break;
                }
                yield return null;
            }
        }

        private static bool Settled() =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s
            && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading && !s.World.AssetsLoading
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && !w.LoadHolding;

        private static bool BattleSettled() =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s
            && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading && s.World.Battle && s.Battlers.Count > 0
            && s.World.Level.StartsWith("/btlmap/", StringComparison.Ordinal)
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && w.Posed.Models > 0;

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator Run()
        {
            while (!Settled())
            {
                if (Time.realtimeSinceStartupAsDouble > 240) { Finish(false, "room never settled"); yield break; }
                Progress("waiting for room");
                yield return null;
            }
            yield return Seconds(1.5, "settling");

            if (GameSettings.Arg("hair-cost-warp") is { Length: > 0 } warp)
            {
                var parts = warp.Split(',');
                if (parts.Length == 2 && int.TryParse(parts[0], out int map) && int.TryParse(parts[1], out int ent))
                {
                    if (GameHost.Instance?.Game?.RequestMapJump(map, ent) == true)
                    {
                        yield return Seconds(0.5, "warp start");
                        while (!Settled()) { Progress("waiting after warp"); yield return null; }
                        yield return Seconds(1.5, "settling warped room");
                    }
                }
            }

            // Review B185: --battle=FIELD,GROUP,FORMATION benches a party battle instead of the field room.
            if (GameSettings.Arg("battle") is { Length: > 0 } battle)
            {
                var bp = battle.Split(',');
                // --party=HEX (eight bytes, the battle party first), as the bench and pose checks take it.
                if (GameSettings.Arg("party") is { Length: 16 } party && GameHost.Instance?.Game is { } pg)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                    if (!pg.SetBattleParty(bytes)) Debug.Log("ffx party-hair: --party not written");
                }
                if (bp.Length != 3 || !int.TryParse(bp[0], out int bf) || !int.TryParse(bp[1], out int bg)
                    || !int.TryParse(bp[2], out int bn) || GameHost.Instance?.Game?.RequestBattle(bf, bg, bn) != true)
                {
                    Finish(false, "battle request failed: " + battle);
                    yield break;
                }
                double bStart = Time.realtimeSinceStartupAsDouble;
                while (!BattleSettled())
                {
                    if (Time.realtimeSinceStartupAsDouble - bStart > 60) { Finish(false, "battle never settled"); yield break; }
                    Progress("waiting for battle");
                    yield return null;
                }
                yield return Seconds(3.0, "settling battle");
            }

            int seconds = Mathf.Clamp(GameSettings.Int("selftest-hair-cost", 8), 3, 30);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var mainRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var waitRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWaitRec = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var renderRec = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpuRec = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];

            var phases = new (string Name, bool Enabled)[]
            {
                ("off-1", false),
                ("on-1", true),
                ("off-2", false),
                ("on-2", true),
            };

            try
            {
                foreach (var p in phases)
                {
                    PartyHairSettings.SetTestOverride(p.Enabled);
                    yield return Seconds(1.5, $"cost {p.Name}: warm");

                    var gapMs = new List<double>(4096);
                    var mainWorkMs = new List<double>(4096);
                    var renderMs = new List<double>(4096);
                    var gpuMs = new List<double>(4096);
                    int maxActors = 0;
                    float maxDisp = 0f;

                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gapMs.Add(Time.unscaledDeltaTime * 1000.0);
                        if (PartyHairRuntime.ActiveActors > maxActors) maxActors = PartyHairRuntime.ActiveActors;
                        if (PartyHairRuntime.LastMaxDisplacement > maxDisp) maxDisp = PartyHairRuntime.LastMaxDisplacement;

                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx);
                        if (m > 0) mainWorkMs.Add(Math.Max(0.0, m - w));

                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            renderMs.Add(renderRec.LastValue * 1e-6);

                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                                g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);
                        Progress($"cost {p.Name}");
                    }

                    string line = FormattableString.Invariant(
                        $"{p.Name} (actors={maxActors}, maxDisp={maxDisp:F3}, frames={gapMs.Count}, map={StateView3D.Instance?.MapLevel}): mainWork {Stat(mainWorkMs)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, gap {Stat(gapMs)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    Debug.Log("ffx party-hair: cost " + line);
                }
            }
            finally
            {
                if (mainRec.Valid) mainRec.Dispose();
                if (waitRec.Valid) waitRec.Dispose();
                if (gfxWaitRec.Valid) gfxWaitRec.Dispose();
                if (renderRec.Valid) renderRec.Dispose();
                if (gpuRec.Valid) gpuRec.Dispose();
                PartyHairSettings.SetTestOverride(null);
                Application.targetFrameRate = 60;
            }

            Finish(true, "party hair cost complete");
        }

        private static ProfilerRecorder TryRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name, 1); }
            catch { return default; }
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            values.Sort();
            double mean = sum / values.Count;
            double p95 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(0.95 * values.Count) - 1)];
            return FormattableString.Invariant($"{mean:F2} ms (p95 {p95:F2})");
        }

        private void Finish(bool ok, string detail)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-hair-cost: {detail})");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
