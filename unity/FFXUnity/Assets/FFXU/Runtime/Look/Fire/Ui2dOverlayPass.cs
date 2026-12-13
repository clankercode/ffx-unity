// FFXU (lane B59, intro-fire): renders Pass::Ui2d (PhyreScene_DrawUI2DVFX) overlays (opening black cover and
// title-card credits) after EffectRenderPasses.ScreenPass, registered via LookPasses only while active.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class Ui2dOverlay : IDisposable
    {
        private const float DesignHalfWidth = 960f;
        private const float DesignHalfHeight = 540f;
        private const float DesignAspect = DesignHalfWidth / DesignHalfHeight;
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        private static readonly int ProjId = Shader.PropertyToID("_Ui2dProj");

        private readonly Shader? _shader;
        private readonly Mesh _mesh;
        private readonly Pass _pass;
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly Dictionary<string, (Task<TextureResult?>? Work, int Attempts, uint Retry)> _loads =
            new Dictionary<string, (Task<TextureResult?>?, int, uint)>(StringComparer.Ordinal);
        private readonly Dictionary<(string Texture, EffectDrawView.Look State, bool FallbackBlack), Material> _materials =
            new Dictionary<(string, EffectDrawView.Look, bool), Material>();
        private readonly List<(Material Material, int First, int Count, MeshTopology Topology)> _parts =
            new List<(Material, int, int, MeshTopology)>(16);

        private int[] _indices = new int[2048];
        private Vector3[] _positions = new Vector3[1024];
        private Color[] _colours = new Color[1024];
        private Vector2[] _uvs = new Vector2[1024];
        private int _builtRevision = -1;
        private bool _pending;

        internal bool HasDraws => _parts.Count > 0;
        internal int FramesDrawn { get; private set; }
        internal ScriptableRenderPass RenderPass => _pass;

        internal Ui2dOverlay()
        {
            _shader = Resources.Load<Shader>("FfxuUi2dOverlay");
            _mesh = new Mesh { name = "FFX UI2D VFX" };
            _mesh.MarkDynamic();
            _pass = new Pass(this);
        }

        internal void Sync(EffectDrawView.Frame frame, int revision, TextureFetcher? fetch)
        {
            if (_shader == null)
            {
                _parts.Clear();
                return;
            }
            if (!ScreenFadeView.HasPassUi2d(frame))
            {
                _parts.Clear();
                _builtRevision = revision;
                _pending = false;
                return;
            }
            if (revision == _builtRevision && !_pending) return;
            _builtRevision = revision;
            Build(frame, fetch);
        }

        private void Build(EffectDrawView.Frame frame, TextureFetcher? fetch)
        {
            _parts.Clear();
            _pending = false;
            int used = 0;
            int totalVertices = frame.VertexCount;
            EffectDrawView.Grow(ref _indices, Math.Max(frame.IndexCount, 64));

            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int stride = d.LineList ? 2 : 3;
                var topology = d.LineList ? MeshTopology.Lines : MeshTopology.Triangles;
                if (d.Pass != ScreenFadeView.PassUi2d || d.VisibleVertices == 0 || d.IndexCount < stride) continue;
                var state = EffectDrawView.LookOf(d, frame.Blends);
                if (state.Mask == 0) continue;

                int first = used;
                used = EffectDrawView.AppendPrimitives(frame, d, _indices, used, state.Textured);
                if (used == first) continue;

                string textureKey = state.Textured ? d.Texture : "";
                if (state.Textured && (textureKey.Length == 0 || textureKey == "NoTexture"))
                {
                    used = first;
                    continue;
                }

                bool fallbackBlack = false;
                var material = MaterialFor(textureKey, state, frame.Update, fetch, ScreenFadeView.IsFullScreenBlackCover(frame, d), out fallbackBlack);
                if (material == null)
                {
                    used = first;
                    continue;
                }

                int last = _parts.Count - 1;
                if (last >= 0 && _parts[last].Material == material && _parts[last].Topology == topology)
                {
                    var p = _parts[last];
                    _parts[last] = (material, p.First, used - p.First, topology);
                }
                else
                {
                    _parts.Add((material, first, used - first, topology));
                }
            }

            if (used == 0 || totalVertices == 0)
            {
                _parts.Clear();
                return;
            }

            EffectDrawView.Grow(ref _positions, totalVertices);
            EffectDrawView.Grow(ref _colours, totalVertices);
            EffectDrawView.Grow(ref _uvs, totalVertices);
            for (int i = 0; i < totalVertices; i++)
            {
                var p = frame.Positions[i];
                _positions[i] = EffectDrawView.ValidPoint(p) ? p : Vector3.zero;
                _colours[i] = frame.Colours[i];
                _uvs[i] = frame.Uvs[i];
            }

            _mesh.Clear(true);
            _mesh.SetVertices(_positions, 0, totalVertices, UploadFlags);
            _mesh.SetColors(_colours, 0, totalVertices, UploadFlags);
            _mesh.SetUVs(0, _uvs, 0, totalVertices, UploadFlags);
            _mesh.indexFormat = IndexFormat.UInt32;
            _mesh.subMeshCount = _parts.Count;
            for (int i = 0; i < _parts.Count; i++)
                _mesh.SetIndices(_indices, _parts[i].First, _parts[i].Count, _parts[i].Topology, i, false);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
        }

        private Material? MaterialFor(string name, EffectDrawView.Look l, uint update, TextureFetcher? fetch, bool allowBlackFallback, out bool usedFallback)
        {
            usedFallback = false;
            Texture2D? texture = null;
            if (name.Length != 0 && !_textures.TryGetValue(name, out texture))
            {
                _loads.TryGetValue(name, out var load);
                if (load.Work != null && load.Work.IsCompleted)
                {
                    var r = load.Work.IsCompletedSuccessfully ? load.Work.Result : null;
                    if (r != null && r.width > 0 && r.height > 0 && r.Pixels.LongLength == 4L * r.width * r.height)
                    {
                        texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true)
                        {
                            name = "ui2d " + name,
                            filterMode = FilterMode.Bilinear,
                            wrapMode = TextureWrapMode.Repeat
                        };
                        texture.SetPixelData(r.Pixels, 0);
                        texture.Apply(true, true);
                        _textures.Add(name, texture);
                        _loads.Remove(name);
                    }
                    else
                    {
                        _loads[name] = load = (null, load.Attempts, update + 15);
                    }
                }
                if (texture == null)
                {
                    if (load.Work == null && load.Attempts < 3 && update >= load.Retry && fetch != null)
                    {
                        _loads[name] = (fetch.Request("runtime", name, 0), load.Attempts + 1, 0);
                        _pending = true;
                    }
                    else if (load.Work != null)
                    {
                        _pending = true;
                    }
                    // Hold the solid black cover continuously while the credits sheet finishes async decoding
                    // so there is never a single uncovered flash frame after Sg_DrawFilter ends.
                    if (!allowBlackFallback) return null;
                    texture = Texture2D.blackTexture;
                    usedFallback = true;
                }
            }

            var key = (usedFallback ? "" : name, l, usedFallback);
            if (_materials.TryGetValue(key, out var m)) return m;

            m = new Material(_shader!);
            if (texture != null) m.SetTexture("_Tex", texture);
            if (l.Textured && (name.Length != 0 || usedFallback)) m.EnableKeyword("FFX_TEXTURE");
            m.SetInt("_Form", l.Form);
            m.SetInt("_AddressU", l.U);
            m.SetInt("_AddressV", l.V);
            m.SetInt("_ColorMask", l.Mask);
            m.SetInt("_SrcBlend", (int)l.Src);
            m.SetInt("_DstBlend", (int)l.Dst);
            m.SetInt("_BlendOp", (int)l.Op);
            m.SetInt("_SrcAlpha", (int)l.SrcAlpha);
            m.SetInt("_DstAlpha", (int)l.DstAlpha);
            m.SetInt("_AlphaOp", (int)l.AlphaOp);
            return _materials[key] = m;
        }

        internal static Matrix4x4 Projection(float aspect, bool renderIntoTexture)
        {
            float a = aspect > 0.01f ? aspect : DesignAspect;
            float halfW = a >= DesignAspect ? DesignHalfHeight * a : DesignHalfWidth;
            float halfH = a >= DesignAspect ? DesignHalfHeight : DesignHalfWidth / a;
            return GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-halfW, halfW, -halfH, halfH, -10000f, 10000f), renderIntoTexture);
        }

        private void Draw(RasterCommandBuffer cmd)
        {
            FramesDrawn++;
            for (int i = 0; i < _parts.Count; i++)
                cmd.DrawMesh(_mesh, Matrix4x4.identity, _parts[i].Material, i, 0);
        }

        public void Dispose()
        {
            foreach (var m in _materials.Values) CoreUtils.Destroy(m);
            foreach (var t in _textures.Values) CoreUtils.Destroy(t);
            _materials.Clear();
            _textures.Clear();
            _loads.Clear();
            _parts.Clear();
            CoreUtils.Destroy(_mesh);
        }

        private sealed class Pass : ScriptableRenderPass
        {
            private readonly Ui2dOverlay _owner;

            internal Pass(Ui2dOverlay owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 3);
                requiresIntermediateTexture = true;
            }

            private sealed class PassData
            {
                public Ui2dOverlay Owner = null!;
                public Matrix4x4 Proj;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                if (!_owner.HasDraws) return;
                var cameraData = frameData.Get<UniversalCameraData>();
                if (cameraData.camera != StateView3D.ClassicCamera) return;
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;

                var target = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(target);
                float aspect = desc.height > 0 ? desc.width / (float)desc.height : DesignAspect;
                var proj = Projection(aspect, true);

                using var builder = graph.AddRasterRenderPass<PassData>("FFX UI2D VFX overlay", out var data);
                data.Owner = _owner;
                data.Proj = proj;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalMatrix(ProjId, d.Proj);
                    d.Owner.Draw(ctx.cmd);
                });
            }
        }
    }
}
