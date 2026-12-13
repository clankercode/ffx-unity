// FFXU (lane B110, kilika-road): whole-game fire, position-accuracy, setup-churn & VFX-cull census.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class FireCensusSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;

        private struct Entry
        {
            public bool IsWarp;
            public int DevSave;
            public int WarpMap;
            public int WarpEntrance;
            public string Label => IsWarp ? $"warp:{DevSave}->{WarpMap}" : $"devsave:{DevSave}";
        }

        private string _outDir = "";
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly HashSet<int> _shotMaps = new HashSet<int>();
        private readonly HashSet<string> _shotLevels = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _inspectProgs = new HashSet<string>(StringComparer.Ordinal);
        private bool _dumpDraws;
        private float _dwellSeconds = 2.5f;
        private float _panSeconds = 2.0f;
        private float _returnSeconds = 0.75f;
        private bool _legacy;
        private bool _done;
        /// <summary>Lane B136: compare each fire's Classic and Remastered pixels on screen (off with --fire-census-no-screen).</summary>
        private bool _screen = true;
        private (Vector3 From, Vector3 At)? _fireCam;
        private float _fireCamFov = 45f;
        private readonly FireSource[] _srcBuf = new FireSource[1 + FireDetector.MaxDetected + WeaponFireTracker.MaxWeaponSources];

        internal static void Install(FireRuntime runtime)
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-fire-census");
            if (string.IsNullOrEmpty(dir)) return;

            var test = runtime.gameObject.AddComponent<FireCensusSelfTest>();
            test._outDir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            test._legacy = GameSettings.Flag("fire-census-legacy");
            if (float.TryParse(GameSettings.Arg("fire-census-dwell"), NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && d > 0f)
                test._dwellSeconds = d;
            if (float.TryParse(GameSettings.Arg("fire-census-pan"), NumberStyles.Float, CultureInfo.InvariantCulture, out float p) && p >= 0f)
                test._panSeconds = p;
            if (float.TryParse(GameSettings.Arg("fire-census-return"), NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && r >= 0f)
                test._returnSeconds = r;

            if (GameSettings.Arg("fire-census-saves") is { Length: > 0 } savesArg)
            {
                foreach (var tok in savesArg.Split(','))
                {
                    if (ParseInt(tok, out int s) && s > 0)
                        test._entries.Add(new Entry { IsWarp = false, DevSave = s });
                }
            }
            if (GameSettings.Arg("fire-census-warps") is { Length: > 0 } warpsArg)
            {
                foreach (var tok in warpsArg.Split(','))
                {
                    var parts = tok.Trim().Split(':');
                    if (parts.Length >= 2 && ParseInt(parts[0], out int s) && ParseInt(parts[1], out int m))
                    {
                        int ent = parts.Length >= 3 && ParseInt(parts[2], out int e) ? e : 0;
                        test._entries.Add(new Entry { IsWarp = true, DevSave = s, WarpMap = m, WarpEntrance = ent });
                    }
                }
            }
            if (GameSettings.Arg("fire-census-shot") is { Length: > 0 } shotArg)
            {
                foreach (var tok in shotArg.Split(','))
                    if (ParseInt(tok, out int m)) test._shotMaps.Add(m);
            }
            if (GameSettings.Arg("fire-census-shot-levels") is { Length: > 0 } shotLvlArg)
            {
                foreach (var tok in shotLvlArg.Split(','))
                {
                    var k = tok.Trim();
                    if (k.Length > 0) test._shotLevels.Add(k);
                }
            }
            if (GameSettings.Arg("fire-census-inspect-progs") is { Length: > 0 } inspectArg)
            {
                foreach (var tok in inspectArg.Split(','))
                {
                    var k = tok.Trim();
                    if (k.Length > 0) test._inspectProgs.Add(k);
                }
            }
            test._dumpDraws = GameSettings.Flag("fire-census-dump-draws");
            test._screen = !GameSettings.Flag("fire-census-no-screen");
            if (ParseFireCam(GameSettings.Arg("fire-cam"), out var cam, out float fov))
            {
                test._fireCam = cam;
                test._fireCamFov = fov;
            }
        }

        private static bool ParseFireCam(string? arg, out (Vector3 From, Vector3 At) cam, out float fov)
        {
            cam = default;
            fov = 45f;
            if (string.IsNullOrEmpty(arg)) return false;
            var p = arg!.Split(',');
            if (p.Length < 6) return false;
            if (!float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float fx)
                || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float fy)
                || !float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float fz)
                || !float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                || !float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)
                || !float.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz))
                return false;
            if (p.Length >= 7 && float.TryParse(p[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f >= 10f && f <= 120f)
                fov = f;
            cam = (new Vector3(fx, fy, fz), new Vector3(tx, ty, tz));
            return true;
        }

        private static bool ParseInt(string s, out int v)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        private void Start() => StartCoroutine(Run());

        private static void HideHudOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 600);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            if (_legacy)
            {
                FireDetector.LegacyDetection = true;
                CameraModes.ForceNoVfxCullBypass = true;
            }

            try
            {
                while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                    yield return null;
                var host = GameHost.Instance;
                var effects = EffectsRuntime.Instance;
                var fireRt = FireRuntime.Instance;
                if (host?.Game == null || effects == null || fireRt == null || Late())
                {
                    Finish(false, "host/effects/fire runtime missing or startup timed out");
                    yield break;
                }

                HideHudOverlays();
                Directory.CreateDirectory(_outDir);

                while (!Late())
                {
                    var s = host.View.Current;
                    var w = StateView3D.Instance;
                    if (s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                        && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                        && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap)
                        break;
                    yield return null;
                }
                if (Late()) { Finish(false, "timed out waiting for initial room"); yield break; }

                if (_entries.Count == 0)
                    _entries.Add(new Entry { IsWarp = false, DevSave = -1 });

                var tsv = new StringBuilder(8192);
                tsv.AppendLine("source\tmap\tlevel\tctrl\telapsed_s\texpected_fires\texpected_types\tdrawn_game_max\tdrawn_third_max\tdoubled\tmissing\tpos_checked\toff_pos\tmax_pos_err_rad\tunique_fires\ttotal_setups\textra_setups\tsetups_per_fire\tsetups_per_fire_per_min\tvfx_bypassed\twater_level\tunderwater\tfire_ids\tstatus");
                var sizesTsv = new StringBuilder(8192);
                sizesTsv.AppendLine("source\tmap\tlevel\tlevel_key\tentry_index\tprog_index\tfire_type\tscale_x\tscale_y\tscale_z\tpos_x\tpos_y\tpos_z\tsamples\traw_horiz\traw_span_y\traw_min_y\tradius\theight\toffset_y");
                var looksTsv = new StringBuilder(16384);
                looksTsv.AppendLine("source\tmap\tlevel_key\tentry_index\tprog_index\tfire_type\tsamples\tcl_mean_lum\tcl_peak_lum\tcl_opacity\tcl_r\tcl_g\tcl_b\tcl_warmth\tcl_smoke\tcl_flicker\tcl_hflicker\tcl_aspect\tcl_fquads\tcl_squads\trm_mean_lum\trm_peak_lum\trm_opacity\trm_r\trm_g\trm_b\trm_warmth\trm_smoke\trm_flicker\trm_aspect\trm_intensity\trm_alpha\trm_light\trm_embers");
                var screenTsv = new StringBuilder(16384);
                screenTsv.AppendLine("source\tmap\tlevel_key\tentry_index\tprog_index\tfire_type\trule\tbox_x\tbox_y\tbox_w\tbox_h"
                    + "\tprobes\tprobe_frame0\tprobe_frame1\tpr_mean\tpr_peak\tpr_cover\tpr_op\tpr_smoke\tpr_grey\tpr_r\tpr_g\tpr_b\tpr_flicker"
                    + "\tcl_mean\tcl_peak\tcl_cover\tcl_hue\tcl_sat\tcl_box_mean\tcl_box_peak\tcl_lit"
                    + "\trm_mean\trm_peak\trm_cover\trm_hue\trm_sat\trm_box_mean\trm_box_peak\trm_lit"
                    + "\tbg_box_mean\tpixels\trm_intensity\trm_alpha\trm_gain\trm_temp\trm_smoke\trm_tint");
                var inspectLog = new StringBuilder(4096);
                var drawDumpLog = new StringBuilder(8192);
                byte[] inspectFpBuf = new byte[4096];
                var inspectFpList = new List<FpEntry>(64);

                var modes = CameraModes.Instance;
                int roomsChecked = 0, roomsUnreachable = 0, roomsWithFires = 0, roomsWithExtraSetups = 0;
                int roomsWithVfxBypass = 0, roomsWithUnderwater = 0;
                int totalExpectedFires = 0, totalDoubled = 0, totalMissing = 0, totalOffPos = 0;
                int totalUniqueFires = 0, totalSetupsAll = 0, totalExtraSetupsAll = 0;
                var fireRoomSummary = new StringBuilder();
                var unreachableSummary = new StringBuilder();

                for (int idx = 0; idx < _entries.Count; idx++)
                {
                    if (Late())
                    {
                        unreachableSummary.AppendLine($"{_entries[idx].Label}: global timeout");
                        roomsUnreachable++;
                        continue;
                    }

                    var entry = _entries[idx];
                    FireLook.Override = null;
                    modes?.Ask(CameraMode.Game);
                    yield return null;

                    string? loadErr = null;
                    if (entry.DevSave > 0)
                    {
                        yield return LoadDevSave(host, entry.DevSave, Late, err => loadErr = err);
                        if (loadErr != null)
                        {
                            tsv.AppendLine($"{entry.Label}\t-1\t\t0\t0\t0\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tnone\t0\t\tunreachable:{loadErr}");
                            unreachableSummary.AppendLine($"{entry.Label}: {loadErr}");
                            roomsUnreachable++;
                            Debug.LogWarning($"ffxu fire-census: {entry.Label} UNREACHABLE ({loadErr})");
                            continue;
                        }
                    }

                    if (entry.IsWarp)
                    {
                        double ctrlEnd = Time.realtimeSinceStartupAsDouble + 3.0;
                        while (!Late() && Time.realtimeSinceStartupAsDouble < ctrlEnd && host.View.Current is { } cs && !cs.World.PlayerControl)
                            yield return null;

                        yield return WarpToMap(host, entry.WarpMap, entry.WarpEntrance, Late, err => loadErr = err);
                        if (loadErr != null)
                        {
                            tsv.AppendLine($"{entry.Label}\t{entry.WarpMap}\t\t0\t0\t0\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tnone\t0\t\tunreachable:{loadErr}");
                            unreachableSummary.AppendLine($"{entry.Label}: {loadErr}");
                            roomsUnreachable++;
                            Debug.LogWarning($"ffxu fire-census: {entry.Label} UNREACHABLE ({loadErr})");
                            continue;
                        }
                    }

                    var snap = host.View.Current;
                    var world = StateView3D.Instance;
                    bool isWorldLevel = snap != null
                        && (snap.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                            || snap.World.Level.StartsWith("/btlmap/", StringComparison.Ordinal));
                    if (snap == null || world == null || !isWorldLevel)
                    {
                        tsv.AppendLine($"{entry.Label}\t{snap?.World.Map ?? -1}\t{snap?.World.Level ?? ""}\t0\t0\t0\t\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tnone\t0\t\tunreachable:not_a_map");
                        unreachableSummary.AppendLine($"{entry.Label}: landed outside /map/ ({snap?.World.Level})");
                        roomsUnreachable++;
                        continue;
                    }

                    int mapId = snap.World.Map;
                    string level = snap.World.Level;
                    string levelKey = FireCatalogue.LevelKeyOf(level);
                    double tStart = Time.realtimeSinceStartupAsDouble;
                    int activeGameMax = 0, activeThirdMax = 0;
                    ulong vfxBypassed = 0;
                    bool hadCtrl = snap.World.PlayerControl;

                    // Phase 1: Stand still in Game camera (or dev --fire-cam override for targeted shots).
                    if (_fireCam is { } fc && world != null)
                    {
                        world.CloseUpFov = _fireCamFov;
                        world.CloseUp = fc;
                    }
                    double tGameEnd = tStart + _dwellSeconds;
                    while (!Late() && Time.realtimeSinceStartupAsDouble < tGameEnd)
                    {
                        yield return null;
                        var cur = host.View.Current;
                        if (cur == null || cur.World.Level != level) break;
                        if (cur.World.PlayerControl) hadCtrl = true;
                        int af = fireRt.Fire?.ActiveFires ?? 0;
                        if (af > activeGameMax) activeGameMax = af;
                    }

                    var fol = FoliageRuntime.Instance;
                    double folWait = Time.realtimeSinceStartupAsDouble + 2.0;
                    while (!Late() && fol != null && !fol.Ready && Time.realtimeSinceStartupAsDouble < folWait)
                    {
                        yield return null;
                        int af = fireRt.Fire?.ActiveFires ?? 0;
                        if (af > activeGameMax) activeGameMax = af;
                    }

                    bool wantShot = _shotMaps.Contains(mapId) || _shotLevels.Contains(levelKey);
                    if (wantShot)
                        yield return CapturePng(Path.Combine(_outDir, $"shot-map{mapId}-{levelKey}-remastered.png"));

                    // Phase 2: 360-degree camera pan in Third person when PlayerControl is available.
                    if (_panSeconds > 0f && modes != null && hadCtrl && host.View.Current is { } s2 && s2.World.Level == level)
                    {
                        ulong bc0 = host.Game.FxCullBypassed;
                        modes.Ask(CameraMode.Third);
                        yield return null;
                        float startYaw = modes.OrbitYaw;
                        double pStart = Time.realtimeSinceStartupAsDouble;
                        while (!Late())
                        {
                            double el = Time.realtimeSinceStartupAsDouble - pStart;
                            if (el >= _panSeconds) break;
                            if (host.View.Current is not { } sc || sc.World.Level != level) break;
                            modes.OrbitYaw = startYaw + (float)(360.0 * (el / _panSeconds));
                            yield return null;
                            int af = fireRt.Fire?.ActiveFires ?? 0;
                            if (af > activeThirdMax) activeThirdMax = af;
                        }
                        vfxBypassed += host.Game.FxCullBypassed - bc0;

                        // Phase 3: Return to Game camera.
                        modes.Ask(CameraMode.Game);
                        double rEnd = Time.realtimeSinceStartupAsDouble + _returnSeconds;
                        while (!Late() && Time.realtimeSinceStartupAsDouble < rEnd)
                        {
                            yield return null;
                            if (host.View.Current is not { } sc || sc.World.Level != level) break;
                            int af = fireRt.Fire?.ActiveFires ?? 0;
                            if (af > activeGameMax) activeGameMax = af;
                        }

                        // Phase 4: Re-enter Third person briefly (opposite yaw) to check zero re-setups.
                        if (host.View.Current is { } s4 && s4.World.Level == level)
                        {
                            ulong bc1 = host.Game.FxCullBypassed;
                            modes.Ask(CameraMode.Third);
                            modes.OrbitYaw = startYaw + 180f;
                            double r2End = Time.realtimeSinceStartupAsDouble + 0.5;
                            while (!Late() && Time.realtimeSinceStartupAsDouble < r2End)
                            {
                                yield return null;
                                if (host.View.Current is not { } sc || sc.World.Level != level) break;
                                int af = fireRt.Fire?.ActiveFires ?? 0;
                                if (af > activeThirdMax) activeThirdMax = af;
                            }
                            vfxBypassed += host.Game.FxCullBypassed - bc1;
                            modes.Ask(CameraMode.Game);
                        }
                    }

                    // Snapshot setup metrics BEFORE any Classic toggle!
                    double elapsed = Math.Max(0.1, Time.realtimeSinceStartupAsDouble - tStart);
                    int uniqueFires = fireRt.RoomUniqueFireCount;
                    int totalSetups = fireRt.RoomSetupCount;
                    int extraSetups = Math.Max(0, totalSetups - uniqueFires);
                    double setupsPerFire = uniqueFires > 0 ? totalSetups / (double)uniqueFires : 0.0;
                    double setupsPerFirePerMin = uniqueFires > 0 ? setupsPerFire * (60.0 / elapsed) : 0.0;
                    var idList = new List<string>(fireRt.RoomSeenIds);
                    idList.Sort(StringComparer.Ordinal);
                    string idsJoined = string.Join(",", idList);

                    // Count expected active catalogued game fire instances by FireType directly from live g_FpData.
                    var expectedByType = new Dictionary<FireType, int>();
                    var expectedIds = new HashSet<string>(StringComparer.Ordinal);
                    var candleSeeds = new Dictionary<uint, bool>(); // Lane B224: fires of one-fire-per-entry rules (candle wicks)
                    var fpEntries = fireRt.LiveFpEntries;
                    for (int i = 0; i < fpEntries.Count; i++)
                    {
                        var fe = fpEntries[i];
                        if (!fe.IsActive) continue;
                        if (!FireCatalogue.TryMatch(levelKey, fe.ProgIndex, out var rule)) continue;
                        if (rule.HideOnly) continue;
                        bool mirroredHalf = false;
                        for (int p = 0; p < i; p++)
                        {
                            var prev = fpEntries[p];
                            if (FireCatalogue.StacksWith(in prev, in fe, in rule))
                            {
                                mirroredHalf = true;
                                break;
                            }
                        }
                        if (mirroredHalf) continue;
                        expectedByType[rule.Type] = expectedByType.TryGetValue(rule.Type, out int c) ? c + 1 : 1;
                        expectedIds.Add($"{levelKey}-fp{fe.EntryIndex}");
                        candleSeeds[FireDetector.HashId($"{levelKey}-fp{fe.EntryIndex}")] = rule.OneFirePerEntry;
                    }
                    int expectedFires = expectedIds.Count;
                    var typeParts = new List<string>();
                    foreach (var kv in expectedByType) typeParts.Add($"{kv.Key}:{kv.Value}");
                    typeParts.Sort(StringComparer.Ordinal);
                    string typesStr = string.Join(",", typeParts);

                    // Snapshot currently drawn Remastered fires by id (via Seed hash) to check doubled, missing, and position error.
                    int activeNow = fireRt.Fire != null ? fireRt.Fire.CopyActiveSources(_srcBuf) : 0;
                    var drawnById = new Dictionary<string, FireSource>(StringComparer.Ordinal);
                    var seedToId = new Dictionary<uint, string>();
                    seedToId[0x5A4E4B44u] = FireReplacement.CampfireKey;
                    foreach (var eid in expectedIds) seedToId[FireDetector.HashId(eid)] = eid;
                    foreach (var sid in idList) seedToId[FireDetector.HashId(sid)] = sid;
                    for (int i = 0; i < activeNow; i++)
                    {
                        if (seedToId.TryGetValue(_srcBuf[i].Seed, out var id))
                            drawnById[id] = _srcBuf[i];
                    }

                    // Lane B122/B131: record per-fire Classic-draw measurements vs live FireSource for the size & look census.
                    var loggedDrawProg = new HashSet<ushort>();
                    for (int i = 0; i < fpEntries.Count; i++)
                    {
                        var fe = fpEntries[i];
                        if (!fe.IsActive) continue;
                        if (!FireCatalogue.TryMatch(levelKey, fe.ProgIndex, out var rule)) continue;
                        if (rule.HideOnly) continue;
                        string fid = $"{levelKey}-fp{fe.EntryIndex}";
                        if (!expectedIds.Contains(fid)) continue;
                        fireRt.TryGetMeasuredSize(fe.EntryIndex, out var ms, out int samples, fe.ProgIndex, in fe);
                        drawnById.TryGetValue(fid, out var fs);
                        float effOffY = fs.Base.y - fe.Pos.y;
                        sizesTsv.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7:F4}\t{8:F4}\t{9:F4}\t{10:F2}\t{11:F2}\t{12:F2}\t{13}\t{14:F3}\t{15:F3}\t{16:F3}\t{17:F3}\t{18:F3}\t{19:F3}",
                            entry.Label, mapId, level, levelKey, fe.EntryIndex, fe.ProgIndex, rule.Type,
                            fe.Scale.x, fe.Scale.y, fe.Scale.z, fe.Pos.x, fe.Pos.y, fe.Pos.z,
                            samples, ms.RawHoriz, ms.RawSpanY, ms.RawMinY, fs.Radius, fs.Height, effOffY));

                        FireLookMetrics cl = ms.HasLook ? ms.Look : default;
                        if (!ms.HasLook && fid == FireReplacement.CampfireKey && fireRt.Fire != null
                            && fireRt.Fire.TryGetCampfireLook(out var campLook))
                            cl = campLook;
                        FireLookMetrics rm = FireReplacement.MeasureRemasteredFire(in fs);
                        looksTsv.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7:F3}\t{8:F3}\t{9:F3}\t{10:F3}\t{11:F3}\t{12:F3}\t{13:F3}\t{14:F3}\t{15:F3}\t{16:F3}\t{17:F3}\t{18}\t{19}\t{20:F3}\t{21:F3}\t{22:F3}\t{23:F3}\t{24:F3}\t{25:F3}\t{26:F3}\t{27:F3}\t{28:F3}\t{29:F3}\t{30:F3}\t{31:F3}\t{32:F3}\t{33}",
                            entry.Label, mapId, levelKey, fe.EntryIndex, fe.ProgIndex, rule.Type, samples,
                            cl.MeanLum, cl.PeakLum, cl.Opacity, cl.ColorR, cl.ColorG, cl.ColorB,
                            cl.Warmth, cl.SmokeShare, cl.Flicker, cl.HeightFlicker, cl.Aspect, cl.FlameQuads, cl.SmokeQuads,
                            rm.MeanLum, rm.PeakLum, rm.Opacity, rm.ColorR, rm.ColorG, rm.ColorB,
                            rm.Warmth, rm.SmokeShare, rm.Flicker, rm.Aspect, fs.Intensity, fs.Alpha, fs.LightPower, fs.EmberCount));
                    }

                    int drawnMax = Math.Max(activeGameMax, activeThirdMax);
                    int missing = 0;
                    foreach (var eid in expectedIds)
                    {
                        bool present = drawnById.ContainsKey(eid)
                            || (eid == FireReplacement.CampfireKey && fireRt.Fire != null && fireRt.Fire.TryGetCampfire(out _));
                        if (!present) missing++;
                    }
                    int doubled = Math.Max(0, drawnMax - expectedFires);
                    // Also detect spatial doubling: two active Remastered fires sitting on the exact same emitter (< 2.5u).
                    int spatialDoubles = 0;
                    for (int a = 0; a < activeNow; a++)
                    {
                        for (int b = a + 1; b < activeNow; b++)
                        {
                            // Lane B224: wicks of a candelabra stand 2.4 u apart; only two flames on one wick are a double
                            bool wicks = candleSeeds.TryGetValue(_srcBuf[a].Seed, out bool ca) && ca
                                && candleSeeds.TryGetValue(_srcBuf[b].Seed, out bool cb) && cb;
                            if (Vector3.Distance(_srcBuf[a].Base, _srcBuf[b].Base) < (wicks ? 0.5f : 2.5f))
                                spatialDoubles++;
                        }
                    }
                    if (spatialDoubles > doubled) doubled = spatialDoubles;

                    // Lane B136: the screen comparison, Classic against Remastered, from one paused frame.
                    if (_screen && expectedFires > 0 && host.View.Current is { } sS && sS.World.Level == level)
                        yield return ScreenCompare(host, effects, fireRt, entry.Label, mapId, levelKey, fpEntries, expectedIds,
                            wantShot, screenTsv, Late);

                    // Position accuracy check & optional Classic screenshot: briefly reveal Classic cards on fire/shot/inspect rooms.
                    int posChecked = 0, offPos = 0;
                    float maxPosErrRad = 0f;
                    bool wantInspect = false;
                    foreach (var ip in _inspectProgs)
                    {
                        if (ip.StartsWith(levelKey + ":", StringComparison.Ordinal)) { wantInspect = true; break; }
                    }
                    if ((expectedFires > 0 || wantShot || drawnMax > 0 || wantInspect) && host.View.Current is { } sC && sC.World.Level == level)
                    {
                        FireLook.Override = false;
                        EffectReplacements.SetEnabled(FireLook.Setting, false);
                        int startRev = effects.Draw?.Revision ?? -1;
                        double waitRev = Time.realtimeSinceStartupAsDouble + 1.0;
                        while (!Late() && Time.realtimeSinceStartupAsDouble < waitRev)
                        {
                            yield return null;
                            if (effects.Draw != null && effects.Draw.Revision >= startRev + 2) break;
                        }
                        if (wantShot)
                            yield return CapturePng(Path.Combine(_outDir, $"shot-map{mapId}-{levelKey}-classic.png"));

                        // Lane B131: optional raw draw dump per catalogued program + triage program inspection in Classic.
                        if (effects.Draw != null && (_dumpDraws || wantInspect))
                        {
                            Func<int, string?> drawIdOf = effects.Draw.IdOf;
                            inspectFpList.Clear();
                            int len = host.Game.FxFpEntriesInto(effects.Draw.Capture.Update, ref inspectFpBuf);
                            if (len >= 4) FpEntry.Decode(inspectFpBuf, len, inspectFpList);
                            if (_dumpDraws)
                            {
                                for (int i = 0; i < inspectFpList.Count; i++)
                                {
                                    var fe = inspectFpList[i];
                                    if (!fe.IsActive) continue;
                                    if (!FireCatalogue.TryMatch(levelKey, fe.ProgIndex, out var rule)) continue;
                                    if (rule.HideOnly) continue;
                                    if (!loggedDrawProg.Add(fe.ProgIndex)) continue;
                                    string fid = $"{levelKey}-fp{fe.EntryIndex}";
                                    string desc = FireDetector.DescribeProgramDraws(effects.Draw.Capture, drawIdOf, fid);
                                    drawDumpLog.AppendLine($"{levelKey} p{fe.ProgIndex} ({rule.Type}) {fid} scale=({fe.Scale.x:F2},{fe.Scale.y:F2},{fe.Scale.z:F2}) pos=({fe.Pos.x:F1},{fe.Pos.y:F1},{fe.Pos.z:F1}): {desc}");
                                }
                            }
                            if (wantInspect)
                            {
                                for (int i = 0; i < inspectFpList.Count; i++)
                                {
                                    var fe = inspectFpList[i];
                                    string key = $"{levelKey}:{fe.ProgIndex}";
                                    if (!_inspectProgs.Contains(key)) continue;
                                    string fid = $"{levelKey}-fp{fe.EntryIndex}";
                                    bool measOk = FireDetector.MeasureCataloguedFire(effects.Draw.Capture, drawIdOf, fid, fe.Pos, out var ms);
                                    string desc = FireDetector.DescribeProgramDraws(effects.Draw.Capture, drawIdOf, fid);
                                    inspectLog.AppendLine(string.Format(CultureInfo.InvariantCulture,
                                        "{0} p{1} fp{2} active={3} hidden={4} ended={5} hasObj={6} pos=({7:F1},{8:F1},{9:F1}) scale=({10:F2},{11:F2},{12:F2}) meas={13} h={14:F1} y={15:F1} asp={16:F2} lum={17:F2}/{18:F2} op={19:F2} warm={20:F2} smoke={21:F2} :: {22}",
                                        levelKey, fe.ProgIndex, fe.EntryIndex, fe.IsActive ? 1 : 0, fe.IsHidden ? 1 : 0, fe.IsEnded ? 1 : 0, fe.HasObjects ? 1 : 0,
                                        fe.Pos.x, fe.Pos.y, fe.Pos.z, fe.Scale.x, fe.Scale.y, fe.Scale.z,
                                        measOk ? 1 : 0, ms.RawHoriz, ms.RawSpanY, ms.Look.Aspect,
                                        ms.Look.MeanLum, ms.Look.PeakLum, ms.Look.Opacity, ms.Look.Warmth, ms.Look.SmokeShare, desc));
                                }
                            }
                        }

                        // Measure XZ centroid of each catalogued fire's Classic draws vs our Remastered fire Base.
                        if (effects.Draw != null && drawnById.Count > 0)
                        {
                            var classicBounds = MeasureClassicDrawCenters(effects.Draw, drawnById.Keys);
                            foreach (var kv in classicBounds)
                            {
                                if (!drawnById.TryGetValue(kv.Key, out var fs)) continue;
                                Vector3 cCenter = kv.Value;
                                // Compare horizontal XZ offset (plus vertical span check) against fire radius.
                                float dx = fs.Base.x - cCenter.x;
                                float dz = fs.Base.z - cCenter.z;
                                float errRad = Mathf.Sqrt(dx * dx + dz * dz) / Mathf.Max(1.0f, fs.Radius);
                                posChecked++;
                                if (errRad > maxPosErrRad) maxPosErrRad = errRad;
                                if (errRad > 1.0f) offPos++;
                            }
                        }

                        FireLook.Override = null;
                        EffectReplacements.SetEnabled(FireLook.Setting, FireLook.On);
                        yield return null;
                    }

                    string waterLevelStr = fol?.WaterLevel is { } wl
                        ? wl.ToString("F2", CultureInfo.InvariantCulture)
                        : "none";
                    int underwaterCount = fol?.UnderwaterCount ?? 0;

                    roomsChecked++;
                    if (expectedFires > 0 || uniqueFires > 0 || drawnMax > 0)
                    {
                        roomsWithFires++;
                        totalExpectedFires += expectedFires;
                        totalDoubled += doubled;
                        totalMissing += missing;
                        totalOffPos += offPos;
                        totalUniqueFires += uniqueFires;
                        totalSetupsAll += totalSetups;
                        totalExtraSetupsAll += extraSetups;
                        if (extraSetups > 0) roomsWithExtraSetups++;
                        fireRoomSummary.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "  {0,-14} map={1,-4} {2,-18} exp={3,-2} [{4,-18}] drawn={5}/{6} dbl={7} miss={8} pos={9}(off={10},max={11:F2}r) setups={12}/{13}(+{14}) spfpm={15:F1} byp={16}",
                            entry.Label, mapId, level, expectedFires, typesStr, activeGameMax, activeThirdMax,
                            doubled, missing, posChecked, offPos, maxPosErrRad,
                            totalSetups, uniqueFires, extraSetups, setupsPerFirePerMin, vfxBypassed));
                    }
                    if (vfxBypassed > 0) roomsWithVfxBypass++;
                    if (underwaterCount > 0) roomsWithUnderwater++;

                    string row = string.Format(CultureInfo.InvariantCulture,
                        "{0}\t{1}\t{2}\t{3}\t{4:F2}\t{5}\t{6}\t{7}\t{8}\t{9}\t{10}\t{11}\t{12}\t{13:F3}\t{14}\t{15}\t{16}\t{17:F3}\t{18:F2}\t{19}\t{20}\t{21}\t{22}\tok",
                        entry.Label, mapId, level, hadCtrl ? 1 : 0, elapsed,
                        expectedFires, typesStr, activeGameMax, activeThirdMax, doubled, missing,
                        posChecked, offPos, maxPosErrRad,
                        uniqueFires, totalSetups, extraSetups, setupsPerFire, setupsPerFirePerMin,
                        vfxBypassed, waterLevelStr, underwaterCount, idsJoined);
                    tsv.AppendLine(row);
                    Debug.Log($"ffxu fire-census [{idx + 1}/{_entries.Count}]: {entry.Label} map={mapId} {level} exp={expectedFires} drawn={activeGameMax}/{activeThirdMax} dbl={doubled} miss={missing} offPos={offPos} setups={totalSetups}/{uniqueFires}(+{extraSetups}) byp={vfxBypassed} uw={underwaterCount}");
                }

                File.WriteAllText(Path.Combine(_outDir, "census.tsv"), tsv.ToString());
                File.WriteAllText(Path.Combine(_outDir, "fire-sizes.tsv"), sizesTsv.ToString());
                File.WriteAllText(Path.Combine(_outDir, "fire-looks.tsv"), looksTsv.ToString());
                if (_screen) File.WriteAllText(Path.Combine(_outDir, "fire-screen.tsv"), screenTsv.ToString());
                if (inspectLog.Length > 0)
                    File.WriteAllText(Path.Combine(_outDir, "fire-inspect.txt"), inspectLog.ToString());
                if (drawDumpLog.Length > 0)
                    File.WriteAllText(Path.Combine(_outDir, "fire-draws.txt"), drawDumpLog.ToString());
                var summary = new StringBuilder();
                summary.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "mode={0} catalogue_rooms={1} rooms_checked={2} rooms_unreachable={3} rooms_with_fires={4} expected_fires={5} doubled={6} missing={7} off_pos={8} rooms_with_extra_setups={9} total_setups={10} total_unique={11} total_extra={12} rooms_with_vfx_bypass={13} rooms_with_underwater={14}",
                    _legacy ? "legacy" : "source-1to1", FireCatalogue.RoomCount, roomsChecked, roomsUnreachable, roomsWithFires,
                    totalExpectedFires, totalDoubled, totalMissing, totalOffPos, roomsWithExtraSetups,
                    totalSetupsAll, totalUniqueFires, totalExtraSetupsAll, roomsWithVfxBypass, roomsWithUnderwater));
                summary.AppendLine("Fire rooms:");
                summary.Append(fireRoomSummary);
                if (unreachableSummary.Length > 0)
                {
                    summary.AppendLine("Unreachable:");
                    summary.Append(unreachableSummary);
                }
                File.WriteAllText(Path.Combine(_outDir, "census-summary.txt"), summary.ToString());
                Debug.Log("ffxu fire-census summary:\n" + summary);

                Finish(roomsChecked > 0, $"mode={(_legacy ? "legacy" : "source-1to1")} checked={roomsChecked} unreachable={roomsUnreachable} fireRooms={roomsWithFires} exp={totalExpectedFires} dbl={totalDoubled} miss={totalMissing} offPos={totalOffPos} extraSetups={totalExtraSetupsAll}");
            }
            finally
            {
                if (StateView3D.Instance is { } w) { w.CloseUp = null; w.CloseUpFov = 30f; }
                FireLook.Override = null;
                FireReplacement.CensusHide = FireReplacement.CensusHideMode.None;
                FireDetector.LegacyDetection = false;
                CameraModes.ForceNoVfxCullBypass = false;
                CameraModes.Instance?.Ask(CameraMode.Game);
            }
        }

        /// <summary>
        /// Lane B136: waits for the room's fires to be measured on screen, pauses the game, and from that one frame
        /// takes the room with no fire (twice, a few frames apart, to leave out pixels that move on their own), with
        /// the Remastered fires and with the game's Classic fires. In a box around each fire it writes what each look
        /// adds over the no-fire picture (mean and peak light, coverage, hue) with the fire's screen probe and the
        /// rule's output. Classic and Remastered come from the same camera and the same frozen moment.
        /// </summary>
        private IEnumerator ScreenCompare(GameHost host, EffectsRuntime effects, FireRuntime fireRt, string label, int mapId,
            string levelKey, IReadOnlyList<FpEntry> fpEntries, HashSet<string> expectedIds, bool wantShot, StringBuilder tsv,
            Func<bool> late)
        {
            var draw = effects.Draw;
            if (draw == null || host.Game == null) yield break;
            // the fires' probes come back while the room plays (the catalogue only probes under the Remastered look)
            double settle = Time.realtimeSinceStartupAsDouble + 3.0;
            while (!late() && fireRt.ScreenUnsettled > 0 && Time.realtimeSinceStartupAsDouble < settle) yield return null;

            bool paused = host.Game.SetPaused(true);
            for (int i = 0; i < 6; i++) yield return null;
            var camera = StateView3D.ClassicCamera;
            if (camera == null) { if (paused) host.Game.SetPaused(false); yield break; }

            // the boxes come from the game's own draws of each fire (including co-located HideOnly layers) in the frozen capture
            var partnerToPrimary = new Dictionary<string, string>(StringComparer.Ordinal);
            var targetWithPartners = new HashSet<string>(expectedIds, StringComparer.Ordinal);
            const float PartnerRadiusSq = 6.0f * 6.0f;
            for (int i = 0; i < fpEntries.Count; i++)
            {
                var fe = fpEntries[i];
                if (!fe.IsActive) continue;
                string fid = $"{levelKey}-fp{fe.EntryIndex}";
                if (!expectedIds.Contains(fid)) continue;
                for (int q = 0; q < fpEntries.Count; q++)
                {
                    if (q == i) continue;
                    var other = fpEntries[q];
                    if (!other.IsActive || (other.Pos - fe.Pos).sqrMagnitude > PartnerRadiusSq) continue;
                    if (!FireCatalogue.TryMatch(levelKey, other.ProgIndex, out var oRule) || !oRule.HideOnly) continue;
                    string oid = $"{levelKey}-fp{other.EntryIndex}";
                    partnerToPrimary[oid] = fid;
                    targetWithPartners.Add(oid);
                }
            }
            var boxes = MeasureClassicDrawBounds(draw, targetWithPartners, partnerToPrimary);
            int width = Screen.width, height = Screen.height;

            // the Remastered fires; the room with their light but no flames (Remastered is compared with this, so
            // the firelight on the ground is not counted as flame); the bare room twice (Classic is compared with
            // it; pixels that differ between the two move on their own and are left out)
            Color32[]? rem = null, lightOnly = null, none = null, none2 = null, cl = null;
            yield return Grab(px => rem = px);
            // the rule's outputs as drawn in that picture (the sources are gone while Classic is shown)
            int activeNow = fireRt.Fire != null ? fireRt.Fire.CopyActiveSources(_srcBuf) : 0;
            FireReplacement.CensusHide = FireReplacement.CensusHideMode.Flames;
            for (int i = 0; i < 3; i++) yield return null;
            yield return Grab(px => lightOnly = px);
            FireReplacement.CensusHide = FireReplacement.CensusHideMode.All;
            for (int i = 0; i < 3; i++) yield return null;
            yield return Grab(px => none = px);
            for (int i = 0; i < 3; i++) yield return null;
            yield return Grab(px => none2 = px);
            FireReplacement.CensusHide = FireReplacement.CensusHideMode.None;
            FireLook.Override = false;
            EffectReplacements.SetEnabled(FireLook.Setting, false);
            draw.RequestRebuild();
            for (int i = 0; i < 4; i++) yield return null;
            yield return Grab(px => cl = px);
            if (wantShot)
            {
                WritePng(Path.Combine(_outDir, $"screen-map{mapId}-{levelKey}-classic.png"), cl, width, height);
                WritePng(Path.Combine(_outDir, $"screen-map{mapId}-{levelKey}-remastered.png"), rem, width, height);
                WritePng(Path.Combine(_outDir, $"screen-map{mapId}-{levelKey}-nofire.png"), none, width, height);
            }

            // the fires back as they were, then the game runs on
            FireLook.Override = null;
            EffectReplacements.SetEnabled(FireLook.Setting, FireLook.On);
            draw.RequestRebuild();
            yield return null;
            yield return null;
            if (paused) host.Game.SetPaused(false);

            if (rem == null || lightOnly == null || none == null || cl == null) yield break;
            var moving = FireScreenCensus.MovingPixels(none, none2);
            for (int i = 0; i < fpEntries.Count; i++)
            {
                var fe = fpEntries[i];
                string fid = $"{levelKey}-fp{fe.EntryIndex}";
                if (!expectedIds.Contains(fid) || !boxes.TryGetValue(fid, out var bb)) continue;
                if (!FireCatalogue.TryMatch(levelKey, fe.ProgIndex, out var rule)) continue;
                if (!ScreenBoxOf(camera, bb.Min, bb.Max, width, height, out var box)) continue;
                var c = FireScreenCensus.Measure(cl, none, moving, width, box);
                var r = FireScreenCensus.Measure(rem, lightOnly, moving, width, box);
                fireRt.TryGetMeasuredSize(fe.EntryIndex, out var ms, out _, fe.ProgIndex, in fe);
                fireRt.TryGetScreenProbes(fe.EntryIndex, out int probes, out int f0, out int f1);
                var l = ms.Look;
                FireSource fs = default;
                uint seed = FireDetector.HashId(fid);
                for (int k = 0; k < activeNow; k++) if (_srcBuf[k].Seed == seed) { fs = _srcBuf[k]; break; }
                tsv.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8}\t{9}\t{10}\t{11}\t{12}\t{13}"
                    + "\t{14:F3}\t{15:F3}\t{16:F3}\t{17:F3}\t{18:F3}\t{19:F3}\t{20:F3}\t{21:F3}\t{22:F3}\t{23:F3}"
                    + "\t{24:F3}\t{25:F3}\t{26:F3}\t{27:F0}\t{28:F2}\t{29:F3}\t{30:F3}\t{31}"
                    + "\t{32:F3}\t{33:F3}\t{34:F3}\t{35:F0}\t{36:F2}\t{37:F3}\t{38:F3}\t{39}"
                    + "\t{40:F3}\t{41}\t{42:F3}\t{43:F3}\t{44:F3}\t{45:F3}\t{46:F3}\t{47:F3}",
                    label, mapId, levelKey, fe.EntryIndex, fe.ProgIndex, rule.Type,
                    FireCatalogue.UseB131Rule ? "b131" : (l.HasScreen ? "screen" : "vertex"),
                    box.x, box.y, box.width, box.height, probes, f0, f1,
                    l.ScreenMean, l.ScreenPeak, l.ScreenCoverage, l.ScreenOpacity, l.ScreenSmoke, l.ScreenGrey,
                    l.ScreenR, l.ScreenG, l.ScreenB, l.ScreenFlicker,
                    c.Mean, c.Peak, c.Coverage, c.Hue, c.Saturation, c.BoxMean, c.BoxPeak, c.Lit,
                    r.Mean, r.Peak, r.Coverage, r.Hue, r.Saturation, r.BoxMean, r.BoxPeak, r.Lit,
                    MeanSeen(none, width, box), c.Pixels, fs.Intensity, fs.Alpha, fs.Intensity * fs.Alpha, fs.TempScale,
                    fs.SmokeShare, fs.TintAmount));
            }
        }

        private static IEnumerator Grab(Action<Color32[]> into)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            into(tex.GetPixels32());
            Destroy(tex);
        }

        private static void WritePng(string path, Color32[]? px, int width, int height)
        {
            if (px == null || px.Length != width * height) return;
            var rgb = new Texture2D(width, height, TextureFormat.RGB24, false);
            rgb.SetPixels32(px);
            rgb.Apply();
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            Destroy(rgb);
        }

        private static float MeanSeen(Color32[] px, int width, RectInt box)
        {
            double sum = 0;
            int n = 0;
            for (int y = box.yMin; y < box.yMax; y++)
                for (int x = box.xMin; x < box.xMax; x++)
                {
                    int i = y * width + x;
                    if ((uint)i >= (uint)px.Length) continue;
                    sum += FireDetector.Luminance(px[i].r, px[i].g, px[i].b) / 255f;
                    n++;
                }
            return n > 0 ? (float)(sum / n) : 0f;
        }

        /// <summary>The screenshot box (bottom-left origin) of a world box, scaled from the camera's pixels to the screen's.</summary>
        private static bool ScreenBoxOf(Camera camera, Vector3 min, Vector3 max, int width, int height, out RectInt box)
        {
            box = default;
            float sx = width / (float)Mathf.Max(1, camera.pixelWidth), sy = height / (float)Mathf.Max(1, camera.pixelHeight);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int c = 0; c < 8; c++)
            {
                var p = camera.WorldToScreenPoint(new Vector3((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z));
                if (p.z <= 0.01f) return false;
                x0 = Mathf.Min(x0, p.x * sx); x1 = Mathf.Max(x1, p.x * sx);
                y0 = Mathf.Min(y0, p.y * sy); y1 = Mathf.Max(y1, p.y * sy);
            }
            float mx = (x1 - x0) * 0.1f, my = (y1 - y0) * 0.1f;
            int ix0 = Mathf.Clamp(Mathf.FloorToInt(x0 - mx), 0, width), ix1 = Mathf.Clamp(Mathf.CeilToInt(x1 + mx), 0, width);
            int iy0 = Mathf.Clamp(Mathf.FloorToInt(y0 - my), 0, height), iy1 = Mathf.Clamp(Mathf.CeilToInt(y1 + my), 0, height);
            if (ix1 - ix0 < 4 || iy1 - iy0 < 4) return false;
            box = new RectInt(ix0, iy0, ix1 - ix0, iy1 - iy0);
            return true;
        }

        private static Dictionary<string, (Vector3 Min, Vector3 Max)> MeasureClassicDrawBounds(EffectDrawView draw,
            IEnumerable<string> targetIds, Dictionary<string, string>? aliasToPrimary = null)
        {
            var wanted = new HashSet<string>(targetIds, StringComparer.Ordinal);
            var bounds = new Dictionary<string, (Vector3 Min, Vector3 Max)>(StringComparer.Ordinal);
            var frame = draw.Capture;
            int vertLimit = Math.Min(frame.VertexCount, frame.Positions.Length);
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassDtt || visible == 0) continue;
                string? id = draw.IdOf(i);
                if (id == null || !wanted.Contains(id)) continue;
                string key = aliasToPrimary != null && aliasToPrimary.TryGetValue(id, out var primary) ? primary : id;
                int end = Math.Min(d.First + visible, vertLimit);
                for (int v = d.First; v < end; v++)
                {
                    var p = frame.Positions[v];
                    if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(frame.Colours[v])) continue;
                    if (Mathf.Abs(p.x) > 1e4f || Mathf.Abs(p.y) > 1e4f || Mathf.Abs(p.z) > 1e4f) continue;
                    bounds[key] = bounds.TryGetValue(key, out var b) ? (Vector3.Min(b.Min, p), Vector3.Max(b.Max, p)) : (p, p);
                }
            }
            return bounds;
        }

        private static Dictionary<string, Vector3> MeasureClassicDrawCenters(EffectDrawView draw, IEnumerable<string> targetIds)
        {
            var wanted = new HashSet<string>(targetIds, StringComparer.Ordinal);
            var mins = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            var maxs = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            var frame = draw.Capture;
            int vertLimit = Math.Min(frame.VertexCount, frame.Positions.Length);
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass != EffectDrawView.PassMain || visible == 0) continue;
                string? id = draw.IdOf(i);
                if (id == null || !wanted.Contains(id)) continue;
                int idxEnd = Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length);
                for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                {
                    int i0 = frame.Indices[k], i1 = frame.Indices[k + 1], i2 = frame.Indices[k + 2];
                    if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                    if ((uint)i0 >= (uint)visible || (uint)i1 >= (uint)visible || (uint)i2 >= (uint)visible) continue;
                    int v0 = d.First + i0, v1 = d.First + i1, v2 = d.First + i2;
                    if ((uint)v0 >= (uint)vertLimit || (uint)v1 >= (uint)vertLimit || (uint)v2 >= (uint)vertLimit) continue;
                    var p0 = frame.Positions[v0]; var p1 = frame.Positions[v1]; var p2 = frame.Positions[v2];
                    if (!EffectDrawView.ValidPoint(p0) || !EffectDrawView.ValidPoint(p1) || !EffectDrawView.ValidPoint(p2)) continue;
                    if (Mathf.Abs(p0.x) > 1e4f || Mathf.Abs(p0.y) > 1e4f || Mathf.Abs(p0.z) > 1e4f) continue;
                    if (Mathf.Abs(p1.x) > 1e4f || Mathf.Abs(p1.y) > 1e4f || Mathf.Abs(p1.z) > 1e4f) continue;
                    if (Mathf.Abs(p2.x) > 1e4f || Mathf.Abs(p2.y) > 1e4f || Mathf.Abs(p2.z) > 1e4f) continue;
                    if (Vector3.Cross(p1 - p0, p2 - p0).sqrMagnitude <= 1e-8f) continue;
                    var c0 = frame.Colours[v0]; var c1 = frame.Colours[v1]; var c2 = frame.Colours[v2];
                    if (EffectDrawView.Unset(c0) || EffectDrawView.Unset(c1) || EffectDrawView.Unset(c2)) continue;
                    if (!mins.TryGetValue(id, out var mn))
                    {
                        mins[id] = Vector3.Min(p0, Vector3.Min(p1, p2));
                        maxs[id] = Vector3.Max(p0, Vector3.Max(p1, p2));
                    }
                    else
                    {
                        mins[id] = Vector3.Min(mn, Vector3.Min(p0, Vector3.Min(p1, p2)));
                        maxs[id] = Vector3.Max(maxs[id], Vector3.Max(p0, Vector3.Max(p1, p2)));
                    }
                }
            }
            var centers = new Dictionary<string, Vector3>(mins.Count, StringComparer.Ordinal);
            foreach (var kv in mins)
                centers[kv.Key] = (kv.Value + maxs[kv.Key]) * 0.5f;
            return centers;
        }

        internal static IEnumerator LoadDevSave(GameHost host, int save, Func<bool> late, Action<string?> onError)
        {
            var game = host.Game!;
            string? prevLevel = host.View.Current?.World.Level;
            if (!game.RequestDevSave(save))
            {
                onError($"refused:{game.LastError}");
                yield break;
            }

            double startT = Time.realtimeSinceStartupAsDouble;
            double beginWait = startT + 2.5;
            bool sawTransition = false;
            while (!late() && Time.realtimeSinceStartupAsDouble < beginWait)
            {
                var s = host.View.Current;
                if (s != null && (s.World.MapChange || s.World.Level != prevLevel))
                {
                    sawTransition = true;
                    break;
                }
                yield return null;
            }

            double loadDeadline = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < loadDeadline)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap
                    && (sawTransition || Time.realtimeSinceStartupAsDouble - startT >= 1.5))
                {
                    onError(null);
                    yield break;
                }
                yield return null;
            }
            onError($"timeout_at_{host.View.Current?.World.Map}_{host.View.Current?.World.Level}");
        }

        internal static IEnumerator WarpToMap(GameHost host, int targetMap, int entrance, Func<bool> late, Action<string?> onError)
        {
            var game = host.Game!;
            if (host.View.Current?.World.Map == targetMap)
            {
                onError(null);
                yield break;
            }
            if (!game.RequestMapJump(targetMap, entrance))
            {
                onError($"jump_refused:{game.LastError}");
                yield break;
            }
            double loadDeadline = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < loadDeadline)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Map == targetMap && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    onError(null);
                    yield break;
                }
                yield return null;
            }
            onError($"jump_timeout_at_{host.View.Current?.World.Map}_{host.View.Current?.World.Level}");
        }

        private static IEnumerator CapturePng(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var px = tex.GetPixels32();
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(px);
            rgb.Apply();
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(tex);
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest fire-census: {(pass ? "PASS" : "FAIL")} ({why})");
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
