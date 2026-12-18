// FFXU (lane B514, walk-model-yuna): the invisible floor of a painted 2D room hides what goes below it. The walk-mesh
// floor of a rebuilt room draws no picture and writes no scene depth (B149/B352: water and floor effects keep Classic's
// depth), so a character's parts below it (the wedding dress's train in hiku02, owner report 1617) showed through the
// painted floor. Before the opaques, this pass draws the shown floor's eye depth into a private full-size texture (the
// nearest floor surface per pixel, a min blend; far where there is no floor); character and cloth fragments behind that
// surface are not drawn, as a real floor would hide them. Nothing else reads the texture, the scene's depth is not
// touched, and nothing runs while no rebuilt 2D room is drawing (the texture's switch is off and the pass unhooked).
#nullable enable
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Rooms3D
{
    internal static class RoomUnderFloor
    {
        internal static readonly int DepthId = Shader.PropertyToID("_FfxuUnderFloor"),
            OnId = Shader.PropertyToID("_FfxuUnderFloorOn");
        private static readonly int ClearId = Shader.PropertyToID("_FaderDepthClear");
        /// <summary>Where the floor is not: farther than any eye depth.</summary>
        private const float Far = 1e30f;
        internal const string PassName = "UnderFloorDepth";

        private static object? _owner;
        private static Mesh? _mesh;
        private static Matrix4x4 _matrix;
        private static Material? _material, _clear;
        private static bool _hooked, _failed;
        private static readonly FloorPass _pass = new FloorPass();

        /// <summary>Whether a floor's depth is drawn this frame (a rebuilt 2D room is drawing, the look is Remastered).</summary>
        internal static bool Active => _owner != null && _mesh != null;
        internal static bool Hooked => _hooked;
        /// <summary>EditMode: the device cannot draw the depth (null device): set and cleared as in a player, nothing drawn.</summary>
        internal static bool Supported => SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Render)
            && SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Blend);

        /// <summary>The rebuilt room <paramref name="owner"/> shows <paramref name="mesh"/> (world matrix) as its floor.</summary>
        internal static void Set(object owner, Mesh mesh, Matrix4x4 localToWorld)
        {
            if (WalkFloor.Off || _failed) return;
            _owner = owner;
            _mesh = mesh;
            _matrix = localToWorld;
            if (!_hooked)
            {
                if (!EnsureMaterials()) { _failed = true; _owner = null; _mesh = null; return; }
                _hooked = true;
                RenderPipelineManager.beginCameraRendering += Enqueue;
            }
        }

        /// <summary>The floor of <paramref name="owner"/> is no longer shown: the characters draw whole again.</summary>
        internal static void Clear(object owner)
        {
            if (!ReferenceEquals(_owner, owner)) return;
            _owner = null;
            _mesh = null;
            Shader.SetGlobalFloat(OnId, 0f);
            if (_hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= Enqueue; }
        }

        internal static void ResetForTest()
        {
            if (_owner != null) Clear(_owner);
            Shader.SetGlobalFloat(OnId, 0f);
            _failed = false;
        }

        private static bool EnsureMaterials()
        {
            if (_material == null)
            {
                var shader = Shader.Find("FFXU/Rooms3D/Floor");
                if (shader == null) return false;
                _material = new Material(shader) { name = "FFXU under-floor depth", hideFlags = HideFlags.HideAndDontSave };
            }
            if (_clear == null)
            {
                var shader = Shader.Find("FFXU/ActorFadeDepthClear");
                if (shader == null) return false;
                _clear = new Material(shader) { name = "FFXU under-floor clear", hideFlags = HideFlags.HideAndDontSave };
                _clear.SetFloat(ClearId, Far);
            }
            return true;
        }

        private static void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (!Active || camera == null) return;
            var data = camera.GetUniversalAdditionalCameraData();
            var renderer = data != null ? data.scriptableRenderer : null;
            if (renderer != null) renderer.EnqueuePass(_pass);
        }

        /// <summary>Reads the active colour target's size (the render graph's descriptor in a player, a stand-in in tests).</summary>
        internal interface IColourSize { Vector2Int Read(); }

        /// <summary>
        /// Size of the private depth target. The pass is queued on every camera, and a camera drawing straight to the
        /// back buffer (no intermediate target: the airship map's stage camera, lane B463a) has a colour handle with no
        /// descriptor: reading it throws inside the render graph, and URP drops that camera's whole frame (985 exceptions
        /// in one live run, no stage drawn). Such a camera is sized from its own target, and its colour is never read.
        /// </summary>
        internal static Vector2Int TargetSize<T>(bool backBuffer, T colour, Vector2Int camera) where T : struct, IColourSize
        {
            Vector2Int s = backBuffer ? camera : colour.Read();
            return new Vector2Int(Mathf.Max(1, s.x), Mathf.Max(1, s.y));
        }

        private readonly struct GraphColourSize : IColourSize
        {
            private readonly RenderGraph _graph;
            private readonly TextureHandle _colour;
            public GraphColourSize(RenderGraph graph, TextureHandle colour) { _graph = graph; _colour = colour; }
            public Vector2Int Read()
            {
                var d = _graph.GetTextureDesc(_colour);
                return new Vector2Int(d.width, d.height);
            }
        }

        private sealed class Data
        {
            public Mesh? Mesh;
            public Matrix4x4 Matrix;
            public Material? Material, Clear;
            public int Pass;
            public bool Draw;
        }

        private sealed class FloorPass : ScriptableRenderPass
        {
            internal FloorPass() { renderPassEvent = RenderPassEvent.BeforeRenderingPrePasses; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var camData = frameData.Get<UniversalCameraData>();
                var cam = camData.camera;
                if (!resources.activeColorTexture.IsValid() || _material == null || _clear == null) return;
                var size = TargetSize(resources.isActiveTargetBackBuffer,
                    new GraphColourSize(graph, resources.activeColorTexture),
                    new Vector2Int(camData.cameraTargetDescriptor.width, camData.cameraTargetDescriptor.height));
                var desc = new TextureDesc(size.x, size.y)
                {
                    colorFormat = GraphicsFormat.R32_SFloat,
                    name = "FFXU under-floor depth",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = false,
                };
                var target = graph.CreateTexture(desc);
                using var builder = graph.AddRasterRenderPass<Data>("FFXU under-floor depth", out var d);
                d.Mesh = _mesh;
                d.Matrix = _matrix;
                d.Material = _material;
                d.Clear = _clear;
                d.Pass = _material.FindPass(PassName);
                // only the game's camera sees the painting the floor belongs to; any other camera draws characters whole
                d.Draw = cam == StateView3D.ClassicCamera && d.Pass >= 0 && d.Mesh != null && !Looks.LiveLook.Classic;
                builder.SetRenderAttachment(target, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetGlobalTextureAfterPass(target, DepthId);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Clear!, 0, MeshTopology.Triangles, 3, 1);
                    ctx.cmd.SetGlobalFloat(OnId, p.Draw ? 1f : 0f);
                    if (p.Draw) ctx.cmd.DrawMesh(p.Mesh!, p.Matrix, p.Material!, 0, p.Pass);
                });
            }
        }
    }
}
