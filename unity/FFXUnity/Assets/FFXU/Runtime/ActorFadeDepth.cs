// FFXU (lane B249 farplane-look): what a faded character hides of itself. A character the game fades (ActorFader) was
// drawn with every surface blending: through a Farplane ghost you saw its inner layers (an arm over its torso twice,
// the body under the cloth, hair cards through the face). Before the transparent pass each faded character's
// opaque-origin fragments are drawn into a private texture that keeps the nearest eye depth per pixel (a min blend;
// the scene's depth is not touched), and the character's fade clones drop the fragments behind it: only the front
// surface blends, cards over it layer as before, and two faded characters still composite with each other (a texture
// each). Nothing runs while no character is faded, another camera's frame clears the textures (portraits and
// reflections fade as before this lane), and nothing else reads them.
#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime
{
    internal static class ActorFadeDepth
    {
        /// <summary>Faded characters with a depth of their own at once; the others fade as before this lane.</summary>
        internal const int Slots = 4;
        internal const string PassName = "FFXU_FadeDepth";
        internal static readonly int DepthId = Shader.PropertyToID("_FaderDepth"), OnId = Shader.PropertyToID("_FaderDepthOn");
        private static readonly int ClearId = Shader.PropertyToID("_FaderDepthClear");
        /// <summary>Where no fragment of the actor fell: farther than any eye depth.</summary>
        private const float Far = 1e30f;
        /// <summary>Frames a replaced texture is kept: the frames already handed to the render thread still read it.</summary>
        private const int RetireFrames = 4;

        /// <summary>One draw of the pre-pass: a fade clone's depth pass over one of its renderer's submeshes.</summary>
        internal readonly struct Draw
        {
            public readonly Renderer Renderer;
            public readonly Material Material;
            public readonly int Submesh, Pass;
            public Draw(Renderer renderer, Material material, int submesh, int pass)
            { Renderer = renderer; Material = material; Submesh = submesh; Pass = pass; }
        }

        private sealed class Slot
        {
            public bool Taken;
            public Draw[]? Draws;
            public RenderTexture? Texture;
            public RTHandle? Handle;
        }

        private sealed class Data { public Draw[]? Draws; public RTHandle? Target; }

        private static readonly Slot[] _slots = MakeSlots();
        private static readonly List<(RenderTexture Texture, RTHandle Handle, int Frames)> _retired = new();
        private static readonly DepthPass _depthPass = new();
        private static readonly ClearPass _clearPass = new();
        private static Material? _clear;
        private static bool _hooked;
        private static int _noteWidth, _noteHeight;
        /// <summary>Slots taken (faded characters drawing a depth).</summary>
        internal static int Active { get; private set; }
        /// <summary>Changes whenever a texture was made anew; a fader binds its clones' texture then.</summary>
        internal static int Version { get; private set; }
        internal static bool Hooked => _hooked;
        /// <summary>EditMode test override for devices without R32F blend (e.g. -nographics null device); null in players.</summary>
        internal static bool? SupportedForTest;
        /// <summary>The depth needs the min blend on an R32F target: where the device cannot (the Editor's null device
        /// too), a faded character takes no depth and draws as it did.</summary>
        internal static bool Supported => SupportedForTest ?? (SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Render)
            && SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Blend));
        /// <summary>How many faded characters found every slot taken (they fade as before this lane).</summary>
        internal static int Refused { get; private set; }
        /// <summary>The dev probe's A/B: while set, the pass only clears (nothing of the actor is "in front").</summary>
        internal static bool Suspend;

        /// <summary>Review (B249): the look reads the faded characters' depth (Remastered); Classic draws every layer of a
        /// faded model as the game does, so the pre-pass is not drawn and the clones' gate stays off.</summary>
        internal static bool ReadsDepth => !Looks.LiveLook.Classic;

        private static Slot[] MakeSlots()
        {
            var slots = new Slot[Slots];
            for (int i = 0; i < slots.Length; i++) slots[i] = new Slot();
            return slots;
        }

        /// <summary>
        /// Main thread: takes a slot for a faded character whose pre-pass draws <paramref name="draws"/>, or -1 when
        /// every slot is taken or the depth cannot be drawn here. The array is published as it is and never changed.
        /// </summary>
        internal static int Take(Draw[] draws)
        {
            // the dev escape hatch (--no-fade-depth): the look before this lane
            if (!Supported || GameSettings.Arg("no-fade-depth") != null || !EnsureClear()) return -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Taken) continue;
                _slots[i].Taken = true;
                _slots[i].Draws = draws;
                Active++;
                if (!_hooked) { _hooked = true; RenderPipelineManager.beginCameraRendering += Enqueue; }
                return i;
            }
            Refused++;
            return -1;
        }

        internal static void Release(int slot)
        {
            if ((uint)slot >= _slots.Length || !_slots[slot].Taken) return;
            _slots[slot].Taken = false;
            _slots[slot].Draws = null;
            Active--;
            if (Active == 0 && _hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= Enqueue; }
        }

        /// <summary>
        /// Lane B372: updates the pre-pass draw material for <paramref name="renderer"/>/<paramref name="submesh"/>
        /// when <see cref="SkinMirrorCull"/> flips or restores culling on a fading mirrored actor. Publishes a new
        /// immutable array only when the material reference actually changes (zero steady-state allocations).
        /// </summary>
        internal static void SetMaterial(int slot, Renderer renderer, int submesh, Material material)
        {
            if ((uint)slot >= _slots.Length || !_slots[slot].Taken) return;
            var draws = _slots[slot].Draws;
            if (draws == null) return;
            int hit = -1;
            for (int i = 0; i < draws.Length; i++)
            {
                if (ReferenceEquals(draws[i].Renderer, renderer) && draws[i].Submesh == submesh)
                {
                    if (ReferenceEquals(draws[i].Material, material)) return;
                    hit = i;
                    break;
                }
            }
            if (hit < 0) return;
            int pass = material.FindPass(PassName);
            if (pass < 0) return;
            var next = new Draw[draws.Length];
            System.Array.Copy(draws, next, draws.Length);
            next[hit] = new Draw(renderer, material, submesh, pass);
            _slots[slot].Draws = next;
        }

        internal static RenderTexture Texture(int slot) => _slots[slot].Texture!;

        private static bool EnsureClear()
        {
            if (_clear != null) return true;
            var shader = Shader.Find("FFXU/ActorFadeDepthClear");
            if (shader == null) return false;
            _clear = new Material(shader) { name = "FFXU actor fade depth clear", hideFlags = HideFlags.HideAndDontSave };
            _clear.SetFloat(ClearId, Far);
            return true;
        }

        /// <summary>Lane B262: full-resolution depth target matching the colour target (half-res left dark silhouette specks).</summary>
        internal static Vector2Int TargetSize(int width, int height)
            => new Vector2Int(Mathf.Max(1, width), Mathf.Max(1, height));

        /// <summary>Lane B262: the pre-pass only draws when its texture matches the frame's colour target 1:1.</summary>
        internal static bool SizeMatches(int texWidth, int texHeight, int colorWidth, int colorHeight)
            => texWidth == colorWidth && texHeight == colorHeight;

        /// <summary>
        /// Main thread, each frame a character fades: the slots' textures at full frame size (pixel-for-pixel with the
        /// forward pass so silhouette edges never sample a neighbouring texel). A replaced texture is released later.
        /// </summary>
        internal static void Prepare() => Prepare(StateView3D.ClassicCamera);

        internal static void Prepare(Camera? camera)
        {
            for (int i = _retired.Count - 1; i >= 0; i--)
            {
                var r = _retired[i];
                if (--r.Frames > 0) { _retired[i] = r; continue; }
                r.Handle.Release();
                r.Texture.Release();
                CoreUtils.Destroy(r.Texture);
                _retired.RemoveAt(i);
            }
            if (camera == null) return;
            int width = _noteWidth, height = _noteHeight;
            if (width <= 0 || height <= 0)
            {
                float scale = UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.renderScale : 1f;
                width = camera.pixelWidth;
                height = camera.pixelHeight;
                width = Mathf.Max(1, Mathf.RoundToInt(width * scale));
                height = Mathf.Max(1, Mathf.RoundToInt(height * scale));
            }
            var targetSize = TargetSize(width, height);
            width = targetSize.x;
            height = targetSize.y;
            for (int i = 0; i < _slots.Length; i++)
            {
                var slot = _slots[i];
                if (!slot.Taken) continue;
                var texture = slot.Texture;
                if (texture != null && texture.IsCreated() && texture.width == width && texture.height == height) continue;
                if (slot.Handle != null && texture != null) _retired.Add((texture, slot.Handle, RetireFrames));
                texture = new RenderTexture(width, height, 0, GraphicsFormat.R32_SFloat)
                {
                    name = "FFXU actor fade depth " + i,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                slot.Texture = null;
                slot.Handle = null;
                if (texture.Create())
                {
                    slot.Texture = texture;
                    slot.Handle = RTHandles.Alloc(texture);
                }
                else CoreUtils.Destroy(texture);
                Version++;
            }
        }

        /// <summary>The render thread: the size the frame's colour target really has (the next Prepare sizes by it).</summary>
        private static void NoteSize(int width, int height)
        {
            if (width > 0 && height > 0) { _noteWidth = width; _noteHeight = height; }
        }

        internal static int RetiredCountForTest => _retired.Count;
        internal static Draw[]? DrawsForTest(int slot) => (uint)slot < _slots.Length && _slots[slot].Taken ? _slots[slot].Draws : null;
        internal static void NoteSizeForTest(int width, int height) => NoteSize(width, height);
        internal static void ResetForTest()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Taken) Release(i);
                _slots[i].Handle?.Release();
                _slots[i].Handle = null;
                if (_slots[i].Texture != null)
                {
                    _slots[i].Texture!.Release();
                    CoreUtils.Destroy(_slots[i].Texture);
                    _slots[i].Texture = null;
                }
            }
            for (int i = _retired.Count - 1; i >= 0; i--)
            {
                _retired[i].Handle.Release();
                _retired[i].Texture.Release();
                CoreUtils.Destroy(_retired[i].Texture);
            }
            _retired.Clear();
            _noteWidth = 0;
            _noteHeight = 0;
            SupportedForTest = null;
            Suspend = false;
        }

        // The world camera draws the depths before its transparent pass; any other camera's frame (portraits,
        // reflections) clears them first, so its fade clones drop nothing.
        private static void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            // review (B249): Classic reads no depth (ActorFader keeps its clones' gate off there): no pass to draw
            if (!_hooked || !ReadsDepth) return;
            var data = camera != null ? camera.GetUniversalAdditionalCameraData() : null;
            var renderer = data != null ? data.scriptableRenderer : null;
            if (renderer != null) renderer.EnqueuePass(camera == StateView3D.ClassicCamera ? _depthPass : _clearPass);
        }

        private static void DrawDepths(RasterCommandBuffer cmd, Data p)
        {
            if (_clear == null || p.Draws == null) return;
            cmd.DrawProcedural(Matrix4x4.identity, _clear, 0, MeshTopology.Triangles, 3, 1);
            if (Suspend) return;
            var draws = p.Draws;
            for (int i = 0; i < draws.Length; i++)
            {
                var d = draws[i];
                var renderer = d.Renderer;
                if (renderer == null || d.Submesh >= renderer.sharedMaterials.Length) continue;
                cmd.DrawRenderer(renderer, d.Material, d.Submesh, d.Pass);
            }
        }

        private static void Clear(RasterCommandBuffer cmd)
        {
            if (_clear == null) return;
            cmd.DrawProcedural(Matrix4x4.identity, _clear, 0, MeshTopology.Triangles, 3, 1);
        }

        private static IEnumerable<RTHandle> Targets()
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Taken && _slots[i].Handle != null) yield return _slots[i].Handle!;
        }

        private sealed class DepthPass : ScriptableRenderPass
        {
            internal DepthPass() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                if (!resources.activeColorTexture.IsValid()) return;
                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                NoteSize(desc.width, desc.height);
                for (int i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    if (!slot.Taken || slot.Draws == null || slot.Handle == null || slot.Texture == null) continue;
                    if (!SizeMatches(slot.Texture.width, slot.Texture.height, desc.width, desc.height))
                    {
                        using var clearBuilder = graph.AddRasterRenderPass<Data>("FFXU actor fade depth clear", out _);
                        clearBuilder.SetRenderAttachment(graph.ImportTexture(slot.Handle), 0, AccessFlags.Write);
                        clearBuilder.AllowPassCulling(false);
                        clearBuilder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => Clear(ctx.cmd));
                        continue;
                    }
                    using var builder = graph.AddRasterRenderPass<Data>("FFXU actor fade depth", out var pass);
                    pass.Draws = slot.Draws;
                    builder.SetRenderAttachment(graph.ImportTexture(slot.Handle), 0, AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => DrawDepths(ctx.cmd, p));
                }
            }
        }

        private sealed class ClearPass : ScriptableRenderPass
        {
            internal ClearPass() { renderPassEvent = RenderPassEvent.BeforeRenderingPrePasses; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                foreach (var target in Targets())
                {
                    using var builder = graph.AddRasterRenderPass<Data>("FFXU actor fade depth clear", out _);
                    builder.SetRenderAttachment(graph.ImportTexture(target), 0, AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => Clear(ctx.cmd));
                }
            }
        }
    }
}
