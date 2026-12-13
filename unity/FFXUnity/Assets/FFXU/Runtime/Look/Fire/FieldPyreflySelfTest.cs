// FFXU (lane B197 field-pyreflies): the field pyreflies' live check, census and evidence. Dev builds only.
//
//   --selftest-field-pyreflies=DIR (under the data folder)
//   --fp-rooms=SAVE[:MAP[:ENT]],...   rooms to visit: a developer save, then optionally a warp to MAP
//   --fp-dwell=S                      seconds in each room before its census (default 6)
//   --fp-clip=N                       N frames (60 fps cap) of each room in the look being run (clip-<room>/)
//   --fp-clip-both                    then N more with the pyreflies setting off (the game's cards), same camera
//   --fp-cost=S                       S seconds each of pyreflies Classic / Remastered / Classic in the first room
//   --fp-speed=X                      the game's speed while in the rooms (default 1)
//   --fp-cam=fx,fy,fz,ax,ay,az[,fov]  a fixed camera for the clip and pictures (default: the game's); auto: aimed at the cards
//   --fp-jobs-ab                      at the held frame, PyreSmoke's managed and Burst builds: a picture of each and a diff
//
// For each room: every pyrefly-art draw of the capture by program and texture (census.tsv), and the cards, flies and
// hidden draws then; held paused, a picture with the game's cards (pyreflies Classic) and one with FFXU's
// (<room>-classic.png, <room>-remastered.png). It fails when a room with cards shows no fly, when a fly is far from
// its card, or when any draw that is not pyrefly art is hidden.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class FieldPyreflySelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17, MemoCheckMap = 0x15c, LoopDemoMap = 0x15d;

        private struct Room { public int Save, Map, Entrance; public string Label; }

        private string _outDir = "";
        private readonly List<Room> _rooms = new();
        private float _dwell = 6f, _costSeconds;
        private bool _jobsAb;
        private int _clipFrames;
        private bool _clipBoth;
        private readonly List<BenchCost> _probeCosts = new();
        private double _speed = 1;
        private (Vector3 From, Vector3 At)? _cam;
        private float _camFov = 40f;
        private bool _autoCam;
        private bool _done;
        private readonly List<string> _failures = new();
        private readonly PyreflyCardTracker.TrackedSnapshot[] _snap = new PyreflyCardTracker.TrackedSnapshot[PyreSmoke.MaxPlaced];

        // lane B262: per-update keyed-group head-spread census across field pyrefly rooms (groups.tsv)
        private readonly struct SpreadKey : IEquatable<SpreadKey>
        {
            public readonly string Program;
            public readonly uint Hi;
            public SpreadKey(string program, uint hi) { Program = program; Hi = hi; }
            public bool Equals(SpreadKey o) => Hi == o.Hi && string.Equals(Program, o.Program, StringComparison.Ordinal);
            public override bool Equals(object? obj) => obj is SpreadKey o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(Program, Hi);
        }
        private sealed class SpreadFrame { public int Head, Trail; public float Width; public Vector3 Min, Max; }
        private sealed class SpreadStats
        {
            public int Updates, MultiHeadUpdates, MaxHead, MaxTrail, ScatteredUpdates;
            public bool DrewWisp;
            public float MaxSpread, MaxRatio, WidthAtMaxRatio, SpreadAtMaxRatio;
        }
        private readonly Dictionary<SpreadKey, SpreadFrame> _spreadFrame = new();
        private readonly Dictionary<SpreadKey, SpreadStats> _spreadRoom = new();

        // the clip's encoder (as B79's)
        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _queue = new();
        private readonly AutoResetEvent _wake = new(false);
        private Thread? _encoder;
        private volatile bool _stop;
        private int _pending;
        private bool _flip;

        internal static void Install(FireRuntime runtime)
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-field-pyreflies");
            if (string.IsNullOrEmpty(dir)) return;
            var t = runtime.gameObject.AddComponent<FieldPyreflySelfTest>();
            t._outDir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            foreach (var tok in (GameSettings.Arg("fp-rooms") ?? "47:105").Split(','))
            {
                var p = tok.Trim().Split(':');
                if (p.Length == 0 || !int.TryParse(p[0], out int save)) continue;
                var r = new Room { Save = save, Map = -1 };
                if (p.Length >= 2 && int.TryParse(p[1], out int map)) r.Map = map;
                if (p.Length >= 3 && int.TryParse(p[2], out int ent)) r.Entrance = ent;
                r.Label = r.Map >= 0 ? $"s{save}-m{r.Map}" : $"s{save}";
                t._rooms.Add(r);
            }
            if (float.TryParse(GameSettings.Arg("fp-dwell"), NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && d > 0) t._dwell = d;
            if (float.TryParse(GameSettings.Arg("fp-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out float c) && c > 0) t._costSeconds = c;
            t._clipFrames = Math.Clamp(GameSettings.Int("fp-clip", 0), 0, 1800);
            t._clipBoth = GameSettings.Flag("fp-clip-both");
            t._jobsAb = GameSettings.Flag("fp-jobs-ab");
            if (double.TryParse(GameSettings.Arg("fp-speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0) t._speed = s;
            t._autoCam = string.Equals(GameSettings.Arg("fp-cam"), "auto", StringComparison.OrdinalIgnoreCase);
            var cam = GameSettings.Arg("fp-cam")?.Split(',');
            if (cam != null && cam.Length >= 6)
            {
                var f = new float[7];
                bool ok = true;
                for (int i = 0; i < Math.Min(7, cam.Length); i++)
                    ok &= float.TryParse(cam[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]);
                if (ok)
                {
                    t._cam = (new Vector3(f[0], f[1], f[2]), new Vector3(f[3], f[4], f[5]));
                    if (cam.Length >= 7 && f[6] >= 10f && f[6] <= 120f) t._camFov = f[6];
                }
            }
        }

        private void Start() => StartCoroutine(Run());

        private static void Log(string s) => Debug.Log("ffxu field-pyreflies: " + s);

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 600);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            var effects = EffectsRuntime.Instance;
            var fire = FireRuntime.Instance;
            if (host?.Game == null || effects?.Draw == null || fire?.FieldPyreflies == null || Late())
            { Finish(false, "host, effects or field pyreflies missing"); yield break; }
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            Directory.CreateDirectory(_outDir);
            _flip = SystemInfo.graphicsUVStartsAtTop;
            _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "fp-clip" };
            _encoder.Start();

            // the first room the game opens on
            while (!Late() && !Settled(host)) yield return null;
            var tsv = new StringBuilder("room\tmap\tlevel\tupdate\tid\tdraw\tkind\ttexture\tverts\tquads\thidden\n");
            var summary = new StringBuilder("room\tmap\tlevel\tprograms\tcards\tflies\trefused\thidden_draws\tother_hidden\tmax_err\n");
            var groupsTsv = new StringBuilder("room\tmap\tlevel\tprogram\thi32\tdrew_wisp\tupdates\tmulti_head_updates\tmax_head\tmax_trail\tmax_spread\tspread_at_max_ratio\twidth_at_max_ratio\tmax_ratio\tscattered_updates\n");
            bool costDone = false;
            foreach (var room in _rooms)
            {
                if (Late()) { _failures.Add($"{room.Label}: global timeout"); break; }
                string? err = null;
                yield return FireCensusSelfTest.LoadDevSave(host, room.Save, Late, e => err = e);
                if (err != null) { _failures.Add($"{room.Label}: save {room.Save}: {err}"); continue; }
                if (room.Map >= 0)
                {
                    double ctrl = Time.realtimeSinceStartupAsDouble + 4;
                    while (!Late() && Time.realtimeSinceStartupAsDouble < ctrl && host.View.Current is { } cs && !cs.World.PlayerControl)
                        yield return null;
                    string? refusal = host.Game.MapJumpRefusal(room.Map, room.Entrance);
                    while (refusal == FFXU.Interop.FfxGame.MapJumpChecking && !Late()) { yield return null; refusal = host.Game.MapJumpRefusal(room.Map, room.Entrance); }
                    if (!string.IsNullOrEmpty(refusal)) { _failures.Add($"{room.Label}: warp refused: {refusal}"); continue; }
                    yield return FireCensusSelfTest.WarpToMap(host, room.Map, room.Entrance, Late, e => err = e);
                    if (err != null) { _failures.Add($"{room.Label}: warp: {err}"); continue; }
                }
                host.Game.SetSpeed(_speed);
                var world = StateView3D.Instance;
                if (_cam is { } fc && world != null) { world.CloseUpFov = _camFov; world.CloseUp = fc; }
                // the room plays: its pyreflies come and go
                int maxCards = 0, maxFlies = 0;
                _spreadRoom.Clear();
                uint lastSpreadUpdate = uint.MaxValue;
                for (double t0 = Time.realtimeSinceStartupAsDouble; !Late() && Time.realtimeSinceStartupAsDouble - t0 < _dwell;)
                {
                    yield return null;
                    maxCards = Math.Max(maxCards, fire.FieldPyreflies.LiveCardCount);
                    maxFlies = Math.Max(maxFlies, fire.FieldPyreflies.ActiveFlyCount);
                    var cur = host.View.Current;
                    if (cur != null && cur.Update != lastSpreadUpdate)
                    {
                        lastSpreadUpdate = cur.Update;
                        SampleGroupSpreads(effects.Draw, fire.FieldPyreflies, cur.World.Level);
                    }
                }
                FlushRoomSpreads(groupsTsv, room.Label, host.View.Current);
                File.WriteAllText(Path.Combine(_outDir, "groups.tsv"), groupsTsv.ToString());
                if (_clipFrames > 0 && _autoCam && world != null) AimAtCards(fire.FieldPyreflies, world);
                if (_clipFrames > 0)
                {
                    yield return RecordFrames(Path.Combine(_outDir, $"clip-{room.Label}-{(LiveLook.Classic ? "classic" : PyreflyOn ? "remastered" : "pyreflies-classic")}"), _clipFrames);
                    if (_clipBoth && PyreflyOn)
                    {
                        // the same room and camera with the game's own cards (the setting off), straight after
                        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
                        effects.Draw.RequestRebuild();
                        yield return null;
                        yield return RecordFrames(Path.Combine(_outDir, $"clip-{room.Label}-pyreflies-classic"), _clipFrames);
                        EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
                        effects.Draw.RequestRebuild();
                        for (int i = 0; i < 30; i++) yield return null;
                    }
                }

                // held: the census, then both pictures at one update
                bool paused = host.Game.SetPaused(true);
                for (int i = 0; i < 6; i++) yield return null;
                if (_autoCam && world != null && AimAtCards(fire.FieldPyreflies, world))
                {
                    effects.Draw.RequestRebuild();
                    for (int i = 0; i < 6; i++) yield return null;
                }
                var s = host.View.Current!;
                string map = FieldPyreflyArt.MapCodeOf(s.World.Level) ?? "?";
                Census(effects.Draw, fire.FieldPyreflies, room.Label, s, tsv, summary, maxCards, maxFlies);
                yield return Shot(Path.Combine(_outDir, $"{room.Label}-{map}-remastered.png"));
                if (_jobsAb) yield return PyreSmoke.JobsAb(Path.Combine(_outDir, $"{room.Label}-{map}"), (ok, line) => { Log("jobs A/B " + line); if (!ok) _failures.Add("jobs mesh differs: " + line); });
                bool was = EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting);
                EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
                effects.Draw.RequestRebuild();
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(Path.Combine(_outDir, $"{room.Label}-{map}-classic.png"));
                EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, was);
                effects.Draw.RequestRebuild();
                yield return null;
                if (paused) host.Game.SetPaused(false);

                if (_costSeconds > 0 && !costDone)
                {
                    costDone = true;
                    yield return Cost(host, fire);
                }
                if (world != null) world.CloseUp = null;
            }
            File.WriteAllText(Path.Combine(_outDir, "census.tsv"), tsv.ToString());
            File.WriteAllText(Path.Combine(_outDir, "rooms.tsv"), summary.ToString());
            File.WriteAllText(Path.Combine(_outDir, "groups.tsv"), groupsTsv.ToString());
            while (Volatile.Read(ref _pending) > 0 && !Late()) yield return null;
            Finish(_failures.Count == 0, _failures.Count == 0 ? $"{_rooms.Count} room(s)" : string.Join("; ", _failures));
        }

        /// <summary>
        /// --fp-cam=auto: a free camera looking at the densest group of cards from the game camera's side, near enough to see
        /// them (before the clip and the pictures; it logs the same camera as a fixed --fp-cam for the other look's run).
        /// </summary>
        private bool AimAtCards(FieldPyreflies fp, StateView3D world)
        {
            int n = fp.CopyTrackedSnapshot(_snap);
            var game = StateView3D.ClassicCamera;
            if (n == 0 || game == null) return false;
            // the densest group: the card with the most others near it, and those others (a lone far card is left out)
            const float Near = 60f;
            int best = 0, bestCount = -1;
            for (int i = 0; i < n; i++)
            {
                int count = 0;
                for (int j = 0; j < n; j++)
                    if ((_snap[j].CardPos - _snap[i].CardPos).sqrMagnitude <= Near * Near) count++;
                if (count > bestCount) { bestCount = count; best = i; }
            }
            Vector3 mid = Vector3.zero;
            int used = 0;
            for (int i = 0; i < n; i++)
                if ((_snap[i].CardPos - _snap[best].CardPos).sqrMagnitude <= Near * Near) { mid += _snap[i].CardPos; used++; }
            mid /= used;
            float spread = 0f;
            for (int i = 0; i < n; i++)
            {
                float d = (_snap[i].CardPos - mid).magnitude;
                if (d <= Near * 1.5f) spread = Mathf.Max(spread, d);
            }
            Vector3 from = game.transform.position;
            Vector3 dir = mid - from;
            float dist = Mathf.Clamp(spread * 2.6f + 6f, 8f, Mathf.Max(8f, dir.magnitude));
            if (dir.sqrMagnitude < 1e-4f) dir = game.transform.forward;
            world.CloseUpFov = _camFov;
            Vector3 eye = mid - dir.normalized * dist;
            world.CloseUp = (eye, mid);
            Log($"camera on {used} of {n} card(s) at {mid.x:F1},{mid.y:F1},{mid.z:F1} (spread {spread:F1}, {dist:F1} away; "
                + $"--fp-cam={eye.x:F1},{eye.y:F1},{eye.z:F1},{mid.x:F1},{mid.y:F1},{mid.z:F1})");
            return true;
        }

        private static float DistanceToStep(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        private static bool PyreflyOn => EffectReplacements.Master && EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting);

        private static bool Settled(GameHost host)
        {
            var s = host.View.Current;
            var w = StateView3D.Instance;
            return s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap;
        }

        // lane B262: sample keyed-group head spreads on each game update of the dwell (exact same quad extraction as PyreflyCardTracker)
        private void SampleGroupSpreads(EffectDrawView draw, FieldPyreflies fp, string level)
        {
            string? map = FieldPyreflyArt.MapCodeOf(level);
            if (string.IsNullOrEmpty(map)) return;
            var frame = draw.Capture;
            var draws = frame.Draws;
            _spreadFrame.Clear();
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices <= 0 || d.IndexCount < 6 || d.LineList) continue;
                uint hi32 = (uint)(d.Key >> 32);
                if (d.Key == 0 || hi32 == 0) continue;
                var kind = FieldPyreflyArt.Classify(map, d.Texture);
                if (kind == FieldPyreflyArt.Kind.Other) continue;
                string? id = draw.IdOf(i);
                if (id == null || !FieldPyreflyArt.IsFieldProgram(id)) continue;
                var key = new SpreadKey(id, hi32);
                if (!_spreadFrame.TryGetValue(key, out var g)) { g = new SpreadFrame(); _spreadFrame[key] = g; }
                int quads = d.IndexCount / 6;
                if (kind == FieldPyreflyArt.Kind.Wisp) { g.Trail += quads; continue; }
                for (int q = 0; q < quads; q++)
                {
                    if (!TryExtractSpreadQuad(frame, in d, d.IndexFirst + q * 6, out var center, out float width)) continue;
                    if (g.Head == 0) { g.Min = center; g.Max = center; }
                    else { g.Min = Vector3.Min(g.Min, center); g.Max = Vector3.Max(g.Max, center); }
                    g.Head++;
                    if (width > g.Width) g.Width = width;
                }
            }
            foreach (var kv in _spreadFrame)
            {
                var g = kv.Value;
                if (!_spreadRoom.TryGetValue(kv.Key, out var st)) { st = new SpreadStats(); _spreadRoom[kv.Key] = st; }
                st.Updates++;
                if (fp.DrewWisp(kv.Key.Program)) st.DrewWisp = true;
                if (g.Head > st.MaxHead) st.MaxHead = g.Head;
                if (g.Trail > st.MaxTrail) st.MaxTrail = g.Trail;
                if (g.Head > 1)
                {
                    st.MultiHeadUpdates++;
                    Vector3 extent = g.Max - g.Min;
                    float spread = extent.magnitude;
                    if (spread > st.MaxSpread) st.MaxSpread = spread;
                    float ratio = g.Width > 1e-5f ? spread / g.Width : 0f;
                    if (ratio > st.MaxRatio)
                    {
                        st.MaxRatio = ratio;
                        st.SpreadAtMaxRatio = spread;
                        st.WidthAtMaxRatio = g.Width;
                    }
                    if (PyreflyCardTracker.ScatteredHeads(extent, g.Width)) st.ScatteredUpdates++;
                }
            }
        }

        private void FlushRoomSpreads(StringBuilder dst, string label, FFXU.Api.Snapshot? s)
        {
            int map = s?.World.Map ?? -1;
            string level = s?.World.Level ?? "-";
            foreach (var kv in _spreadRoom)
            {
                var st = kv.Value;
                dst.Append(label).Append('\t').Append(map).Append('\t').Append(level).Append('\t')
                    .Append(kv.Key.Program).Append('\t').Append(kv.Key.Hi.ToString("X8")).Append('\t')
                    .Append(st.DrewWisp ? 1 : 0).Append('\t').Append(st.Updates).Append('\t').Append(st.MultiHeadUpdates).Append('\t')
                    .Append(st.MaxHead).Append('\t').Append(st.MaxTrail).Append('\t')
                    .Append(st.MaxSpread.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
                    .Append(st.SpreadAtMaxRatio.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
                    .Append(st.WidthAtMaxRatio.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
                    .Append(st.MaxRatio.ToString("F4", CultureInfo.InvariantCulture)).Append('\t')
                    .Append(st.ScatteredUpdates).Append('\n');
            }
        }

        private static bool TryExtractSpreadQuad(EffectDrawView.Frame frame, in EffectDrawView.Draw d, int idxBase, out Vector3 center, out float width)
        {
            center = default;
            width = 0f;
            if (idxBase < 0 || idxBase + 6 > frame.Indices.Length) return false;
            int i0 = frame.Indices[idxBase + 0], i1 = frame.Indices[idxBase + 1], i2 = frame.Indices[idxBase + 2];
            int i3 = frame.Indices[idxBase + 3], i4 = frame.Indices[idxBase + 4], i5 = frame.Indices[idxBase + 5];
            bool aDegen = i0 == i1 || i1 == i2 || i0 == i2;
            bool bDegen = i3 == i4 || i4 == i5 || i3 == i5;
            if (aDegen && bDegen) return false;
            int maxLocal = d.Vertices;
            if ((uint)i0 >= (uint)maxLocal || (uint)i1 >= (uint)maxLocal || (uint)i2 >= (uint)maxLocal
                || (uint)i3 >= (uint)maxLocal || (uint)i4 >= (uint)maxLocal || (uint)i5 >= (uint)maxLocal) return false;
            int vBase = d.First;
            if (vBase < 0 || vBase + maxLocal > frame.Positions.Length || vBase + maxLocal > frame.Colours.Length) return false;
            Vector3 pa0 = default, pa1 = default, pa2 = default, pb0 = default, pb1 = default, pb2 = default;
            float area2 = 0f;
            if (!aDegen)
            {
                pa0 = frame.Positions[vBase + i0]; pa1 = frame.Positions[vBase + i1]; pa2 = frame.Positions[vBase + i2];
                if (!EffectDrawView.ValidPoint(pa0) || !EffectDrawView.ValidPoint(pa1) || !EffectDrawView.ValidPoint(pa2)) return false;
                area2 += Vector3.Cross(pa1 - pa0, pa2 - pa0).magnitude;
            }
            if (!bDegen)
            {
                pb0 = frame.Positions[vBase + i3]; pb1 = frame.Positions[vBase + i4]; pb2 = frame.Positions[vBase + i5];
                if (!EffectDrawView.ValidPoint(pb0) || !EffectDrawView.ValidPoint(pb1) || !EffectDrawView.ValidPoint(pb2)) return false;
                area2 += Vector3.Cross(pb1 - pb0, pb2 - pb0).magnitude;
            }
            if (!(area2 > 1e-6f)) return false;
            int u0, u1, u2, u3 = -1;
            if (aDegen) { u0 = i3; u1 = i4; u2 = i5; }
            else
            {
                u0 = i0; u1 = i1; u2 = i2;
                if (!bDegen)
                {
                    if (i3 != u0 && i3 != u1 && i3 != u2) u3 = i3;
                    else if (i4 != u0 && i4 != u1 && i4 != u2) u3 = i4;
                    else if (i5 != u0 && i5 != u1 && i5 != u2) u3 = i5;
                }
            }
            Color c0 = frame.Colours[vBase + u0];
            if (float.IsNaN(c0.a) || float.IsInfinity(c0.a) || c0.a <= 0.002f || c0.a > 4f) return false;
            if (u3 >= 0)
            {
                Vector3 p0 = frame.Positions[vBase + u0], p1 = frame.Positions[vBase + u1], p2 = frame.Positions[vBase + u2], p3 = frame.Positions[vBase + u3];
                center = (p0 + p1 + p2 + p3) * 0.25f;
                float maxD2 = (p1 - p0).sqrMagnitude;
                float d2 = (p2 - p0).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p0).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p2 - p1).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p1).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                d2 = (p3 - p2).sqrMagnitude; if (d2 > maxD2) maxD2 = d2;
                width = Mathf.Sqrt(maxD2) * 0.70710678f;
            }
            else
            {
                center = (!aDegen ? (pa0 + pa1 + pa2) : (pb0 + pb1 + pb2)) * (1f / 3f);
                width = Mathf.Sqrt(0.5f * area2);
            }
            return true;
        }

        /// <summary>The held capture's pyrefly draws and the flies standing in for them.</summary>
        private void Census(EffectDrawView draw, FieldPyreflies fp, string label, FFXU.Api.Snapshot s, StringBuilder tsv,
            StringBuilder summary, int maxCards, int maxFlies)
        {
            var frame = draw.Capture;
            string level = s.World.Level;
            string map = FieldPyreflyArt.MapCodeOf(level) ?? "";
            var programs = new HashSet<string>(StringComparer.Ordinal);
            int hidden = 0, otherHidden = 0, coreOnly = 0, coreOnlyHidden = 0;
            bool on = PyreflyOn;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                string? id = draw.IdOf(i);
                var kind = FieldPyreflyArt.ClassifyUncached(map, d.Texture ?? "");
                bool skip = on && fp.SkipsDrawQuiet(i);
                if (skip) hidden++;
                if (skip && kind == FieldPyreflyArt.Kind.Other) otherHidden++;
                // the shared core sheet in a program that never drew a wisp this room is another effect's glow
                if (kind == FieldPyreflyArt.Kind.Core && !fp.DrewWisp(id)) { coreOnly++; if (skip) coreOnlyHidden++; }
                if (kind == FieldPyreflyArt.Kind.Other && !LooksLikeWisp(d.Texture)) continue;
                if (id != null) programs.Add(id);
                tsv.Append(label).Append('\t').Append(s.World.Map).Append('\t').Append(level).Append('\t').Append(frame.Update)
                    .Append('\t').Append(id ?? "-").Append('\t').Append(i).Append('\t').Append(kind).Append('\t')
                    .Append(Path.GetFileName(d.Texture ?? "")).Append(" @").Append(Folder(d.Texture)).Append('\t')
                    .Append(d.Vertices).Append('\t').Append(d.IndexCount / 6).Append('\t').Append(skip ? 1 : 0).Append('\n');
            }
            // each fly against its card: the fly is drawn between the card's last two places (the frame's share of the
            // update), so its distance is to that step, not to the newest place alone
            int n = fp.CopyTrackedSnapshot(_snap);
            float maxErr = 0f;
            for (int i = 0; i < n; i++)
                maxErr = Mathf.Max(maxErr, DistanceToStep(_snap[i].FlyPos, _snap[i].CardPrevPos, _snap[i].CardPos));
            summary.Append(label).Append('\t').Append(s.World.Map).Append('\t').Append(level).Append('\t')
                .Append(string.Join(",", programs)).Append('\t').Append(fp.LiveCardCount).Append('\t').Append(fp.ActiveFlyCount)
                .Append('\t').Append(fp.RefusedCards).Append('\t').Append(hidden).Append('\t').Append(otherHidden).Append('\t')
                .Append(maxErr.ToString("F3", CultureInfo.InvariantCulture)).Append('\n');
            Log($"{label} map {s.World.Map} {level} update {frame.Update}: programs [{string.Join(",", programs)}] "
                + $"cards {fp.LiveCardCount} (max {maxCards}) flies {fp.ActiveFlyCount} (max {maxFlies}) refused {fp.RefusedCards} "
                + $"hidden {hidden} other-hidden {otherHidden} core-only {coreOnly} (hidden {coreOnlyHidden}) fly-card max {maxErr:F3}; {fp.Describe()}");
            if (otherHidden > 0) _failures.Add($"{label}: {otherHidden} draw(s) that are not pyrefly art hidden");
            if (coreOnlyHidden > 0) _failures.Add($"{label}: {coreOnlyHidden} core draw(s) of a program without wisps hidden");
            if (on && maxCards > 0 && maxFlies == 0) _failures.Add($"{label}: {maxCards} card(s) but no Remastered pyrefly");
            if (on && maxErr > 0.75f) _failures.Add($"{label}: a fly {maxErr:F2} from its card");
        }

        // a pyrefly-looking sheet the art table does not take (logged for the census, never hidden)
        private static bool LooksLikeWisp(string? tex) =>
            tex != null && (tex.Contains("_19_0_0_512_256") || tex.Contains("16032_") || tex.Contains("16128_"));

        private static string Folder(string? tex)
        {
            if (string.IsNullOrEmpty(tex)) return "-";
            string p = tex!.Replace('\\', '/');
            int i = p.IndexOf("PS3Data/", StringComparison.OrdinalIgnoreCase);
            if (i >= 0) p = p.Substring(i + 8);
            int slash = p.LastIndexOf('/');
            return slash > 0 ? p.Substring(0, slash) : p;
        }

        private IEnumerator Cost(GameHost host, FireRuntime fire)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var phases = new[] { ("classic", false), ("remastered", true), ("classic_again", false) };
            var main = new List<double>(8192); var render = new List<double>(8192); var gpu = new List<double>(8192);
            var means = new double[3, 3];
            var sb = new StringBuilder();
            sb.Append($"gpu {SystemInfo.graphicsDeviceName} api {SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height}\n");
            bool was = EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting);
            for (int p = 0; p < phases.Length; p++)
            {
                EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, phases[p].Item2);
                EffectsRuntime.Instance?.Draw?.RequestRebuild();
                // lane B202: the probes run through the settle so each span's sample buffers (about 1.5 MB, made the
                // first time a span ends) exist before the window, as BenchTest does; made inside it they were
                // counted as the look's own allocation (about 400 B a frame per span)
                BenchProbe.Reset();
                BenchProbe.On = true;
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;)
                {
                    yield return null;
                    BenchProbe.EndFrame();
                }
                BenchProbe.ClearSamples();
                main.Clear(); render.Clear(); gpu.Clear();
                int flies = 0, frames = 0;
                long gc0 = Allocation.AllocCounter.TotalBytes();
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < _costSeconds;)
                {
                    yield return null;
                    frames++;
                    flies = Math.Max(flies, fire.FieldPyreflies?.ActiveFlyCount ?? 0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double w = (recWaitPresent.Valid ? Math.Max(0, recWaitPresent.LastValue) : 0) + (recWaitFps.Valid ? Math.Max(0, recWaitFps.LastValue) : 0);
                        main.Add(Math.Max(0, recMain.LastValue - w) * 1e-6);
                    }
                    if (recRender.Valid && recRender.LastValue > 0) render.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpu.Add(recGpu.LastValue * 1e-6);
                    BenchProbe.EndFrame();
                }
                long gc1 = Allocation.AllocCounter.TotalBytes();
                BenchProbe.On = false;
                _probeCosts.Clear();
                BenchProbe.Report(_probeCosts, frames);
                _probeCosts.Sort((a, b) => b.ms_per_frame.CompareTo(a.ms_per_frame));
                var probes = new StringBuilder();
                foreach (var pc in _probeCosts)
                    if (pc.ms_per_frame >= 0.01)
                        probes.Append(' ').Append(pc.marker).Append(' ')
                            .Append(pc.ms_per_frame.ToString("F3", CultureInfo.InvariantCulture)).Append('/')
                            .Append(pc.p95_ms.ToString("F3", CultureInfo.InvariantCulture))
                            .Append(pc.alloc_bytes_per_frame >= 0 ? " " + pc.alloc_bytes_per_frame.ToString("F0", CultureInfo.InvariantCulture) + "B" : "");
                Stats(main, out means[p, 0], out double m95); Stats(render, out means[p, 1], out double r95); Stats(gpu, out means[p, 2], out double g95);
                string line = string.Format(CultureInfo.InvariantCulture,
                    "{0}: frames {1} flies {2} gc {3:F1} B/frame main work {4:F3}/{5:F3} render {6:F3}/{7:F3} gpu {8:F3}/{9:F3} ms (mean/p95)",
                    phases[p].Item1, frames, flies, gc0 >= 0 && gc1 >= gc0 && frames > 0 ? (gc1 - gc0) / (double)frames : -1,
                    means[p, 0], m95, means[p, 1], r95, means[p, 2], g95);
                sb.Append(line).Append('\n').Append("  spans (mean/p95 ms):").Append(probes).Append('\n');
                Log("cost " + line);
                Log("cost spans " + phases[p].Item1 + ":" + probes);
            }
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, was);
            string delta = string.Format(CultureInfo.InvariantCulture,
                "delta remastered - mean(classic): main work {0:+0.000;-0.000} render {1:+0.000;-0.000} gpu {2:+0.000;-0.000} ms",
                means[1, 0] - 0.5 * (means[0, 0] + means[2, 0]), means[1, 1] - 0.5 * (means[0, 1] + means[2, 1]),
                means[1, 2] - 0.5 * (means[0, 2] + means[2, 2]));
            sb.Append(delta).Append('\n');
            Log("cost " + delta);
            File.WriteAllText(Path.Combine(_outDir, "cost.txt"), sb.ToString());
            Application.targetFrameRate = 60;
        }

        private static void Stats(List<double> v, out double mean, out double p95)
        {
            if (v.Count == 0) { mean = p95 = -1; return; }
            v.Sort();
            double sum = 0;
            foreach (double x in v) sum += x;
            mean = sum / v.Count;
            p95 = v[Math.Min(v.Count - 1, (int)(v.Count * 0.95))];
        }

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

        private IEnumerator RecordFrames(string dir, int count)
        {
            Directory.CreateDirectory(dir);
            int savedRate = Application.targetFrameRate;
            Application.targetFrameRate = 60;
            RenderTexture? rt = null, small = null;
            var csv = new StringBuilder("frame\tupdate\ttime\n");
            try
            {
                for (int f = 0; f < count; f++)
                {
                    yield return new WaitForEndOfFrame();
                    csv.Append(f).Append('\t').Append(GameHost.Instance?.View.Current?.Update ?? 0).Append('\t')
                        .Append(Time.realtimeSinceStartupAsDouble.ToString("F4", CultureInfo.InvariantCulture)).Append('\n');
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
                Application.targetFrameRate = savedRate;
            }
            File.WriteAllText(Path.Combine(dir, "clip.csv"), csv.ToString());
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
                    catch (Exception e) { Debug.LogWarning($"ffxu field-pyreflies: {item.Path}: {e.Message}"); }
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

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _stop = true;
            _wake.Set();
            Debug.Log($"ffx selftest field-pyreflies: {(pass ? "PASS" : "FAIL")} ({why})");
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
