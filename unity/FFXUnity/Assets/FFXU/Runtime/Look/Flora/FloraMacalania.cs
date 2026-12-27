#nullable enable
// FFXU (lane B404, macalania-flora): the Macalania flora set. Dense crystal-leaf undergrowth, tall crystal sprays,
// small luminous flowers, ice and crystal shards gathered at the path's edge and glowing motes drifting over the ground
// and still water, grown on the natural ground the general scene classifier names (crystal, ice, soil, rock, mounds),
// never on the walked floor; thinner near the path and the camera, fuller at the sides and in the distance. Every
// colour is one of the room's own crystal or ground texture colours (hue kept, only saturation and value vary), lit by
// the room's baked light. Original faceted procedural pieces and shader (FloraCrystal.shader).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraMacalania : IDisposable
    {
        internal const int Cover = 0, Spray = 1, Flower = 2, Shard = 3, Mote = 4, Kinds = 5;
        internal const int HighMaxItems = 16000, LowMaxItems = 6000;
        /// <summary>Low quality grows this share of high's rates (and is capped at <see cref="LowMaxItems"/>).</summary>
        internal const float LowRateScale = .42f;
        internal const int Stride = 80;
        /// <summary>A texture window's side as a share of the texture, and the most windows kept per texture.</summary>
        internal const float WindowShare = .375f;
        internal const int MaxWindows = 6;

        /// <summary>
        /// Lane B532: the set's looks. Current: the pieces wear windows of the room's own textures (B404). Frost: the same
        /// pieces in smooth frosted ice (the room's colour from root to a pale lit tip, a rim of light, no texture, so no
        /// speckle or banding). Rooted: fewer, larger crystal clusters grown out of the ground in groups, no leaf carpet.
        /// Accents: the room's own crystal kept, with only small flowers, small shards and motes added.
        /// Lane B548: Lake: no pieces at all; the frozen lake's own ice and snow wear deep ice, snow and wind instead
        /// (<see cref="FloraLake"/>). The default in frozen-lake rooms; the other rooms keep Current.
        /// Lane B549: Forest: no pieces either; the forest gets more of the game's own crystal plants, light pools of each
        /// crystal's colour, living wood and a few motes instead (<see cref="FloraForest"/>). The default in crystal-forest
        /// rooms (mcfr*).
        /// </summary>
        internal enum CrystalLook { Current = 0, Frost = 1, Rooted = 2, Accents = 3, Lake = 4, Forest = 5 }

        /// <summary>
        /// The look asked for on the command line (<c>--crystal-look=current|frost|rooted|accents|lake|forest</c>), null when
        /// none (or <c>auto</c>): each room then takes its own (<see cref="RoomLook"/>).
        /// </summary>
        internal static readonly CrystalLook? LookArg = ParseLookArg(GameSettings.Arg("crystal-look"));

        /// <summary>The look the pieces are drawn in (the asked look, or Current; a lake or forest room in its own look has none).</summary>
        internal static CrystalLook Look = LookArg is { } asked && asked != CrystalLook.Lake && asked != CrystalLook.Forest ? asked : CrystalLook.Current;

        internal static CrystalLook ParseLook(string? value) => ParseLookArg(value) ?? CrystalLook.Current;

        internal static CrystalLook? ParseLookArg(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
        {
            "current" => CrystalLook.Current,
            "frost" => CrystalLook.Frost,
            "rooted" => CrystalLook.Rooted,
            "accents" => CrystalLook.Accents,
            "lake" => CrystalLook.Lake,
            "forest" => CrystalLook.Forest,
            _ => null,
        };

        /// <summary>
        /// Lane B548: a room's look. A frozen lake takes Lake unless an old look is asked for (they stay for comparison);
        /// every other room takes the asked look, or Current, and never Lake (the lake needs a lake).
        /// </summary>
        internal static CrystalLook RoomLook(bool lakeRoom, CrystalLook? asked) => RoomLook(lakeRoom, false, asked);

        /// <summary>
        /// Lane B549: a room's look with the forest. A frozen lake takes Lake, a crystal forest takes Forest, unless an old
        /// look (current, frost, rooted, accents) is asked for; asking for lake or forest never moves a room to the other's
        /// look (each needs its own room), so those rooms keep their own and the rest keep Current.
        /// </summary>
        internal static CrystalLook RoomLook(bool lakeRoom, bool forestRoom, CrystalLook? asked)
        {
            if (asked is { } a && a != CrystalLook.Lake && a != CrystalLook.Forest) return a;
            if (lakeRoom) return CrystalLook.Lake;
            return forestRoom ? CrystalLook.Forest : CrystalLook.Current;
        }

        /// <summary>
        /// Lane B549: a crystal forest: Macalania's set, not a frozen lake, with the game's own crystal trees or at least
        /// three crystal-plant materials (mcfr00-04 and mcfr12-14; the lake rooms have none or one).
        /// </summary>
        internal static bool IsForestRoom(FloraSet set, bool lakeRoom, int crystalTreeMats, int crystalPlantMats) =>
            set == FloraSet.Macalania && !lakeRoom && (crystalTreeMats >= 1 || crystalPlantMats >= 3);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Item
        {
            public Vector3 Position;
            public float Seed;
            /// <summary>The piece's own colour: one of the room's texture colours (rgb), a unused (1).</summary>
            public Vector4 Colour;
            public float Scale;
            public float Kind;
            /// <summary>Motes: x drift radius, y bob height (world units). Rooted pieces: 0, 0.</summary>
            public Vector2 Extra;
            /// <summary>The room's baked light on the piece (the ground's vertex colour, raised towards the light the room
            /// gives its own crystal cards for crystal leaves), a 1.</summary>
            public Vector4 Light;
            /// <summary>The square of its texture the piece wears: u, v of the corner and the side in u, v (0..1).</summary>
            public Vector4 Window;
        }

        /// <summary>A surface the set may grow on (or float motes over): a submesh with its classified kind.</summary>
        internal struct Anchor
        {
            public Vector3[] Vertices;
            public Vector3[]? Normals;
            public Color[]? Colours;
            public int[] Triangles;
            public Matrix4x4 LocalToWorld;
            public int MaterialIndex;
            public SceneKind Kind;
        }

        /// <summary>One material's colour for the palette: its classified kind, texture mean colour and size; with its
        /// texture read, the material, the opaque windows of its texture, its brightest colour and the room's baked
        /// light on it (the mean vertex colour; a 0 when unknown).</summary>
        internal struct PaletteSource
        {
            public SceneKind Kind;
            public Color Mean;
            public int Triangles;
            public int MaterialIndex;
            public Vector4[]? Windows;
            public Color Glow;
            /// <summary>The mean colour of the windows the pieces wear (texture × material colour); a piece's colour
            /// is its ratio to this, so a piece averages to the room's own colour, never to the texture's bright
            /// veins.</summary>
            public Color Worn;
            public Color Light;
        }

        /// <summary>One of the room's textures as the set wears it: the material (-1 none: the mean colour alone), its
        /// mean colour, the windows the pieces take, its brightest colour (the glow) and the room's light on it.</summary>
        internal sealed class Skin
        {
            public int MaterialIndex = -1;
            public Color Mean, Glow, Light;
            /// <summary>The mean colour of the windows it wears (<see cref="PaletteSource.Worn"/>), else the mean.</summary>
            public Color Worn;
            public bool HasLight;
            public Vector4[] Windows = Array.Empty<Vector4>();
        }

        /// <summary>
        /// The room's own colours: its crystal leaves and trees (most used first) and its crystal and ice ground; the glow
        /// is the leading colour at full value. Empty without crystal or ice textures (then the set grows nothing).
        /// Each colour has its skin (the same index in <see cref="LeafSkins"/> / <see cref="GroundSkins"/>).
        /// </summary>
        internal sealed class Palette
        {
            public const int MaxColours = 6;
            public readonly List<Color> Leaves = new List<Color>();
            public readonly List<Color> Grounds = new List<Color>();
            public readonly List<Skin> LeafSkins = new List<Skin>();
            public readonly List<Skin> GroundSkins = new List<Skin>();
            public Color Glow;
            public bool IsEmpty => Leaves.Count == 0 && Grounds.Count == 0;
            public bool HasLeaves => Leaves.Count > 0;

            public static Palette From(IEnumerable<PaletteSource>? sources)
            {
                var p = new Palette();
                if (sources == null) return p;
                var leaves = new List<(PaletteSource S, int Order)>();
                var grounds = new List<(PaletteSource S, int Order)>();
                int order = 0;
                foreach (var s in sources)
                {
                    order++;
                    if (s.Triangles <= 0) continue;
                    if (s.Kind == SceneKind.CrystalFoliage || s.Kind == SceneKind.CrystalTree) leaves.Add((s, order));
                    else if (s.Kind == SceneKind.GroundCrystal || s.Kind == SceneKind.GroundIce) grounds.Add((s, order));
                }
                Comparison<(PaletteSource S, int Order)> mostUsed = (a, b) =>
                    a.S.Triangles != b.S.Triangles ? b.S.Triangles.CompareTo(a.S.Triangles) : a.Order.CompareTo(b.Order);
                leaves.Sort(mostUsed);
                grounds.Sort(mostUsed);
                for (int i = 0; i < leaves.Count && i < MaxColours; i++) { p.Leaves.Add(leaves[i].S.Mean); p.LeafSkins.Add(SkinOf(leaves[i].S)); }
                for (int i = 0; i < grounds.Count && i < MaxColours; i++) { p.Grounds.Add(grounds[i].S.Mean); p.GroundSkins.Add(SkinOf(grounds[i].S)); }
                if (!p.IsEmpty)
                {
                    var lead = p.HasLeaves ? p.Leaves[0] : p.Grounds[0];
                    Color.RGBToHSV(lead, out float h, out float s, out _);
                    p.Glow = Color.HSVToRGB(h, Mathf.Clamp(s, .3f, .8f), 1f);
                }
                return p;
            }

            private static Skin SkinOf(in PaletteSource s)
            {
                bool textured = s.Windows != null && s.Windows.Length > 0;
                return new Skin
                {
                    MaterialIndex = textured ? s.MaterialIndex : -1,
                    Mean = s.Mean,
                    Glow = textured && s.Glow.maxColorComponent > 0f ? s.Glow : s.Mean,
                    Worn = textured && s.Worn.maxColorComponent > 0f ? s.Worn : s.Mean,
                    Light = s.Light,
                    HasLight = s.Light.a > .5f,
                    Windows = textured ? s.Windows! : Array.Empty<Vector4>(),
                };
            }
        }

        /// <summary>One draw: the pieces of a kind that wear one texture (<see cref="Skin.MaterialIndex"/>; -1 the mean
        /// colour alone), its mean colour and its glow.</summary>
        internal struct Group
        {
            public int Kind, MaterialIndex, Start, Count;
            public Vector4 Mean, Glow;
        }

        internal sealed class BuiltData
        {
            public readonly List<Item> AllItems = new List<Item>();
            public readonly int[] KindStart = new int[Kinds];
            public readonly int[] KindCount = new int[Kinds];
            /// <summary>Each kind's items, texture by texture (within a kind's range, in skin order).</summary>
            public readonly List<Group> Groups = new List<Group>();
            /// <summary>The anchor material that took the most pieces (its fog setting is the set's), -1 none.</summary>
            public int FogMaterialIndex = -1;
            /// <summary>The worker's estimate before the cap, and the rate scale the cap asked for (the log).</summary>
            public float Expected, CapScale = 1f;
            public readonly PlantCells Cells = new PlantCells();
        }

        /// <summary>The pieces' vertices, by kind (<see cref="Piece"/>).</summary>
        internal static readonly int[] PieceVertices = { 72, 72, 54, 108, 24 };
        /// <summary>The pieces' furthest vertex from their place along any axis at scale 1, whatever their turn, by kind.</summary>
        private static readonly float[] PieceSize = { 3.5f, 10.1f, 2.9f, 4.9f, .7f };

        /// <summary>How far a piece can be drawn from its place along any axis: its size and its sway (a mote's drift), in
        /// step with <c>CrystalVert</c>.</summary>
        internal static float Reach(Item b)
        {
            int kind = Mathf.Clamp((int)(b.Kind + .5f), 0, Kinds - 1);
            float size = b.Scale * PieceSize[kind];
            return kind == Mote ? size + 1.3f * b.Extra.x + b.Extra.y
                : kind == Shard ? size : size + b.Scale * (kind == Cover ? .35f : .55f) * PlantCells.Sway;
        }

        /// <summary>A piece's mesh: colour r = bend weight (0 rooted .. 1 free tip), g = ambient occlusion, b = own glow;
        /// every face carries texture coordinates across its texture window (0..1, <see cref="ProjectUvs"/>).</summary>
        internal sealed class PieceData
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Color> Colours = new List<Color>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int> Indices = new List<int>();
        }

        // ---- the room's textures as the set wears them --------------------------------------------------------------

        /// <summary>
        /// The windows of a room texture the pieces wear, from the worker's small copy of it (<paramref name="size"/>²
        /// texels, row 0 at v 0): up to <see cref="MaxWindows"/> squares <see cref="WindowShare"/> of the texture wide,
        /// the most opaque first and, among the opaque, the brightest (the crystal's lit veins over its dark gaps); and
        /// the texture's glow, the mean of its brightest tenth; and <paramref name="worn"/>, the mean colour of the kept
        /// texels inside the windows picked (what the pieces show on average). <paramref name="cutoff"/> is the alpha
        /// the material's cut keeps (0: every texel counts).
        /// </summary>
        internal static Vector4[] TextureWindows(Color32[]? texels, int size, float cutoff, out Color glow, out Color worn)
        {
            glow = default;
            worn = default;
            int n = size * size;
            if (texels == null || size < 4 || texels.Length < n) return Array.Empty<Vector4>();
            int cut = cutoff <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(cutoff * 255), 1, 255);
            var hist = new int[256];
            var luma = new byte[n];
            var kept = new bool[n];
            int keptCount = 0;
            for (int i = 0; i < n; i++)
            {
                var c = texels[i];
                if (c.a < cut) continue;
                kept[i] = true;
                keptCount++;
                int l = Mathf.Clamp((299 * c.r + 587 * c.g + 114 * c.b) / 1000, 0, 255);
                luma[i] = (byte)l;
                hist[l]++;
            }
            if (keptCount == 0) return Array.Empty<Vector4>();
            int need = Math.Max(1, keptCount / 10), acc = 0, top = 255;
            for (; top > 0; top--) { acc += hist[top]; if (acc >= need) break; }
            float gr = 0, gg = 0, gb = 0;
            int gc = 0;
            for (int i = 0; i < n; i++)
                if (kept[i] && luma[i] >= top) { gr += texels[i].r; gg += texels[i].g; gb += texels[i].b; gc++; }
            glow = new Color(gr / gc / 255f, gg / gc / 255f, gb / gc / 255f, 1f);

            int w = Mathf.Clamp(Mathf.RoundToInt(size * WindowShare), 2, size);
            int step = Math.Max(1, w / 3);
            int per = (size - w) / step + 1;
            var score = new float[per * per];
            var at = new Vector2Int[per * per];
            int count = 0;
            for (int y = 0; y + w <= size; y += step)
                for (int x = 0; x + w <= size; x += step)
                {
                    int k = 0, lsum = 0;
                    for (int yy = y; yy < y + w; yy++)
                        for (int xx = x; xx < x + w; xx++)
                        {
                            int i = yy * size + xx;
                            if (!kept[i]) continue;
                            k++;
                            lsum += luma[i];
                        }
                    float opaque = k / (float)(w * w);
                    float bright = k > 0 ? lsum / (float)k / 255f : 0f;
                    score[count] = (opaque >= .9f ? 2f : opaque) + .5f * bright;
                    at[count++] = new Vector2Int(x, y);
                }
            // the best few by repeated choice (no float sort on a worker path); a window needs half its texels kept
            var picked = new List<Vector4>(MaxWindows);
            var used = new bool[count];
            for (int p = 0; p < MaxWindows; p++)
            {
                int best = -1;
                for (int i = 0; i < count; i++)
                    if (!used[i] && score[i] >= .5f && (best < 0 || score[i] > score[best])) best = i;
                if (best < 0) break;
                used[best] = true;
                float inv = 1f / size;
                picked.Add(new Vector4(at[best].x * inv, at[best].y * inv, w * inv, w * inv));
            }
            // what the pieces show on average: every kept texel of every window picked (each window worn as often)
            float wr = 0, wg = 0, wb = 0;
            int wc = 0;
            foreach (var r in picked)
            {
                int x0 = Mathf.RoundToInt(r.x * size), y0 = Mathf.RoundToInt(r.y * size);
                for (int yy = y0; yy < y0 + w && yy < size; yy++)
                    for (int xx = x0; xx < x0 + w && xx < size; xx++)
                    {
                        int i = yy * size + xx;
                        if (!kept[i]) continue;
                        wr += texels[i].r; wg += texels[i].g; wb += texels[i].b; wc++;
                    }
            }
            if (wc > 0) worn = new Color(wr / wc / 255f, wg / wc / 255f, wb / wc / 255f, 1f);
            return picked.ToArray();
        }

        /// <summary>The vines' restyle skin for the region: the leading crystal leaf texture (its first window), or none.</summary>
        internal static Skin? VineSkin(FloraSet set, Palette palette)
        {
            if (set != FloraSet.Macalania || palette == null || palette.IsEmpty) return null;
            var skins = palette.HasLeaves ? palette.LeafSkins : palette.GroundSkins;
            return skins.Count > 0 ? skins[0] : null;
        }

        // ---- placement rules ----------------------------------------------------------------------------------------

        /// <summary>Natural ground the set grows on; the temple road's paving, wood, walls, props and the sky stay clear.</summary>
        internal static bool GrowsOn(SceneKind kind) => kind is SceneKind.GroundCrystal or SceneKind.GroundIce
            or SceneKind.GroundSoil or SceneKind.GroundRock or SceneKind.GroundGrass or SceneKind.Mound;

        /// <summary>Leaves, sprays and flowers need a leafy room and ground that is not ice.</summary>
        private static bool Leafy(SceneKind kind, Palette palette) =>
            palette.HasLeaves && kind != SceneKind.GroundIce && kind != SceneKind.Water;

        /// <summary>The patch facts at a place (lengths in metres): the walk field gives the distance from the walkable
        /// area and the floor's height; beyond the field's rectangle the distance keeps growing. The room's cameras follow
        /// the walk path, so the camera's distance is the walk's.</summary>
        internal static ScenePatch PatchAt(RoomMap.WalkGeometry floor, Vector3 at, Vector3 normal)
        {
            var f = floor.SampleField(at.x, at.z);
            var r = floor.FieldRect;
            float dx = Mathf.Max(0, Mathf.Max(r.x - at.x, at.x - (r.x + r.z)));
            float dz = Mathf.Max(0, Mathf.Max(r.y - at.z, at.z - (r.y + r.w)));
            float away = (f.x + Mathf.Sqrt(dx * dx + dz * dz)) / FoliageGrass.UnitsPerMetre;
            float ny = normal.sqrMagnitude > 1e-12f ? normal.normalized.y : 1f;
            return new ScenePatch
            {
                Slope = 1f - Mathf.Clamp01(ny),
                AboveWalk = (at.y - f.y) / FoliageGrass.UnitsPerMetre,
                FromWalk = away,
                FromCamera = away,
                Shelter = 0f,
                Light = 1f,
            };
        }

        /// <summary>Within reach of the floor: no deck or canopy top far above it (a little higher further out, as a
        /// bank rises from the path), down to a lower forest floor or lake bed below it.</summary>
        internal static bool InReach(in ScenePatch p) =>
            p.AboveWalk <= Mathf.Min(6f, 2f + .25f * p.FromWalk) && p.AboveWalk >= -25f;

        /// <summary>Far ground (a wide valley seen across) keeps nearly half: the budget goes where the eye is, but the
        /// distance still reads as grown over.</summary>
        private static float Far(float fromWalk) => 1f - .55f * Smooth(22f, 50f, fromWalk);

        /// <summary>Ground well below the walk floor (a lower forest floor seen from the paths above) keeps a third: from
        /// above the pieces read small, and a wide floor down there would take the budget from the path's sides.</summary>
        private static float Below(float aboveWalk) => 1f - .68f * Smooth(3f, 12f, -aboveWalk);

        /// <summary>The edge band: shards gather 0.6-7 m out from the walkable area's edge.</summary>
        private static float EdgeBand(float fromWalk) => Smooth(.6f, 1.8f, fromWalk) * (1f - Smooth(4.5f, 7f, fromWalk));

        // per kind: pieces per m² at density 1 (high quality), and the most the density can reach (for thinning).
        // Fewer, larger pieces: a carpet of small ones is lost at the game camera's distance and fills the cap first.
        private static readonly float[] Rates = { .95f, .36f, .16f, .16f, .22f };
        // lane B532: rooted grows no leaf carpet and fewer, larger clusters; accents only small pieces
        private static readonly float[] RootedRates = { 0f, .14f, .06f, .10f, .12f };
        private static readonly float[] AccentRates = { 0f, 0f, .10f, .05f, .12f };
        /// <summary>Rooted shards gather in groups: the most the group noise raises their density.</summary>
        private const float ClusterPeak = 2.2f;
        private const float ShardBand = 5f, WaterMoteRate = .45f;
        private static readonly float[] Peaks = { 1.6f, 1.6f, 3.2f, 1.6f + ShardBand, 1.6f };

        private static float Rate(int kind, SceneKind anchor, Palette palette, CrystalLook look)
        {
            if (anchor == SceneKind.Water) return kind == Mote ? WaterMoteRate * (look >= CrystalLook.Rooted ? .5f : 1f) : 0f;
            if (kind <= Flower && !Leafy(anchor, palette)) return 0f;
            return look == CrystalLook.Rooted ? RootedRates[kind] : look == CrystalLook.Accents ? AccentRates[kind] : Rates[kind];
        }

        private static float Peak(int kind, SceneKind anchor, CrystalLook look) =>
            anchor == SceneKind.Water ? 1f : Peaks[kind] * (kind == Shard && look == CrystalLook.Rooted ? ClusterPeak : 1f);

        /// <summary>The density of one kind at a patch (0 .. its peak).</summary>
        private static float DensityOf(int kind, in ScenePatch p, Vector3 at, SceneKind anchor, CrystalLook look)
        {
            if (!InReach(p)) return 0f;
            float far = Far(p.FromWalk) * Below(p.AboveWalk);
            if (anchor == SceneKind.Water) return Smooth(.5f, 3f, p.FromWalk) * far;
            switch (kind)
            {
                case Cover: return ScenePatchRules.Density(p) * far;
                case Spray: return ScenePatchRules.Density(p) * Smooth(1.5f, 4.5f, p.FromWalk) * far;
                case Flower:
                {
                    float cluster = Mathf.Lerp(.25f, 2f, Smooth(.5f, .72f, FloraRng.PatchNoise(at.x, at.z, .03f, 77)));
                    return ScenePatchRules.Density(p) * cluster * far;
                }
                case Shard:
                {
                    float band = p.Slope <= .7f ? ShardBand * EdgeBand(p.FromWalk) : 0f;
                    // rooted: clusters in groups with open ground between them (a ~30 m noise)
                    float group = look == CrystalLook.Rooted
                        ? Mathf.Lerp(.08f, ClusterPeak, Smooth(.45f, .7f, FloraRng.PatchNoise(at.x, at.z, .02f, 91)))
                        : 1f;
                    return (ScenePatchRules.Density(p, .7f) + band) * far * group;
                }
                default: return ScenePatchRules.Density(p) * far;
            }
        }

        // ---- the set's pieces over a room ---------------------------------------------------------------------------

        /// <summary>
        /// Worker-thread placement over the room's anchors. Nothing for the general set (<see cref="FloraSet.Default"/>,
        /// Kilika and every other region) or a room without crystal or ice textures. <paramref name="accept"/> refuses
        /// ground places (the runtime's water test); motes over water anchors are never refused by it.
        /// </summary>
        internal static BuiltData ComputeData(FloraSet set, IReadOnlyList<Anchor> anchors, Palette palette,
            RoomMap.WalkGeometry? floor, float? waterLevel, bool high, Func<Vector3, bool>? accept = null,
            CrystalLook look = CrystalLook.Current)
        {
            var result = new BuiltData();
            if (set != FloraSet.Macalania || look == CrystalLook.Lake || look == CrystalLook.Forest || anchors == null || anchors.Count == 0 || palette == null || palette.IsEmpty
                || floor == null || floor.FieldSize <= 0)
                return result;
            float quality = high ? 1f : LowRateScale;
            int cap = high ? HighMaxItems : LowMaxItems;

            // pass 1: the expected count (density at each triangle's centre), for one rate scale that fits the cap
            double expected = 0;
            for (int ai = 0; ai < anchors.Count; ai++)
            {
                var an = anchors[ai];
                if (an.Vertices == null || an.Triangles == null) continue;
                for (int t = 0; t + 2 < an.Triangles.Length; t += 3)
                {
                    if (!WorldTriangle(an, t, out var a, out var b, out var c, out var n, out float area)) continue;
                    var centre = (a + b + c) * (1f / 3f);
                    var patch = PatchAt(floor, centre, n);
                    for (int k = 0; k < Kinds; k++)
                    {
                        float rate = Rate(k, an.Kind, palette, look);
                        if (rate > 0) expected += area * rate * quality * DensityOf(k, patch, centre, an.Kind, look);
                    }
                }
            }
            float scale = expected > cap * .92 ? (float)(cap * .92 / expected) : 1f;
            result.Expected = (float)expected;
            result.CapScale = scale;

            // pass 2: per kind, candidates at the kind's peak density thinned to the density at each place
            var lists = new List<Item>[Kinds];
            var mats = new List<int>[Kinds]; // the texture each piece wears (its draw), beside it
            for (int k = 0; k < Kinds; k++) { lists[k] = new List<Item>(); mats[k] = new List<int>(); }
            var perMaterial = new Dictionary<int, int>();
            for (int ai = 0; ai < anchors.Count; ai++)
            {
                var an = anchors[ai];
                if (an.Vertices == null || an.Triangles == null) continue;
                bool water = an.Kind == SceneKind.Water;
                bool hasCol = an.Colours != null && an.Colours.Length == an.Vertices.Length;
                for (int t = 0; t + 2 < an.Triangles.Length; t += 3)
                {
                    if (!WorldTriangle(an, t, out var a, out var b, out var c, out var n, out float area)) continue;
                    var centre = (a + b + c) * (1f / 3f);
                    uint state = FloraRng.SeedAt(centre, t * 31 + ai * 7919 + 404);
                    for (int k = 0; k < Kinds; k++)
                    {
                        float rate = Rate(k, an.Kind, palette, look) * quality * scale;
                        if (rate <= 0) continue;
                        float peak = Peak(k, an.Kind, look);
                        float want = area * rate * peak;
                        int count = (int)want;
                        if (FloraRng.Next(ref state) < want - count) count++;
                        for (int i = 0; i < count; i++)
                        {
                            float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                            float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                            var pos = a * wa + b * wb + c * wc;
                            float keep = FloraRng.Next(ref state) * peak;
                            var patch = PatchAt(floor, pos, n);
                            if (keep >= DensityOf(k, patch, pos, an.Kind, look)) continue;
                            if (!water && accept != null && !accept(pos)) continue;
                            if (water && waterLevel is { } wl && pos.y < wl - 4f) continue;
                            var light = Vector4.one;
                            if (hasCol)
                            {
                                int i0 = an.Triangles[t], i1 = an.Triangles[t + 1], i2 = an.Triangles[t + 2];
                                var col = an.Colours![i0] * wa + an.Colours[i1] * wb + an.Colours[i2] * wc;
                                light = new Vector4(col.r, col.g, col.b, 1f);
                            }
                            lists[k].Add(MakeItem(k, pos, patch, palette, light, ref state, out int wears, look));
                            mats[k].Add(wears);
                            perMaterial[an.MaterialIndex] = perMaterial.TryGetValue(an.MaterialIndex, out int pm) ? pm + 1 : 1;
                        }
                    }
                }
            }

            // over the cap after all (the estimate is per triangle centre): thin evenly by each piece's own hash
            int total = 0;
            for (int k = 0; k < Kinds; k++) total += lists[k].Count;
            if (total > cap)
            {
                float keepShare = cap / (float)total;
                for (int k = 0; k < Kinds; k++)
                {
                    var l = lists[k];
                    var lm = mats[k];
                    int w = 0;
                    for (int i = 0; i < l.Count; i++)
                        if ((FloraRng.Hash((uint)(i * 2654435761u) ^ (uint)(l[i].Seed * 16777216f)) >> 8) * (1f / 16777216f) < keepShare)
                        {
                            l[w] = l[i];
                            lm[w++] = lm[i];
                        }
                    l.RemoveRange(w, l.Count - w);
                    lm.RemoveRange(w, lm.Count - w);
                }
                total = 0;
                for (int k = 0; k < Kinds; k++) total += lists[k].Count;
                for (int k = Kinds - 1; k >= 0 && total > cap; k--)
                {
                    int drop = Math.Min(total - cap, lists[k].Count);
                    lists[k].RemoveRange(lists[k].Count - drop, drop);
                    mats[k].RemoveRange(mats[k].Count - drop, drop);
                    total -= drop;
                }
            }

            // each kind's pieces texture by texture (one draw each), the textures in the palette's order, untextured last
            var order = new List<Skin>();
            order.AddRange(palette.LeafSkins);
            order.AddRange(palette.GroundSkins);
            for (int k = 0; k < Kinds; k++)
            {
                result.KindStart[k] = result.AllItems.Count;
                result.KindCount[k] = lists[k].Count;
                var done = new HashSet<int>();
                for (int si = 0; si <= order.Count; si++)
                {
                    int mat = si < order.Count ? order[si].MaterialIndex : -1;
                    if (si < order.Count && mat < 0) continue;
                    if (!done.Add(mat)) continue;
                    int start = result.AllItems.Count;
                    for (int i = 0; i < lists[k].Count; i++)
                        if (mats[k][i] == mat) result.AllItems.Add(lists[k][i]);
                    int n = result.AllItems.Count - start;
                    if (n == 0) continue;
                    var skin = si < order.Count ? order[si] : null;
                    result.Groups.Add(new Group
                    {
                        Kind = k,
                        MaterialIndex = mat,
                        Start = start,
                        Count = n,
                        // leaves, sprays and flowers show their windows as the texture draws them (tone against the
                        // texture's mean: the lit windows read luminous, as the room's crystal cards do); a shard tones
                        // against the windows it wears, so it averages to its ground and never outshines it
                        Mean = skin == null ? Vector4.one : (Vector4)(k == Shard ? skin.Worn : skin.Mean),
                        Glow = skin != null ? (Vector4)skin.Glow : (Vector4)palette.Glow,
                    });
                }
            }
            foreach (var g in result.Groups) result.Cells.Add(result.AllItems, g.Start, g.Count, PieceVertices[g.Kind], b => b.Position, Reach);
            int best = 0;
            foreach (var kv in perMaterial)
                if (kv.Value > best || (kv.Value == best && kv.Key < result.FogMaterialIndex)) { best = kv.Value; result.FogMaterialIndex = kv.Key; }
            return result;
        }

        private static Item MakeItem(int kind, Vector3 pos, in ScenePatch patch, Palette palette, Vector4 light, ref uint state,
            out int material, CrystalLook look = CrystalLook.Current)
        {
            var it = new Item { Position = pos, Seed = FloraRng.Next(ref state), Kind = kind, Light = light, Window = new Vector4(0, 0, 1, 1) };
            float u = FloraRng.Next(ref state), v = FloraRng.Next(ref state), w = FloraRng.Next(ref state);
            bool leafy = palette.HasLeaves;
            var leaves = leafy ? palette.Leaves : palette.Grounds;
            var leafSkins = leafy ? palette.LeafSkins : palette.GroundSkins;
            bool hasGround = palette.Grounds.Count > 0;
            var grounds = hasGround ? palette.Grounds : palette.Leaves;
            var groundSkins = hasGround ? palette.GroundSkins : palette.LeafSkins;
            Skin? skin = null;
            float lift = 0f;
            switch (kind)
            {
                case Cover:
                {
                    int i = PickIndex(leaves.Count, w);
                    skin = SkinAt(leafSkins, i);
                    it.Scale = Mathf.Lerp(1.3f, 2.3f, u) * (1f + .5f * Smooth(3f, 22f, patch.FromWalk));
                    it.Colour = Vary(leaves[i], Mathf.Lerp(.85f, 1.15f, v), Mathf.Lerp(.72f, 1.08f, FloraRng.Next(ref state)));
                    lift = .7f;
                    break;
                }
                case Spray:
                {
                    int i = PickIndex(leaves.Count, w);
                    skin = SkinAt(leafSkins, i);
                    it.Scale = Mathf.Lerp(1.1f, 1.9f, u) * (1f + .45f * Smooth(5f, 26f, patch.FromWalk)) * (look == CrystalLook.Rooted ? 1.2f : 1f);
                    it.Colour = Vary(leaves[i], Mathf.Lerp(.9f, 1.2f, v), Mathf.Lerp(.8f, 1.1f, FloraRng.Next(ref state)));
                    lift = .7f;
                    break;
                }
                case Flower:
                {
                    int i = PickIndex(leaves.Count, w);
                    skin = SkinAt(leafSkins, i);
                    it.Scale = Mathf.Lerp(1.1f, 1.6f, u);
                    // petals in the texture's own brightest colour (or the palette's glow without a read texture)
                    var c = skin is { MaterialIndex: >= 0 } ? skin.Glow : palette.Glow;
                    it.Colour = Vary(c, Mathf.Lerp(.65f, 1f, v), 1f);
                    lift = .7f;
                    break;
                }
                case Shard:
                {
                    int i = PickIndex(grounds.Count, w);
                    skin = SkinAt(groundSkins, i);
                    it.Scale = look == CrystalLook.Rooted ? Mathf.Lerp(1.3f, 2.6f, u) * (1f + .25f * EdgeBand(patch.FromWalk))
                        : look == CrystalLook.Accents ? Mathf.Lerp(.45f, .85f, u)
                        : Mathf.Lerp(.9f, 2.0f, u) * (1f + .2f * EdgeBand(patch.FromWalk));
                    // rooted: bedded deeper, so a cluster grows out of the ground rather than standing on it
                    if (look == CrystalLook.Rooted) it.Position = pos + Vector3.down * (.9f * it.Scale);
                    // never lighter than the ground it breaks from (a lighter shard reads as added)
                    it.Colour = Vary(grounds[i], Mathf.Lerp(.8f, 1.1f, v), Mathf.Lerp(.75f, 1.0f, FloraRng.Next(ref state)));
                    // a shard is crystal too: a little of the light the room gives its crystal cards, mostly its
                    // ground's (none of it: a black blade against a lit bank; most of it: a lamp)
                    lift = .3f;
                    break;
                }
                default:
                    it.Position = pos + Vector3.up * Mathf.Lerp(6f, 28f, u);
                    it.Extra = new Vector2(Mathf.Lerp(2.5f, 8f, v), Mathf.Lerp(1f, 3f, w));
                    it.Scale = Mathf.Lerp(.7f, 1.3f, FloraRng.Next(ref state));
                    it.Colour = Vary(palette.Glow, Mathf.Lerp(.45f, .85f, FloraRng.Next(ref state)), 1f);
                    break;
            }
            material = -1;
            if (skin != null && skin.MaterialIndex >= 0 && skin.Windows.Length > 0)
            {
                material = skin.MaterialIndex;
                int wi = Math.Min((int)(FloraRng.Next(ref state) * skin.Windows.Length), skin.Windows.Length - 1);
                it.Window = skin.Windows[wi];
            }
            it.Light = Lift(light, skin, lift);
            return it;
        }

        private static Skin? SkinAt(List<Skin> skins, int i) => i >= 0 && i < skins.Count ? skins[i] : null;

        /// <summary>
        /// Crystal leaves carry the light the room gives its own crystal cards (their baked vertex colour), never less
        /// than the ground's where they stand: the game's luminous leaves sit in the blue light, not as silhouettes
        /// against it. <paramref name="share"/> 0 keeps the ground's light.
        /// </summary>
        internal static Vector4 Lift(Vector4 ground, Skin? skin, float share)
        {
            if (skin == null || !skin.HasLight || share <= 0f) return ground;
            var l = skin.Light;
            return new Vector4(Mathf.Max(ground.x, Mathf.Lerp(ground.x, l.r, share)), Mathf.Max(ground.y, Mathf.Lerp(ground.y, l.g, share)),
                Mathf.Max(ground.z, Mathf.Lerp(ground.z, l.b, share)), 1f);
        }

        /// <summary>The leading colour most often, the others less.</summary>
        private static int PickIndex(int count, float u)
        {
            int i = u < .55f ? 0 : u < .8f ? 1 : u < .92f ? 2 : 3;
            return Math.Min(i, count - 1);
        }

        /// <summary>The same hue: only saturation and value change (a grey stays grey).</summary>
        private static Vector4 Vary(Color c, float saturation, float value)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            s = Mathf.Clamp(s * saturation, Mathf.Min(s, .1f), 1f);
            v = Mathf.Clamp(v * value, .04f, 1f);
            var o = Color.HSVToRGB(h, s, v);
            return new Vector4(o.r, o.g, o.b, 1f);
        }

        /// <summary>A world triangle facing up enough to stand on (a ground drawn wound downwards counts), area in m².</summary>
        private static bool WorldTriangle(in Anchor an, int t, out Vector3 a, out Vector3 b, out Vector3 c, out Vector3 n, out float area)
        {
            int i0 = an.Triangles[t], i1 = an.Triangles[t + 1], i2 = an.Triangles[t + 2];
            a = b = c = n = default;
            area = 0;
            var v = an.Vertices;
            if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= v.Length || i1 >= v.Length || i2 >= v.Length) return false;
            var m = an.LocalToWorld;
            a = m.MultiplyPoint3x4(v[i0]);
            b = m.MultiplyPoint3x4(v[i1]);
            c = m.MultiplyPoint3x4(v[i2]);
            var cross = Vector3.Cross(b - a, c - a);
            float len = cross.magnitude;
            if (len < 1e-6f || float.IsNaN(len)) return false;
            n = cross / len;
            var normals = an.Normals;
            if (normals != null && normals.Length == v.Length)
            {
                var vn = m.inverse.transpose.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                if (Vector3.Dot(vn, n) < 0) n = -n;
            }
            else if (n.y < 0) n = -n;
            if (n.y < .3f) return false;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            area = len * .5f * invUnit2;
            return true;
        }

        /// <summary>The general vines' restyle for the region: crystal strands in the room's leading crystal colour.
        /// w is 0 (off: the general green vines, Kilika's) outside a region set or without crystal colours.</summary>
        internal static Vector4 VineTint(FloraSet set, Palette palette)
        {
            if (set != FloraSet.Macalania || palette == null || palette.IsEmpty) return Vector4.zero;
            var c = palette.HasLeaves ? palette.Leaves[0] : palette.Grounds[0];
            return new Vector4(c.r, c.g, c.b, 1f);
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        // ---- original faceted pieces (world units: 10 = 1 m) ----------------------------------------------------------

        internal static PieceData Piece(int kind)
        {
            var d = new PieceData();
            switch (kind)
            {
                case Cover: LeafRosette(d); break;
                case Spray: CrystalSpray(d); break;
                case Flower: LuminousFlower(d); break;
                case Shard: ShardCluster(d); break;
                default: MoteGem(d); break;
            }
            ProjectUvs(d);
            return d;
        }

        /// <summary>
        /// Texture coordinates for every face (0..1 across the piece's texture window): each facet takes the plane it
        /// faces most (a leaf's top from above, a blade or shard side from the side), scaled by the piece's largest
        /// extent so the texture keeps its proportions and a leaf shows one continuous patch of the crystal.
        /// </summary>
        internal static void ProjectUvs(PieceData d)
        {
            d.Uvs.Clear();
            if (d.Vertices.Count == 0) return;
            var lo = d.Vertices[0];
            var hi = lo;
            foreach (var v in d.Vertices) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
            var size = hi - lo;
            float extent = Mathf.Max(1e-4f, Mathf.Max(size.x, Mathf.Max(size.y, size.z)));
            for (int f = 0; f + 2 < d.Vertices.Count; f += 3)
            {
                var n = d.Normals[f];
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                for (int j = 0; j < 3; j++)
                {
                    var q = (d.Vertices[f + j] - lo) / extent;
                    d.Uvs.Add(ay >= ax && ay >= az ? new Vector2(q.x, q.z) : ax >= az ? new Vector2(q.z, q.y) : new Vector2(q.x, q.y));
                }
            }
        }

        private static Color W(float weight, float ao, float glow) => new Color(weight, ao, glow, 1f);

        /// <summary>One flat-shaded facet; its normal faces <paramref name="outward"/> (the pieces draw both sides).</summary>
        private static void Facet(PieceData d, Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc, Vector3 outward)
        {
            var n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) n = outward;
            n.Normalize();
            if (Vector3.Dot(n, outward) < 0)
            {
                n = -n;
                (b, c) = (c, b);
                (cb, cc) = (cc, cb);
            }
            int i = d.Vertices.Count;
            d.Vertices.Add(a); d.Vertices.Add(b); d.Vertices.Add(c);
            d.Normals.Add(n); d.Normals.Add(n); d.Normals.Add(n);
            d.Colours.Add(ca); d.Colours.Add(cb); d.Colours.Add(cc);
            d.Indices.Add(i); d.Indices.Add(i + 1); d.Indices.Add(i + 2);
        }

        /// <summary>Six arching crystal leaves, each a creased diamond (4 facets): 24 triangles, ~0.3 m across at scale 1
        /// (placed at 1.3-3.1, so 0.4-0.9 m).</summary>
        private static void LeafRosette(PieceData d)
        {
            const int leaves = 6;
            for (int j = 0; j < leaves; j++)
            {
                float ang = j * (Mathf.PI * 2f / leaves) + (j % 2) * .35f;
                float len = j % 2 == 0 ? 3.4f : 2.7f;
                var fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                var right = new Vector3(-fwd.z, 0f, fwd.x);
                var basePt = fwd * .15f;
                var mid = fwd * (len * .45f) + Vector3.up * (len * .42f);
                var left = mid - right * (len * .2f);
                var rightPt = mid + right * (len * .2f);
                var ridge = mid + Vector3.up * (len * .09f);
                var tip = fwd * len + Vector3.up * (len * .30f);
                Color cb = W(0f, .55f, 0f), cm = W(.5f, .82f, .10f), ct = W(1f, 1f, .42f);
                var outward = (Vector3.up + fwd * .3f).normalized;
                Facet(d, basePt, left, ridge, cb, cm, cm, outward);
                Facet(d, basePt, ridge, rightPt, cb, cm, cm, outward);
                Facet(d, left, tip, ridge, cm, ct, cm, outward);
                Facet(d, ridge, tip, rightPt, cm, ct, cm, outward);
            }
        }

        /// <summary>Four tall crystal blades leaning out, each ridged (6 facets): 24 triangles, ~0.9 m tall at scale 1
        /// (placed at 1.1-2.5).</summary>
        private static void CrystalSpray(PieceData d)
        {
            const int blades = 4;
            for (int j = 0; j < blades; j++)
            {
                float ang = j * (Mathf.PI * 2f / blades) + .4f * j * j;
                float h = 7.5f + 2.5f * ((j * 7) % 4) / 3f;
                float half = .55f;
                var fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                var right = new Vector3(-fwd.z, 0f, fwd.x);
                Vector3 Axis(float t) => fwd * (h * .22f * t * t + .2f) + Vector3.up * (h * t);
                var c0 = Axis(0f);
                var c1 = Axis(.5f);
                var tip = Axis(1f);
                var l0 = c0 - right * half; var r0 = c0 + right * half; var k0 = c0 + fwd * (half * .6f);
                var l1 = c1 - right * (half * .75f); var r1 = c1 + right * (half * .75f); var k1 = c1 + fwd * (half * .45f);
                Color w0 = W(0f, .55f, 0f), w1 = W(.5f, .85f, .14f), wt = W(1f, 1f, .5f);
                var outward = fwd;
                Facet(d, l0, k0, k1, w0, w0, w1, outward);
                Facet(d, l0, k1, l1, w0, w1, w1, outward);
                Facet(d, k0, r0, r1, w0, w0, w1, outward);
                Facet(d, k0, r1, k1, w0, w1, w1, outward);
                Facet(d, l1, k1, tip, w1, w1, wt, outward);
                Facet(d, k1, r1, tip, w1, w1, wt, outward);
            }
        }

        /// <summary>A slender stem, five glowing petals and a glowing bud: 18 triangles, ~0.25 m tall.</summary>
        private static void LuminousFlower(PieceData d)
        {
            const float h = 2.4f, sw = .06f;
            Color s0 = W(0f, .6f, 0f), s1 = W(.8f, .9f, 0f);
            for (int q = 0; q < 2; q++)
            {
                var axis = q == 0 ? Vector3.right : Vector3.forward;
                var side = q == 0 ? Vector3.forward : Vector3.right;
                var a = -axis * sw; var b = axis * sw;
                var c = axis * (sw * .6f) + Vector3.up * h; var e = -axis * (sw * .6f) + Vector3.up * h;
                Facet(d, a, b, c, s0, s0, s1, side);
                Facet(d, a, c, e, s0, s1, s1, side);
            }
            var top = Vector3.up * h;
            var petal = W(1f, 1f, 1f);
            for (int p = 0; p < 5; p++)
            {
                float ang = p * (Mathf.PI * 2f / 5f);
                Vector3 Dir(float a) => new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var left = top + Dir(ang - .35f) * .55f + Vector3.up * .15f;
                var right = top + Dir(ang + .35f) * .55f + Vector3.up * .15f;
                var tip = top + Dir(ang) * 1.1f + Vector3.up * .35f;
                Facet(d, top, left, tip, s1, petal, petal, Vector3.up);
                Facet(d, top, tip, right, s1, petal, petal, Vector3.up);
            }
            var bud = top + Vector3.up * .32f;
            for (int s = 0; s < 4; s++)
            {
                float a0 = s * Mathf.PI * .5f, a1 = (s + 1) * Mathf.PI * .5f;
                var p0 = top + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * .22f + Vector3.up * .06f;
                var p1 = top + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * .22f + Vector3.up * .06f;
                var outward = (new Vector3(Mathf.Cos(a0 + Mathf.PI * .25f), 0f, Mathf.Sin(a0 + Mathf.PI * .25f)) + Vector3.up).normalized;
                Facet(d, p0, p1, bud, petal, petal, petal, outward);
            }
        }

        /// <summary>Three pointed four-sided crystals leaning apart, bedded in the ground: 36 triangles, up to ~0.5 m.</summary>
        private static void ShardCluster(PieceData d)
        {
            float[] heights = { 5f, 3.6f, 2.6f }, radii = { .55f, .42f, .35f }, offsets = { .2f, .75f, .9f };
            float[] dirs = { .3f, 2.4f, 4.3f }, leans = { .18f, .42f, .5f };
            for (int s = 0; s < 3; s++)
            {
                var outDir = new Vector3(Mathf.Cos(dirs[s]), 0f, Mathf.Sin(dirs[s]));
                var baseC = outDir * offsets[s] + Vector3.down * .4f;
                var axis = (Vector3.up + outDir * leans[s]).normalized;
                var side = Vector3.Cross(axis, outDir).normalized;
                var front = Vector3.Cross(side, axis).normalized;
                float h = heights[s], r = radii[s];
                var shoulder = baseC + axis * (h * .75f);
                var apex = baseC + axis * h;
                var ring0 = new Vector3[4];
                var ring1 = new Vector3[4];
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI * .5f + s * .4f;
                    var o = side * Mathf.Cos(a) + front * Mathf.Sin(a);
                    ring0[i] = baseC + o * r;
                    ring1[i] = shoulder + o * (r * .9f);
                }
                Color cb = W(0f, .6f, 0f), cs = W(.15f, .92f, .16f), ca = W(.2f, 1f, .5f);
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) % 4;
                    float am = (i + .5f) * Mathf.PI * .5f + s * .4f;
                    var outward = side * Mathf.Cos(am) + front * Mathf.Sin(am);
                    Facet(d, ring0[i], ring0[j], ring1[j], cb, cb, cs, outward);
                    Facet(d, ring0[i], ring1[j], ring1[i], cb, cs, cs, outward);
                    Facet(d, ring1[i], ring1[j], apex, cs, cs, ca, (outward + axis).normalized);
                }
            }
        }

        /// <summary>A tiny glowing octahedron: 8 triangles.</summary>
        private static void MoteGem(PieceData d)
        {
            const float r = .6f;
            var g = W(1f, 1f, 1f);
            var top = Vector3.up * r;
            var bottom = Vector3.down * r;
            var ring = new[] { Vector3.right * r, Vector3.forward * r, Vector3.left * r, Vector3.back * r };
            for (int i = 0; i < 4; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % 4];
                var mid = (a + b) * .5f;
                Facet(d, a, b, top, g, g, g, (mid + top).normalized);
                Facet(d, a, b, bottom, g, g, g, (mid + bottom).normalized);
            }
        }

        // ---- the GPU side ---------------------------------------------------------------------------------------------

        private static readonly int ItemsId = Shader.PropertyToID("_CrystalItems");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int UvOffsetId = Shader.PropertyToID("_UvOffset");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int SkinMeanId = Shader.PropertyToID("_SkinMean");
        private static readonly int SkinGlowId = Shader.PropertyToID("_SkinGlow");
        private static readonly int TexturedId = Shader.PropertyToID("_Textured");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");
        private static readonly int LookId = Shader.PropertyToID("_CrystalLook");

        private sealed class Draw
        {
            public int Kind, Start, Count;
            public Material? Source;
            public Vector4 Mean, Glow;
            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
        }

        private readonly Material? _material;
        private readonly Mesh?[] _meshes = new Mesh?[Kinds];
        private readonly List<Draw> _draws = new List<Draw>();
        private readonly Stack<Draw> _spare = new Stack<Draw>();
        private readonly int[] _count = new int[Kinds];
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;
        private float _fog = 1f;

        public float MaxDistance { get; set; } = 720f;
        public int Total { get; private set; }
        public int CountOf(int kind) => kind >= 0 && kind < Kinds ? _count[kind] : 0;
        /// <summary>Draws queued per frame (kinds × the textures they wear).</summary>
        public int DrawCount => _draws.Count;
        /// <summary>Pieces wearing one of the room's textures (the rest wear their mean colour alone).</summary>
        public int TexturedCount { get; private set; }

        public FloraMacalania()
        {
            var shader = Resources.Load<Shader>("FloraCrystal");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
                _material = new Material(shader) { name = "FloraCrystal", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            for (int k = 0; k < Kinds; k++) _meshes[k] = BuildMesh(Piece(k), k);
        }

        private static Mesh BuildMesh(PieceData p, int kind)
        {
            var m = new Mesh { name = "FloraCrystal" + kind, hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(p.Vertices);
            m.SetNormals(p.Normals);
            m.SetColors(p.Colours);
            m.SetUVs(0, p.Uvs);
            m.SetTriangles(p.Indices, 0);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            m.UploadMeshData(true);
            return m;
        }

        /// <summary>Main-thread GPU upload of the worker's pieces; each group draws with its texture's material, and the
        /// fog follows the ground they took most from.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material> materials)
        {
            Clear();
            if (data == null || data.AllItems.Count == 0 || _material == null) return;
            for (int k = 0; k < Kinds; k++) _count[k] = data.KindCount[k];
            Total = data.AllItems.Count;
            _fog = 1f;
            int fi = data.FogMaterialIndex;
            if (fi >= 0 && fi < materials.Count && materials[fi] is { } src)
                _fog = src.IsKeywordEnabled("FFX_FOG") ? (src.HasProperty(FogEffectId) ? src.GetFloat(FogEffectId) : 1f) : 0f;
            foreach (var g in data.Groups)
            {
                if (g.Count <= 0) continue;
                var d = _spare.Count > 0 ? _spare.Pop() : new Draw();
                d.Kind = g.Kind;
                d.Start = g.Start;
                d.Count = g.Count;
                d.Mean = g.Mean;
                d.Glow = g.Glow;
                d.Source = g.MaterialIndex >= 0 && g.MaterialIndex < materials.Count ? materials[g.MaterialIndex] : null;
                if (d.Source != null && d.Source.HasProperty(TexId) && d.Source.GetTexture(TexId) != null) TexturedCount += g.Count;
                d.Block.Clear();
                _draws.Add(d);
            }
            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllItems.Count, Stride) { name = "FloraCrystal" };
            _buffer.SetData(data.AllItems);
            _cells = data.Cells;
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_buffer == null || _material == null || Total == 0) return;
            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                var mesh = _meshes[d.Kind];
                if (d.Count <= 0 || mesh == null) continue;
                var block = d.Block;
                block.SetBuffer(ItemsId, _buffer);
                float far = Mathf.Max(MaxDistance, 1f);
                block.SetFloat(MaxDistId, far);
                block.SetFloat(FogEffectId, _fog);
                block.SetVector(SkinMeanId, d.Mean);
                block.SetVector(SkinGlowId, d.Glow);
                var src = d.Source;
                var tex = src != null && src.HasProperty(TexId) ? src.GetTexture(TexId) : null;
                // lane B532: the frosted looks wear no texture (their colour is the room's, already with its material colour)
                bool windows = Look == CrystalLook.Current;
                block.SetFloat(LookId, (float)Look);
                block.SetTexture(TexId, tex != null && windows ? tex : Texture2D.whiteTexture);
                block.SetFloat(TexturedId, tex != null && windows ? 1f : 0f);
                block.SetVector(MaterialColourId, windows && src != null && src.HasProperty(MaterialColourId) ? src.GetVector(MaterialColourId) : Vector4.one);
                block.SetVector(UvOffsetId, src != null && src.IsKeywordEnabled("FFX_UV_SCROLL") && src.HasProperty(UvOffsetId)
                    ? src.GetVector(UvOffsetId) : Vector4.zero);
                block.SetVector(EmissivenessId, src != null && src.HasProperty(EmissivenessId) ? src.GetVector(EmissivenessId) : Vector4.zero);
                pass.Add(mesh, _material, _cells, d.Start, d.Count, far, block);
            }
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            Total = 0;
            TexturedCount = 0;
            foreach (var d in _draws) { d.Source = null; _spare.Push(d); }
            _draws.Clear();
            Array.Clear(_count, 0, Kinds);
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            for (int k = 0; k < Kinds; k++)
                if (_meshes[k] != null) { CoreUtils.Destroy(_meshes[k]); _meshes[k] = null; }
        }
    }
}
