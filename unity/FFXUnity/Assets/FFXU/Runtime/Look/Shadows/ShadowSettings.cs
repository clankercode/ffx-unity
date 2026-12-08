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

        private static readonly int Receive = Shader.PropertyToID("_ShadowReceive");

        /// <summary>
        /// A classic material: receives (map surfaces drawn opaque or cut out, and characters) and casts (opaque or cut
        /// out, of characters and the map's objects). Blended materials (glows, shafts, the baked shadow films, cloth
        /// fringes drawn blended) neither cast nor receive. Classic: nothing.
        /// </summary>
        public static void Material(Material m, string kind)
        {
            bool solid = Mathf.Approximately(m.GetFloat("_SrcBlend"), (float)BlendMode.One)
                && Mathf.Approximately(m.GetFloat("_DstBlend"), (float)BlendMode.Zero);
            bool used = !LiveLook.ClassicOnly && solid && (kind == "chr" || kind == "map");
            if (m.HasProperty(Receive)) m.SetFloat(Receive, used ? 1 : 0);
            m.SetShaderPassEnabled("ShadowCaster", used);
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
        /// The caster rule for one placed map part: prop-sized (<see cref="IsPropSized"/>, world bounds) and not a flat
        /// card (<see cref="IsFlatCard"/>, its own axes).
        /// </summary>
        public static bool MapPartCasts(Bounds local, Matrix4x4 localToWorld) =>
            IsPropSized(WorldBoundsSize(local, localToWorld)) && !IsFlatCard(OrientedSize(local, localToWorld));

        /// <summary>
        /// Whether <paramref name="r"/> draws with a map shader that has a caster pass on: the classic map shader, or
        /// the Remastered copies Foliage and Flora swap in on a room's first frame (<c>FFXU/Foliage/Map</c>,
        /// <c>FFXU/Flora/MossMap</c>, lane B65), so switching Shadows on inside a planted room keeps their props.
        /// </summary>
        internal static bool HasMapShadowMaterial(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
                if (m != null && m.shader != null && IsMapShader(m.shader.name) && m.GetShaderPassEnabled("ShadowCaster"))
                    return true;
            return false;
        }

        internal static bool IsMapShader(string name) =>
            name == "FFXU/Classic/Map"
            || (!ClassicMapOnly && (name == "FFXU/Foliage/Map" || name == "FFXU/Flora/MossMap" || name == "FFXU/Flora/PathMap"));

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
                else if (!KeepCards && IsFlatCard(OrientedSize(part.Mesh.bounds, l2w)))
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
