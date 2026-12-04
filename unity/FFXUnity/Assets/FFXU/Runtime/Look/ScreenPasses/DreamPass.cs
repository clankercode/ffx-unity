#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The flashback filter's full-screen pass on the world camera: one draw that reads the picture and writes it
    /// back filtered, after the game's own screen fades and filters (the game draws the dream with its UI, after
    /// them) and before FFXU's interface. Both looks work in the game's gamma space, as the classic picture does.
    /// <list type="bullet">
    /// <item>Classic: the game's quads in its order, each as the game's menu shaders and blend make it
    /// (<c>MenuDefaultShader</c>: c = 2 x texture x vertex colour, out = (c.rgb c.a, c.a);
    /// <c>MenuDefaultShaderNT</c>: (v.rgb v.a, v.a); blend ONE / INV_SRC_ALPHA into an 8-bit target, so each output
    /// is clamped to 0..1 first).</item>
    /// <item>Remastered: a sepia grade, a fine, slow film grain and a soft vignette, faded in and out with the game's
    /// own fade.</item>
    /// </list>
    /// </summary>
    internal sealed class DreamPass : ScriptableRenderPass, IDisposable
    {
        internal const int MaxLayers = 8;
        private static readonly int RectsId = Shader.PropertyToID("_DreamRects"), UvsId = Shader.PropertyToID("_DreamUvs"),
            ColoursId = Shader.PropertyToID("_DreamColours"), KindsId = Shader.PropertyToID("_DreamKinds"), CountId = Shader.PropertyToID("_DreamCount"),
            StrengthId = Shader.PropertyToID("_DreamStrength"), GrainId = Shader.PropertyToID("_DreamGrain"), AspectId = Shader.PropertyToID("_DreamAspect");
        private static readonly int[] TextureIds =
        {
            0, Shader.PropertyToID("_DreamDirt1"), Shader.PropertyToID("_DreamDirt2"), Shader.PropertyToID("_DreamDirt3"),
            Shader.PropertyToID("_DreamNoise"), Shader.PropertyToID("_DreamVignette"),
        };
        private readonly Material _classic, _remastered;
        private readonly Vector4[] _rects = new Vector4[MaxLayers], _uvs = new Vector4[MaxLayers], _colours = new Vector4[MaxLayers], _kinds = new Vector4[MaxLayers];

        private DreamPass(Material classic, Material remastered)
        {
            _classic = classic; _remastered = remastered;
            // after the effects' screen fade and filters (BeforeRenderingPostProcessing + 2), on the decoded picture
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 3);
            requiresIntermediateTexture = true;
        }

        internal static DreamPass? Create()
        {
            var shader = Resources.Load<Shader>("FFXUDreamFilter");
            if (shader == null) { Debug.LogWarning("ffxu dream: the FFXUDreamFilter shader is missing"); return null; }
            return new DreamPass(CoreUtils.CreateEngineMaterial(shader), CoreUtils.CreateEngineMaterial(shader));
        }

        public void Dispose() { CoreUtils.Destroy(_classic); CoreUtils.Destroy(_remastered); }

        private sealed class Data { public Material Material = null!; public TextureHandle Source; public int Pass; }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var runtime = ScreenPassesRuntime.Instance;
            if (runtime == null || runtime.Suppressed) return;
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.camera != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var source = resources.activeColorTexture;
            var desc = graph.GetTextureDesc(source);
            float aspect = desc.height > 0 ? desc.width / (float)desc.height : 16f / 9f;
            Material material;
            int pass;
            if (runtime.Classic)
            {
                if (!Fill(runtime, aspect)) return;
                material = _classic; pass = 0;
            }
            else
            {
                material = _remastered; pass = 1;
                material.SetFloat(StrengthId, runtime.Dream.Strength);
                material.SetFloat(AspectId, aspect);
                // the grain's own clock: real time, so it moves (slowly) while the game is paused, as film does
                material.SetVector(GrainId, new Vector4(Mathf.Floor(Time.unscaledTime * 12f), Mathf.Max(1f, desc.height / 540f), 0, 0));
            }
            desc.name = "FFX dream filter";
            desc.clearBuffer = false;
            var target = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<Data>("FFX dream filter", out var data))
            {
                data.Material = material; data.Source = source; data.Pass = pass;
                builder.UseTexture(source);
                builder.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (Data d, RasterGraphContext ctx) =>
                    Blitter.BlitTexture(ctx.cmd, d.Source, new Vector4(1, 1, 0, 0), d.Material, d.Pass));
            }
            resources.cameraColor = target;
            runtime.FramesDrawn++;
        }

        /// <summary>The game's quads into the classic material; false when there is nothing to draw.</summary>
        private bool Fill(ScreenPassesRuntime runtime, float aspect)
        {
            var quads = runtime.Dream.Quads;
            int n = 0;
            for (int i = 0; i < quads.Count && n < MaxLayers; i++)
            {
                var q = quads[i];
                int kind = (int)q.Texture;
                if (q.Texture == DreamFilter.Texture.Other) continue;
                if (kind != 0 && runtime.Textures[kind] == null) continue;
                var place = DreamFilter.Place(q.Rect, aspect);
                _rects[n] = new Vector4(place.x, place.y, place.width, place.height);
                _uvs[n] = q.Uv;
                var c = q.Vertex;
                _colours[n] = new Vector4(c.r, c.g, c.b, c.a);
                _kinds[n] = new Vector4(kind, 0, 0, 0);
                n++;
            }
            if (n == 0) return false;
            for (int t = 1; t < TextureIds.Length; t++)
                if (runtime.Textures[t] is { } tex) _classic.SetTexture(TextureIds[t], tex);
            _classic.SetVectorArray(RectsId, _rects);
            _classic.SetVectorArray(UvsId, _uvs);
            _classic.SetVectorArray(ColoursId, _colours);
            _classic.SetVectorArray(KindsId, _kinds);
            _classic.SetInt(CountId, n);
            return true;
        }
    }
}
