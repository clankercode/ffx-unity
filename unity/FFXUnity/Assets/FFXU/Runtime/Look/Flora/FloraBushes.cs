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
            public float Kind;    // 0 = leafy bush volume, 1 = full 3D fern, 2 = tall field grass clump
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>The meshes' vertices, by kind (<see cref="BushClusterMesh"/>, <see cref="FullFernMesh"/>, <see cref="TallGrassClumpMesh"/>).</summary>
        internal static readonly int[] Vertices = { 72, 80, 84 };

        /// <summary>How far a plant can be drawn from its place along any axis: its mesh's size (1.4 at scale 1, at most) and
        /// its sway, in step with <c>BushVert</c>.</summary>
        internal static float Reach(Anchor b) => 1.4f * Mathf.Max(b.Scale.x, b.Scale.y) + PlantCells.Sway
            * (b.Kind >= 1.5f ? Mathf.Clamp(b.Scale.y * .16f, .35f, 1.65f) : Mathf.Clamp(b.Scale.y * .09f, .3f, 1.35f));
        private static readonly int AnchorsId = Shader.PropertyToID("_FloraBushes");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int AtlasId = Shader.PropertyToID("_FloraAtlas");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");

        private readonly Material? _material;
        private readonly Mesh _bushMesh, _fernMesh, _grassMesh;
        private bool _atlasBound;
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;
        private readonly MaterialPropertyBlock _bushBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _fernBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _grassBlock = new MaterialPropertyBlock();
        private int _bushStart, _bushCount, _fernStart, _fernCount, _grassStart, _grassCount;

        public int BushCount => _bushCount;
        public int FernCount => _fernCount;
        public int GrassClumpCount => _grassCount;
        public int Total => _bushCount + _fernCount + _grassCount;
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
            _grassMesh = TallGrassClumpMesh();
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(AtlasId, FloraTextures.Atlas);
            _atlasBound = true;
        }

        public void Build(IReadOnlyList<FoliageRules.PlantIsland> islands, bool highQuality,
            Func<Vector3, bool>? onGround = null, Func<Vector3, float?>? groundHeight = null,
            Action<FoliageRules.PlantIsland, string, Vector3?>? onAudit = null, FloraBiome biome = FloraBiome.Forest)
        {
            ApplyData(ComputeData(islands, highQuality, MaxAnchors, onGround, groundHeight, onAudit, false, biome));
        }

        internal sealed class BuiltData
        {
            public readonly List<Anchor> AllAnchors = new List<Anchor>();
            public int BushStart, BushCount, FernStart, FernCount, GrassStart, GrassCount;
            public readonly PlantCells Cells = new PlantCells();
        }

        /// <summary>Lane B83/B100/B179: thread-safe worker computation of biome-appropriate grounded bush, fern, or tall-grass anchors.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<FoliageRules.PlantIsland> islands, bool highQuality, int maxAnchors,
            Func<Vector3, bool>? onGround = null, Func<Vector3, float?>? groundHeight = null,
            Action<FoliageRules.PlantIsland, string, Vector3?>? onAudit = null, bool allowAllKinds = false,
            FloraBiome biome = FloraBiome.Forest)
        {
            var result = new BuiltData();
            if (islands == null || islands.Count == 0) return result;
            bool allowFerns = FloraBiomeRules.AllowsFerns(biome);
            var bushes = new List<Anchor>();
            var ferns = new List<Anchor>();
            var grassClumps = new List<Anchor>();
            int limit = highQuality ? maxAnchors : maxAnchors / 2;
            var seen = new HashSet<(int, int, int)>();
            for (int i = 0; i < islands.Count && bushes.Count + ferns.Count + grassClumps.Count < limit; i++)
            {
                var isl = islands[i];
                if (isl.UnderWater) { onAudit?.Invoke(isl, "underwater", null); continue; }
                // lane B100: only green leaf/grass islands anchor 3D bushes & ferns — never palm/thatch fronds or coral
                if (!allowAllKinds && isl.Kind != FoliageKind.Leaf && isl.Kind != FoliageKind.Grass)
                { onAudit?.Invoke(isl, "kind:" + isl.Kind, null); continue; }
                float hM = isl.HeightWorld * .1f, wM = isl.WidthWorld * .1f;
                // ground-level bushes and ferns only (0.4 m .. 4.2 m tall); reject mid-air palm crowns & tree canopies
                if (hM < .40f || hM > 4.2f || wM < .28f || wM > 5.8f) { onAudit?.Invoke(isl, "size", null); continue; }
                var pos = isl.Anchor;
                if (groundHeight != null)
                {
                    var gy = groundHeight(pos);
                    if (!gy.HasValue) { onAudit?.Invoke(isl, "no-solid-ground", null); continue; }
                    pos.y = Mathf.Min(pos.y, gy.Value);
                }
                if (onGround != null && !onGround(pos)) { onAudit?.Invoke(isl, "off-walk-ground", null); continue; }
                var cell = (Mathf.RoundToInt(pos.x * .08f), Mathf.RoundToInt(pos.y * .08f), Mathf.RoundToInt(pos.z * .08f));
                if (!seen.Add(cell)) { onAudit?.Invoke(isl, "dedup", null); continue; }
                bool isSmallOrGrass = isl.Kind == FoliageKind.Grass || (hM < 1.8f && isl.Triangles <= 16);
                bool isFern = allowFerns && isSmallOrGrass;
                bool isGrassClump = !allowFerns && isSmallOrGrass;
                float rad = isGrassClump
                    ? Mathf.Clamp(isl.WidthWorld * .24f, 1.6f, 6.2f)
                    : Mathf.Clamp(isl.WidthWorld * .30f, 2.0f, 9.5f);
                float h = isGrassClump
                    ? Mathf.Clamp(isl.HeightWorld * .58f, 2.4f, 8.2f)
                    : Mathf.Clamp(isl.HeightWorld * .55f, 2.2f, 10.0f);
                float stiff = isGrassClump
                    ? Mathf.Clamp(hM * .08f, .04f, .20f)
                    : Mathf.Clamp(hM * .14f, .12f, .46f);
                var a = new Anchor
                {
                    Position = pos,
                    Seed = isl.Seed,
                    Scale = new Vector3(rad, h, stiff),
                    Kind = isFern ? 1f : (isGrassClump ? 2f : 0f),
                    Colour = isl.Colour,
                };
                if (isFern) ferns.Add(a);
                else if (isGrassClump) grassClumps.Add(a);
                else bushes.Add(a);
                onAudit?.Invoke(isl, isFern ? "placed-fern" : (isGrassClump ? "placed-grass" : "placed-bush"), pos);
            }
            result.BushStart = 0; result.BushCount = bushes.Count;
            result.AllAnchors.AddRange(bushes);
            result.FernStart = result.AllAnchors.Count; result.FernCount = ferns.Count;
            result.AllAnchors.AddRange(ferns);
            result.GrassStart = result.AllAnchors.Count; result.GrassCount = grassClumps.Count;
            result.AllAnchors.AddRange(grassClumps);
            result.Cells.Add(result.AllAnchors, result.BushStart, result.BushCount, Vertices[0], b => b.Position, Reach);
            result.Cells.Add(result.AllAnchors, result.FernStart, result.FernCount, Vertices[1], b => b.Position, Reach);
            result.Cells.Add(result.AllAnchors, result.GrassStart, result.GrassCount, Vertices[2], b => b.Position, Reach);
            return result;
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed bush anchors.</summary>
        internal void ApplyData(BuiltData? data)
        {
            Clear();
            if (data == null || data.AllAnchors.Count == 0) return;
            _bushStart = data.BushStart; _bushCount = data.BushCount;
            _fernStart = data.FernStart; _fernCount = data.FernCount;
            _grassStart = data.GrassStart; _grassCount = data.GrassCount;
            _cells = data.Cells;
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
            float far = Mathf.Max(MaxDistance, 1f);
            if (_bushCount > 0)
            {
                _bushBlock.SetBuffer(AnchorsId, _buffer);
                _bushBlock.SetFloat(MaxDistId, far);
                pass.Add(_bushMesh, _material, _cells, _bushStart, _bushCount, far, _bushBlock);
            }
            if (_fernCount > 0)
            {
                _fernBlock.SetBuffer(AnchorsId, _buffer);
                _fernBlock.SetFloat(MaxDistId, far);
                pass.Add(_fernMesh, _material, _cells, _fernStart, _fernCount, far, _fernBlock);
            }
            if (_grassCount > 0)
            {
                _grassBlock.SetBuffer(AnchorsId, _buffer);
                _grassBlock.SetFloat(MaxDistId, far);
                pass.Add(_grassMesh, _material, _cells, _grassStart, _grassCount, far, _grassBlock);
            }
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _bushCount = _fernCount = _grassCount = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_bushMesh != null) CoreUtils.Destroy(_bushMesh);
            if (_fernMesh != null) CoreUtils.Destroy(_fernMesh);
            if (_grassMesh != null) CoreUtils.Destroy(_grassMesh);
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

        /// <summary>
        /// Lane B179: tall arching meadow-grass clump for open-field biomes (replaces tropical 3D ferns at grass-card
        /// anchors): 12 slender curved tapered grass blades radiating from a tussock base, normalized to radius 1 and
        /// height 1 so <see cref="Anchor.Scale"/> sizes each clump to match its game anchor.
        /// </summary>
        internal static Mesh TallGrassClumpMesh()
        {
            const int blades = 12;
            float[] tPos = { 0f, .34f, .68f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int k = 0; k < blades; k++)
            {
                bool outer = k < 7;
                float ang = (outer ? k * (Mathf.PI * 2f / 7f) : (k - 7) * (Mathf.PI * 2f / 5f) + .35f) + (k % 3) * .09f;
                float h = outer ? Mathf.Lerp(.78f, 1.12f, (k * 3 % 7) / 6f) : Mathf.Lerp(.62f, .92f, ((k - 7) * 3 % 5) / 4f);
                float reach = outer ? Mathf.Lerp(.68f, 1.04f, (k % 4) / 3f) : Mathf.Lerp(.34f, .58f, (k % 3) / 2f);
                float hw = outer ? .11f : .085f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-dir.z, 0f, dir.x);
                Vector3 root = dir * (outer ? .14f : .05f);
                Vector3 n = (Vector3.up * .55f + dir * .84f).normalized;
                int b = verts.Count;
                for (int s = 0; s < tPos.Length; s++)
                {
                    float t = tPos[s];
                    float w = hw * (1f - .65f * t);
                    Vector3 p = root + dir * (reach * t * t) + Vector3.up * (h * t * (1f - .10f * t));
                    float ao = Mathf.Lerp(.52f, 1.04f, t);
                    verts.Add(p - right * w);
                    verts.Add(p + right * w);
                    norms.Add(n);
                    norms.Add(n);
                    uvs.Add(Vector2.zero);
                    uvs.Add(Vector2.zero);
                    cols.Add(new Color(t, ao, 1f, 1f));
                    cols.Add(new Color(t, ao, 1f, 1f));
                }
                Vector3 tip = root + dir * reach + Vector3.up * (h * .90f);
                verts.Add(tip);
                norms.Add(n);
                uvs.Add(Vector2.zero);
                cols.Add(new Color(1f, 1.14f, 1f, 1f));

                for (int s = 0; s < tPos.Length - 1; s++)
                {
                    int a = b + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
                int top = b + (tPos.Length - 1) * 2;
                idx.Add(top); idx.Add(b + tPos.Length * 2); idx.Add(top + 1);
            }
            var mesh = new Mesh { name = "FloraTallGrassClump", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
