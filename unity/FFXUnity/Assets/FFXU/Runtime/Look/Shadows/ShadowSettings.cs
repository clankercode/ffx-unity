// FFXU (lane R7, shadows): the Shadows setting's levels, the casters and receivers, and the light that casts.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Settings › Graphics › Shadows (<see cref="UserSettings.Shadows"/>, <c>--shadows=off|low|high</c>). Never on in the
    /// Classic look (<see cref="LiveLook"/>): there the light casts nothing, the keyword is off and the pipeline's shadow
    /// fields are the shipped ones. Lane B67: in a run that can switch look, the casters and receivers are set up as for
    /// Remastered whatever the look (with the keyword off they change nothing drawn), so F7 needs no room rebuild.
    /// </summary>
    public static class ShadowSettings
    {
        /// <summary>The level drawn now (Off in Classic, whatever the setting says).</summary>
        public static ShadowLevel Quality { get; private set; }
        public static bool On => Quality != ShadowLevel.Off;

        /// <summary>The level for a setting value under a look: Classic is always Off.</summary>
        public static ShadowLevel Effective(int setting, bool classic) =>
            classic ? ShadowLevel.Off : (ShadowLevel)Mathf.Clamp(setting, 0, 2);

        public static string Label(int setting, bool classic, bool commandLine) => classic
            ? "Off (Classic look)"
            : ((ShadowLevel)Mathf.Clamp(setting, 0, 2)).ToString() + (commandLine ? " (this run)" : "");

        /// <summary>The pipeline values of a level (the asset's runtime copy).</summary>
        public readonly struct Level
        {
            public readonly int Resolution, Cascades;
            public readonly float Distance, Cascade2Split, DepthBias, NormalBias;
            public readonly Vector3 Cascade4Split;
            public readonly SoftShadowQuality Soft;
            public Level(
                int resolution, int cascades, float distance, SoftShadowQuality soft,
                float cascade2Split, Vector3 cascade4Split, float depthBias, float normalBias)
            {
                Resolution = resolution;
                Cascades = cascades;
                Distance = distance;
                Soft = soft;
                Cascade2Split = cascade2Split;
                Cascade4Split = cascade4Split;
                DepthBias = depthBias;
                NormalBias = normalBias;
            }
        }

        /// <summary>
        /// Low and High (game units: a person is about 18 tall). Cascade 0 reaches ~123 u (High) / ~144 u (Low),
        /// keeping the party leader in the sharpest cascade across third-person zooms (~85-95 u) and most fixed field
        /// cameras; biases are calibrated against URP's soft-shadow PCF kernel multiplier (3.5x on High, 1.5x on Low)
        /// so feet stay grounded and thin limbs never collapse in cascade 1/2.
        /// </summary>
        public static Level For(ShadowLevel q) => q == ShadowLevel.High
            ? new Level(2048, 4, 560f, SoftShadowQuality.High, 0.36f, new Vector3(0.22f, 0.45f, 0.72f), 0.14f, 0.14f)
            : new Level(1024, 2, 400f, SoftShadowQuality.Low, 0.36f, new Vector3(0.22f, 0.45f, 0.72f), 0.32f, 0.30f);

        /// <summary>Whether a level needs the pipeline asset changed (a runtime copy; Off changes nothing).</summary>
        public static bool ChangesPipeline(UserSettings s) => Effective(s.Shadows, LiveLook.Classic) != ShadowLevel.Off;

        /// <summary>The shipped URP asset's shadow fields, restored when switching back to Off.</summary>
        private readonly struct PipelineShadows
        {
            public readonly int Resolution, Cascades;
            public readonly float Distance, Cascade2Split, CascadeBorder, DepthBias, NormalBias;
            public readonly Vector3 Cascade4Split;
            public PipelineShadows(UniversalRenderPipelineAsset u)
            {
                Resolution = u.mainLightShadowmapResolution;
                Cascades = u.shadowCascadeCount;
                Distance = u.shadowDistance;
                Cascade2Split = u.cascade2Split;
                Cascade4Split = u.cascade4Split;
                CascadeBorder = u.cascadeBorder;
                DepthBias = u.shadowDepthBias;
                NormalBias = u.shadowNormalBias;
            }
            public void Restore(UniversalRenderPipelineAsset u)
            {
                u.mainLightShadowmapResolution = Resolution;
                u.shadowCascadeCount = Cascades;
                u.shadowDistance = Distance;
                u.cascade2Split = Cascade2Split;
                u.cascade4Split = Cascade4Split;
                u.cascadeBorder = CascadeBorder;
                u.shadowDepthBias = DepthBias;
                u.shadowNormalBias = NormalBias;
            }
        }
        private static UniversalRenderPipelineAsset? _shippedAsset;
        private static PipelineShadows _shipped;

        /// <summary>
        /// Applies the level: the runtime copy of the pipeline asset (<paramref name="urp"/>, null while none was made:
        /// Off) gets the level's size, cascades and distance, and restores its shipped values on Off. The light and the
        /// keyword follow in <see cref="ShadowView"/> (Off turns them off immediately).
        /// </summary>
        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.Shadows");

        public static void Apply(UserSettings s, UniversalRenderPipelineAsset? urp)
        {
            using (LiveLookProfile.Enter(ApplySlot))
            {
                Quality = Effective(s.Shadows, LiveLook.Classic);
                if (urp != null && !ReferenceEquals(_shippedAsset, urp)) { _shippedAsset = urp; _shipped = new PipelineShadows(urp); }
                if (Quality == ShadowLevel.Off)
                {
                    if (urp != null && ReferenceEquals(_shippedAsset, urp)) _shipped.Restore(urp);
                    ShadowView.ApplyOff();
                    return;
                }
                if (urp == null) return;
                var l = For(Quality);
                urp.mainLightShadowmapResolution = l.Resolution;
                urp.shadowCascadeCount = l.Cascades;
                urp.shadowDistance = l.Distance;
                urp.cascade2Split = l.Cascade2Split;
                urp.cascade4Split = l.Cascade4Split;
                urp.cascadeBorder = .1f;
                urp.shadowDepthBias = l.DepthBias;
                urp.shadowNormalBias = l.NormalBias;
                Soft = l.Soft;
            }
        }

        internal static SoftShadowQuality Soft { get; private set; } = SoftShadowQuality.High;

        // ---- casters and receivers (ClassicLibrary calls these) ------------------------------------------------------

        private static readonly int Receive = Shader.PropertyToID("_ShadowReceive"), DepthWrite = Shader.PropertyToID("_ZWrite");

        /// <summary>
        /// A classic material: receives (map surfaces drawn opaque or cut out, and characters) and casts (opaque or cut
        /// out, of characters and the map's objects). Blended materials (glows, shafts, the baked shadow films, the
        /// lenses) neither cast nor receive. A character's card (lane B225: hair, fringes and coverage parts, drawn
        /// blended with the depth write) is one of the casters and receivers too, as it was while it was drawn opaque:
        /// <paramref name="card"/> says so (ClassicLibrary knows the material's passes; the state alone cannot tell a
        /// card from a lens). Without it a card took the shadow but cast none, and the 142 models made of cards only
        /// (Tidus's arms and legs among them) lost their shadow on the ground. Lane B401: a map surface the game draws
        /// blended over with a cut and the depth write (<see cref="IsCutSurface"/>: grass tufts, leaf cards, most of
        /// the ground's layers; 2,108 materials in 276 maps) is a solid surface with soft edges, so it takes the shadow
        /// too. Lane B474: it has the shadow caster pass too (clipped by its cut, from both faces where the game draws
        /// it two-sided), so a bridge deck's lattice or a rail of cards throws the shadow of what is drawn; a part
        /// still casts as a whole only with a solid material (<see cref="HasMapShadowMaterial"/>: cut grass tufts and
        /// leaf cards on their own stay off, and the foliage look casts its plants), and the overhead casters
        /// (<see cref="OverheadCasterView"/>) draw the cut and solid triangles over the walk mesh. Classic: nothing.
        /// </summary>
        public static void Material(Material m, string kind, bool card = false)
        {
            bool solid = IsSolid(m);
            bool shadowed = !LiveLook.ClassicOnly && (kind == "chr" || kind == "map");
            bool writes = (m.HasProperty(DepthWrite) && m.GetFloat(DepthWrite) > .5f)
                || (card && m.FindPass(ClassicMaterials.CardCorePassName) >= 0 && m.GetShaderPassEnabled(ClassicMaterials.CardCorePassName));
            bool cut = shadowed && kind == "map" && !LegacyPlants && IsCutSurface(m);
            bool used = shadowed && (solid || card && kind == "chr" && writes || cut && !LegacyOverhead);
            bool receives = used || cut;
            if (m.HasProperty(Receive)) m.SetFloat(Receive, receives ? 1 : 0);
            m.SetShaderPassEnabled("ShadowCaster", used);
        }

        /// <summary>Drawn opaque (One, Zero): the game's solid surfaces.</summary>
        internal static bool IsSolid(Material m) =>
            Mathf.Approximately(m.GetFloat("_SrcBlend"), (float)BlendMode.One) && Mathf.Approximately(m.GetFloat("_DstBlend"), (float)BlendMode.Zero);

        /// <summary>Dev builds: <c>--shadows-no-overhead</c> keeps the rule before lane B474 (cut map surfaces have no
        /// caster pass, no overhead triangles cast; before pictures and the cost A/B).</summary>
        internal static readonly bool LegacyOverhead = BuildFlavor.IsDev && GameSettings.Flag("shadows-no-overhead");

        /// <summary>Dev builds: <c>--shadows-legacy-plants</c> keeps the rule before lane B401 (blended plant cards and
        /// ground neither receive nor cast; before pictures).</summary>
        internal static readonly bool LegacyPlants = BuildFlavor.IsDev && GameSettings.Flag("shadows-legacy-plants");

        /// <summary>
        /// Lane B401: whether the foliage look's copy of a plant material (grass tuft, leaf card, frond, sea plant) casts:
        /// in the Remastered look, when the game's material is a cut surface or a solid one (<see cref="IsCutSurface"/>;
        /// never a glow or a film). The copy receives as the game's material does.
        /// </summary>
        internal static bool PlantCasts(Material classic)
        {
            if (LiveLook.ClassicOnly || LegacyPlants) return false;
            bool solid = Mathf.Approximately(classic.GetFloat("_SrcBlend"), (float)BlendMode.One)
                && Mathf.Approximately(classic.GetFloat("_DstBlend"), (float)BlendMode.Zero);
            return solid || IsCutSurface(classic);
        }

        private static readonly int Cut = Shader.PropertyToID("_AlphaThreshold"), BlendOpId = Shader.PropertyToID("_BlendOp"),
            EmissivenessId = Shader.PropertyToID("_Emissiveness");

        /// <summary>
        /// Lane B401: drawn blended over what is behind (SrcAlpha, OneMinusSrcAlpha, BlendOp.Add) with an alpha cut
        /// above 0 and the depth write: the pixels kept are the surface's own, so a shadow on them is a shadow on the
        /// surface. Additive, subtractive and premultiplied materials (glows, shafts, darkeners), those that leave the
        /// depth alone (films), far/sky-class backdrops (<c>renderQueue</c> 2600..3099 or post-transparent &gt;= 3790),
        /// and self-lit emissive signs/lights (<c>_Emissiveness</c> &gt; 0.25) are not.
        /// </summary>
        internal static bool IsCutSurface(Material m)
        {
            if ((m.renderQueue >= 2600 && m.renderQueue < 3100) || m.renderQueue >= 3790) return false;
            if (m.HasProperty(EmissivenessId))
            {
                var em = m.GetVector(EmissivenessId);
                if (Mathf.Max(em.x, Mathf.Max(em.y, em.z)) > .25f) return false;
            }
            return Mathf.Approximately(m.GetFloat("_SrcBlend"), (float)BlendMode.SrcAlpha)
                && Mathf.Approximately(m.GetFloat("_DstBlend"), (float)BlendMode.OneMinusSrcAlpha)
                && (!m.HasProperty(BlendOpId) || Mathf.Approximately(m.GetFloat(BlendOpId), (float)BlendOp.Add))
                && m.HasProperty(DepthWrite) && m.GetFloat(DepthWrite) > .5f
                && m.IsKeywordEnabled("FFX_ALPHA_TEST") && m.HasProperty(Cut) && m.GetFloat(Cut) > 0;
        }

        /// <summary>
        /// A classic renderer: characters, fiends and their weapons cast; map parts start off and are enabled on the
        /// room's first frame by <see cref="ApplyMapCasters"/> only when prop-sized (walls and ground never cast, even
        /// briefly). Unity's own receive flag is unused (the classic shaders read <c>_ShadowReceive</c>).
        /// </summary>
        public static void Renderer(Renderer r, string kind, long? objectId)
        {
            bool casts = !LiveLook.ClassicOnly && kind == "chr";
            r.shadowCastingMode = casts ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>A map part casts only when it is prop-sized: its placed bounds under this many game units across
        /// (a person is about 18). Every map part carries an object id, cliffs and walls included; their shade is baked.</summary>
        public const float PropSize = 45;

        /// <summary>The world-space AABB size of <paramref name="local"/> under <paramref name="localToWorld"/>
        /// (valid even when a renderer is disabled off-camera, where <c>Renderer.bounds</c> is empty).</summary>
        public static Vector3 WorldBoundsSize(Bounds local, Matrix4x4 localToWorld)
        {
            var e = local.extents;
            float ex = Mathf.Abs(localToWorld.m00) * e.x + Mathf.Abs(localToWorld.m01) * e.y + Mathf.Abs(localToWorld.m02) * e.z;
            float ey = Mathf.Abs(localToWorld.m10) * e.x + Mathf.Abs(localToWorld.m11) * e.y + Mathf.Abs(localToWorld.m12) * e.z;
            float ez = Mathf.Abs(localToWorld.m20) * e.x + Mathf.Abs(localToWorld.m21) * e.y + Mathf.Abs(localToWorld.m22) * e.z;
            return new Vector3(ex * 2, ey * 2, ez * 2);
        }

        /// <summary>True when a map part's placed bounds are non-empty, finite and within <see cref="PropSize"/>.</summary>
        public static bool IsPropSized(Vector3 worldSize)
        {
            if (!float.IsFinite(worldSize.x) || !float.IsFinite(worldSize.y) || !float.IsFinite(worldSize.z)) return false;
            float max = Mathf.Max(worldSize.x, Mathf.Max(worldSize.y, worldSize.z));
            return max > 1e-4f && max <= PropSize;
        }

        /// <summary>Lane B165: a part is a flat card when its thinnest side is at most this many game units...</summary>
        public const float CardThickness = 2;

        /// <summary>...and at most this share of its longest side.</summary>
        public const float CardRatio = .1f;

        /// <summary>
        /// The size of <paramref name="local"/> along the mesh's own axes once placed (an oriented box: a door or a
        /// banner turned 45° about the vertical stays thin, where its world AABB would not).
        /// </summary>
        public static Vector3 OrientedSize(Bounds local, Matrix4x4 localToWorld)
        {
            var s = local.size;
            return new Vector3(
                s.x * ((Vector3)localToWorld.GetColumn(0)).magnitude,
                s.y * ((Vector3)localToWorld.GetColumn(1)).magnitude,
                s.z * ((Vector3)localToWorld.GetColumn(2)).magnitude);
        }

        /// <summary>
        /// Lane B165: a flat card (a door leaf, poster, banner, flag, sign, rug or floor decal: its thinnest side
        /// <see cref="CardThickness"/> units or less and <see cref="CardRatio"/> of its longest or less) never casts.
        /// The painting already shades it, and a sheet with no depth throws a long hard blade across the floor (owner,
        /// lchb13's door) or sits on the floor it lies on. Solid props (crates, pots, barrels, statues) keep casting.
        /// </summary>
        public static bool IsFlatCard(Vector3 size)
        {
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y) || !float.IsFinite(size.z)) return false;
            float min = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
            float max = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            return max > 1e-4f && min <= CardThickness && min <= CardRatio * max;
        }

        /// <summary>
        /// ...and at least this share of its triangle area faces along that thin side (<see cref="SheetShare"/>): a
        /// poster or a door leaf is nearly all front and back, a grille, a gate of bars or a ship's wheel is mostly the
        /// sides of its bars (lane B165 census: those score 0 to 0.31, posters and doors 0.85 to 1).
        /// </summary>
        public const float CardSheetShare = .7f;

        /// <summary>
        /// ...and at most this many triangles per square unit of its face (longest × middle side): low detail. A relief
        /// carved into a slab faces front like a sheet but is dense (lane B165 census).
        /// </summary>
        public const float CardDensity = 1f;

        /// <summary>
        /// The share of a mesh's triangle area whose normal lies within about 25° of axis <paramref name="thinAxis"/>
        /// (0 x, 1 y, 2 z of the mesh), with the mesh's own axes stretched by <paramref name="scale"/> (the placed
        /// size per axis, as <see cref="OrientedSize"/> takes it). 0 for an empty or degenerate mesh.
        /// </summary>
        public static float SheetShare(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, Vector3 scale, int thinAxis)
        {
            double total = 0, facing = 0;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                if ((uint)i0 >= (uint)vertices.Count || (uint)i1 >= (uint)vertices.Count || (uint)i2 >= (uint)vertices.Count) continue;
                var a = Vector3.Scale(vertices[i0], scale);
                var n = Vector3.Cross(Vector3.Scale(vertices[i1], scale) - a, Vector3.Scale(vertices[i2], scale) - a);
                double area = n.magnitude;
                if (!(area > 1e-12)) continue;
                total += area;
                if (Mathf.Abs(n[thinAxis]) > .9f * area) facing += area;
            }
            return total > 0 ? (float)(facing / total) : 0;
        }

        /// <summary>The smallest of <paramref name="size"/>'s three sides: 0 x, 1 y, 2 z.</summary>
        public static int ThinAxis(Vector3 size) => size.x <= size.y ? (size.x <= size.z ? 0 : 2) : (size.y <= size.z ? 1 : 2);

        /// <summary>
        /// The full card test (lane B165): flat by its own axes (<see cref="IsFlatCard(Vector3)"/>), a sheet
        /// (<see cref="CardSheetShare"/>) and low detail (<see cref="CardDensity"/>). Thin but detailed parts (a gate of
        /// bars, a wheel, a carved relief) keep casting.
        /// </summary>
        public static bool IsFlatCard(Vector3 size, float sheetShare, int triangleCount)
        {
            if (!IsFlatCard(size)) return false;
            if (!(sheetShare >= CardSheetShare)) return false;
            // the face is the two longer sides (the thin side is the smallest)
            float face = Mathf.Max(Mathf.Max(size.x * size.y, size.y * size.z), size.x * size.z);
            return triangleCount / Mathf.Max(face, 1e-4f) <= CardDensity;
        }

        /// <summary>
        /// The caster rule for one placed map part from its bounds alone: prop-sized (<see cref="IsPropSized"/>, world
        /// bounds) and not flat by its own axes. <see cref="ApplyMapCasters"/> adds the sheet and detail tests from the
        /// mesh's triangles.
        /// </summary>
        public static bool MapPartCasts(Bounds local, Matrix4x4 localToWorld) =>
            IsPropSized(WorldBoundsSize(local, localToWorld)) && !IsFlatCard(OrientedSize(local, localToWorld));

        /// <summary>
        /// Lane B165: whether a placed, prop-sized map part is a card by its mesh: flat by its own axes, then sheet
        /// share and density from its triangles (all submeshes). An unreadable mesh is never a card: its triangles can't
        /// be told from a gate's or a relief's, so it keeps casting as before lane B165 (B165 review: by bounds alone,
        /// every thin gate, wheel and relief would have gone dark if map meshes were ever uploaded non-readable).
        /// </summary>
        internal static bool IsCardMesh(Mesh mesh, Matrix4x4 localToWorld)
        {
            var bounds = mesh.bounds;
            var size = OrientedSize(bounds, localToWorld);
            if (!IsFlatCard(size)) return false;
            if (!mesh.isReadable) return false;
            var scale = OrientedSize(new Bounds(Vector3.zero, Vector3.one), localToWorld);
            CardVertices.Clear();
            mesh.GetVertices(CardVertices);
            CardTriangles.Clear();
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                if (mesh.GetTopology(sm) != MeshTopology.Triangles) continue;
                CardSubmesh.Clear();
                mesh.GetTriangles(CardSubmesh, sm);
                CardTriangles.AddRange(CardSubmesh);
            }
            float share = SheetShare(CardVertices, CardTriangles, scale, ThinAxis(size));
            return IsFlatCard(size, share, CardTriangles.Count / 3);
        }

        private static readonly List<Vector3> CardVertices = new List<Vector3>();
        private static readonly List<int> CardTriangles = new List<int>();
        private static readonly List<int> CardSubmesh = new List<int>();

        /// <summary>
        /// Whether <paramref name="r"/> draws with a map shader that has a caster pass on: the classic map shader, or
        /// the Remastered copies Foliage and Flora swap in on a room's first frame (<c>FFXU/Foliage/Map</c>,
        /// <c>FFXU/Flora/MossMap</c>, lane B65), so switching Shadows on inside a planted room keeps their props.
        /// </summary>
        internal static bool HasMapShadowMaterial(Renderer r)
        {
            // lane B474: a solid one (cut surfaces cast too now, but only through a part that has a solid surface, or
            // as overhead triangles: a prop of grass cards on its own stays off, as before)
            foreach (var m in r.sharedMaterials)
                if (m != null && m.shader != null && IsMapShader(m.shader.name) && m.GetShaderPassEnabled("ShadowCaster") && IsSolid(m))
                    return true;
            return false;
        }

        /// <summary>Dev builds: <c>--shadows-hair-casts</c> lets hair cards cast as before lane B227 (before pictures).</summary>
        private static readonly bool HairCasts = BuildFlavor.IsDev && GameSettings.Flag("shadows-hair-casts");

        /// <summary>
        /// Lane B227: whether a character material may cast. A card casts (B225 review), but the cards of a submesh that
        /// is all hair do not: a hair card's shadow fell on the hair under it (HD Yuna's cap on her nape strands, a
        /// horizontal shade across the back of the head). Hair keeps taking shadows, and the opaque head under it still
        /// casts, so the character's shadow on the ground keeps its head and body. Classic: nothing casts.
        /// </summary>
        internal static bool CastsCard(bool card, bool hair) => card && !(hair && !HairCasts);

        internal static bool IsMapShader(string name) =>
            name == "FFXU/Classic/Map"
            || (!ClassicMapOnly && (name == "FFXU/Foliage/Map" || name == "FFXU/Flora/MossMap" || name == "FFXU/Flora/PathMap"
                || name == "FFXU/Flora/LakeMap"));

        /// <summary>Dev builds: <c>--shadows-keep-cards</c> lets flat cards cast as before lane B165 (before pictures).</summary>
        private static readonly bool KeepCards = BuildFlavor.IsDev && GameSettings.Flag("shadows-keep-cards");

        /// <summary>How many of the last classified room's prop-sized parts were turned off as flat cards.</summary>
        internal static int LastCards { get; private set; }

        /// <summary>Dev builds: <c>--shadows-classic-map-only</c> keeps the rule before lane B65 (for its before count).</summary>
        private static readonly bool ClassicMapOnly = BuildFlavor.IsDev && GameSettings.Flag("shadows-classic-map-only");

        /// <summary>
        /// Classifies a shown room's map parts from their placed mesh bounds (active or disabled, any submesh):
        /// prop-sized solid map parts cast, larger parts (ground, walls, cliffs) stay off. Returns the count kept.
        /// </summary>
        internal static int ApplyMapCasters(IReadOnlyList<ClassicLibrary.Part> parts, out int dropped)
        {
            dropped = 0;
            LastCards = 0;
            int kept = 0;
            bool allow = !LiveLook.ClassicOnly;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var r = part.Renderer;
                if (r == null) continue;
                if (!allow || !part.Meta.ObjId.HasValue || part.Mesh == null || !HasMapShadowMaterial(r))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    continue;
                }
                var l2w = r.transform.localToWorldMatrix;
                if (!IsPropSized(WorldBoundsSize(part.Mesh.bounds, l2w)))
                { r.shadowCastingMode = ShadowCastingMode.Off; dropped++; }
                else if (!KeepCards && IsCardMesh(part.Mesh, l2w))
                { r.shadowCastingMode = ShadowCastingMode.Off; dropped++; LastCards++; }
                else { r.shadowCastingMode = ShadowCastingMode.On; kept++; }
            }
            return kept;
        }

        private static WeakReference<IReadOnlyList<ClassicLibrary.Part>>? _floorCheckedParts;
        private static int _floorCheckedCount;
        private static bool _floorCheckedResult;

        /// <summary>Clears the cached 3D-floor check (room exit / test reset).</summary>
        internal static void ResetFloorCache()
        {
            _floorCheckedParts = null;
            _floorCheckedCount = 0;
            _floorCheckedResult = false;
        }

        /// <summary>
        /// Lane B149: true when a 3D map carries at least one active, non-sky, non-prop horizontal shadow-receiving floor
        /// surface (weak-cached per map parts list). Hybrid 3D+2D rooms whose 3D model holds only small props, sky domes,
        /// or vertical beams/walls (<c>slik04</c>, <c>swin04</c>) return false so real-time shadows fall back cleanly to
        /// B57 whenever the room's 3D rebuild is not drawing.
        /// </summary>
        internal static bool Has3DFloorReceiver(IReadOnlyList<ClassicLibrary.Part>? parts)
        {
            if (parts == null || parts.Count == 0) return false;
            if (_floorCheckedParts != null && _floorCheckedParts.TryGetTarget(out var cached)
                && ReferenceEquals(cached, parts) && _floorCheckedCount == parts.Count)
                return _floorCheckedResult;
            bool found = false;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.Meta.DobjKind == 1) continue; // sky dome, never a walkable floor
                var r = part.Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || part.Mesh == null) continue;
                var size = WorldBoundsSize(part.Mesh.bounds, r.transform.localToWorldMatrix);
                if (!float.IsFinite(size.x) || !float.IsFinite(size.y) || !float.IsFinite(size.z)) continue;
                float maxXZ = Mathf.Max(size.x, size.z);
                float minXZ = Mathf.Min(size.x, size.z);
                // Must span beyond a prop footprint in XZ and have real horizontal depth (rejects thin vertical walls/beams).
                if (maxXZ <= PropSize || minXZ < 10f || size.y > maxXZ * 1.5f) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m != null && m.HasProperty(Receive) && m.GetFloat(Receive) > 0.5f)
                    {
                        found = true;
                        break;
                    }
                }
                if (found) break;
            }
            _floorCheckedParts = new WeakReference<IReadOnlyList<ClassicLibrary.Part>>(parts);
            _floorCheckedCount = parts.Count;
            _floorCheckedResult = found;
            return found;
        }
    }
}
