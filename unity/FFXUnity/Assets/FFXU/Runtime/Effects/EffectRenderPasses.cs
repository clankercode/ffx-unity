using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Effects
{
    internal sealed class EffectRenderPasses : IDisposable
    {
        private readonly Material _screen;
        private readonly RwttPass _rwtt = new();
        private readonly GeometryPass _main;
        private readonly GeometryPass _dtt;
        private readonly GeometryPass _after;
        private readonly ScreenPass _overlay;
        internal EffectRenderPasses()
        {
            var shader = Resources.Load<Shader>("ClassicScreenEffects");
            if (shader)
            {
                _screen = CoreUtils.CreateEngineMaterial(shader);
                _overlay = new ScreenPass(_screen);
            }
            _main = new(EffectDrawView.PassMain, RenderPassEvent.AfterRenderingTransparents, _screen);
            _dtt = new(EffectDrawView.PassDtt, (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 2), _screen);
            _after = new(EffectDrawView.PassAfterPost, (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 1), _screen);
        }
        internal void Enqueue(ScriptableRenderer renderer)
        {
            var view = EffectsRuntime.Instance;
            if (view == null) return;
            if (view.Draw.NeedsRwttRender) renderer.EnqueuePass(_rwtt);
            if (view.Draw.HasPass(EffectDrawView.PassMain)) renderer.EnqueuePass(_main);
            if (view.Draw.HasPass(EffectDrawView.PassDtt)) renderer.EnqueuePass(_dtt);
            if (view.Draw.HasPass(EffectDrawView.PassAfterPost)) renderer.EnqueuePass(_after);
            if (_overlay != null && (view.Fade.Visible || view.Distortion.Visible || view.Filter.Visible || ScreenFilterView.HoldBlack))
                renderer.EnqueuePass(_overlay);
        }
        public void Dispose() => CoreUtils.Destroy(_screen);

        /// <summary>
        /// Lane B354: renders the active battle map from the game's top-down orthographic RWTT camera into
        /// <see cref="RwttTarget"/>'s 512x512 RenderTexture. Enqueued only on the single frame RWTT turns on,
        /// changes generation, or switches look (zero per-frame cost otherwise). Runs at
        /// <see cref="RenderPassEvent.BeforeRendering"/> so URP restores all main-camera shader globals before
        /// opaques, transparents, and effects draw.
        /// </summary>
        private sealed class RwttPass : ScriptableRenderPass
        {
            private static readonly int WaterReflectId = Shader.PropertyToID("_FfxuWaterReflect");
            private readonly List<(Renderer Renderer, Material Material, int Submesh)> _opaque = new(128);
            private readonly List<(Renderer Renderer, Material Material, int Submesh)> _transparent = new(64);
            private readonly HashSet<Renderer> _skySet = new();
            private readonly Plane[] _frustumPlanes = new Plane[6];
            private readonly Vector4[] _clipPlanes = new Vector4[6];

            internal RwttPass() { renderPassEvent = RenderPassEvent.BeforeRendering; }

            private sealed class Data
            {
                public TextureHandle Color;
                public OffscreenCameraGlobals.Params Globals;
                public Plane[] FrustumPlanes;
                public Vector4[] ClipPlanes;
                public List<(Renderer Renderer, Material Material, int Submesh)> Opaque;
                public List<(Renderer Renderer, Material Material, int Submesh)> Transparent;
                public OffscreenRoomClip.Saved SavedRoomClip;
                public Vector4 SavedWaterReflect;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var view = EffectsRuntime.Instance;
                var world = StateView3D.Instance;
                if (view == null || world == null || !view.Draw.NeedsRwttRender) return;

                var rwtt = view.Draw.Rwtt;
                var state = rwtt.State;
                var handle = rwtt.EnsureColorHandle();
                if (handle == null || handle.rt == null) return;

                _opaque.Clear();
                _transparent.Clear();
                _skySet.Clear();
                var skies = world.SkyRenderers;
                for (int i = 0; i < skies.Count; i++)
                    if (skies[i] != null) _skySet.Add(skies[i]);

                var parts = world.MapParts;
                for (int i = 0; i < parts.Count; i++)
                {
                    var r = parts[i].Renderer;
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    if (r.gameObject.layer == StateView3D.HiddenLayer || _skySet.Contains(r)) continue;
                    var mats = r.sharedMaterials;
                    if (mats == null) continue;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        var mat = mats[s];
                        if (mat == null) continue;
                        if (mat.renderQueue < (int)RenderQueue.Transparent)
                            _opaque.Add((r, mat, s));
                        else
                            _transparent.Add((r, mat, s));
                    }
                }

                RwttCamera.Build(in state, out var viewMat, out var projMat, out var eye, out float orthoSize);
                var color = graph.ImportTexture(handle, new ImportResourceParams
                {
                    clearOnFirstUse = true,
                    clearColor = new Color(0f, 0f, 0f, 1f),
                    discardOnLastUse = false,
                });
                var depthDesc = new TextureDesc(RwttTarget.Size, RwttTarget.Size)
                {
                    name = "FFXU RWTT depth",
                    format = GraphicsFormatUtility.GetDepthStencilFormat(24),
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = Color.clear,
                };
                var depth = graph.CreateTexture(depthDesc);

                using var builder = graph.AddRasterRenderPass<Data>("FFX RWTT floor snapshot", out var pass);
                pass.Color = color;
                pass.Globals = new OffscreenCameraGlobals.Params(
                    viewMat, projMat, eye, RwttCamera.NearPlane, RwttCamera.FarPlane,
                    RwttTarget.Size, RwttTarget.Size, msaaSamples: 1,
                    Time.time, Time.deltaTime, Time.smoothDeltaTime,
                    orthographic: true, orthoSize: orthoSize, aspect: 1f);
                pass.FrustumPlanes = _frustumPlanes;
                pass.ClipPlanes = _clipPlanes;
                pass.Opaque = _opaque;
                pass.Transparent = _transparent;
                pass.SavedRoomClip = OffscreenRoomClip.Capture();
                pass.SavedWaterReflect = Shader.GetGlobalVector(WaterReflectId);

                // Write / ReadWrite (not WriteAll, which sets Discard and skips LoadAction.Clear — leaving
                // forward-Z OpenGL depth at 0.0 and failing every LEqual fragment).
                builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.ReadWrite);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.ClearRenderTarget(true, true, new Color(0f, 0f, 0f, 1f));
                    bool yFlipped = SystemInfo.graphicsUVStartsAtTop
                        && ctx.GetTextureUVOrigin(p.Color) == TextureUVOrigin.BottomLeft;
                    OffscreenRoomClip.Begin(cmd);
                    cmd.SetGlobalVector(WaterReflectId, Vector4.zero);
                    OffscreenCameraGlobals.Apply(cmd, in p.Globals, yFlipped, p.FrustumPlanes, p.ClipPlanes);

                    for (int i = 0; i < p.Opaque.Count; i++)
                    {
                        var d = p.Opaque[i];
                        if (d.Renderer != null && d.Material != null)
                            cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, 0);
                    }
                    for (int i = 0; i < p.Transparent.Count; i++)
                    {
                        var d = p.Transparent[i];
                        if (d.Renderer != null && d.Material != null)
                            cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, 0);
                    }

                    OffscreenRoomClip.End(cmd, in p.SavedRoomClip);
                    cmd.SetGlobalVector(WaterReflectId, p.SavedWaterReflect);
                });

                rwtt.MarkRendered(state.Generation, world.MapLevel, Looks.LiveLook.Classic);
            }
        }

        private static readonly int DepthSrcId = Shader.PropertyToID("_ffx_depth_src");
        private const int CopyDepthPassIndex = 4;
        private const int DepthToColourPassIndex = 5;

        private sealed class GeometryPass : ScriptableRenderPass
        {
            private static readonly int CopyId = Shader.PropertyToID("_ffx_effect_copy");
            private readonly int _kind;
            private readonly Material _copyDepthMat;
            private readonly MaterialPropertyBlock _copyDepthBlock = new();
            internal GeometryPass(int kind, RenderPassEvent ev, Material copyDepthMat)
            {
                _kind = kind;
                _copyDepthMat = copyDepthMat;
                renderPassEvent = ev;
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public EffectDrawView Draw; public int Pass; public TextureHandle Copy, Black; public int CopyW, CopyH; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var draw = EffectsRuntime.Instance.Draw;
                var resources = data.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                var depth = resources.activeDepthTexture;
                TextureHandle copy = default;
                int copyW = 0, copyH = 0;
                if (draw.NeedsCopy[_kind])
                {
                    copy = Copy(graph, target, "FFX effect framebuffer copy");
                    var info = graph.GetRenderTargetInfo(copy);
                    copyW = info.width;
                    copyH = info.height;
                }
                // Lane B354 review: isolate depth-only Z-clear draws (VfxPersZClearShader / VfxZClearShader) on a
                // scratch copy of activeDepthTexture via a RasterRenderPass (never AddUnsafePass + CopyTexture, which
                // fails on Vulkan MSAA 4x depth attachments and disrupts RADV Native Render Pass layout tracking).
                if (draw.HasDepthClear[_kind] && _copyDepthMat != null && depth.IsValid() && !resources.isActiveTargetBackBuffer)
                {
                    var depthDesc = graph.GetTextureDesc(depth);
                    if (!depthDesc.bindTextureMS)
                        depth = CopyDepth(graph, depth, depthDesc, _copyDepthMat, _copyDepthBlock, "FFX effect depth scratch");
                }
                using var builder = graph.AddRasterRenderPass<Data>("FFX effect geometry", out var pass);
                pass.Draw = draw; pass.Pass = _kind; pass.Copy = copy; pass.CopyW = copyW; pass.CopyH = copyH;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.ReadWrite);
                if (copy.IsValid())
                {
                    pass.Black = graph.defaultResources.blackTexture;
                    builder.UseTexture(copy);
                    builder.UseTexture(pass.Black);
                    builder.AllowGlobalStateModification(true);
                }
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    if (p.Copy.IsValid())
                    {
                        ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
                        bool copyBottomLeft = ctx.GetTextureUVOrigin(p.Copy) == TextureUVOrigin.BottomLeft;
                        FrameBufferSample.Bind(ctx.cmd, p.CopyW, p.CopyH, p.Draw.Capture.Update, copyBottomLeft);
                    }
                    p.Draw.DrawPass(ctx.cmd, p.Pass);
                    // Clear _ffx_effect_copy so a transient RenderGraph copy handle cannot linger into a later
                    // pass or frame where RenderGraph recycles it as activeColorTexture (Vulkan RADV DCC hazard).
                    if (p.Copy.IsValid())
                        ctx.cmd.SetGlobalTexture(CopyId, p.Black);
                });
                if (EffectOverlay.DepthDump && depth.IsValid() && _copyDepthMat != null && target.IsValid())
                    DumpDepth(graph, depth, target, _copyDepthMat, _copyDepthBlock);
            }

            /// <summary>
            /// Dev builds only (<c>--view-depth</c>): copies the depth buffer the effects draw into into a 32-bit
            /// float texture (<see cref="EffectOverlay.DepthDumpTarget"/>) that the view-shot self-test reads back.
            /// It is the depth attachment's own value, the way the rasteriser left it.
            /// </summary>
            private static void DumpDepth(
                RenderGraph graph, TextureHandle depth, TextureHandle colour, Material mat, MaterialPropertyBlock block)
            {
                var desc = graph.GetTextureDesc(colour);
                var target = EffectOverlay.DepthDumpTarget;
                if (target == null || target.width != desc.width || target.height != desc.height)
                {
                    if (target != null) target.Release();
                    EffectOverlay.DepthDumpHandle?.Release();
                    target = new RenderTexture(desc.width, desc.height, 0, RenderTextureFormat.RFloat)
                    {
                        name = "FFX depth dump (dev)",
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp,
                    };
                    target.Create();
                    EffectOverlay.DepthDumpTarget = target;
                    EffectOverlay.DepthDumpHandle = RTHandles.Alloc(target);
                }
                var dump = graph.ImportTexture(EffectOverlay.DepthDumpHandle!);
                using var builder = graph.AddRasterRenderPass<CopyDepthData>("FFX depth dump (dev)", out var pass);
                pass.Src = depth;
                pass.Mat = mat;
                pass.Block = block;
                builder.UseTexture(depth, AccessFlags.Read);
                builder.SetRenderAttachment(dump, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (CopyDepthData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(DepthSrcId, p.Src);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Mat, DepthToColourPassIndex, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }
        }

        private sealed class CopyDepthData
        {
            public TextureHandle Src;
            public Material Mat;
            public MaterialPropertyBlock Block;
        }

        private static TextureHandle CopyDepth(
            RenderGraph graph, TextureHandle source, TextureDesc sourceDesc,
            Material mat, MaterialPropertyBlock block, string name)
        {
            var desc = sourceDesc;
            desc.name = name;
            desc.clearBuffer = false;
            var dst = graph.CreateTexture(desc);
            using var builder = graph.AddRasterRenderPass<CopyDepthData>(name, out var pass);
            pass.Src = source;
            pass.Mat = mat;
            pass.Block = block;
            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachmentDepth(dst, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (CopyDepthData p, RasterGraphContext ctx) =>
            {
                p.Block.Clear();
                p.Block.SetTexture(DepthSrcId, p.Src);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Mat, CopyDepthPassIndex, MeshTopology.Triangles, 3, 1, p.Block);
            });
            return dst;
        }

        private static TextureHandle Copy(RenderGraph graph, TextureHandle target, string name)
        {
            var desc = graph.GetTextureDesc(target);
            desc.name = name; desc.clearBuffer = false;
            // Always resolve MSAA into a single-sample copy so SAMPLE_TEXTURE2D_X reads cleanly under MSAA 2x/4x.
            desc.msaaSamples = MSAASamples.None;
            desc.bindTextureMS = false;
            var copy = graph.CreateTexture(desc);
            graph.AddBlitPass(target, copy, Vector2.one, Vector2.zero, passName: name);
            return copy;
        }

        private sealed class ScreenPass : ScriptableRenderPass
        {
            private static readonly int ColorId = Shader.PropertyToID("_ffx_overlay_colour");
            private static readonly int CopyId = Shader.PropertyToID("_ffx_effect_copy");
            private readonly Material _mat;
            internal ScreenPass(Material mat) { _mat = mat; renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 2); requiresIntermediateTexture = true; }
            private sealed class Data
            {
                public Material Mat;
                public Color Colour;
                public int Blend;
                public Mesh Grid;
                public TextureHandle Copy, Black;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var f = EffectsRuntime.Instance;
                var resources = data.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                if (f.Fade.Visible) target = Overlay(graph, target, "FFX screen fade", f.Fade.Colour, f.Fade.Blend);
                if (f.Distortion.Visible)
                {
                    var copy = Copy(graph, target, "FFX distortion input");
                    Record(graph, copy, target, "FFX distortion", default, 3, f.Distortion.Grid);
                }
                if (f.Filter.Visible || ScreenFilterView.HoldBlack)
                    for (int slot = 0; slot < f.Filter.Shown.Length; slot++)
                    {
                        var (colour, subtract) = f.Filter.Shown[slot];
                        colour = ScreenFilterView.Drawn(slot, colour, subtract);
                        if (colour.a > 0)
                            target = Overlay(graph, target, "FFX screen filter", colour, subtract ? 2 : 0);
                    }
                resources.cameraColor = target;
            }
            private TextureHandle Overlay(RenderGraph graph, TextureHandle source, string label, Color colour, int blend)
            {
                // Post-glow colour is linear. Sample it to reproduce classic gamma blending
                // without reading the attachment we are writing or moving the overlay before glow.
                // ScreenPass runs after PassAfterPost (no later depth attachment), so resolve MSAA here.
                var srcDesc = graph.GetTextureDesc(source);
                if (srcDesc.bindTextureMS) source = Copy(graph, source, label + " resolve");
                var desc = graph.GetTextureDesc(source);
                desc.name = label; desc.clearBuffer = false;
                desc.msaaSamples = MSAASamples.None;
                desc.bindTextureMS = false;
                var target = graph.CreateTexture(desc);
                Record(graph, source, target, label, colour, blend, null);
                return target;
            }
            private void Record(RenderGraph graph, TextureHandle source, TextureHandle target, string label, Color colour, int blend, Mesh grid)
            {
                using var builder = graph.AddRasterRenderPass<Data>(label, out var pass);
                pass.Mat = _mat; pass.Colour = colour; pass.Blend = blend; pass.Grid = grid; pass.Copy = source;
                pass.Black = graph.defaultResources.blackTexture;
                builder.SetRenderAttachment(target, 0, grid == null ? AccessFlags.WriteAll : AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.UseTexture(source);
                builder.UseTexture(pass.Black);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
                    if (p.Grid != null) ctx.cmd.DrawMesh(p.Grid, Matrix4x4.identity, p.Mat, 0, p.Blend);
                    else Quad(ctx.cmd, p.Mat, p.Colour, p.Blend);
                    ctx.cmd.SetGlobalTexture(CopyId, p.Black);
                });
            }
            private static void Quad(RasterCommandBuffer cmd, Material mat, Color color, int pass)
            {
                cmd.SetGlobalVector(ColorId, new Vector4(color.r, color.g, color.b, color.a));
                cmd.DrawProcedural(Matrix4x4.identity, mat, pass, MeshTopology.Triangles, 3, 1);
            }
        }
    }

    /// <summary>
    /// Lane B186: viewport- and camera-aware UV mapping for captured <c>FrameBuffer</c> (DTT) draws
    /// (<c>ClassicEffect.shader</c>). Unlike the distortion grid (whose captured UVs are y-down), FXDR's
    /// <c>FrameBuffer</c> UVs from <c>KeDttSpr</c>/<c>KeDttMdl</c> are y-up (<c>v = 0</c> at the bottom of the
    /// game's 16:9 frame, <c>v = 1</c> at the top). Binding the game camera's 16:9 View-Projection and
    /// <see cref="Viewport"/> scales lets the shader recover each vertex's exact distortion offset and apply it around
    /// <c>GetNormalizedScreenSpaceUV</c> at any aspect ratio, render scale, upscaler, MSAA mode, or camera mode.
    /// </summary>
    internal static class FrameBufferSample
    {
        private static readonly int GameVpId = Shader.PropertyToID("_ffx_game_vp");
        private static readonly int ParamsId = Shader.PropertyToID("_ffx_fb_params");
        private static readonly int TexelId = Shader.PropertyToID("_ffx_fb_texel");

        internal const float ModeDirect = 0f;
        internal const float ModeGameCamera = 1f;
        internal const float ModeOwnCamera = 2f;
        internal const float MinValidClipW = 1e-2f;
        internal const float MaxValidDelta = 1.5f;
        internal const float OwnCameraMaxOffset = 0.25f;
        internal const float OwnCameraMaxRawDelta = 0.5f;

        /// <summary>Packs <c>(scaleX, scaleY, mode, copyBottomLeftSign)</c> for <c>_ffx_fb_params</c>.</summary>
        internal static Vector4 ParamsFor(Viewport.Frame frame, bool hasGameVp, bool isGameCamera, bool copyBottomLeft = true)
        {
            float sx = Viewport.LayerScaleX(frame);
            float sy = Viewport.LayerScaleY(frame);
            float mode = !hasGameVp ? ModeDirect : isGameCamera ? ModeGameCamera : ModeOwnCamera;
            return new Vector4(sx, sy, mode, copyBottomLeft ? 1f : -1f);
        }

        /// <summary>Packs half-texel bilinear clamp bounds <c>(minU, minV, maxU, maxV)</c> for a copy of size <paramref name="width"/>x<paramref name="height"/>.</summary>
        internal static Vector4 TexelBounds(int width, int height)
        {
            if (width <= 0 || height <= 0) return new Vector4(0f, 0f, 1f, 1f);
            float hx = 0.5f / width, hy = 0.5f / height;
            return new Vector4(hx, hy, 1f - hx, 1f - hy);
        }

        internal static void Bind(RasterCommandBuffer cmd, int copyWidth, int copyHeight, long captureUpdate = -1, bool copyBottomLeft = true)
        {
            cmd.SetGlobalMatrix(GameVpId, StateView3D.GameViewProjectionFor(captureUpdate));
            cmd.SetGlobalVector(ParamsId, ParamsFor(Viewport.Current, StateView3D.HasGameViewProjection, StateView3D.IsGameCameraActive, copyBottomLeft));
            cmd.SetGlobalVector(TexelId, TexelBounds(copyWidth, copyHeight));
        }

        /// <summary>
        /// Direct fallback mapping of a y-up 16:9 game <c>FrameBuffer</c> UV (<c>KeDttSpr</c>/<c>KeDttMdl</c>, Form 11)
        /// into the copy texture's UV space (<paramref name="copyBottomLeft"/> true when RenderGraph's copy has
        /// <c>TextureUVOrigin.BottomLeft</c> — OpenGL and Vulkan/D3D11/Metal intermediate RTs — where <c>v = 0</c> is visual bottom).
        /// </summary>
        internal static Vector2 MapDirectUv(Vector2 gameUvUp, Viewport.Frame frame, bool copyBottomLeft)
        {
            float u = 0.5f + (gameUvUp.x - 0.5f) * Viewport.LayerScaleX(frame);
            float vUp = 0.5f + (gameUvUp.y - 0.5f) * Viewport.LayerScaleY(frame);
            return new Vector2(Mathf.Clamp01(u), Mathf.Clamp01(copyBottomLeft ? vUp : 1f - vUp));
        }

        /// <summary>
        /// Lane B383: direct mapping of a y-down 16:9 model-segment <c>FrameBuffer</c> UV (<c>h4_m8</c> texture
        /// <c>0xd00</c>/<c>0x1a00</c>, e.g. Shiva's ice shards <c>0x208</c>) into the copy texture's UV space.
        /// Authored UVs have <c>v = 0</c> at visual top and <c>v = 1</c> at visual bottom.
        /// </summary>
        internal static Vector2 MapModelUv(Vector2 gameUvDown, Viewport.Frame frame, bool copyBottomLeft, Vector4 texelBounds)
        {
            float u = 0.5f + (gameUvDown.x - 0.5f) * Viewport.LayerScaleX(frame);
            float vDown = 0.5f + (gameUvDown.y - 0.5f) * Viewport.LayerScaleY(frame);
            float v = copyBottomLeft ? 1f - vDown : vDown;
            if (texelBounds.z > texelBounds.x && texelBounds.w > texelBounds.y)
                return new Vector2(Mathf.Clamp(u, texelBounds.x, texelBounds.z), Mathf.Clamp(v, texelBounds.y, texelBounds.w));
            return new Vector2(Mathf.Clamp01(u), Mathf.Clamp01(v));
        }

        /// <summary>
        /// Anchored mapping matching <c>ClassicEffect.shader</c> for <c>VSP_DTT_SPECIAL</c> (Form 11): extracts the
        /// distortion delta from y-up <paramref name="gameUvUp"/> against <paramref name="gameClip"/> (the vertex
        /// projected by the game's 16:9 camera) and applies it around the fragment's actual <paramref name="screenUv"/>
        /// in copy-texture space (<paramref name="copyBottomLeft"/> from RenderGraph <c>GetTextureUVOrigin</c>).
        /// </summary>
        internal static Vector2 MapAnchoredUv(Vector2 screenUv, Vector2 gameUvUp, Vector4 gameClip, Viewport.Frame frame,
            bool copyBottomLeft, bool hasGameVp, bool isGameCamera, Vector4 texelBounds)
        {
            Vector2 uv;
            float sx = Viewport.LayerScaleX(frame), sy = Viewport.LayerScaleY(frame);
            if (hasGameVp)
            {
                if (gameClip.w > MinValidClipW)
                {
                    Vector2 expectedUp = new Vector2(gameClip.x / gameClip.w * 0.5f + 0.5f, gameClip.y / gameClip.w * 0.5f + 0.5f);
                    Vector2 deltaUp = gameUvUp - expectedUp;
                    if (!(Mathf.Abs(deltaUp.x) <= MaxValidDelta && Mathf.Abs(deltaUp.y) <= MaxValidDelta))
                    {
                        deltaUp = Vector2.zero;
                    }
                    else if (!isGameCamera)
                    {
                        if (Mathf.Abs(deltaUp.x) > OwnCameraMaxRawDelta || Mathf.Abs(deltaUp.y) > OwnCameraMaxRawDelta)
                            deltaUp = Vector2.zero;
                        else
                            deltaUp = new Vector2(
                                Mathf.Clamp(deltaUp.x, -OwnCameraMaxOffset, OwnCameraMaxOffset),
                                Mathf.Clamp(deltaUp.y, -OwnCameraMaxOffset, OwnCameraMaxOffset));
                    }
                    Vector2 deltaScreen = new Vector2(deltaUp.x * sx, (copyBottomLeft ? deltaUp.y : -deltaUp.y) * sy);
                    uv = screenUv + deltaScreen;
                }
                else
                {
                    uv = screenUv;
                }
            }
            else
            {
                float u = 0.5f + (gameUvUp.x - 0.5f) * sx;
                float vUp = 0.5f + (gameUvUp.y - 0.5f) * sy;
                uv = new Vector2(u, copyBottomLeft ? vUp : 1f - vUp);
            }
            if (texelBounds.z > texelBounds.x && texelBounds.w > texelBounds.y)
                return new Vector2(Mathf.Clamp(uv.x, texelBounds.x, texelBounds.z), Mathf.Clamp(uv.y, texelBounds.y, texelBounds.w));
            return new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
        }
    }
}
