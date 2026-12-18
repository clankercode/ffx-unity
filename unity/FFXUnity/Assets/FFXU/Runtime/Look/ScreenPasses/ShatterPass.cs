#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The battle-entry transition's full-screen pass on the world camera. On every field frame it copies FFXU's
    /// picture (<see cref="ShatterCopy"/>: the game grabs its own on the update it first draws the pieces, when FFXU
    /// already draws the battle); while the game draws the pieces it draws them over the picture with the last copy
    /// as their glass, where the game put them this update (so they move at the game's pace, and hold while it is
    /// held). A copy older than the transition's start (<see cref="ScreenPassesRuntime.GlassFresh"/>) is not used.
    /// The game's UVs run a little wider than its pieces' places (<see cref="BattleShatter.UvSlope"/>); both looks
    /// scale them about the middle so the resting glass is the field where it was: the first frame does not jump, and
    /// the edge pieces do not sample past the copy (the clamp smeared its border column into a strip).
    /// <list type="bullet">
    /// <item>Classic: as the game draws them. The background is darkened by the opacity (the game's frame quad with
    /// <c>OutputScale</c> (0, 0, 0, opacity)); each piece's first half shows the frame at its UVs times its vertex
    /// colour and the colour the game drew it with (<see cref="BattleShatter.Shade"/>: alpha 1.25 - (1 - opacity)^2
    /// from <c>BrokenScreenEffect_setColour</c>, times the vertex alpha, 0 once the piece is done), its second half
    /// adds the glints the same way.</item>
    /// <item>Remastered: the same pieces, with the glints softer and the background eased rather than cut.</item>
    /// </list>
    /// </summary>
    internal sealed class ShatterPass : ScriptableRenderPass, IDisposable
    {
        private static readonly int FrameId = Shader.PropertyToID("_ShatterFrame"), OpacityId = Shader.PropertyToID("_ShatterOpacity"),
            UvScaleId = Shader.PropertyToID("_ShatterUvScale"), RemasterId = Shader.PropertyToID("_ShatterRemaster");
        private readonly Material _material;
        private readonly Mesh _mesh;
        private RTHandle? _frame;
        private uint _meshUpdate = uint.MaxValue;
        private readonly List<Vector3> _pos = new List<Vector3>(4096);
        private readonly List<Vector2> _uv = new List<Vector2>(4096);
        private readonly List<Color> _col = new List<Color>(4096);
        private readonly List<int> _first = new List<int>(8192), _second = new List<int>(8192);

        private ShatterPass(Material material)
        {
            _material = material;
            _mesh = new Mesh { name = "FFX battle shatter" };
            _mesh.MarkDynamic();
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 4);
            requiresIntermediateTexture = true;
        }

        internal static ShatterPass? Create()
        {
            var shader = Resources.Load<Shader>("FFXUBattleShatter");
            if (shader == null) { Debug.LogWarning("ffxu shatter: the FFXUBattleShatter shader is missing"); return null; }
            return new ShatterPass(CoreUtils.CreateEngineMaterial(shader));
        }

        public void Dispose()
        {
            CoreUtils.Destroy(_material);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
            _frame?.Release();
        }

        /// <summary>
        /// The field's last copy (<see cref="ShatterCopy"/>), for the story battles' entry (<see cref="EntryPass"/>):
        /// its swirl starts on the field the player saw, as the game's starts on the frame it grabbed.
        /// </summary>
        internal RTHandle? Glass => _frame;

        /// <summary>The pieces as one mesh, in clip space: submesh 0 the first halves, 1 the second.</summary>
        private void Build(BattleShatter s)
        {
            if (_meshUpdate == s.Update) return;
            _meshUpdate = s.Update;
            _pos.Clear(); _uv.Clear(); _col.Clear(); _first.Clear(); _second.Clear();
            foreach (var (a, b) in s.Pieces)
            {
                Add(a, _first);
                Add(b, _second);
            }
            _mesh.Clear();
            _mesh.indexFormat = _pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _mesh.SetVertices(_pos);
            _mesh.SetUVs(0, _uv);
            _mesh.SetColors(_col);
            _mesh.subMeshCount = 2;
            _mesh.SetTriangles(_first, 0, false);
            _mesh.SetTriangles(_second, 1, false);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        }

        private void Add(BattleShatter.Half h, List<int> into)
        {
            var indices = BattleShatter.IndicesFor(h.Count);
            if (indices == null) return;
            int at = _pos.Count;
            for (int j = 0; j < h.Count; j++)
            {
                _pos.Add(h.Position[j]);
                _uv.Add(h.Uv[j]);
                _col.Add(BattleShatter.Shade(h, j));
            }
            foreach (int k in indices) into.Add(at + k);
        }

        private sealed class CopyData { public TextureHandle Source; }
        private sealed class DrawData
        {
            public Material Material = null!; public Mesh Mesh = null!; public TextureHandle Frame;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var runtime = ScreenPassesRuntime.Instance;
            if (runtime == null || runtime.Suppressed) return;
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.camera != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var s = runtime.Shatter;
            var source = resources.activeColorTexture;
            var desc = graph.GetTextureDesc(source);
            runtime.FrameFormat = desc.colorFormat;
            // the glass: FFXU's picture as the game grabs its frame. The game grabs it on the update it first draws the
            // pieces, when FFXU already draws the battle, and nothing tells the update before; so every field frame is
            // copied, at the game's own glass size (ShatterCopy), and the copy is kept while the pieces draw (never
            // reallocated then: the battle's picture may differ in size, and the pieces sample by UV)
            if (runtime.CopyThisFrame && !s.Drawn)
            {
                var size = runtime.Copy.Size(desc.width, desc.height);
                if (_frame == null || _frame.rt == null || _frame.rt.width != size.x || _frame.rt.height != size.y || _frame.rt.graphicsFormat != desc.colorFormat)
                {
                    _frame?.Release();
                    _frame = RTHandles.Alloc(size.x, size.y, colorFormat: desc.colorFormat, filterMode: FilterMode.Bilinear, name: "FFX shatter frame");
                }
                runtime.CopiedUpdate = s.Update != 0 ? s.Update : runtime.CopiedUpdate;
                runtime.CopiesMade++;
                using var copy = graph.AddRasterRenderPass<CopyData>("FFX shatter capture", out var c);
                c.Source = source;
                copy.UseTexture(source);
                copy.SetRenderAttachment(graph.ImportTexture(_frame), 0, AccessFlags.WriteAll);
                copy.SetRenderFunc(static (CopyData d, RasterGraphContext ctx) => Blitter.BlitTexture(ctx.cmd, d.Source, new Vector4(1, 1, 0, 0), 0, true));
            }
            if (!s.Drawn || _frame == null || !runtime.GlassFresh) return;
            var frame = graph.ImportTexture(_frame);
            Build(s);
            bool remaster = !runtime.Classic;
            _material.SetFloat(OpacityId, Mathf.Clamp01(s.Opacity));
            var k = runtime.GlassUvSlope;
            _material.SetVector(UvScaleId, new Vector4(0.5f / k.x, 0.5f / k.y, 0, 0));
            _material.SetFloat(RemasterId, remaster ? 1f : 0f);
            using (var builder = graph.AddRasterRenderPass<DrawData>("FFX battle shatter", out var data))
            {
                data.Material = _material; data.Mesh = _mesh; data.Frame = frame;
                builder.UseTexture(frame);
                builder.SetRenderAttachment(source, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (DrawData d, RasterGraphContext ctx) =>
                {
                    d.Material.SetTexture(FrameId, d.Frame);
                    // the background (the game's frame quad, darkened by the opacity), then the halves
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3);
                    ctx.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 0, 1);
                    ctx.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 1, 2);
                });
            }
            runtime.ShatterFramesDrawn++;
        }
    }
}
