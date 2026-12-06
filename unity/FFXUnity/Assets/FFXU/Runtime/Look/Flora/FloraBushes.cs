#nullable enable
// FFXU (lane R9, flora): fuller 3D bushes and ferns anchored around the game's own ground-level bush & fern cards.
// Uses procedural alpha-cut botanical leaf-sprig & pinnate-fern textures (FloraTextures.Atlas), darker inner core AO,
// and plant-size-matched wind sway. Filtered by the walk mesh so bushes never float inside tall tree/palm crowns.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraBushes : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Anchor
        {
            public Vector3 Position;
            public float Seed;
            public Vector3 Scale; // xz width, y height, stiffness
            public float Kind;    // 0 = leafy bush volume, 1 = full 3D fern
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        private static readonly int AnchorsId = Shader.PropertyToID("_FloraBushes");
        private static readonly int BaseId = Shader.PropertyToID("_InstanceBase");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int AtlasId = Shader.PropertyToID("_FloraAtlas");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");

        private readonly Material? _material;
        private readonly Mesh _bushMesh, _fernMesh;
        private bool _atlasBound;
        private GraphicsBuffer? _buffer;
        private readonly MaterialPropertyBlock _bushBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _fernBlock = new MaterialPropertyBlock();
        private int _bushStart, _bushCount, _fernStart, _fernCount;

        public int BushCount => _bushCount;
        public int FernCount => _fernCount;
        public int Total => _bushCount + _fernCount;
        public float MaxDistance { get; set; } = 420f;
        public int MaxAnchors { get; set; } = 2400;

        public FloraBushes()
        {
            var shader = Resources.Load<Shader>("FloraBush");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
            {
                _material = new Material(shader) { name = "FloraBush", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (QualitySettings.antiAliasing > 1) _material.SetFloat(AlphaToMaskId, 1f);
            }
            _bushMesh = BushClusterMesh();
            _fernMesh = FullFernMesh();
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(AtlasId, FloraTextures.Atlas);
            _atlasBound = true;
        }

        public void Build(IReadOnlyList<FoliageRules.PlantIsland> islands, bool highQuality, Func<Vector3, bool>? onGround = null)
        {
            Clear();
            if (islands == null || islands.Count == 0) return;

            var bushes = new List<Anchor>();
            var ferns = new List<Anchor>();
            int limit = highQuality ? MaxAnchors : MaxAnchors / 2;
            var seen = new HashSet<(int, int, int)>();
            for (int i = 0; i < islands.Count && bushes.Count + ferns.Count < limit; i++)
            {
                var isl = islands[i];
                if (isl.UnderWater) continue;
                float hM = isl.HeightWorld * .1f, wM = isl.WidthWorld * .1f;
                // ground-level bushes and ferns only (0.4 m .. 4.2 m tall); reject mid-air palm crowns & tree canopies
                if (hM < .40f || hM > 4.2f || wM < .28f || wM > 5.8f) continue;
                if (onGround != null && !onGround(isl.Anchor)) continue;
                var cell = (Mathf.RoundToInt(isl.Anchor.x * .08f), Mathf.RoundToInt(isl.Anchor.y * .08f), Mathf.RoundToInt(isl.Anchor.z * .08f));
                if (!seen.Add(cell)) continue;
                bool isFern = isl.Kind == FoliageKind.Grass || (hM < 1.8f && isl.Triangles <= 16);
                float rad = Mathf.Clamp(isl.WidthWorld * .30f, 2.0f, 9.5f);
                float h = Mathf.Clamp(isl.HeightWorld * .55f, 2.2f, 10.0f);
                float stiff = Mathf.Clamp(hM * .14f, .12f, .46f);
                var a = new Anchor
                {
                    Position = isl.Anchor,
                    Seed = isl.Seed,
                    Scale = new Vector3(rad, h, stiff),
                    Kind = isFern ? 1f : 0f,
                    Colour = isl.Colour,
                };
                if (isFern) ferns.Add(a); else bushes.Add(a);
            }

            var all = new List<Anchor>(bushes.Count + ferns.Count);
            _bushStart = 0; _bushCount = bushes.Count;
            all.AddRange(bushes);
            _fernStart = all.Count; _fernCount = ferns.Count;
            all.AddRange(ferns);
            if (all.Count > 0 && _material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, all.Count, Stride) { name = "FloraBushes" };
                _buffer.SetData(all);
            }
        }

        internal sealed class BuiltData
        {
            public readonly List<Anchor> AllAnchors = new List<Anchor>();
            public int BushStart, BushCount, FernStart, FernCount;
        }

        /// <summary>Lane B83: thread-safe worker computation of bush &amp; fern anchors.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<FoliageRules.PlantIsland> islands, bool highQuality, int maxAnchors, Func<Vector3, bool>? onGround = null)
        {
            var result = new BuiltData();
            if (islands == null || islands.Count == 0) return result;
            var bushes = new List<Anchor>();
            var ferns = new List<Anchor>();
            int limit = highQuality ? maxAnchors : maxAnchors / 2;
            var seen = new HashSet<(int, int, int)>();
            for (int i = 0; i < islands.Count && bushes.Count + ferns.Count < limit; i++)
            {
                var isl = islands[i];
                if (isl.UnderWater) continue;
                float hM = isl.HeightWorld * .1f, wM = isl.WidthWorld * .1f;
                if (hM < .40f || hM > 4.2f || wM < .28f || wM > 5.8f) continue;
                if (onGround != null && !onGround(isl.Anchor)) continue;
                var cell = (Mathf.RoundToInt(isl.Anchor.x * .08f), Mathf.RoundToInt(isl.Anchor.y * .08f), Mathf.RoundToInt(isl.Anchor.z * .08f));
                if (!seen.Add(cell)) continue;
                bool isFern = isl.Kind == FoliageKind.Grass || (hM < 1.8f && isl.Triangles <= 16);
                float rad = Mathf.Clamp(isl.WidthWorld * .30f, 2.0f, 9.5f);
                float h = Mathf.Clamp(isl.HeightWorld * .55f, 2.2f, 10.0f);
                float stiff = Mathf.Clamp(hM * .14f, .12f, .46f);
                var a = new Anchor
                {
                    Position = isl.Anchor,
                    Seed = isl.Seed,
                    Scale = new Vector3(rad, h, stiff),
                    Kind = isFern ? 1f : 0f,
                    Colour = isl.Colour,
                };
                if (isFern) ferns.Add(a); else bushes.Add(a);
            }
            result.BushStart = 0; result.BushCount = bushes.Count;
            result.AllAnchors.AddRange(bushes);
            result.FernStart = result.AllAnchors.Count; result.FernCount = ferns.Count;
            result.AllAnchors.AddRange(ferns);
            return result;
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed bush anchors.</summary>
        internal void ApplyData(BuiltData? data)
        {
            Clear();
            if (data == null || data.AllAnchors.Count == 0) return;
            _bushStart = data.BushStart; _bushCount = data.BushCount;
            _fernStart = data.FernStart; _fernCount = data.FernCount;
            if (_material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllAnchors.Count, Stride) { name = "FloraBushes" };
                _buffer.SetData(data.AllAnchors);
            }
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_buffer == null || _material == null || Total == 0) return;
            if (_bushCount > 0)
            {
                _bushBlock.SetBuffer(AnchorsId, _buffer);
                _bushBlock.SetInteger(BaseId, _bushStart);
                _bushBlock.SetFloat(MaxDistId, Mathf.Max(MaxDistance, 1f));
                pass.Add(_bushMesh, _material, _bushCount, _bushBlock);
            }
            if (_fernCount > 0)
            {
                _fernBlock.SetBuffer(AnchorsId, _buffer);
                _fernBlock.SetInteger(BaseId, _fernStart);
                _fernBlock.SetFloat(MaxDistId, Mathf.Max(MaxDistance, 1f));
                pass.Add(_fernMesh, _material, _fernCount, _fernBlock);
            }
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _bushCount = _fernCount = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_bushMesh != null) CoreUtils.Destroy(_bushMesh);
            if (_fernMesh != null) CoreUtils.Destroy(_fernMesh);
        }

        /// <summary>
        /// Volumetric leafy bush: 12 crossed, curved botanical leaf-sprig cards mapped to Quadrant 0 of
        /// <see cref="FloraTextures.Atlas"/> (UV 0..0.5, 0..0.5), with darker inner core AO in vertex colour g.
        /// </summary>
        internal static Mesh BushClusterMesh()
        {
            const int sprigs = 12;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int s = 0; s < sprigs; s++)
            {
                float tier = (s + .5f) / sprigs;
                float phi = s * 2.399963f;
                float r = Mathf.Lerp(.18f, .78f, Mathf.Sqrt(tier));
                float yBase = Mathf.Lerp(.04f, .42f, tier);
                Vector3 dir = new Vector3(Mathf.Cos(phi), 0f, Mathf.Sin(phi));
                Vector3 right = new Vector3(-dir.z, 0f, dir.x);
                float len = Mathf.Lerp(.78f, 1.08f, (s * 7 % 5) / 4f);
                float hw = len * .52f;
                float tiltY = Mathf.Lerp(.78f, .34f, tier);
                Vector3 p0 = dir * (r * .25f) + Vector3.up * yBase;
                Vector3 p1 = p0 + dir * (len * .52f) + Vector3.up * (len * tiltY * .62f);
                Vector3 p2 = p0 + dir * len + Vector3.up * (len * tiltY * .92f);
                Vector3 n = (dir * .42f + Vector3.up * .88f).normalized;
                int b = verts.Count;
                // curved 2-segment quad card for natural organic volume
                verts.Add(p0 - right * (hw * .75f)); verts.Add(p0 + right * (hw * .75f));
                verts.Add(p1 - right * hw + Vector3.up * .06f); verts.Add(p1 + right * hw + Vector3.up * .06f);
                verts.Add(p2 - right * (hw * .82f) - Vector3.up * .05f); verts.Add(p2 + right * (hw * .82f) - Vector3.up * .05f);
                for (int k = 0; k < 6; k++) norms.Add(n);
                uvs.Add(new Vector2(.01f, .01f)); uvs.Add(new Vector2(.49f, .01f));
                uvs.Add(new Vector2(.01f, .25f)); uvs.Add(new Vector2(.49f, .25f));
                uvs.Add(new Vector2(.01f, .49f)); uvs.Add(new Vector2(.49f, .49f));
                float ao0 = Mathf.Lerp(.42f, .68f, tier);
                float ao1 = Mathf.Lerp(.72f, .96f, tier);
                float ao2 = Mathf.Lerp(.92f, 1.12f, tier);
                cols.Add(new Color(Mathf.Clamp01(yBase * .5f), ao0, 0f, 1f)); cols.Add(new Color(Mathf.Clamp01(yBase * .5f), ao0, 0f, 1f));
                cols.Add(new Color(Mathf.Clamp01(yBase + .4f), ao1, 0f, 1f)); cols.Add(new Color(Mathf.Clamp01(yBase + .4f), ao1, 0f, 1f));
                cols.Add(new Color(1f, ao2, 0f, 1f)); cols.Add(new Color(1f, ao2, 0f, 1f));
                idx.Add(b); idx.Add(b + 2); idx.Add(b + 1); idx.Add(b + 1); idx.Add(b + 2); idx.Add(b + 3);
                idx.Add(b + 2); idx.Add(b + 4); idx.Add(b + 3); idx.Add(b + 3); idx.Add(b + 4); idx.Add(b + 5);
            }
            var mesh = new Mesh { name = "FloraBushCluster", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>
        /// Full 3D tropical fern: 8 arching curved frond strips mapped to Quadrant 1 of <see cref="FloraTextures.Atlas"/>
        /// (pinnate fern frond, UV 0.5..1.0, 0..0.5).
        /// </summary>
        internal static Mesh FullFernMesh()
        {
            const int fronds = 8;
            float[] tPos = { 0f, .28f, .58f, .84f, 1f };
            float[] archY = { 0f, .48f, .84f, .96f, .80f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int f = 0; f < fronds; f++)
            {
                float ang = f * (Mathf.PI * 2f / fronds) + (f % 2) * .20f;
                float rScale = (f % 2 == 0) ? 1.05f : .80f;
                float yScale = (f % 2 == 0) ? .96f : 1.12f;
                float hw = .42f * rScale;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                int bv = verts.Count;
                for (int s = 0; s < tPos.Length; s++)
                {
                    float t = tPos[s];
                    Vector3 mid = fwd * (t * rScale) + Vector3.up * (archY[s] * yScale);
                    float ao = Mathf.Lerp(.48f, 1.08f, t);
                    verts.Add(mid - right * hw + Vector3.up * .04f);
                    verts.Add(mid + right * hw + Vector3.up * .04f);
                    norms.Add((Vector3.up - right * .25f).normalized);
                    norms.Add((Vector3.up + right * .25f).normalized);
                    uvs.Add(new Vector2(.51f, Mathf.Lerp(.01f, .49f, t)));
                    uvs.Add(new Vector2(.99f, Mathf.Lerp(.01f, .49f, t)));
                    cols.Add(new Color(t, ao, 1f, 1f));
                    cols.Add(new Color(t, ao, 1f, 1f));
                }
                for (int s = 0; s < tPos.Length - 1; s++)
                {
                    int a = bv + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
            }
            var mesh = new Mesh { name = "FloraFullFern", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
