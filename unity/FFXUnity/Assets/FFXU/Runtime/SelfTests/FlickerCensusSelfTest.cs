// FFXU (lane B331, light-flicker-1x): multi-room census of flickering lights, field programs, texture animations, and Look lighting.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Fire;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Dev-only census runner (<c>--selftest-flicker-census=DIR</c>): visits a list of rooms
    /// (<c>--flicker-census-rooms=SAVE:MAP[:ENT],...</c>) or all reachable field rooms from
    /// <c>ClassicMapCatalogue</c> (<c>--flicker-census-all</c>, shardable with <c>--flicker-census-shard=K/N</c>),
    /// measures per-draw and per-effect temporal brightness/position/UV behaviour, texture animations, and scene
    /// <c>Look</c> light changes, and writes <c>rooms.tsv</c>, <c>effects.tsv</c>, and <c>texanims.tsv</c> under DIR.
    /// </summary>
    internal sealed class FlickerCensusSelfTest : MonoBehaviour
    {
        private struct Target
        {
            public int DevSave;
            public int Map;
            public int Entrance;
            public string Place;
            public string ExpectedLevel;
        }

        private sealed class DrawTrack
        {
            public ulong Key;
            public int Nth;
            public int Samples;
            public int AddCount, AlphaCount, SubCount;
            public int MinVerts = int.MaxValue, MaxVerts;
            public bool HasPrev;
            public Vector3 FirstCentroid, PrevCentroid;
            public Vector3[]? PrevPos;
            public int PrevPosCount;
            public float MaxDrift, MaxCentroidStep, MaxVertStep, MaxSpanXZ, MaxSpanY;
            public int UvChanged, ColChanged, PosChanged;
            public double PrevUvSum, PrevColSum;
            public readonly List<(double T, double Lum)> LumTrace = new();
            public string Texture = "";
        }

        private sealed class EffectTrack
        {
            public string Id = "";
            public int Samples;
            public int MinDraws = int.MaxValue, MaxDraws;
            public int MinVerts = int.MaxValue, MaxVerts;
            public int AddDraws, AlphaDraws, SubDraws;
            public bool HasFirst;
            public Vector3 FirstCentroid, PrevCentroid;
            public float MaxDrift, MaxSpanXZ, MaxSpanY;
            public readonly List<(double T, double Lum)> LumTrace = new();
            public readonly Dictionary<(ulong, int), DrawTrack> Draws = new();
            public readonly HashSet<string> Textures = new(StringComparer.Ordinal);
        }

        private string _outDir = "";
        private readonly List<Target> _targets = new();
        private bool _allRooms;
        private int _shardIndex = 1, _shardCount = 1;
        private float _dwellSeconds = 1.6f;
        private int _baseDevSave = 7;
        private bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-flicker-census");
            if (string.IsNullOrEmpty(dir) || GameHost.Instance == null) return;

            var go = new GameObject("FFXU flicker census");
            DontDestroyOnLoad(go);
            var test = go.AddComponent<FlickerCensusSelfTest>();
            test._outDir = Path.GetFullPath(Path.Combine(Paths.Data, dir!));
            test._baseDevSave = GameSettings.Int("devsave", 7);
            test._allRooms = GameSettings.Flag("flicker-census-all");
            if (float.TryParse(GameSettings.Arg("flicker-census-dwell"), NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && d > 0.2f)
                test._dwellSeconds = d;
            if (GameSettings.Arg("flicker-census-shard") is { Length: > 0 } shard)
            {
                var sp = shard.Split('/');
                if (sp.Length == 2 && int.TryParse(sp[0], out int k) && int.TryParse(sp[1], out int n) && k >= 1 && n >= 1 && k <= n)
                { test._shardIndex = k; test._shardCount = n; }
            }
            if (GameSettings.Arg("flicker-census-rooms") is { Length: > 0 } roomsArg)
            {
                foreach (var tok in roomsArg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = tok.Trim().Split(':');
                    if (p.Length >= 2 && ParseInt(p[0], out int save) && ParseInt(p[1], out int map))
                    {
                        int ent = p.Length >= 3 && ParseInt(p[2], out int e) ? e : 0;
                        test._targets.Add(new Target { DevSave = save, Map = map, Entrance = ent, Place = "", ExpectedLevel = "" });
                    }
                }
            }
        }

        private static bool ParseInt(string s, out int v)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            var effects = EffectsRuntime.Instance;
            if (host?.Game == null || effects == null || Late())
            { Finish(false, "host or effects runtime missing"); yield break; }

            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            Directory.CreateDirectory(_outDir);

            // Wait for initial devsave to settle with control.
            while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
            for (float wt = 0; !Late() && wt < 0.75f; wt += Time.unscaledDeltaTime) yield return null;
            if (Late()) { Finish(false, "timed out waiting for initial room"); yield break; }

            if (_allRooms && _targets.Count == 0)
            {
                string catJson = host.Game.ClassicMapCatalogue("en");
                var rooms = RoomGraphData.ParseCatalogueRooms(catJson, "en");
                // One representative map per unique level path to cover every room cleanly without duplicates.
                var seenLevels = new HashSet<string>(StringComparer.Ordinal);
                var all = new List<Target>();
                foreach (var r in rooms)
                {
                    if (SelfTestProgress.IsTitleOrOpeningMap(r.Map) || r.Map <= 3) continue;
                    if (string.IsNullOrEmpty(r.Level) || r.Level.Contains("/titl/") || r.Level.Contains("/grid/")) continue;
                    if (!seenLevels.Add(r.Level)) continue;
                    int save = r.Level.Contains("/mtgz/") ? 93 : _baseDevSave;
                    int ent = r.Map == 310 ? 1 : 0;
                    all.Add(new Target { DevSave = save, Map = r.Map, Entrance = ent, Place = r.DisplayName, ExpectedLevel = r.Level });
                }
                for (int i = 0; i < all.Count; i++)
                {
                    if ((i % _shardCount) == (_shardIndex - 1)) _targets.Add(all[i]);
                }
                Debug.Log($"ffx flicker-census: catalogue yielded {all.Count} unique field levels; shard {_shardIndex}/{_shardCount} has {_targets.Count} room(s)");
            }

            if (_targets.Count == 0)
            { Finish(false, "no rooms specified (use --flicker-census-rooms or --flicker-census-all)"); yield break; }

            var roomsTsv = new StringBuilder(8192);
            roomsTsv.AppendLine("map\tlevel\tplace\tctrl\tupdates\tfx_count\tflicker_count\ttexanim_count\tplaying_texanim\tlook_changes\tstatus");
            var effectsTsv = new StringBuilder(32768);
            effectsTsv.AppendLine("map\tlevel\tid\tprog\tpl_mat\tsamples\tdraws\tverts\tadd_share\tstat_osc_draws\tmax_d_cv\tmax_d_rev\tmax_d_hz\tmin_d_vstep\tmin_d_drift\teff_cv\teff_rev\teff_hz\teff_drift\tspan_xz\tspan_y\thand_list\trule_pick\ttextures");
            var texTsv = new StringBuilder(4096);
            texTsv.AppendLine("map\tlevel\tkind\tname\tframes\tplaying\tunique_shown\tchanges\trate");

            int loadedSave = _baseDevSave;
            int visited = 0, skipped = 0;
            byte[] fpBuf = new byte[4096];
            var fpList = new List<FpEntry>(64);
            var fpByIndex = new Dictionary<int, FpEntry>(64);

            for (int ti = 0; ti < _targets.Count; ti++)
            {
                if (Late()) break;
                var target = _targets[ti];

                // Reload devsave if needed (different save, or current room lost control / couldn't jump).
                bool needSave = target.DevSave > 0 && (target.DevSave != loadedSave || host.View.Current?.World.PlayerControl != true);
                if (needSave)
                {
                    string? loadErr = null;
                    yield return FireCensusSelfTest.LoadDevSave(host, target.DevSave, Late, err => loadErr = err);
                    if (loadErr != null)
                    {
                        roomsTsv.AppendLine($"{target.Map}\t{target.ExpectedLevel}\t{Clean(target.Place)}\t0\t0\t0\t0\t0\t0\t0\tsave_err:{loadErr}");
                        skipped++;
                        continue;
                    }
                    loadedSave = target.DevSave;
                    while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
                    for (float wt = 0; !Late() && wt < 0.5f; wt += Time.unscaledDeltaTime) yield return null;
                }

                // Warp to target map.
                if (host.View.Current?.World.Map != target.Map)
                {
                    if (!host.Game.RequestMapJump(target.Map, target.Entrance))
                    {
                        string err = host.Game.LastError ?? "refused";
                        // Retry once after reloading devsave if jump was refused due to room state.
                        if (!needSave && target.DevSave > 0)
                        {
                            string? loadErr = null;
                            yield return FireCensusSelfTest.LoadDevSave(host, target.DevSave, Late, e => loadErr = e);
                            if (loadErr == null)
                            {
                                loadedSave = target.DevSave;
                                while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
                                for (float wt = 0; !Late() && wt < 0.5f; wt += Time.unscaledDeltaTime) yield return null;
                            }
                        }
                        if (!host.Game.RequestMapJump(target.Map, target.Entrance))
                        {
                            roomsTsv.AppendLine($"{target.Map}\t{target.ExpectedLevel}\t{Clean(target.Place)}\t0\t0\t0\t0\t0\t0\t0\trefused:{Clean(host.Game.LastError ?? err)}");
                            skipped++;
                            continue;
                        }
                    }
                    double warpEnd = Time.realtimeSinceStartupAsDouble + 14.0;
                    var grace = new WarpWait.ControlOrGrace(2.5);
                    while (!Late() && Time.realtimeSinceStartupAsDouble < warpEnd
                        && !(grace.Step(host, target.Map, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 }))
                        yield return null;
                    if (Late() || !WarpWait.IsReady(host, target.Map))
                    {
                        roomsTsv.AppendLine($"{target.Map}\t{target.ExpectedLevel}\t{Clean(target.Place)}\t0\t0\t0\t0\t0\t0\t0\ttimeout");
                        skipped++;
                        loadedSave = -1; // force reload next
                        continue;
                    }
                }

                // Wait briefly for room load hold / first effects.
                for (float wt = 0; !Late() && wt < 0.35f; wt += Time.unscaledDeltaTime) yield return null;
                var curSnap = host.View.Current;
                if (curSnap == null || curSnap.World.Map != target.Map)
                {
                    roomsTsv.AppendLine($"{target.Map}\t{target.ExpectedLevel}\t{Clean(target.Place)}\t0\t0\t0\t0\t0\t0\t0\tleft_room");
                    skipped++;
                    loadedSave = -1;
                    continue;
                }

                string level = curSnap.World.Level;
                bool ctrl = curSnap.World.PlayerControl;
                var draw = effects.Draw;
                var world = StateView3D.Instance;

                var texSets = new List<(string Kind, TextureAnimations.Animation Anim, HashSet<int> Unique, int Last, int Changes)>();
                if (world?.LayerAnimations is { } l2)
                    foreach (var a in l2.Animations) texSets.Add(("2D", a, new HashSet<int>(), a.Shown, 0));
                if (world?.MapAnimations is { } l3)
                    foreach (var a in l3.Animations) texSets.Add(("3D", a, new HashSet<int>(), a.Shown, 0));

                var tracks = new Dictionary<string, EffectTrack>(StringComparer.Ordinal);
                var nthMap = new Dictionary<ulong, int>(128);
                uint lastCapUpd = 0;
                int uniqueUpdates = 0;
                int lookChanges = 0;
                double lastLookSum = LookSum(curSnap.Look);
                double t0 = Time.realtimeSinceStartupAsDouble;

                while (!Late() && Time.realtimeSinceStartupAsDouble - t0 < _dwellSeconds)
                {
                    yield return null;
                    var s = host.View.Current;
                    if (s == null || s.World.Map != target.Map) break;
                    double t = Time.realtimeSinceStartupAsDouble - t0;

                    double lsum = LookSum(s.Look);
                    if (Math.Abs(lsum - lastLookSum) > 1e-6) { lookChanges++; lastLookSum = lsum; }

                    for (int k = 0; k < texSets.Count; k++)
                    {
                        var ts = texSets[k];
                        int sh = ts.Anim.Shown;
                        if (sh >= 0) ts.Unique.Add(sh);
                        if (sh != ts.Last) { ts.Changes++; ts.Last = sh; }
                        texSets[k] = ts;
                    }

                    var cap = draw?.Capture;
                    if (draw != null && cap != null && cap.Update != lastCapUpd)
                    {
                        lastCapUpd = cap.Update;
                        uniqueUpdates++;
                        SampleCapture(draw, cap, t, tracks, nthMap);
                    }
                }

                double elapsed = Math.Max(0.01, Time.realtimeSinceStartupAsDouble - t0);

                // Read g_FpData entries for ProgIndex and PlacedByMatrix metadata.
                fpByIndex.Clear();
                if (draw != null && host.Game != null)
                {
                    int len = host.Game.FxFpEntriesInto(draw.Capture.Update, ref fpBuf);
                    if (len >= 4)
                    {
                        FpEntry.Decode(fpBuf, len, fpList);
                        for (int i = 0; i < fpList.Count; i++) fpByIndex[fpList[i].EntryIndex] = fpList[i];
                    }
                }

                int playingTex = 0;
                for (int k = 0; k < texSets.Count; k++)
                {
                    var ts = texSets[k];
                    if (ts.Anim.Playing) playingTex++;
                    texTsv.AppendLine(FormattableString.Invariant(
                        $"{target.Map}\t{level}\t{ts.Kind}\t{ts.Anim.Name}\t{ts.Anim.Frames.Length}\t{(ts.Anim.Playing ? 1 : 0)}\t{ts.Unique.Count}\t{ts.Changes}\t{ts.Anim.Rate:F2}"));
                }

                int flickerCount = 0;
                foreach (var kv in new SortedDictionary<string, EffectTrack>(tracks, StringComparer.Ordinal))
                {
                    var tr = kv.Value;
                    int prog = -1;
                    int placedMat = 0;
                    if (TryParseFpIndex(tr.Id, out int fpIdx) && fpByIndex.TryGetValue(fpIdx, out var fe))
                    { prog = fe.ProgIndex; placedMat = fe.PlacedByMatrix ? 1 : 0; }

                    ComputeTraceStats(tr.LumTrace, elapsed, out double effCv, out int effRev, out double effHz);

                    int statOscDraws = 0;
                    double maxDCv = 0, maxDHz = 0;
                    int maxDRev = 0;
                    float minDVStep = float.MaxValue, minDDrift = float.MaxValue;
                    foreach (var dkv in tr.Draws)
                    {
                        var dt = dkv.Value;
                        if (dt.Samples < 6) continue;
                        ComputeTraceStats(dt.LumTrace, elapsed, out double dCv, out int dRev, out double dHz);
                        if (dt.AddCount > dt.AlphaCount + dt.SubCount)
                        {
                            if (dt.MaxVertStep < minDVStep) minDVStep = dt.MaxVertStep;
                            if (dt.MaxDrift < minDDrift) minDDrift = dt.MaxDrift;
                            if (dCv > maxDCv) maxDCv = dCv;
                            if (dRev > maxDRev) maxDRev = dRev;
                            if (dHz > maxDHz) maxDHz = dHz;
                            if (dt.MaxVertStep <= 0.5f && dt.MaxDrift <= 1.0f && dCv >= 0.02 && dRev >= 2)
                                statOscDraws++;
                        }
                    }
                    if (minDVStep == float.MaxValue) minDVStep = -1f;
                    if (minDDrift == float.MaxValue) minDDrift = -1f;

                    int totDraws = tr.AddDraws + tr.AlphaDraws + tr.SubDraws;
                    double addShare = totDraws > 0 ? (double)tr.AddDraws / totDraws : 0;
                    bool hand = AlwaysAtOne.Effect(tr.Id);
                    bool rulePick = draw != null && draw.IsFlickerRuleMatch(tr.Id);
                    if (hand || rulePick) flickerCount++;

                    effectsTsv.AppendLine(FormattableString.Invariant(
                        $"{target.Map}\t{level}\t{tr.Id}\t{prog}\t{placedMat}\t{tr.Samples}\t{tr.MinDraws}..{tr.MaxDraws}\t{tr.MinVerts}..{tr.MaxVerts}\t{addShare:F2}\t{statOscDraws}\t{maxDCv:F4}\t{maxDRev}\t{maxDHz:F2}\t{minDVStep:F3}\t{minDDrift:F3}\t{effCv:F4}\t{effRev}\t{effHz:F2}\t{tr.MaxDrift:F2}\t{tr.MaxSpanXZ:F1}\t{tr.MaxSpanY:F1}\t{(hand ? 1 : 0)}\t{(rulePick ? 1 : 0)}\t{string.Join(",", tr.Textures)}"));
                }

                roomsTsv.AppendLine($"{target.Map}\t{level}\t{Clean(target.Place)}\t{(ctrl ? 1 : 0)}\t{uniqueUpdates}\t{tracks.Count}\t{flickerCount}\t{texSets.Count}\t{playingTex}\t{lookChanges}\tok");
                visited++;
                Debug.Log($"ffx flicker-census [{ti + 1}/{_targets.Count}]: map={target.Map} {level} ctrl={(ctrl ? 1 : 0)} upd={uniqueUpdates} fx={tracks.Count} flicker={flickerCount} tex={texSets.Count}(play={playingTex}) lookChg={lookChanges}");
                if (!ctrl) loadedSave = -1;
            }

            File.WriteAllText(Path.Combine(_outDir, "rooms.tsv"), roomsTsv.ToString());
            File.WriteAllText(Path.Combine(_outDir, "effects.tsv"), effectsTsv.ToString());
            File.WriteAllText(Path.Combine(_outDir, "texanims.tsv"), texTsv.ToString());
            Finish(visited > 0, $"visited={visited} skipped={skipped} total={_targets.Count}");
        }

        private static bool TryParseFpIndex(string id, out int idx)
        {
            idx = -1;
            int at = id.LastIndexOf("-fp", StringComparison.Ordinal);
            return at > 0 && int.TryParse(id.Substring(at + 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx);
        }

        private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

        private static double LookSum(Api.Look l)
        {
            double sum = l.ColourScale.x + l.ColourScale.y * 3 + l.ColourScale.z * 7
                + l.Ambient.x + l.Ambient.y * 3 + l.Ambient.z * 7
                + l.CharacterAmbient.x + l.CharacterAmbient.y * 3 + l.CharacterAmbient.z * 7;
            foreach (var light in l.Lights)
                sum += light.Colour.x * 11 + light.Colour.y * 13 + light.Colour.z * 17 + light.Level * 19;
            return sum;
        }

        private static void ComputeTraceStats(List<(double T, double Lum)> trace, double elapsed, out double cv, out int reversals, out double hz)
        {
            cv = 0; reversals = 0; hz = 0;
            int n = trace.Count;
            if (n < 3) return;
            double mean = 0, min = double.MaxValue, max = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                double v = trace[i].Lum;
                mean += v;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            mean /= n;
            double varSum = 0;
            int crossings = 0;
            for (int i = 0; i < n; i++)
            {
                double d = trace[i].Lum - mean;
                varSum += d * d;
                if (i > 0 && (trace[i - 1].Lum - mean) * d < 0) crossings++;
            }
            cv = mean > 1e-6 ? Math.Sqrt(varSum / n) / mean : 0;
            double deadband = Math.Max((max - min) * 0.05, mean * 0.005);
            int dir = 0;
            double anchor = trace[0].Lum;
            for (int i = 1; i < n; i++)
            {
                double diff = trace[i].Lum - anchor;
                if (Math.Abs(diff) < deadband) continue;
                int nextDir = diff > 0 ? 1 : -1;
                if (dir != 0 && nextDir != dir) reversals++;
                dir = nextDir;
                anchor = trace[i].Lum;
            }
            if (elapsed > 0 && crossings >= 2) hz = crossings / (2.0 * elapsed);
        }

        private static void SampleCapture(EffectDrawView draw, EffectDrawView.Frame cap, double t,
            Dictionary<string, EffectTrack> tracks, Dictionary<ulong, int> nthMap)
        {
            nthMap.Clear();
            var perId = new Dictionary<string, (int Draws, int Verts, int Add, int Alp, int Sub, Vector3 SumP, Vector3 MinP, Vector3 MaxP, double Lum)>(StringComparer.Ordinal);
            int vLimit = Math.Min(cap.Positions.Length, cap.Colours.Length);

            for (int i = 0; i < cap.Draws.Count; i++)
            {
                var d = cap.Draws[i];
                int visible = d.VisibleVertices;
                if (visible <= 0 || d.First < 0) continue;
                string id = draw.IdOf(i) ?? "-";
                if (!tracks.TryGetValue(id, out var tr)) tracks[id] = tr = new EffectTrack { Id = id };

                nthMap.TryGetValue(d.Key, out int nth);
                nthMap[d.Key] = nth + 1;

                var look = EffectDrawView.LookOf(d, cap.Blends);
                bool sub = look.Op == BlendOp.ReverseSubtract || look.Op == BlendOp.Subtract;
                bool add = !sub && ((d.Flags & 2) != 0 || (look.Dst == BlendMode.One && look.Op == BlendOp.Add));

                string texName = Path.GetFileName(d.Texture ?? "");
                if (texName.Length > 0) tr.Textures.Add(texName);

                Vector3 dSumP = Vector3.zero;
                Vector3 dMinP = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 dMaxP = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                double dLum = 0, dUvSum = 0, dColSum = 0;
                int dVerts = 0;
                int end = Math.Min(d.First + visible, vLimit);

                for (int v = d.First; v < end; v++)
                {
                    var p = cap.Positions[v];
                    var c = cap.Colours[v];
                    if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(c)) continue;
                    dVerts++;
                    dSumP += p;
                    dMinP = Vector3.Min(dMinP, p);
                    dMaxP = Vector3.Max(dMaxP, p);
                    dLum += (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) * c.a;
                    dColSum += c.r + c.g * 2.0 + c.b * 3.0 + c.a * 5.0;
                    if (v < cap.Uvs.Length) dUvSum += cap.Uvs[v].x + cap.Uvs[v].y * 7.0;
                }
                if (dVerts == 0) continue;

                // Per-draw tracking
                if (!tr.Draws.TryGetValue((d.Key, nth), out var dt))
                    tr.Draws[(d.Key, nth)] = dt = new DrawTrack { Key = d.Key, Nth = nth, Texture = texName };
                dt.Samples++;
                if (sub) dt.SubCount++; else if (add) dt.AddCount++; else dt.AlphaCount++;
                if (dVerts < dt.MinVerts) dt.MinVerts = dVerts;
                if (dVerts > dt.MaxVerts) dt.MaxVerts = dVerts;
                Vector3 dc = dSumP / dVerts;
                float dsx = dMaxP.x - dMinP.x, dsy = dMaxP.y - dMinP.y, dsz = dMaxP.z - dMinP.z;
                float dsxz = Mathf.Sqrt(dsx * dsx + dsz * dsz);
                if (dsxz > dt.MaxSpanXZ) dt.MaxSpanXZ = dsxz;
                if (dsy > dt.MaxSpanY) dt.MaxSpanY = dsy;

                if (!dt.HasPrev)
                {
                    dt.HasPrev = true;
                    dt.FirstCentroid = dt.PrevCentroid = dc;
                }
                else
                {
                    float drift = Vector3.Distance(dc, dt.FirstCentroid);
                    float step = Vector3.Distance(dc, dt.PrevCentroid);
                    if (drift > dt.MaxDrift) dt.MaxDrift = drift;
                    if (step > dt.MaxCentroidStep) dt.MaxCentroidStep = step;
                    if (step > 0.01f) dt.PosChanged++;
                    if (Math.Abs(dUvSum - dt.PrevUvSum) > 1e-3) dt.UvChanged++;
                    if (Math.Abs(dColSum - dt.PrevColSum) > 1e-3) dt.ColChanged++;
                    dt.PrevCentroid = dc;
                    // Measure exact per-vertex max displacement when vertex count matches
                    if (dt.PrevPos != null && dt.PrevPosCount == visible)
                    {
                        float maxStep = 0f;
                        for (int k = 0; k < visible && d.First + k < vLimit; k++)
                        {
                            var p = cap.Positions[d.First + k];
                            var prevP = dt.PrevPos[k];
                            if (!EffectDrawView.ValidPoint(p) || !EffectDrawView.ValidPoint(prevP)) continue;
                            float dist = Vector3.Distance(p, prevP);
                            if (dist > maxStep) maxStep = dist;
                        }
                        if (maxStep > dt.MaxVertStep) dt.MaxVertStep = maxStep;
                    }
                }
                if (dt.PrevPos == null || dt.PrevPos.Length < visible) dt.PrevPos = new Vector3[visible];
                Array.Copy(cap.Positions, d.First, dt.PrevPos, 0, Math.Min(visible, vLimit - d.First));
                dt.PrevPosCount = visible;
                dt.PrevUvSum = dUvSum;
                dt.PrevColSum = dColSum;
                dt.LumTrace.Add((t, dLum));

                // Accumulate per-id
                if (!perId.TryGetValue(id, out var acc))
                    acc = (0, 0, 0, 0, 0, Vector3.zero, new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), new Vector3(float.MinValue, float.MinValue, float.MinValue), 0);
                acc.Draws++;
                acc.Verts += dVerts;
                if (sub) acc.Sub++; else if (add) acc.Add++; else acc.Alp++;
                acc.SumP += dSumP;
                acc.MinP = Vector3.Min(acc.MinP, dMinP);
                acc.MaxP = Vector3.Max(acc.MaxP, dMaxP);
                acc.Lum += dLum;
                perId[id] = acc;
            }

            foreach (var kv in perId)
            {
                var tr = tracks[kv.Key];
                var a = kv.Value;
                tr.Samples++;
                if (a.Draws < tr.MinDraws) tr.MinDraws = a.Draws;
                if (a.Draws > tr.MaxDraws) tr.MaxDraws = a.Draws;
                if (a.Verts < tr.MinVerts) tr.MinVerts = a.Verts;
                if (a.Verts > tr.MaxVerts) tr.MaxVerts = a.Verts;
                tr.AddDraws += a.Add; tr.AlphaDraws += a.Alp; tr.SubDraws += a.Sub;
                Vector3 c = a.SumP / a.Verts;
                float sx = a.MaxP.x - a.MinP.x, sy = a.MaxP.y - a.MinP.y, sz = a.MaxP.z - a.MinP.z;
                float sxz = Mathf.Sqrt(sx * sx + sz * sz);
                if (sxz > tr.MaxSpanXZ) tr.MaxSpanXZ = sxz;
                if (sy > tr.MaxSpanY) tr.MaxSpanY = sy;
                if (!tr.HasFirst) { tr.HasFirst = true; tr.FirstCentroid = tr.PrevCentroid = c; }
                else
                {
                    float drift = Vector3.Distance(c, tr.FirstCentroid);
                    if (drift > tr.MaxDrift) tr.MaxDrift = drift;
                    tr.PrevCentroid = c;
                }
                tr.LumTrace.Add((t, a.Lum));
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest flicker-census: {(pass ? "PASS" : "FAIL")} ({why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
