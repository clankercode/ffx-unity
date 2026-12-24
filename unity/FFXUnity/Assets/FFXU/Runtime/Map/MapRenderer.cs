#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>One frame of the map's picture: the camera, the picture's size in pixels and its frame.</summary>
    internal struct MapFrame
    {
        public MapPose Pose;
        /// <summary>The picture, in pixels (even numbers).</summary>
        public int Width, Height;
        /// <summary>The room's picture behind it: its size, and how much wider than the frame it looks.</summary>
        public int BaseWidth, BaseHeight;
        public float Overscan;
        /// <summary>The room's size, for the far plane.</summary>
        public float Extent;
        /// <summary>The frame: corner radius and ring width in pixels, ring and vignette strength.</summary>
        public float Corner, Ring, RingStrength, Vignette;
    }

    /// <summary>
    /// Lane B19 (room-animations): the textures of the map's own materials follow their game materials'. A texture
    /// animation (<c>TextureAnimations</c>) gives a game material another frame every game update, a water
    /// material's texture arrives after the room is set, and a room's animations give the material its own texture
    /// back before they destroy their frames. A copy made once when the room was set stood still, and could be
    /// left with a destroyed frame.
    /// </summary>
    internal sealed class SurfaceTextures
    {
        private readonly struct Entry
        {
            public readonly Material Source, Copy;
            public readonly Texture? Last;
            public Entry(Material source, Material copy, Texture? last) { Source = source; Copy = copy; Last = last; }
        }
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private readonly List<Entry> _entries = new();

        /// <summary><paramref name="copy"/> draws <paramref name="source"/>'s texture from now on; returns true when <paramref name="copy"/>'s texture changed.</summary>
        internal bool Add(Material source, Material copy)
        {
            var texture = source.GetTexture(TexId);
            bool changed = !ReferenceEquals(copy.GetTexture(TexId), texture);
            if (changed) copy.SetTexture(TexId, texture);
            _entries.Add(new Entry(source, copy, texture));
            return changed;
        }

        /// <summary>Gives each copy the texture its source has now; how many changed. One comparison a material, nothing allocated.</summary>
        internal int Refresh()
        {
            int changed = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Source == null || e.Copy == null) continue;
                // (a destroyed texture reads as none here, so a copy never keeps one its source no longer has)
                var now = e.Source.GetTexture(TexId);
                if (ReferenceEquals(now, e.Last)) continue;
                e.Copy.SetTexture(TexId, now);
                _entries[i] = new Entry(e.Source, e.Copy, now);
                changed++;
            }
            return changed;
        }

        internal void Clear() => _entries.Clear();
    }

    /// <summary>How the map draws one of the room's materials.</summary>
    public enum SurfaceKind
    {
        /// <summary>Left out: glows, light shafts, anything that does not cover what is behind it.</summary>
        None,
        /// <summary>Drawn whole (a part cut by its texture's alpha still counts).</summary>
        Solid,
        /// <summary>A surface the game blends over the ones below it (ground mixes, planks, decals): drawn after the solid parts, in the game's order.</summary>
        Layer
    }

    /// <summary>
    /// Which of the room's materials the map draws. The game blends many real surfaces (source alpha over the
    /// picture, depth written) only to soften their edges; its glows, shafts and shadows use the very same blend,
    /// so the blend alone cannot tell them apart. What can: a surface writes depth and reaches full alpha, an
    /// overlay stays faint. The map keeps every depth-writing alpha-blended material and cuts it per pixel where
    /// its alpha is under <see cref="LayerCut"/> (full from <see cref="LayerFull"/> up). One more kind of overlay
    /// can reach full alpha, a film of a single flat colour (the lodge's shadows on its floor, a glow's blob shaped
    /// by its alpha): <see cref="Film"/> finds those from the texture's tone.
    /// </summary>
    public static class MapSurfaces
    {
        public const float LayerCut = .5f, LayerFull = .9f;
        /// <summary>A texture is flat when no channel of its colour varies by more than this; a flat one is a shadow under this brightness.</summary>
        public const float FlatRange = .05f, ShadowLight = .25f, ShapedAlpha = .25f;

        public static SurfaceKind Of(BlendMode source, BlendMode destination, BlendOp op, bool writesDepth)
        {
            if (destination == BlendMode.Zero) return SurfaceKind.Solid;
            bool over = destination == BlendMode.OneMinusSrcAlpha && (source == BlendMode.SrcAlpha || source == BlendMode.One) && op == BlendOp.Add;
            return over && writesDepth ? SurfaceKind.Layer : SurfaceKind.None;
        }

        /// <summary>Whether a material uses the classic water shader (drawn as flat water even in the far background class).</summary>
        public static bool IsWater(Material material) => material.shader != null && material.shader.name == "FFXU/Classic/Water";

        /// <summary>One of the world's materials: the water is drawn whole, the map's own family by its blend, nothing else.</summary>
        public static SurfaceKind Of(Material material)
        {
            string family = material.shader != null ? material.shader.name : "";
            if (family == "FFXU/Classic/Water") return SurfaceKind.Solid;
            // lane R6: Remastered plants use FFXU/Foliage/Map; lane R9/R12: Remastered map surfaces use FFXU/Flora/MossMap & FFXU/Flora/PathMap;
            // lane B548: Macalania's frozen lake uses FFXU/Flora/LakeMap
            if (family != "FFXU/Classic/Map" && family != "FFXU/Foliage/Map" && family != "FFXU/Flora/MossMap" && family != "FFXU/Flora/PathMap"
                && family != "FFXU/Flora/LakeMap" || !material.HasProperty("_DstBlend")) return SurfaceKind.None;
            return Of((BlendMode)(int)material.GetFloat("_SrcBlend"), (BlendMode)(int)material.GetFloat("_DstBlend"),
                (BlendOp)(int)material.GetFloat("_BlendOp"), material.GetFloat("_ZWrite") > .5f);
        }

        /// <summary>
        /// Whether a room part is a sky dome, cloud ring or distant horizon shell (<c>m_DObjKind == 1</c> in the
        /// game's map files). Sky parts are never drawn on the map and never widen <see cref="MapRenderer.RoomShell"/>.
        /// </summary>
        public static bool IsSky(long? dobjKind) => dobjKind == 1;

        /// <summary>
        /// Whether a blended material's texture is a film and no surface: one flat colour that is either dark (a
        /// shadow laid over the floor) or shaped only by its alpha (a blob of light or shade). A flat light texture
        /// with a flat alpha is a surface painted by its vertex colours, and stays.
        /// </summary>
        /// <param name="light">The texture's mean brightness, 0..1 as stored.</param>
        /// <param name="range">The widest spread of any colour channel over the texture.</param>
        /// <param name="alphaRange">The spread of its alpha.</param>
        public static bool Film(float light, float range, float alphaRange) =>
            range <= FlatRange && (light < ShadowLight || alphaRange > ShapedAlpha);

        /// <summary>
        /// Two-sided parts above head height are cut only within this distance of the walkable floor (the shader's
        /// rule, <see cref="Opened"/>): a ceiling or an awning over the floor would hide the room, the roof of a
        /// hut beside the path is part of the picture.
        /// </summary>
        public const float OpenMargin = 4;

        /// <summary>Whether a two-sided part's pixel is cut: above <paramref name="cutHeight"/> and over the floor (or within the margin of it).</summary>
        public static bool Opened(float height, float away, float cutHeight, float margin = OpenMargin) => height > cutHeight && away < margin;

        /// <summary>
        /// Whether a pixel at <paramref name="height"/> above the nearest walkable floor and <paramref name="away"/>
        /// horizontally from it survives the map's clip rules (matching <c>MapSurface.shader</c>). Stilts and piers
        /// below the floor (<paramref name="height"/> &lt; 0) are never cut; roofs are cut only where two-sided above
        /// <paramref name="cutHeight"/> over the floor.
        /// </summary>
        public static bool Kept(float height, float away, float reach, float topHeight, bool twoSided, float cutHeight, float margin = OpenMargin) =>
            away <= reach && height <= topHeight && !(twoSided && Opened(height, away, cutHeight, margin));

        /// <summary>How much of what is below a layer's pixel it covers, from its alpha (the shader's rule).</summary>
        public static float Cover(float alpha) => Mathf.Clamp01((alpha - LayerCut) / (LayerFull - LayerCut));
    }

    /// <summary>
    /// Draws the map: the room's real geometry restyled into a picture of its own (never the game's camera or
    /// targets), the walkable floor over it, then each frame the picture carried into the current view, the
    /// markers and the frame. Everything goes through command buffers, with nothing allocated per frame.
    /// </summary>
    internal sealed class MapRenderer : IDisposable
    {
        private static readonly int FieldTex = Shader.PropertyToID("_MapFieldTex"), FieldRect = Shader.PropertyToID("_MapFieldRect"),
            Fade = Shader.PropertyToID("_MapFade"), Params = Shader.PropertyToID("_MapParams"), Viewport = Shader.PropertyToID("_MapViewport"),
            Eye = Shader.PropertyToID("_MapEye"), Dark = Shader.PropertyToID("_MapDark"), Light = Shader.PropertyToID("_MapLight"),
            Back = Shader.PropertyToID("_MapBack"), Water = Shader.PropertyToID("_MapWater"), SceneTex = Shader.PropertyToID("_MapSceneTex"),
            AuxTex = Shader.PropertyToID("_MapAuxTex"), ProbeTex = Shader.PropertyToID("_MapProbeTex"), ProbeLod = Shader.PropertyToID("_MapProbeLod"), BaseTex = Shader.PropertyToID("_MapBaseTex"), Homography = Shader.PropertyToID("_MapHomography"),
            BaseUv = Shader.PropertyToID("_MapBaseUv"), Shape = Shader.PropertyToID("_MapShape"), Ink = Shader.PropertyToID("_MapInk"),
            InkColour = Shader.PropertyToID("_MapInkColour"), RingColour = Shader.PropertyToID("_MapRingColour"),
            FogTex = Shader.PropertyToID("_MapFogTex"), FogRect = Shader.PropertyToID("_MapFogRect"),
            FogStyle = Shader.PropertyToID("_MapFogStyle"), FogClipToPlane = Shader.PropertyToID("_MapFogClipToPlane"),
            FogCensusId = Shader.PropertyToID("_MapFogCensus"), FogDiagId = Shader.PropertyToID("_MapFogDiag");
        private static readonly GlobalKeyword FogKeyword = GlobalKeyword.Create("FFXU_MAP_FOG");

        // the look (sRGB values; the shaders convert): the game UI's sea-glass palette
        internal static readonly Color BackColour = new(.030f, .078f, .102f), DarkColour = new(.060f, .150f, .180f),
            LightColour = new(.520f, .680f, .670f, .40f), WaterColour = new(.060f, .225f, .315f);
        private static readonly Color InkTone = new(.008f, .040f, .058f, .80f), RingTone = new(.520f, .785f, .730f, .95f);

        private readonly struct RoomPart
        {
            public readonly Renderer Renderer;
            public readonly Material?[] Materials;
            public RoomPart(Renderer renderer, Material?[] materials) { Renderer = renderer; Materials = materials; }
        }

        /// <summary>A blended surface: one material of a renderer, at its place in the game's drawing order.</summary>
        private readonly struct RoomLayer
        {
            public readonly Renderer Renderer;
            public readonly Material Material;
            public readonly Texture? SourceTex;
            public readonly int Sub, Queue, Index;
            public RoomLayer(Renderer renderer, Material material, Texture? sourceTex, int sub, int queue, int index)
            {
                Renderer = renderer; Material = material; SourceTex = sourceTex; Sub = sub; Queue = queue; Index = index;
            }
        }

        private sealed class FilmStrip
        {
            public int Frame, Gen;
            public RenderTexture? Rt;
            public Texture[] Textures = Array.Empty<Texture>();
        }

        private readonly CommandBuffer _cmd = new() { name = "FFXU map" };
        private readonly Shader? _surfaceShader;
        private readonly Material _composite, _markers, _floor, _rim, _gate, _slabTop, _slabSide;
        private readonly Mesh _quad;
        private readonly List<RoomPart> _room = new();
        private readonly List<RoomLayer> _layers = new();
        private readonly Dictionary<Material, (Material? Material, bool Layer)> _surfaces = new();
        private readonly SurfaceTextures _textured = new(); // lane B19
        private readonly List<Material> _matScratch = new(); // lane B129: zero-alloc material rebind
        private readonly HashSet<Material> _reboundCopies = new();
        private static readonly int SurfaceTexId = Shader.PropertyToID("_Tex");
        private readonly Dictionary<Texture, bool> _films = new();
        private readonly List<Texture> _pendingFilmTextures = new();
        private readonly HashSet<Texture> _pendingFilmSet = new();
        private readonly List<FilmStrip> _filmStrips = new();
        private int _filmGen, _filmInFlight;
        private bool _filmChanged, _disposed;
        private Texture2D? _probe;
        private const int ProbeSize = 64;
        /// <summary>Lane B129: true while blended-layer textures are awaiting deferred async film classification.</summary>
        internal bool FilmProbesPending => _filmStrips.Count > 0 || _filmInFlight > 0;
        private readonly RenderTargetIdentifier[] _targets = new RenderTargetIdentifier[2];
        /// The minimap's and the room map's targets, and (lane B111) the pause menu's still's: each its own, so a still
        /// never resizes what the minimap draws into.
        private readonly Targets _live = new(), _still = new();
        private Mesh? _floorMesh, _rimMesh, _gateMesh, _skirtMesh;
        private Texture2D? _field;
        private Vector4 _fieldRect, _fade = new(1e6f, 1e6f, 2e6f, 1e6f);
        private bool _hasField, _slab;
        // Lane B371 / B397 (map-fog / fog-reveal): lazy-allocated fog mask textures and Remastered reveal animator
        // (zero allocations on no-fog rooms; Classic stays instant, matching the game's rcbgGuideUpdateWalk).
        private Texture2D? _fogClassicTex, _fogSmoothTex;
        private byte[]? _fogClassicBytes, _fogSmoothBytes;
        private MapFogRevealState? _fogReveal;
        private bool _fogActive, _fogClassicLook, _fogClassicReady, _fogSmoothReady;
        private Vector4 _fogRect;
        private int _fogVersion;
        // Lane B501 (map-fog-walls): the fog volume — one top quad at the room's top y plus vertical walls on every
        // revealed/unrevealed cell edge, spanning the walk/shell bounds so a tilted map can't see past the flat mask.
        // Meshes and scratch lists fill on rebuilds only (bitmap or rect changed), not per frame.
        private Material? _fogTop, _fogWall;
        private Mesh? _fogTopMesh, _fogWallMesh;
        private readonly List<MapFog.FogWall> _fogWalls = new();
        private readonly List<Vector3> _fogVerts = new(), _fogNormals = new();
        private readonly List<Vector2> _fogUvs = new();
        private readonly List<int> _fogIndices = new();
        private Bounds? _walkBounds;
        private float _fogBottomY = -40f, _fogTopY = 0f;
        private Vector4 _fogWallsRect;
        private bool _fogWallsReady;
        /// <summary>For the checks' before-and-after clips: skip the Remastered fog reveal fade (instant pop, pre-B397).</summary>
        internal static bool InstantFogForChecks { get; set; }
        /// <summary>Lane B539 (map-fog-angles): B501's box volume (a top quad over the room and walls down every
        /// revealed/unrevealed cell edge) read as a slab with stair-stepped sides from any angle but the top. It is
        /// off: unexplored space is now drawn by the surfaces themselves (relief under a ground mist, MapCommon.hlsl).
        /// Kept switchable for before/after comparison only; while off it is neither rebuilt nor drawn.</summary>
        internal static bool DrawFogVolume { get; set; }
        /// <summary>Lane B501 census (--map-fog-walls): while on, the room draws every fragment and marks the
        /// unrevealed ones magenta (the shaders' <c>_MapFogCensus</c>), so the fog census can count what the fog
        /// must hide. The base is invalidated so the next draw takes the new mode. Off in normal play.</summary>
        internal bool FogCensus
        {
            get => _fogCensus;
            set { if (_fogCensus == value) return; _fogCensus = value; _live.HasBase = _still.HasBase = false; }
        }
        private bool _fogCensus;
        /// <summary>Lane B593: the fog's strength, <c>_MapFogStyle.y</c> (0 = B539's relief look, 1 = the full veil).
        /// A change redraws the room picture (live and still).</summary>
        internal float FogStrength
        {
            get => _fogStrength;
            set
            {
                float v = MapSettings.ClampFogStrength(value);
                if (v == _fogStrength) return;
                _fogStrength = v;
                _fogVersion++;
                _live.HasBase = _still.HasBase = false;
            }
        }
        private float _fogStrength = MapSettings.DefaultFogStrength;
        private bool _fogDiag;
        /// <summary>Lane B501 census diagnosis (<c>--map-fog-walls=...-diag</c>): while on, the fog volume draws
        /// without its discards and tints every fragment by what its own ground lookup saw (the shader's
        /// <c>_MapFogDiag</c>), so the pose pictures can be read against the census mask directly: green = the
        /// shader itself says this fog is invisible, yellow = the reveal feather, blue = unrevealed ground.
        /// Never set in normal play.</summary>
        internal bool FogDiagnose
        {
            get => _fogDiag;
            set { if (_fogDiag == value) return; _fogDiag = value; _live.HasBase = _still.HasBase = false; }
        }
        /// <summary>Lane B501 census: the live targets' last drawn room picture, for <c>--map-fog-walls</c> read-backs.</summary>
        internal RenderTexture? LiveSceneForChecks => _live.Scene;
        internal RenderTexture? LiveAuxForChecks => _live.Aux;
        /// <summary>Lane B593 census: the live room picture after the ink pass (what the map shows), for the
        /// legibility measure.</summary>
        internal RenderTexture? LiveBaseForChecks => _live.Base;

        // lane B501: the last census draw's camera, so a leaked census pixel can be unprojected to the world
        // position of the geometry that leaked (MapSelfTest.FogCensus logs it when a room fails)
        private Matrix4x4 _censusView, _censusProjection;
        private Rect _censusViewport;
        private float _censusGroundY;
        private bool _censusCameraValid;

        /// <summary>The camera (view/projection, viewport in RT pixels) and fog rect of the last census draw, if any.</summary>
        internal bool TryGetCensusCamera(out Matrix4x4 view, out Matrix4x4 projection, out Rect viewport, out Vector4 fogRect)
        {
            view = _censusView; projection = _censusProjection; viewport = _censusViewport; fogRect = _fogRect;
            return _censusCameraValid;
        }

        /// <summary>Lane B501 census: the ground-plane height the fog volume stood on in the last census draw
        /// (the shader's <c>_MapFogClipToPlane</c> maps exactly this plane), so a hidden census pixel can be
        /// unprojected to its own ground xz and judged by the same reveal the fog shader used.</summary>
        internal float FogGroundYForChecks => _censusGroundY;

        // lane B501: the census leak diagnostic names the geometry that leaked — the fog volume's height range,
        // and the room's own parts (solid and layered) whose bounds contain the leaked point
        internal (float Bottom, float Top) FogRangeForChecks => (_fogBottomY, _fogTopY);

        /// <summary>
        /// Lane B501: the reveal mask the shader's lookup samples (smooth 128² remastered, classic 64² classic)
        /// plus its rect, so the census leak diagnostic can CPU-sample the same reveal the GPU saw at a leaked
        /// fragment. Bytes are null before the first mask build; the smooth bytes hold the settled reveal.
        /// </summary>
        internal (byte[]? Smooth, byte[]? Classic, Vector4 Rect, bool ClassicLook) FogMaskForChecks
            => (_fogSmoothBytes, _fogClassicBytes, _fogRect, _fogClassicLook);

        // lane B501 census-leak diagnostic: a preallocated ring of the fog state each mask build and each
        // scene render used (rect, look, active, mask version, bytes hash), so a leak can be matched to the
        // exact mask state the census pass and the normal pass each sampled; written by the fog code only,
        // zero allocations, and read by the self-test only on a failing room. It records only while
        // FogStateRecording is on (the --map-fog-walls self-test sets it for its whole run): in normal play the
        // 16 KB mask hash per draw and per reveal step would be pure cost (review B501)
        internal static bool FogStateRecording { get; set; }
        internal struct FogStateEvent { public char Kind; public Vector4 Rect; public bool Classic, Active; public int Version; public uint Hash; }
        static readonly FogStateEvent[] _fogStateRing = new FogStateEvent[16];
        static int _fogStateNext;
        void FogStatePush(char kind)
        {
            if (!FogStateRecording) return;
            _fogStateRing[_fogStateNext] = new FogStateEvent
            {
                Kind = kind, Rect = _fogRect, Classic = _fogClassicLook, Active = _fogActive,
                Version = _fogVersion, Hash = FogBytesHash(_fogSmoothBytes),
            };
            _fogStateNext = (_fogStateNext + 1) % _fogStateRing.Length;
        }
        static uint FogBytesHash(byte[]? bytes)
        {
            if (bytes == null) return 0;
            uint h = 2166136261;
            for (int i = 0; i < bytes.Length; i++) h = (h ^ bytes[i]) * 16777619;
            return h;
        }
        internal static FogStateEvent[] FogStateHistoryForChecks => (FogStateEvent[])_fogStateRing.Clone();
        internal static int FogStateNextForChecks => _fogStateNext;

        internal string? CensusPartAt(Vector3 world)
        {
            string? names = null;
            void Check(Renderer r)
            {
                var b = r.bounds;
                if (b.min.x <= world.x && world.x <= b.max.x && b.min.y <= world.y && world.y <= b.max.y
                    && b.min.z <= world.z && world.z <= b.max.z)
                    names = names == null ? r.name : names + "," + r.name;
            }
            for (int i = 0; i < _room.Count; i++)
                if (_room[i].Renderer != null) Check(_room[i].Renderer);
            for (int i = 0; i < _layers.Count; i++)
                if (_layers[i].Renderer != null) Check(_layers[i].Renderer);
            return names;
        }

        // lane B501: nearest room part by bounds distance — tells whether a leaked fragment sits just past some
        // renderer's bounds edge (bounds growth closes it) or far from every part (the unprojection is off)
        internal string? CensusNearestPart(Vector3 world)
        {
            string? best = null;
            float bestD = float.MaxValue;
            void Check(Renderer r)
            {
                float d = r.bounds.SqrDistance(world);
                if (d < bestD) { bestD = d; best = r.name; }
            }
            for (int i = 0; i < _room.Count; i++)
                if (_room[i].Renderer != null) Check(_room[i].Renderer);
            for (int i = 0; i < _layers.Count; i++)
                if (_layers[i].Renderer != null) Check(_layers[i].Renderer);
            return best == null ? null : $"{best}@{Mathf.Sqrt(bestD):F1}";
        }

        // lane B501: the room's bound bookkeeping at census time — the shells and every part whose bounds
        // stick out past the room shell (far-class water parts keep their mapped submeshes but no shell entry)
        internal string CensusBoundsReport()
        {
            static string Fmt(Bounds? b) => b.HasValue
                ? $"[{b.Value.min.x:F0},{b.Value.min.y:F0},{b.Value.min.z:F0}..{b.Value.max.x:F0},{b.Value.max.y:F0},{b.Value.max.z:F0}]"
                : "null";
            var sb = new StringBuilder($"shell={Fmt(RoomShell)} walk={Fmt(_walkBounds)}");
            for (int i = 0; i < _room.Count; i++)
            {
                if (_room[i].Renderer == null) continue;
                var b = _room[i].Renderer.bounds;
                if (RoomShell.HasValue && RoomShell.Value.Contains(b.min) && RoomShell.Value.Contains(b.max)) continue;
                sb.Append($" out[{_room[i].Renderer.name}]=[{b.min.x:F0},{b.min.y:F0},{b.min.z:F0}..{b.max.x:F0},{b.max.y:F0},{b.max.z:F0}]");
            }
            return sb.ToString();
        }
        internal bool FogPassActive => _fogActive;
        internal bool FogAnimating => _fogActive && !_fogClassicLook && _fogReveal != null && _fogReveal.IsAnimating;
        internal int FogPassDraws { get; private set; }
        /// <summary>Lane B501 (map-fog-walls): how many vertical fog walls the current bitmap builds, and the
        /// height range they span (walk/shell bounds, or the -40..0 default before the room's meshes arrive).</summary>
        internal int FogVolumeWalls => _fogWalls.Count;
        internal float FogVolumeBottomY => _fogBottomY;
        internal float FogVolumeTopY => _fogTopY;
        public readonly MarkerMesh Markers = new();
        public RenderTexture? Picture => _live.Final;
        /// <summary>Lane B471: the still's picture, the texture the Esc menu's rail is given (freed, and made again, whenever the
        /// still is asked for at another pixel size: <see cref="Ensure"/>).</summary>
        internal RenderTexture? StillPicture => _still.Final;
        public bool HasBase => _live.HasBase;
        /// <summary>Whether the frame's picture holds a drawn frame (false after its target was made anew).</summary>
        public bool HasPicture => _live.HasPicture;

        /// <summary>One set of targets (the room's picture and the final one) with what was last drawn into them.</summary>
        private sealed class Targets : IDisposable
        {
            public RenderTexture? Scene, Aux, Base, Final;
            public bool HasBase, HasPicture;
            public Matrix4x4 BaseViewProjection;
            public MapPose BasePose;
            public float BasePlane, BaseExtent;
            public int BaseWidth, BaseHeight;
            /// <summary>Lane B129 (the still's cache): <see cref="TextureChanges"/> and <see cref="SceneSignature"/> when the
            /// base was drawn (the minimap may have taken a texture change first; a room part may have moved or been hidden).</summary>
            public int BaseTextures = -1, BaseScene, BaseFogVersion = -1;
            public void Dispose()
            {
                Release(ref Scene); Release(ref Aux); Release(ref Base); Release(ref Final);
            }
        }
        /// <summary>The room's renderers the map draws, and how many blended surfaces are among their materials.</summary>
        public int RoomParts { get; private set; }
        public int RoomLayers => _layers.Count;
        /// <summary>For the checks' before-and-after pictures: draw the room as the first version did, without its blended layers and with every two-sided part cut above head height.</summary>
        internal static bool SkipLayers { get; set; }
        /// <summary>The bounds of the room's geometry that the map draws (null without any).</summary>
        public Bounds? RoomShell { get; private set; }
        public int FloorTriangles { get; private set; }
        /// <summary>Whether the shaders loaded (a build without them draws nothing rather than failing).</summary>
        public bool Ready { get; }

        public MapRenderer()
        {
            _surfaceShader = Resources.Load<Shader>("MapSurface");
            var walk = Resources.Load<Shader>("MapWalk");
            var slab = Resources.Load<Shader>("MapSlab");
            var composite = Resources.Load<Shader>("MapComposite");
            var markers = Resources.Load<Shader>("MapMarkers");
            var fog = Resources.Load<Shader>("MapFog");
            Ready = _surfaceShader != null && walk != null && slab != null && composite != null && markers != null && fog != null;
            var fallback = Ready ? null : Shader.Find("Hidden/InternalErrorShader");
            _composite = Make(composite != null ? composite : fallback!);
            _markers = Make(markers != null ? markers : fallback!);
            _floor = Make(walk != null ? walk : fallback!);
            _rim = Make(walk != null ? walk : fallback!);
            _gate = Make(walk != null ? walk : fallback!);
            _slabTop = Make(slab != null ? slab : fallback!);
            _slabSide = Make(slab != null ? slab : fallback!);
            _fogTop = Make(fog != null ? fog : fallback!);
            _fogTop.SetFloat("_Side", 0);
            _fogWall = Make(fog != null ? fog : fallback!);
            _fogWall.SetFloat("_Side", 1);
            if (Ready)
            {
                _floor.SetFloat("_Kind", 0);
                _floor.SetVector("_Colour", new Vector4(.40f, .92f, .78f, .15f));
                _floor.SetVector("_Colour2", new Vector4(.66f, 1f, .90f, .34f));
                _floor.SetVector("_Width", new Vector4(1, 0, .5f, 0));
                _rim.SetFloat("_Kind", 1);
                _rim.SetVector("_Colour", new Vector4(.30f, .92f, .76f, .95f));
                _rim.SetVector("_Colour2", new Vector4(.88f, 1f, .96f, 1));
                _rim.SetVector("_Width", new Vector4(1, 2.6f, .5f, 0));
                _gate.SetFloat("_Kind", 2);
                _gate.SetVector("_Colour", new Vector4(1f, .78f, .40f, .9f));
                _gate.SetVector("_Colour2", new Vector4(1f, .95f, .78f, 1));
                _gate.SetVector("_Width", new Vector4(1, 5f, .7f, 0));
                _slabTop.SetVector("_Colour", new Vector4(.30f, .64f, .61f, 1));
                _slabTop.SetVector("_Colour2", new Vector4(.085f, .235f, .270f, 1));
                _slabSide.SetVector("_Colour2", new Vector4(.085f, .235f, .270f, 1));
                _slabSide.SetFloat("_Side", 1);
            }
            _quad = new Mesh { name = "Map quad", hideFlags = HideFlags.HideAndDontSave };
            _quad.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) });
            _quad.SetIndices(new[] { 0, 1, 2, 0, 2, 3 }, MeshTopology.Triangles, 0);
        }

        private static Material Make(Shader shader) => new(shader) { hideFlags = HideFlags.HideAndDontSave };

        // ---- the room ----------------------------------------------------------------------------------------------

        /// <summary>
        /// The room's renderers (null or empty: a room without 3D geometry, drawn as a slab of its floor).
        /// When <paramref name="dobjKinds"/> is given, any renderer in the far background class (<see cref="MapSurfaces.IsSky"/>)
        /// drops non-water sky/horizon submeshes (while keeping <c>FFXU/Classic/Water</c> sea planes such as S.S. Liki's)
        /// and never widens <see cref="RoomShell"/>.
        /// </summary>
        public void SetRoom(Renderer[]? renderers, long?[]? dobjKinds = null)
        {
            _room.Clear();
            _layers.Clear();
            foreach (var known in _surfaces.Values)
                if (known.Material != null) DestroyObject(known.Material);
            _surfaces.Clear();
            _textured.Clear();
            _films.Clear();
            CancelFilmProbes();
            _live.HasBase = _still.HasBase = _still.HasPicture = false;
            RoomShell = null;
            RoomParts = 0;
            if (renderers == null || !Ready) return;
            for (int r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                if (renderer == null) continue;
                bool farClass = dobjKinds != null && r < dobjKinds.Length && MapSurfaces.IsSky(dobjKinds[r]);
                var sources = renderer.sharedMaterials;
                var materials = new Material?[sources.Length];
                bool any = false, solid = false;
                for (int i = 0; i < sources.Length; i++)
                {
                    if (sources[i] == null) continue;
                    if (farClass && !MapSurfaces.IsWater(sources[i])) continue;
                    var (material, layer) = Surface(sources[i]);
                    if (material == null) continue;
                    any = true;
                    if (layer)
                    {
                        var sourceTex = sources[i].HasProperty("_Tex") ? sources[i].GetTexture("_Tex") : null;
                        _layers.Add(new RoomLayer(renderer, material, sourceTex, i, sources[i].renderQueue, _layers.Count));
                    }
                    else { materials[i] = material; solid = true; }
                }
                if (!any) continue;
                if (solid) _room.Add(new RoomPart(renderer, materials));
                RoomParts++;
                if (!farClass)
                {
                    if (RoomShell is { } shell) { shell.Encapsulate(renderer.bounds); RoomShell = shell; } else RoomShell = renderer.bounds;
                }
            }
            // the game's own order: its render queue, then the order the room lists them in
            _layers.Sort(static (a, b) => a.Queue != b.Queue ? a.Queue.CompareTo(b.Queue) : a.Index.CompareTo(b.Index));
            if (_pendingFilmTextures.Count > 0) BlitFilmStrips();
        }

        /// <summary>
        /// The map's own material for one of the game's, and whether it is a blended layer (<see cref="MapSurfaces"/>).
        /// The painted 2D layers and everything <see cref="SurfaceKind.None"/> are left out.
        /// </summary>
        private (Material? Material, bool Layer) Surface(Material source)
        {
            if (_surfaces.TryGetValue(source, out var known)) return known;
            Material? m = null;
            var kind = MapSurfaces.Of(source);
            if (kind == SurfaceKind.Layer && source.HasProperty("_Tex"))
            {
                var tex = source.GetTexture("_Tex");
                if (tex != null)
                {
                    if (_films.TryGetValue(tex, out bool isFilm)) { if (isFilm) kind = SurfaceKind.None; }
                    else if (!CanAsyncFilmProbe()) { if (IsFilmSync(tex)) kind = SurfaceKind.None; }
                    else if (_pendingFilmSet.Add(tex)) _pendingFilmTextures.Add(tex);
                }
            }
            if (kind != SurfaceKind.None)
            {
                bool water = source.shader.name == "FFXU/Classic/Water";
                m = Make(_surfaceShader!);
                if (source.HasProperty("_Tex")) _textured.Add(source, m);
                m.SetVector("_Tint", !water && source.HasProperty("_MaterialColour") ? source.GetVector("_MaterialColour") : Vector4.one);
                m.SetFloat("_Cut", !water && source.IsKeywordEnabled("FFX_ALPHA_TEST") && source.HasProperty("_AlphaThreshold") ? source.GetFloat("_AlphaThreshold") : 0);
                float cull = source.HasProperty("_Cull") ? source.GetFloat("_Cull") : (float)CullMode.Back;
                m.SetFloat("_Cull", cull);
                m.SetFloat("_TwoSided", cull < .5f ? 1 : 0);
                m.SetFloat("_Flat", water ? 1 : 0);
                m.SetFloat("_Uv1", source.IsKeywordEnabled("FFX_UV1") ? 1 : 0);
                m.SetFloat("_ZTest", source.HasProperty("_ZTest") && kind == SurfaceKind.Layer ? source.GetFloat("_ZTest") : (float)CompareFunction.LessEqual);
                m.SetVector("_Layer", new Vector4(MapSurfaces.LayerCut, MapSurfaces.LayerFull, kind == SurfaceKind.Layer ? 1 : 0, 0));
            }
            return _surfaces[source] = (m, kind == SurfaceKind.Layer);
        }

        /// <summary>
        /// Lane B19: the map's materials take the textures their game materials have now (<see cref="SurfaceTextures"/>);
        /// how many changed. Called before every draw of the room, and by the view to see that a redraw is due.
        /// </summary>
        internal int RefreshTextures()
        {
            int changed = _textured.Refresh();
            TextureChanges += changed;
            return changed;
        }
        /// <summary>For the checks: how many times one of the map's materials took another texture since the start.</summary>
        internal int TextureChanges { get; private set; }

        /// <summary>
        /// Lane B129: re-reads each room renderer's current <c>sharedMaterials</c> and rebinds <see cref="_textured"/>
        /// to those live material instances after a look (F7) or Foliage/Path quality switch in the same room.
        /// Reuses the existing map material copies (no shader/material creation, no <c>ReadPixels</c>, zero allocations).
        /// </summary>
        internal int RebindMaterials()
        {
            _textured.Clear();
            _reboundCopies.Clear();
            int changed = 0;
            for (int i = 0; i < _room.Count; i++)
            {
                var part = _room[i];
                if (part.Renderer == null) continue;
                _matScratch.Clear();
                part.Renderer.GetSharedMaterials(_matScratch);
                for (int k = 0; k < part.Materials.Length && k < _matScratch.Count; k++)
                {
                    var copy = part.Materials[k];
                    var src = _matScratch[k];
                    if (copy == null || src == null || !src.HasProperty(SurfaceTexId) || !_reboundCopies.Add(copy)) continue;
                    if (_textured.Add(src, copy)) changed++;
                }
            }
            for (int i = 0; i < _layers.Count; i++)
            {
                var layer = _layers[i];
                if (layer.Renderer == null || layer.Material == null) continue;
                _matScratch.Clear();
                layer.Renderer.GetSharedMaterials(_matScratch);
                if (layer.Sub < 0 || layer.Sub >= _matScratch.Count) continue;
                var src = _matScratch[layer.Sub];
                if (src == null || !src.HasProperty(SurfaceTexId) || !_reboundCopies.Add(layer.Material)) continue;
                if (_textured.Add(src, layer.Material)) changed++;
            }
            _matScratch.Clear();
            _reboundCopies.Clear();
            if (changed > 0)
            {
                TextureChanges += changed;
                _live.HasBase = _still.HasBase = false;
            }
            return changed;
        }

        private static bool CanAsyncFilmProbe() =>
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsAsyncGPUReadback;

        private void CancelFilmProbes()
        {
            _filmGen++;
            _filmInFlight = 0;
            _filmChanged = false;
            _pendingFilmTextures.Clear();
            _pendingFilmSet.Clear();
            for (int i = 0; i < _filmStrips.Count; i++)
            {
                var rt = _filmStrips[i].Rt;
                _filmStrips[i].Rt = null;
                Release(ref rt);
            }
            _filmStrips.Clear();
        }

        /// <summary>
        /// Lane B129: blits every unclassified blended-layer texture into 1D probe strip(s) in this frame; read-back is
        /// requested on a later frame (<see cref="TickFilmProbes"/>), eliminating synchronous <c>ReadPixels</c> stalls
        /// during room load.
        /// </summary>
        private void BlitFilmStrips()
        {
            int count = _pendingFilmTextures.Count;
            if (count == 0) return;
            int cap = Math.Min(64, Math.Max(1, SystemInfo.maxTextureSize / ProbeSize));
            int gen = _filmGen;
            var cmd = _cmd;
            for (int start = 0; start < count; start += cap)
            {
                int batch = Math.Min(cap, count - start);
                var rt = Target("Map tone probe strip", batch * ProbeSize, ProbeSize, GraphicsFormat.R8G8B8A8_UNorm, false, FilterMode.Point);
                var textures = new Texture[batch];
                cmd.Clear();
                cmd.SetRenderTarget(rt, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                for (int i = 0; i < batch; i++)
                {
                    var texture = _pendingFilmTextures[start + i];
                    textures[i] = texture;
                    cmd.SetViewport(new Rect(i * ProbeSize, 0, ProbeSize, ProbeSize));
                    cmd.SetGlobalTexture(ProbeTex, texture);
                    cmd.SetGlobalFloat(ProbeLod, Mathf.Max(0, Mathf.Log(Mathf.Max(texture.width, texture.height) / (float)ProbeSize, 2)));
                    cmd.DrawProcedural(Matrix4x4.identity, _composite, 4, MeshTopology.Triangles, 3);
                }
                Graphics.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                _filmStrips.Add(new FilmStrip { Frame = Time.frameCount, Gen = gen, Rt = rt, Textures = textures });
            }
            _pendingFilmTextures.Clear();
            _pendingFilmSet.Clear();
        }

        /// <summary>
        /// Lane B129: submits deferred async read-backs for film probe strips drawn on an earlier frame. Returns true
        /// once a room's blended layers finish classifying so the caller redraws the room base.
        /// </summary>
        internal bool TickFilmProbes()
        {
            int now = Time.frameCount;
            for (int i = _filmStrips.Count - 1; i >= 0; i--)
            {
                var strip = _filmStrips[i];
                if (now <= strip.Frame) continue;
                _filmStrips.RemoveAt(i);
                var rt = strip.Rt;
                strip.Rt = null;
                if (rt == null || strip.Gen != _filmGen || _disposed) { Release(ref rt); continue; }
                int gen = strip.Gen;
                var textures = strip.Textures;
                _filmInFlight++;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
                {
                    Release(ref rt);
                    if (_disposed || gen != _filmGen) return;
                    _filmInFlight = Math.Max(0, _filmInFlight - 1);
                    if (req.hasError)
                    {
                        for (int k = 0; k < textures.Length; k++) _films[textures[k]] = false;
                    }
                    else
                    {
                        var pixels = req.GetData<Color32>();
                        int stripW = textures.Length * ProbeSize;
                        for (int k = 0; k < textures.Length; k++)
                            _films[textures[k]] = ClassifyFilmTile(pixels, stripW, k * ProbeSize, ProbeSize);
                    }
                    if (_filmInFlight == 0 && _filmStrips.Count == 0)
                    {
                        PruneFilmLayers();
                        _live.HasBase = _still.HasBase = false;
                        _filmChanged = true;
                    }
                });
            }
            if (!_filmChanged) return false;
            _filmChanged = false;
            return true;
        }

        private void PruneFilmLayers()
        {
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                var tex = _layers[i].SourceTex;
                if (tex != null && _films.TryGetValue(tex, out bool isFilm) && isFilm) _layers.RemoveAt(i);
            }
        }

        /// <summary>Classifies one <paramref name="size"/>×<paramref name="size"/> tile inside a horizontal strip read-back.</summary>
        internal static bool ClassifyFilmTile(NativeArray<Color32> pixels, int stripWidth, int offsetX, int size)
        {
            if (stripWidth <= 0 || size <= 0 || pixels.Length < stripWidth * size) return false;
            int r0 = 255, g0 = 255, b0 = 255, a0 = 255, r1 = 0, g1 = 0, b1 = 0, a1 = 0;
            long light = 0;
            for (int y = 0; y < size; y++)
            {
                int row = y * stripWidth + offsetX;
                for (int x = 0; x < size; x++)
                {
                    var c = pixels[row + x];
                    if (c.r < r0) r0 = c.r; if (c.r > r1) r1 = c.r;
                    if (c.g < g0) g0 = c.g; if (c.g > g1) g1 = c.g;
                    if (c.b < b0) b0 = c.b; if (c.b > b1) b1 = c.b;
                    if (c.a < a0) a0 = c.a; if (c.a > a1) a1 = c.a;
                    light += c.r * 299 + c.g * 587 + c.b * 114;
                }
            }
            int count = size * size;
            return MapSurfaces.Film(light / (255000f * count), Mathf.Max(r1 - r0, Mathf.Max(g1 - g0, b1 - b0)) / 255f, (a1 - a0) / 255f);
        }

        /// <summary>Synchronous fallback when <see cref="AsyncGPUReadback"/> is unavailable (EditMode / null device).</summary>
        private bool IsFilmSync(Texture? texture)
        {
            if (texture == null) return false;
            if (_films.TryGetValue(texture, out bool known)) return known;
            var target = RenderTexture.GetTemporary(ProbeSize, ProbeSize, 0, GraphicsFormat.R8G8B8A8_UNorm);
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetRenderTarget(target, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetGlobalTexture(ProbeTex, texture);
            cmd.SetGlobalFloat(ProbeLod, Mathf.Max(0, Mathf.Log(Mathf.Max(texture.width, texture.height) / (float)ProbeSize, 2)));
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 4, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Clear();
            var active = RenderTexture.active;
            RenderTexture.active = target;
            _probe ??= new Texture2D(ProbeSize, ProbeSize, TextureFormat.RGBA32, false, true) { name = "Map tone probe", hideFlags = HideFlags.HideAndDontSave };
            _probe.ReadPixels(new Rect(0, 0, ProbeSize, ProbeSize), 0, 0, false);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
            var pixels = _probe.GetPixelData<Color32>(0);
            bool film = ClassifyFilmTile(pixels, ProbeSize, 0, ProbeSize);
            return _films[texture] = film;
        }

        /// <summary>The walkable floor's geometry (null: none).</summary>
        public void SetWalk(WalkGeometry? g)
        {
            Destroy(ref _floorMesh); Destroy(ref _rimMesh); Destroy(ref _gateMesh); Destroy(ref _skirtMesh);
            if (_field != null) { DestroyObject(_field); _field = null; }
            _hasField = false; FloorTriangles = 0; _live.HasBase = _still.HasBase = _still.HasPicture = false;
            _fade = new Vector4(1e6f, 1e6f, 2e6f, 1e6f);
            _walkBounds = g?.Bounds; // lane B501: the fog volume's height range follows the walk mesh
            _fogWallsReady = false; _fogGrowLogged = false;
            if (g == null || g.FloorIndices.Length == 0) return;
            FloorTriangles = g.FloorIndices.Length / 3;
            _floorMesh = new Mesh { name = "Map floor", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            _floorMesh.SetVertices(g.FloorVertices);
            _floorMesh.SetColors(g.FloorColours);
            _floorMesh.SetIndices(g.FloorIndices, MeshTopology.Triangles, 0, false);
            _rimMesh = StripMesh("Map rim", g.Rim);
            _gateMesh = StripMesh("Map gates", g.Gates);
            _skirtMesh = StripMesh("Map skirt", g.Skirt);
            if (g.FieldSize > 0)
            {
                _field = new Texture2D(g.FieldSize, g.FieldSize, GraphicsFormat.R16G16_SFloat, TextureCreationFlags.None)
                { name = "Map floor field", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var halves = new ushort[g.Field.Length];
                for (int i = 0; i < halves.Length; i++) halves[i] = Mathf.FloatToHalf(Mathf.Clamp(g.Field[i], -30000, 30000));
                _field.SetPixelData(halves, 0);
                _field.Apply(false, true);
                _fieldRect = new Vector4(g.FieldRect.x, g.FieldRect.y, 1 / g.FieldRect.z, 1 / g.FieldRect.w);
                _hasField = true;
                // beyond the floor's reach nothing is drawn; above it the room fades from 2.5 m and is gone by 7 m
                float reach = WalkGeometry.Reach(g.Bounds);
                if (RoomShell is { } shell) reach = WalkGeometry.ReachWithin(reach, g.Bounds, shell);
                _fade = new Vector4(reach, 25, 70, 22);
            }
        }

        private static Mesh? StripMesh(string name, WalkGeometry.Strip strip)
        {
            if (strip.Indices.Count == 0) return null;
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(strip.Vertices);
            mesh.SetNormals(strip.Normals);
            mesh.SetUVs(0, strip.Uvs);
            mesh.SetColors(strip.Colours);
            mesh.SetIndices(strip.Indices, MeshTopology.Triangles, 0, false);
            return mesh;
        }

        /// <summary>
        /// Lane B371 / B397 (map-fog / fog-reveal): updates the active fog-of-war mask state. No-fog rooms (and
        /// toggle-off) skip texture allocation and mask passes completely; Classic updates instantly (matching the
        /// game's <c>rcbgGuideUpdateWalk</c>); Remastered eases newly revealed cells in over ~0.5 s of real time
        /// while snapping on room load, save load, look switch, and toggling fog back on.
        /// </summary>
        internal bool SetFog(bool active, bool classicLook, float originX, float originZ, float cellSize, byte[]? bitmap, bool bitmapChanged, double now = 0.0, bool snap = false)
        {
            if (!active || bitmap == null || bitmap.Length < MapFog.BitmapBytes || cellSize <= 0f)
            {
                // review B371: masks built before the fog went off (toggle, room change) are stale once it comes back:
                // the game keeps revealing while the toggle is off, and the next fog room has another bitmap
                _fogClassicReady = _fogSmoothReady = false;
                _fogReveal?.Reset();
                if (!_fogActive) return false;
                _fogActive = false;
                _fogVersion++;
                _live.HasBase = _still.HasBase = false;
                return true;
            }
            var rect = new Vector4(originX, originZ, 1f / (MapFog.GridSize * cellSize), 1f);
            bool wasSmoothActive = _fogActive && !_fogClassicLook && _fogSmoothReady && _fogRect == rect;
            if (bitmapChanged) { _fogClassicReady = false; _fogSmoothReady = false; }
            bool needBuild = classicLook ? !_fogClassicReady : !_fogSmoothReady;
            bool stateChanged = !_fogActive || _fogClassicLook != classicLook || _fogRect != rect;
            // lane B539: the volume is off by default, so its walls are never stale (and never rebuilt) while off
            bool wallsStale = DrawFogVolume && (!_fogWallsReady || _fogWallsRect != rect || bitmapChanged);
            if (!stateChanged && !needBuild && !wallsStale) return false;

            bool invalidate = stateChanged;
            if (classicLook)
            {
                _fogReveal?.Reset();
                if (!_fogClassicReady)
                {
                    _fogClassicBytes ??= new byte[MapFog.TotalCells];
                    MapFog.BuildClassicMask(bitmap, _fogClassicBytes);
                    if (_fogClassicTex == null)
                    {
                        _fogClassicTex = new Texture2D(MapFog.GridSize, MapFog.GridSize, TextureFormat.R8, false, true)
                        { name = "Map fog classic", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                    }
                    _fogClassicTex.SetPixelData(_fogClassicBytes, 0);
                    _fogClassicTex.Apply(false, false);
                    _fogClassicReady = true;
                    invalidate = true;
                }
            }
            else
            {
                if (!_fogSmoothReady)
                {
                    const int n = MapFog.SmoothSize;
                    _fogSmoothBytes ??= new byte[n * n];
                    _fogReveal ??= new MapFogRevealState();
                    if (_fogSmoothTex == null)
                    {
                        _fogSmoothTex = new Texture2D(n, n, TextureFormat.R8, false, true)
                        { name = "Map fog smooth", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                    }
                    bool doSnap = snap || InstantFogForChecks || !wasSmoothActive;
                    bool bytesChanged = _fogReveal.ApplyBitmap(bitmap, now, _fogSmoothBytes, doSnap);
                    if (bytesChanged || doSnap || stateChanged)
                    {
                        _fogSmoothTex.SetPixelData(_fogSmoothBytes, 0);
                        _fogSmoothTex.Apply(false, false);
                        invalidate = true;
                    }
                    _fogSmoothReady = true;
                }
            }

            _fogActive = true;
            _fogClassicLook = classicLook;
            _fogRect = rect;
            FogStatePush('u');
            if (MapFog.VolumeRange(_walkBounds, RoomShell, out var rangeBottom, out var rangeTop))
            {
                _fogBottomY = rangeBottom;
                _fogTopY = rangeTop;
            }
            if (wallsStale) RebuildFogVolume(bitmap, rect);
            if (invalidate)
            {
                _fogVersion++;
                _live.HasBase = _still.HasBase = false;
            }
            return invalidate || FogAnimating;
        }

        private static void GrowToBounds(Bounds? bounds, ref float x0, ref float x1, ref float z0, ref float z1)
        {
            if (!bounds.HasValue || !float.IsFinite(bounds.Value.size.x) || !float.IsFinite(bounds.Value.size.z)) return;
            x0 = Mathf.Min(x0, bounds.Value.min.x); x1 = Mathf.Max(x1, bounds.Value.max.x);
            z0 = Mathf.Min(z0, bounds.Value.min.z); z1 = Mathf.Max(z1, bounds.Value.max.z);
        }
        private bool _fogGrowLogged; // the grown-past-the-grid log line, once per room

        /// <summary>
        /// Lane B501 (map-fog-walls): fills the fog volume's meshes from <paramref name="bitmap"/> — the vertical
        /// walls on the revealed/unrevealed cell edges (4 verts / 2 tris each) and the room-top quad covering the
        /// whole grid at <see cref="_fogTopY"/>. The volume grows past the grid to the room's geometry bounds
        /// (walk shell included): geometry such as an exit corridor can poke past the grid's edge, the reveal
        /// lookup clamps to the nearest grid edge, and the grown volume keeps hiding it while unexplored. The
        /// scratch lists and meshes are reused, so settled rooms cost nothing per frame.
        /// </summary>
        private void RebuildFogVolume(byte[] bitmap, Vector4 rect)
        {
            float cellSize = 1f / (MapFog.GridSize * rect.z);
            float size = MapFog.GridSize * cellSize;
            // the volume's footprint: the grid grown to the room's geometry bounds (xz; the walk shell and the
            // room shell both count — "walk or wall geometry")
            float x0 = rect.x, x1 = rect.x + size, z0 = rect.y - size, z1 = rect.y;
            GrowToBounds(_walkBounds, ref x0, ref x1, ref z0, ref z1);
            GrowToBounds(RoomShell, ref x0, ref x1, ref z0, ref z1);
            MapFog.BuildVolumeWalls(bitmap, rect.x, rect.y, cellSize, _fogBottomY, _fogTopY, _fogWalls);
            MapFog.BuildVolumeRim(bitmap, rect.x, rect.y, cellSize, x0, x1, z0, z1, _fogBottomY, _fogTopY, _fogWalls);
            _fogWallsRect = rect;
            bool grown = x0 < rect.x - 1e-3f || x1 > rect.x + size + 1e-3f || z0 < rect.y - size - 1e-3f || z1 > rect.y + 1e-3f;
            // logged once per room (the walls rebuild on every reveal step), not on every rebuild
            if (grown && !_fogGrowLogged)
            {
                _fogGrowLogged = true;
                Debug.Log($"ffx map fog volume: geometry extends past the grid by west={rect.x - x0:F0} east={x1 - (rect.x + size):F0} "
                    + $"south={(rect.y - size) - z0:F0} north={z1 - rect.y:F0} (grown to the room's bounds)");
            }

            _fogVerts.Clear(); _fogNormals.Clear(); _fogUvs.Clear(); _fogIndices.Clear();
            for (int i = 0; i < _fogWalls.Count; i++)
            {
                var w = _fogWalls[i];
                int b = _fogVerts.Count;
                _fogVerts.Add(w.BottomA); _fogVerts.Add(w.BottomB); _fogVerts.Add(w.TopA); _fogVerts.Add(w.TopB);
                for (int k = 0; k < 4; k++) { _fogNormals.Add(w.Normal); _fogUvs.Add(new Vector2(0f, k >> 1)); }
                _fogIndices.Add(b); _fogIndices.Add(b + 1); _fogIndices.Add(b + 2);
                _fogIndices.Add(b + 2); _fogIndices.Add(b + 1); _fogIndices.Add(b + 3);
            }
            if (_fogWallMesh == null)
                _fogWallMesh = new Mesh { name = "Map fog walls", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            // a reused mesh keeps its old triangle array: assigning fewer vertices while it does throws, and an
            // empty rebuild must not leave the previous walls drawn — clear (keeping buffer capacity) first
            _fogWallMesh.Clear(false);
            _fogWallMesh.indexFormat = IndexFormat.UInt32;
            if (_fogIndices.Count > 0)
            {
                _fogWallMesh.SetVertices(_fogVerts);
                _fogWallMesh.SetNormals(_fogNormals);
                _fogWallMesh.SetUVs(0, _fogUvs);
                _fogWallMesh.SetIndices(_fogIndices, MeshTopology.Triangles, 0, false);
                _fogWallMesh.RecalculateBounds();
            }

            // the top quad over the grown footprint; the reveal lookup reads world xz, so the uv stays the grid span
            _fogVerts.Clear(); _fogNormals.Clear(); _fogUvs.Clear(); _fogIndices.Clear();
            _fogVerts.Add(new Vector3(x0, _fogTopY, z0));
            _fogVerts.Add(new Vector3(x1, _fogTopY, z0));
            _fogVerts.Add(new Vector3(x1, _fogTopY, z1));
            _fogVerts.Add(new Vector3(x0, _fogTopY, z1));
            for (int k = 0; k < 4; k++)
            {
                _fogNormals.Add(Vector3.up);
                float vx = _fogVerts[k].x, vz = _fogVerts[k].z;
                _fogUvs.Add(new Vector2((vx - rect.x) * rect.z, (rect.y - vz) * rect.z));
            }
            _fogIndices.Clear();
            _fogIndices.Add(0); _fogIndices.Add(1); _fogIndices.Add(2);
            _fogIndices.Add(0); _fogIndices.Add(2); _fogIndices.Add(3);
            if (_fogTopMesh == null)
                _fogTopMesh = new Mesh { name = "Map fog top", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            _fogTopMesh.Clear(false);
            _fogTopMesh.indexFormat = IndexFormat.UInt32;
            _fogTopMesh.SetVertices(_fogVerts);
            _fogTopMesh.SetNormals(_fogNormals);
            _fogTopMesh.SetUVs(0, _fogUvs);
            _fogTopMesh.SetIndices(_fogIndices, MeshTopology.Triangles, 0, false);
            _fogTopMesh.RecalculateBounds();
            _fogWallsReady = true;
        }

        /// <summary>
        /// Lane B397 (fog-reveal): advances the Remastered fog reveal animation on real time <paramref name="now"/>.
        /// O(1) no-op on no-fog rooms, Classic look, or once settled; zero allocations. Returns true when the mask
        /// texture changed and the minimap / room map / Esc still should redraw.
        /// </summary>
        internal bool TickFog(double now)
        {
            if (!_fogActive || _fogClassicLook || _fogReveal == null || !_fogReveal.IsAnimating
                || _fogSmoothBytes == null || _fogSmoothTex == null)
            {
                return false;
            }
            if (!_fogReveal.Tick(now, _fogSmoothBytes))
                return false;
            _fogSmoothTex.SetPixelData(_fogSmoothBytes, 0);
            _fogSmoothTex.Apply(false, false);
            _fogVersion++;
            FogStatePush('t');
            _live.HasBase = _still.HasBase = false;
            return true;
        }

        /// <summary>
        /// Lane B397: normalized reveal progress (0..1) for a marker at <paramref name="world"/> so brand-new discovery
        /// markers fade in alongside the receding mist while already-revealed edge markers stay at full opacity.
        /// Zero allocations.
        /// </summary>
        internal float SampleFogMarkerAlpha(Vector3 world, double now)
        {
            if (!_fogActive || _fogClassicLook || _fogReveal == null || !_fogReveal.IsAnimating) return 1f;
            float u = (world.x - _fogRect.x) * _fogRect.z;
            float v = (_fogRect.y - world.z) * _fogRect.z;
            return _fogReveal.SampleRevealProgress(u, v, now);
        }

        // ---- targets -----------------------------------------------------------------------------------------------

        /// <summary>Allocates the targets at exactly these sizes (the room's picture and the final one).</summary>
        public void EnsureTargets(int baseWidth, int baseHeight, int width, int height) => Ensure(_live, baseWidth, baseHeight, width, height);

        private static void Ensure(Targets t, int baseWidth, int baseHeight, int width, int height)
        {
            if (t.Scene == null || t.Scene.width != baseWidth || t.Scene.height != baseHeight)
            {
                Release(ref t.Scene); Release(ref t.Aux); Release(ref t.Base);
                t.Scene = Target("Map scene", baseWidth, baseHeight, GraphicsFormat.R8G8B8A8_SRGB, true, FilterMode.Point);
                t.Aux = Target("Map normals and depth", baseWidth, baseHeight, GraphicsFormat.R16G16B16A16_SFloat, false, FilterMode.Point);
                t.Base = Target("Map room", baseWidth, baseHeight, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
                t.HasBase = false;
            }
            if (t.Final == null || t.Final.width != width || t.Final.height != height)
            {
                Release(ref t.Final);
                t.HasPicture = false;
                t.Final = Target("Map picture", width, height, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
            }
        }

        /// <summary>Lane B129: whether <see cref="_still"/>'s cached room base matches <paramref name="f"/>.</summary>
        internal static bool SameStillBase(bool hasBase, int baseWidth, int baseHeight, in MapPose basePose, float baseExtent, in MapFrame f) =>
            hasBase && baseWidth == f.BaseWidth && baseHeight == f.BaseHeight && Math.Abs(baseExtent - f.Extent) <= 1e-3f
            && (basePose.Target - f.Pose.Target).sqrMagnitude < 1e-4f
            && Mathf.Abs(Mathf.DeltaAngle(basePose.Yaw, f.Pose.Yaw)) < 1e-2f
            && Mathf.Abs(basePose.Pitch - f.Pose.Pitch) < 1e-2f
            && Mathf.Abs(basePose.Distance - f.Pose.Distance) < 1e-2f
            && Mathf.Abs(basePose.Fov - f.Pose.Fov) < 1e-2f;

        /// <summary>
        /// Lane B111 (pause-info): the pause menu's still of the room map, drawn into the still's own targets (the
        /// minimap's are left as they are): the room's picture for this pose, then the frame's picture with the markers
        /// the caller filled into <see cref="Markers"/> first. Null when the shaders did not load.
        /// Lane B129: reuses the cached room base when targets, pose and room textures are unchanged, so opening the
        /// Esc menu redraws only markers and the composite quad.
        /// </summary>
        public RenderTexture? DrawStill(in MapFrame f)
        {
            if (!Ready) return null;
            Ensure(_still, f.BaseWidth, f.BaseHeight, f.Width, f.Height);
            // (the textures counted, not just this call's changes: the minimap's own refresh may have taken one since the
            // base was drawn; and a room part that moved, opened or was shown or hidden since makes it stale too)
            RefreshTextures();
            int scene = SceneSignature();
            if (TextureChanges != _still.BaseTextures || scene != _still.BaseScene || _fogVersion != _still.BaseFogVersion
                || !SameStillBase(_still.HasBase, _still.BaseWidth, _still.BaseHeight, _still.BasePose, _still.BaseExtent, f))
            {
                DrawRoom(_still, f);
                _still.BaseTextures = TextureChanges;
                _still.BaseScene = scene;
                _still.BaseFogVersion = _fogVersion;
            }
            Markers.Upload();
            DrawPicture(_still, f);
            return _still.Final;
        }

        /// <summary>
        /// Lane B129 (the still's cache): what of the room the base was drawn from beyond its pose and textures: each room
        /// part's and blended layer's shown state and place (a door that opened, a lift that moved, a chest's lid, a part
        /// the game hid). Reads the renderers only; nothing allocated.
        /// </summary>
        private int SceneSignature()
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < _room.Count; i++) h = h * 31 + PartSignature(_room[i].Renderer);
                for (int i = 0; i < _layers.Count; i++) h = h * 31 + PartSignature(_layers[i].Renderer);
                return h;
            }
        }

        internal static int PartSignature(Renderer? r)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) return 0;
            unchecked
            {
                var t = r.transform;
                t.GetPositionAndRotation(out var p, out var q);
                return (p.GetHashCode() * 31 + q.GetHashCode()) * 31 + t.lossyScale.GetHashCode() | 1;
            }
        }

        private static RenderTexture Target(string name, int width, int height, GraphicsFormat format, bool depth, FilterMode filter)
        {
            // the depth format is the platform's own choice for 24 bits (not every GPU has D24)
            var d = new RenderTextureDescriptor(width, height, format, depth ? 24 : 0) { msaaSamples = 1, useMipMap = false };
            var t = new RenderTexture(d) { name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = filter };
            t.Create();
            return t;
        }

        private static Rect Centred(RenderTexture target, int width, int height) =>
            new((target.width - width) / 2, (target.height - height) / 2, width, height);

        private static Matrix4x4 Project(in MapFrame f, float aspect)
        {
            var p = f.Pose.Projection(aspect, f.Extent);
            p.m00 /= f.Overscan; p.m11 /= f.Overscan;
            return p;
        }

        // ---- drawing -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Redraws the room's picture for this pose, a little wider than the frame (<see cref="MapFrame.Overscan"/>):
        /// the restyled geometry (or the floor's slab), its ink lines, and the walkable floor over it.
        /// </summary>
        public void DrawRoom(in MapFrame f) => DrawRoom(_live, f);

        /// <summary>The same draw into another set of targets (the public ones draw <see cref="_live"/>).</summary>
        private void DrawRoom(Targets t, in MapFrame f)
        {
            if (!Ready || t.Scene == null || t.Aux == null || t.Base == null) return;
            RefreshTextures(); // lane B19: the room's animated textures as they are now
            int w = Mathf.Min(f.BaseWidth, t.Scene.width), h = Mathf.Min(f.BaseHeight, t.Scene.height);
            var viewport = Centred(t.Scene, w, h);
            var view = f.Pose.View;
            var projection = Project(f, (float)w / h);
            if (_fogCensus)
            {
                // the GPU projection is what the shaders actually applied (TransformWorldToHClip via the globals),
                // so census readback unprojection must invert this, not the CPU-side projection
                _censusView = view; _censusProjection = GL.GetGPUProjectionMatrix(projection, true); _censusViewport = viewport;
                _censusGroundY = f.Pose.Target.y; // the fog volume's ground plane, what the shader's _MapFogClipToPlane maps
                _censusCameraValid = true;
            }
            float tan = Mathf.Tan(f.Pose.Fov * .5f * Mathf.Deg2Rad) * f.Overscan;
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetGlobalVector(Dark, DarkColour); cmd.SetGlobalVector(Light, LightColour);
            cmd.SetGlobalVector(Back, BackColour); cmd.SetGlobalVector(Water, WaterColour);
            cmd.SetGlobalVector(Fade, _fade);
            cmd.SetGlobalVector(FieldRect, _fieldRect);
            if (_field != null) cmd.SetGlobalTexture(FieldTex, _field);
            // without a floor field every point counts as over the floor; with the layers off (the checks' "before") the first version's rule
            cmd.SetGlobalVector(Params, new Vector4(2 * tan / h, SkipLayers ? 1e6f : MapSurfaces.OpenMargin, Time.unscaledTime, _hasField ? 1 : 0));
            cmd.SetGlobalVector(Viewport, new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
            cmd.SetGlobalVector(Eye, f.Pose.Eye);

            cmd.SetRenderTarget(t.Aux, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(viewport);
            cmd.ClearRenderTarget(false, true, new Color(0, 0, 60000, 0));
            cmd.SetRenderTarget(t.Scene.colorBuffer, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                t.Scene.depthBuffer, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.SetViewport(viewport);
            cmd.ClearRenderTarget(true, true, BackColour.linear);
            _targets[0] = t.Scene.colorBuffer; _targets[1] = t.Aux.colorBuffer;
            cmd.SetRenderTarget(_targets, t.Scene.depthBuffer);
            cmd.SetViewport(viewport);
            float near = Mathf.Max(1f, f.Pose.Distance * .04f);
            float far = f.Pose.Distance + Mathf.Max(f.Extent, 100f) * 3f + 500f;
            var globals = OffscreenCameraGlobals.Perspective(view, projection, f.Pose.Eye, near, far,
                t.Scene.width, t.Scene.height, msaaSamples: 1);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
            // lane B207: the room's see-through circle and 2D scenery clip are not the map's
            var roomClip = OffscreenRoomClip.Begin(cmd);
            // lane B371: fog of war active only on fogged rooms with setting on (no keyword, no texture sample otherwise)
            var fogTex = _fogActive ? (_fogClassicLook ? _fogClassicTex : _fogSmoothTex) : null;
            bool fogDraw = _fogActive && fogTex != null;
            if (fogDraw)
            {
                cmd.EnableKeyword(FogKeyword);
                cmd.SetGlobalTexture(FogTex, fogTex);
                cmd.SetGlobalVector(FogRect, _fogRect);
                cmd.SetGlobalVector(FogStyle, new Vector4(_fogClassicLook ? 0f : 1f, _fogStrength, 0f, 0f));
                FogStatePush('r');
                var gpuVp = GL.GetGPUProjectionMatrix(projection, true) * view;
                cmd.SetGlobalMatrix(FogClipToPlane, PlaneToClip(gpuVp, f.Pose.Target.y).inverse);
                FogPassDraws++;
            }
            else
            {
                cmd.DisableKeyword(FogKeyword);
                FogStatePush('-');
            }
            cmd.SetGlobalFloat(FogCensusId, _fogCensus ? 1f : 0f);
            cmd.SetGlobalFloat(FogDiagId, _fogDiag ? 1f : 0f);
            _slab = RoomParts == 0;
            if (_slab)
            {
                if (_floorMesh != null) cmd.DrawMesh(_floorMesh, Matrix4x4.identity, _slabTop, 0, 0);
                if (_skirtMesh != null) cmd.DrawMesh(_skirtMesh, Matrix4x4.identity, _slabSide, 0, 0);
            }
            else
                for (int i = 0; i < _room.Count; i++)
                {
                    var part = _room[i];
                    if (part.Renderer == null || !part.Renderer.enabled || !part.Renderer.gameObject.activeInHierarchy) continue;
                    for (int k = 0; k < part.Materials.Length; k++)
                        if (part.Materials[k] != null) cmd.DrawRenderer(part.Renderer, part.Materials[k], k, 0);
                }
            // the blended surfaces over the solid ones, in the game's order (the shader's second pass)
            for (int i = 0; i < _layers.Count && !SkipLayers; i++)
            {
                var layer = _layers[i];
                if (layer.Renderer == null || !layer.Renderer.enabled || !layer.Renderer.gameObject.activeInHierarchy) continue;
                if (layer.SourceTex != null && (!_films.TryGetValue(layer.SourceTex, out bool isFilm) || isFilm)) continue;
                cmd.DrawRenderer(layer.Renderer, layer.Material, layer.Sub, 1);
            }
            // lane B501: the fog volume — walls down the revealed/unrevealed cell edges and the room-top quad,
            // after the room's surfaces and layers so it can depth-hide the unrevealed geometry behind them
            if (fogDraw && !_fogCensus && DrawFogVolume)
            {
                if (_fogWallMesh != null && _fogWall != null) cmd.DrawMesh(_fogWallMesh, Matrix4x4.identity, _fogWall);
                if (_fogTopMesh != null && _fogTop != null) cmd.DrawMesh(_fogTopMesh, Matrix4x4.identity, _fogTop);
            }

            cmd.SetRenderTarget(t.Base, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(viewport);
            cmd.SetGlobalTexture(SceneTex, t.Scene);
            cmd.SetGlobalTexture(AuxTex, t.Aux);
            float reach = Mathf.Max(1, Mathf.Round((float)h / Mathf.Max(f.Height, 1) / f.Overscan + .25f));
            cmd.SetGlobalVector(Ink, new Vector4(reach, .012f, 1, 0));
            cmd.SetGlobalVector(InkColour, InkTone);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 0, MeshTopology.Triangles, 3);
            if (!_slab && _floorMesh != null) cmd.DrawMesh(_floorMesh, Matrix4x4.identity, _floor, 0, 0);
            if (_rimMesh != null) cmd.DrawMesh(_rimMesh, Matrix4x4.identity, _rim, 0, 0);
            if (_gateMesh != null) cmd.DrawMesh(_gateMesh, Matrix4x4.identity, _gate, 0, 0);
            if (fogDraw) cmd.DisableKeyword(FogKeyword);
            OffscreenRoomClip.End(cmd, in roomClip);
            Graphics.ExecuteCommandBuffer(cmd);

            t.BaseViewProjection = projection * view;
            t.BasePose = f.Pose;
            t.BasePlane = f.Pose.Target.y;
            t.BaseExtent = f.Extent;
            t.BaseWidth = w; t.BaseHeight = h;
            t.HasBase = true;
        }

        /// <summary>The ground plane (x, z, 1) at height <paramref name="h"/> to clip x, y, w
        /// (internal: the census self-test builds the same matrix on the CPU to unproject a hidden pixel).</summary>
        internal static Matrix4x4 PlaneToClip(Matrix4x4 vp, float h)
        {
            Vector4 a = vp.GetColumn(0), b = vp.GetColumn(2), c = vp.GetColumn(1) * h + vp.GetColumn(3);
            var m = Matrix4x4.identity;
            m.m00 = a.x; m.m01 = b.x; m.m02 = c.x;
            m.m10 = a.y; m.m11 = b.y; m.m12 = c.y;
            m.m20 = a.w; m.m21 = b.w; m.m22 = c.w;
            return m;
        }

        /// <summary>The ndc of the pixel at (px, py) inside <paramref name="vp"/> — the one formula the fog
        /// volume (SV_POSITION in MapFog.shader), the census self-test and this function must all agree on.
        /// Never derive it from a projection matrix instead: the offscreen pass sets the RAW projection as
        /// UNITY_MATRIX_VP while the rasterizer places pixels with the GPU projection, which is y-mirrored
        /// against it on render targets, so a matrix-derived ndc samples the mirrored pixel's ground.</summary>
        internal static Vector2 FogGroundNdc(float px, float py, Rect vp)
            => new(2f * (px + .5f - vp.x) / vp.width - 1f, 2f * (py + .5f - vp.y) / vp.height - 1f);

        /// <summary>The world point on the ground plane that <see cref="FogGroundNdc"/> selects, through the
        /// clip-to-plane matrix <see cref="PlaneToClip"/> built — the exact math MapFog.shader runs per pixel
        /// (mul((float3x3)M, float3(ndc, 1)), then xy / z).</summary>
        internal static Vector2 FogGroundPoint(Vector2 ndc, Matrix4x4 clipToPlane)
        {
            float x = clipToPlane.m00 * ndc.x + clipToPlane.m01 * ndc.y + clipToPlane.m02;
            float y = clipToPlane.m10 * ndc.x + clipToPlane.m11 * ndc.y + clipToPlane.m12;
            float z = clipToPlane.m20 * ndc.x + clipToPlane.m21 * ndc.y + clipToPlane.m22;
            float d = Mathf.Abs(z) > 1e-5f ? z : 1e-5f;
            return new Vector2(x / d, y / d);
        }

        /// <summary>
        /// The frame's picture: the room's picture carried into this pose (exact for the ground at the pose's
        /// target height), the markers filled into <see cref="Markers"/> (pixels from the centre), and the frame.
        /// </summary>
        public void DrawPicture(in MapFrame f) => DrawPicture(_live, f);

        /// <summary>The same draw into another set of targets (the public ones draw <see cref="_live"/>).</summary>
        private void DrawPicture(Targets t, in MapFrame f)
        {
            if (!Ready || t.Final == null || t.Base == null || !t.HasBase) return;
            int w = Mathf.Min(f.Width, t.Final.width), h = Mathf.Min(f.Height, t.Final.height);
            var viewport = Centred(t.Final, w, h);
            var current = f;
            current.Overscan = 1;
            var viewProjection = Project(current, (float)w / h) * f.Pose.View;
            var homography = PlaneToClip(t.BaseViewProjection, t.BasePlane) * PlaneToClip(viewProjection, t.BasePlane).inverse;
            Markers.Upload();
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetRenderTarget(t.Final, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            if (w != t.Final.width || h != t.Final.height) cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetViewport(viewport);
            cmd.SetGlobalVector(Back, BackColour);
            cmd.SetGlobalVector(Viewport, new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
            cmd.SetGlobalTexture(BaseTex, t.Base);
            cmd.SetGlobalMatrix(Homography, homography);
            cmd.SetGlobalVector(BaseUv, new Vector4(.5f * t.BaseWidth / t.Base.width, .5f * t.BaseHeight / t.Base.height, 1f / t.BaseWidth, 1f / t.BaseHeight));
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cmd.DrawMesh(_quad, Matrix4x4.identity, _composite, 0, 3);
            if (Markers.Count > 0)
            {
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-w * .5f, w * .5f, -h * .5f, h * .5f, -1, 1));
                cmd.DrawMesh(Markers.Mesh, Matrix4x4.identity, _markers, 0, 0);
            }
            cmd.SetGlobalVector(Shape, new Vector4(f.Corner, f.Ring, f.RingStrength, f.Vignette));
            cmd.SetGlobalVector(RingColour, RingTone);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 1, MeshTopology.Triangles, 3);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 2, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(cmd);
            t.HasPicture = true;
        }

        /// <summary>The picture's part of its texture (the frame is centred in it).</summary>
        public Rect PictureUv(int width, int height)
        {
            if (_live.Final == null) return new Rect(0, 0, 1, 1);
            float w = Mathf.Min(width, _live.Final.width), h = Mathf.Min(height, _live.Final.height);
            return new Rect((_live.Final.width - w) * .5f / _live.Final.width, (_live.Final.height - h) * .5f / _live.Final.height, w / _live.Final.width, h / _live.Final.height);
        }

        /// <summary>The markers' shapes as sprites in a row (the legend's icons): our own vector art, drawn once.</summary>
        public RenderTexture DrawIcons(MarkerKind[] kinds, int cell)
        {
            var atlas = Target("Map icons", cell * (kinds.Length + 1), cell, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
            if (!Ready) return atlas;
            Markers.Clear();
            float radius = cell * .5f / MapMarkers.Pad;
            for (int i = 0; i < kinds.Length; i++)
                Markers.Add(new Vector2(-atlas.width * .5f + cell * (i + .5f), 0), Vector2.up, MapMarkers.LegendShape(kinds[i]), radius, MapMarkers.ModColour(kinds[i]), MapMarkers.Variant(kinds[i]));
            // the last cell (lane B602): another player without a heading
            Markers.Add(new Vector2(atlas.width * .5f - cell * .5f, 0), Vector2.up, MapMarkers.RingShape, radius * .85f, MapMarkers.Colour(MarkerKind.OtherPlayer));
            Markers.Upload();
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetRenderTarget(atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-atlas.width * .5f, atlas.width * .5f, -cell * .5f, cell * .5f, -1, 1));
            cmd.DrawMesh(Markers.Mesh, Matrix4x4.identity, _markers, 0, 1);
            Graphics.ExecuteCommandBuffer(cmd);
            Markers.Clear();
            return atlas;
        }

        private static void DestroyObject(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        private static void Release(ref RenderTexture? t)
        {
            if (t == null) return;
            t.Release();
            DestroyObject(t);
            t = null;
        }

        private static void Destroy(ref Mesh? m)
        {
            if (m != null) DestroyObject(m);
            m = null;
        }

        public void Dispose()
        {
            _disposed = true;
            SetRoom(null);
            SetWalk(null);
            _live.Dispose(); _still.Dispose();
            Markers.Dispose();
            if (_probe != null) DestroyObject(_probe);
            if (_fogClassicTex != null) { DestroyObject(_fogClassicTex); _fogClassicTex = null; }
            if (_fogSmoothTex != null) { DestroyObject(_fogSmoothTex); _fogSmoothTex = null; }
            Destroy(ref _fogWallMesh); Destroy(ref _fogTopMesh); // lane B501
            if (_fogTop != null) { DestroyObject(_fogTop); _fogTop = null; }
            if (_fogWall != null) { DestroyObject(_fogWall); _fogWall = null; }
            _cmd.Release();
            foreach (var m in new[] { _composite, _markers, _floor, _rim, _gate, _slabTop, _slabSide }) DestroyObject(m);
            DestroyObject(_quad);
        }
    }
}
