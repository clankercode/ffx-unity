// FFXU (lane B11, viewport): the cutscene width cap, drawn as a soft pillarbox.
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime
{
    /// <summary>
    /// In a cutscene on a window wider than the Cutscene width setting (<see cref="Viewport"/>), the strips past the cap
    /// are dimmed and blurred toward their outer edge: the event's staging (actors waiting just off the 16:9 frame) reads
    /// as outside the picture without hard black bars, and the picture under it is the camera's own (the projection is
    /// not changed, so nothing pops or reframes when a cutscene starts or ends). The strips fade in and out over a
    /// quarter of a second. Added to the world camera's look passes only while there is something to draw: at 16:9, or
    /// outside cutscenes, it costs nothing.
    /// </summary>
    internal sealed class CutsceneCap : ScriptableRenderPass
    {
        private static readonly int BoundsId = Shader.PropertyToID("_CapBounds");
        private static CutsceneCap? _instance;
        private readonly Material _material;
        private float _shown, _capWidth = 1;
        private bool _registered;

        private CutsceneCap(Material material)
        {
            _material = material;
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        /// <summary>Once a frame (StateView3D, after the camera's projection): fades toward the current frame's cap.</summary>
        internal static void Tick(Viewport.Frame frame, float deltaTime)
        {
            if (_instance == null)
            {
                if (!frame.Capped) return;
                var shader = Resources.Load<Shader>("CutsceneCap");
                if (shader == null) return;
                _instance = new CutsceneCap(CoreUtils.CreateEngineMaterial(shader));
            }
            var c = _instance;
            float target = frame.Capped ? 1 : 0;
            if (frame.Capped) c._capWidth = frame.CapWidth;
            c._shown = Mathf.MoveTowards(c._shown, target, deltaTime / 0.25f);
            bool want = c._shown > 0.001f && c._capWidth < 0.999f;
            if (want != c._registered)
            {
                if (want) Looks.LookPasses.Add(c); else Looks.LookPasses.Remove(c);
                c._registered = want;
            }
        }

        /// <summary>For the checks: the cap's strips are drawn this frame, and how strongly (0..1).</summary>
        internal static float Shown => _instance is { _registered: true } c ? c._shown : 0;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material = null!;
            public Vector4 Bounds;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.camera != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var source = resources.activeColorTexture;
            var desc = graph.GetTextureDesc(source);
            desc.name = "FFXU cutscene cap";
            desc.clearBuffer = false;
            desc.msaaSamples = MSAASamples.None;
            var destination = graph.CreateTexture(desc);
            float half = _capWidth / 2;
            using (var builder = graph.AddRasterRenderPass<PassData>("FFXU cutscene cap", out var data))
            {
                data.Source = source;
                data.Material = _material;
                // (left edge, right edge) of the capped picture in UV, the strength, the texel width
                data.Bounds = new Vector4(0.5f - half, 0.5f + half, _shown, 1f / Mathf.Max(1, desc.width));
                builder.UseTexture(source);
                builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                {
                    d.Material.SetVector(BoundsId, d.Bounds);
                    Blitter.BlitTexture(ctx.cmd, d.Source, new Vector4(1, 1, 0, 0), d.Material, 0);
                });
            }
            resources.cameraColor = destination;
        }
    }
}
