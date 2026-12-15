// FFXU (lane B393, desert-sand): live diagnostic, before/after capture and all-rooms census for Sanubia's sand
// sphere and sand flicker.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Dev-only runner (<c>--selftest-desert-sand=OUT_DIR</c>) for lane B393.
    /// Warps from <c>--devsave=64</c> to Sanubia Desert West (<c>bika03</c>, map 138), dumps per-update effect draws
    /// and captures matched Remastered + Classic stills and 60 fps clips at both owner spots:
    /// (1) Third-person view at entrance (the floating faceted sand sphere), and
    /// (2) Game-camera view over Cactuar Valley (the periodic sand mist flash).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class DesertSandSelfTest : MonoBehaviour
    {
        private string _outDir = "";
        private int _map = 138;
        private int _entrance = 2;
        private int _clipFrames = 120;
        private float _thirdYaw = 158f;
        private float _thirdZoom = 2.0f;
        private bool _skipClips;
        private bool _quadDumpOnly;
        private bool _censusAll;
        private int _censusMinMap;
        private HashSet<int>? _censusOnlyMaps;
        private int _shardIndex = 1, _shardCount = 1;
        private bool _done;
        private double _deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-desert-sand");
            if (string.IsNullOrEmpty(dir) || GameHost.Instance == null) return;
            var go = new GameObject("FFXU desert-sand self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<DesertSandSelfTest>();
            t._outDir = Path.GetFullPath(Path.IsPathRooted(dir!) ? dir! : Path.Combine(Paths.Data, dir!));
            t._map = GameSettings.Int("desert-map", 138);
            t._entrance = GameSettings.Int("desert-entrance", 2);
            t._clipFrames = Mathf.Clamp(GameSettings.Int("desert-clip-frames", 120), 0, 360);
            t._thirdYaw = GameSettings.Float("desert-yaw", 158f);
            t._thirdZoom = GameSettings.Float("desert-zoom", 2.0f);
            t._skipClips = GameSettings.Flag("desert-no-clips");
            t._quadDumpOnly = GameSettings.Flag("desert-quad-dump");
            t._censusAll = GameSettings.Flag("desert-census-all");
            t._censusMinMap = GameSettings.Int("desert-census-min-map", 0);
            if (GameSettings.Arg("desert-census-maps") is { Length: > 0 } only)
            {
                t._censusOnlyMaps = new HashSet<int>();
                foreach (var tok in only.Split(','))
                    if (int.TryParse(tok.Trim(), out int mid)) t._censusOnlyMaps.Add(mid);
            }
            if (GameSettings.Arg("desert-census-shard") is { Length: > 0 } shard)
            {
                var sp = shard.Split('/');
                if (sp.Length == 2 && int.TryParse(sp[0], out int k) && int.TryParse(sp[1], out int n) && k >= 1 && n >= 1 && k <= n)
                { t._shardIndex = k; t._shardCount = n; }
            }
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            StartCoroutine(Run());
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var effects = EffectsRuntime.Instance;
            if (host?.Game == null || world == null || effects == null || Late())
            { Finish(false, "host, world or effects runtime missing"); yield break; }

            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            Directory.CreateDirectory(_outDir);

            // Wait for initial devsave to settle with control.
            while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
            for (float wt = 0; !Late() && wt < 1.5f; wt += Time.unscaledDeltaTime) yield return null;
            if (Late()) { Finish(false, "timed out waiting for initial devsave"); yield break; }

            if (_censusAll)
            {
                yield return RunCensus(host, world, effects);
                yield break;
            }

            // Warp to target map (unless _map < 0, meaning stay on the devsave's room).
            if (_map >= 0 && host.View.Current?.World.Map != _map)
            {
                if (!host.Game.RequestMapJump(_map, _entrance))
                { Finish(false, $"warp to {_map},{_entrance} refused: {host.Game.LastError}"); yield break; }
                var grace = new WarpWait.ControlOrGrace(3.0);
                double warpEnd = Time.realtimeSinceStartupAsDouble + 20.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < warpEnd
                    && !(grace.Step(host, _map, Time.realtimeSinceStartupAsDouble) && world.ModelsPending == 0))
                    yield return null;
                if (Late() || !WarpWait.IsReady(host, _map))
                { Finish(false, $"timed out warping to {_map},{_entrance}"); yield break; }
            }

            // Let room settle for 1.5s.
            for (float wt = 0; !Late() && wt < 1.5f; wt += Time.unscaledDeltaTime) yield return null;

            var s0 = host.View.Current!;
            Debug.Log($"ffx desert-sand: arrived map={s0.World.Map} level={s0.World.Level} entrance={_entrance} ctrl={s0.World.PlayerControl} camEye={s0.Camera.Eye} camTarget={s0.Camera.Target}");
            foreach (var a in s0.Actors)
            {
                if (a.Player) Debug.Log($"ffx desert-sand: leader {a.Model} pos={a.Position} yaw={a.Yaw:F3}");
            }

            if (_quadDumpOnly)
            {
                yield return DumpGrowthQuads(effects.Draw, Path.Combine(_outDir, "growth-quads.txt"), 90);
                Finish(true, $"quad-dump map={s0.World.Map} level={s0.World.Level}");
                yield break;
            }

            // --- Part 1: Game camera mode at entrance (45 updates draw dump) ---
            yield return DumpUpdates(host, effects.Draw, Path.Combine(_outDir, "draws-game.txt"), 45);
            yield return DumpGrowthQuads(effects.Draw, Path.Combine(_outDir, "growth-quads.txt"), 35);

            // --- Part 2: Third-person camera at entrance (owner report 1747_bika03) ---
            var camModes = CameraModes.Instance;
            if (camModes != null)
            {
                camModes.Ask(CameraMode.Third);
                camModes.OrbitYaw = _thirdYaw;
                camModes.Zoom = _thirdZoom;
                double tEnd = Time.realtimeSinceStartupAsDouble + 3.0;
                while (!Late() && camModes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < tEnd)
                {
                    camModes.OrbitYaw = _thirdYaw;
                    camModes.Zoom = _thirdZoom;
                    yield return null;
                }
                for (int i = 0; i < 12; i++)
                {
                    camModes.OrbitYaw = _thirdYaw;
                    camModes.Zoom = _thirdZoom;
                    yield return null;
                }
                Debug.Log($"ffx desert-sand: third mode drawn={camModes.Drawn} yaw={_thirdYaw} zoom={_thirdZoom} camPos={StateView3D.ClassicCamera?.transform.position} camFwd={StateView3D.ClassicCamera?.transform.forward}");
                yield return DumpUpdates(host, effects.Draw, Path.Combine(_outDir, "draws-third.txt"), 30);

                // Remastered + Classic stills and clips in Third-person mode.
                LiveLook.Set(false, "desert-sand");
                yield return WaitFrames(8);
                yield return CapturePng(Path.Combine(_outDir, "third-remastered.png"));
                if (!_skipClips && _clipFrames > 0)
                    yield return CaptureClip(host, Path.Combine(_outDir, "clip-third-remastered"), Math.Min(_clipFrames, 90));

                LiveLook.Set(true, "desert-sand");
                yield return WaitFrames(8);
                yield return CapturePng(Path.Combine(_outDir, "third-classic.png"));
                if (!_skipClips && _clipFrames > 0)
                    yield return CaptureClip(host, Path.Combine(_outDir, "clip-third-classic"), Math.Min(_clipFrames, 90));

                LiveLook.Set(false, "desert-sand");
                camModes.Ask(CameraMode.Game);
                yield return WaitFrames(10);
            }

            // --- Part 3: Cactuar Valley overlook (owner report 1740/1743_bika03) ---
            // Exact camera from 1743_bika03: scene pos (336.8, 44.7, -409.9) looking at (346.8, 22.8, -344.1), fov 38.7
            // Note: Gd.Space.Point negates X, so field (336.8, -44.7, -409.9) -> Unity (-336.8, 44.7, -409.9)?
            // Let's check StateView3D's camera position at Game mode vs s0.Camera.Eye first!
            if (StateView3D.ClassicCamera != null)
            {
                var cp = StateView3D.ClassicCamera.transform.position;
                var ce = host.View.Current!.Camera.Eye;
                Debug.Log($"ffx desert-sand: unityCamPos=({cp.x:F2},{cp.y:F2},{cp.z:F2}) fieldCamEye=({ce.x:F2},{ce.y:F2},{ce.z:F2})");
            }
            // CloseUp takes Unity scene-space positions (same coordinates report.md logs as "the camera drawn: at (...) in scene space").
            world.CloseUp = (new Vector3(336.8f, 44.7f, -409.9f), new Vector3(346.8f, 22.8f, -344.1f));
            world.CloseUpFov = 38.7f;
            yield return WaitFrames(12);

            yield return DumpUpdates(host, effects.Draw, Path.Combine(_outDir, "draws-valley.txt"), 45);

            LiveLook.Set(false, "desert-sand");
            yield return WaitFrames(8);
            yield return CapturePng(Path.Combine(_outDir, "valley-remastered.png"));
            if (!_skipClips && _clipFrames > 0)
                yield return CaptureClip(host, Path.Combine(_outDir, "clip-valley-remastered"), _clipFrames);

            LiveLook.Set(true, "desert-sand");
            yield return WaitFrames(8);
            yield return CapturePng(Path.Combine(_outDir, "valley-classic.png"));
            if (!_skipClips && _clipFrames > 0)
                yield return CaptureClip(host, Path.Combine(_outDir, "clip-valley-classic"), _clipFrames);

            world.CloseUp = null;
            Finish(true, $"done map={_map} ent={_entrance} out={_outDir}");
        }

        private IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n && !Late(); i++) yield return null;
        }

        private IEnumerator DumpUpdates(GameHost host, EffectDrawView drawView, string path, int updates)
        {
            var sb = new StringBuilder(256 * 1024);
            uint lastUpd = 0;
            int count = 0;
            var eof = new WaitForEndOfFrame();
            while (!Late() && count < updates)
            {
                yield return eof;
                var c = drawView.Capture;
                if (c.Update == lastUpd) continue;
                lastUpd = c.Update;
                count++;
                var snap = host.View.Current;
                var eye = snap?.Camera.Eye ?? Vector3.zero;
                var camPos = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.position : Vector3.zero;
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "=== update {0} draws={1} verts={2} heldTotal={3} camPos=({4:F1},{5:F1},{6:F1}) fieldEye=({7:F1},{8:F1},{9:F1}) ===\n",
                    c.Update, c.Draws.Count, c.VertexCount, drawView.GrowthHeld,
                    camPos.x, camPos.y, camPos.z, eye.x, eye.y, eye.z);
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    var d = c.Draws[i];
                    var l = EffectDrawView.LookOf(d, c.Blends);
                    string id = drawView.IdOf(i) ?? "-";
                    int vis = d.VisibleVertices;
                    Vector3 minP = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 maxP = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    Vector2 minUv = new Vector2(float.MaxValue, float.MaxValue);
                    Vector2 maxUv = new Vector2(float.MinValue, float.MinValue);
                    Vector4 minC = new Vector4(9, 9, 9, 9), maxC = new Vector4(-9, -9, -9, -9);
                    int validP = 0, validC = 0, validUv = 0, validAll = 0;
                    int end = Math.Min(d.First + d.Vertices, c.VertexCount);
                    for (int v = d.First; v < end; v++)
                    {
                        var p = c.Positions[v];
                        var col = c.Colours[v];
                        var uv = c.Uvs[v];
                        bool vp = EffectDrawView.ValidPoint(p);
                        bool vc = !EffectDrawView.Unset(col);
                        bool vu = EffectDrawView.UvSet(uv);
                        if (vp)
                        {
                            validP++;
                            minP = Vector3.Min(minP, p);
                            maxP = Vector3.Max(maxP, p);
                        }
                        if (vc)
                        {
                            validC++;
                            Vector4 cv = col;
                            minC = Vector4.Min(minC, cv);
                            maxC = Vector4.Max(maxC, cv);
                        }
                        if (vu)
                        {
                            validUv++;
                            minUv = Vector2.Min(minUv, uv);
                            maxUv = Vector2.Max(maxUv, uv);
                        }
                        if (vp && vc && (!l.Textured || vu)) validAll++;
                    }
                    // Count non-degenerate triangles in raw index buffer
                    int rawTris = 0, degTris = 0, validTris = 0;
                    if (!d.LineList)
                    {
                        int iEnd = Math.Min(d.IndexFirst + d.IndexCount, c.Indices.Length) - 3;
                        for (int k = d.IndexFirst; k <= iEnd; k += 3)
                        {
                            rawTris++;
                            int a = c.Indices[k], b = c.Indices[k + 1], cc = c.Indices[k + 2];
                            if (a >= vis || b >= vis || cc >= vis || a == b || a == cc || b == cc) { degTris++; continue; }
                            if (EffectDrawView.ValidVertex(c, d.First + a, l.Textured, !l.IgnoresVertexColour, l.IsGroundSpecial)
                                && EffectDrawView.ValidVertex(c, d.First + b, l.Textured, !l.IgnoresVertexColour, l.IsGroundSpecial)
                                && EffectDrawView.ValidVertex(c, d.First + cc, l.Textured, !l.IgnoresVertexColour, l.IsGroundSpecial))
                                validTris++;
                        }
                    }
                    Vector3 center = validP > 0 ? (minP + maxP) * 0.5f : Vector3.zero;
                    Vector3 span = validP > 0 ? (maxP - minP) : Vector3.zero;
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "  [{0:D2}] id={1} key={2:X} pass={3} tex={4} flags={5:X} form={6} cull={7} blend={8}/{9}/{10} verts={11} held={12} idx={13} tris={14}/{15}(deg={16}) vp={17} vc={18} vu={19} ctr=({20:F1},{21:F1},{22:F1}) span=({23:F1},{24:F1},{25:F1}) uv=({26:F2}..{27:F2},{28:F2}..{29:F2}) a=({30:F3}..{31:F3})\n",
                        i, id, d.Key, d.Pass, d.Texture ?? "", d.Flags, l.Form, l.Cull,
                        l.Src, l.Dst, l.Op,
                        d.Vertices, d.HeldVertices, d.IndexCount, validTris, rawTris, degTris,
                        validP, validC, validUv,
                        center.x, center.y, center.z, span.x, span.y, span.z,
                        validUv > 0 ? minUv.x : 0, validUv > 0 ? maxUv.x : 0,
                        validUv > 0 ? minUv.y : 0, validUv > 0 ? maxUv.y : 0,
                        validC > 0 ? minC.w : 0, validC > 0 ? maxC.w : 0);
                }
            }
            File.WriteAllText(path, sb.ToString());
            Debug.Log($"ffx desert-sand: wrote {count} updates to {path}");
        }

        private sealed class PrevDraw
        {
            public uint Update;
            public string Id = "";
            public string Tex = "";
            public int Vertices;
            public int Held;
            public Vector3[] Pos = Array.Empty<Vector3>();
            public Color[] Col = Array.Empty<Color>();
            public Vector2[] Uv = Array.Empty<Vector2>();
            public int[] Idx = Array.Empty<int>();
        }

        private IEnumerator DumpGrowthQuads(EffectDrawView drawView, string path, int updates)
        {
            var sb = new StringBuilder(256 * 1024);
            var prev = new Dictionary<(ulong Key, int Nth), PrevDraw>();
            var nth = new Dictionary<ulong, int>();
            uint lastUpd = 0;
            int count = 0;
            int eventsLogged = 0;
            var eof = new WaitForEndOfFrame();
            while (!Late() && count < updates && eventsLogged < 6)
            {
                yield return eof;
                var c = drawView.Capture;
                if (c.Update == lastUpd) continue;
                lastUpd = c.Update;
                count++;
                nth.Clear();
                var curr = new Dictionary<(ulong Key, int Nth), PrevDraw>();
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    var d = c.Draws[i];
                    nth.TryGetValue(d.Key, out int n); nth[d.Key] = n + 1;
                    var idKey = (d.Key, n);
                    string id = drawView.IdOf(i) ?? "-";
                    var snap = new PrevDraw
                    {
                        Update = c.Update,
                        Id = id,
                        Tex = d.Texture ?? "",
                        Vertices = d.Vertices,
                        Held = d.HeldVertices,
                        Pos = new Vector3[d.Vertices],
                        Col = new Color[d.Vertices],
                        Uv = new Vector2[d.Vertices],
                        Idx = new int[d.IndexCount],
                    };
                    if (d.Vertices > 0 && d.First + d.Vertices <= c.VertexCount)
                    {
                        Array.Copy(c.Positions, d.First, snap.Pos, 0, d.Vertices);
                        Array.Copy(c.Colours, d.First, snap.Col, 0, d.Vertices);
                        Array.Copy(c.Uvs, d.First, snap.Uv, 0, d.Vertices);
                    }
                    if (d.IndexCount > 0 && d.IndexFirst + d.IndexCount <= c.IndexCount)
                        Array.Copy(c.Indices, d.IndexFirst, snap.Idx, 0, d.IndexCount);
                    curr[idKey] = snap;

                    if (prev.TryGetValue(idKey, out var was) && (d.Vertices > was.Vertices || d.HeldVertices > 0))
                    {
                        eventsLogged++;
                        sb.AppendFormat(CultureInfo.InvariantCulture,
                            "=== GROWTH #{0} id={1} key={2:X} nth={3} tex={4} upd {5}->{6} verts {7}->{8} held={9} ===\n",
                            eventsLogged, id, d.Key, n, d.Texture ?? "", was.Update, c.Update, was.Vertices, d.Vertices, d.HeldVertices);
                        AppendQuads(sb, "PREV", was);
                        AppendQuads(sb, "CURR", snap);
                    }
                }
                prev = curr;
            }
            File.WriteAllText(path, sb.ToString());
            Debug.Log($"ffx desert-sand: wrote {eventsLogged} growth quad dumps ({count} updates) to {path}");
        }

        private static void AppendQuads(StringBuilder sb, string tag, PrevDraw p)
        {
            int quads = p.Vertices / 4;
            int tail = p.Vertices % 4;
            sb.AppendFormat(CultureInfo.InvariantCulture, "  {0} upd={1} verts={2} (quads={3}, rem={4}) idx={5}\n",
                tag, p.Update, p.Vertices, quads, tail, p.Idx.Length);
            int limit = Math.Min(quads, 32);
            int start = quads > 32 ? quads - 32 : 0;
            for (int q = start; q < quads; q++)
            {
                int b = q * 4;
                Vector3 ctr = (p.Pos[b] + p.Pos[b + 1] + p.Pos[b + 2] + p.Pos[b + 3]) * 0.25f;
                float size = 0;
                for (int k = 0; k < 4; k++)
                    for (int j = k + 1; j < 4; j++)
                    {
                        var dd = p.Pos[b + k] - p.Pos[b + j];
                        size = Math.Max(size, Math.Max(Math.Abs(dd.x), Math.Max(Math.Abs(dd.y), Math.Abs(dd.z))));
                    }
                int iBase = q * 6;
                string idxStr = iBase + 5 < p.Idx.Length
                    ? $"{p.Idx[iBase]},{p.Idx[iBase + 1]},{p.Idx[iBase + 2]},{p.Idx[iBase + 3]},{p.Idx[iBase + 4]},{p.Idx[iBase + 5]}"
                    : "-";
                Color c0 = p.Col[b], c3 = p.Col[b + 3];
                bool uniformCol = c0 == p.Col[b + 1] && c0 == p.Col[b + 2] && c0 == c3;
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "    q{0:D2} ctr=({1:F1},{2:F1},{3:F1}) sz={4:F1} p0=({5:F1},{6:F1},{7:F1}) c0=({8:F3},{9:F3},{10:F3},{11:F3}) uni={12} uv0=({13:F2},{14:F2}) uv3=({15:F2},{16:F2}) idx=[{17}]\n",
                    q, ctr.x, ctr.y, ctr.z, size,
                    p.Pos[b].x, p.Pos[b].y, p.Pos[b].z,
                    c0.r, c0.g, c0.b, c0.a, uniformCol ? 1 : 0,
                    p.Uv[b].x, p.Uv[b].y, p.Uv[b + 3].x, p.Uv[b + 3].y, idxStr);
            }
            if (limit < quads)
                sb.AppendFormat(CultureInfo.InvariantCulture, "    (showed last {0} of {1} quads)\n", limit, quads);
        }

        private IEnumerator CapturePng(string path)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
            try
            {
                rgb.SetPixels32(rgba.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx desert-sand: shot {path} ({rgb.width}x{rgb.height})");
            }
            finally
            {
                UnityEngine.Object.Destroy(rgba);
                UnityEngine.Object.Destroy(rgb);
            }
        }

        private IEnumerator CaptureClip(GameHost host, string dir, int frames)
        {
            Directory.CreateDirectory(dir);
            var clip = new FrameClip(dir, frames);
            var eof = new WaitForEndOfFrame();
            int prevFps = Application.targetFrameRate;
            int prevVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            try
            {
                while (!Late() && clip.Frames < frames)
                {
                    yield return eof;
                    clip.Frame(host.View.Current?.Update ?? 0);
                }
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
            }
            finally
            {
                clip.Close();
                Application.targetFrameRate = prevFps;
                QualitySettings.vSyncCount = prevVsync;
            }
            Debug.Log($"ffx desert-sand: clip {dir} ({frames} frames)");
        }

        private sealed class CensusDraw
        {
            public string Id = "";
            public ulong Key;
            public int Nth;
            public string Tex = "";
            public int BaseSamples, ShiftSamples;
            public int HeldUpdates, CarriedUpdates, PairedUpdates;
            public Vector3 BaseCtrSum, ShiftCtrSum;
            public Vector3 MaxSpan;
            public int MaxVerts, BaseDegMax, ShiftDegMax;
        }

        private IEnumerator RunCensus(GameHost host, StateView3D world, EffectsRuntime effects)
        {
            string catJson = host.Game!.ClassicMapCatalogue("en");
            var rooms = RoomGraphData.ParseCatalogueRooms(catJson, "en");
            var seenLevels = new HashSet<string>(StringComparer.Ordinal);
            var targets = new List<(int Map, int Ent, string Level, string Name)>();
            foreach (var r in rooms)
            {
                if (SelfTestProgress.IsTitleOrOpeningMap(r.Map) || r.Map <= 3) continue;
                if (_censusMinMap > 0 && r.Map < _censusMinMap) continue;
                if (_censusOnlyMaps != null && !_censusOnlyMaps.Contains(r.Map)) continue;
                if (string.IsNullOrEmpty(r.Level) || r.Level.Contains("/titl/") || r.Level.Contains("/grid/")) continue;
                if (!seenLevels.Add(r.Level)) continue;
                int ent = r.Map == 310 ? 1 : 0;
                targets.Add((r.Map, ent, r.Level, r.DisplayName));
            }
            // If a room jumps into a cutscene/event that stops subsequent warps, abort after 5 consecutive timeouts.
            var myTargets = new List<(int Map, int Ent, string Level, string Name)>();
            for (int i = 0; i < targets.Count; i++)
                if ((i % _shardCount) == (_shardIndex - 1)) myTargets.Add(targets[i]);

            var roomsSb = new StringBuilder();
            roomsSb.AppendLine("map\tlevel\tname\tstatus\tdraws\theld_updates\tcarried_updates\tpaired_updates\tcam_vfx_draws\town_cam_applied");
            var carriedSb = new StringBuilder();
            carriedSb.AppendLine("map\tlevel\tid\tkey\tnth\ttex\tmax_verts\theld_updates\tcarried_updates\tpaired_updates");
            var camSb = new StringBuilder();
            camSb.AppendLine("map\tlevel\tid\tkey\tnth\ttex\tmax_verts\tshift_dist\tdot_shift\tbase_ctr\tshift_ctr\tmax_span");

            var shiftDelta = new Vector3(80f, 30f, 80f);
            float shiftLen = shiftDelta.magnitude;
            var shiftDir = shiftDelta / shiftLen;
            var viewMat = new float[16];
            var eof = new WaitForEndOfFrame();
            int visited = 0, failed = 0, streakTimeout = 0;

            foreach (var t in myTargets)
            {
                if (Late()) break;
                if (!host.Game.RequestMapJump(t.Map, t.Ent))
                {
                    roomsSb.AppendLine($"{t.Map}\t{t.Level}\t{t.Name}\trefused\t0\t0\t0\t0\t0\t0");
                    failed++;
                    continue;
                }
                var grace = new WarpWait.ControlOrGrace(1.5);
                double warpEnd = Time.realtimeSinceStartupAsDouble + 8.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < warpEnd
                    && !(grace.Step(host, t.Map, Time.realtimeSinceStartupAsDouble) && world.ModelsPending == 0))
                    yield return null;
                if (Late() || !WarpWait.IsReady(host, t.Map))
                {
                    roomsSb.AppendLine($"{t.Map}\t{t.Level}\t{t.Name}\twarp_timeout\t0\t0\t0\t0\t0\t0");
                    failed++;
                    streakTimeout++;
                    if (streakTimeout >= 6) break;
                    continue;
                }
                streakTimeout = 0;
                // Let room effects populate (~0.8s)
                for (float wt = 0; !Late() && wt < 0.8f; wt += Time.unscaledDeltaTime) yield return null;

                var level = host.View.Current?.World.Level ?? t.Level;
                var map = new Dictionary<(ulong Key, int Nth), CensusDraw>();
                var nth = new Dictionary<ulong, int>();
                var carriedSet = new HashSet<int>();
                var pairedSet = new HashSet<int>();
                uint lastUpd = 0;
                int roomHeld = 0, roomCarried = 0, roomPaired = 0;

                // Phase A: 30 updates in Game camera mode
                int updCount = 0;
                double phaseEnd = Time.realtimeSinceStartupAsDouble + 3.0;
                while (!Late() && updCount < 30 && Time.realtimeSinceStartupAsDouble < phaseEnd)
                {
                    yield return eof;
                    var c = effects.Draw.Capture;
                    if (c.Update == lastUpd) continue;
                    lastUpd = c.Update;
                    updCount++;
                    carriedSet.Clear();
                    foreach (int idx in effects.Draw.GrowthCarried) carriedSet.Add(idx);
                    pairedSet.Clear();
                    foreach (int idx in effects.Draw.GrowthPaired) pairedSet.Add(idx);
                    nth.Clear();
                    for (int i = 0; i < c.Draws.Count; i++)
                    {
                        var d = c.Draws[i];
                        nth.TryGetValue(d.Key, out int n); nth[d.Key] = n + 1;
                        var k = (d.Key, n);
                        if (!map.TryGetValue(k, out var tr))
                        {
                            tr = new CensusDraw { Id = effects.Draw.IdOf(i) ?? "-", Key = d.Key, Nth = n, Tex = Path.GetFileName(d.Texture ?? "") };
                            map[k] = tr;
                        }
                        if (d.Vertices > tr.MaxVerts) tr.MaxVerts = d.Vertices;
                        if (d.HeldVertices > 0) { tr.HeldUpdates++; roomHeld++; }
                        if (carriedSet.Contains(i)) { tr.CarriedUpdates++; roomCarried++; }
                        if (pairedSet.Contains(i)) { tr.PairedUpdates++; roomPaired++; }
                        if (TryDrawBounds(c, d, out var ctr, out var span))
                        {
                            tr.BaseCtrSum += ctr;
                            tr.BaseSamples++;
                            tr.MaxSpan = Vector3.Max(tr.MaxSpan, span);
                        }
                    }
                }

                // Phase B: shift own VFX camera by (+80, +30, +80) for 8 updates to detect camera-attached VFX
                ulong appliedBefore = host.Game.FxOwnCameraApplied;
                var cam = StateView3D.ClassicCamera;
                if (cam != null && CameraMath.BuildFieldViewMatrix(cam.transform.position + shiftDelta, cam.transform.forward, cam.transform.up, viewMat))
                {
                    host.Game.SetFxCullBypass(true);
                    host.Game.SetOwnVfxCamera(true, viewMat);
                    int shiftUpds = 0;
                    double shiftEnd = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (!Late() && shiftUpds < 8 && Time.realtimeSinceStartupAsDouble < shiftEnd)
                    {
                        yield return eof;
                        var c = effects.Draw.Capture;
                        if (c.Update == lastUpd) continue;
                        lastUpd = c.Update;
                        shiftUpds++;
                        if (shiftUpds <= 2) continue; // skip 1-2 transition updates
                        nth.Clear();
                        for (int i = 0; i < c.Draws.Count; i++)
                        {
                            var d = c.Draws[i];
                            nth.TryGetValue(d.Key, out int n); nth[d.Key] = n + 1;
                            if (map.TryGetValue((d.Key, n), out var tr) && TryDrawBounds(c, d, out var ctr, out _))
                            {
                                tr.ShiftCtrSum += ctr;
                                tr.ShiftSamples++;
                            }
                        }
                    }
                    host.Game.SetOwnVfxCamera(false, null);
                    host.Game.SetFxCullBypass(false);
                }
                ulong appliedDelta = host.Game.FxOwnCameraApplied - appliedBefore;

                int camVfxCount = 0;
                foreach (var tr in map.Values)
                {
                    if (tr.HeldUpdates > 0 || tr.CarriedUpdates > 0 || tr.PairedUpdates > 0)
                    {
                        carriedSb.AppendFormat(CultureInfo.InvariantCulture,
                            "{0}\t{1}\t{2}\t{3:X}\t{4}\t{5}\t{6}\t{7}\t{8}\t{9}\n",
                            t.Map, level, tr.Id, tr.Key, tr.Nth, tr.Tex, tr.MaxVerts, tr.HeldUpdates, tr.CarriedUpdates, tr.PairedUpdates);
                    }
                    if (tr.BaseSamples > 0 && tr.ShiftSamples > 0)
                    {
                        var bCtr = tr.BaseCtrSum / tr.BaseSamples;
                        var sCtr = tr.ShiftCtrSum / tr.ShiftSamples;
                        var diff = sCtr - bCtr;
                        float dist = diff.magnitude;
                        float dot = dist > 1e-3f ? Vector3.Dot(diff / dist, shiftDir) : 0f;
                        if (dist >= 45f && dist <= 135f && dot >= 0.80f)
                        {
                            camVfxCount++;
                            camSb.AppendFormat(CultureInfo.InvariantCulture,
                                "{0}\t{1}\t{2}\t{3:X}\t{4}\t{5}\t{6}\t{7:F1}\t{8:F3}\t({9:F1},{10:F1},{11:F1})\t({12:F1},{13:F1},{14:F1})\t({15:F1},{16:F1},{17:F1})\n",
                                t.Map, level, tr.Id, tr.Key, tr.Nth, tr.Tex, tr.MaxVerts, dist, dot,
                                bCtr.x, bCtr.y, bCtr.z, sCtr.x, sCtr.y, sCtr.z,
                                tr.MaxSpan.x, tr.MaxSpan.y, tr.MaxSpan.z);
                        }
                    }
                }
                roomsSb.AppendFormat(CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2}\tok\t{3}\t{4}\t{5}\t{6}\t{7}\t{8}\n",
                    t.Map, level, t.Name, map.Count, roomHeld, roomCarried, roomPaired, camVfxCount, appliedDelta);
                visited++;
                if ((visited % 10) == 0)
                {
                    File.WriteAllText(Path.Combine(_outDir, "rooms.tsv"), roomsSb.ToString());
                    File.WriteAllText(Path.Combine(_outDir, "carried.tsv"), carriedSb.ToString());
                    File.WriteAllText(Path.Combine(_outDir, "camera_vfx.tsv"), camSb.ToString());
                }
            }

            File.WriteAllText(Path.Combine(_outDir, "rooms.tsv"), roomsSb.ToString());
            File.WriteAllText(Path.Combine(_outDir, "carried.tsv"), carriedSb.ToString());
            File.WriteAllText(Path.Combine(_outDir, "camera_vfx.tsv"), camSb.ToString());
            Finish(true, $"census shard={_shardIndex}/{_shardCount} visited={visited} failed={failed}");
        }

        private static bool TryDrawBounds(EffectDrawView.Frame c, EffectDrawView.Draw d, out Vector3 ctr, out Vector3 span)
        {
            ctr = Vector3.zero; span = Vector3.zero;
            int end = Math.Min(d.First + d.VisibleVertices, c.VertexCount);
            if (d.First < 0 || end <= d.First) return false;
            var minP = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var maxP = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            int valid = 0;
            for (int v = d.First; v < end; v++)
            {
                var p = c.Positions[v];
                if (!EffectDrawView.ValidPoint(p)) continue;
                minP = Vector3.Min(minP, p);
                maxP = Vector3.Max(maxP, p);
                valid++;
            }
            if (valid == 0) return false;
            ctr = (minP + maxP) * 0.5f;
            span = maxP - minP;
            return true;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest desert-sand: {(success ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
