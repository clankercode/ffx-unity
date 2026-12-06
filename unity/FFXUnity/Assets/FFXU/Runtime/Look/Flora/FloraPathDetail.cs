#nullable enable
// FFXU (lane R12, kilika-woods): manages runtime normal/height map baking and material copies for paved and
// overgrown pathways. Swaps recognised path materials to FFXU/Flora/PathMap when Path detail is enabled, and
// stores CPU-side PathReliefMap data per paving material for joint-plant placement.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraPathDetail : IDisposable
    {
        internal sealed class PathSurface
        {
            public Material Classic = null!;
            public Material PathMat = null!;
            public PathKind Kind;
            public RenderTexture? ReliefRt;
            public Texture? LastSourceTex;
            public PathReliefMap? ReliefMap;
            public int Triangles;
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int ReliefId = Shader.PropertyToID("_PathRelief");
        private static readonly int ReliefScaleId = Shader.PropertyToID("_PathReliefScale");
        private static readonly int PathParamsId = Shader.PropertyToID("_FloraPathParams");

        private readonly Shader? _pathShader;
        private readonly Material? _bakeMaterial;
        private readonly Dictionary<Material, PathSurface> _surfaces = new Dictionary<Material, PathSurface>();
        private RenderTexture? _bakeTemp;

        public int MaterialCount => _surfaces.Count;
        public int PavedStoneCount { get; private set; }
        public int OvergrownPathCount { get; private set; }
        public double BakeMs { get; private set; }

        public bool Supported => _pathShader != null && _pathShader.isSupported;

        public FloraPathDetail()
        {
            _pathShader = Resources.Load<Shader>("FloraPathMap");
            var bakeShader = Resources.Load<Shader>("PathReliefBake");
            if (bakeShader != null && bakeShader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                _bakeMaterial = new Material(bakeShader) { name = "PathReliefBake", hideFlags = HideFlags.HideAndDontSave };
                // Warm up the 2-pass bake pipeline once at startup so the first room load avoids a Vulkan compile hitch
                var warmRt = BakeRelief(Texture2D.linearGrayTexture, 16);
                if (warmRt != null) { warmRt.Release(); CoreUtils.Destroy(warmRt); }
                if (_bakeTemp != null) { _bakeTemp.Release(); CoreUtils.Destroy(_bakeTemp); _bakeTemp = null; }
            }
        }

        public IReadOnlyDictionary<Material, PathSurface> Surfaces => _surfaces;

        /// <summary>
        /// Creates a path-relief material copy for <paramref name="classic"/>, bakes its normal/height/joint RT on the
        /// GPU, and stores the CPU relief map derived from the 64x64 probe texels.
        /// </summary>
        public PathSurface? GetOrCreate(Material classic, PathKind kind, Color32[]? probeTexels, int probeSize, int triangles)
        {
            PathReliefMap? reliefMap = probeTexels != null && probeSize >= 8 ? PathRelief.Analyze(probeTexels, probeSize) : null;
            return GetOrCreate(classic, kind, reliefMap, triangles);
        }

        /// <summary>
        /// Lane B83/R12: creates a path-relief material copy using a <see cref="PathReliefMap"/> precomputed on the
        /// foliage worker thread so main-thread setup only runs the lightweight GPU relief blit.
        /// </summary>
        public PathSurface? GetOrCreate(Material classic, PathKind kind, PathReliefMap? reliefMap, int triangles)
        {
            if (_pathShader == null || kind == PathKind.None) return null;
            if (_surfaces.TryGetValue(classic, out var existing)) return existing;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var copy = new Material(_pathShader) { name = classic.name + " (path)", hideFlags = HideFlags.DontSave };
            copy.CopyPropertiesFromMaterial(classic);
            copy.shaderKeywords = classic.shaderKeywords;
            copy.renderQueue = classic.renderQueue;
            copy.SetShaderPassEnabled("ShadowCaster", classic.GetShaderPassEnabled("ShadowCaster"));

            // Paved stone gets strong crisp bevels + parallax + crevice AO; overgrown trails get gentler organic relief
            var scale = kind == PathKind.PavedStone
                ? new Vector4(1.45f, .012f, .28f, .12f)
                : new Vector4(.95f, .006f, .18f, .04f);
            copy.SetVector(ReliefScaleId, scale);

            var srcTex = classic.HasProperty(TexId) ? classic.GetTexture(TexId) : null;
            var rt = BakeRelief(srcTex);
            copy.SetTexture(ReliefId, rt != null ? (Texture)rt : Texture2D.linearGrayTexture);

            var surface = new PathSurface
            {
                Classic = classic,
                PathMat = copy,
                Kind = kind,
                ReliefRt = rt,
                LastSourceTex = srcTex,
                ReliefMap = reliefMap,
                Triangles = triangles,
            };
            _surfaces[classic] = surface;
            if (kind == PathKind.PavedStone) PavedStoneCount++;
            else OvergrownPathCount++;
            BakeMs += sw.Elapsed.TotalMilliseconds;
            return surface;
        }

        /// <summary>Updates path materials if the game's texture animation changed <c>_Tex</c>.</summary>
        public void FollowTextures()
        {
            foreach (var kv in _surfaces)
            {
                var s = kv.Value;
                if (s.Classic == null || s.PathMat == null) continue;
                var t = s.Classic.HasProperty(TexId) ? s.Classic.GetTexture(TexId) : null;
                if (s.PathMat.GetTexture(TexId) != t)
                {
                    s.PathMat.SetTexture(TexId, t);
                    if (t != s.LastSourceTex)
                    {
                        s.LastSourceTex = t;
                        if (s.ReliefRt != null) { s.ReliefRt.Release(); CoreUtils.Destroy(s.ReliefRt); }
                        s.ReliefRt = BakeRelief(t);
                        s.PathMat.SetTexture(ReliefId, s.ReliefRt != null ? (Texture)s.ReliefRt : Texture2D.linearGrayTexture);
                    }
                }
            }
        }

        public void UpdateGlobals(bool enabled)
        {
            Shader.SetGlobalVector(PathParamsId, new Vector4(enabled ? 1f : 0f, 0f, 0f, 0f));
        }

        private RenderTexture? BakeRelief(Texture? src, int forcedSize = 0)
        {
            if (src == null || _bakeMaterial == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;
            int size;
            if (forcedSize > 0)
            {
                size = forcedSize;
            }
            else
            {
                size = Mathf.Clamp(Mathf.Max(src.width, src.height), 128, 512);
                // Round to power-of-two mip-friendly size (128, 256, or 512)
                size = size >= 384 ? 512 : (size >= 192 ? 256 : 128);
            }
            if (_bakeTemp == null || _bakeTemp.width != size)
            {
                if (_bakeTemp != null) { _bakeTemp.Release(); CoreUtils.Destroy(_bakeTemp); }
                _bakeTemp = new RenderTexture(size, size, 0, GraphicsFormat.R8G8B8A8_UNorm)
                {
                    name = "PathReliefTemp",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                _bakeTemp.Create();
            }
            var rt = new RenderTexture(size, size, 0, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = src.name + " (path relief)",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                useMipMap = true,
                autoGenerateMips = false,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
            var prev = RenderTexture.active;
            Graphics.Blit(src, _bakeTemp, _bakeMaterial, 0);
            Graphics.Blit(_bakeTemp, rt, _bakeMaterial, 1);
            rt.GenerateMips();
            RenderTexture.active = prev;
            return rt;
        }

        public void Clear()
        {
            foreach (var s in _surfaces.Values)
            {
                if (s.PathMat != null) CoreUtils.Destroy(s.PathMat);
                if (s.ReliefRt != null) { s.ReliefRt.Release(); CoreUtils.Destroy(s.ReliefRt); }
            }
            _surfaces.Clear();
            PavedStoneCount = OvergrownPathCount = 0;
            BakeMs = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_bakeTemp != null) { _bakeTemp.Release(); CoreUtils.Destroy(_bakeTemp); _bakeTemp = null; }
            if (_bakeMaterial != null) { CoreUtils.Destroy(_bakeMaterial); }
        }
    }
}
