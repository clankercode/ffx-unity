// FFXU (lane B474, bridge-shadow): draws the room's overhead triangles into the shadow map (shadows only).
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Lane B474: a map part bigger than a prop never casts as a whole (<see cref="ShadowSettings.ApplyMapCasters"/>),
    /// so the Oldroad bridge (mihn05) threw no shadow from its deck or rails onto the path under it, only its struts'
    /// (the foliage look's plant cards). Here, for each room-sized part, the triangles that hang over the walk mesh
    /// (<see cref="OverheadCasters"/>) are cut out into a mesh of their own and drawn into the shadow map each frame with
    /// the part's own materials, placement and layer: a deck, a rail, an arch, an awning or an overhanging cliff casts
    /// onto the floor under it, while the walls and ground beside it stay off as before. The part's meshes are taken
    /// on the main thread (read-only snapshots), the walk mesh is read and the plan made on a worker, and the meshes are
    /// built a few a frame. Remastered only, with shadows on and not in the blob fallback; bone-skinned and morphing
    /// parts are left out (their shape moves); plant submeshes the foliage look already casts are skipped.
    /// </summary>
    internal static class OverheadCasterView
    {
        /// <summary>Dev builds: <c>--shadows-no-overhead</c> keeps the rule before lane B474 (before pictures, cost A/B).</summary>
        internal static bool Disabled => ShadowSettings.LegacyOverhead;

        /// <summary>The last planned room's counts (the log line and the self-check).</summary>
        internal static int Parts { get; private set; }
        internal static int Triangles { get; private set; }
        internal static int Draws { get; private set; }

        private sealed class Source
        {
            public Renderer Renderer = null!;
            public Mesh Mesh = null!;
            public Matrix4x4 ToWorld;
            public bool[] Casts = Array.Empty<bool>();
            public bool Sky;
        }

        private sealed class Entry
        {
            public Renderer Renderer = null!;
            public OverheadCasters.CompactMesh Data = null!;
            public Mesh? Mesh;
            /// <summary>Per submesh of <see cref="Mesh"/>: drawn by the foliage look already (its plant card).</summary>
            public bool[] Skip = Array.Empty<bool>();
        }

        private sealed class Job
        {
            public string Level = "";
            public IReadOnlyList<ClassicLibrary.Part>? Parts;
            public readonly List<Source> Sources = new();
            public readonly Dictionary<Mesh, FoliageMeshCopy> Copies = new();
            public CancellationTokenSource Cts = new();
            public Task<Result?>? Task;
            public double TakeMs;
        }

        private sealed class Result
        {
            public readonly List<(int Source, OverheadCasters.CompactMesh Mesh)> Meshes = new();
            public OverheadCasters.RoomPlan? Plan;
            public int FloorTriangles;
            public double PlanMs;
            public string? Note;
        }

        private static Job? _job;
        private static readonly List<Job> _abandoned = new();
        private static readonly List<Entry> _entries = new();
        private static int _built;
        private static RenderParams _params;
        private static MaterialPropertyBlock? _props;
        private static bool _paramsReady;
        private static readonly List<Material> MatScratch = new();

        /// <summary>
        /// Called by <see cref="ShadowView.Tick"/> each frame while shadows are on, after the room's parts are
        /// classified: starts a plan for a new parts list, finishes one, builds a few meshes, and draws.
        /// </summary>
        internal static void Tick(string level, IReadOnlyList<ClassicLibrary.Part>? parts, bool cast)
        {
            ReleaseAbandoned();
            if (Disabled) return;
            if (parts == null || parts.Count == 0) { Clear(); return; }
            if (_job == null || !ReferenceEquals(_job.Parts, parts)) Start(level, parts);
            Finish();
            BuildSome();
            if (cast) Draw();
        }

        /// <summary>Drops the room's casters (room change, shadows off, Classic).</summary>
        internal static void Clear()
        {
            if (_job != null)
            {
                _job.Cts.Cancel();
                _abandoned.Add(_job);
                _job = null;
            }
            foreach (var e in _entries)
            {
                if (e.Mesh == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(e.Mesh);
                else UnityEngine.Object.DestroyImmediate(e.Mesh);
            }
            _entries.Clear();
            _built = 0;
            Parts = Triangles = Draws = 0;
            ReleaseAbandoned();
        }

        private static void Start(string level, IReadOnlyList<ClassicLibrary.Part> parts)
        {
            Clear();
            if (GameHost.Instance?.Game is not { } game || GameHost.Instance.View.Current is not { } snap) return;
            if (snap.World.Level != level) return;
            long began = Stopwatch.GetTimestamp();
            var job = new Job { Level = level, Parts = parts };
            var skies = StateView3D.Instance?.SkyRenderers;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var r = p.Renderer;
                var mesh = p.Mesh;
                if (r == null || mesh == null || !p.Meta.ObjId.HasValue || !mesh.isReadable) continue;
                // a part that casts already (prop-sized) is left to its renderer
                if (r.shadowCastingMode != ShadowCastingMode.Off) continue;
                // bone-skinned or morphing: its shape moves, a snapshot would cast the wrong shape
                if (r is SkinnedMeshRenderer skin && (FoliageRuntime.HasBoneSkinning(skin, mesh) || mesh.blendShapeCount > 0)) continue;
                var mats = r.sharedMaterials;
                var casts = new bool[mesh.subMeshCount];
                bool any = false;
                for (int s = 0; s < casts.Length && s < mats.Length; s++)
                {
                    var m = mats[s];
                    casts[s] = m != null && m.shader != null && ShadowSettings.IsMapShader(m.shader.name) && m.GetShaderPassEnabled("ShadowCaster");
                    any |= casts[s];
                }
                if (!any) continue;
                if (!job.Copies.ContainsKey(mesh))
                {
                    var copy = new FoliageMeshCopy();
                    if (!copy.Take(mesh)) continue;
                    job.Copies[mesh] = copy;
                }
                job.Sources.Add(new Source
                {
                    Renderer = r, Mesh = mesh, ToWorld = r.localToWorldMatrix, Casts = casts,
                    Sky = RoomMap.MapSurfaces.IsSky(p.Meta.DobjKind) || RoomMap.MapView.IsSkyRenderer(skies, r),
                });
            }
            job.TakeMs = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
            _job = job;
            if (job.Sources.Count == 0) { Log(job, null); return; }
            int map = snap.World.Map;
            var ct = job.Cts.Token;
            var sources = job.Sources.ToArray();
            var copies = job.Copies;
            job.Task = FrameWorkers.Run(() => PlanOnWorker(game, level, map, sources, copies, ct), ct);
        }

        private static Result? PlanOnWorker(FfxGame game, string level, int map, Source[] sources,
            Dictionary<Mesh, FoliageMeshCopy> copies, CancellationToken ct)
        {
            long began = Stopwatch.GetTimestamp();
            var result = new Result();
            ct.ThrowIfCancellationRequested();
            var data = RoomMap.MapData.Parse(game.ClassicMapGameData(level), map);
            if (data?.Walk == null) { result.Note = "no walk mesh"; return result; }
            var floor = OverheadFloor.FromWalk(data.Walk);
            result.FloorTriangles = floor.TriangleCount;
            if (floor.TriangleCount == 0) { result.Note = "no open walk triangles"; return result; }
            foreach (var copy in copies.Values) { ct.ThrowIfCancellationRequested(); copy.Read(); }
            var inputs = new OverheadCasters.PartInput?[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var src = sources[i];
                var copy = copies[src.Mesh];
                var local = copy.Vertices;
                var world = new Vector3[local.Length];
                for (int v = 0; v < local.Length; v++) world[v] = src.ToWorld.MultiplyPoint3x4(local[v]);
                var subs = new int[]?[copy.SubmeshTris.Length];
                for (int s = 0; s < subs.Length; s++) subs[s] = s < src.Casts.Length && src.Casts[s] ? copy.SubmeshTris[s] : null;
                inputs[i] = new OverheadCasters.PartInput { Points = world, Submeshes = subs, Sky = src.Sky };
            }
            var plan = OverheadCasters.Plan(floor, inputs);
            result.Plan = plan;
            for (int i = 0; i < sources.Length; i++)
            {
                var pp = plan.Parts[i];
                if (pp == null || !pp.Kept) continue;
                var copy = copies[sources[i].Mesh];
                var mesh = OverheadCasters.Compact(pp.Submeshes, copy.Vertices, copy.Normals, copy.Uv0, copy.Uv1, copy.Colours);
                if (mesh.Triangles > 0) result.Meshes.Add((i, mesh));
            }
            result.PlanMs = (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency;
            return result;
        }

        private static void Finish()
        {
            var job = _job;
            if (job?.Task == null || !job.Task.IsCompleted) return;
            var task = job.Task;
            job.Task = null;
            foreach (var copy in job.Copies.Values) copy.Release();
            if (!task.IsCompletedSuccessfully)
            {
                if (task.IsFaulted)
                    Debug.LogWarning($"ffx shadows: {ShadowRule.Key(job.Level)}: overhead casters failed ({task.Exception?.GetBaseException().Message})");
                return;
            }
            var result = task.Result;
            if (result == null) return;
            foreach (var (source, mesh) in result.Meshes)
                _entries.Add(new Entry { Renderer = job.Sources[source].Renderer, Data = mesh });
            Log(job, result);
        }

        private static void Log(Job job, Result? result)
        {
            var plan = result?.Plan;
            Parts = plan?.CastParts ?? 0;
            Triangles = plan?.CastTriangles ?? 0;
            string why = result?.Note is { } note ? $" ({note})" : plan != null && plan.Roofed ? " (roofed: indoors, none cast)" : "";
            Debug.Log(System.FormattableString.Invariant(
                $"ffx shadows: {ShadowRule.Key(job.Level)}: overhead casters: {Parts} parts, {Triangles} triangles cast of {plan?.OverheadTriangles ?? 0} overhead in {job.Sources.Count} room-sized parts; room share {plan?.RoomShare ?? 0:F3}{why}; take {job.TakeMs:F2} ms, plan {result?.PlanMs ?? 0:F1} ms (worker)"));
        }

        /// <summary>Tests: a planned caster for <paramref name="renderer"/>, built and drawn as a room's would be.</summary>
        internal static void AddForTest(Renderer renderer, OverheadCasters.CompactMesh data)
        {
            _entries.Add(new Entry { Renderer = renderer, Data = data });
            BuildSome();
        }

        /// <summary>Tests: one frame's shadow-map draws (<see cref="Draws"/> counts them).</summary>
        internal static void DrawForTest() => Draw();

        /// <summary>Makes the planned meshes, within about a millisecond a frame.</summary>
        private static void BuildSome()
        {
            if (_built >= _entries.Count) return;
            long began = Stopwatch.GetTimestamp();
            while (_built < _entries.Count)
            {
                var e = _entries[_built++];
                var d = e.Data;
                var mesh = new Mesh { name = "FFXU overhead caster", hideFlags = HideFlags.DontSave };
                if (d.Vertices.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(d.Vertices);
                if (d.Normals != null) mesh.SetNormals(d.Normals);
                if (d.Uv0 != null) mesh.SetUVs(0, d.Uv0);
                if (d.Uv1 != null) mesh.SetUVs(1, d.Uv1);
                if (d.Colours != null) mesh.SetColors(d.Colours);
                mesh.subMeshCount = d.Submeshes.Length;
                for (int s = 0; s < d.Submeshes.Length; s++) mesh.SetTriangles(d.Submeshes[s], s, false);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                e.Mesh = mesh;
                e.Skip = new bool[d.Submeshes.Length];
                if ((Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency > 1) break;
            }
        }

        private static void Draw()
        {
            Draws = 0;
            if (_entries.Count == 0) return;
            if (!_paramsReady)
            {
                _params = new RenderParams { shadowCastingMode = ShadowCastingMode.ShadowsOnly, receiveShadows = false };
                _props = new MaterialPropertyBlock();
                _paramsReady = true;
            }
            var foliage = FoliageRuntime.Instance;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                var r = e.Renderer;
                if (e.Mesh == null || r == null) continue;
                if (!r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                // a part the classification turned on since (a look or quality change) casts as a whole
                if (r.shadowCastingMode != ShadowCastingMode.Off) continue;
                var src = e.Data.SourceSubmesh;
                for (int k = 0; k < src.Length; k++) e.Skip[k] = foliage != null && foliage.DrawsPlantShadow(r, src[k]);
                _params.layer = r.gameObject.layer;
                _params.renderingLayerMask = r.renderingLayerMask;
                var l2w = r.transform.localToWorldMatrix;
                _params.worldBounds = TransformBounds(e.Mesh.bounds, l2w);
                if (r.HasPropertyBlock()) { r.GetPropertyBlock(_props!); _params.matProps = _props; }
                else _params.matProps = null;
                // into a kept list: Renderer.sharedMaterials makes a new array each call (0.6 KB a frame on mihn05)
                r.GetSharedMaterials(MatScratch);
                var mats = MatScratch;
                for (int k = 0; k < src.Length; k++)
                {
                    if (e.Skip[k] || src[k] >= mats.Count) continue;
                    var m = mats[src[k]];
                    if (m == null || !m.GetShaderPassEnabled("ShadowCaster")) continue;
                    _params.material = m;
                    Graphics.RenderMesh(_params, e.Mesh, k, l2w);
                    Draws++;
                }
            }
        }

        private static Bounds TransformBounds(Bounds local, Matrix4x4 l2w) =>
            new Bounds(l2w.MultiplyPoint3x4(local.center), ShadowSettings.WorldBoundsSize(local, l2w));

        /// <summary>Snapshots of a cancelled plan are released once its worker is done with them (main thread only).</summary>
        private static void ReleaseAbandoned()
        {
            for (int i = _abandoned.Count - 1; i >= 0; i--)
            {
                var job = _abandoned[i];
                if (job.Task != null && !job.Task.IsCompleted) continue;
                foreach (var copy in job.Copies.Values) copy.Release();
                job.Cts.Dispose();
                _abandoned.RemoveAt(i);
            }
        }
    }
}
