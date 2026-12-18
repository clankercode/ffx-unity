#nullable enable
// FFXU (lane R9, flora): procedural moss and lichen layer on rocks, walls, cliffs, tree trunks and roofs.
// Swaps candidate opaque Classic/Map materials to FFXU/Flora/MossMap (which wraps ClassicSurface.hlsl untouched)
// and uploads the room's walk-mesh distance field so walkable paths and floors never grow moss.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraMoss : IDisposable
    {
        private static readonly int WalkFieldId = Shader.PropertyToID("_FloraWalkField");
        private static readonly int WalkRectId = Shader.PropertyToID("_FloraWalkRect");
        private static readonly int MossParamsId = Shader.PropertyToID("_FloraMossParams");

        private readonly Shader? _shader;
        private Texture2D? _walkTex;
        private Vector4 _walkRect;
        private bool _hasWalk;
        private float _wetness = .5f;
        private readonly List<Material> _created = new List<Material>();

        public int MaterialCount { get; private set; }
        public int TriangleCount { get; private set; }
        public double WalkFieldUploadMs { get; private set; }

        public FloraMoss() => _shader = Resources.Load<Shader>("FloraMossMap");

        public bool Supported => _shader != null && _shader.isSupported;

        /// <summary>
        /// Whether an opaque Classic/Map material should carry the moss &amp; lichen shader layer: rocks, cliffs, walls,
        /// stone ruins, tree trunks and roofs — never cut cards, blended decals, water, sky domes, emissive lights,
        /// or already-grassy ground.
        /// </summary>
        public static bool IsCandidate(in FoliageMeasures m, Material mat, float heightWorld)
        {
            float dstBlend = mat.GetFloat("_DstBlend");
            float zWrite = mat.GetFloat("_ZWrite");
            Vector4 emissive = mat.HasProperty("_Emissiveness") ? mat.GetVector("_Emissiveness") : Vector4.zero;
            return IsCandidate(m, dstBlend, zWrite, emissive, heightWorld);
        }

        /// <summary>Thread-safe overload operating on pre-extracted material values (lane B83).</summary>
        public static bool IsCandidate(in FoliageMeasures m, float dstBlend, float zWrite, Vector4 emissiveness, float heightWorld,
            bool refuseSand = true)
        {
            if (m.Water || m.Cut || m.Triangles == 0) return false;
            // lane B295: sand (dunes, beaches, sand paths) never takes moss: the shader's own sand guard reads the lit
            // colour, so a shaded dune slope passed it and turned green (the Oasis, bika00)
            if (refuseSand && FoliageRules.IsSandSurface(m)) return false;
            if (dstBlend > .5f || zWrite < .5f) return false;
            // skip sky domes and huge backdrop cylinders
            if (heightWorld > 700f) return false;
            if (Mathf.Max(emissiveness.x, Mathf.Max(emissiveness.y, emissiveness.z)) > .25f) return false;
            return true;
        }

        public Material? CreateCopy(Material classic, int triangles)
        {
            if (_shader == null) return null;
            var copy = new Material(_shader) { name = classic.name + " (moss)", hideFlags = HideFlags.DontSave };
            copy.CopyPropertiesFromMaterial(classic);
            copy.shaderKeywords = classic.shaderKeywords;
            copy.renderQueue = classic.renderQueue;
            copy.SetShaderPassEnabled("ShadowCaster", classic.GetShaderPassEnabled("ShadowCaster"));
            _created.Add(copy);
            MaterialCount++;
            TriangleCount += triangles;
            return copy;
        }

        /// <summary>
        /// Lane B100 (extending R9 review fix 4b96612): whether a room has substantial natural vegetation rather than
        /// being a town, boardwalk port, ship deck, marble lobby, or temple interior. Requires real grassy ground
        /// (after made-floor/rug rejection) or dense wild leaf/grass foliage (&gt;= 3000 triangles across &gt;= 6 leaf/grass
        /// materials; dry thatch fronds and underwater coral are not counted). Port Kilika's boardwalk town rooms
        /// (<c>ptkl00/01/02/06/10/13/16</c>), Kilika Temple interiors (<c>klyt03/05/09</c>), Luca ports/stadium, and
        /// ships all return false; Besaid, Kilika Woods (<c>klyt00/01</c>), and Mi'ihen/Djose return true.
        /// </summary>
        public static bool IsNaturalRoom(int plantParts, int plantTriangles, int groundParts) =>
            groundParts >= 2 || (plantTriangles >= 3000 && plantParts >= 6);

        /// <summary>
        /// Computes room-wide moss wetness (0..1) from real natural vegetation rather than water alone.
        /// Urban docks, boardwalk towns (Kilika, Luca), ships, indoor lobbies and temples return 0 so moss never
        /// paints over boardwalks, shipping crates, marble floors, reception desks or indoor stonework.
        /// </summary>
        public static float RoomWetness(bool hasWater, int plantParts, int plantTriangles, int groundParts)
        {
            if (!IsNaturalRoom(plantParts, plantTriangles, groundParts)) return 0f;
            if (hasWater) return 1.0f;
            return plantParts >= 8 || plantTriangles >= 4000 ? .78f : .52f;
        }

        public void SetRoomWetness(bool hasWater, int plantParts, int plantTriangles, int groundParts)
        {
            _wetness = RoomWetness(hasWater, plantParts, plantTriangles, groundParts);
        }

        /// <summary>Whether the room's walk-mesh field is uploaded (the lake's deep cracks keep to the floor's height by it).</summary>
        public bool HasWalkField => _hasWalk;

        /// <summary>Uploads the room's walk-mesh distance/height field to a tiny RGFloat texture for shader path exclusion.</summary>
        public void SetWalkField(RoomMap.WalkGeometry? floor)
        {
            if (_walkTex != null) { CoreUtils.Destroy(_walkTex); _walkTex = null; }
            _hasWalk = false;
            WalkFieldUploadMs = 0;
            if (floor == null || floor.Field == null || floor.FieldSize <= 0 || floor.Field.Length < floor.FieldSize * floor.FieldSize * 2)
                return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n = floor.FieldSize;
            _walkTex = new Texture2D(n, n, GraphicsFormat.R32G32_SFloat, TextureCreationFlags.None)
            {
                name = "FloraWalkField",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var pixels = new Color[n * n];
            for (int i = 0; i < n * n; i++)
                pixels[i] = new Color(floor.Field[i * 2], floor.Field[i * 2 + 1], 0f, 1f);
            _walkTex.SetPixels(pixels);
            _walkTex.Apply(false, true);
            _walkRect = floor.FieldRect;
            _hasWalk = true;
            WalkFieldUploadMs = sw.Elapsed.TotalMilliseconds;
        }

        public void UpdateGlobals(bool enabled, FoliageQuality quality)
        {
            float strength = !enabled || quality == FoliageQuality.Off ? 0f : (quality == FoliageQuality.High ? 1f : .72f);
            Shader.SetGlobalTexture(WalkFieldId, _walkTex != null ? (Texture)_walkTex : Texture2D.blackTexture);
            Shader.SetGlobalVector(WalkRectId, _walkRect);
            Shader.SetGlobalVector(MossParamsId, new Vector4(_wetness, strength, _hasWalk ? 1f : 0f, 0f));
        }

        public void Clear()
        {
            for (int i = 0; i < _created.Count; i++)
                if (_created[i] != null) CoreUtils.Destroy(_created[i]);
            _created.Clear();
            if (_walkTex != null) { CoreUtils.Destroy(_walkTex); _walkTex = null; }
            _hasWalk = false;
            MaterialCount = 0;
            TriangleCount = 0;
        }

        public void Dispose() => Clear();
    }
}
