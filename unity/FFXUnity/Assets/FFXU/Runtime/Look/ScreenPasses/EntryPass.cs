#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The story battles' entry effect (lane B512) on the world camera's picture, while the game draws it
    /// (<see cref="ScreenPassesRuntime.Entry"/>): the game's radial lines, where the game put them this update, over
    /// the HD game's blur. The blur is a zoom blur with a memory: each update two accumulators ("blur" and "trail")
    /// blend what they had, resampled with the game's zooms about the screen's middle, with what the game's update
    /// blends them with (its weights: the picture, and the blur), and the composite takes the trail back as the
    /// game's does (<see cref="BattleEntry.BlurAlpha"/>). The trail starts on the field's last copy (the shatter's
    /// glass), as the game's starts on the frame it grabs, and the battle's picture enters it as the game's live
    /// scene does: the field rushes outwards and the battle comes through it. A frame steps the accumulators by the
    /// game's updates in it (<see cref="BattleEntry.StepsPerFrame"/>), so the trail moves at the game's pace, also at
    /// x2 and x4, and holds while the game is paused.
    /// <list type="bullet">
    /// <item>Classic: the lines are the game's line primitive, one of its 512 pixels across its 16:9 picture, hard
    /// edged; the trail is a quarter of the picture.</item>
    /// <item>Remastered: the lines are thin and soft, stretched over the window so they reach its edges; the trail
    /// is half the picture.</item>
    /// </list>
    /// The passes take nothing and allocate nothing while the game draws no entry.
    /// </summary>
    internal sealed class EntryPass : ScriptableRenderPass, IDisposable
    {
        private static readonly int FromId = Shader.PropertyToID("_EntryFrom"), LiveId = Shader.PropertyToID("_EntryLive"),
            WeightId = Shader.PropertyToID("_EntryWeight"), AlphaId = Shader.PropertyToID("_EntryAlpha"), SoftId = Shader.PropertyToID("_EntrySoft"),
            ZoomId = Shader.PropertyToID("_EntryZoom"), SizeId = Shader.PropertyToID("_EntrySize");
        /// <summary>The trail's format: a float the feedback blends without bands (else the picture's own).</summary>
        private static readonly GraphicsFormat FloatFormat =
            SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, FormatUsage.Linear | FormatUsage.Render)
                ? GraphicsFormat.R16G16B16A16_SFloat
                : GraphicsFormat.None;

        private readonly Material _material;
        private readonly Mesh _mesh = new Mesh { name = "FFX battle entry lines" };
        private readonly int[] _indices = Indices();
        /// <summary>The blur's two buffers and the trail's: each step reads one and writes the other.</summary>
        private readonly RTHandle?[] _hist = new RTHandle?[2], _front = new RTHandle?[2];
        private RTHandle? _live;
        /// <summary>The probe's copies of the last frame's composite and of the camera's picture before the pass.</summary>
        private RTHandle? _shot, _picture;
        private int _h, _f;
        /// <summary>The accumulators are allocated for an entry going on, and hold its start.</summary>
        private bool _running, _seeded;
        private uint _meshUpdate = uint.MaxValue;
        private bool _meshStretch;
        private int _count;
        private readonly List<Vector3> _pos = new List<Vector3>(BattleEntry.Lines * 4);
        private readonly List<Vector2> _uv = new List<Vector2>(BattleEntry.Lines * 4);
        private readonly List<Color32> _col = new List<Color32>(BattleEntry.Lines * 4);

        /// <summary>
        /// The self-test's probe (<c>--entry-probe</c>): the pass draws as it always does and keeps <see cref="Last"/> a
        /// frame, its composite in <see cref="Shot"/> and the frame's textures for the self-test to read back as they are
        /// (an earlier probe drew its buffers as tiles over the picture, and what it read was its own drawing).
        /// </summary>
        internal static bool Probe;
        /// <summary>The last frame's state (with the probe on; empty else), for the self-test's trace.</summary>
        internal string Last { get; private set; } = "";
        /// <summary>The last frame's composite (with the probe on): the self-test reads its pictures back from it.</summary>
        internal RTHandle? Shot => _shot;
        /// <summary>
        /// The last frame's camera picture and the pass's composite (with the probe on), in the pass's own copies: a
        /// handle's texture is there only while the frame renders, so it cannot be kept for later.
        /// </summary>
        internal Texture? ProbeSource, ProbeTarget;
        /// <summary>The pass's buffers as they stand: the live copy, the blur's two and the trail's two.</summary>
        internal Texture? LiveTexture => _live?.rt;
        internal Texture? HistTexture(int k) => _hist[k]?.rt;
        internal Texture? FrontTexture(int k) => _front[k]?.rt;

        private EntryPass(Material material)
        {
            _material = material;
            _mesh.MarkDynamic();
            // the shader's passes compiled now: their first use in the game would be a hitch at the swirl's start
            for (int pass = 0; pass < 3; pass++) _material.SetPass(pass);
            // after the shatter (+4: its pieces fall over the picture the swirl starts from) and the dream filter
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 6);
            requiresIntermediateTexture = true;
        }

        internal static EntryPass? Create()
        {
            var shader = Resources.Load<Shader>("FFXUBattleEntry");
            if (shader == null) { Debug.LogWarning("ffxu entry: the FFXUBattleEntry shader is missing"); return null; }
            return new EntryPass(CoreUtils.CreateEngineMaterial(shader));
        }

        public void Dispose()
        {
            CoreUtils.Destroy(_material);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
            Stop();
            _shot?.Release();
            _picture?.Release();
        }

        private static int[] Indices()
        {
            var indices = new int[BattleEntry.Lines * 6];
            for (int q = 0; q < BattleEntry.Lines; q++)
            {
                indices[6 * q] = 4 * q;
                indices[6 * q + 1] = 4 * q + 1;
                indices[6 * q + 2] = 4 * q + 2;
                indices[6 * q + 3] = 4 * q;
                indices[6 * q + 4] = 4 * q + 2;
                indices[6 * q + 5] = 4 * q + 3;
            }
            return indices;
        }

        private static void Ensure(ref RTHandle? rt, int width, int height, GraphicsFormat format, string name)
        {
            if (rt != null && rt.rt != null && rt.rt.width == width && rt.rt.height == height && rt.rt.graphicsFormat == format) return;
            rt?.Release();
            rt = RTHandles.Alloc(width, height, colorFormat: format, filterMode: FilterMode.Bilinear, name: name);
        }

        private void Stop()
        {
            for (int k = 0; k < 2; k++)
            {
                _hist[k]?.Release();
                _hist[k] = null;
                _front[k]?.Release();
                _front[k] = null;
            }
            _live?.Release();
            _live = null;
            _running = false;
            _seeded = false;
        }

        /// <summary>The lines as one mesh; false when none is to be drawn.</summary>
        private bool Build(BattleEntry e, int width, int height, bool stretch)
        {
            if (_meshUpdate != e.Update || _meshStretch != stretch)
            {
                _meshUpdate = e.Update;
                _meshStretch = stretch;
                _pos.Clear(); _uv.Clear(); _col.Clear();
                _count = BattleEntry.LineQuads(e, width, height, stretch, _pos, _uv, _col);
                _mesh.Clear();
                if (_count > 0)
                {
                    _mesh.SetVertices(_pos);
                    _mesh.SetUVs(0, _uv);
                    _mesh.SetColors(_col);
                    _mesh.SetIndices(_indices, 0, _count * 6, MeshTopology.Triangles, 0, false);
                    _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
                }
            }
            return _count > 0;
        }

        private static Vector2 Share(Vector2 zoom, float share) => new Vector2(Mathf.Pow(zoom.x, share), Mathf.Pow(zoom.y, share));

        private sealed class CopyData { public TextureHandle Source; }

        /// <summary>A picture copied whole into a target of any size (the blit resamples it).</summary>
        // The passes set the draws' shader state on the command buffer as they render, so each tells the graph it changes
        // global state.
        private static void Copy(RenderGraph graph, TextureHandle source, TextureHandle target, string name)
        {
            using var copy = graph.AddRasterRenderPass<CopyData>(name, out var c);
            copy.AllowGlobalStateModification(true);
            c.Source = source;
            copy.UseTexture(source);
            copy.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
            copy.SetRenderFunc(static (CopyData d, RasterGraphContext ctx) => Blitter.BlitTexture(ctx.cmd, d.Source, new Vector4(1, 1, 0, 0), 0, true));
        }

        /// <summary>
        /// Each draw sets its textures and numbers on the command buffer (<c>SetGlobal...</c>), not on the material: set
        /// on the material, the draws did not get their own textures (the probe read the trail drawing garbage into
        /// itself), and the Blitter, which works, sets its own on the command buffer too (in a property block).
        /// </summary>
        private sealed class StepData
        {
            public Material Material = null!;
            public TextureHandle From, Source;
            public float Weight;
            public Vector2 Zoom;
        }

        /// <summary>One step: <c>target = lerp(source, zoom(from), weight)</c>.</summary>
        private void Step(RenderGraph graph, TextureHandle from, TextureHandle source, float weight, Vector2 zoom, TextureHandle target)
        {
            using var step = graph.AddRasterRenderPass<StepData>("FFX entry step", out var d);
            step.AllowGlobalStateModification(true);
            d.Material = _material; d.From = from; d.Source = source; d.Weight = weight; d.Zoom = zoom;
            step.UseTexture(from);
            step.UseTexture(source);
            step.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
            step.SetRenderFunc(static (StepData x, RasterGraphContext ctx) =>
            {
                ctx.cmd.SetGlobalTexture(FromId, x.From);
                ctx.cmd.SetGlobalTexture(LiveId, x.Source);
                ctx.cmd.SetGlobalFloat(WeightId, x.Weight);
                ctx.cmd.SetGlobalVector(ZoomId, new Vector4(x.Zoom.x, x.Zoom.y, 0f, 0f));
                ctx.cmd.DrawProcedural(Matrix4x4.identity, x.Material, 0, MeshTopology.Triangles, 3);
            });
        }

        private sealed class OverData
        {
            public Material Material = null!;
            public Mesh Mesh = null!;
            public TextureHandle From;
            public float Alpha;
            public bool Lines;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var runtime = ScreenPassesRuntime.Instance;
            if (runtime == null || runtime.Suppressed) return;
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.camera != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var e = runtime.Entry;
            bool blur = e.BlurActive;
            if (!blur && !e.Drawn)
            {
                if (_running) Stop();
                return;
            }
            var source = resources.activeColorTexture;
            var desc = graph.GetTextureDesc(source);
            bool remaster = !runtime.Classic;
            _material.SetFloat(SoftId, remaster ? 1f : 0f);
            _material.SetVector(SizeId, new Vector4(desc.width, desc.height, 0f, 0f));
            TextureHandle trail = default, blurNow = default, live = default;
            TextureHandle hist0 = default, hist1 = default, front0 = default, front1 = default;
            TextureHandle Hist(int k) => k == 0 ? hist0 : hist1;
            TextureHandle Front(int k) => k == 0 ? front0 : front1;
            int steps = 0;
            float share = 0f;
            string start = "-";
            if (blur)
            {
                // half the picture (Remastered) or a quarter (Classic): the trail is soft, as the game's blur is
                int div = remaster ? 2 : 4;
                int w = Mathf.Max(1, desc.width / div), h = Mathf.Max(1, desc.height / div);
                var format = FloatFormat != GraphicsFormat.None ? FloatFormat : desc.colorFormat;
                // another size or format (the window, the look): new buffers, and the start over
                bool kept = _live != null && _live.rt != null && _live.rt.width == w && _live.rt.height == h && _live.rt.graphicsFormat == format;
                for (int k = 0; k < 2; k++)
                {
                    Ensure(ref _hist[k], w, h, format, "FFX entry blur");
                    Ensure(ref _front[k], w, h, format, "FFX entry trail");
                }
                Ensure(ref _live, w, h, format, "FFX entry live");
                _running = true;
                _seeded &= kept;
                // each buffer once a frame: Render Graph cannot tell two imports of one texture apart, so it would
                // order none of their writes and reads
                hist0 = graph.ImportTexture(_hist[0]!);
                hist1 = graph.ImportTexture(_hist[1]!);
                front0 = graph.ImportTexture(_front[0]!);
                front1 = graph.ImportTexture(_front[1]!);
                live = graph.ImportTexture(_live!);
                Copy(graph, source, live, "FFX entry live");
                if (!_seeded)
                {
                    // the trail starts on the field's last copy, as the game's starts on the frame it grabs
                    bool glass = runtime.EntryGlassFresh && runtime.EntryGlass != null;
                    TextureHandle seed = glass ? graph.ImportTexture(runtime.EntryGlass!) : live;
                    _h = 0;
                    _f = 0;
                    Copy(graph, seed, hist0, "FFX entry start");
                    Copy(graph, seed, front0, "FFX entry start");
                    _seeded = true;
                    start = glass ? "glass" : "live";
                }
                var pace = BattleEntry.StepsPerFrame(runtime.EntryRate);
                steps = (int)pace.x;
                share = pace.y;
                for (int i = 0; i < steps; i++)
                {
                    // a step's share of an update's zoom and blend, so that a frame's steps make the game's update
                    int hn = 1 - _h, fn = 1 - _f;
                    TextureHandle blurTo = Hist(hn);
                    Step(graph, Hist(_h), live, 1f - Mathf.Pow(1f - e.WeightA, share), Share(e.ZoomA, share), blurTo);
                    Step(graph, Front(_f), blurTo, 1f - Mathf.Pow(1f - e.WeightB, share), Share(e.ZoomB, share), Front(fn));
                    _h = hn;
                    _f = fn;
                }
                trail = Front(_f);
                blurNow = Hist(_h);
            }
            else if (_running) Stop();
            desc.clearBuffer = false;
            desc.name = "FFX battle entry";
            var target = graph.CreateTexture(desc);
            Copy(graph, source, target, "FFX entry picture");
            bool lines = e.Drawn && Build(e, desc.width, desc.height, remaster);
            float alpha = e.BlurAlpha;
            using (var over = graph.AddRasterRenderPass<OverData>("FFX battle entry", out var d))
            {
                over.AllowGlobalStateModification(true);
                d.Material = _material; d.Mesh = _mesh; d.Lines = lines; d.Alpha = alpha; d.From = trail;
                if (blur) over.UseTexture(trail);
                over.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                over.SetRenderFunc(static (OverData x, RasterGraphContext ctx) =>
                {
                    if (x.Alpha > 0f)
                    {
                        ctx.cmd.SetGlobalTexture(FromId, x.From);
                        ctx.cmd.SetGlobalFloat(AlphaId, x.Alpha);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, x.Material, 1, MeshTopology.Triangles, 3);
                    }
                    if (x.Lines) ctx.cmd.DrawMesh(x.Mesh, Matrix4x4.identity, x.Material, 0, 2);
                });
            }
            if (Probe)
            {
                // the self-test's readings: the composite and the camera's picture kept in the pass's own textures (a
                // handle turned into its texture while the frame is recorded is nothing: the pass threw every frame)
                Ensure(ref _shot, desc.width, desc.height, desc.colorFormat, "FFX entry shot");
                Copy(graph, target, graph.ImportTexture(_shot!), "FFX entry shot");
                Ensure(ref _picture, desc.width, desc.height, desc.colorFormat, "FFX entry camera picture");
                Copy(graph, source, graph.ImportTexture(_picture!), "FFX entry camera picture");
                ProbeSource = _picture.rt;
                ProbeTarget = _shot.rt;
            }
            resources.cameraColor = target;
            runtime.EntryFramesDrawn++;
            if (Probe)
                Last = $"h {_h} f {_f} start {start} seeded {(_seeded ? 1 : 0)} steps {steps}x{share:F2} rate {runtime.EntryRate:F3} alpha {alpha:F2} lines {_count} w {e.WeightA:F3} {e.WeightB:F3} zoom {e.ZoomA.x:F5} {e.ZoomB.x:F5} src {desc.width}x{desc.height} {desc.colorFormat} msaa {desc.msaaSamples} ids {(ProbeSource != null ? ProbeSource.GetInstanceID() : 0)}/{(ProbeTarget != null ? ProbeTarget.GetInstanceID() : 0)}";
        }
    }
}
