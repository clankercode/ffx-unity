#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Api;
using FFXU.Runtime.Looks.Underwater;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28 / B85: while the game picks a target, the battlers it aims at (warm for a foe's side, cool for the
    /// party's) and the battler under the mouse (distinct bright highlight) are outlined on the world's camera.
    /// <para>Lane B85 (part 4): the mask pass renders each battler's own materials through their <c>TargetMask</c> pass
    /// (<c>ClassicSurface.hlsl</c>) with hardware depth test against the scene's depth attachment, so outlines follow
    /// cloth displacement (<see cref="Effects.ClothView"/>), respect <see cref="HiddenParts"/> (<c>_AlphaThreshold</c>)
    /// and alpha-tested hair/fur cards, and clip behind water, ground and foreground bodies. When the R8 underwater
    /// wobble (<see cref="UnderwaterRuntime"/>) is active, the ring samples the mask with the exact same wobble bend so
    /// the outline stays locked to the wobbled picture. Nothing is enqueued while no target is picked.
    /// <c>--no-target-outline</c> turns it off.</para>
    /// </summary>
    internal sealed class BattleTargetOutline : IDisposable
    {
        internal static readonly bool Off = GameSettings.Flag("no-target-outline");
        /// <summary>The ring: warm (a foe's side), cool (the party's), and the distinct hover highlight.</summary>
        internal static readonly Color Warm = new(1f, .62f, .28f, .95f), Cool = new(.45f, .85f, 1f, .95f);
        internal static readonly Color HoverColour = new(1f, .98f, .88f, .95f), HoverFill = new(1f, .98f, .90f, .14f);
        private const float Width = 3.2f;

        private static readonly int MaskId = Shader.PropertyToID("_ToMask"),
            TexelId = Shader.PropertyToID("_ToTexel"),
            ColourId = Shader.PropertyToID("_ToColour"),
            HoverColourId = Shader.PropertyToID("_ToHoverColour"),
            HoverFillId = Shader.PropertyToID("_ToHoverFill"),
            WobbleId = Shader.PropertyToID("_ToWobble"),
            WobbleTimeId = Shader.PropertyToID("_ToWobbleTime"),
            MaskValueId = Shader.PropertyToID("_ffx_target_mask_value");

        internal const string MaskPassName = "TargetMask";
        internal const string IdPassName = "TargetId";

        private struct DrawEntry
        {
            public Renderer Renderer;
            public Vector4 MaskValue;
        }

        private readonly Material? _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private readonly List<Renderer> _scratch = new();
        private readonly List<DrawEntry> _entries = new();
        private readonly List<Material> _materials = new();
        private readonly Dictionary<Shader, (int Mask, int Id)> _shaderPasses = new();
        private Color _colour;
        private int _aimed;
        private bool _hasHover;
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
            _shaderPasses.Clear();
            if (_material == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_material);
            else UnityEngine.Object.DestroyImmediate(_material);
        }

        /// <summary>Nothing outlined (the Esc menu covers the battle; the views stop updating under it).</summary>
        internal void Clear()
        {
            _entries.Clear();
            _scratch.Clear();
            _aimed = 0;
            _hasHover = false;
            Outlined = 0;
        }

        /// <summary>
        /// The colour for an aim: a foe's side is warm, the party's cool. <paramref name="side"/> is the game's target
        /// side (1 the monsters), the colour the command's intent as the player reads it.
        /// </summary>
        internal static Color ColourFor(int side) => side == 1 ? Warm : Cool;

        /// <summary>
        /// Each frame: the battlers the game aims at (<paramref name="mask"/>) and <paramref name="hovered"/> (the one
        /// under the mouse, -1 none). Nothing is drawn when <paramref name="open"/> is false.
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
                    bool isAimed = (mask & (1u << i)) != 0;
                    bool isHovered = i == hovered;
                    if (!isAimed && !isHovered) continue;
                    if (BattleHudView.ActorOf(s, i) is not { } a) continue;
                    _scratch.Clear();
                    if (!world.Renderers(a.Slot, _scratch)) continue;
                    var value = new Vector4(isAimed ? 1f : 0f, isHovered ? 1f : 0f, 0f, 1f);
                    for (int r = 0; r < _scratch.Count; r++)
                        _entries.Add(new DrawEntry { Renderer = _scratch[r], MaskValue = value });
                    _aimed++;
                    _hasHover |= isHovered;
                }
            }
            Outlined = _aimed;
            if (Measure) Ticks += Stopwatch.GetTimestamp() - start;
        }

        private (int Mask, int Id) PassesFor(Material mat)
        {
            var shader = mat.shader;
            if (shader == null) return (-1, -1);
            if (_shaderPasses.TryGetValue(shader, out var cached)) return cached;
            cached = (mat.FindPass(MaskPassName), mat.FindPass(IdPassName));
            _shaderPasses[shader] = cached;
            return cached;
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
                public Vector4 Wobble;
                public float WobbleTime;
                public bool HasDepth;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var o = _owner;
                if (o._material == null || o._aimed == 0) return;
                var resources = data.Get<UniversalResourceData>();
                var depth = resources.activeDepthTexture;
                bool hasDepth = depth.IsValid();
                var desc = hasDepth ? graph.GetTextureDesc(depth) : graph.GetTextureDesc(resources.activeColorTexture);
                desc.name = "FFXU target mask";
                desc.colorFormat = GraphicsFormat.R8G8_UNorm;
                desc.bindTextureMS = false;
                desc.depthBufferBits = DepthBits.None;
                desc.clearBuffer = true;
                desc.clearColor = Color.clear;
                desc.filterMode = FilterMode.Bilinear;
                var mask = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<Data>("FFXU target mask", out var pass))
                {
                    pass.Owner = o;
                    pass.HasDepth = hasDepth;
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    if (hasDepth) builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        var own = p.Owner;
                        var mats = own._materials;
                        var lastVal = new Vector4(-1f, -1f, -1f, -1f);
                        int fallbackPass = p.HasDepth ? 3 : 0;
                        for (int i = 0; i < own._entries.Count; i++)
                        {
                            var entry = own._entries[i];
                            var r = entry.Renderer;
                            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                            if (entry.MaskValue != lastVal)
                            {
                                lastVal = entry.MaskValue;
                                ctx.cmd.SetGlobalVector(MaskValueId, lastVal);
                            }
                            mats.Clear();
                            r.GetSharedMaterials(mats);
                            int subs = r is SkinnedMeshRenderer skin && skin.sharedMesh != null ? skin.sharedMesh.subMeshCount
                                : r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh != null ? f.sharedMesh.subMeshCount : mats.Count;
                            for (int k = 0; k < subs; k++)
                            {
                                var mat = k < mats.Count ? mats[k] : null;
                                int passIdx = mat != null ? own.PassesFor(mat).Mask : -1;
                                if (passIdx >= 0) ctx.cmd.DrawRenderer(r, mat!, k, passIdx);
                                else ctx.cmd.DrawRenderer(r, own._material!, k, fallbackPass);
                            }
                        }
                    });
                }
                using (var builder = graph.AddRasterRenderPass<Data>("FFXU target outline", out var pass))
                {
                    pass.Owner = o;
                    pass.Mask = mask;
                    var colorDesc = graph.GetTextureDesc(resources.activeColorTexture);
                    float scale = Mathf.Max(1f, colorDesc.height / 1080f);
                    pass.Texel = new Vector4(1f / Math.Max(1, desc.width), 1f / Math.Max(1, desc.height), Width * scale, 0);
                    var uw = UnderwaterRuntime.Instance;
                    if (uw != null && uw.Strength > 0.0001f)
                    {
                        var wp = uw.Params;
                        pass.Wobble = new Vector4(wp.WobbleAmplitude, wp.WobbleWaves, wp.WobbleSpeed, uw.Strength);
                        pass.WobbleTime = (float)(uw.Clock % 1024.0);
                    }
                    else
                    {
                        pass.Wobble = Vector4.zero;
                        pass.WobbleTime = 0f;
                    }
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
                        m.SetVector(HoverColourId, own._hasHover ? (Vector4)HoverColour.linear : Vector4.zero);
                        m.SetVector(HoverFillId, own._hasHover ? (Vector4)HoverFill.linear : Vector4.zero);
                        m.SetVector(WobbleId, p.Wobble);
                        m.SetFloat(WobbleTimeId, p.WobbleTime);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, m, 2, MeshTopology.Triangles, 3, 1);
                        own.FramesDrawn++;
                    });
                }
            }
        }
    }
}
