#nullable enable
// FFXU (lane B404, macalania-flora): the general scene classifier. Every room's materials sorted into kinds of surface
// (ground by type, walls, trunks, roots, canopies, crystal trees, props, painted backdrop, sky, water, light) from what
// the material does, what its texture looks like and where its geometry sits against the walk mesh: never a list of
// rooms. tools/scene-census.py applies the same rules offline to every 3D room; keep the thresholds in step.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>What a room's material is, for generated flora: where it may grow, hang or sit.</summary>
    public enum SceneKind
    {
        Unknown = 0,
        /// <summary>A sky dome, cloud layer or far ceiling painted with sky.</summary>
        Sky = 1,
        /// <summary>A few huge upright painted cards at the room's edge (a forest or a cliff painted on a quad).</summary>
        Backdrop = 2,
        Water = 3,
        /// <summary>A light shaft, glow card or additive effect.</summary>
        Light = 4,
        /// <summary>Level ground, by what it is made of.</summary>
        GroundSoil = 10, GroundGrass = 11, GroundSand = 12, GroundRock = 13, GroundCrystal = 14, GroundIce = 15,
        GroundWood = 16, GroundPaving = 17,
        /// <summary>A tall upright surface wider than it is deep: a cliff, a wall, a hedge card.</summary>
        Wall = 30,
        /// <summary>Narrow, tall upright islands: tree trunks and giant columns.</summary>
        Trunk = 31,
        /// <summary>
        /// Low lumpy opaque islands at the floor with an unpatterned texture: roots, root mounds, boulders, rock lumps
        /// (natural or not: a town's boulders are mounds too; the region's flora set decides what grows on them).
        /// </summary>
        Mound = 32,
        /// <summary>Leaf cards high above the floor (green or brown).</summary>
        Canopy = 33,
        /// <summary>Crystal leaf cards on tall trees: blue/cyan cut ragged cards reaching far above the floor.</summary>
        CrystalTree = 34,
        /// <summary>Crystal leaf cards near the floor: crystal bushes, crystal litter, crystal spikes.</summary>
        CrystalFoliage = 35,
        /// <summary>Leaf and grass cards near the floor (green or brown): bushes, ferns, tufts.</summary>
        Undergrowth = 36,
        /// <summary>Everything else: small objects, signs, debris, built things.</summary>
        Prop = 40,
    }

    /// <summary>
    /// What the classifier reads of one material: the foliage measures (texture and shape), what it draws as, and where
    /// its geometry sits. Lengths are metres (the map file's units; the room in Unity is ten times larger).
    /// </summary>
    public struct SceneMaterialFacts
    {
        public FoliageMeasures Measures;
        public FoliageKind Foliage;
        /// <summary>A water surface (the game's water or wave effect).</summary>
        public bool Water;
        /// <summary>Drawn additively (an effect shader, or a blend whose destination is kept whole).</summary>
        public bool Additive;
        /// <summary>Blended over what is behind it (alpha blend, depth written or not).</summary>
        public bool Blended;
        /// <summary>Its texture scrolls (a UV-animated cloud layer).</summary>
        public bool UvScroll;
        /// <summary>Drawn with the game's ice shader (frozen lake, ice walls).</summary>
        public bool IceShader;
        /// <summary>The runtime's own sky test said so (<c>SkyToggle.IsSky</c> over its parts).</summary>
        public bool SkyFlag;
        public float MinY, MaxY;
        /// <summary>The widest horizontal span of the material's geometry.</summary>
        public float Width;
        /// <summary>The median horizontal distance (metres) from the material's triangles to the walkable area.</summary>
        public float FromWalk;
        /// <summary>
        /// The median height (metres) of the material's triangles above the nearest walk floor (negative below it), and
        /// the walk mesh's walkable area (m²; 0 when the room has none, and then the walk rules don't apply).
        /// </summary>
        public float AboveWalk, WalkArea;
        /// <summary>The material's floor-like area (|normal.y| &gt; 0.7), m².</summary>
        public float LevelArea;
        /// <summary>
        /// Connected pieces (vertices welded by position): their count and medians of height, horizontal width and
        /// triangles. 0 islands when not measured: the rules then read the material as one piece.
        /// </summary>
        public int Islands;
        public float IslandHeight, IslandWidth, IslandTris;
    }

    public static class SceneClassifier
    {
        // ---- thresholds (tools/scene-census.py keeps the same) ------------------------------------------------------
        /// <summary>A dome or ceiling: floor-like area at least this many times the walkable area...</summary>
        public const float SkyAreaOverWalk = 3f;
        /// <summary>...and either this tall, or starting this far above the floor; and in a few pieces (crystal or leaf
        /// cards spread over a whole room are many pieces).</summary>
        public const float SkyMinHeight = 100f, SkyAboveFloor = 30f, SkyMaxIslands = 16f;
        /// <summary>A light card: blended, at least this bright in its texture, and not lying flat (a flat bright
        /// blended card on the floor is a frost or snow decal).</summary>
        public const float LightMinLum = .7f, LightMinUpright = .3f;
        /// <summary>A painted card: upright, few triangles a piece, and each piece this tall; or, this far from the walk
        /// mesh, each piece at least <see cref="CardFarMinHeight"/> tall.</summary>
        public const float CardUpright = .9f, CardMaxIslandTris = 200f, CardMinIslandHeight = 40f, CardFarFromWalk = 20f,
            CardFarMinHeight = 15f;
        /// <summary>A card piece narrower than this share of its height is a trunk or column, not a backdrop.</summary>
        public const float NarrowShare = .6f;
        /// <summary>Upright solid: trunks and walls.</summary>
        public const float TrunkUpright = .7f, TrunkMinHeight = 8f, TrunkMinWidth = 6f, WallUpright = .6f, WallMinHeight = 8f;
        /// <summary>
        /// Stacked trunk segments: a tall trunk or column built from many short opaque pieces, each real geometry (not a
        /// card), upright, no wider than a trunk (the giant crystal-wood trees of Macalania, Bevelle's columns).
        /// </summary>
        public const float StackedMinIslands = 40f, StackedMinIslandTris = 30f, StackedMinIslandHeight = 1.5f,
            StackedMaxIslandWidth = 6f, StackedUpright = .85f;
        /// <summary>
        /// Mounds: lumpy (between level and upright), many triangles a piece, small, at the floor, and a texture that is
        /// not made: straight bands along one axis or a mirrored motif mean trim, rails or fittings (Luca, the airship).
        /// A bank of roots or rocks built from many lighter pieces, each at least a metre across and tall, is a mound
        /// too (the root banks of the Macalania spring, Moonflow's and Djose's roots).
        /// </summary>
        public const float MoundMinUpright = .3f, MoundMaxUpright = .8f, MoundMinIslandTris = 60f, MoundFloorReach = 6f,
            MoundMaxWidth = 30f, MoundMaxAxisStructure = .6f, MoundMaxMirrorSymmetry = .3f;
        public const float MoundBankMinIslands = 40f, MoundBankMinIslandTris = 30f, MoundBankMinIslandSize = 1f;
        /// <summary>
        /// Ground: mostly level, at or below the walk floor's height (a lower forest floor or a valley is ground; a level
        /// surface far above the floor is a ledge or a roof). A cut material is ground only when almost nothing is cut
        /// away, or when it lies flat (a decal: frost, snow, moss patches).
        /// </summary>
        public const float GroundMaxUpright = .4f, GroundFloorReach = 8f, GroundMinArea = 1f, GroundMaxCut = .05f,
            GroundDecalUpright = .1f;
        /// <summary>Tall cards: a material this tall (or reaching this far above the floor) is a canopy, not undergrowth.</summary>
        public const float CanopyMinHeight = 38f, CanopyAboveFloor = 6f;
        /// <summary>Crystal: a cool hue (cyan to violet-blue) with real colour.</summary>
        public const float CrystalHueMin = 165f, CrystalHueMax = 265f, CrystalMinSaturation = .25f;
        /// <summary>Ice and snow: a cool or grey hue, little colour, bright.</summary>
        public const float IceMaxSaturation = .25f, IceMinLum = .5f;
        /// <summary>Rock: grey (little colour) or cracked.</summary>
        public const float RockMaxSaturation = .15f;
        /// <summary>Wood: warm hue, planked (straight bands along one axis).</summary>
        public const float WoodHueMin = 15f, WoodHueMax = 50f, WoodMinAxis = .45f;
        /// <summary>Grassy or mossy ground: a green hue with some colour (the runtime's grass rule is stricter: it
        /// decides where grass is planted; this one only names the surface).</summary>
        public const float GreenHueMin = 55f, GreenHueMax = 160f, GreenMinSaturation = .25f;

        /// <summary>The kind of one material. Pure: the same facts always give the same kind.</summary>
        public static SceneKind Classify(in SceneMaterialFacts f)
        {
            var m = f.Measures;
            if (f.Water || m.Water) return SceneKind.Water;
            if (m.Triangles == 0) return SceneKind.Unknown;
            float height = f.MaxY - f.MinY;
            if (IsSky(f, height)) return SceneKind.Sky;
            if (f.Additive || (f.Blended && m.TextureMeasured && m.MeanLum >= LightMinLum && m.UprightShare >= LightMinUpright))
                return SceneKind.Light;
            if (IsCard(f, m))
                return IslandWidth(f, height) < NarrowShare * IslandHeight(f, height) ? SceneKind.Trunk : SceneKind.Backdrop;

            float hue = Hue(m);
            bool cool = m.TextureMeasured && hue >= CrystalHueMin && hue <= CrystalHueMax;
            bool tall = height >= CanopyMinHeight || (f.WalkArea > 0 && f.AboveWalk >= CanopyAboveFloor);
            switch (f.Foliage)
            {
                case FoliageKind.Leaf:
                case FoliageKind.Grass:
                case FoliageKind.SeaPlant:
                    return tall ? SceneKind.Canopy : SceneKind.Undergrowth;
                case FoliageKind.Frond:
                    if (cool && m.Saturation >= CrystalMinSaturation) return tall ? SceneKind.CrystalTree : SceneKind.CrystalFoliage;
                    return tall ? SceneKind.Canopy : SceneKind.Undergrowth;
                case FoliageKind.Ground:
                    return SceneKind.GroundGrass;
            }

            bool ragged = m.Cut && m.CutShare > FoliageRules.MinCutShare && m.Ragged > FoliageRules.MinRagged;
            if (ragged && cool && m.Saturation >= CrystalMinSaturation)
                return tall ? SceneKind.CrystalTree : SceneKind.CrystalFoliage;

            if (IsGround(f, m)) return GroundKind(m, hue, f.IceShader);

            float up = m.UprightShare;
            float ih = IslandHeight(f, height), iw = IslandWidth(f, height);
            if (up >= TrunkUpright && ih >= TrunkMinHeight && iw <= Mathf.Max(TrunkMinWidth, NarrowShare * ih))
                return SceneKind.Trunk;
            if (!m.Cut && up >= StackedUpright && height >= CanopyMinHeight && f.Islands >= StackedMinIslands
                && f.IslandTris >= StackedMinIslandTris && f.IslandHeight >= StackedMinIslandHeight
                && f.IslandWidth <= StackedMaxIslandWidth)
                return SceneKind.Trunk;
            if (!m.Cut && up >= MoundMinUpright && up <= MoundMaxUpright && iw <= MoundMaxWidth
                && (f.WalkArea <= 0 || f.AboveWalk <= MoundFloorReach)
                && (f.Islands == 0 || f.IslandTris >= MoundMinIslandTris || IsBank(f))
                && m.AxisStructure < MoundMaxAxisStructure && m.MirrorSymmetry < MoundMaxMirrorSymmetry)
                return SceneKind.Mound;
            if (up >= WallUpright && ih >= WallMinHeight) return SceneKind.Wall;
            return SceneKind.Prop;
        }

        /// <summary>A bank of many pieces, each a metre or more across and tall, and none of them a bare quad.</summary>
        private static bool IsBank(in SceneMaterialFacts f) =>
            f.Islands >= MoundBankMinIslands && f.IslandTris >= MoundBankMinIslandTris
            && f.IslandHeight >= MoundBankMinIslandSize && f.IslandWidth >= MoundBankMinIslandSize;

        /// <summary>
        /// A sky dome, cloud layer or sky ceiling: the runtime's own sky test, a scrolling layer far wider than the walk
        /// floor, or floor-like area many times the walkable area that is very tall or hangs far above the floor.
        /// </summary>
        private static bool IsSky(in SceneMaterialFacts f, float height)
        {
            if (f.SkyFlag) return true;
            if (f.WalkArea <= 0) return false;
            bool wide = f.LevelArea >= SkyAreaOverWalk * f.WalkArea && (f.Islands == 0 || f.Islands <= SkyMaxIslands);
            if (f.UvScroll && wide) return true;
            return wide && (height >= SkyMinHeight || f.AboveWalk >= SkyAboveFloor);
        }

        /// <summary>A painted card: upright pieces of a few triangles each, each piece very tall.</summary>
        private static bool IsCard(in SceneMaterialFacts f, in FoliageMeasures m)
        {
            if (m.UprightShare < CardUpright) return false;
            float height = f.MaxY - f.MinY;
            float tris = f.Islands > 0 ? f.IslandTris : m.Triangles;
            if (tris > CardMaxIslandTris) return false;
            float ih = IslandHeight(f, height);
            return ih >= CardMinIslandHeight || (f.WalkArea > 0 && f.FromWalk >= CardFarFromWalk && ih >= CardFarMinHeight);
        }

        private static bool IsGround(in SceneMaterialFacts f, in FoliageMeasures m)
        {
            if (m.UprightShare > GroundMaxUpright || f.LevelArea < GroundMinArea) return false;
            if (m.Cut && (!m.TextureMeasured || m.CutShare > GroundMaxCut) && m.UprightShare > GroundDecalUpright) return false;
            // at or below the walk floor's height, or no walk mesh to compare with
            return f.WalkArea <= 0 || f.AboveWalk <= GroundFloorReach;
        }

        /// <summary>What a level ground surface is made of, from its texture (and the game's ice shader).</summary>
        public static SceneKind GroundKind(in FoliageMeasures m, float hue, bool iceShader = false)
        {
            if (!m.TextureMeasured) return SceneKind.GroundSoil;
            if (iceShader) return SceneKind.GroundIce;
            if (FoliageRules.IsSandSurface(m)) return SceneKind.GroundSand;
            bool cool = hue >= CrystalHueMin && hue <= CrystalHueMax;
            if (cool && m.Saturation >= CrystalMinSaturation) return SceneKind.GroundCrystal;
            if (m.Saturation <= IceMaxSaturation && m.MeanLum >= IceMinLum && (cool || m.Saturation <= RockMaxSaturation))
                return SceneKind.GroundIce;
            if (hue >= WoodHueMin && hue <= WoodHueMax && m.AxisStructure >= WoodMinAxis && m.BandShare >= FoliageRules.GroundMinBandShare)
                return SceneKind.GroundWood;
            if (FoliageRules.IsMadeFloor(m)) return SceneKind.GroundPaving;
            if (m.DarkCreviceShare >= FoliageRules.GroundMaxDarkCrevice) return SceneKind.GroundRock;
            if (hue >= GreenHueMin && hue <= GreenHueMax && m.Saturation >= GreenMinSaturation) return SceneKind.GroundGrass;
            if (m.Saturation <= RockMaxSaturation) return SceneKind.GroundRock;
            return SceneKind.GroundSoil;
        }

        private static float IslandHeight(in SceneMaterialFacts f, float height) => f.Islands > 0 ? f.IslandHeight : height;
        private static float IslandWidth(in SceneMaterialFacts f, float height) => f.Islands > 0 ? f.IslandWidth : f.Width;

        /// <summary>The hue (degrees) of the texture's mean colour; 0 when unmeasured or grey.</summary>
        public static float Hue(in FoliageMeasures m)
        {
            if (!m.TextureMeasured) return 0;
            Color.RGBToHSV(new Color(m.MeanR, m.MeanG, m.MeanB), out float h, out _, out _);
            return h * 360f;
        }

        public static bool IsGround(SceneKind k) => k >= SceneKind.GroundSoil && k <= SceneKind.GroundPaving;
        public static bool IsCrystal(SceneKind k) => k is SceneKind.GroundCrystal or SceneKind.CrystalTree or SceneKind.CrystalFoliage;

        // ---- the tiny exceptions table -------------------------------------------------------------------------------

        /// <summary>
        /// The one explicit list: materials the rules read wrongly, by texture path ending, with the kind they are. Keep
        /// it tiny; prefer fixing a rule. Empty while the census shows no wrong reading worth a rule of its own.
        /// </summary>
        private static readonly KeyValuePair<string, SceneKind>[] Exceptions = Array.Empty<KeyValuePair<string, SceneKind>>();

        /// <summary>The exception for a texture path, if any.</summary>
        public static bool TryException(string? texturePath, out SceneKind kind)
        {
            kind = SceneKind.Unknown;
            if (string.IsNullOrEmpty(texturePath)) return false;
            foreach (var e in Exceptions)
                if (texturePath!.EndsWith(e.Key, StringComparison.OrdinalIgnoreCase)) { kind = e.Value; return true; }
            return false;
        }
    }

    /// <summary>
    /// A material's connected pieces, as tools/scene-census.py counts them: triangles welded where their corners meet
    /// (positions rounded to a centimetre), across every part that uses the material. The classifier reads a crystal
    /// canopy of many small cards apart from a sky dome of a few big ones, and a bank of root lumps apart from one tall
    /// cliff, by these. Pure (worker thread).
    /// </summary>
    public sealed class SceneIslands
    {
        /// <summary>One material's pieces: their count and the medians of height, widest span (metres) and triangles.</summary>
        public struct Pieces
        {
            public int Count;
            public float Height, Width, Tris;
        }

        private readonly Dictionary<(int, int, int, int), int> _corner = new Dictionary<(int, int, int, int), int>();
        private readonly List<int> _parent = new List<int>();
        private readonly List<int> _triMaterial = new List<int>();
        private readonly List<int> _triCorner = new List<int>();
        private readonly List<Vector3> _triMin = new List<Vector3>(), _triMax = new List<Vector3>();

        /// <summary>Adds one world triangle (Unity units) of material <paramref name="material"/>.</summary>
        public void Add(int material, Vector3 a, Vector3 b, Vector3 c)
        {
            int ia = CornerOf(material, a), ib = CornerOf(material, b), ic = CornerOf(material, c);
            Union(ia, ib);
            Union(ia, ic);
            _triMaterial.Add(material);
            _triCorner.Add(ia);
            _triMin.Add(Vector3.Min(a, Vector3.Min(b, c)));
            _triMax.Add(Vector3.Max(a, Vector3.Max(b, c)));
        }

        /// <summary>Per material (0 .. count-1): its pieces, lengths times <paramref name="toMetres"/>; 0 pieces for none.</summary>
        public Pieces[] Measure(int materialCount, float toMetres)
        {
            var result = new Pieces[materialCount];
            var island = new Dictionary<int, int>(); // root corner -> island slot
            var tris = new List<int>();
            var lo = new List<Vector3>();
            var hi = new List<Vector3>();
            var mat = new List<int>();
            for (int t = 0; t < _triMaterial.Count; t++)
            {
                int root = Find(_triCorner[t]);
                if (!island.TryGetValue(root, out int slot))
                {
                    slot = tris.Count;
                    island[root] = slot;
                    tris.Add(0);
                    lo.Add(_triMin[t]);
                    hi.Add(_triMax[t]);
                    mat.Add(_triMaterial[t]);
                }
                tris[slot]++;
                lo[slot] = Vector3.Min(lo[slot], _triMin[t]);
                hi[slot] = Vector3.Max(hi[slot], _triMax[t]);
            }
            var heights = new List<float>[materialCount];
            var widths = new List<float>[materialCount];
            var counts = new List<float>[materialCount];
            for (int s = 0; s < tris.Count; s++)
            {
                int mi = mat[s];
                if (mi < 0 || mi >= materialCount) continue;
                var size = hi[s] - lo[s];
                (heights[mi] ??= new List<float>()).Add(size.y * toMetres);
                (widths[mi] ??= new List<float>()).Add(Mathf.Max(size.x, size.z) * toMetres);
                (counts[mi] ??= new List<float>()).Add(tris[s]);
            }
            for (int mi = 0; mi < materialCount; mi++)
            {
                if (counts[mi] == null) continue;
                result[mi] = new Pieces
                {
                    Count = counts[mi].Count,
                    Height = Median(heights[mi]),
                    Width = Median(widths[mi]),
                    Tris = Median(counts[mi]),
                };
            }
            return result;
        }

        private int CornerOf(int material, Vector3 p)
        {
            // a centimetre is a tenth of a Unity unit
            var key = (material, Mathf.RoundToInt(p.x * 10f), Mathf.RoundToInt(p.y * 10f), Mathf.RoundToInt(p.z * 10f));
            if (_corner.TryGetValue(key, out int id)) return id;
            id = _parent.Count;
            _parent.Add(id);
            _corner[key] = id;
            return id;
        }

        private int Find(int i)
        {
            while (_parent[i] != i)
            {
                _parent[i] = _parent[_parent[i]];
                i = _parent[i];
            }
            return i;
        }

        private void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a == b) return;
            if (a < b) _parent[b] = a; else _parent[a] = b;
        }

        /// <summary>The median, numpy's way (the mean of the middle two for an even count).</summary>
        private static float Median(List<float> v)
        {
            FFXU.Runtime.Effects.FloatSort.Sort(v);
            int n = v.Count;
            return n == 0 ? 0f : (n % 2 == 1 ? v[n / 2] : (v[n / 2 - 1] + v[n / 2]) * .5f);
        }
    }

    /// <summary>
    /// Per-patch facts of a place on a surface, for placement: how steep, how far above and from the walk floor, how far
    /// from the camera's path, how sheltered, how lit.
    /// </summary>
    public struct ScenePatch
    {
        /// <summary>1 - normal.y: 0 level, 1 vertical.</summary>
        public float Slope;
        /// <summary>Metres above the nearest walk floor (negative below it).</summary>
        public float AboveWalk;
        /// <summary>Metres from the walkable area (0 on it).</summary>
        public float FromWalk;
        /// <summary>Metres from the path the camera follows (the walk mesh's spine, or the live camera).</summary>
        public float FromCamera;
        /// <summary>0 open sky .. 1 under a canopy or roof.</summary>
        public float Shelter;
        /// <summary>The surface's own brightness there (texture x vertex colour), 0..1.</summary>
        public float Light;
    }

    /// <summary>The placement rules every region set shares: density from the patch facts.</summary>
    public static class ScenePatchRules
    {
        /// <summary>Density rises from the walkable area's edge over this many metres.</summary>
        public const float EdgeRise = 2.5f;
        /// <summary>Density is full this far from the camera's path; nearer, it thins so nothing fills the view.</summary>
        public const float CameraClear = 3f, CameraFull = 9f;
        /// <summary>Beyond the path's edge, the sides and the distance carry up to this much more.</summary>
        public const float SideBoost = .6f;

        /// <summary>
        /// The density factor (0 .. 1 + <see cref="SideBoost"/>) at a patch: none on the walked area, rising over its
        /// edge, fuller at the sides and in the distance; a quarter near the camera's path; none on steep faces.
        /// </summary>
        public static float Density(in ScenePatch p, float maxSlope = .5f)
        {
            if (p.Slope > maxSlope || p.FromWalk <= 0) return 0;
            float edge = Smooth(0, EdgeRise, p.FromWalk);
            float side = 1 + SideBoost * Mathf.Clamp01((p.FromWalk - EdgeRise) / (3 * EdgeRise));
            float cam = Mathf.Lerp(.25f, 1, Smooth(CameraClear, CameraFull, p.FromCamera));
            float slope = 1 - Smooth(maxSlope * .6f, maxSlope, p.Slope);
            return edge * side * cam * slope;
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }
    }
}
