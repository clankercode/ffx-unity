#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Api;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28 (owner item 4): while the game picks a target, the battlers it aims at are outlined on the world's
    /// camera, warm for a foe's side and cool for the party's (an attack against a cure), and the one under the mouse at
    /// once, before the game's cursor has walked there. Their bodies take the mouse too: a battler's screen box under the pointer aims the game at it
    /// (<see cref="BattleData.PickTarget"/>, as a turn row or a mark does) and a click confirms it.
    /// <para>The outline: each aimed battler's renderers drawn flat into a single-sampled mask, then one full-screen pass
    /// puts a soft ring round the mask. Nothing is enqueued while no target is picked. <c>--no-target-outline</c>
    /// turns it off (the checks' before).</para>
    /// </summary>
    internal sealed class BattleTargetOutline : IDisposable
    {
        internal static readonly bool Off = GameSettings.Flag("no-target-outline");
        /// <summary>The ring: warm (a foe's side), cool (the party's), and its width in pixels at 1080 lines.</summary>
        internal static readonly Color Warm = new(1f, .62f, .28f, .95f), Cool = new(.45f, .85f, 1f, .95f);
        private const float Width = 3.2f;
        private static readonly int MaskId = Shader.PropertyToID("_ToMask"), TexelId = Shader.PropertyToID("_ToTexel"), ColourId = Shader.PropertyToID("_ToColour");

        private readonly Material? _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private readonly List<Renderer> _renderers = new();
        private Color _colour;
        private int _aimed;
        private bool _disposed;
        internal static long Ticks;
        internal static bool Measure;
        /// <summary>For the checks: the battlers outlined in the last frame drawn, and the frames drawn.</summary>
        internal int Outlined { get; private set; }
        internal long FramesDrawn { get; private set; }
        internal Color Colour => _colour;

        internal BattleTargetOutline()
        {
            var shader = Resources.Load<Shader>("TargetOutline");
            if (shader != null && shader.isSupported) _material = new Material(shader) { name = "FFXU target outline", hideFlags = HideFlags.HideAndDontSave };
            _pass = new Pass(this);
            _enqueue = Enqueue;
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            Clear();
            if (_material == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_material);
            else UnityEngine.Object.DestroyImmediate(_material);
        }

        /// <summary>Nothing outlined (the Esc menu covers the battle; the views stop updating under it).</summary>
        internal void Clear()
        {
            _renderers.Clear(); _aimed = 0; Outlined = 0;
        }

        /// <summary>
        /// The colour for an aim: a foe's side is warm, the party's cool. <paramref name="side"/> is the game's target
        /// side (1 the monsters), the colour the command's intent as the player reads it.
        /// </summary>
        internal static Color ColourFor(int side) => side == 1 ? Warm : Cool;

        /// <summary>
        /// Each frame: the battlers the game aims at (its target mask, <paramref name="ids"/> the battler indices) and
        /// <paramref name="hovered"/> (the one under the mouse, -1 none). Nothing is drawn when <paramref name="open"/> is
        /// false.
        /// </summary>
        internal void Update(Snapshot s, bool open, int side, uint mask, int hovered)
        {
            long start = Measure ? Stopwatch.GetTimestamp() : 0;
            Clear();
            if (open && !Off && !_disposed && _material != null && StateView3D.Instance is { } world)
            {
                _colour = ColourFor(side);
                for (int i = 0; i < 32; i++)
                {
                    if ((mask & (1u << i)) == 0 && i != hovered) continue;
                    if (BattleHudView.ActorOf(s, i) is not { } a) continue;
                    if (!world.GroupRenderers(a.Slot, s.Actors, _renderers)) continue;
                    _aimed++;
                }
            }
            Outlined = _aimed;
            if (Measure) Ticks += Stopwatch.GetTimestamp() - start;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_aimed == 0 || camera == null || camera != StateView3D.ClassicCamera) return;
            camera.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(_pass);
        }

        private sealed class Pass : ScriptableRenderPass
        {
            private readonly BattleTargetOutline _owner;
            internal Pass(BattleTargetOutline owner)
            {
                _owner = owner;
                // after the world and its effects, before the post (so the classic look's grading takes the ring too)
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 3);
                requiresIntermediateTexture = true;
            }
            private sealed class Data
            {
                public BattleTargetOutline Owner = null!;
                public TextureHandle Mask;
                public Vector4 Texel;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var o = _owner;
                if (o._material == null || o._aimed == 0) return;
                var resources = data.Get<UniversalResourceData>();
                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                desc.name = "FFXU target mask"; desc.colorFormat = GraphicsFormat.R8_UNorm; desc.msaaSamples = MSAASamples.None;
                desc.depthBufferBits = DepthBits.None; desc.clearBuffer = true; desc.clearColor = Color.clear; desc.filterMode = FilterMode.Bilinear;
                var mask = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<Data>("FFXU target mask", out var pass))
                {
                    pass.Owner = o;
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        var own = p.Owner;
                        for (int i = 0; i < own._renderers.Count; i++)
                        {
                            var r = own._renderers[i];
                            if (r == null) continue;
                            int subs = r is SkinnedMeshRenderer skin && skin.sharedMesh != null ? skin.sharedMesh.subMeshCount
                                : r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh != null ? f.sharedMesh.subMeshCount : 1;
                            for (int k = 0; k < subs; k++) ctx.cmd.DrawRenderer(r, own._material!, k, 0);
                        }
                    });
                }
                using (var builder = graph.AddRasterRenderPass<Data>("FFXU target outline", out var pass))
                {
                    pass.Owner = o; pass.Mask = mask;
                    float scale = Mathf.Max(1f, desc.height / 1080f);
                    pass.Texel = new Vector4(1f / desc.width, 1f / desc.height, Width * scale, 0);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.UseTexture(mask);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        var own = p.Owner;
                        var m = own._material!;
                        m.SetTexture(MaskId, (RTHandle)p.Mask);
                        m.SetVector(TexelId, p.Texel);
                        m.SetVector(ColourId, own._colour.linear);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, m, 1, MeshTopology.Triangles, 3, 1);
                        own.FramesDrawn++;
                    });
                }
            }
        }
    }
}
