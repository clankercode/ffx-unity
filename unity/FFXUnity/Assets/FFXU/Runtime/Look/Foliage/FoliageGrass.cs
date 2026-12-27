#nullable enable
// FFXU's generated grass (lane R6, foliage): GPU-instanced clumps of blades scattered over the ground the game marks
// as grassy. Nothing here comes from the game's files: the blade is built in code, and the ground's own texture (read
// on the GPU at run time) gives each clump its colour and says whether it grows at all.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Flora;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Scatters clumps of grass over up-facing ground triangles once per room (<see cref="Build"/>) and draws them
    /// once a frame (<see cref="Draw"/>), one instanced draw per ground material. The shader samples the ground's
    /// texture under each clump: a clump on a texel that isn't green or yellow-green collapses to nothing, so paths
    /// and sand in a mixed texture stay bare, and the colour and fog follow the classic map's own path.
    /// </summary>
    public sealed class FoliageGrass : IDisposable
    {
        /// <summary>A ground submesh to grow on: its renderer (for the world matrix and layer), the readable mesh,
        /// the submesh, its classic map material, and the share of its texture that is green (informational: 0 is unknown and grows; a negative value skips it).
        /// The shader's colour mask decides texel by texel either way.</summary>
        public struct Ground
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public int Submesh;
            public Material Material;
            public float GreenShare;
        }

        /// <summary>Lane B83: pre-extracted plain-data ground submesh safe for worker-thread scatter.</summary>
        internal struct ExtractedGround
        {
            public int MaterialIndex;
            public string RendererName;
            public int Submesh;
            public int Layer;
            public uint RenderingLayers;
            public Vector3[] Vertices;
            public Vector3[] Normals;
            public Vector2[] Uvs;
            public Color[] Colours;
            public int[] Triangles;
            public Matrix4x4 LocalToWorld;
        }

        internal sealed class BuiltData
        {
            public readonly List<Blade> AllBlades = new List<Blade>();
            public readonly List<(int MaterialIndex, int Start, int Count, int Layer, uint RenderingLayers)> Groups = new();
            public readonly PlantCells Cells = new PlantCells();
            public readonly List<Vector3> Samples = new List<Vector3>();
            public readonly List<string> Parts = new List<string>();
            public int Lifted;
            public float BuildMilliseconds;
        }

        /// <summary>One clump as the shader reads it (48 bytes, std430).</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Blade
        {
            public Vector3 Position;
            public float Seed;
            public Vector2 Uv;
            public uint Material;
            /// <summary>Path-edge and wall/rock proximity boost (0 open lawn .. 1 lush taller border; lane R9).</summary>
            public float Edge;
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>Triangles whose world normal is at least this upright grow grass.</summary>
        internal const float UpFacing = .6f;
        /// <summary>World units per metre (the map root is scaled x10).</summary>
        internal const float UnitsPerMetre = 10;
        /// <summary>The clump mesh's vertices (<see cref="BladeMesh"/>).</summary>
        internal const int BladeVertices = 27;

        /// <summary>
        /// How far a clump can be drawn from its place along any axis, in step with <c>GrassVert</c>: its tallest height
        /// (its lean, half that, and its width stay inside it) and the sway, a share of the height.
        /// </summary>
        internal static float Reach(Blade b) => 4.5f * (1 + .62f * Mathf.Clamp01(b.Edge)) * (1 + .35f * PlantCells.Sway);

        private static readonly int BladesId = Shader.PropertyToID("_Blades");
        private static readonly int MaxDistanceId = Shader.PropertyToID("_MaxDistance");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int UvOffsetId = Shader.PropertyToID("_UvOffset");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");
        private static readonly int AlphaThresholdId = Shader.PropertyToID("_AlphaThreshold");
        private static readonly int GrassCutId = Shader.PropertyToID("_GrassCut");

        private sealed class Group
        {
            public Material Source;
            public int Start, Count, Layer;
            public uint RenderingLayers;
            /// <summary>What the camera sees of the group (<see cref="PlantView.Runs"/>).</summary>
            public int FirstRun, Runs;
            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
        }

        private readonly Material _material;
        private readonly Mesh _blade;
        private readonly List<Group> _groups = new List<Group>();
        private GraphicsBuffer _buffer;
        private PlantCells? _cells;
        private readonly PlantView _view = new PlantView();

        /// <summary>Clumps in the field (each clump is three blades).</summary>
        public int Blades { get; private set; }
        /// <summary>World units from the camera; clumps shrink to nothing over the last 25%.</summary>
        public float MaxDistance { get; set; } = 400;
        /// <summary>A cap on clumps per room: a larger field is thinned evenly (lower density everywhere).</summary>
        public int MaxBlades { get; set; } = 200000;
        /// <summary>The last <see cref="Build"/>'s main-thread time, in milliseconds (for the cost check).</summary>
        public float BuildMilliseconds { get; private set; }
        /// <summary>Blades left out because they stood off the ground (on a canopy or a roof).</summary>
        public int Lifted { get; private set; }
        /// <summary>Per grassy part: blades on the ground of those scattered (the log).</summary>
        public readonly List<string> Parts = new List<string>();
        /// <summary>A sample of the blades' places (up to about 2048), for checks that aim at the grass.</summary>
        internal readonly List<Vector3> Samples = new List<Vector3>();

        public FoliageGrass()
        {
            var shader = Resources.Load<Shader>("FoliageGrass");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
                _material = new Material(shader) { name = "FoliageGrass", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            _blade = BladeMesh();
            _enqueue = Enqueue;
        }

        /// <summary>
        /// Replaces the field with clumps over the given ground, at <paramref name="density"/> clumps per square
        /// metre (before the colour mask). The same ground gives the same field every time.
        /// </summary>
        public void Build(IReadOnlyList<Ground> ground, float density) => Build(ground, density, null);

        /// <summary>
        /// As <see cref="Build(IReadOnlyList{Ground}, float)"/>, keeping only blades that stand on the ground:
        /// <paramref name="onGround"/> (world position) says whether a place is the room's floor or the slope up from it,
        /// not a green roof or a tree's flat canopy over it.
        /// </summary>
        public void Build(IReadOnlyList<Ground> ground, float density, Func<Vector3, bool>? onGround)
            => Build(ground, density, onGround, null);

        public void Build(IReadOnlyList<Ground> ground, float density, Func<Vector3, bool>? onGround, Func<Vector3, float>? edgeBoost)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Clear();
            Lifted = 0;
            Parts.Clear();
            if (ground == null || ground.Count == 0 || density <= 0) { BuildMilliseconds = 0; return; }

            // the meshes' data, read once even when several submeshes share a mesh
            var meshes = new Dictionary<Mesh, MeshData>();
            var sources = new List<Source>();
            float area = 0;
            for (int i = 0; i < ground.Count; i++)
            {
                var g = ground[i];
                if (g.Renderer == null || g.Mesh == null || g.Material == null || g.GreenShare < 0) continue;
                if (!g.Mesh.isReadable || g.Submesh < 0 || g.Submesh >= g.Mesh.subMeshCount) continue;
                if (!meshes.TryGetValue(g.Mesh, out var data)) meshes[g.Mesh] = data = new MeshData(g.Mesh);
                bool uv1 = g.Material.IsKeywordEnabled("FFX_UV1");
                var source = new Source
                {
                    Ground = g, Data = data, Triangles = g.Mesh.GetTriangles(g.Submesh),
                    Uvs = uv1 && data.Uv1.Length == data.Vertices.Length ? data.Uv1 : data.Uv0,
                    LocalToWorld = g.Renderer.localToWorldMatrix,
                };
                source.Area = UpArea(data.Vertices, source.Triangles, data.Normals, source.LocalToWorld);
                area += source.Area;
                sources.Add(source);
            }
            // thin evenly when the room would pass the cap
            if (area > 0 && MaxBlades > 0) density = Mathf.Min(density, MaxBlades / area);

            // one group per ground material, its clumps together in the buffer
            var lists = new List<List<Blade>>();
            var byMaterial = new Dictionary<Material, int>();
            foreach (var s in sources)
            {
                if (!byMaterial.TryGetValue(s.Ground.Material, out int index))
                {
                    index = _groups.Count;
                    byMaterial[s.Ground.Material] = index;
                    _groups.Add(new Group
                    {
                        Source = s.Ground.Material, Layer = s.Ground.Renderer.gameObject.layer,
                        RenderingLayers = s.Ground.Renderer.renderingLayerMask,
                    });
                    lists.Add(new List<Blade>());
                }
                var list = lists[index];
                int before = list.Count;
                Scatter(s.Data.Vertices, s.Uvs, s.Data.Colours, s.Data.Normals, s.Triangles, s.LocalToWorld, density,
                    (uint)index, list, edgeBoost);
                if (onGround != null)
                {
                    int kept = before;
                    float onMinY = float.PositiveInfinity, onMaxY = float.NegativeInfinity;
                    float offMinY = float.PositiveInfinity, offMaxY = float.NegativeInfinity;
                    for (int i = before; i < list.Count; i++)
                    {
                        float by = list[i].Position.y;
                        if (onGround(list[i].Position))
                        {
                            if (by < onMinY) onMinY = by; if (by > onMaxY) onMaxY = by;
                            list[kept++] = list[i];
                        }
                        else { if (by < offMinY) offMinY = by; if (by > offMaxY) offMaxY = by; }
                    }
                    // a part that is mostly off the ground (a canopy, a roof) grows nothing, not a fringe at its edge
                    int scattered = list.Count - before;
                    if (scattered > 0)
                    {
                        string onY = float.IsInfinity(onMinY) ? "-" : $"[{onMinY:F0},{onMaxY:F0}]";
                        string offY = float.IsInfinity(offMinY) ? "-" : $"[{offMinY:F0},{offMaxY:F0}]";
                        Parts.Add($"{s.Ground.Renderer.name}#{s.Ground.Submesh} {kept - before}/{scattered} onY={onY} offY={offY}");
                    }
                    if (kept - before < scattered * .4f) kept = before;
                    Lifted += list.Count - kept;
                    list.RemoveRange(kept, list.Count - kept);
                }
            }

            var all = new List<Blade>();
            for (int i = 0; i < _groups.Count; i++)
            {
                var group = _groups[i];
                var list = lists[i];
                group.Start = all.Count; group.Count = list.Count;
                all.AddRange(list);
            }
            _groups.RemoveAll(g => g.Count == 0);
            Blades = all.Count;
            Samples.Clear();
            int step = Mathf.Max(1, all.Count / 2048);
            for (int i = 0; i < all.Count; i += step) Samples.Add(all[i].Position);
            if (Blades > 0 && _material != null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Blades, Stride) { name = "FoliageGrass blades" };
                _buffer.SetData(all);
            }
            BuildMilliseconds = (float)clock.Elapsed.TotalMilliseconds;
        }

        /// <summary>Lane B83: pure C# worker-thread grass scatter over pre-extracted ground submeshes.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<ExtractedGround> sources, float density, int maxBlades,
            Func<Vector3, bool>? onGround, Func<Vector3, float>? edgeBoost)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = new BuiltData();
            if (sources == null || sources.Count == 0 || density <= 0)
            {
                result.BuildMilliseconds = 0;
                return result;
            }

            float area = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                area += UpArea(s.Vertices, s.Triangles, s.Normals, s.LocalToWorld);
            }
            if (area > 0 && maxBlades > 0) density = Mathf.Min(density, maxBlades / area);

            var lists = new List<List<Blade>>();
            var groupMeta = new List<(int MaterialIndex, int Layer, uint RenderingLayers)>();
            var byMat = new Dictionary<int, int>();

            for (int si = 0; si < sources.Count; si++)
            {
                var s = sources[si];
                if (!byMat.TryGetValue(s.MaterialIndex, out int index))
                {
                    index = groupMeta.Count;
                    byMat[s.MaterialIndex] = index;
                    groupMeta.Add((s.MaterialIndex, s.Layer, s.RenderingLayers));
                    lists.Add(new List<Blade>());
                }
                var list = lists[index];
                int before = list.Count;
                Scatter(s.Vertices, s.Uvs, s.Colours, s.Normals, s.Triangles, s.LocalToWorld, density,
                    (uint)index, list, edgeBoost);
                if (onGround != null)
                {
                    int kept = before;
                    float onMinY = float.PositiveInfinity, onMaxY = float.NegativeInfinity;
                    float offMinY = float.PositiveInfinity, offMaxY = float.NegativeInfinity;
                    for (int i = before; i < list.Count; i++)
                    {
                        float by = list[i].Position.y;
                        if (onGround(list[i].Position))
                        {
                            if (by < onMinY) onMinY = by; if (by > onMaxY) onMaxY = by;
                            list[kept++] = list[i];
                        }
                        else { if (by < offMinY) offMinY = by; if (by > offMaxY) offMaxY = by; }
                    }
                    int scattered = list.Count - before;
                    if (scattered > 0)
                    {
                        string onY = float.IsInfinity(onMinY) ? "-" : $"[{onMinY:F0},{onMaxY:F0}]";
                        string offY = float.IsInfinity(offMinY) ? "-" : $"[{offMinY:F0},{offMaxY:F0}]";
                        result.Parts.Add($"{s.RendererName}#{s.Submesh} {kept - before}/{scattered} onY={onY} offY={offY}");
                    }
                    if (kept - before < scattered * .4f) kept = before;
                    result.Lifted += list.Count - kept;
                    list.RemoveRange(kept, list.Count - kept);
                }
            }

            for (int i = 0; i < groupMeta.Count; i++)
            {
                var list = lists[i];
                if (list.Count == 0) continue;
                int start = result.AllBlades.Count;
                result.AllBlades.AddRange(list);
                result.Groups.Add((groupMeta[i].MaterialIndex, start, list.Count, groupMeta[i].Layer, groupMeta[i].RenderingLayers));
            }
            int step = Mathf.Max(1, result.AllBlades.Count / 2048);
            for (int i = 0; i < result.AllBlades.Count; i += step) result.Samples.Add(result.AllBlades[i].Position);
            foreach (var g in result.Groups) result.Cells.Add(result.AllBlades, g.Start, g.Count, BladeVertices, b => b.Position, Reach);
            result.BuildMilliseconds = (float)clock.Elapsed.TotalMilliseconds;
            return result;
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed grass data.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material> materials)
        {
            Clear();
            if (data == null || data.AllBlades.Count == 0)
            {
                BuildMilliseconds = data?.BuildMilliseconds ?? 0f;
                return;
            }
            Lifted = data.Lifted;
            Parts.AddRange(data.Parts);
            Samples.AddRange(data.Samples);
            for (int i = 0; i < data.Groups.Count; i++)
            {
                var g = data.Groups[i];
                if (g.MaterialIndex < 0 || g.MaterialIndex >= materials.Count || materials[g.MaterialIndex] == null) continue;
                _groups.Add(new Group
                {
                    Source = materials[g.MaterialIndex],
                    Start = g.Start,
                    Count = g.Count,
                    Layer = g.Layer,
                    RenderingLayers = g.RenderingLayers,
                });
            }
            _cells = data.Cells;
            Blades = data.AllBlades.Count;
            if (Blades > 0 && _material != null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Blades, Stride) { name = "FoliageGrass blades" };
                _buffer.SetData(data.AllBlades);
            }
            BuildMilliseconds = data.BuildMilliseconds;
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _groups.Clear();
            Samples.Clear();
            Parts.Clear();
            Lifted = 0;
            Blades = 0;
        }

        /// <summary>
        /// Sets the field up to be drawn for <paramref name="camera"/> this frame (once a frame; nothing when empty). The
        /// draw is a pass on that camera's renderer, after its opaque surfaces (the classic camera draws through its own
        /// passes, which <c>Graphics.RenderMeshPrimitives</c> does not reach).
        /// </summary>
        public void Draw(Camera camera)
        {
            _camera = camera;
            if (_buffer == null || _material == null || camera == null || Blades == 0) return;
            foreach (var group in _groups)
            {
                var source = group.Source;
                if (source == null) continue;
                var block = group.Block;
                block.SetBuffer(BladesId, _buffer);
                block.SetFloat(MaxDistanceId, Mathf.Max(MaxDistance, 1));
                var tex = source.HasProperty(TexId) ? source.GetTexture(TexId) : null;
                block.SetTexture(TexId, tex != null ? tex : Texture2D.whiteTexture);
                block.SetVector(MaterialColourId, source.HasProperty(MaterialColourId) ? source.GetVector(MaterialColourId) : Vector4.one);
                float fog = source.HasProperty(FogEffectId) ? source.GetFloat(FogEffectId) : 1;
                block.SetFloat(FogEffectId, source.IsKeywordEnabled("FFX_FOG") ? fog : 0);
                block.SetVector(UvOffsetId, source.IsKeywordEnabled("FFX_UV_SCROLL") && source.HasProperty(UvOffsetId)
                    ? source.GetVector(UvOffsetId) : Vector4.zero);
                block.SetVector(EmissivenessId, source.HasProperty(EmissivenessId) ? source.GetVector(EmissivenessId) : Vector4.zero);
                float cut = source.HasProperty(AlphaThresholdId) ? source.GetFloat(AlphaThresholdId) : 0;
                block.SetFloat(GrassCutId, source.IsKeywordEnabled("FFX_ALPHA_TEST") ? cut : -1);
            }
            if (!_hooked) { _hooked = true; RenderPipelineManager.beginCameraRendering += _enqueue; }
            _drawFrame = Time.frameCount;
        }

        private Camera? _camera;
        private bool _hooked;
        private int _drawFrame = -1;
        private UniversalAdditionalCameraData? _cameraData;
        private Camera? _cameraDataOf;
        private Pass? _pass;
        private Prepass? _prepass;
        private readonly System.Action<ScriptableRenderContext, Camera>? _enqueue;
        /// <summary>Frames the pass drew (the checks).</summary>
        public int PassFrames { get; private set; }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera != _camera || _drawFrame != Time.frameCount || _buffer == null || Blades == 0) return;
            if (camera != _cameraDataOf) { _cameraDataOf = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            _view.Set(camera);
            foreach (var group in _groups)
            {
                group.FirstRun = _view.Runs.Count;
                group.Runs = group.Source != null ? _view.Find(_cells, group.Start, group.Count, Mathf.Max(MaxDistance, 1)) : 0;
            }
            _pass ??= new Pass(this);
            _cameraData?.scriptableRenderer?.EnqueuePass(_pass);
            // lane B143: SSAO reads the prepass's normals, so the grass draws into it too (and into its depth)
            if (Looks.AmbientOcclusion.DepthNormalsPrepassPass.Wanted)
            {
                _prepass ??= new Prepass(this);
                _cameraData?.scriptableRenderer?.EnqueuePass(_prepass);
            }
        }

        /// <summary>Frames the depth-normals prepass drew the grass (lane B143; the checks).</summary>
        public int PrepassFrames { get; private set; }

        private void RecordDepthNormals(RasterCommandBuffer cmd)
        {
            if (_buffer == null || _material == null) return;
            int pass = _material.FindPass("DepthNormals");
            if (pass < 0) return;
            PrepassFrames++;
            foreach (var group in _groups) _view.Draw(cmd, _blade, _material, pass, group.Block, group.FirstRun, group.Runs);
        }

        private sealed class Prepass : Looks.AmbientOcclusion.DepthNormalsPrepassPass
        {
            private readonly FoliageGrass _owner;
            internal Prepass(FoliageGrass owner) { _owner = owner; }
            protected override string PassName => "FFXU foliage grass depth normals";
            protected override void Draw(RasterCommandBuffer cmd) => _owner.RecordDepthNormals(cmd);
        }

        private void Record(RasterCommandBuffer cmd)
        {
            if (_buffer == null || _material == null) return;
            PassFrames++;
            foreach (var group in _groups) _view.Draw(cmd, _blade, _material, 0, group.Block, group.FirstRun, group.Runs);
        }

        /// <summary>After the opaque surfaces, before the game's blended layers: the grass writes depth like the ground.</summary>
        private sealed class Pass : ScriptableRenderPass
        {
            private readonly FoliageGrass _owner;
            internal Pass(FoliageGrass owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FoliageGrass Owner = null!; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                using var builder = graph.AddRasterRenderPass<Data>("FFXU foliage grass", out var pass);
                pass.Owner = _owner;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid()) builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => p.Owner.Record(ctx.cmd));
            }
        }

        public void Dispose()
        {
            if (_hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= _enqueue; }
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_blade != null) CoreUtils.Destroy(_blade);
        }

        private sealed class MeshData
        {
            public readonly Vector3[] Vertices, Normals;
            public readonly Vector2[] Uv0, Uv1;
            public readonly Color[] Colours;

            public MeshData(Mesh mesh)
            {
                Vertices = mesh.vertices; Normals = mesh.normals; Uv0 = mesh.uv; Uv1 = mesh.uv2; Colours = mesh.colors;
            }
        }

        private sealed class Source
        {
            public Ground Ground;
            public MeshData Data;
            public int[] Triangles;
            public Vector2[] Uvs;
            public Matrix4x4 LocalToWorld;
            public float Area;
        }

        // ---- the CPU scatter (no GPU needed: the tests drive it directly) ----

        /// <summary>
        /// The world area, in square metres, of the triangles that face up (world normal.y &gt; <see cref="UpFacing"/>).
        /// </summary>
        internal static float UpArea(Vector3[] vertices, int[] triangles, Vector3[] normals, Matrix4x4 localToWorld)
        {
            float area = 0;
            bool hasNormals = normals != null && normals.Length == vertices.Length;
            var normalMatrix = localToWorld.inverse.transpose;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (UpTriangle(vertices, triangles, t, hasNormals ? normals : null, localToWorld, normalMatrix,
                        out _, out _, out _, out float a))
                    area += a;
            }
            return area;
        }

        /// <summary>
        /// Appends clumps over the up-facing triangles: <paramref name="density"/> per square metre, each at a random
        /// point of its triangle, with the ground UV and vertex colour interpolated there. Each triangle's random
        /// sequence comes from a hash of its world position, so the same ground always gives the same clumps.
        /// </summary>
        /// <param name="normals">The vertex normals (or null): only their side is used, to orient the triangle.</param>
        /// <param name="colours">The vertex colours (or null/empty: white).</param>
        internal static void Scatter(Vector3[] vertices, Vector2[] uvs, Color[] colours, Vector3[] normals, int[] triangles,
            Matrix4x4 localToWorld, float density, uint material, List<Blade> output)
            => Scatter(vertices, uvs, colours, normals, triangles, localToWorld, density, material, output, null);

        internal static void Scatter(Vector3[] vertices, Vector2[] uvs, Color[] colours, Vector3[] normals, int[] triangles,
            Matrix4x4 localToWorld, float density, uint material, List<Blade> output, Func<Vector3, float>? edgeBoost)
        {
            if (density <= 0 || vertices == null || triangles == null) return;
            bool hasUv = uvs != null && uvs.Length == vertices.Length;
            bool hasColour = colours != null && colours.Length == vertices.Length;
            bool hasNormals = normals != null && normals.Length == vertices.Length;
            var normalMatrix = localToWorld.inverse.transpose;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!UpTriangle(vertices, triangles, t, hasNormals ? normals : null, localToWorld, normalMatrix,
                        out var a, out var b, out var c, out float area))
                    continue;
                var centre = (a + b + c) * (1f / 3);
                uint state = Hash(Hash(Hash((uint)Mathf.FloorToInt(centre.x * 8)) + (uint)Mathf.FloorToInt(centre.y * 8))
                    + (uint)Mathf.FloorToInt(centre.z * 8) + (uint)t);
                if (state == 0) state = 0x9E3779B9u;
                float triEdge = edgeBoost != null ? edgeBoost(centre) : 0f;
                float expected = area * density * (1f + triEdge * .55f);
                int count = (int)expected;
                if (Next(ref state) < expected - count) count++;
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                for (int n = 0; n < count; n++)
                {
                    // a uniform point of the triangle
                    float r1 = Mathf.Sqrt(Next(ref state)), r2 = Next(ref state);
                    float wa = 1 - r1, wb = r1 * (1 - r2), wc = r1 * r2;
                    var pos = a * wa + b * wb + c * wc;
                    var blade = new Blade
                    {
                        Position = pos,
                        Seed = Next(ref state),
                        Uv = hasUv ? uvs[i0] * wa + uvs[i1] * wb + uvs[i2] * wc : Vector2.zero,
                        Material = material,
                        Edge = edgeBoost != null ? edgeBoost(pos) : 0f,
                        Colour = hasColour ? (Vector4)(colours[i0] * wa + colours[i1] * wb + colours[i2] * wc) : Vector4.one,
                    };
                    output.Add(blade);
                }
            }
        }

        /// <summary>The triangle's world corners and area (m²) when it faces up.</summary>
        private static bool UpTriangle(Vector3[] vertices, int[] triangles, int t, Vector3[] normals, Matrix4x4 localToWorld,
            Matrix4x4 normalMatrix, out Vector3 a, out Vector3 b, out Vector3 c, out float area)
        {
            int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
            a = localToWorld.MultiplyPoint3x4(vertices[i0]);
            b = localToWorld.MultiplyPoint3x4(vertices[i1]);
            c = localToWorld.MultiplyPoint3x4(vertices[i2]);
            // Unity's front faces wind clockwise: cross(b - a, c - a) points out of the front
            var cross = Vector3.Cross(b - a, c - a);
            float length = cross.magnitude;
            area = length * .5f / (UnitsPerMetre * UnitsPerMetre);
            if (length < 1e-8f) return false;
            var normal = cross / length;
            if (normals != null)
            {
                // the vertex normals say which side is up, whatever the winding or a mirroring matrix
                var vn = normalMatrix.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                if (Vector3.Dot(vn, normal) < 0) normal = -normal;
            }
            else if (localToWorld.determinant < 0) normal = -normal;
            return normal.y > UpFacing;
        }

        private static uint Hash(uint x)
        {
            unchecked
            {
                x ^= x >> 16; x *= 0x7feb352du;
                x ^= x >> 15; x *= 0x846ca68bu;
                x ^= x >> 16;
                return x;
            }
        }

        private static float Next(ref uint state)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (state >> 8) * (1f / 16777216f);
        }

        /// <summary>
        /// The shader's colour mask, on the CPU (for tests and tools): 1 on green and yellow-green vegetation (hue about
        /// 56-118°, soft fade across 46-56° and 118-128°, saturation above about .18), 0 on dry dirt, paths, sand, earth,
        /// stone, aqua/cyan marble and near-black. Keep in step with <c>GrassMask</c> in FoliageGrass.shader.
        /// </summary>
        internal static float GreenMask(Color c)
        {
            float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b)), d = mx - mn;
            float sat = d / Mathf.Max(mx, 1e-4f);
            float hue;
            if (d < 1e-5f) hue = 0;
            else if (mx == c.r) hue = 60 * Mathf.Repeat((c.g - c.b) / d + 6, 6);
            else if (mx == c.g) hue = 60 * ((c.b - c.r) / d + 2);
            else hue = 60 * ((c.r - c.g) / d + 4);
            return Smooth(.16f, .22f, sat) * Smooth(46, 56, hue) * (1 - Smooth(118, 128, hue)) * Smooth(.04f, .09f, mx);
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// The clump, in the shader's terms: three blades (position.z: blade 0, 1, 2), each a tapered strip of three
        /// quads and a tip (position.x: -1 .. 1 across, position.y: 0 root .. 1 tip). The shader sizes, turns and
        /// bends each blade from the clump's seed.
        /// </summary>
        internal static Mesh BladeMesh()
        {
            float[] levels = { 0, .3f, .6f, .85f };
            const int blades = 3;
            int perBlade = levels.Length * 2 + 1;
            var vertices = new Vector3[blades * perBlade];
            var indices = new List<int>();
            for (int k = 0; k < blades; k++)
            {
                int o = k * perBlade;
                for (int l = 0; l < levels.Length; l++)
                {
                    vertices[o + l * 2] = new Vector3(-1, levels[l], k);
                    vertices[o + l * 2 + 1] = new Vector3(1, levels[l], k);
                }
                vertices[o + perBlade - 1] = new Vector3(0, 1, k);
                for (int l = 0; l + 1 < levels.Length; l++)
                {
                    int a = o + l * 2, b = a + 1, c = a + 2, d = a + 3;
                    indices.Add(a); indices.Add(c); indices.Add(b);
                    indices.Add(b); indices.Add(c); indices.Add(d);
                }
                int top = o + (levels.Length - 1) * 2;
                indices.Add(top); indices.Add(o + perBlade - 1); indices.Add(top + 1);
            }
            var mesh = new Mesh { name = "FoliageGrass clump", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
