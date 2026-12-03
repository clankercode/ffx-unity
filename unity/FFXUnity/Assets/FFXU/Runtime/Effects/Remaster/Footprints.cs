// FFXU (lane R1, fx-remaster): footprints left in sand.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// A fixed pool of footprints drawn by FFXU's own render pass with <c>FFXU/Remaster/Footprint</c>: one small box
    /// per print, after the world's geometry and before the effects, into the target the world was drawn to (the
    /// classic path's gamma target, so the prints blend as everything else there does). A print is set up once, when
    /// it is made: its fading is computed in the shader from the effect clock (<see cref="Advance"/> sets it), so a
    /// live print costs one draw and nothing else, and a paused game freezes it. When every slot is in use the print
    /// that ends first is taken over.
    /// <para>The pass is enqueued from here (<c>RenderPipelineManager.beginCameraRendering</c>) for the world's
    /// camera and only while a print is alive: with none, and under the Classic look (this object is then never
    /// made), the renderer does nothing for footprints. (URP's own Decal renderer feature was tried first: its pass
    /// runs on URP's schedule and depth texture, which the classic world's passes do not follow.)</para>
    /// </summary>
    public sealed class Footprints : IDisposable
    {
        public const int Capacity = 40;
        private static readonly int FxTime = Shader.PropertyToID("_FfxuFxTime"), FootLight = Shader.PropertyToID("_FfxuFootLight"),
            FxGamma = Shader.PropertyToID("_FfxuFxGamma"), FootDebug = Shader.PropertyToID("_FfxuFootDebug"),
            WorldToPrint = Shader.PropertyToID("_FfxuWorldToPrint"), Print = Shader.PropertyToID("_FfxuPrint"),
            PrintDepth = Shader.PropertyToID("_FfxuPrintDepth"), SceneDepth = Shader.PropertyToID("_FfxuSceneDepth");
        private readonly Matrix4x4[] _toWorld = new Matrix4x4[Capacity], _toPrint = new Matrix4x4[Capacity];
        private readonly Vector4[] _values = new Vector4[Capacity];
        private readonly float[] _depths = new float[Capacity];
        private readonly double[] _ends = new double[Capacity];
        private readonly bool[] _alive = new bool[Capacity];
        private readonly Material _material;
        private readonly Mesh _box;
        private readonly MaterialPropertyBlock _block = new();
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        // The effect clock is kept small for the shader's float: prints store their birth against this origin.
        private double _origin, _now;
        private int _next;
        /// <summary>Prints showing.</summary>
        public int Alive { get; private set; }
        /// <summary>Prints made since the start.</summary>
        public int Made { get; private set; }
        /// <summary>For the checks: frames the pass was part of, and boxes it drew.</summary>
        public long FramesDrawn { get; private set; }
        public long BoxesDrawn { get; private set; }

        private Footprints(Shader shader)
        {
            _material = new Material(shader) { name = "FFXU footprint", hideFlags = HideFlags.HideAndDontSave };
            _box = Box();
            _pass = new Pass(this);
            _enqueue = Enqueue;
            RenderPipelineManager.beginCameraRendering += _enqueue;
            Shader.SetGlobalFloat(FootDebug, GameSettings.Int("fx-footprint-debug", 0));
            // the sun's side for the prints' relief: the classic shaders' default sun (ClassicMaterials), in Unity
            // space; one fixed direction reads the same on every map
            Shader.SetGlobalVector(FootLight, new Vector3(0.4f, 0.8f, 0.45f).normalized);
        }

        /// <summary>The pool, or null without the shader (a stripped build).</summary>
        public static Footprints Create()
        {
            var shader = Resources.Load<Shader>("FfxuFootprint");
            return shader != null && shader.isSupported ? new Footprints(shader) : null;
        }

        private static Mesh Box()
        {
            var mesh = new Mesh { name = "FFXU footprint box", hideFlags = HideFlags.HideAndDontSave };
            const float h = 0.5f;
            mesh.SetVertices(new[]
            {
                new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(-h, h, -h),
                new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h),
            });
            mesh.SetTriangles(new[]
            {
                0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4,
                3, 6, 2, 3, 7, 6, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5,
            }, 0);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>
        /// A print under <paramref name="top"/> (world: a point just above the ground; the print lands on whatever is
        /// within <paramref name="reach"/> below it), the toes towards <paramref name="heading"/>, made at effect
        /// time <paramref name="now"/> and lasting <paramref name="life"/> effect seconds.
        /// <paramref name="depth"/> 0..1 is how hard the foot came down.
        /// </summary>
        public void Add(double now, Vector3 top, Vector3 heading, bool left, float length, float width, float reach, float life, float seed, float depth)
        {
            heading.y = 0;
            if (heading.sqrMagnitude < 1e-8f || life <= 0 || width <= 0 || length <= 0 || reach <= 0) return;
            if (Alive == 0 && Math.Abs(now - _origin) > 600) _origin = now;
            _now = now;
            int slot = -1;
            for (int i = 0; i < Capacity; i++)
            {
                int at = (_next + i) % Capacity;
                if (!_alive[at]) { slot = at; break; }
            }
            if (slot < 0)
            {
                // all in use: the one that ends first goes
                slot = 0;
                for (int i = 1; i < Capacity; i++) if (_ends[i] < _ends[slot]) slot = i;
            }
            else Alive++;
            _next = (slot + 1) % Capacity;
            // the box: x across, y up, z along the foot; its top at the given point
            var matrix = Matrix4x4.TRS(top + Vector3.down * (reach * 0.5f), Quaternion.LookRotation(heading.normalized, Vector3.up),
                new Vector3(width, reach, length));
            _toWorld[slot] = matrix;
            _toPrint[slot] = matrix.inverse;
            _values[slot] = new Vector4(left ? -1 : 1, Mathf.Repeat(seed, 1), (float)(now - _origin), life);
            _depths[slot] = Mathf.Clamp01(depth);
            _ends[slot] = now + life;
            _alive[slot] = true;
            Made++;
        }

        /// <summary>The effect clock moved to <paramref name="now"/> seconds: ended prints go back to the pool.</summary>
        public void Advance(double now, bool gammaTarget)
        {
            _now = now;
            // far from the origin a float's steps would show in the fading: start a new origin when nothing is showing
            if (Alive == 0 && Math.Abs(now - _origin) > 600) _origin = now;
            Shader.SetGlobalFloat(FxTime, (float)(now - _origin));
            Shader.SetGlobalFloat(FxGamma, gammaTarget ? 1 : 0);
            if (Alive == 0) return;
            for (int i = 0; i < Capacity; i++)
            {
                if (!_alive[i] || now < _ends[i]) continue;
                _alive[i] = false;
                Alive--;
            }
        }

        public void Clear()
        {
            Array.Clear(_alive, 0, Capacity);
            Alive = 0;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (Alive == 0 || camera == null || camera != StateView3D.ClassicCamera) return;
            if (camera != _camera) { _camera = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            if (_cameraData != null) _cameraData.scriptableRenderer?.EnqueuePass(_pass);
        }

        private void Draw(RasterCommandBuffer cmd)
        {
            FramesDrawn++;
            for (int i = 0; i < Capacity; i++)
            {
                if (!_alive[i]) continue;
                _block.SetMatrix(WorldToPrint, _toPrint[i]);
                _block.SetVector(Print, _values[i]);
                _block.SetFloat(PrintDepth, _depths[i]);
                cmd.DrawMesh(_box, _toWorld[i], _material, 0, 0, _block);
                BoxesDrawn++;
            }
        }

        /// <summary>For the checks: what was drawn.</summary>
        public string Describe()
        {
            int first = Array.IndexOf(_alive, true);
            return $"pass in {FramesDrawn} frame(s), {BoxesDrawn} box(es) drawn"
                + (first < 0 ? "" : $", first at {(Vector3)_toWorld[first].GetColumn(3)}");
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            Clear();
            if (_material != null) UnityEngine.Object.Destroy(_material);
            if (_box != null) UnityEngine.Object.Destroy(_box);
        }

        /// <summary>
        /// After the world's opaque and transparent geometry, before the effects (the classic Main effects pass is at
        /// AfterRenderingTransparents) and the classic decode: colour only, into the active colour target, reading
        /// the active depth as a texture to find the ground.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            private readonly Footprints _prints;
            internal Pass(Footprints prints)
            {
                _prints = prints;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents - 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public Footprints Prints; public TextureHandle Depth; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                var depth = resources.activeDepthTexture;
                if (!depth.IsValid()) return;
                using var builder = graph.AddRasterRenderPass<Data>("FFXU footprints", out var pass);
                pass.Prints = _prints; pass.Depth = depth;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.UseTexture(depth);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(SceneDepth, p.Depth);
                    p.Prints.Draw(ctx.cmd);
                });
            }
        }
    }
}
