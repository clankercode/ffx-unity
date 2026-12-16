// FFXU (lane B185, hair): uncapped ABAB cost measurement (--selftest-hair-cost=S) with party on screen.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
#if UNITY_EDITOR
using Newtonsoft.Json.Linq;
#endif
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// <c>--selftest-hair-cost=S --devsave=N --assume-focus [--hair-cost-warp=MAP,ENTRANCE]</c>:
    /// Uncapped ABAB (<c>off-1, on-1, off-2, on-2</c>) cost measurement of Remastered party hair physics on a real GPU
    /// (<c>test-box --exclusive</c>), reporting main-thread work minus waits, render thread, GPU, and frame gap (mean, p95 &amp; p99).
    /// Lane B305: <c>--hair-cost-strands</c> keeps hair on in every phase and switches only the hanging strands.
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
            if (GameSettings.Flag("selftest-hair-roots"))
                new GameObject("Party hair roots check").AddComponent<PartyHairRootsSelfTest>();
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

        private static bool Settled(int targetMap = -1) =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s
            && WarpWait.IsReady(h, targetMap >= 0 ? targetMap : s.World.Map)
            && !s.World.SceneLoading && !s.World.AssetsLoading
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { ModelsPending: 0 };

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
                        double warpStart = Time.realtimeSinceStartupAsDouble;
                        while (!Settled(map))
                        {
                            if (Time.realtimeSinceStartupAsDouble - warpStart > 30) { Finish(false, "warped room never settled"); yield break; }
                            Progress("waiting after warp");
                            yield return null;
                        }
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

            bool wasProfiling = LiveLookProfile.Enabled;
            LiveLookProfile.Enabled = true;
            int driver = LiveLookProfile.Register("FFXU.LiveLook.PartyHair");
            var phases = new List<(string Name, bool Enabled, PartyHairProfile? Profile)>
            {
                ("off-1", false, null), ("on-1", true, null),
                ("off-2", false, null), ("on-2", true, null),
            };
            // Lane B305: --hair-cost-strands keeps hair on and A/Bs only the hanging strands (B185's offsets in both).
            bool strandsAB = GameSettings.Flag("hair-cost-strands");
            if (strandsAB)
            {
                phases.Clear();
                phases.Add(("strands-off-1", true, null)); phases.Add(("strands-on-1", true, null));
                phases.Add(("strands-off-2", true, null)); phases.Add(("strands-on-2", true, null));
            }
            // Profile changes always go through off, triggering the live mesh swap on both transitions.
            if (GameSettings.Flag("hair-cost-split"))
                foreach (var profile in new[] { PartyHairProfile.Yuna, PartyHairProfile.Rikku, PartyHairProfile.Kimahri })
                {
                    phases.Add(("off-" + profile.Key, false, null));
                    phases.Add(("on-" + profile.Key, true, profile));
                }

            try
            {
                foreach (var p in phases)
                {
                    PartyHairSettings.SetTestOverride(p.Enabled, p.Profile);
                    if (strandsAB) PartyHairRuntime.StrandsOff = p.Name.StartsWith("strands-off", StringComparison.Ordinal);
                    yield return Seconds(1.5, $"cost {p.Name}: warm");

                    var driverMs = new List<double>(4096);
                    long driverBytes = 0;
                    var gapMs = new List<double>(4096);
                    var mainWorkMs = new List<double>(4096);
                    var renderMs = new List<double>(4096);
                    var gpuMs = new List<double>(4096);
                    int maxActors = 0, maxStrands = 0;
                    float maxDisp = 0f;

                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        LiveLookProfile.ReadFrame(driver, Time.frameCount - 1, out double ms, out long bytes, out int calls);
                        if (calls > 0) { driverMs.Add(ms); driverBytes += bytes; }
                        gapMs.Add(Time.unscaledDeltaTime * 1000.0);
                        if (PartyHairRuntime.ActiveActors > maxActors) maxActors = PartyHairRuntime.ActiveActors;
                        if (PartyHairRuntime.LastMaxDisplacement > maxDisp) maxDisp = PartyHairRuntime.LastMaxDisplacement;
                        if (PartyHairRuntime.ActiveStrands > maxStrands) maxStrands = PartyHairRuntime.ActiveStrands;

                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx);
                        if (m > 0) mainWorkMs.Add(Math.Max(0.0, m - w));

                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            renderMs.Add(renderRec.LastValue * 1e-6);

                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g > 0) gpuMs.Add(g);
                        Progress($"cost {p.Name}");
                    }

                    string line = FormattableString.Invariant(
                        $"{p.Name} (actors={maxActors}, strands={maxStrands}, maxDisp={maxDisp:F3}, frames={gapMs.Count}, map={StateView3D.Instance?.MapLevel}): driver {Stat(driverMs)} ({driverBytes} B/{driverMs.Count} frames), mainWork {Stat(mainWorkMs)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, gap {Stat(gapMs)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    Debug.Log("ffx party-hair: cost " + line);
                }
            }
            finally
            {
                LiveLookProfile.Enabled = wasProfiling;
                if (mainRec.Valid) mainRec.Dispose();
                if (waitRec.Valid) waitRec.Dispose();
                if (gfxWaitRec.Valid) gfxWaitRec.Dispose();
                if (renderRec.Valid) renderRec.Dispose();
                if (gpuRec.Valid) gpuRec.Dispose();
                PartyHairSettings.SetTestOverride(null);
                if (strandsAB) PartyHairRuntime.StrandsOff = false;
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
            double p99 = values[(int)Math.Ceiling(0.99 * values.Count) - 1];
            return FormattableString.Invariant($"{mean:F3} ms (p95 {p95:F3}, p99 {p99:F3})");
        }

        private void Finish(bool ok, string detail)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-hair-cost: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }

    /// <summary>
    /// Lane B198 (hair-roots): live measurement of hair strand root offsets from their skinned head-bone positions
    /// across party characters (battle and field, Remastered and Classic, x1/x2/x4) plus optional 60 fps close-up
    /// capture (<c>--selftest-hair-roots</c>). Zero cost when not passed.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class PartyHairRootsSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 15;
        // Field and swapped HD models bind their hair driver after the room settles; the clip waits this long for it.
        private const double ClipTargetWaitSeconds = 10;
        private static readonly int
            HairActiveId = Shader.PropertyToID("_FfxuHairActive"),
            HairDisp0Id = Shader.PropertyToID("_FfxuHairDisp0"),
            HairDisp1Id = Shader.PropertyToID("_FfxuHairDisp1"),
            HairDisp2Id = Shader.PropertyToID("_FfxuHairDisp2"),
            HairDisp3Id = Shader.PropertyToID("_FfxuHairDisp3"),
            HairHeadId = Shader.PropertyToID("_FfxuHairHead");

        private double _progress;
        private string _where = "starting";
        private bool _finish;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        private sealed class StrandProbe
        {
            public int Submesh;
            public int ComponentIndex;
            public int[] RootVerts = Array.Empty<int>();
            public int[] TipVerts = Array.Empty<int>();
            public bool IsFront;
            public bool IsUpright;
            public int SharedOpaqueCount;
            public float MaxGeo;
        }

        private sealed class MeshProbe
        {
            public Mesh Mesh = null!;
            public int HeadBone;
            public Matrix4x4 HeadBindPose;
            public Vector3[] Vertices = Array.Empty<Vector3>();
            public Vector2[] Uv4 = Array.Empty<Vector2>();
            public Vector2[] Uv5 = Array.Empty<Vector2>();
            public List<StrandProbe> Strands = new List<StrandProbe>();
            /// <summary>Independent geometric scalp-contact &amp; bone-seam root vertices per hair submesh (not derived from AnalyzeStrands).</summary>
            public List<(int Submesh, int[] Verts)> IndependentRoots = new List<(int, int[])>();
        }

        private sealed class ActorAccum
        {
            public string Model = "";
            public string Visual = "";
            public string ProfileKey = "";
            public int Strands;
            public int RootVertCount;
            public float MaxRootWeight;
            public float MaxRootOffset;
            public float MaxTipOffset;
            public double SumTipOffset;
            public int Frames;
            public readonly List<float> PerFrameMaxRootOffset = new List<float>(256);
            public float FrontMaxRootWeight;
            public float FrontMaxRootOffset;
            public float FrontMaxTipOffset;
        }

        private readonly Dictionary<Mesh, MeshProbe> _meshProbes = new Dictionary<Mesh, MeshProbe>();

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

        private static bool Settled(int targetMap = -1) =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s
            && WarpWait.IsReady(h, targetMap >= 0 ? targetMap : s.World.Map)
            && !s.World.SceneLoading && !s.World.AssetsLoading
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { ModelsPending: 0 };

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
            yield return Seconds(1.2, "settling");

            if (GameSettings.Arg("hair-roots-warp") is { Length: > 0 } warp)
            {
                var parts = warp.Split(',');
                if (parts.Length == 2 && int.TryParse(parts[0], out int map) && int.TryParse(parts[1], out int ent))
                {
                    if (GameHost.Instance?.Game?.RequestMapJump(map, ent) == true)
                    {
                        yield return Seconds(0.5, "warp start");
                        double warpStart = Time.realtimeSinceStartupAsDouble;
                        while (!Settled(map))
                        {
                            if (Time.realtimeSinceStartupAsDouble - warpStart > 30) { Finish(false, "warped room never settled"); yield break; }
                            Progress("waiting after warp");
                            yield return null;
                        }
                        yield return Seconds(1.5, "settling warped room");
                    }
                }
            }

            bool inBattle = false;
            if (GameSettings.Arg("battle") is { Length: > 0 } battle)
            {
                inBattle = true;
                var bp = battle.Split(',');
                if (GameSettings.Arg("party") is { Length: 16 } party && GameHost.Instance?.Game is { } pg)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                    if (!pg.SetBattleParty(bytes)) Debug.Log("ffx hair-roots: --party not written");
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
                yield return Seconds(2.5, "settling battle");
            }

            string mode = inBattle ? "battle" : "field";
            float phaseSec = ParseFloatArg("hair-roots-seconds", 2.0f);
            float[] speeds = ParseSpeeds(GameSettings.Arg("hair-roots-speeds") ?? "1,2,4");
            bool[] looks = ParseLooks(GameSettings.Arg("hair-roots-looks") ?? "remastered,classic");
            bool expectPinned = GameSettings.Flag("hair-roots-expect-pinned");
            var failures = new List<string>();

            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            if (host == null || world == null) { Finish(false, "missing host/world"); yield break; }

            // Optional close-up 60 fps clip capture in Remastered x1 before changing look/speed.
            if (GameSettings.Arg("hair-roots-clip") is { Length: > 0 } clipDir)
            {
                if (!LiveLook.Pinned) LiveLook.Set(false, "hair-roots-clip");
                host.Game?.SetSpeed(1.0);
                yield return Seconds(0.5, "clip settle");
                string targetModel = GameSettings.Arg("hair-roots-clip-model") ?? "c007";
                float clipSec = ParseFloatArg("hair-roots-clip-seconds", 3.0f);
                yield return CaptureCloseUpClip(host, world, clipDir, targetModel, clipSec);
            }

            // Review fix (B198): the first field phase sampled before any party model had bound its hair driver
            // ("0 party hair actors sampled" on kino07 and HD kami01); wait for one first, as the clip does.
            double hairUntil = Time.realtimeSinceStartupAsDouble + ClipTargetWaitSeconds;
            while (!AnyPartyHairBound(host, world) && Time.realtimeSinceStartupAsDouble < hairUntil)
            {
                Progress("waiting for party hair");
                yield return null;
            }

            foreach (bool classic in looks)
            {
                if (!LiveLook.Pinned) LiveLook.Set(classic, "selftest-hair-roots");
                else if (LiveLook.Classic != classic) continue;
                string lookLabel = classic ? "Classic" : "Remastered";

                foreach (float spd in speeds)
                {
                    host.Game?.SetSpeed(spd);
                    // Wait ~0.6s for spring to reach steady motion at this speed.
                    yield return Seconds(0.6, $"{lookLabel} {spd}x warm");

                    var accums = new Dictionary<ushort, ActorAccum>();
                    double end = Time.realtimeSinceStartupAsDouble + phaseSec;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return new WaitForEndOfFrame();
                        Progress($"{lookLabel} {spd}x sample");
                        SampleFrame(host, world, accums);
                    }

                    if (expectPinned && accums.Count == 0)
                        failures.Add($"{mode} {lookLabel} {spd}x: 0 party hair actors sampled");

                    foreach (var kv in accums)
                    {
                        var a = kv.Value;
                        a.PerFrameMaxRootOffset.Sort();
                        float p95 = a.PerFrameMaxRootOffset.Count > 0
                            ? a.PerFrameMaxRootOffset[Math.Min(a.PerFrameMaxRootOffset.Count - 1, (int)Math.Ceiling(0.95 * a.PerFrameMaxRootOffset.Count) - 1)]
                            : 0f;
                        double meanTip = a.Frames > 0 ? a.SumTipOffset / a.Frames : 0.0;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx hair-roots: actor={0} visual={1} profile={2} mode={3} look={4} speed={5:F0}x strands={6} rootVerts={7} maxRootW={8:F4} maxRootOff={9:F4} p95RootOff={10:F4} maxTipOff={11:F4} meanTipOff={12:F4} frontRootW={13:F4} frontRootOff={14:F4} frontTipOff={15:F4} frames={16} map={17}",
                            a.Model, a.Visual, a.ProfileKey, mode, lookLabel, spd, a.Strands, a.RootVertCount,
                            a.MaxRootWeight, a.MaxRootOffset, p95, a.MaxTipOffset, meanTip,
                            a.FrontMaxRootWeight, a.FrontMaxRootOffset, a.FrontMaxTipOffset, a.Frames, world.MapLevel));

                        if (expectPinned)
                        {
                            float limit = classic ? 0.0005f : 0.002f;
                            if (a.MaxRootOffset > limit)
                                failures.Add($"{a.Model}/{a.Visual} {mode} {lookLabel} {spd}x: maxRootOff={a.MaxRootOffset:F4} > {limit:F4}");
                            if (classic && a.MaxTipOffset > 0.0005f)
                                failures.Add($"{a.Model}/{a.Visual} {mode} Classic {spd}x: hair moved in Classic (maxTipOff={a.MaxTipOffset:F4})");
                        }
                    }
                }
            }

            host.Game?.SetSpeed(1.0);
            world.CloseUp = null;
            world.CloseUpFov = 30f;

            if (failures.Count > 0)
                Finish(false, string.Join("; ", failures));
            else
                Finish(true, $"hair roots measured ({mode}, map={world.MapLevel})");
        }

        private static bool AnyPartyHairBound(GameHost host, StateView3D world)
        {
            var actors = host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i].Actor;
                if (!actors[i].Shown || a.Hidden != 0 || a.Parent >= 0) continue;
                string model = a.Model ?? "";
                string visual = world.VisualModelName(a.Slot) ?? model;
                if (PartyHairProfile.ForModel(visual) == null && PartyHairProfile.ForModel(model) == null) continue;
                var inst = world.ActorModel(a.Slot);
                if (inst?.HairInfo != null && inst.HairRenderer != null) return true;
            }
            return false;
        }

        private IEnumerator CaptureCloseUpClip(GameHost host, StateView3D world, string dir, string targetModel, float seconds)
        {
            string fullDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(fullDir);

            // Locate target actor with HairInfo + HairRenderer. Review fix (B198): field models (and swapped HD models)
            // bind their hair a few frames to seconds after the room settles, so a single look missed every field clip;
            // keep looking for up to ClipTargetWaitSeconds before giving up. Lane B442: a replacement model (FFX-2
            // x2_*) has no HairInfo (its hair is bone chains), so the clip follows its rig's canonical Head bone instead.
            Transform? headBone = null;
            PartyHairMeshInfo? info = null;
            double findUntil = Time.realtimeSinceStartupAsDouble + ClipTargetWaitSeconds;
            while (true)
            {
                var actors = host.View.Actors();
                for (int i = 0; i < actors.Count; i++)
                {
                    var f = actors[i];
                    if (!f.Shown || f.Actor.Hidden != 0 || f.Actor.Parent >= 0) continue;
                    string m = f.Actor.Model ?? "";
                    string vis = world.VisualModelName(f.Actor.Slot) ?? m;
                    if (!m.Equals(targetModel, StringComparison.OrdinalIgnoreCase) && !vis.Equals(targetModel, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var inst = world.ActorModel(f.Actor.Slot);
                    if (inst?.HairInfo != null && inst.HairRenderer != null)
                    {
                        var bones = inst.HairRenderer.bones;
                        if (bones != null && (uint)inst.HairInfo.HeadUnityBone < (uint)bones.Length)
                        {
                            headBone = bones[inst.HairInfo.HeadUnityBone];
                            info = inst.HairInfo;
                            break;
                        }
                    }
                    if (world.RigView(f.Actor.Slot) is { Mapped: true } rv
                        && rv.Bone(Animation.CanonicalRig.Head) is { } rigHead)
                    {
                        headBone = rigHead;
                        break;
                    }
                }
                if (headBone != null || Time.realtimeSinceStartupAsDouble >= findUntil) break;
                Progress($"waiting for clip target {targetModel}");
                yield return null;
            }

            if (headBone == null)
            {
                Debug.LogWarning($"ffx hair-roots: clip target '{targetModel}' not found with HairInfo or a rig head");
                yield break;
            }

            // Head centre and the face's forward axis: from the hair mesh's bind pose, or (a replacement model) the rig
            // head bone with the actor root's facing (Unity forward is the face side on the retargeted rigs).
            Vector3 HeadCentre(Transform hb) => info != null
                ? (hb.localToWorldMatrix * info.HeadBindPose).MultiplyPoint3x4(info.HeadCenterBind)
                : hb.position;
            Vector3 headCenter = HeadCentre(headBone);
            Vector3 faceFwd;
            if (info != null)
                faceFwd = (headBone.localToWorldMatrix * info.HeadBindPose).MultiplyVector(new Vector3(0f, 0f, -1f));
            else
                faceFwd = headBone.root != null ? headBone.root.forward : headBone.forward;
            faceFwd.y = 0f;
            if (faceFwd.sqrMagnitude < 1e-6f) faceFwd = Vector3.forward;
            faceFwd.Normalize();
            // Lane B442: --hair-roots-clip-yaw=DEG turns the view about the head (180 looks at the back hair) and
            // --hair-roots-clip-dist=D pulls the camera out so a walk and its swinging hair stay in frame.
            float yawDeg = 15f;
            if (GameSettings.Arg("hair-roots-clip-yaw") is { Length: > 0 } yawArg
                && float.TryParse(yawArg, NumberStyles.Float, CultureInfo.InvariantCulture, out float yawParsed))
                yawDeg = yawParsed;
            float camDist = ParseFloatArg("hair-roots-clip-dist", 7.8f);
            Vector3 viewDir = Quaternion.AngleAxis(yawDeg, Vector3.up) * faceFwd;
            // Frame forehead/fringe closely from slightly off-center (15 deg right, slightly above brow).
            Vector3 at = headCenter + Vector3.up * 0.25f;
            Vector3 from = at + (viewDir + Vector3.up * 0.14f).normalized * camDist;

            // Lane B442: --hair-roots-clip-walk drives the leader with the synthetic stick through the clip: a third
            // standing, a third walking forward, a sixth turning hard, then a stop (the stop's follow-through shows).
            bool walkClip = GameSettings.Flag("hair-roots-clip-walk");
            float clipSpeed = ParseFloatArg("hair-roots-clip-speed", 1f);
            if (clipSpeed != 1f) host.Game?.SetSpeed(clipSpeed);

            // Hide battle HUD during close-up so fringe is unobstructed.
            var docs = UnityEngine.Object.FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None);
            var prevDocDisplay = new List<(UnityEngine.UIElements.VisualElement Root, UnityEngine.UIElements.StyleEnum<UnityEngine.UIElements.DisplayStyle> Prev)>();
            for (int i = 0; i < docs.Length; i++)
            {
                if (docs[i] != null && docs[i].rootVisualElement != null)
                {
                    prevDocDisplay.Add((docs[i].rootVisualElement, docs[i].rootVisualElement.style.display));
                    docs[i].rootVisualElement.style.display = UnityEngine.UIElements.DisplayStyle.None;
                }
            }

            int prevTargetFps = Application.targetFrameRate;
            int prevVsync = QualitySettings.vSyncCount;
            int totalFrames = Mathf.Clamp(Mathf.RoundToInt(seconds * 60f), 30, 360);
            int saved = 0;
            var rawFrames = new List<(byte[] Pixels, int W, int H)>(totalFrames);
            var activeRts = new List<RenderTexture>(4);
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                world.CloseUpFov = 22f;
                world.CloseUp = (from, at);
                for (int w = 0; w < 6; w++) yield return null;

                // Capture every rendered frame via non-blocking async GPU readback (no mid-loop PNG encode stalls).
                int pending = 0;
                for (int fi = 0; fi < totalFrames; fi++)
                {
                    yield return new WaitForEndOfFrame();
                    Progress($"clip capture {fi}/{totalFrames}");
                    if (walkClip)
                    {
                        int third = totalFrames / 3;
                        GameInput.SyntheticStick = fi < third ? Vector2.zero
                            : fi < 2 * third ? new Vector2(0f, 1f)
                            : fi < 2 * third + totalFrames / 6 ? new Vector2(1f, 0.2f)
                            : Vector2.zero;
                    }
                    // Review fix (B198): follow the head (fixed view direction), so a walking field character
                    // stays in frame; the bound camera takes effect from the next rendered frame.
                    if (headBone != null)
                    {
                        Vector3 nowAt = HeadCentre(headBone) + Vector3.up * 0.25f;
                        world.CloseUp = (nowAt + (from - at), nowAt);
                    }
                    var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                    activeRts.Add(rt);
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    int w = rt.width, h = rt.height;
                    int slot = rawFrames.Count;
                    rawFrames.Add((Array.Empty<byte>(), w, h));
                    pending++;
                    AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                    {
                        try
                        {
                            if (!request.hasError)
                            {
                                var raw = request.GetData<byte>();
                                var pixels = new byte[w * h * 4];
                                if (SystemInfo.graphicsUVStartsAtTop)
                                {
                                    int stride = w * 4;
                                    for (int y = 0; y < h; y++)
                                        NativeArray<byte>.Copy(raw, (h - 1 - y) * stride, pixels, y * stride, stride);
                                }
                                else
                                {
                                    raw.CopyTo(pixels);
                                }
                                rawFrames[slot] = (pixels, w, h);
                            }
                        }
                        finally
                        {
                            RenderTexture.ReleaseTemporary(rt);
                            activeRts.Remove(rt);
                            pending--;
                        }
                    });
                }

                double flushDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
                while (pending > 0 && Time.realtimeSinceStartupAsDouble < flushDeadline)
                {
                    Progress($"clip readback flush ({pending})");
                    yield return null;
                }

                for (int fi = 0; fi < rawFrames.Count; fi++)
                {
                    var rf = rawFrames[fi];
                    if (rf.Pixels.Length == 0) continue;
                    Progress($"clip encode {fi}/{rawFrames.Count}");
                    using var nat = new NativeArray<byte>(rf.Pixels, Allocator.Temp);
                    using var png = ImageConversion.EncodeNativeArrayToPNG(nat, GraphicsFormat.R8G8B8A8_SRGB, (uint)rf.W, (uint)rf.H);
                    File.WriteAllBytes(Path.Combine(fullDir, $"frame_{saved:D4}.png"), png.ToArray());
                    saved++;
                    if ((fi & 15) == 15) yield return null;
                }
            }
            finally
            {
                if (walkClip) GameInput.SyntheticStick = Vector2.zero;
                if (clipSpeed != 1f) host.Game?.SetSpeed(1.0);
                for (int i = 0; i < activeRts.Count; i++)
                    if (activeRts[i] != null) RenderTexture.ReleaseTemporary(activeRts[i]);
                activeRts.Clear();
                world.CloseUp = null;
                world.CloseUpFov = 30f;
                QualitySettings.vSyncCount = prevVsync;
                Application.targetFrameRate = prevTargetFps;
                for (int i = 0; i < prevDocDisplay.Count; i++)
                    if (prevDocDisplay[i].Root != null) prevDocDisplay[i].Root.style.display = prevDocDisplay[i].Prev;
            }

            Debug.Log($"ffx hair-roots: clip saved {saved} frames (60 fps) of {targetModel} to {fullDir}");
        }

        // Probe acquired sheets separately: not all pins are rigid to the head (e.g. neck skin).
        // Measure the added motion relative to their own skin, and check for competing atlas writes.
        internal sealed class SheetProbe
        {
            private readonly MaterialPropertyBlock _props = new();
            private readonly List<(SkinnedMeshRenderer Skin, Mesh Mesh, int Slot, Vector4[] Pins)> _sheets = new();
            private int _pins, _frames, _inactive, _atlas;
            private float _maxOffset, _maxWeight;

            internal SheetProbe(ClassicLibrary.Instance model)
            {
                foreach (var item in model.Cloth)
                {
                    if (!item.HairSurface || item.Renderer is not SkinnedMeshRenderer skin) continue;
                    var mesh = skin.sharedMesh;
                    var colors = mesh.colors32;
                    var mask = mesh.uv3;
                    var u = mesh.uv5;
                    var v = mesh.uv6;
                    var pins = new List<Vector4>();
                    foreach (int i in new HashSet<int>(mesh.GetTriangles(item.Submesh)))
                    {
                        if (item.DisplacementGroup == null ? colors[i].r > 76 : mask[i].y > .001f) continue;
                        var guide = new Vector4(u[i].x, u[i].y, v[i].x, v[i].y);
                        _maxWeight = Mathf.Max(_maxWeight, guide.magnitude);
                        pins.Add(guide);
                    }
                    _pins += pins.Count;
                    _sheets.Add((skin, mesh, item.Submesh, pins.ToArray()));
                }
            }

            internal void Sample()
            {
                _frames++;
                foreach (var (skin, mesh, slot, pins) in _sheets)
                {
                    if (skin == null || skin.sharedMesh != mesh) { _inactive++; continue; }
                    skin.GetPropertyBlock(_props, slot);
                    if (_props.GetVector("_ClothBase").y > .5f) _atlas++;
                    if (_props.GetFloat(HairActiveId) <= .5f) { _inactive++; continue; }
                    Vector3 a = _props.GetVector(HairDisp0Id), b = _props.GetVector(HairDisp1Id);
                    Vector3 c = _props.GetVector(HairDisp2Id), d = _props.GetVector(HairDisp3Id);
                    foreach (var w in pins)
                        _maxOffset = Mathf.Max(_maxOffset, (a*w.x + b*w.y + c*w.z + d*w.w).magnitude);
                }
            }

            internal void Report(string name) => Debug.Log($"ffx hair sheets: {name} frames={_frames} sheets={_sheets.Count} pins={_pins} maxWeight={_maxWeight:F6} maxAdded={_maxOffset:F6} inactive={_inactive} atlas={_atlas}");
        }

        private void SampleFrame(GameHost host, StateView3D world, Dictionary<ushort, ActorAccum> accums)
        {
            var actors = host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                var f = actors[i];
                var a = f.Actor;
                if (!f.Shown || a.Hidden != 0 || a.Parent >= 0 || a.Alpha <= 0.01f) continue;

                string modelName = a.Model ?? "";
                string visualName = world.VisualModelName(a.Slot) ?? modelName;
                var profile = PartyHairProfile.ForModel(visualName) ?? PartyHairProfile.ForModel(modelName);
                if (profile == null) continue;

                var inst = world.ActorModel(a.Slot);
                if (inst == null) continue;

                SkinnedMeshRenderer? smr = inst.HairRenderer;
                PartyHairMeshInfo? info = inst.HairInfo;
                if (smr == null || info == null) continue;

                var mesh = smr.sharedMesh;
                if (mesh == null) continue;

                var probe = GetOrBuildProbe(mesh, smr.sharedMaterials, info, profile);
                if (probe == null || probe.Strands.Count == 0) continue;

                var bones = smr.bones;
                if (bones == null || (uint)probe.HeadBone >= (uint)bones.Length || bones[probe.HeadBone] == null) continue;
                Matrix4x4 b2w = bones[probe.HeadBone].localToWorldMatrix * probe.HeadBindPose;

                if (!accums.TryGetValue(a.Slot, out var acc))
                {
                    int rvCount = 0;
                    for (int si = 0; si < probe.Strands.Count; si++) rvCount += probe.Strands[si].RootVerts.Length;
                    acc = new ActorAccum
                    {
                        Model = modelName,
                        Visual = visualName,
                        ProfileKey = profile.Key,
                        Strands = probe.Strands.Count,
                        RootVertCount = rvCount,
                    };
                    accums[a.Slot] = acc;
                }

                float frameMaxRoot = 0f;
                float frameMaxTip = 0f;

                // Evaluate per submesh live MPB
                for (int si = 0; si < probe.Strands.Count; si++)
                {
                    var st = probe.Strands[si];
                    smr.GetPropertyBlock(_block, st.Submesh);
                    float active = _block.GetFloat(HairActiveId);
                    Vector3 d0 = _block.GetVector(HairDisp0Id);
                    Vector3 d1 = _block.GetVector(HairDisp1Id);
                    Vector3 d2 = _block.GetVector(HairDisp2Id);
                    Vector3 d3 = _block.GetVector(HairDisp3Id);
                    Vector4 headSphere = _block.GetVector(HairHeadId);

                    for (int ri = 0; ri < st.RootVerts.Length; ri++)
                    {
                        int vi = st.RootVerts[ri];
                        float wSum = EvalVertexOffset(probe, vi, b2w, active, d0, d1, d2, d3, headSphere, out float off);
                        if (wSum > acc.MaxRootWeight) acc.MaxRootWeight = wSum;
                        if (off > frameMaxRoot) frameMaxRoot = off;
                        if (st.IsFront)
                        {
                            if (wSum > acc.FrontMaxRootWeight) acc.FrontMaxRootWeight = wSum;
                            if (off > acc.FrontMaxRootOffset) acc.FrontMaxRootOffset = off;
                        }
                    }

                    for (int ti = 0; ti < st.TipVerts.Length; ti++)
                    {
                        int vi = st.TipVerts[ti];
                        EvalVertexOffset(probe, vi, b2w, active, d0, d1, d2, d3, headSphere, out float off);
                        if (off > frameMaxTip) frameMaxTip = off;
                        if (st.IsFront && off > acc.FrontMaxTipOffset) acc.FrontMaxTipOffset = off;
                    }
                }

                // Also evaluate independent geometric scalp-contact & bone-seam vertices (not from AnalyzeStrands).
                for (int ii = 0; ii < probe.IndependentRoots.Count; ii++)
                {
                    var (subIdx, vertsInd) = probe.IndependentRoots[ii];
                    smr.GetPropertyBlock(_block, subIdx);
                    float active = _block.GetFloat(HairActiveId);
                    Vector3 d0 = _block.GetVector(HairDisp0Id);
                    Vector3 d1 = _block.GetVector(HairDisp1Id);
                    Vector3 d2 = _block.GetVector(HairDisp2Id);
                    Vector3 d3 = _block.GetVector(HairDisp3Id);
                    Vector4 headSphere = _block.GetVector(HairHeadId);
                    for (int viIdx = 0; viIdx < vertsInd.Length; viIdx++)
                    {
                        float wSum = EvalVertexOffset(probe, vertsInd[viIdx], b2w, active, d0, d1, d2, d3, headSphere, out float off);
                        if (wSum > acc.MaxRootWeight) acc.MaxRootWeight = wSum;
                        if (off > frameMaxRoot) frameMaxRoot = off;
                    }
                }

                if (frameMaxRoot > acc.MaxRootOffset) acc.MaxRootOffset = frameMaxRoot;
                if (frameMaxTip > acc.MaxTipOffset) acc.MaxTipOffset = frameMaxTip;
                acc.SumTipOffset += frameMaxTip;
                acc.PerFrameMaxRootOffset.Add(frameMaxRoot);
                acc.Frames++;
            }
        }

        private static float EvalVertexOffset(
            MeshProbe probe,
            int vi,
            in Matrix4x4 bindToWorld,
            float hairActive,
            Vector3 d0, Vector3 d1, Vector3 d2, Vector3 d3,
            Vector4 headSphere,
            out float offset)
        {
            Vector2 u4 = vi < probe.Uv4.Length ? probe.Uv4[vi] : Vector2.zero;
            Vector2 u5 = vi < probe.Uv5.Length ? probe.Uv5[vi] : Vector2.zero;
            float wSum = u4.x + u4.y + u5.x + u5.y;
            if (hairActive <= 0.5f || wSum <= 1e-4f)
            {
                offset = 0f;
                return wSum;
            }
            Vector3 baseWS = bindToWorld.MultiplyPoint3x4(probe.Vertices[vi]);
            Vector3 hd = d0 * u4.x + d1 * u4.y + d2 * u5.x + d3 * u5.y;
            Vector3 finalWS = baseWS + hd;
            float headR = headSphere.w;
            if (headR > 0.01f)
            {
                Vector3 hc = new Vector3(headSphere.x, headSphere.y, headSphere.z);
                float minR = Mathf.Min(headR, (baseWS - hc).magnitude);
                Vector3 rel = finalWS - hc;
                float d2Sq = rel.sqrMagnitude;
                if (d2Sq > 1e-6f && d2Sq < minR * minR)
                    finalWS = hc + rel * (minR / Mathf.Sqrt(d2Sq));
            }
            offset = (finalWS - baseWS).magnitude;
            return wSum;
        }

        private MeshProbe? GetOrBuildProbe(Mesh mesh, Material[]? mats, PartyHairMeshInfo? info, PartyHairProfile profile)
        {
            if (_meshProbes.TryGetValue(mesh, out var cached)) return cached;

            var verts = mesh.vertices;
            int vCount = verts.Length;
            var weights = mesh.boneWeights;
            var binds = mesh.bindposes;
            if (vCount == 0 || weights.Length != vCount || binds.Length == 0) return null;

            int headBone = info != null ? info.HeadUnityBone : -1;
            int[] hairSubs = info != null ? info.HairSubmeshes : Array.Empty<int>();
            if (headBone < 0 || hairSubs.Length == 0) return null;

            Matrix4x4 headBind = binds[headBone];
            Matrix4x4 headInv = headBind.inverse;
            Vector3 headPos = new Vector3(headInv.m03, headInv.m13, headInv.m23);

            var strands = PartyHairMeshPrep.AnalyzeStrands(
                mesh, mats, null, headBone, headPos, hairSubs, profile,
                out _, out _, out _);

            var uv4L = new List<Vector2>(vCount);
            var uv5L = new List<Vector2>(vCount);
            mesh.GetUVs(4, uv4L);
            mesh.GetUVs(5, uv5L);

            var probe = new MeshProbe
            {
                Mesh = mesh,
                HeadBone = headBone,
                HeadBindPose = headBind,
                Vertices = verts,
                Uv4 = uv4L.Count == vCount ? uv4L.ToArray() : new Vector2[vCount],
                Uv5 = uv5L.Count == vCount ? uv5L.ToArray() : new Vector2[vCount],
            };

            for (int si = 0; si < strands.Count; si++)
            {
                var s = strands[si];
                probe.Strands.Add(new StrandProbe
                {
                    Submesh = s.Submesh,
                    ComponentIndex = si,
                    RootVerts = s.RootVertices,
                    TipVerts = s.TipVertices,
                    IsFront = s.IsFront,
                    IsUpright = s.IsUpright,
                    SharedOpaqueCount = s.SharedOpaqueCount,
                    MaxGeo = s.MaxGeoDistance,
                });
            }

            // Build independent geometric scalp-contact & bone-seam root sets per hair submesh.
            var hairSubSet = new HashSet<int>(hairSubs);
            var opaqueHeadPts = new List<Vector3>(256);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (hairSubSet.Contains(s)) continue;
                if (mats != null && s < mats.Length && mats[s] != null
                    && mats[s].HasProperty("_AlphaThreshold") && mats[s].GetFloat("_AlphaThreshold") > 0.05f)
                    continue;
                var tris = mesh.GetTriangles(s);
                var seenOp = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !seenOp.Add(vi)) continue;
                    Vector3 p = verts[vi];
                    if (p.y <= headPos.y + 1.5f && Mathf.Abs(p.x - headPos.x) < 2.4f && Mathf.Abs(p.z - headPos.z) < 2.4f)
                        opaqueHeadPts.Add(p);
                }
            }
            const float indScalpSq = 0.025f * 0.025f;
            for (int hi = 0; hi < hairSubs.Length; hi++)
            {
                int s = hairSubs[hi];
                var tris = mesh.GetTriangles(s);
                var isHead = new bool[vCount];
                var subSeen = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti++)
                {
                    int vi = tris[ti];
                    if ((uint)vi >= (uint)vCount || !subSeen.Add(vi)) continue;
                    var bw = weights[vi];
                    float hw = (bw.boneIndex0 == headBone ? bw.weight0 : 0f)
                        + (bw.boneIndex1 == headBone ? bw.weight1 : 0f)
                        + (bw.boneIndex2 == headBone ? bw.weight2 : 0f)
                        + (bw.boneIndex3 == headBone ? bw.weight3 : 0f);
                    if (hw >= 0.70f && verts[vi].y <= headPos.y + 3.2f) isHead[vi] = true;
                }
                var indSet = new HashSet<int>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                    if ((uint)a >= (uint)vCount || (uint)b >= (uint)vCount || (uint)c >= (uint)vCount) continue;
                    bool ha = isHead[a], hb = isHead[b], hc = isHead[c];
                    if ((ha || hb || hc) && !(ha && hb && hc))
                    {
                        if (ha) indSet.Add(a);
                        if (hb) indSet.Add(b);
                        if (hc) indSet.Add(c);
                    }
                }
                foreach (int vi in subSeen)
                {
                    if (!isHead[vi] || indSet.Contains(vi)) continue;
                    Vector3 p = verts[vi];
                    for (int oi = 0; oi < opaqueHeadPts.Count; oi++)
                    {
                        if ((p - opaqueHeadPts[oi]).sqrMagnitude <= indScalpSq)
                        {
                            indSet.Add(vi);
                            break;
                        }
                    }
                }
                if (indSet.Count > 0)
                {
                    var arr = new int[indSet.Count];
                    indSet.CopyTo(arr);
                    probe.IndependentRoots.Add((s, arr));
                }
            }

            _meshProbes[mesh] = probe;
            return probe;
        }

        private static float ParseFloatArg(string name, float fallback)
        {
            string? s = GameSettings.Arg(name);
            return !string.IsNullOrEmpty(s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0f ? v : fallback;
        }

        private static float[] ParseSpeeds(string spec)
        {
            var list = new List<float>(4);
            var parts = spec.Split(',');
            for (int i = 0; i < parts.Length; i++)
                if (float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0f)
                    list.Add(v);
            return list.Count > 0 ? list.ToArray() : new[] { 1f, 2f, 4f };
        }

        private static bool[] ParseLooks(string spec)
        {
            var list = new List<bool>(2);
            var parts = spec.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim().ToLowerInvariant();
                if (t == "remastered" || t == "rem") list.Add(false);
                else if (t == "classic" || t == "cla") list.Add(true);
            }
            return list.Count > 0 ? list.ToArray() : new[] { false, true };
        }

        private void Finish(bool ok, string detail)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-hair-roots: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }

#if UNITY_EDITOR
        /// <summary>EditMode census test helper: loads a cached character GLB's primary skinned mesh with glTFast X-mirror.</summary>
        internal static Mesh LoadGlbPrimaryMeshForTest(string path, out Material[] materials, out bool[] clothMask)
        {
            byte[] data = File.ReadAllBytes(path);
            int jsonLen = BitConverter.ToInt32(data, 12);
            var json = JObject.Parse(Encoding.UTF8.GetString(data, 20, jsonLen));
            int binOff = 20 + jsonLen;
            int binStart = binOff + 8;

            var accessors = (JArray)json["accessors"]!;
            var bufferViews = (JArray)json["bufferViews"]!;
            var gltfMats = (JArray?)json["materials"];
            var prims = (JArray)json["meshes"]![0]!["primitives"]!;

            var skin = (JObject)json["skins"]![0]!;
            int ibmAcc = skin["inverseBindMatrices"]!.Value<int>();
            var rawIbms = ReadFloatArray(data, binStart, accessors, bufferViews, ibmAcc, 16);
            int boneCount = rawIbms.Length / 16;
            var bindposes = new Matrix4x4[boneCount];
            var mirror = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
            for (int b = 0; b < boneCount; b++)
            {
                int o = b * 16;
                var m = new Matrix4x4
                {
                    m00 = rawIbms[o + 0],  m10 = rawIbms[o + 1],  m20 = rawIbms[o + 2],  m30 = rawIbms[o + 3],
                    m01 = rawIbms[o + 4],  m11 = rawIbms[o + 5],  m21 = rawIbms[o + 6],  m31 = rawIbms[o + 7],
                    m02 = rawIbms[o + 8],  m12 = rawIbms[o + 9],  m22 = rawIbms[o + 10], m32 = rawIbms[o + 11],
                    m03 = rawIbms[o + 12], m13 = rawIbms[o + 13], m23 = rawIbms[o + 14], m33 = rawIbms[o + 15],
                };
                bindposes[b] = mirror * m * mirror;
            }

            var allVerts = new List<Vector3>(8192);
            var allWeights = new List<BoneWeight>(8192);
            var subTris = new int[prims.Count][];
            materials = new Material[prims.Count];
            clothMask = new bool[prims.Count];
            var charShader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            var clothShader = Resources.Load<Shader>("ClassicCloth") ?? Shader.Find("FFXU/Classic/Cloth");

            for (int pi = 0; pi < prims.Count; pi++)
            {
                var p = (JObject)prims[pi];
                var attrs = (JObject)p["attributes"]!;
                int baseV = allVerts.Count;
                float[] pos = ReadFloatArray(data, binStart, accessors, bufferViews, attrs["POSITION"]!.Value<int>(), 3);
                int[] joints = ReadIntArray(data, binStart, accessors, bufferViews, attrs["JOINTS_0"]!.Value<int>(), 4);
                float[] wts = ReadFloatArray(data, binStart, accessors, bufferViews, attrs["WEIGHTS_0"]!.Value<int>(), 4);
                int[] idx = ReadIntArray(data, binStart, accessors, bufferViews, p["indices"]!.Value<int>(), 1);

                int vc = pos.Length / 3;
                for (int i = 0; i < vc; i++)
                {
                    allVerts.Add(new Vector3(-pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]));
                    allWeights.Add(new BoneWeight
                    {
                        boneIndex0 = joints[i * 4 + 0], weight0 = wts[i * 4 + 0],
                        boneIndex1 = joints[i * 4 + 1], weight1 = wts[i * 4 + 1],
                        boneIndex2 = joints[i * 4 + 2], weight2 = wts[i * 4 + 2],
                        boneIndex3 = joints[i * 4 + 3], weight3 = wts[i * 4 + 3],
                    });
                }

                var tris = new int[idx.Length];
                for (int i = 0; i < idx.Length; i++) tris[i] = baseV + idx[i];
                subTris[pi] = tris;

                var pe = p["extras"] as JObject;
                int matIdx = p["material"]?.Value<int>() ?? -1;
                var matObj = matIdx >= 0 && gltfMats != null ? gltfMats[matIdx] as JObject : null;
                var me = matObj?["extras"] as JObject;
                var sw = me?["ffx_switches"] as JObject;
                bool isCloth = (pe != null && pe["ffx_cloth"] != null)
                    || string.Equals(sw?["CLOTH_SYSTEM_ENABLED"]?.Value<string>(), "1", StringComparison.Ordinal);
                clothMask[pi] = isCloth;

                float alphaCut = 0f;
                if (string.Equals(matObj?["alphaMode"]?.Value<string>(), "MASK", StringComparison.Ordinal))
                    alphaCut = matObj?["alphaCutoff"]?.Value<float>() ?? 0.5f;
                var ffxParams = me?["ffx_parameters"] as JObject;
                if (ffxParams?["AlphaThreshold"] is JArray atArr && atArr.Count > 0)
                    alphaCut = Mathf.Max(alphaCut, atArr[0].Value<float>());

                var mat = new Material(isCloth && clothShader != null ? clothShader : charShader!);
                mat.SetFloat("_AlphaThreshold", alphaCut);
                materials[pi] = mat;
            }

            var mesh = new Mesh
            {
                name = Path.GetFileNameWithoutExtension(path),
                indexFormat = allVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            mesh.SetVertices(allVerts);
            mesh.boneWeights = allWeights.ToArray();
            mesh.bindposes = bindposes;
            mesh.subMeshCount = subTris.Length;
            for (int s = 0; s < subTris.Length; s++) mesh.SetTriangles(subTris[s], s);
            return mesh;
        }

        private static float[] ReadFloatArray(byte[] bin, int binStart, JArray accessors, JArray bufferViews, int accIdx, int comps)
        {
            var acc = (JObject)accessors[accIdx];
            var bv = (JObject)bufferViews[acc["bufferView"]!.Value<int>()];
            int count = acc["count"]!.Value<int>();
            int off = binStart + (bv["byteOffset"]?.Value<int>() ?? 0) + (acc["byteOffset"]?.Value<int>() ?? 0);
            int stride = bv["byteStride"]?.Value<int>() ?? 0;
            int ct = acc["componentType"]!.Value<int>();
            int elemSz = ct == 5126 ? 4 : (ct == 5123 || ct == 5122 ? 2 : 1);
            if (stride == 0) stride = elemSz * comps;
            var res = new float[count * comps];
            for (int i = 0; i < count; i++)
            {
                int row = off + i * stride;
                for (int c = 0; c < comps; c++)
                {
                    int p = row + c * elemSz;
                    res[i * comps + c] = ct == 5126 ? BitConverter.ToSingle(bin, p)
                        : ct == 5123 ? BitConverter.ToUInt16(bin, p) / 65535f
                        : bin[p] / 255f;
                }
            }
            return res;
        }

        private static int[] ReadIntArray(byte[] bin, int binStart, JArray accessors, JArray bufferViews, int accIdx, int comps)
        {
            var acc = (JObject)accessors[accIdx];
            var bv = (JObject)bufferViews[acc["bufferView"]!.Value<int>()];
            int count = acc["count"]!.Value<int>();
            int off = binStart + (bv["byteOffset"]?.Value<int>() ?? 0) + (acc["byteOffset"]?.Value<int>() ?? 0);
            int stride = bv["byteStride"]?.Value<int>() ?? 0;
            int ct = acc["componentType"]!.Value<int>();
            int elemSz = ct == 5125 ? 4 : (ct == 5123 || ct == 5122 ? 2 : 1);
            if (stride == 0) stride = elemSz * comps;
            var res = new int[count * comps];
            for (int i = 0; i < count; i++)
            {
                int row = off + i * stride;
                for (int c = 0; c < comps; c++)
                {
                    int p = row + c * elemSz;
                    res[i * comps + c] = ct == 5125 ? (int)BitConverter.ToUInt32(bin, p)
                        : ct == 5123 ? BitConverter.ToUInt16(bin, p)
                        : bin[p];
                }
            }
            return res;
        }
#endif
    }
}
