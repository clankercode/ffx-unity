#nullable enable
// FFXU (lane R9, flora): shared helpers for rule-generated procedural flora — deterministic hashing, a lightweight 2D
// wall/rock proximity grid, and one pooled RenderGraph pass that draws every GPU-instanced flora layer together.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>Deterministic spatial hash &amp; xorshift PRNG shared by every flora generator.</summary>
    internal static class FloraRng
    {
        internal static uint Hash(uint x)
        {
            unchecked
            {
                x ^= x >> 16; x *= 0x7feb352du;
                x ^= x >> 15; x *= 0x846ca68bu;
                x ^= x >> 16;
                return x;
            }
        }

        internal static uint SeedAt(Vector3 p, int salt)
        {
            uint s = Hash(Hash(Hash((uint)Mathf.FloorToInt(p.x * 8)) + (uint)Mathf.FloorToInt(p.y * 8))
                + (uint)Mathf.FloorToInt(p.z * 8) + (uint)salt * 0x9E3779B9u);
            return s == 0 ? 0x9E3779B9u : s;
        }

        internal static float Next(ref uint state)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (state >> 8) * (1f / 16777216f);
        }

        // Precomputed golden-angle lattice rotations so multi-octave PatchNoise never aligns with world X/Z axes (lane B394).
        private static readonly (float Cos, float Sin)[] PatchRotations = BuildPatchRotations();

        private static (float Cos, float Sin)[] BuildPatchRotations()
        {
            var table = new (float, float)[16];
            for (int k = 0; k < table.Length; k++)
            {
                float a = k * 2.39996323f + .41f;
                table[k] = (Mathf.Cos(a), Mathf.Sin(a));
            }
            return table;
        }

        /// <summary>Smooth 2D value noise (0..1) on a per-salt rotated lattice for isotropic patch clustering.</summary>
        internal static float PatchNoise(float x, float z, float scale, int salt)
        {
            var (ca, sa) = PatchRotations[Hash((uint)salt * 0x9E3779B9u) & 15u];
            float rx = x * ca - z * sa;
            float rz = x * sa + z * ca;
            float sx = rx * scale, sz = rz * scale;
            int ix = Mathf.FloorToInt(sx), iz = Mathf.FloorToInt(sz);
            float fx = sx - ix, fz = sz - iz;
            float u = fx * fx * (3f - 2f * fx), v = fz * fz * (3f - 2f * fz);
            float a = Cell(ix, iz, salt), b = Cell(ix + 1, iz, salt);
            float c = Cell(ix, iz + 1, salt), d = Cell(ix + 1, iz + 1, salt);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        /// <summary>
        /// CPU mirror of <c>FoliageHash2</c> in <c>Foliage.hlsl</c>: domain-separated [0, 1) hash per attribute channel
        /// (yaw, height, tint, sway phase) from one per-instance seed.
        /// </summary>
        internal static float HashChannel(float seed, float channel)
        {
            float px = Frac((seed * 127.1f + channel * 311.7f) * .1031f);
            float py = Frac((seed * 269.5f + channel * 183.3f) * .1030f);
            float pz = Frac((seed * 419.2f + channel * 371.9f) * .0973f);
            float d = px * (py + 33.33f) + py * (pz + 33.33f) + pz * (px + 33.33f);
            px += d; py += d; pz += d;
            return Frac((px + py) * pz);
        }

        private static float Frac(float v) => v - Mathf.Floor(v);

        /// <summary>
        /// CPU mirror of <c>FoliageCurrentOffset</c> in <c>Foliage.hlsl</c> for behavioral motion tests (lane B394).
        /// </summary>
        internal static Vector3 CurrentOffset(Vector3 world, float weight, float seed, float amplitude, float clock, float waterCurrent)
        {
            const float foliageW = 6.28318530718f / 1024f;
            float hX = HashChannel(seed, 31f);
            float hZ = HashChannel(seed, 37f);
            float hR = HashChannel(seed, 43f);
            float warpX = Mathf.Sin(world.z * .013f + Mathf.Cos(world.x * .007f) * 1.1f) * 1.15f;
            float warpZ = Mathf.Cos(world.x * .011f + Mathf.Sin(world.z * .008f) * 1.1f) * 1.15f;
            float fieldX = world.x * .007f + warpX;
            float fieldZ = world.z * .006f + warpZ;
            float fx = Mathf.Sin(clock * (150f * foliageW) + fieldX + (hX - .5f) * 1.25f);
            float fz = Mathf.Sin(clock * (113f * foliageW) + fieldZ + (hZ - .5f) * 1.25f);
            float phInd = hR * 6.2831853f;
            float ix = Mathf.Sin(clock * (197f * foliageW) + phInd);
            float iz = Mathf.Sin(clock * (163f * foliageW) + phInd * 1.7f + 1.1f);
            float sx = fx * .76f + ix * .28f;
            float sz = fz * .76f + iz * .28f;
            float ripple = Mathf.Sin(clock * (530f * foliageW) + phInd * 2.3f) * .18f;
            return new Vector3(sx + ripple, ripple * .5f, sz) * (weight * amplitude * 1.8f * waterCurrent);
        }

        /// <summary>
        /// CPU mirror of <c>FoliageWindOffsetEx</c> (grass stiffness 0) in <c>Foliage.hlsl</c> for behavioral motion tests.
        /// </summary>
        internal static Vector3 WindOffset(Vector3 world, float weight, float seed, float amplitude, Vector2 dir, float strength, float clock)
        {
            const float foliageW = 6.28318530718f / 1024f;
            var side = new Vector2(-dir.y, dir.x);
            float along = world.x * dir.x + world.z * dir.y;
            float across = world.x * side.x + world.z * side.y;
            float warp = Mathf.Sin(across * .018f + clock * (64f * foliageW)) * 1.4f;
            float g1 = Mathf.Sin(along * .028f + warp - clock * (320f * foliageW)) * .5f + .5f;
            float g2 = Mathf.Sin(along * .068f - warp * .5f - clock * (512f * foliageW) + 1.3f) * .5f + .5f;
            float gust = g1 * g1 * .72f + g2 * g2 * .28f;
            float phFlut1 = HashChannel(seed, 11f) * 6.2831853f;
            float phFlut2 = HashChannel(seed, 17f) * 6.2831853f;
            float fastFlutter = Mathf.Sin(clock * (1120f * foliageW) + phFlut1) * .62f
                              + Mathf.Sin(clock * (1840f * foliageW) + phFlut2) * .30f;
            float grassBend = (.18f + gust * 1.15f) * strength;
            float grassFlut = fastFlutter * (.30f + gust * .95f) * strength;
            Vector2 xz = dir * (grassBend + grassFlut * .38f) + side * (grassFlut * .32f);
            float y = -grassBend * grassBend * .28f;
            return new Vector3(xz.x, y, xz.y) * (weight * amplitude);
        }

        private static float Cell(int x, int z, int salt)
        {
            uint h = Hash((uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (uint)(salt * 83492791));
            return (h >> 8) * (1f / 16777216f);
        }
    }

    /// <summary>
    /// Coarse 2D grid of steep/upright opaque triangles (cliffs, rocks, walls) in world XZ, plus walkable-edge lookup.
    /// Built once per room in a few milliseconds so grass, ferns and bushes grow denser and taller against walls and
    /// path edges.
    /// </summary>
    internal sealed class FloraEdgeMap
    {
        private const float CellSize = 14f;
        private readonly HashSet<(int, int)> _wallCells = new HashSet<(int, int)>();
        private readonly RoomMap.WalkGeometry? _floor;

        public FloraEdgeMap(RoomMap.WalkGeometry? floor) => _floor = floor;

        public void AddWallPoint(Vector3 world)
        {
            _wallCells.Add((Mathf.FloorToInt(world.x / CellSize), Mathf.FloorToInt(world.z / CellSize)));
        }

        public void AddWalls(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, Matrix4x4 localToWorld)
        {
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                var a = localToWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                var b = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                var c = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);
                var cross = Vector3.Cross(b - a, c - a);
                float mag = cross.magnitude;
                if (mag < 1e-4f) continue;
                // steep rock or wall face (normal.y < 0.45)
                if (Mathf.Abs(cross.y) / mag < .45f)
                {
                    AddWallPoint(a);
                    AddWallPoint(b);
                    AddWallPoint(c);
                    AddWallPoint((a + b + c) * (1f / 3f));
                }
            }
        }

        /// <summary>
        /// How strongly a ground point sits at a path border or against a rock/wall (0 open lawn .. 1 lush border).
        /// </summary>
        public float EdgeBoost(Vector3 world)
        {
            float boost = 0f;
            int cx = Mathf.FloorToInt(world.x / CellSize), cz = Mathf.FloorToInt(world.z / CellSize);
            if (_wallCells.Contains((cx, cz))) boost = 1f;
            else
            {
                for (int dx = -1; dx <= 1 && boost < .7f; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (_wallCells.Contains((cx + dx, cz + dz))) { boost = .7f; break; }
            }
            if (_floor != null)
            {
                var f = _floor.SampleField(world.x, world.z);
                float away = f.x;
                // right alongside the walkable path border (2..28 world units = 0.2..2.8 m outside the path edge)
                if (away > 1.5f && away < 30f)
                {
                    float pathEdge = 1f - Mathf.Abs(away - 10f) / 20f;
                    boost = Mathf.Max(boost, Mathf.Clamp01(pathEdge));
                }
                else if (away <= 1.5f)
                {
                    // on the walk mesh very close to its border: check 14 units in 4 directions
                    if (_floor.SampleField(world.x + 14f, world.z).x > 4f
                        || _floor.SampleField(world.x - 14f, world.z).x > 4f
                        || _floor.SampleField(world.x, world.z + 14f).x > 4f
                        || _floor.SampleField(world.x, world.z - 14f).x > 4f)
                        boost = Mathf.Max(boost, .75f);
                }
            }
            return Mathf.Clamp01(boost);
        }
    }

    /// <summary>One procedural draw command queued into <see cref="FloraDrawPass"/>.</summary>
    internal struct FloraDrawCall
    {
        public Mesh Mesh;
        public Material Material;
        /// <summary>The plants: a range of the layer's instance buffer, its cells, and where its shader fades them out.</summary>
        public PlantCells? Cells;
        public int Start, Count;
        public float MaxDistance;
        public MaterialPropertyBlock Block;
        public bool NonInstanced;
        /// <summary>What the camera sees of them (<see cref="PlantView.Runs"/>).</summary>
        public int FirstRun, Runs;
    }

    /// <summary>
    /// Single RenderGraph pass (AfterRenderingOpaques) that executes every generated flora instanced draw in one pass
    /// on the classic camera, avoiding per-layer RenderGraph overhead.
    /// </summary>
    internal sealed class FloraDrawPass : IDisposable
    {
        private readonly List<FloraDrawCall> _calls = new List<FloraDrawCall>();
        private Camera? _camera;
        private Camera? _cameraDataOf;
        private UniversalAdditionalCameraData? _cameraData;
        private bool _hooked;
        private int _drawFrame = -1;
        private Pass? _pass;
        private Prepass? _prepass;
        private readonly PlantView _view = new PlantView();
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;

        public int PassFrames { get; private set; }
        public int QueuedDraws => _calls.Count;

        public FloraDrawPass() => _enqueue = Enqueue;

        public void BeginFrame(Camera camera)
        {
            _camera = camera;
            _calls.Clear();
        }

        /// <summary>Queues a range of a layer's instance buffer; the camera draws what it sees of it (lane grass-cull).</summary>
        public void Add(Mesh mesh, Material material, PlantCells? cells, int start, int count, float maxDistance, MaterialPropertyBlock block)
        {
            if (mesh == null || material == null || count <= 0) return;
            _calls.Add(new FloraDrawCall
            {
                Mesh = mesh, Material = material, Cells = cells, Start = start, Count = count, MaxDistance = maxDistance, Block = block,
            });
        }

        public void AddMesh(Mesh mesh, Material material, MaterialPropertyBlock block)
        {
            if (mesh == null || material == null) return;
            _calls.Add(new FloraDrawCall { Mesh = mesh, Material = material, Count = 1, Block = block, NonInstanced = true });
        }

        public void Submit()
        {
            if (_camera == null || _calls.Count == 0) return;
            if (!_hooked) { _hooked = true; RenderPipelineManager.beginCameraRendering += _enqueue; }
            _drawFrame = Time.frameCount;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera != _camera || _drawFrame != Time.frameCount || _calls.Count == 0) return;
            if (camera != _cameraDataOf) { _cameraDataOf = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            _view.Set(camera);
            for (int i = 0; i < _calls.Count; i++)
            {
                var c = _calls[i];
                if (c.NonInstanced) continue;
                c.FirstRun = _view.Runs.Count;
                c.Runs = _view.Find(c.Cells, c.Start, c.Count, c.MaxDistance);
                _calls[i] = c;
            }
            _pass ??= new Pass(this);
            _cameraData?.scriptableRenderer?.EnqueuePass(_pass);
            // lane B143: SSAO reads the prepass's normals, so the flora draws into it too (and into its depth)
            if (Looks.AmbientOcclusion.DepthNormalsPrepassPass.Wanted)
            {
                _prepass ??= new Prepass(this);
                _cameraData?.scriptableRenderer?.EnqueuePass(_prepass);
            }
        }

        /// <summary>Frames the depth-normals prepass drew the flora (lane B143; the checks).</summary>
        public int PrepassFrames { get; private set; }

        private void RecordDepthNormals(RasterCommandBuffer cmd)
        {
            PrepassFrames++;
            for (int i = 0; i < _calls.Count; i++)
            {
                var c = _calls[i];
                if (c.Mesh == null || c.Material == null || c.Count <= 0) continue;
                int pass = c.Material.FindPass("DepthNormals");
                if (pass < 0) continue;
                if (c.NonInstanced)
                    cmd.DrawMesh(c.Mesh, Matrix4x4.identity, c.Material, 0, pass, c.Block);
                else
                    _view.Draw(cmd, c.Mesh, c.Material, pass, c.Block, c.FirstRun, c.Runs);
            }
        }

        private sealed class Prepass : Looks.AmbientOcclusion.DepthNormalsPrepassPass
        {
            private readonly FloraDrawPass _owner;
            internal Prepass(FloraDrawPass owner) { _owner = owner; }
            protected override string PassName => "FFXU flora depth normals";
            protected override void Draw(RasterCommandBuffer cmd) => _owner.RecordDepthNormals(cmd);
        }

        private void Record(RasterCommandBuffer cmd)
        {
            PassFrames++;
            for (int i = 0; i < _calls.Count; i++)
            {
                var c = _calls[i];
                if (c.Mesh == null || c.Material == null || c.Count <= 0) continue;
                if (c.NonInstanced)
                    cmd.DrawMesh(c.Mesh, Matrix4x4.identity, c.Material, 0, 0, c.Block);
                else
                    _view.Draw(cmd, c.Mesh, c.Material, 0, c.Block, c.FirstRun, c.Runs);
            }
        }

        private sealed class Pass : ScriptableRenderPass
        {
            private readonly FloraDrawPass _owner;
            internal Pass(FloraDrawPass owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FloraDrawPass Owner = null!; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                using var builder = graph.AddRasterRenderPass<Data>("FFXU flora instanced", out var pass);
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
            _calls.Clear();
        }
    }
}
